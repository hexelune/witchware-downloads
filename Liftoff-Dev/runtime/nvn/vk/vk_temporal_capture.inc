// The developer supplies the view layout and resolve program from a local trace.
typedef struct {
    float projection[16], clip_to_previous[16], view_to_world[16], position[3];
    uint64_t depth, color;
    unsigned width, height;
} temporal_view_capture;

static SRWLOCK g_temporal_lock = SRWLOCK_INIT;
static _Atomic unsigned g_temporal_pending;
static unsigned g_temporal_frames;
static vkr_temporal_layout g_temporal_request, g_temporal_layout;
static temporal_view_capture g_temporal_views[2];

int vkr_temporal_capture_next(const vkr_temporal_layout *layout) {
    if (!layout || !layout->frames || layout->frames > 30 || !layout->resolve_shader ||
        layout->uniform_bytes < 64 || layout->uniform_bytes > 16384) return 0;
    const uint32_t offsets[] = {layout->rect, layout->projection, layout->clip_to_previous,
                                layout->view_to_world, layout->position};
    const uint32_t sizes[] = {24, 64, 64, 64, 12};
    for (unsigned i = 0; i < 5; i++)
        if ((offsets[i] & 3) || offsets[i] > layout->uniform_bytes - sizes[i]) return 0;
    AcquireSRWLockExclusive(&g_temporal_lock);
    g_temporal_request = *layout;
    atomic_store(&g_temporal_pending, 1);
    ReleaseSRWLockExclusive(&g_temporal_lock);
    return 1;
}

static int temporal_capture_read(uint64_t address, unsigned offset, float *out, unsigned count) {
    for (unsigned i = 0; i < count; i++) {
        uint32_t bits;
        if (!ubk_read_u32(address + offset + i * 4, &bits)) return 0;
        memcpy(out + i, &bits, sizeof bits);
        if (!isfinite(out[i])) return 0;
    }
    return 1;
}

static void temporal_capture_camera(const vks_shader *vs, const vks_shader *ps, VkViewport vp) {
    vkt_image *depth = P.di;
    if (!depth || depth->fi->vk != VK_FORMAT_D32_SFLOAT_S8_UINT || depth->samples != VK_SAMPLE_COUNT_1_BIT ||
        vp.width * 2 != depth->w || -vp.height != (float)depth->h || vp.y != (float)depth->h ||
        (vp.x != 0 && vp.x != vp.width)) return;
    temporal_view_capture *view = &g_temporal_views[vp.x != 0];
    if (view->depth) return;
    const vks_shader *stages[] = {vs, ps};
    const vkr_temporal_layout *cfg = &g_temporal_layout;
    for (int stage = 0; stage < 2; stage++) {
        const vks_shader *shader = stages[stage];
        if (!shader) continue;
        for (int i = 0; i < shader->nb; i++) {
            const vks_bind *binding = &shader->b[i];
            if (binding->kind != VKB_CBUF || binding->reg < 0 || binding->reg >= 16) continue;
            const p_bind_buf *ubo = &S->ubo[stage][binding->reg];
            if (!ubo->addr || ubo->size != cfg->uniform_bytes) continue;
            float rect[6];
            if (!temporal_capture_read(ubo->addr, cfg->rect, rect, 6) ||
                rect[0] != vp.x || rect[1] != 0 || rect[4] != vp.width || rect[5] != -vp.height) continue;
            if (!temporal_capture_read(ubo->addr, cfg->projection, view->projection, 16) ||
                !temporal_capture_read(ubo->addr, cfg->clip_to_previous, view->clip_to_previous, 16) ||
                !temporal_capture_read(ubo->addr, cfg->view_to_world, view->view_to_world, 16) ||
                !temporal_capture_read(ubo->addr, cfg->position, view->position, 3)) continue;
            view->depth = depth->serial;
            view->width = depth->w / 2;
            view->height = depth->h;
            return;
        }
    }
}

