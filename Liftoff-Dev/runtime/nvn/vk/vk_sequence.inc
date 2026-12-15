// Optional NVN state sequences, used only by the replay thread. A plan describes
// the layout of consecutive binds. No command, guest pointer, resource, queue
// pointer or binding value survives here. Multiple lists may use the same plan.
enum { SQ_SLOTS = 64, SQ_MAX = 8 };
enum { SQ_VERTEX, SQ_UNIFORM, SQ_BUFFER, SQ_TEXTURE, SQ_STATE, SQ_BLEND };
typedef struct {
    op_hdr h;
    uint64_t selector;
    uint32_t dst; // byte offset into the current rs
    uint8_t action, stage, bytes, wide;
} seq_step;
typedef struct { seq_step step[SQ_MAX]; } seq_plan;
static seq_plan g_seq[SQ_SLOTS];
static int g_sequence;
static uint64_t g_seq_hits, g_seq_groups, g_seq_matched, g_seq_total;

// Only these ordinary state_op cases are eligible. In particular, deferred
// handles, program binds, jumps, calls and all commands with external effects
// remain in walk(). Check the entire expected header before looking at a slot.
static inline int seq_candidate(op_hdr h) {
    const uint64_t mask = (1ull << OP_BIND_STATE) | (1ull << OP_BIND_VBUF1) |
        (1ull << OP_BIND_UBO_SMALL) | (1ull << OP_BIND_TEX1) |
        (1ull << OP_BIND_UBO) | (1ull << OP_BIND_SSBO);
    return h.op < 64 && ((mask >> h.op) & 1) && (h.size == 16 || h.size == 24 || h.size == 32);
}

static int seq_learn(seq_step *dst, op_hdr h, const uint8_t *a) {
    seq_step t = { .h = h };
    switch (h.op) {
    case OP_BIND_VBUF1: {
        const p_bind_vbuf1 *b = (const p_bind_vbuf1 *)a;
        if (h.size != 8 + sizeof *b || b->index >= 16) return 0;
        t.action = SQ_VERTEX;
        t.dst = offsetof(rs, vbuf) + b->index * sizeof(NVNbufferRange);
        break;
    }
    case OP_BIND_UBO_SMALL: {
        const p_bind_ubo_small *b = (const p_bind_ubo_small *)a;
        if (h.size != 8 + sizeof *b || b->stage >= 6 || b->index >= 16) return 0;
        t.action = SQ_UNIFORM; t.stage = (uint8_t)b->stage;
        t.dst = offsetof(rs, ubo) + (b->stage * 16u + b->index) * sizeof(p_bind_buf);
        break;
    }
    case OP_BIND_UBO: case OP_BIND_SSBO: {
        const p_bind_buf *b = (const p_bind_buf *)a;
        if (h.size != 8 + sizeof *b || (unsigned)b->stage >= 6 || (unsigned)b->index >= 16) return 0;
        t.action = SQ_BUFFER; t.stage = (uint8_t)b->stage; t.wide = 1;
        t.dst = (h.op == OP_BIND_UBO ? offsetof(rs, ubo) : offsetof(rs, ssbo)) +
                (b->stage * 16u + b->index) * sizeof(p_bind_buf);
        break;
    }
    case OP_BIND_TEX1: {
        const p_bind_tex1 *b = (const p_bind_tex1 *)a;
        if (h.size != 8 + offsetof(p_bind_tex1, tbase) || !(b->stage & BIND_TEX1_NOBASE) ||
            (unsigned)(b->stage & ~BIND_TEX1_NOBASE) >= 6 || (unsigned)b->slot >= NTEX) return 0;
        t.action = SQ_TEXTURE; t.stage = (uint8_t)(b->stage & ~BIND_TEX1_NOBASE); t.wide = 1;
        t.dst = offsetof(rs, tex) + (t.stage * NTEX + b->slot) * sizeof(uint64_t);
        break;
    }
    case OP_BIND_STATE: {
        const p_bind_state *b = (const p_bind_state *)a;
        t.action = SQ_STATE;
        switch (b->kind) {
        case 0: t.action = SQ_BLEND; t.bytes = sizeof(blend_st); break;
        case 1: t.dst = offsetof(rs, color);  t.bytes = sizeof S->color; break;
        case 2: t.dst = offsetof(rs, chmask); t.bytes = sizeof S->chmask; break;
        case 3: t.dst = offsetof(rs, ms);     t.bytes = sizeof S->ms; break;
        case 4: t.dst = offsetof(rs, poly);   t.bytes = sizeof S->poly; break;
        case 5: t.dst = offsetof(rs, ds);     t.bytes = sizeof S->ds; break;
        default: return 0;
        }
        if (h.size != ((8 + offsetof(p_bind_state, bytes) + t.bytes + 7) & ~(size_t)7)) return 0;
        break;
    }
    default: return 0;
    }
    memcpy(&t.selector, a, t.wide ? 8 : 4);
    *dst = t;
    return 1;
}

