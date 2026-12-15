// NXRT_VK_MULTI=1. The recorder can see a contiguous, immutable prefix of
// published commands. Merge only adjacent draws of exactly the same kind on
// the same command buffer. Even a redundant bind, query, checkpoint, upload,
// publication boundary or ring wrap cuts the run. Never wait for more work.
enum { MDI_SLICES = 32, MDI_SLICE = 128u << 10, MDI_MAX = 256 };
_Static_assert(sizeof(VkDrawIndirectCommand) == 16 && sizeof(VkDrawIndexedIndirectCommand) == 20,
               "unexpected Vulkan indirect command layout");
static struct {
    VkBuffer buf;
    vk_alloc mem;
    uint32_t limit;
    PFN_vkCreateShaderModule create;
    _Atomic int unsafe;
    // Recorder only. A slice belongs to a permanent main CB from vk_submit.c.
    // A slot's CB is not reset and recorded again until the previous GPU use
    // has finished (S_FREE). Never evict a live slice to make space.
    VkCommandBuffer owner[MDI_SLICES], cb;
    uint32_t base, used;
    uint64_t submissions, draws, groups, merged, gpu_groups, indexed, adjacent, full;
} mdi;

// DrawIndex is 0 for individual draw calls and increments within an MDI.
// All graphics stages here use explicit VkShaderModules (also in GPL parts).
// Inspect the final SPIR-V before the driver can publish a module. Conservatively
// revert the entire device on the first DrawIndex or unrecognized module.
static int mdi_shader_safe(const VkShaderModuleCreateInfo *ci) {
    if (!ci || !ci->pCode || ci->codeSize < 20 || (ci->codeSize & 3)) return 0;
    const uint32_t *p = ci->pCode;
    if (*p != 0x07230203u) return 0;
    size_t n = ci->codeSize / 4;
    for (size_t i = 5; i < n; ) {
        uint32_t len = p[i] >> 16, op = p[i] & 65535;
        if (!len || len > n - i) return 0;
        // OpDecorate / OpMemberDecorate (including decorations on groups).
        if (op == 71 || op == 72 || op == 332) {
            unsigned k = 2 + (op == 72);
            if (len <= k || (p[i+k] == 11 && (op == 332 || len <= k+1 || p[i+k+1] == 4426))) return 0;
        }
        i += len;
    }
    return 1;
}
static VKAPI_ATTR VkResult VKAPI_CALL mdi_module(VkDevice dev, const VkShaderModuleCreateInfo *ci,
                                                const VkAllocationCallbacks *a, VkShaderModule *mod) {
    if (!atomic_load(&mdi.unsafe) && !mdi_shader_safe(ci) && !atomic_exchange(&mdi.unsafe, 1))
        VKLOG("multi-draw off: DrawIndex or unrecognized SPIR-V, keeping the original calls");
    return mdi.create(dev, ci, a, mod);
}
static void mdi_report(void) {
    VKLOG("multi-draw totals: %llu submissions, %llu draws, %llu adjacent pairs tested, %llu draws in %llu groups (%llu indexed, %llu GPU buffers), %llu calls saved, %llu capacity misses",
          (unsigned long long)mdi.submissions, (unsigned long long)mdi.draws, (unsigned long long)mdi.adjacent,
          (unsigned long long)mdi.merged, (unsigned long long)mdi.groups, (unsigned long long)mdi.indexed,
          (unsigned long long)mdi.gpu_groups, (unsigned long long)(mdi.merged - mdi.groups), (unsigned long long)mdi.full);
}
void vkd_multi_close(void) {
    // Called after the submission thread has drained and the device is idle.
    if (mdi.create) { vkCreateShaderModule = mdi.create; mdi_report(); }
    if (mdi.buf) vkDestroyBuffer(g_vk.dev, mdi.buf, NULL);
    if (mdi.mem.mem) vk_free_mem(&mdi.mem);
    memset(&mdi, 0, sizeof mdi);
}
static void mdi_install(void) {
    const char *e = getenv("NXRT_VK_MULTI");
    if (!e || strcmp(e, "1")) return;
    uint32_t max = g_vk.props.limits.maxDrawIndirectCount;
    if (!g_vk.f10.multiDrawIndirect || max < 2 || !R.vkCmdDrawIndirect || !R.vkCmdDrawIndexedIndirect || !vkCreateShaderModule) {
        VKLOG("multi-draw off: missing device support"); return;
    }
    VkBufferCreateInfo bi = {VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, NULL, 0, MDI_SLICES * MDI_SLICE,
                             VK_BUFFER_USAGE_INDIRECT_BUFFER_BIT, VK_SHARING_MODE_EXCLUSIVE, 0, NULL};
    VkBuffer buf = VK_NULL_HANDLE;
    if (vkCreateBuffer(g_vk.dev, &bi, NULL, &buf) != VK_SUCCESS) goto fail;
    mdi.buf = buf;
    VkMemoryRequirements mr;
    vkGetBufferMemoryRequirements(g_vk.dev, buf, &mr);
    if (vk_alloc_mem(&mr, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT, 0, &mdi.mem)) {
        memset(&mdi.mem, 0, sizeof mdi.mem);
        goto fail;
    }
    if (!mdi.mem.map || vkBindBufferMemory(g_vk.dev, buf, mdi.mem.mem, mdi.mem.off) != VK_SUCCESS) goto fail;
    mdi.limit = max < MDI_MAX ? max : MDI_MAX;
    mdi.create = vkCreateShaderModule;
    vkCreateShaderModule = mdi_module;
    VKLOG("multi-draw enabled (NXRT_VK_MULTI): adjacent draws only, limit %u, %u KiB per command buffer", mdi.limit, MDI_SLICE / 1024);
    return;
fail:
    vkd_multi_close();
    VKLOG("multi-draw off: no coherent indirect buffer");
}
static int mdi_slice(VkCommandBuffer cb) {
    if (mdi.cb) return mdi.cb == cb;
    for (unsigned i = 0; i < MDI_SLICES; i++) if (!mdi.owner[i] || mdi.owner[i] == cb) {
        mdi.owner[i] = mdi.cb = cb;
        mdi.base = i * MDI_SLICE;
        mdi.used = 0;
        return 1;
    }
    return 0;
}
static void mdi_end(void) {
    mdi.cb = VK_NULL_HANDLE;
    if (!(++mdi.submissions % 1024)) mdi_report();
}

