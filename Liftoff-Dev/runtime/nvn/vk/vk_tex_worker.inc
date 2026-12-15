// Optional Win32 helper for large TEX_DIRECT uploads. The replay still owns
// the texture lock, the staging allocation, and all Vulkan calls. Never leave
// work outstanding beyond this single level, even on a guarded read failure.
enum { TW_MIN = 1u << 20 };
int nvn_dirty_page_protected_span(const void *span, const void *addr);
static _Atomic uint64_t tw_jobs, tw_bytes, tw_inline, tw_failed, tw_changed, tw_busy, tw_ns, tw_join_ns;
typedef struct {
    s2tex_surface bottom;
    const uint8_t *src;
    uint8_t *dst;
    size_t size, row;
    int rc;
    _Atomic int done;
} tex_worker_part;

static void CALLBACK tex_worker_run(PTP_CALLBACK_INSTANCE instance, void *arg, PTP_WORK work) {
    (void)instance; (void)work;
    tex_worker_part *p = arg;
    p->rc = guarded_deswizzle(&p->bottom, p->src, p->size, p->dst, p->row, 0);
    atomic_store_explicit(&p->done, 1, memory_order_release);
}

// 1 means the complete original byte range is ready. 0 always means
// "run the original guarded read", after all worker writes have stopped.
static int tex_worker_unpack(const void *span, const s2tex_surface *s, const uint8_t *src, size_t avail,
                             uint8_t *dst, size_t row, size_t bytes) {
    if (!span || !src || !dst || bytes < TW_MIN || s->order != S2TEX_SWITCH2 || s->depth != 1 ||
        s->block_depth || s->block_height > 5 || !row || (row & 63) ||
        (uint64_t)s->width * s->bytes_per_block != row || s->height > SIZE_MAX / row ||
        (size_t)s->height * row != bytes) return 0;
    // At a complete block row, both the in-block row and in-GOB offset
    // restart at zero. Retain the original GOB pitch (including padding).
    uint32_t rows = S2TEX_GOB_ROWS << s->block_height;
    if (s->height < 2 * rows) return 0;
    uint32_t split = ((s->height / 2 + rows / 2) / rows) * rows;
    s2tex_surface top = *s, bottom = *s;
    top.height = split; bottom.height -= split;
    uint64_t size = s2tex_size(s), head = s2tex_size(&top);
    if (!head || head >= size || size > avail || s2tex_size(&bottom) != size - head ||
        size > UINTPTR_MAX - (uintptr_t)src || bytes > UINTPTR_MAX - (uintptr_t)dst) return 0;
    uintptr_t begin = (uintptr_t)src, end = begin + (size_t)size;
    uint64_t revision = nvn_dirty_revision(span, begin, end);
    if (!revision) return 0;
    // A prior refresh has protected the source. Untracked, busy or writable
    // pages (including a failed protection) keep the ordinary read path.
    for (uintptr_t p = begin; ; ) {
        if (!nvn_dirty_page_protected_span(span, (const void *)p)) { atomic_fetch_add(&tw_busy, 1); return 0; }
        uintptr_t advance = 4096 - (p & 4095);   // Win64 dirty tracker
        if (advance >= end - p) break;
        p += advance;
    }
    tex_worker_part job = { .bottom = bottom, .src = src + head, .dst = dst + (size_t)split * row,
                            .size = (size_t)(size - head), .row = row };
    uint64_t start = now_ns();
    PTP_WORK work = CreateThreadpoolWork(tex_worker_run, &job, NULL);
    if (!work) { atomic_fetch_add(&tw_failed, 1); return 0; }
    SubmitThreadpoolWork(work);
    // Each call owns its own TLS fault guard. There is deliberately no guard
    // spanning the submit/join: an AV must never bypass the join.
    int rc = guarded_deswizzle(&top, src, (size_t)head, dst, row, 0);
    uint64_t wait = now_ns();
    WaitForThreadpoolWorkCallbacks(work, TRUE);   // cancel unstarted work, join running work
    CloseThreadpoolWork(work);
    atomic_fetch_add(&tw_join_ns, now_ns() - wait);
    int ran = atomic_load_explicit(&job.done, memory_order_acquire);
    if (!ran && !rc) {
        atomic_fetch_add(&tw_inline, 1);
        job.rc = guarded_deswizzle(&job.bottom, job.src, job.size, job.dst, row, 0);
    }
    atomic_fetch_add(&tw_ns, now_ns() - start);
    if (rc || job.rc) { atomic_fetch_add(&tw_failed, 1); return 0; }
    if (nvn_dirty_revision(span, begin, end) != revision) { atomic_fetch_add(&tw_changed, 1); return 0; }
    if (ran) { atomic_fetch_add(&tw_jobs, 1); atomic_fetch_add(&tw_bytes, bytes); }
    return 1;
}

static void tex_worker_log(void) {
    VKLOG("tex_worker last interval: %llu parallel levels (%.2f MiB), %llu inline, %.2f ms total (%.2f ms join), fallbacks: %llu failed, %llu revision changes, %llu busy",
          (unsigned long long)atomic_exchange(&tw_jobs, 0), atomic_exchange(&tw_bytes, 0) / 1048576.0,
          (unsigned long long)atomic_exchange(&tw_inline, 0), atomic_exchange(&tw_ns, 0) / 1e6,
          atomic_exchange(&tw_join_ns, 0) / 1e6, (unsigned long long)atomic_exchange(&tw_failed, 0),
          (unsigned long long)atomic_exchange(&tw_changed, 0), (unsigned long long)atomic_exchange(&tw_busy, 0));
}