static void temporal_capture_color(const vks_shader *shader, VkViewport vp) {
    if (!shader || vkf_key(shader->key) != g_temporal_layout.resolve_shader ||
        !P.ci[0] || vp.width * 2 != P.w || -vp.height != (float)P.h || vp.y != (float)P.h ||
        (vp.x != 0 && vp.x != vp.width)) return;
    temporal_view_capture *view = &g_temporal_views[vp.x != 0];
    if (!view->depth) return;
    vkt_image *source = NULL;
    for (int i = 0; i < shader->nb; i++) {
        const vks_bind *b = &shader->b[i];
        if (b->kind != VKB_TEX && b->kind != VKB_TEX_UBO) continue;
        uint64_t handle = b->kind == VKB_TEX_UBO ? ubo_handle_word(1, b->reg, b->ubo_off) : tex_slot_h(1, (unsigned)b->reg);
        vkt_reg reg;
        if (!(handle & 0xfffff) || !vkt_reg_copy((int)(handle & 0xfffff), &reg) || reg.gone) continue;
        vkt_image *im = vkt_by_serial(reg.t.serial);
        if (!im || im->fi->vk != VK_FORMAT_R16G16B16A16_SFLOAT || im->samples != VK_SAMPLE_COUNT_1_BIT ||
            im->w != view->width * 2 || im->h != view->height) continue;
        if (source && source != im) return;
        source = im;
    }
    if (source) view->color = source->serial;
}

static int temporal_capture_dump(uint64_t frame) {
    const temporal_view_capture *views = g_temporal_views;
    const unsigned w = views[0].width, h = views[0].height;
    if (!w || !h || w > 3840 || h > 4320 || views[1].width != w || views[1].height != h) return 0;
    for (unsigned i = 0; i < 2; i++) {
        if (!views[i].color || !views[i].depth) return 0;
        const vkt_image *color = vkt_by_serial(views[i].color), *depth = vkt_by_serial(views[i].depth);
        if (!color || !depth || color->w != w * 2 || color->h != h || depth->w != w * 2 || depth->h != h)
            return 0;
    }
    const char *log_path = nxrt_log_path();
    char path[1200];
    snprintf(path, sizeof path, "%s.%llu.temporal-frame", log_path && *log_path ? log_path : "nxrt",
             (unsigned long long)frame);
    FILE *file = fopen(path, "wb");
    if (!file) return 0;
    const uint32_t header[] = {1, w, h, 2};
    int ok = fwrite(header, sizeof header, 1, file) == 1;
    uint64_t textures[4];
    unsigned count = 0;
    for (unsigned i = 0; ok && i < 2; i++) {
        const temporal_view_capture *view = &views[i];
        const uint64_t sources[] = {view->color, view->depth};
        for (unsigned s = 0; s < 2; s++) {
            unsigned j = 0;
            while (j < count && textures[j] != sources[s]) j++;
            if (j == count) textures[count++] = sources[s];
        }
        ok = fwrite(sources, sizeof sources, 1, file) == 1 &&
             fwrite(view->projection, 64, 1, file) == 1 &&
             fwrite(view->clip_to_previous, 64, 1, file) == 1 &&
             fwrite(view->view_to_world, 64, 1, file) == 1 &&
             fwrite(view->position, 12, 1, file) == 1;
    }
    if (fclose(file)) ok = 0;
    if (ok) ok = rawdump_images(frame, textures, (int)count) == (int)count;
    if (!ok) remove(path);
    return ok;
}

static void temporal_capture_frame(uint64_t frame) {
    if (g_temporal_frames) {
        const temporal_view_capture *views = g_temporal_views;
        if (temporal_capture_dump(frame))
            VKLOG("temporal capture: frame %llu, two %ux%u views", (unsigned long long)frame,
                  views[0].width, views[0].height);
        else
            VKLOG("temporal capture: frame %llu skipped, incomplete inputs (camera %d/%d, color %d/%d)",
                  (unsigned long long)frame, views[0].depth != 0, views[1].depth != 0,
                  views[0].color != 0, views[1].color != 0);
        g_temporal_frames--;
        memset(g_temporal_views, 0, sizeof g_temporal_views);
    }
    if (atomic_load(&g_temporal_pending)) {
        AcquireSRWLockExclusive(&g_temporal_lock);
        g_temporal_layout = g_temporal_request;
        g_temporal_frames = g_temporal_layout.frames;
        atomic_store(&g_temporal_pending, 0);
        ReleaseSRWLockExclusive(&g_temporal_lock);
    }
}