// Payload word zero is cb. Each 32-bit scalar occupies its own 8-byte
// slot (TH4/TH5). Never interpret its high, uninitialized half.
static inline uint32_t mdi_arg(const uint8_t *p, unsigned word) {
    uint32_t x; memcpy(&x, p + 8 * word, 4); return x;
}
static inline int mdi_match(const dhdr *h, uint32_t id, uint32_t size, VkCommandBuffer cb) {
    return h->id == id && h->size == size && !memcmp(h + 1, &cb, sizeof cb);
}
// Return the number of records consumed, or zero to run the original command.
static uint32_t mdi_run(const dhdr *h, uint64_t r, uint64_t w) {
    const uint32_t id = h->id, size = h->size;
    const int gpu = id == D_DRAW_IND || id == D_DRAW_IDX_IND;
    const int idx = id == D_DRAW_IDX || id == D_DRAW_IDX_IND;
    const uint32_t elem = idx ? sizeof(VkDrawIndexedIndirectCommand) : sizeof(VkDrawIndirectCommand);
    const uint8_t *p = (const uint8_t *)(h + 1);
    mdi.draws++;
    // Do not sample the next header, let alone its arguments, unless both
    // records fit in the already acquired part of the current ring segment.
    uint64_t left = RB - r % RB;
    if (left > w - r) left = w - r;
    if (size != (idx && !gpu ? 56u : 48u) || left < 2u * size) return 0;
    VkCommandBuffer cb; memcpy(&cb, p, sizeof cb);
    const dhdr *h2 = (const dhdr *)((const uint8_t *)h + size);
    if (!cb || !mdi_match(h2, id, size, cb)) return 0;
    mdi.adjacent++;
    if (atomic_load(&mdi.unsafe)) return 0;
    uint32_t limit = (uint32_t)(left / size);
    if (limit > mdi.limit) limit = mdi.limit;
    VkBuffer buf;
    VkDeviceSize off;
    uint32_t stride = elem, n = 0;
    if (gpu) {
        // Already GPU generated: only a true arithmetic sequence of single
        // draws in the same buffer. No readback and no indirect-count folds.
        VkDeviceSize next;
        memcpy(&buf, p + 8, sizeof buf); memcpy(&off, p + 16, sizeof off);
        memcpy(&next, p + size + 16, sizeof next);
        if (!buf || (off & 3) || next <= off || next - off > UINT32_MAX) return 0;
        stride = (uint32_t)(next - off);
        if (stride < elem || (stride & 3)) return 0;
        for (; n < limit; n++, p += size) {
            const dhdr *q = (const dhdr *)p - 1;
            if (!mdi_match(q, id, size, cb) || mdi_arg(p, 3) != 1 || memcmp(p + 8, &buf, sizeof buf)) break;
            VkDeviceSize pos; memcpy(&pos, p + 16, sizeof pos);
            if (pos < off || pos - off != (VkDeviceSize)n * stride || pos > UINT64_MAX - elem) break;
        }
    } else {
        // Restrict firstInstance to zero on every device. This also covers
        // dynamic vertex divisors and devices without drawIndirectFirstInstance.
        if (mdi_arg(p, idx ? 5 : 4) || mdi_arg(p + size, idx ? 5 : 4)) return 0;
        if (!mdi_slice(cb) || MDI_SLICE - mdi.used < 2u * elem) { mdi.full++; return 0; }
        if (limit > (MDI_SLICE - mdi.used) / elem) limit = (MDI_SLICE - mdi.used) / elem;
        buf = mdi.buf;
        off = mdi.base + mdi.used;
        uint8_t *dst = (uint8_t *)mdi.mem.map + off;
        for (; n < limit; n++, p += size, dst += elem) {
            const dhdr *q = (const dhdr *)p - 1;
            if (!mdi_match(q, id, size, cb) || mdi_arg(p, idx ? 5 : 4)) break;
            if (idx) {
                VkDrawIndexedIndirectCommand a = {mdi_arg(p, 1), mdi_arg(p, 2), mdi_arg(p, 3), 0, 0};
                memcpy(&a.vertexOffset, p + 32, 4);
                memcpy(dst, &a, sizeof a);
            } else {
                VkDrawIndirectCommand a = {mdi_arg(p, 1), mdi_arg(p, 2), mdi_arg(p, 3), 0};
                memcpy(dst, &a, sizeof a);
            }
        }
    }
    if (n < 2) return 0;
    // Coherent host writes precede vks_slot_recorded() and the queue submit.
    // The GPU receives one command per original draw, in its original order.
    if (idx) R.vkCmdDrawIndexedIndirect(cb, buf, off, n, stride);
    else R.vkCmdDrawIndirect(cb, buf, off, n, stride);
    if (!gpu) mdi.used += n * elem;
    mdi.groups++; mdi.indexed += idx; mdi.gpu_groups += gpu; mdi.merged += n; mdi.draws += n - 1;
    return n;
}