// All payloads come from the current record. The selector checks cover the
// stage and index (or state kind), never the value. Preserve each version bump
// even if a later record in the same sequence overwrites the same slot.
static inline void seq_apply(const seq_step *t, const uint8_t *a) {
    uint8_t *d = (uint8_t *)S + t->dst;
    switch (t->action) {
    case SQ_VERTEX: {
        const p_bind_vbuf1 *b = (const p_bind_vbuf1 *)a;
        *(NVNbufferRange *)d = (NVNbufferRange){b->addr, b->size};
        break;
    }
    case SQ_UNIFORM: case SQ_BUFFER: {
        p_bind_buf tmp;
        const p_bind_buf *b = bind_buf_rec(t->h.op, a, &tmp);
        if (memcmp(d, b, sizeof *b)) { memcpy(d, b, sizeof *b); g_bver[t->stage]++; }
        break;
    }
    case SQ_TEXTURE: {
        // bind_rec with BIND_TEX1_NOBASE: tid[19:0] | sid[31:20].
        uint64_t handle = (uint32_t)((const p_bind_tex1 *)a)->h;
        if (*(uint64_t *)d != handle) { *(uint64_t *)d = handle; g_bver[t->stage]++; }
        break;
    }
    case SQ_STATE: memcpy(d, a + offsetof(p_bind_state, bytes), t->bytes); break;
    case SQ_BLEND: {
        blend_st bs; memcpy(&bs, a + offsetof(p_bind_state, bytes), sizeof bs);
        S->blend[bs.target] = bs;
        break;
    }
    }
}

// walk has already counted the first record. Read the next header only after
// consuming its predecessor, and never cross a control record or the budget.
// Each position is checked independently. A malformed or unsupported record
// is returned untouched for the regular walk to handle, including diagnostics.
static const uint8_t *seq_binds(const uint8_t *p, op_hdr h, uint64_t *budget) {
    uint32_t first; memcpy(&first, p + 8, 4);
    uint32_t key = (first ^ (first >> 16)) * 0x9e3779b1u + h.op * 0x85ebca6bu;
    seq_plan *plan = &g_seq[key & (SQ_SLOTS - 1)];
    unsigned n = 0, matched = 0;
    for (;;) {
        seq_step *t = &plan->step[n];
        const uint8_t *a = p + 8;
        uint64_t selector; memcpy(&selector, a, 8);
        if (!t->wide) selector = (uint32_t)selector;
        if (!memcmp(&h, &t->h, sizeof h) && selector == t->selector) {
            seq_apply(t, a);
            if (matched == n) matched++;
        } else {
            if (!seq_learn(t, h, a)) break;
            state_op(h.op, a);
        }
        p += h.size;
        if (++n == SQ_MAX || n > *budget) break;
        memcpy(&h, p, sizeof h);
        if (!seq_candidate(h)) break;
    }
    if (n > 1) {
        *budget -= n - 1; g_st.records += n - 1;
        g_seq_groups++; g_seq_total += n;
        if (matched > 1) { g_seq_hits++; g_seq_matched += matched; }
    }
    return p;
}
