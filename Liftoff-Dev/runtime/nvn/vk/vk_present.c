// The swapchain and the present thread (vk_present.h; docs/m5-vulkan.md §2.3). Behaviour follows nxnative's present queue (nvn_mtl.m present_enqueue,
// mtl_present_wait: a ticket per present, the game's acquire waits for its texture's last ticket); the Vulkan side is written from the specification.
#include "vk_present.h"
#include "vk_load_watch.h"
#include "../../lan_link.h"
#include "vk_flight.h"
#include "vk_shot.h"
#include "vk_submit.h"
#include "vk_window.h"
#include "../host/nvn_present_history.h"
#include "present_vert.h"
#include "present_frag.h"
#include "fps_glyphs.h"
#include "../../settings_choices.h"
#include <math.h>
#include <process.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

enum { PQ = 4, NFR = 3, TRING = 256, STAT_N = 300 };
typedef struct { uint64_t serial, wait_value; double period; int crop[4], has_crop, flip; uint64_t t_enq, frame; const void *native; uint64_t frame_number, submitted_tick; char *capture_path; } pq_item;
typedef struct {
    VkCommandPool pool; VkCommandBuffer cb; VkSemaphore acq; VkFence fence; VkDescriptorSet ds, ov_ds;
    VkBuffer ov_buf; vk_alloc ov_mem; int used;
    VkBuffer load_buf; vk_alloc load_mem; unsigned load_width; int load_format;
    uint64_t load_ns, load_present;
    VkBuffer probe_buf; vk_alloc probe_mem;
    uint64_t probe_frame, probe_ns, probe_serial, probe_wait;
    uint32_t probe_idx, probe_w, probe_h; int probe_format;
} frame_t;
// The FPS counter is blended into the present pass, including borderless fullscreen.
enum { OVW = 512, OVH = 128 };
typedef struct { VkImage image; VkImageView view; VkSemaphore ready; } present_image;

static struct {
    VkSurfaceKHR surf; VkSwapchainKHR sc; VkFormat fmt; VkExtent2D ext; VkPresentModeKHR mode; int want_mode;
    uint32_t nimg; present_image *images; uint32_t resize_seen; int stale;
    frame_t fr[NFR]; int fi;
    int load_enabled, load_warned; uint64_t load_next; LoadWatch load_state;
    VkPipeline pipe; VkFormat pipe_fmt; VkPipelineLayout pl; VkDescriptorSetLayout dsl; VkDescriptorPool dp; VkSampler samp;
    VkImage dummy; VkImageView dummy_view; vk_alloc dummy_mem;
    pq_item q[PQ]; uint64_t in, read, done; SRWLOCK lk; CONDITION_VARIABLE cv;
    HANDLE thread; _Atomic int stop; vkp_resolve_fn resolve;
    _Atomic uint64_t count, dropped, stall_ns;
    const void *native;
    uint64_t frame_number, native_start;
    struct { uint64_t n; double t; const void *native; NvnFrameInfo frame; } tring[TRING];
    double st_iv[STAT_N]; int st_n; uint64_t st_t0, last_t, acq_ns, src_frames, pattern_frames;
    // capture
    _Atomic int cap_want; int cap_ok, cap_w, cap_h; VkBuffer cap_buf; vk_alloc cap_mem; size_t cap_size; HANDLE cap_ev; uint32_t *cap_px;
    int upscale; float sharpness;
    int upscale_logged;
    int stretch_wide;
    int movie_box;   // the last present was a movie shown at 16:9 (logged on change)
    int ui_box;      // the last present was a menu or title on a wide picture, shown at 16:9 (logged on change)
    VkPipeline ov_pipe; VkImage ov_img; VkImageView ov_view; vk_alloc ov_mem; int ov_ready;
} g_p;
static _Atomic int g_vsync_request = -1;
static _Atomic int g_upscale_request = -1;
static _Atomic unsigned g_fps_config;   // bit 2 enables the counter, bits 0 and 1 select its corner
static struct {
    uint32_t pixels[OVW * OVH];
    uint64_t sample_ns, sample_count;
    int width, height, font_size, fps, dirty;
} g_fps;   // accessed by the present thread

void nvn_vsync_set(int enabled) {
    atomic_store(&g_vsync_request, enabled ? VKP_FIFO : VKP_IMMEDIATE);
}

int nvn_upscale_get(void) {
    int mode = atomic_load_explicit(&g_upscale_request, memory_order_relaxed);
    if (mode >= 0) return mode;
    const char *setting = getenv("NXRT_VK_UPSCALE");
    if (setting && !strcmp(setting, "fsr1")) return UPSCALE_FSR1;
    if (setting && !strcmp(setting, "standard")) return UPSCALE_STANDARD;
    return UPSCALE_SHARP;
}

void nvn_upscale_set(int mode) {
    if (settings_upscale_valid(mode))
        atomic_store_explicit(&g_upscale_request, mode, memory_order_relaxed);
}

void nvn_fps_counter_set(int enabled, int corner) {
    atomic_store(&g_fps_config, (enabled ? 4u : 0u) | ((unsigned)corner & 3));
}

static void fps_text(int fps, int size) {
    static const char chars[] = "0123456789FPS-";
    char text[24];
    if (fps < 0) snprintf(text, sizeof text, "-- FPS");
    else snprintf(text, sizeof text, "%d FPS", fps);
    int units = 1;
    for (const char *c = text; *c; c++) {
        const char *glyph = strchr(chars, *c);
        units += glyph ? fps_glyphs[glyph - chars].advance : 6;
    }
    int width = (units * size + 23) / 24 + 2, height = size + 2;
    if (width > OVW || height > OVH) { g_fps.width = 0; return; }

    static uint8_t coverage[OVW * OVH];
    memset(coverage, 0, (size_t)width * height);
    int advance = 0;
    for (const char *c = text; *c; c++) {
        const char *symbol = strchr(chars, *c);
        if (symbol) {
            unsigned glyph = (unsigned)(symbol - chars);
            int x = advance * size / 24 + 1;
            int glyph_width = (16 * size + 23) / 24;
            for (int y = 0; y < size; y++) {
                uint64_t row = fps_glyphs[glyph].rows[y * 24 / size];
                for (int col = 0; col < glyph_width && x + col < width - 1; col++) {
                    unsigned alpha = (unsigned)((row >> ((col * 24 / size) * 4)) & 15) * 17;
                    uint8_t *pixel = &coverage[(y + 1) * width + x + col];
                    if (alpha > *pixel) *pixel = (uint8_t)alpha;
                }
            }
            advance += fps_glyphs[glyph].advance;
        } else advance += 6;
    }
    for (int y = 0; y < height; y++) {
        for (int x = 0; x < width; x++) {
            unsigned ink = coverage[y * width + x], outline = 0;
            for (int dy = y > 0 ? -1 : 0; dy <= (y < height - 1); dy++) {
                for (int dx = x > 0 ? -1 : 0; dx <= (x < width - 1); dx++) {
                    unsigned neighbor = coverage[(y + dy) * width + x + dx];
                    if (neighbor > outline) outline = neighbor;
                }
            }
            unsigned alpha = ink + (outline * 140 / 255) * (255 - ink) / 255;
            g_fps.pixels[y * width + x] = alpha << 24 | ink << 16 | ink << 8 | ink;
        }
    }
    g_fps.width = width;
    g_fps.height = height;
    g_fps.dirty = 1;
}

// Reuse the counter texture while controls are held after a paired load.
// Compact 5x7 rows for "LAN WAIT", independent of the user's FPS setting.
static void draw_lan_wait(int scale) {
    static const uint8_t rows[8][7] = {
        {16,16,16,16,16,16,31}, {14,17,17,31,17,17,17}, {17,25,25,21,19,19,17}, {0},
        {17,17,17,21,21,21,10}, {14,17,17,31,17,17,17}, {31,4,4,4,4,4,31}, {31,4,4,4,4,4,4}
    };
    g_fps.width = 51 * scale;
    g_fps.height = 11 * scale;
    g_fps.font_size = -scale;
    g_fps.dirty = 1;
    for (int y = 0; y < g_fps.height; ++y) {
        for (int x = 0; x < g_fps.width; ++x) {
            int col = x / scale - 2, row = y / scale - 2;
            int ink = col >= 0 && col < 47 && row >= 0 && row < 7 &&
                      (rows[col / 6][row] & (32 >> (1 + col % 6)));
            g_fps.pixels[y * g_fps.width + x] = ink ? 0xffffffffu : 0xe0201711u;
        }
    }
}

static int fps_overlay(void) {
    if (lan_load_gate() == 2) {
        int scale = (int)g_p.ext.height / 360 + 1;
        if (scale > 8) scale = 8;
        if (!g_fps.width || g_fps.font_size != -scale) draw_lan_wait(scale);
        g_fps.sample_ns = 0;
        return 0;
    }
    unsigned config = atomic_load(&g_fps_config);
    if (!(config & 4)) {
        g_fps.sample_ns = 0;
        g_fps.width = 0;
        return -1;
    }
    uint64_t now = now_ns(), count = atomic_load(&g_p.count);
    int fps = g_fps.fps;
    if (!g_fps.sample_ns) {
        fps = -1;
        g_fps.sample_ns = now;
        g_fps.sample_count = count;
    } else if (now - g_fps.sample_ns >= 500000000) {
        double rate = (count - g_fps.sample_count) * 1e9 / (double)(now - g_fps.sample_ns);
        fps = rate > 9999 ? 9999 : (int)(rate + 0.5);
        g_fps.sample_ns = now;
        g_fps.sample_count = count;
    }
    int size = (int)g_p.ext.height / 40;
    size = size < 13 ? 13 : size > 54 ? 54 : size;
    if (!g_fps.width || fps != g_fps.fps || size != g_fps.font_size) {
        fps_text(fps, size);
        g_fps.fps = fps;
        g_fps.font_size = size;
    }
    return (int)(config & 3);
}

static uint64_t t0_ns;

static VkShaderModule shader(const uint32_t *code, size_t bytes) {
    VkShaderModuleCreateInfo ci = {VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, NULL, 0, bytes, code};
    VkShaderModule m = VK_NULL_HANDLE; vk_module(&ci, &m, "internal-present", "runtime"); return m;
}

static int make_pipeline(VkFormat fmt) {
    if (g_p.pipe && g_p.pipe_fmt == fmt) return 0;
    if (g_p.pipe) { vkDestroyPipeline(g_vk.dev, g_p.pipe, NULL); g_p.pipe = VK_NULL_HANDLE; }
    VkShaderModule vs = shader(present_vert_spv, sizeof present_vert_spv), fs = shader(present_frag_spv, sizeof present_frag_spv);
    VkPipelineShaderStageCreateInfo st[2] = {
        {VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, NULL, 0, VK_SHADER_STAGE_VERTEX_BIT, vs, "main", NULL},
        {VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, NULL, 0, VK_SHADER_STAGE_FRAGMENT_BIT, fs, "main", NULL}};
    VkPipelineVertexInputStateCreateInfo vi = {VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO};
    VkPipelineInputAssemblyStateCreateInfo ia = {VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO, NULL, 0, VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST, VK_FALSE};
    VkPipelineViewportStateCreateInfo vp = {VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO, NULL, 0, 1, NULL, 1, NULL};
    VkPipelineRasterizationStateCreateInfo rs = {VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO, NULL, 0, VK_FALSE, VK_FALSE, VK_POLYGON_MODE_FILL,
                                                 VK_CULL_MODE_NONE, VK_FRONT_FACE_COUNTER_CLOCKWISE, VK_FALSE, 0, 0, 0, 1.0f};
    VkPipelineMultisampleStateCreateInfo ms = {VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO, NULL, 0, VK_SAMPLE_COUNT_1_BIT};
    VkPipelineColorBlendAttachmentState ba = {VK_FALSE, 0, 0, 0, 0, 0, 0, 0xf};
    VkPipelineColorBlendStateCreateInfo cb = {VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO, NULL, 0, VK_FALSE, 0, 1, &ba};
    VkPipelineColorBlendAttachmentState oba = {VK_TRUE, VK_BLEND_FACTOR_ONE, VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA, VK_BLEND_OP_ADD,
                                               VK_BLEND_FACTOR_ZERO, VK_BLEND_FACTOR_ONE, VK_BLEND_OP_ADD, 0xf};
    VkPipelineColorBlendStateCreateInfo ocb = {VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO, NULL, 0, VK_FALSE, 0, 1, &oba};
    VkDynamicState dyn[2] = {VK_DYNAMIC_STATE_VIEWPORT, VK_DYNAMIC_STATE_SCISSOR};
    VkPipelineDynamicStateCreateInfo ds = {VK_STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO, NULL, 0, 2, dyn};
    VkPipelineRenderingCreateInfo ri = {VK_STRUCTURE_TYPE_PIPELINE_RENDERING_CREATE_INFO, NULL, 0, 1, &fmt, VK_FORMAT_UNDEFINED, VK_FORMAT_UNDEFINED};
    VkGraphicsPipelineCreateInfo pci = {VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO, &ri, 0, 2, st, &vi, &ia, NULL, &vp, &rs, &ms, NULL, &cb, &ds, g_p.pl,
                                        VK_NULL_HANDLE, 0, VK_NULL_HANDLE, -1};
    vkpc_use_begin(); VkResult r = vkCreateGraphicsPipelines(g_vk.dev, g_vk.pcache, 1, &pci, NULL, &g_p.pipe); vkpc_use_end();
    if (g_p.ov_pipe) { vkDestroyPipeline(g_vk.dev, g_p.ov_pipe, NULL); g_p.ov_pipe = VK_NULL_HANDLE; }
    if (r == VK_SUCCESS) {
        pci.pColorBlendState = &ocb;
        vkpc_use_begin(); VkResult ovr = vkCreateGraphicsPipelines(g_vk.dev, g_vk.pcache, 1, &pci, NULL, &g_p.ov_pipe); vkpc_use_end();
        if (ovr != VK_SUCCESS) { g_p.ov_pipe = VK_NULL_HANDLE; VKLOG("present: no overlay pipeline (the FPS counter stays hidden)"); }
    }
    void vkpc_note_created(int n); vkpc_note_created(g_p.ov_pipe ? 2 : 1);
    vkDestroyShaderModule(g_vk.dev, vs, NULL); vkDestroyShaderModule(g_vk.dev, fs, NULL);
    if (r != VK_SUCCESS) { VKRED("cannot create the present pipeline (%d)", r); return -1; }
    g_p.pipe_fmt = fmt;
    return 0;
}

static void destroy_swapchain_views(void) {
    for (uint32_t i = 0; i < g_p.nimg; i++) {
        present_image *img = &g_p.images[i];
        if (img->view) vkDestroyImageView(g_vk.dev, img->view, NULL);
        if (img->ready) vkDestroySemaphore(g_vk.dev, img->ready, NULL);
    }
    free(g_p.images); g_p.images = NULL; g_p.nimg = 0;
}

// (Re)creates the swapchain at the window's current drawable size; 0 = usable, 1 = not now (minimized, zero size), -1 = failed
static int make_swapchain(void) {
    g_p.stale = 1;
    VkSurfaceCapabilitiesKHR caps;
    VkResult r = vkGetPhysicalDeviceSurfaceCapabilitiesKHR(g_vk.pd, g_p.surf, &caps);
    if (r != VK_SUCCESS) { VKRED("cannot query window surface capabilities (%d)", r); return -1; }
    int ww, wh; vkw_pixel_size(&ww, &wh);
    VkExtent2D ext = caps.currentExtent;
    if (ext.width == 0xFFFFFFFFu) { ext.width = (uint32_t)ww; ext.height = (uint32_t)wh; }
    if (!ext.width || !ext.height || !caps.maxImageExtent.width || !caps.maxImageExtent.height) return 1;
    if (ext.width < caps.minImageExtent.width) ext.width = caps.minImageExtent.width;
    if (ext.height < caps.minImageExtent.height) ext.height = caps.minImageExtent.height;
    if (ext.width > caps.maxImageExtent.width) ext.width = caps.maxImageExtent.width;
    if (ext.height > caps.maxImageExtent.height) ext.height = caps.maxImageExtent.height;
    VkSurfaceFormatKHR format = {0};
    {
        uint32_t n = 0;
        r = vkGetPhysicalDeviceSurfaceFormatsKHR(g_vk.pd, g_p.surf, &n, NULL);
        if (r != VK_SUCCESS || !n) { VKRED("window surface reports no formats (%d)", r); return -1; }
        VkSurfaceFormatKHR *f = calloc(n, sizeof *f);
        if (!f) return -1;
        r = vkGetPhysicalDeviceSurfaceFormatsKHR(g_vk.pd, g_p.surf, &n, f);
        if (r != VK_SUCCESS || !n) { free(f); return r == VK_INCOMPLETE ? 1 : -1; }
        const VkFormat pref[] = {VK_FORMAT_B8G8R8A8_UNORM, VK_FORMAT_R8G8B8A8_UNORM, VK_FORMAT_A2B10G10R10_UNORM_PACK32};
        for (unsigned k = 0; k < sizeof pref / sizeof *pref && !format.format; k++)
            for (uint32_t i = 0; i < n; i++) if (f[i].format == pref[k] && f[i].colorSpace == VK_COLOR_SPACE_SRGB_NONLINEAR_KHR) { format = f[i]; break; }
        if (!format.format) format = f[0];
        free(f);
    }
    {
        uint32_t nm = 0;
        VkResult modes = vkGetPhysicalDeviceSurfacePresentModesKHR(g_vk.pd, g_p.surf, &nm, NULL);
        if (modes != VK_SUCCESS || !nm) return 1;
        VkPresentModeKHR *m = calloc(nm, sizeof *m);
        if (!m) return -1;
        modes = vkGetPhysicalDeviceSurfacePresentModesKHR(g_vk.pd, g_p.surf, &nm, m);
        if (modes != VK_SUCCESS) { free(m); return 1; }
        VkPresentModeKHR want = g_p.want_mode == VKP_MAILBOX ? VK_PRESENT_MODE_MAILBOX_KHR : g_p.want_mode == VKP_IMMEDIATE ? VK_PRESENT_MODE_IMMEDIATE_KHR : VK_PRESENT_MODE_FIFO_KHR;
        g_p.mode = VK_PRESENT_MODE_FIFO_KHR;
        for (uint32_t i = 0; i < nm; i++) if (m[i] == want) g_p.mode = want;
        if (g_p.mode != want) VKLOG("present mode %d not offered by the surface: FIFO", want);
        free(m);
    }
    uint32_t nimg = caps.minImageCount < 3 ? 3 : caps.minImageCount;
    if (caps.maxImageCount && nimg > caps.maxImageCount) nimg = caps.maxImageCount;
    VkImageUsageFlags usage = VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT | (caps.supportedUsageFlags & (VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT));
    VkCompositeAlphaFlagBitsKHR alpha = caps.supportedCompositeAlpha & (0u - caps.supportedCompositeAlpha);
    VkSwapchainCreateInfoKHR ci = {VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR, NULL, 0, g_p.surf, nimg, format.format, format.colorSpace, ext, 1, usage,
                                   VK_SHARING_MODE_EXCLUSIVE, 0, NULL, caps.currentTransform,
                                   alpha, g_p.mode, VK_TRUE, g_p.sc};
    VkSwapchainKHR sc = VK_NULL_HANDLE;
    // a resize: the old images and semaphores may still be in use by the last presentation, which no fence covers: let the queue drain (rare)
    AcquireSRWLockExclusive(&g_vk.qlock); vkQueueWaitIdle(g_vk.q); ReleaseSRWLockExclusive(&g_vk.qlock);
    r = vkCreateSwapchainKHR(g_vk.dev, &ci, NULL, &sc);
    destroy_swapchain_views();
    if (g_p.sc) vkDestroySwapchainKHR(g_vk.dev, g_p.sc, NULL);
    g_p.sc = VK_NULL_HANDLE;
    if (r == VK_ERROR_OUT_OF_DATE_KHR) return 1;
    if (r != VK_SUCCESS) { VKRED("vkCreateSwapchainKHR %ux%u failed (%d)", ext.width, ext.height, r); return -1; }
    g_p.sc = sc; g_p.ext = ext; g_p.fmt = format.format;
    r = vkGetSwapchainImagesKHR(g_vk.dev, sc, &nimg, NULL);
    if (r != VK_SUCCESS || !nimg) goto fail;
    VkImage *handles = calloc(nimg, sizeof *handles);
    if (!handles) goto fail;
    r = vkGetSwapchainImagesKHR(g_vk.dev, sc, &nimg, handles);
    if (r == VK_SUCCESS) g_p.images = calloc(nimg, sizeof *g_p.images);
    if (!g_p.images) { free(handles); goto fail; }
    g_p.nimg = nimg;
    for (uint32_t i = 0; i < nimg; i++) g_p.images[i].image = handles[i];
    free(handles);
    for (uint32_t i = 0; i < g_p.nimg; i++) {
        present_image *img = &g_p.images[i];
        VkImageViewCreateInfo vci = {VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, NULL, 0, img->image, VK_IMAGE_VIEW_TYPE_2D, g_p.fmt, {0},
                                     {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1}};
        r = vkCreateImageView(g_vk.dev, &vci, NULL, &img->view);
        if (r != VK_SUCCESS) goto fail;
        VkSemaphoreCreateInfo sci = {VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
        r = vkCreateSemaphore(g_vk.dev, &sci, NULL, &img->ready);
        if (r != VK_SUCCESS) goto fail;
    }
    g_p.cap_ok = (usage & VK_IMAGE_USAGE_TRANSFER_SRC_BIT) &&
        (g_p.fmt == VK_FORMAT_R8G8B8A8_UNORM || g_p.fmt == VK_FORMAT_R8G8B8A8_SRGB ||
         g_p.fmt == VK_FORMAT_B8G8R8A8_UNORM || g_p.fmt == VK_FORMAT_B8G8R8A8_SRGB ||
         g_p.fmt == VK_FORMAT_A2B10G10R10_UNORM_PACK32);
    if (make_pipeline(g_p.fmt)) goto fail;
    g_p.stale = 0;
    VKLOG("swapchain %ux%u, %u images, format %d, color space %d, %s", ext.width, ext.height, g_p.nimg, g_p.fmt, format.colorSpace,
          g_p.mode == VK_PRESENT_MODE_MAILBOX_KHR ? "mailbox" : g_p.mode == VK_PRESENT_MODE_IMMEDIATE_KHR ? "immediate" : "FIFO (vsync)");
    return 0;
fail:
    VKRED("could not initialize swapchain images or pipeline (%d)", r);
    destroy_swapchain_views(); vkDestroySwapchainKHR(g_vk.dev, g_p.sc, NULL); g_p.sc = VK_NULL_HANDLE;
    return -1;
}

static int dcmp(const void *a, const void *b) { double x = *(const double *)a, y = *(const double *)b; return x < y ? -1 : x > y; }
static void stats(uint64_t now) {
    if (g_p.last_t) { if (!g_p.st_n) g_p.st_t0 = g_p.last_t; g_p.st_iv[g_p.st_n++] = (now - g_p.last_t) / 1e6; }
    g_p.last_t = now;
    if (g_p.st_n < STAT_N) return;
    double secs = (now - g_p.st_t0) / 1e9, *v = g_p.st_iv;
    qsort(v, STAT_N, sizeof *v, dcmp);
    VKLOG("present: %llu shown (%llu dropped), %.2f per s; interval p50 %.2f / p95 %.2f / p99 %.2f / max %.2f ms; acquire %.2f ms per frame; window %ux%u; "
          "%llu game frames, %llu test pattern", (unsigned long long)atomic_load(&g_p.count), (unsigned long long)atomic_load(&g_p.dropped), STAT_N / secs,
          v[STAT_N / 2], v[STAT_N * 95 / 100], v[STAT_N * 99 / 100], v[STAT_N - 1], g_p.acq_ns / 1e6 / STAT_N, g_p.ext.width, g_p.ext.height,
          (unsigned long long)g_p.src_frames, (unsigned long long)g_p.pattern_frames);
    g_p.st_n = 0; g_p.acq_ns = 0;
}

static uint64_t guest_tick(void) {
    extern uint64_t swr_guest_ticks(void);   // the game's system counter (31.25 MHz on Switch 2)
    return swr_guest_ticks();
}

static void finish_item(uint64_t n, const pq_item *item, int result) {
    // A transient resize can invalidate both acquire attempts. Like a minimized
    // window it must retire the guest frame or ListFrameHistory waits forever.
    // Keep the drop visible to the host, without counting it as a shown frame.
    double t = result ? -1.0 : (now_ns() - t0_ns) / 1e9;
    uint64_t tick = item->frame_number && result >= 0 ? guest_tick() : 0;
    AcquireSRWLockExclusive(&g_p.lk);
    g_p.tring[n % TRING].n = n; g_p.tring[n % TRING].t = t;
    g_p.tring[n % TRING].native = item->native;
    // Vulkan supplies the time the present was accepted. Use it for both SDK display timestamps.
    g_p.tring[n % TRING].frame = (NvnFrameInfo){
        tick ? 2 : 1, item->frame_number, item->submitted_tick, tick, tick
    };
    g_p.done = n; WakeAllConditionVariable(&g_p.cv); ReleaseSRWLockExclusive(&g_p.lk);
}

uint64_t vkp_begin_frame(const void *native) {
    if (!native) return 0;
    AcquireSRWLockExclusive(&g_p.lk);
    if (g_p.native != native) {
        // The Win32 backend presents to one swapchain. A new native window starts its own history.
        g_p.native = native;
        g_p.frame_number = 0;
        g_p.native_start = g_p.in;
    }
    uint64_t number = ++g_p.frame_number;
    ReleaseSRWLockExclusive(&g_p.lk);
    return number;
}

int vkp_latest_frame(const void *native, uint64_t *number) {
    if (!native) return 0;
    AcquireSRWLockShared(&g_p.lk);
    int matches = g_p.native == native;
    if (matches) *number = g_p.frame_number;
    ReleaseSRWLockShared(&g_p.lk);
    return matches;
}

int vkp_frame_history(const void *native, NvnFrameInfo *out, int capacity) {
    if (!native) return -1;
    AcquireSRWLockShared(&g_p.lk);
    int count = -1;
    if (g_p.native == native) {
        count = out && capacity != 0 ? 0 : NVN_FRAME_HISTORY_CAPACITY;
        if (capacity > NVN_FRAME_HISTORY_CAPACITY) capacity = NVN_FRAME_HISTORY_CAPACITY;
        for (uint64_t n = g_p.done; out && n > g_p.native_start && g_p.done - n < TRING && count < capacity; --n) {
            unsigned slot = n % TRING;
            if (g_p.tring[slot].n == n && g_p.tring[slot].native == native && g_p.tring[slot].frame.number)
                out[count++] = g_p.tring[slot].frame;
        }
    }
    ReleaseSRWLockShared(&g_p.lk);
    return count;
}

// Waits on a high-resolution waitable timer (Sleep follows the system timer, 15.6 ms unless something raised it), the last 0.3 ms by yielding
static void sleep_until(uint64_t t) {
    static __thread HANDLE timer;
    if (!timer) timer = CreateWaitableTimerExW(NULL, NULL, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
    for (;;) {
        uint64_t now = now_ns();
        if (now >= t) return;
        uint64_t d = t - now;
        if (d > 600000 && timer) {
            LARGE_INTEGER due; due.QuadPart = -(LONGLONG)((d - 300000) / 100);
            if (SetWaitableTimer(timer, &due, 0, NULL, NULL, FALSE)) { WaitForSingleObject(timer, INFINITE); continue; }
        }
        if (d > 2000000) Sleep((DWORD)((d - 1500000) / 1000000)); else SwitchToThread();
    }
}

static int capture_buffer(size_t bytes) {
    if (g_p.cap_size >= bytes) return 1;
    if (g_p.cap_buf) {
        vkDestroyBuffer(g_vk.dev, g_p.cap_buf, NULL);
        vk_free_mem(&g_p.cap_mem);
        g_p.cap_buf = VK_NULL_HANDLE;
        g_p.cap_size = 0;
    }
    VkBufferCreateInfo bci = {VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, NULL, 0, bytes, VK_BUFFER_USAGE_TRANSFER_DST_BIT, VK_SHARING_MODE_EXCLUSIVE, 0, NULL};
    VkBuffer buffer;
    if (vkCreateBuffer(g_vk.dev, &bci, NULL, &buffer) != VK_SUCCESS) return 0;
    VkMemoryRequirements mr;
    vkGetBufferMemoryRequirements(g_vk.dev, buffer, &mr);
    if (vk_alloc_mem(&mr, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT, 0, &g_p.cap_mem)) {
        vkDestroyBuffer(g_vk.dev, buffer, NULL);
        return 0;
    }
    if (vkBindBufferMemory(g_vk.dev, buffer, g_p.cap_mem.mem, g_p.cap_mem.off) != VK_SUCCESS) {
        vkDestroyBuffer(g_vk.dev, buffer, NULL);
        vk_free_mem(&g_p.cap_mem);
        return 0;
    }
    g_p.cap_buf = buffer;
    g_p.cap_size = bytes;
    return 1;
}

static void capture_file(const char *path, int width, int height) {
    size_t pixels = (size_t)width * height;
    uint8_t *rgba = malloc(pixels * 4);
    int rc = -1;
    if (rgba && !vks_to_rgba8(g_p.fmt, g_p.cap_mem.map, pixels, rgba)) {
        for (size_t i = 0; i < pixels; i++) rgba[4 * i + 3] = 255;
        rc = vks_png_write(path, rgba, width, height);
    }
    free(rgba);
    VKLOG("screenshot: the window (%dx%d) %s %s", width, height, rc ? "could not be written to" : "written to", path);
}

// One present: acquire, draw the source (or the test pattern) letterboxed into the swapchain image, submit after the frame's GPU work, present
// ---------- The SwitchRECOMP startup screen (NOTICE.txt, AGPL v3 section 7(b): every game built with SwitchRecomp shows it at start) ----------
// The OpenGL renderer draws it in gpu_gl.c splash_play; this is the Vulkan renderer's: the same 1280x720 coverage image (splash_img.h), white on
// black, shown for SWR_SPLASH_SECONDS (at least 1) before the game's first picture, through the present pipeline (an R8 image whose view swizzles
// red to RGB).
#include "../../splash_img.h"
static struct { VkImage img; VkImageView view; vk_alloc mem; int on; } g_splash;
static int splash_make(void) {
    VkImageCreateInfo ic = {VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO, NULL, 0, VK_IMAGE_TYPE_2D, VK_FORMAT_R8_UNORM, {SPLASH_W, SPLASH_H, 1}, 1, 1, VK_SAMPLE_COUNT_1_BIT,
                            VK_IMAGE_TILING_OPTIMAL, VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT, VK_SHARING_MODE_EXCLUSIVE, 0, NULL, VK_IMAGE_LAYOUT_UNDEFINED};
    if (vkCreateImage(g_vk.dev, &ic, NULL, &g_splash.img) != VK_SUCCESS) return -1;
    VkMemoryRequirements mr; vkGetImageMemoryRequirements(g_vk.dev, g_splash.img, &mr);
    if (vk_alloc_mem(&mr, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, 0, &g_splash.mem)) return -1;
    vkBindImageMemory(g_vk.dev, g_splash.img, g_splash.mem.mem, g_splash.mem.off);
    VkImageViewCreateInfo vci = {VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, NULL, 0, g_splash.img, VK_IMAGE_VIEW_TYPE_2D, VK_FORMAT_R8_UNORM,
                                 {VK_COMPONENT_SWIZZLE_R, VK_COMPONENT_SWIZZLE_R, VK_COMPONENT_SWIZZLE_R, VK_COMPONENT_SWIZZLE_ONE}, {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1}};
    if (vkCreateImageView(g_vk.dev, &vci, NULL, &g_splash.view) != VK_SUCCESS) return -1;
    // the pixels through a host-visible staging buffer
    VkBufferCreateInfo bci = {VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, NULL, 0, (VkDeviceSize)SPLASH_W * SPLASH_H, VK_BUFFER_USAGE_TRANSFER_SRC_BIT, VK_SHARING_MODE_EXCLUSIVE, 0, NULL};
    VkBuffer sb; vk_alloc sm;
    if (vkCreateBuffer(g_vk.dev, &bci, NULL, &sb) != VK_SUCCESS) return -1;
    VkMemoryRequirements br; vkGetBufferMemoryRequirements(g_vk.dev, sb, &br);
    if (vk_alloc_mem(&br, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT, 0, &sm) || !sm.map) { vkDestroyBuffer(g_vk.dev, sb, NULL); return -1; }
    vkBindBufferMemory(g_vk.dev, sb, sm.mem, sm.off);
    splash_unpack((unsigned char *)sm.map);
    VkCommandBuffer cb = vk_once_begin();
    vk_image_barrier(cb, g_splash.img, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_PIPELINE_STAGE_2_NONE, 0,
                     VK_PIPELINE_STAGE_2_COPY_BIT, VK_ACCESS_2_TRANSFER_WRITE_BIT);
    VkBufferImageCopy c = {0, 0, 0, {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1}, {0, 0, 0}, {SPLASH_W, SPLASH_H, 1}};
    vkCmdCopyBufferToImage(cb, sb, g_splash.img, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &c);
    vk_image_barrier(cb, g_splash.img, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                     VK_PIPELINE_STAGE_2_COPY_BIT, VK_ACCESS_2_TRANSFER_WRITE_BIT, VK_PIPELINE_STAGE_2_FRAGMENT_SHADER_BIT, VK_ACCESS_2_SHADER_SAMPLED_READ_BIT);
    int r = vk_once_end(cb);   // waits for completion: the staging buffer can go
    vkDestroyBuffer(g_vk.dev, sb, NULL);
    return r;
}

// Read only 26 short scanlines, reusing the fence already required before
// recording another frame into this slot. No full capture or extra GPU wait.
static void load_consume(frame_t *f) {
    if (!f->load_width) return;
    LoadWatch *s = &g_p.load_state;
    int change = load_sample(s, f->load_ns, f->load_present, f->load_mem.map,
                             f->load_width, f->load_format, lan_world_enabled());
    f->load_width = 0;
    if (change) {
        lan_load_card(change);
        uint64_t stamp = change == -2 ? f->load_ns : s->first_ns;
        uint64_t frame = change == -2 ? f->load_present : s->first_present;
        VKLOG("loading card %s present %llu at %llu ms", change == 1 ? "start" : change == -1 ? "end" : "gap",
              (unsigned long long)frame, (unsigned long long)((stamp - t0_ns) / 1000000));
    }
}

// Readback buffers are private to the frame slot and coherent on the host.
static int present_readback_buffer(VkBuffer *out, vk_alloc *mem, VkDeviceSize bytes) {
    if (*out) return 1;
    VkBufferCreateInfo bc = {VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, NULL, 0, bytes,
                             VK_BUFFER_USAGE_TRANSFER_DST_BIT, VK_SHARING_MODE_EXCLUSIVE, 0, NULL};
    VkMemoryRequirements mr;
    VkBuffer buffer = VK_NULL_HANDLE;
    if (vkCreateBuffer(g_vk.dev, &bc, NULL, &buffer) != VK_SUCCESS) return 0;
    vkGetBufferMemoryRequirements(g_vk.dev, buffer, &mr);
    VkMemoryPropertyFlags visible = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
    if (vk_alloc_mem(&mr, visible | VK_MEMORY_PROPERTY_HOST_CACHED_BIT, 0, mem) &&
        vk_alloc_mem(&mr, visible, 0, mem)) {
        vkDestroyBuffer(g_vk.dev, buffer, NULL);
        return 0;
    }
    if (!mem->map || vkBindBufferMemory(g_vk.dev, buffer, mem->mem, mem->off) != VK_SUCCESS) {
        vkDestroyBuffer(g_vk.dev, buffer, NULL);
        vk_free_mem(mem);
        return 0;
    }
    *out = buffer;
    return 1;
}

static int load_prepare(frame_t *f, VkRect2D rect, uint32_t scene) {
    if (!g_p.load_enabled) return 0;
    uint64_t now = now_ns();
    if (!scene && now < g_p.load_next) return 0;
    // Once a pair is loading, narrow the exit detection delay. Other scenes
    // keep the cheap 8 Hz scan. The frame fence still determines readback time.
    g_p.load_next = now + (lan_world_enabled() && g_p.load_state.active ? 32000000ull : 125000000ull);
    unsigned w = rect.extent.width * 2 / 5;
    if (!g_p.cap_ok || w < 80 || w > LOAD_WIDTH || rect.extent.height < 180 ||
        rect.offset.x < 0 || rect.offset.y < 0 ||
        rect.offset.x + rect.extent.width > g_p.ext.width ||
        rect.offset.y + rect.extent.height > g_p.ext.height) {
        if (!g_p.load_warned) VKLOG("loading card unsupported viewport or transfer format");
        g_p.load_warned = 1;
        return 0;
    }
    if (present_readback_buffer(&f->load_buf, &f->load_mem, LOAD_WIDTH * LOAD_ROWS * 4)) return 1;
    g_p.load_enabled = 0;
    VKLOG("loading card unavailable, allocation failed");
    return 0;
}

static void load_record(frame_t *f, VkImage image, VkRect2D rect) {
    VkBufferImageCopy rows[LOAD_ROWS];
    unsigned w = rect.extent.width * 2 / 5;
    for (unsigned i = 0; i < LOAD_ROWS; ++i) {
        int32_t x = rect.offset.x + (int32_t)((rect.extent.width - w) / 2);
        int32_t y = rect.offset.y + (int32_t)load_row(rect.extent.height, i);
        rows[i] = (VkBufferImageCopy){i * w * 4, 0, 0, {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1},
                                      {x, y, 0}, {w, 1, 1}};
    }
    vkCmdCopyImageToBuffer(f->cb, image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, f->load_buf, LOAD_ROWS, rows);
    f->load_format = g_p.fmt == VK_FORMAT_A2B10G10R10_UNORM_PACK32 ? LOAD_RGB10 :
                     (g_p.fmt == VK_FORMAT_B8G8R8A8_UNORM || g_p.fmt == VK_FORMAT_B8G8R8A8_SRGB) ?
                     LOAD_BGRA8 : LOAD_RGBA8;
}


// NXRT_VK_FLICKER=1. Read 6 KiB per game frame after the final composite.
// Each side has a grid of 8 x 12 short samples. A one-to-three-frame change
// is a candidate only if the same area returns to its former brightness.
// No full screenshots, extra fence waits, or changes to the LAN detector.
enum { PROBE_X = 16, PROBE_Y = 12, PROBE_N = PROBE_X * PROBE_Y, PROBE_RUN = 8 };
typedef struct {
    uint64_t frame, ns, serial, wait;
    uint32_t idx, w, h;
    uint8_t level[PROBE_N], mean[2], dark[2];
} probe_sample;
static struct {
    int enabled, failed;
    probe_sample history[4];  // most recent first
    _Atomic uint64_t checked, black[2], flashes[2], local[2], last_sample_ns;
} g_probe;

// Also called by the normal window-close path, which stops guest threads
// without waiting for Vulkan shutdown. Only completed samples are counted.
void vkp_flicker_report(void) {
    if (!g_probe.enabled) return;
    unsigned long long count = atomic_load(&g_probe.checked);
    uint64_t last = atomic_load(&g_probe.last_sample_ns);
    VKLOG("flicker: checked L=%llu R=%llu through %.3f s; near-black frames L=%llu R=%llu; short dips L=%llu R=%llu; local dips L=%llu R=%llu",
          count, count, last ? (last - t0_ns) / 1e9 : 0.0,
          (unsigned long long)atomic_load(&g_probe.black[0]), (unsigned long long)atomic_load(&g_probe.black[1]),
          (unsigned long long)atomic_load(&g_probe.flashes[0]), (unsigned long long)atomic_load(&g_probe.flashes[1]),
          (unsigned long long)atomic_load(&g_probe.local[0]), (unsigned long long)atomic_load(&g_probe.local[1]));
}

static int probe_prepare(frame_t *f, VkRect2D rect) {
    if (g_probe.failed) return 0;
    if (!g_p.cap_ok || rect.extent.width < PROBE_X * PROBE_RUN || rect.extent.height < PROBE_Y ||
        rect.offset.x < 0 || rect.offset.y < 0 || rect.offset.x + rect.extent.width > g_p.ext.width ||
        rect.offset.y + rect.extent.height > g_p.ext.height) {
        static int warned;
        if (!warned++) VKLOG("flicker: no transfer source support or unsupported viewport, skipping samples");
        return 0;
    }
    if (present_readback_buffer(&f->probe_buf, &f->probe_mem, PROBE_N * PROBE_RUN * 4)) return 1;
    VKLOG("flicker: cannot allocate coherent readback, stopping samples");
    g_probe.failed = 1;
    return 0;
}

static void probe_record(frame_t *f, VkImage image, VkRect2D rect) {
    VkBufferImageCopy regions[PROBE_N];
    for (unsigned i = 0; i < PROBE_N; i++) {
        int x = rect.offset.x + (int)((2 * (i % PROBE_X) + 1) * rect.extent.width / (2 * PROBE_X)) - PROBE_RUN / 2;
        int y = rect.offset.y + (int)((2 * (i / PROBE_X) + 1) * rect.extent.height / (2 * PROBE_Y));
        regions[i] = (VkBufferImageCopy){i * PROBE_RUN * 4, 0, 0, {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1},
                                         {x, y, 0}, {PROBE_RUN, 1, 1}};
    }
    vkCmdCopyImageToBuffer(f->cb, image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, f->probe_buf, PROBE_N, regions);
    f->probe_format = g_p.fmt == VK_FORMAT_A2B10G10R10_UNORM_PACK32 ? LOAD_RGB10 :
                      (g_p.fmt == VK_FORMAT_B8G8R8A8_UNORM || g_p.fmt == VK_FORMAT_B8G8R8A8_SRGB) ? LOAD_BGRA8 : LOAD_RGBA8;
    f->probe_w = rect.extent.width; f->probe_h = rect.extent.height;
}

static void probe_levels(probe_sample *sample, const uint8_t *pixels, int format) {
    unsigned totals[2] = {0};
    for (unsigned i = 0; i < PROBE_N; i++) {
        unsigned sum = 0;
        for (unsigned j = 0; j < PROBE_RUN; j++, pixels += 4) {
            unsigned r = pixels[format == LOAD_BGRA8 ? 2 : 0], g = pixels[1], b = pixels[format == LOAD_BGRA8 ? 0 : 2];
            if (format == LOAD_RGB10) {
                r = (pixels[0] >> 2) | ((pixels[1] & 3u) << 6);
                g = (pixels[1] >> 4) | ((pixels[2] & 15u) << 4);
                b = (pixels[2] >> 6) | ((pixels[3] & 63u) << 2);
            }
            sum += 54 * r + 183 * g + 19 * b;
        }
        unsigned side = (i % PROBE_X) >= PROBE_X / 2;
        sample->level[i] = (uint8_t)((sum + 128 * PROBE_RUN) / (256 * PROBE_RUN));
        totals[side] += sample->level[i];
        if (sample->level[i] < 12) sample->dark[side]++;
    }
    for (int s = 0; s < 2; s++) sample->mean[s] = (uint8_t)((totals[s] + PROBE_N / 4) / (PROBE_N / 2));
}

static void probe_check(const probe_sample *after, int side) {
    if (after->mean[side] < 10 && after->dark[side] >= PROBE_N * 9 / 20) atomic_fetch_add(&g_probe.black[side], 1);
    for (int n = 1; n <= 3; n++) {
        const probe_sample *before = &g_probe.history[n], *dip = &g_probe.history[n - 1];
        if (!before->ns || after->frame != before->frame + n + 1 || after->ns - before->ns > 250000000ull ||
            before->w != after->w || before->h != after->h) break;
        int a = before->mean[side], b = dip->mean[side], c = after->mean[side];
        int broad = a >= 24 && b * 2 < a && b * 2 < c && abs(c - a) <= 12 + a / 5;
        for (int j = 0; j < n - 1 && broad; j++)
            if (g_probe.history[j].mean[side] * 2 >= a) broad = 0;
        int regions = 0, first = -1;
        for (int i = 0; i < PROBE_N; ++i) {
            if (((i % PROBE_X) >= PROBE_X / 2) != side) continue;
            int start = before->level[i];
            if (start < 48 || abs(after->level[i] - start) > 16 || dip->level[i] > 14) continue;
            int j = 0;
            while (j < n && g_probe.history[j].level[i] <= 14) j++;
            if (j != n) continue;
            if (first < 0) first = i;
            regions++;
        }
        if (!broad && !regions) continue;
        uint64_t count = broad ? atomic_fetch_add(&g_probe.flashes[side], 1) : atomic_fetch_add(&g_probe.local[side], 1);
        // Bound noise during movement. Broad drops have their own allowance.
        if (count < (broad ? 100u : 48u) || !(count % 100))
            VKLOG("flicker: %s %c t=%.3f frame=%llu duration=%d serial=%llu wait=%llu swap=%u mean=%d/%d/%d dark=%u/96 regions=%d first_xy=%d,%d sample=%d/%d/%d",
                  broad ? "half" : "local", side ? 'R' : 'L', (dip->ns - t0_ns) / 1e9,
                  (unsigned long long)dip->frame, n, (unsigned long long)dip->serial, (unsigned long long)dip->wait, dip->idx,
                  a, b, c, (unsigned)dip->dark[side], regions, first < 0 ? -1 : first % PROBE_X, first < 0 ? -1 : first / PROBE_X,
                  first < 0 ? -1 : before->level[first], first < 0 ? -1 : dip->level[first], first < 0 ? -1 : after->level[first]);
        break;
    }
}

static void probe_consume(frame_t *f) {
    if (!f->probe_ns) return;
    probe_sample sample = {.frame = f->probe_frame, .ns = f->probe_ns, .serial = f->probe_serial,
                           .wait = f->probe_wait, .idx = f->probe_idx, .w = f->probe_w, .h = f->probe_h};
    f->probe_ns = 0;
    probe_levels(&sample, f->probe_mem.map, f->probe_format);
    probe_sample *last = g_probe.history;
    if (last->frame + 1 != sample.frame || last->w != sample.w || last->h != sample.h)
        memset(g_probe.history, 0, sizeof g_probe.history);
    for (int side = 0; side < 2; side++) probe_check(&sample, side);
    memmove(last + 1, last, 3 * sizeof *last); *last = sample;
    atomic_store(&g_probe.last_sample_ns, sample.ns);
    if ((atomic_fetch_add(&g_probe.checked, 1) + 1) % 300 == 0) vkp_flicker_report();
}

static int present_one(const pq_item *it) {
    int requested_mode = atomic_load(&g_vsync_request);
    if (requested_mode >= 0 && requested_mode != g_p.want_mode) {
        g_p.want_mode = requested_mode;
        g_p.stale = 1;
    }
    if (g_p.stale || vkw_resize_serial() != g_p.resize_seen) { g_p.resize_seen = vkw_resize_serial(); int r = make_swapchain(); if (r) return r; }
    if (!g_p.sc) return 1;
    vkf_poll();
    frame_t *f = &g_p.fr[g_p.fi]; g_p.fi = (g_p.fi + 1) % NFR;
    if (f->used) {
        if (vkWaitForFences(g_vk.dev, 1, &f->fence, VK_TRUE, UINT64_MAX) != VK_SUCCESS) return -1;
        load_consume(f);
        if (g_probe.enabled) probe_consume(f);
        vkResetFences(g_vk.dev, 1, &f->fence);
    }
    uint64_t a0 = now_ns(); uint32_t idx = 0;
    VkResult r = vkAcquireNextImageKHR(g_vk.dev, g_p.sc, 250000000ull, f->acq, VK_NULL_HANDLE, &idx);
    g_p.acq_ns += now_ns() - a0;
    if (r != VK_SUCCESS && r != VK_SUBOPTIMAL_KHR) {
        f->used = 0;
        if (r == VK_ERROR_OUT_OF_DATE_KHR) { g_p.stale = 1; return 1; }
        if (r == VK_TIMEOUT || r == VK_NOT_READY) return 1;
        VKRED("cannot acquire a swapchain image (%d)", r); vk_lost("swapchain acquire", r); return -1;
    }
    if (r == VK_SUBOPTIMAL_KHR) g_p.stale = 1;
    present_image *img = &g_p.images[idx];

    vkp_source src = {0}; int have = it->serial && g_p.resolve && g_p.resolve(it->serial, &src) && src.view;
    if (!it->serial && g_splash.on) { src = (vkp_source){g_splash.view, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL, SPLASH_W, SPLASH_H}; have = 1; }
    { extern void orbitals_movie_tick(void); orbitals_movie_tick(); }   // a movie gets the 16:9 picture of the same height (orbitals_settings.c)
    float pw = have ? (float)src.w : 1920.0f, ph = have ? (float)src.h : 1080.0f, u0 = 0, v0 = 0, u1 = 1, v1 = 1;
    if (have && it->has_crop && it->crop[2] > 0 && it->crop[3] > 0) {
        u0 = it->crop[0] / pw; v0 = it->crop[1] / ph; u1 = (it->crop[0] + it->crop[2]) / pw; v1 = (it->crop[1] + it->crop[3]) / ph;
        pw = (float)it->crop[2]; ph = (float)it->crop[3];
    }
    if (it->flip && have) { float t = v0; v0 = v1; v1 = t; }   // GL's lower-left origin: the picture is stored bottom up
    float W = (float)g_p.ext.width, H = (float)g_p.ext.height, s = fminf(W / pw, H / ph), vw = floorf(pw * s + 0.5f), vh = floorf(ph * s + 0.5f);
    int stretch = have && it->serial && g_p.stretch_wide && W * ph > H * pw;
    if (stretch) { vw = W; vh = H; }
    // A full-screen movie (svc_fs.c swr_movie_playing): the game stretches it over a picture wider than 16:9; shown at 16:9, centred,
    // with black bars (NXRT_VK_MOVIE_PILLARBOX=0: as the game draws it)
    { extern int swr_movie_playing(void); static int on = -1; if (on < 0) { const char *e = getenv("NXRT_VK_MOVIE_PILLARBOX"); on = !(e && *e == '0'); }
      int movie = on && have && it->serial && pw * 9.0f > ph * 16.0f * 1.01f && swr_movie_playing();
      if (movie != g_p.movie_box) { g_p.movie_box = movie; VKLOG("present: %s", movie ? "movie shown at 16:9 (ultrawide)" : "movie over, full width again"); }
      if (movie) { float mw = floorf(vh * 16.0f / 9.0f + 0.5f); if (mw < vw) vw = mw; }
      // A menu or title on a picture wider than 16:9 (orbitals_settings.c swr_ultrawide_ui_only: no scene camera lately): the game draws it at 16:9 in the
      // middle and smears the edge pixels over the sides; the middle 16:9 is shown, centred, with black bars (NXRT_VK_UI_PILLARBOX=0: as the game draws it)
      static int ui_on = -1; if (ui_on < 0) { const char *e = getenv("NXRT_VK_UI_PILLARBOX"); ui_on = !(e && *e == '0'); }
      extern int swr_ultrawide_ui_only(void);
      int ui = ui_on && !movie && have && it->serial && !stretch && pw * 9.0f > ph * 16.0f * 1.01f && swr_ultrawide_ui_only();
      if (ui != g_p.ui_box) { g_p.ui_box = ui; VKLOG("present %llu: %s", (unsigned long long)atomic_load(&g_p.count), ui ? "menu or title on a wide picture: the middle 16:9 is shown" : "scene again: full width"); }
      if (ui) {
          float keep = ph * 16.0f / 9.0f / pw, um = u1 - u0;   // the fraction of the width that is 16:9
          float c0 = u0 + um * (1.0f - keep) * 0.5f; u1 = c0 + um * keep; u0 = c0; pw = ph * 16.0f / 9.0f;
          s = fminf(W / pw, H / ph); vw = floorf(pw * s + 0.5f); vh = floorf(ph * s + 0.5f);
      } }
    if (have && it->serial) {
        static uint32_t last_source_w, last_source_h, last_output_w, last_output_h;
        static uint64_t last_geometry_ns;
        uint64_t now = now_ns();
        if ((!last_geometry_ns || now - last_geometry_ns >= 1000000000ull) &&
            ((uint32_t)pw != last_source_w || (uint32_t)ph != last_source_h ||
             g_p.ext.width != last_output_w || g_p.ext.height != last_output_h)) {
            last_source_w = (uint32_t)pw; last_source_h = (uint32_t)ph;
            last_output_w = g_p.ext.width; last_output_h = g_p.ext.height;
            last_geometry_ns = now;
            VKLOG("present geometry: source %ux%u, viewport %.0fx%.0f, window %ux%u%s",
                  last_source_w, last_source_h, vw, vh, last_output_w, last_output_h, stretch ? " (stretched)" : "");
        }
    }
    VkViewport vp = {floorf((W - vw) / 2), floorf((H - vh) / 2), vw, vh, 0, 1};
    VkRect2D sc = {{(int32_t)vp.x, (int32_t)vp.y}, {(uint32_t)vw, (uint32_t)vh}};
    VkDescriptorImageInfo dii = {g_p.samp, have ? src.view : g_p.dummy_view, have ? src.layout : VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL};
    VkWriteDescriptorSet w = {VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, NULL, f->ds, 0, 0, 1, VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, &dii, NULL, NULL};
    vkUpdateDescriptorSets(g_vk.dev, 1, &w, 0, NULL);
    if (have) g_p.src_frames++; else g_p.pattern_frames++;

    vkResetCommandPool(g_vk.dev, f->pool, 0);
    VkCommandBufferBeginInfo bi = {VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, NULL, VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT, NULL};
    vkBeginCommandBuffer(f->cb, &bi);
    int ow = 0, oh = 0, ox = 0, oy = 0;
    int corner = it->serial && g_p.ov_pipe && g_p.ov_view && f->ov_ds && f->ov_buf ? fps_overlay() : -1;
    if (corner >= 0) {
        int margin = g_fps.font_size < 0 ? 12 : g_fps.font_size / 2;
        if ((uint32_t)(g_fps.width + 2 * margin) <= g_p.ext.width &&
            (uint32_t)(g_fps.height + 2 * margin) <= g_p.ext.height) {
            ow = g_fps.width; oh = g_fps.height;
            ox = corner & 1 ? (int)g_p.ext.width - ow - margin : margin;
            oy = corner & 2 ? (int)g_p.ext.height - oh - margin : margin;
        }
    }
    if (ow && (g_fps.dirty || !g_p.ov_ready)) {
        memcpy(f->ov_mem.map, g_fps.pixels, (size_t)ow * oh * 4);
        g_fps.dirty = 0;
        vk_image_barrier(f->cb, g_p.ov_img, VK_IMAGE_ASPECT_COLOR_BIT, g_p.ov_ready ? VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL : VK_IMAGE_LAYOUT_UNDEFINED,
                         VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_PIPELINE_STAGE_2_FRAGMENT_SHADER_BIT, VK_ACCESS_2_SHADER_SAMPLED_READ_BIT,
                         VK_PIPELINE_STAGE_2_COPY_BIT, VK_ACCESS_2_TRANSFER_WRITE_BIT);
        VkBufferImageCopy oc = {0, (uint32_t)ow, (uint32_t)oh, {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1}, {0, 0, 0}, {(uint32_t)ow, (uint32_t)oh, 1}};
        vkCmdCopyBufferToImage(f->cb, f->ov_buf, g_p.ov_img, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &oc);
        vk_image_barrier(f->cb, g_p.ov_img, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                         VK_PIPELINE_STAGE_2_COPY_BIT, VK_ACCESS_2_TRANSFER_WRITE_BIT, VK_PIPELINE_STAGE_2_FRAGMENT_SHADER_BIT, VK_ACCESS_2_SHADER_SAMPLED_READ_BIT);
        g_p.ov_ready = 1;
    }
    vk_image_barrier(f->cb, img->image, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL,
                     VK_PIPELINE_STAGE_2_COLOR_ATTACHMENT_OUTPUT_BIT, 0, VK_PIPELINE_STAGE_2_COLOR_ATTACHMENT_OUTPUT_BIT, VK_ACCESS_2_COLOR_ATTACHMENT_WRITE_BIT);
    VkRenderingAttachmentInfo ca = {VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO, NULL, img->view, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, 0, VK_NULL_HANDLE,
                                    VK_IMAGE_LAYOUT_UNDEFINED, VK_ATTACHMENT_LOAD_OP_CLEAR, VK_ATTACHMENT_STORE_OP_STORE, {{{0, 0, 0, 1}}}};
    VkRenderingInfo ri = {VK_STRUCTURE_TYPE_RENDERING_INFO, NULL, 0, {{0, 0}, g_p.ext}, 1, 0, 1, &ca, NULL, NULL};
    vkCmdBeginRendering(f->cb, &ri);
    vkCmdBindPipeline(f->cb, VK_PIPELINE_BIND_POINT_GRAPHICS, g_p.pipe);
    vkCmdSetViewport(f->cb, 0, 1, &vp); vkCmdSetScissor(f->cb, 0, 1, &sc);
    vkCmdBindDescriptorSets(f->cb, VK_PIPELINE_BIND_POINT_GRAPHICS, g_p.pl, 0, 1, &f->ds, 0, NULL);
    int upscale = atomic_load_explicit(&g_upscale_request, memory_order_relaxed);
    if (upscale >= 0 && upscale != g_p.upscale) {
        g_p.upscale = upscale;
        g_p.upscale_logged = 0;
        VKLOG("present: upscaling filter set to %s", settings_upscale_names[upscale]);
    }
    // The test pattern is mode 1 in the shader. The three filters use 0, 2 and 3.
    static const float shader_mode[UPSCALE_COUNT] = {0.0f, 2.0f, 3.0f};
    float mode = !have ? 1.0f : s > 1.01f && !stretch ? shader_mode[g_p.upscale] : 0.0f;
    if (mode == 3.0f && !g_p.upscale_logged) {
        g_p.upscale_logged = 1;
        VKLOG("present: FSR 1 EASU active, %.0fx%.0f -> %.0fx%.0f", pw, ph, vw, vh);
    }
    float pc[12] = {u0, v0, u1, v1, mode, (float)(atomic_load(&g_p.count) + 1), pw, ph, g_p.sharpness, vw, vh, 0};
    vkCmdPushConstants(f->cb, g_p.pl, VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT, 0, sizeof pc, pc);
    vkCmdDraw(f->cb, 3, 1, 0, 0);
    if (ow) {
        VkViewport ovp = {(float)ox, (float)oy, (float)ow, (float)oh, 0, 1};
        VkRect2D osc = {{ox, oy}, {(uint32_t)ow, (uint32_t)oh}};
        VkDescriptorImageInfo odi = {g_p.samp, g_p.ov_view, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL};
        VkWriteDescriptorSet ow_ = {VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, NULL, f->ov_ds, 0, 0, 1, VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, &odi, NULL, NULL};
        vkUpdateDescriptorSets(g_vk.dev, 1, &ow_, 0, NULL);
        vkCmdBindPipeline(f->cb, VK_PIPELINE_BIND_POINT_GRAPHICS, g_p.ov_pipe);
        vkCmdSetViewport(f->cb, 0, 1, &ovp); vkCmdSetScissor(f->cb, 0, 1, &osc);
        vkCmdBindDescriptorSets(f->cb, VK_PIPELINE_BIND_POINT_GRAPHICS, g_p.pl, 0, 1, &f->ov_ds, 0, NULL);
        float opc[12] = {0, 0, (float)ow / OVW, (float)oh / OVH, 4.0f, 0, (float)ow, (float)oh, 0, (float)ow, (float)oh, 0};
        vkCmdPushConstants(f->cb, g_p.pl, VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT, 0, sizeof opc, opc);
        vkCmdDraw(f->cb, 3, 1, 0, 0);
    }
    vkCmdEndRendering(f->cb);
    int sync_capture = atomic_load(&g_p.cap_want);
    int cap = (it->capture_path || sync_capture) && g_p.cap_ok && capture_buffer((size_t)g_p.ext.width * g_p.ext.height * 4);
    int fl = have && g_p.cap_ok && vkf_wants();
    uint32_t scene = g_p.load_enabled && have && it->serial ? lan_scene_probe() : 0;
    int watch = have && it->serial && load_prepare(f, sc, scene);
    int probe = g_probe.enabled && have && it->serial && probe_prepare(f, sc);
    if (cap || fl || watch || probe) {
        vk_image_barrier(f->cb, img->image, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                         VK_PIPELINE_STAGE_2_COLOR_ATTACHMENT_OUTPUT_BIT, VK_ACCESS_2_COLOR_ATTACHMENT_WRITE_BIT, VK_PIPELINE_STAGE_2_ALL_TRANSFER_BIT, VK_ACCESS_2_TRANSFER_READ_BIT);
        VkBufferImageCopy c = {0, 0, 0, {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1}, {0, 0, 0}, {g_p.ext.width, g_p.ext.height, 1}};
        if (cap) vkCmdCopyImageToBuffer(f->cb, img->image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, g_p.cap_buf, 1, &c);
        if (watch) load_record(f, img->image, sc);
        if (probe) probe_record(f, img->image, sc);
        if (fl) vkf_present(f->cb, img->image, g_p.ext, g_p.pipe_fmt, it->frame);
        vk_image_barrier(f->cb, img->image, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                         VK_PIPELINE_STAGE_2_ALL_TRANSFER_BIT, 0, VK_PIPELINE_STAGE_2_BOTTOM_OF_PIPE_BIT, 0);
    } else
        vk_image_barrier(f->cb, img->image, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                         VK_PIPELINE_STAGE_2_COLOR_ATTACHMENT_OUTPUT_BIT, VK_ACCESS_2_COLOR_ATTACHMENT_WRITE_BIT, VK_PIPELINE_STAGE_2_BOTTOM_OF_PIPE_BIT, 0);
    vkEndCommandBuffer(f->cb);

    VkSemaphoreSubmitInfo wait[2] = {{VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO, NULL, f->acq, 0, VK_PIPELINE_STAGE_2_COLOR_ATTACHMENT_OUTPUT_BIT, 0},
                                     {VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO, NULL, g_vk.tl, it->wait_value, VK_PIPELINE_STAGE_2_FRAGMENT_SHADER_BIT, 0}};
    VkSemaphoreSubmitInfo sig = {VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO, NULL, img->ready, 0, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, 0};
    VkCommandBufferSubmitInfo cbi = {VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, NULL, f->cb, 0};
    VkSubmitInfo2 si = {VK_STRUCTURE_TYPE_SUBMIT_INFO_2, NULL, 0, it->wait_value ? 2u : 1u, wait, 1, &cbi, 1, &sig};
    VkPresentInfoKHR pi = {VK_STRUCTURE_TYPE_PRESENT_INFO_KHR, NULL, 1, &img->ready, 1, &g_p.sc, &idx, NULL};
    // On one queue a wait for work behind it never ends, so the frame's value must be on the queue first: the flush in present_main can come while the frame is still being recorded or
    // committed. (Not the long-race stall in CHANGES_SWITCH2RECOMP.md: that one outlived this)
    vks_wait_submission(it->wait_value);
    AcquireSRWLockExclusive(&g_vk.qlock);
    // A fatal partial upload may leave an unsignalled value on a healthy
    // device. Never queue its consumer after the producer stopped.
    r = atomic_load(&g_vk.lost) ? VK_ERROR_DEVICE_LOST : vkQueueSubmit2(g_vk.q, 1, &si, f->fence);
    int gated = 0;
    if (r == VK_SUCCESS && scene && watch) {
        // Normal readback is several frames late. For a paired story only,
        // inspect this very image before handing it to the compositor.
        // Never hold the queue lock across a GPU or network wait.
        ReleaseSRWLockExclusive(&g_vk.qlock);
        if (vkWaitForFences(g_vk.dev, 1, &f->fence, VK_TRUE, 200000000ull) == VK_SUCCESS &&
            load_scene_visible(f->load_mem.map, sc.extent.width * 2 / 5, f->load_format))
            gated = lan_wait_scene(scene);
        AcquireSRWLockExclusive(&g_vk.qlock);
    }
    VkResult pr = r == VK_SUCCESS ? vkQueuePresentKHR(g_vk.q, &pi) : r;
    ReleaseSRWLockExclusive(&g_vk.qlock);
    if (gated && (pr == VK_SUCCESS || pr == VK_SUBOPTIMAL_KHR)) lan_scene_submitted(scene);
    f->used = r == VK_SUCCESS;
    if (r != VK_SUCCESS) { VKRED("present submit failed (%d)", r); vk_lost("a present", r); return -1; }
    if (pr == VK_ERROR_OUT_OF_DATE_KHR || pr == VK_SUBOPTIMAL_KHR) g_p.stale = 1;
    if (cap) r = vkWaitForFences(g_vk.dev, 1, &f->fence, VK_TRUE, UINT64_MAX);
    if (pr == VK_ERROR_OUT_OF_DATE_KHR) return 1;
    if (pr != VK_SUCCESS && pr != VK_SUBOPTIMAL_KHR) {
        VKRED("queue present failed (%d)", pr);
        vk_lost("a present", pr);
        return -1;
    }
    if (probe) {
        f->probe_ns = now_ns(); f->probe_frame = it->frame; f->probe_serial = it->serial;
        f->probe_wait = it->wait_value; f->probe_idx = idx;
    }
    if (watch) {
        f->load_ns = now_ns();
        f->load_present = g_p.read;
        f->load_width = sc.extent.width * 2 / 5;
    }
    if (!g_splash.on && !atomic_load(&g_p.count)) VKLOG("first game present accepted %.2f s after presentation init (source %s)", (now_ns() - t0_ns) / 1e9,
                                                     have ? "available" : "missing");
    if (sync_capture && atomic_load(&g_p.cap_want)) {
        if (cap && r == VK_SUCCESS) {
            size_t n = (size_t)g_p.ext.width * g_p.ext.height;
            g_p.cap_px = malloc(n * 4);
            if (g_p.cap_px) memcpy(g_p.cap_px, g_p.cap_mem.map, n * 4);
            g_p.cap_w = (int)g_p.ext.width; g_p.cap_h = (int)g_p.ext.height;
        }
        atomic_store(&g_p.cap_want, 0);
        SetEvent(g_p.cap_ev);
    }
    if (it->capture_path) {
        if (cap && r == VK_SUCCESS) capture_file(it->capture_path, (int)g_p.ext.width, (int)g_p.ext.height);
        else VKLOG("screenshot: window readback unavailable for %s", it->capture_path);
    }
    return 0;
}

static unsigned __stdcall present_main(void *arg) {
    (void)arg;
    SetThreadDescription(GetCurrentThread(), L"vk present");
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_HIGHEST);
    {   // the startup screen before anything else (the game's first presents wait in the queue meanwhile)
        const char *e = getenv("SWR_SPLASH_SECONDS"); double secs = e && *e ? atof(e) : 1.0; if (secs < 1.0) secs = 1.0;
        if (!splash_make()) {
            // timed from its first picture on screen (an X11 window can take a moment to map), at most 3 s more waiting for that
            g_splash.on = 1; uint64_t t0 = now_ns(), first = 0, next = t0; int n = 0;
            while (!atomic_load(&g_p.stop)) {
                uint64_t now = now_ns();
                if (first ? (double)(now - first) / 1e9 >= secs : (double)(now - t0) / 1e9 >= secs + 3.0) break;
                pq_item sp = {0}; int r = 1;
                if (vkw_is_open() && !vkw_minimized()) { r = present_one(&sp); if (r == 1) r = present_one(&sp); }
                if (!r) { n++; if (!first) first = now_ns(); }
                next += 16666667ull; sleep_until(next);
            }
            g_splash.on = 0;
            VKLOG("startup screen shown for %.1f s (%d presents, first after %.2f s)", first ? (double)(now_ns() - first) / 1e9 : 0.0, n, first ? (double)(first - t0) / 1e9 : -1.0);
        } else VKRED("the startup screen could not be made");
    }
    uint64_t last_present = 0;   // the next present slot (period pacing)
    for (;;) {
        AcquireSRWLockExclusive(&g_p.lk);
        while (g_p.read == g_p.in && !atomic_load(&g_p.stop)) SleepConditionVariableSRW(&g_p.cv, &g_p.lk, 100, 0);
        if (atomic_load(&g_p.stop) && g_p.read == g_p.in) { ReleaseSRWLockExclusive(&g_p.lk); break; }
        pq_item it = g_p.q[g_p.read % PQ]; uint64_t n = ++g_p.read;
        WakeAllConditionVariable(&g_p.cv);   // room in the queue
        ReleaseSRWLockExclusive(&g_p.lk);
        vks_flush();   // the frame's GPU work goes to the queue before its present
        static int dropping;
        int drop = !vkw_is_open() || vkw_minimized();
        if (drop != dropping) { dropping = drop; VKLOG("present: %s at present %llu", drop ? "window minimized, presents dropped from here" : "presenting again", (unsigned long long)n); }
        // Not shown, but reported to the game as shown now: Orbitals waits in nn::vi::ListFrameHistory for its frames to be displayed,
        // and with nothing displayed while the window is minimized it stopped there and aborted after 2 minutes (issue #64)
        if (drop) { free(it.capture_path); atomic_fetch_add(&g_p.dropped, 1); finish_item(n, &it, 0); continue; }
        uint64_t st = atomic_load(&g_p.stall_ns); if (st) sleep_until(now_ns() + st);
        // The game's present period on a fixed cadence: a present is not handed over before its slot (k periods after the first), so a producer that runs
        // ahead is held to the period on any display rate (FIFO then shows it at the next vsync); late frames go at once and the cadence restarts from them
        if (it.period > 0) {
            uint64_t per = (uint64_t)(it.period * 1e9), now = now_ns();
            if (!last_present || now > last_present + 2 * per) last_present = now;
            else { sleep_until(last_present - 500000); }
            last_present += per;
        }
        // Wait outside both the present queue lock and the Vulkan queue lock.
        // The LAN front end can release this even when guest threads are parked.
        uint32_t story_load = lan_before_present();
        int r = present_one(&it);
        if (r == 1) r = present_one(&it);   // the swapchain was out of date: once more at the new size
        free(it.capture_path);
        if (r) {
            if (!atomic_fetch_add(&g_p.dropped, 1))
                VKLOG("present %llu dropped (no usable swapchain: %d)", (unsigned long long)n, r);
            finish_item(n, &it, r);
            continue;
        }
        uint64_t now = now_ns();
        atomic_fetch_add(&g_p.count, 1); atomic_fetch_add(&g_vk.presents, 1);
        if (story_load) lan_after_present(story_load);
        stats(now);
        finish_item(n, &it, 0);
    }
    return 0;
}

int vkp_init(int mode) {
    t0_ns = now_ns();
    const char *probe = getenv("NXRT_VK_FLICKER");
    memset(&g_probe, 0, sizeof g_probe);
    g_probe.enabled = probe && !strcmp(probe, "1");
    if (g_probe.enabled) VKLOG("flicker: sampling both halves, 16x12 grid, 8 pixels per region, one to three frame dips");
    const char *watch = getenv("SWR_LAN_SYNC");
    const char *role = getenv("SWR_LAN_ROLE");
    g_p.load_enabled = role && (!strcmp(role, "host") || !strcmp(role, "join")) &&
                       watch && !strcmp(watch, "1");
    if (g_p.load_enabled) VKLOG("loading card detector enabled");
    InitializeSRWLock(&g_p.lk); InitializeConditionVariable(&g_p.cv);
    g_p.want_mode = mode;
    if (vkw_create_surface(g_vk.inst, &g_p.surf)) return -1;
    VkBool32 ok = VK_FALSE; vkGetPhysicalDeviceSurfaceSupportKHR(g_vk.pd, g_vk.qfam, g_p.surf, &ok);
    if (!ok) { VKRED("queue family %u cannot present to the window", g_vk.qfam); return -1; }
    // Layout, sampler, descriptors, the dummy image the test pattern binds
    VkDescriptorSetLayoutBinding b = {0, VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, 1, VK_SHADER_STAGE_FRAGMENT_BIT, NULL};
    VkDescriptorSetLayoutCreateInfo dl = {VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, NULL, 0, 1, &b};
    vkCreateDescriptorSetLayout(g_vk.dev, &dl, NULL, &g_p.dsl);
    VkPushConstantRange pcr = {VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT, 0, 48};
    g_p.upscale = nvn_upscale_get();
    const char *e = getenv("NXRT_VK_STRETCH_WIDE"); g_p.stretch_wide = e && !strcmp(e, "1");
    e = getenv("NXRT_VK_SHARPNESS"); g_p.sharpness = e && *e ? (float)atof(e) : 0.5f;
    if (g_p.sharpness < 0) g_p.sharpness = 0; else if (g_p.sharpness > 1) g_p.sharpness = 1;
    VKLOG("present: upscaling to a window larger than the picture %s", settings_upscale_names[g_p.upscale]);
    if (g_p.upscale == UPSCALE_SHARP) VKLOG("present: sharpness %.2f (NXRT_VK_SHARPNESS 0..1)", g_p.sharpness);
    VkPipelineLayoutCreateInfo pl = {VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, NULL, 0, 1, &g_p.dsl, 1, &pcr};
    vkCreatePipelineLayout(g_vk.dev, &pl, NULL, &g_p.pl);
    VkDescriptorPoolSize ps = {VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, 2 * NFR};
    VkDescriptorPoolCreateInfo dp = {VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, NULL, 0, 2 * NFR, 1, &ps};
    vkCreateDescriptorPool(g_vk.dev, &dp, NULL, &g_p.dp);
    VkSamplerCreateInfo sci = {VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO, NULL, 0, VK_FILTER_LINEAR, VK_FILTER_LINEAR, VK_SAMPLER_MIPMAP_MODE_NEAREST,
                               VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, 0, VK_FALSE, 1, VK_FALSE,
                               VK_COMPARE_OP_NEVER, 0, 0, VK_BORDER_COLOR_FLOAT_TRANSPARENT_BLACK, VK_FALSE};
    vkCreateSampler(g_vk.dev, &sci, NULL, &g_p.samp);
    VkImageCreateInfo ic = {VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO, NULL, 0, VK_IMAGE_TYPE_2D, VK_FORMAT_R8G8B8A8_UNORM, {1, 1, 1}, 1, 1, VK_SAMPLE_COUNT_1_BIT,
                            VK_IMAGE_TILING_OPTIMAL, VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT, VK_SHARING_MODE_EXCLUSIVE, 0, NULL, VK_IMAGE_LAYOUT_UNDEFINED};
    vkCreateImage(g_vk.dev, &ic, NULL, &g_p.dummy);
    VkMemoryRequirements mr; vkGetImageMemoryRequirements(g_vk.dev, g_p.dummy, &mr);
    if (vk_alloc_mem(&mr, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, 0, &g_p.dummy_mem)) return -1;
    vkBindImageMemory(g_vk.dev, g_p.dummy, g_p.dummy_mem.mem, g_p.dummy_mem.off);
    VkImageViewCreateInfo vci = {VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, NULL, 0, g_p.dummy, VK_IMAGE_VIEW_TYPE_2D, VK_FORMAT_R8G8B8A8_UNORM, {0}, {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1}};
    vkCreateImageView(g_vk.dev, &vci, NULL, &g_p.dummy_view);
    VkCommandBuffer cb = vk_once_begin();
    vk_image_barrier(cb, g_p.dummy, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_PIPELINE_STAGE_2_NONE, 0,
                     VK_PIPELINE_STAGE_2_CLEAR_BIT, VK_ACCESS_2_TRANSFER_WRITE_BIT);
    VkClearColorValue black = {{0, 0, 0, 1}}; VkImageSubresourceRange rr = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
    vkCmdClearColorImage(cb, g_p.dummy, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, &black, 1, &rr);
    vk_image_barrier(cb, g_p.dummy, VK_IMAGE_ASPECT_COLOR_BIT, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                     VK_PIPELINE_STAGE_2_CLEAR_BIT, VK_ACCESS_2_TRANSFER_WRITE_BIT, VK_PIPELINE_STAGE_2_FRAGMENT_SHADER_BIT, VK_ACCESS_2_SHADER_SAMPLED_READ_BIT);
    if (vk_once_end(cb)) return -1;
    for (int i = 0; i < NFR; i++) {
        frame_t *f = &g_p.fr[i];
        VkCommandPoolCreateInfo pci = {VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, NULL, VK_COMMAND_POOL_CREATE_TRANSIENT_BIT, g_vk.qfam};
        vkCreateCommandPool(g_vk.dev, &pci, NULL, &f->pool);
        VkCommandBufferAllocateInfo ai = {VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, NULL, f->pool, VK_COMMAND_BUFFER_LEVEL_PRIMARY, 1};
        vkAllocateCommandBuffers(g_vk.dev, &ai, &f->cb);
        VkSemaphoreCreateInfo sc = {VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO}; vkCreateSemaphore(g_vk.dev, &sc, NULL, &f->acq);
        VkFenceCreateInfo fc = {VK_STRUCTURE_TYPE_FENCE_CREATE_INFO}; vkCreateFence(g_vk.dev, &fc, NULL, &f->fence);
        VkDescriptorSetAllocateInfo da = {VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, NULL, g_p.dp, 1, &g_p.dsl};
        vkAllocateDescriptorSets(g_vk.dev, &da, &f->ds);
        if (vkAllocateDescriptorSets(g_vk.dev, &da, &f->ov_ds) != VK_SUCCESS) continue;
        VkBufferCreateInfo obi = {VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, NULL, 0, (VkDeviceSize)OVW * OVH * 4, VK_BUFFER_USAGE_TRANSFER_SRC_BIT, VK_SHARING_MODE_EXCLUSIVE, 0, NULL};
        if (vkCreateBuffer(g_vk.dev, &obi, NULL, &f->ov_buf) == VK_SUCCESS) {
            VkMemoryRequirements obr; vkGetBufferMemoryRequirements(g_vk.dev, f->ov_buf, &obr);
            if (vk_alloc_mem(&obr, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT, 0, &f->ov_mem) || !f->ov_mem.map ||
                vkBindBufferMemory(g_vk.dev, f->ov_buf, f->ov_mem.mem, f->ov_mem.off) != VK_SUCCESS) {
                vkDestroyBuffer(g_vk.dev, f->ov_buf, NULL); f->ov_buf = VK_NULL_HANDLE;
                if (f->ov_mem.mem) vk_free_mem(&f->ov_mem);
            }
        }
    }
    {   // the overlay image (uploaded when the counter text changes)
        VkImageCreateInfo oic = ic; oic.format = VK_FORMAT_B8G8R8A8_UNORM; oic.extent = (VkExtent3D){OVW, OVH, 1};
        VkMemoryRequirements omr;
        if (vkCreateImage(g_vk.dev, &oic, NULL, &g_p.ov_img) == VK_SUCCESS) {
            vkGetImageMemoryRequirements(g_vk.dev, g_p.ov_img, &omr);
            VkImageViewCreateInfo ovci = {VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, NULL, 0, g_p.ov_img, VK_IMAGE_VIEW_TYPE_2D, VK_FORMAT_B8G8R8A8_UNORM, {0},
                                          {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1}};
            if (vk_alloc_mem(&omr, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, 0, &g_p.ov_mem) ||
                vkBindImageMemory(g_vk.dev, g_p.ov_img, g_p.ov_mem.mem, g_p.ov_mem.off) != VK_SUCCESS ||
                vkCreateImageView(g_vk.dev, &ovci, NULL, &g_p.ov_view) != VK_SUCCESS) g_p.ov_view = VK_NULL_HANDLE;
        }
        if (!g_p.ov_view) VKLOG("present: no overlay image (the FPS counter stays hidden)");
    }
    g_p.resize_seen = vkw_resize_serial();
    if (make_swapchain() < 0) return -1;
    g_p.cap_ev = CreateEventW(NULL, FALSE, FALSE, NULL);
    atomic_store(&g_p.stop, 0);
    g_p.thread = (HANDLE)_beginthreadex(NULL, 0, present_main, NULL, 0, NULL);
    atomic_store(&g_vk.presenting, g_p.thread != NULL);
    return g_p.thread ? 0 : -1;
}

void vkp_shutdown(void) {
    if (!g_p.thread) return;
    vkp_flush();
    atomic_store(&g_p.stop, 1);
    AcquireSRWLockExclusive(&g_p.lk); WakeAllConditionVariable(&g_p.cv); ReleaseSRWLockExclusive(&g_p.lk);
    WaitForSingleObject(g_p.thread, 5000); CloseHandle(g_p.thread); g_p.thread = NULL; atomic_store(&g_vk.presenting, 0);
    AcquireSRWLockExclusive(&g_vk.qlock); VkResult idle = vkQueueWaitIdle(g_vk.q); ReleaseSRWLockExclusive(&g_vk.qlock);
    if (g_probe.enabled && idle == VK_SUCCESS) {
        for (int i = 0; i < NFR; i++) probe_consume(&g_p.fr[(g_p.fi + i) % NFR]);
        vkp_flicker_report();
    }
    for (int i = 0; i < NFR; i++) { frame_t *f = &g_p.fr[i]; vkDestroyCommandPool(g_vk.dev, f->pool, NULL); vkDestroySemaphore(g_vk.dev, f->acq, NULL); vkDestroyFence(g_vk.dev, f->fence, NULL);
                                    if (f->load_buf) { vkDestroyBuffer(g_vk.dev, f->load_buf, NULL); vk_free_mem(&f->load_mem); }
                                    if (f->probe_buf) { vkDestroyBuffer(g_vk.dev, f->probe_buf, NULL); vk_free_mem(&f->probe_mem); }
                                    if (f->ov_buf) { vkDestroyBuffer(g_vk.dev, f->ov_buf, NULL); vk_free_mem(&f->ov_mem); } }
    if (g_p.ov_pipe) vkDestroyPipeline(g_vk.dev, g_p.ov_pipe, NULL);
    if (g_p.ov_view) vkDestroyImageView(g_vk.dev, g_p.ov_view, NULL);
    if (g_p.ov_img) { vkDestroyImage(g_vk.dev, g_p.ov_img, NULL); vk_free_mem(&g_p.ov_mem); }
    destroy_swapchain_views();
    if (g_p.sc) vkDestroySwapchainKHR(g_vk.dev, g_p.sc, NULL);
    if (g_p.pipe) vkDestroyPipeline(g_vk.dev, g_p.pipe, NULL);
    vkDestroyPipelineLayout(g_vk.dev, g_p.pl, NULL); vkDestroyDescriptorPool(g_vk.dev, g_p.dp, NULL); vkDestroyDescriptorSetLayout(g_vk.dev, g_p.dsl, NULL);
    vkDestroySampler(g_vk.dev, g_p.samp, NULL); vkDestroyImageView(g_vk.dev, g_p.dummy_view, NULL); vkDestroyImage(g_vk.dev, g_p.dummy, NULL); vk_free_mem(&g_p.dummy_mem);
    if (g_p.cap_buf) { vkDestroyBuffer(g_vk.dev, g_p.cap_buf, NULL); vk_free_mem(&g_p.cap_mem); }
    if (g_p.surf) vkDestroySurfaceKHR(g_vk.inst, g_p.surf, NULL);
    CloseHandle(g_p.cap_ev);
    memset(&g_p, 0, sizeof g_p);
}

void vkp_set_resolver(vkp_resolve_fn fn) { g_p.resolve = fn; }


uint64_t vkp_enqueue(uint64_t serial, double period, uint64_t wait_value, const int crop[4], int flip,
                     const void *native, uint64_t frame_number, uint64_t submitted_tick, char *capture_path) {
    if (!g_p.thread) { free(capture_path); return 0; }
    AcquireSRWLockExclusive(&g_p.lk);
    while (g_p.in - g_p.read >= PQ) SleepConditionVariableSRW(&g_p.cv, &g_p.lk, 100, 0);   // only when the present thread is a whole queue behind
    pq_item *it = &g_p.q[g_p.in % PQ];
    { extern uint64_t vk_game_frame(void); memset(it, 0, sizeof *it); it->frame = vk_game_frame(); } it->serial = serial; it->period = period; it->wait_value = wait_value; it->flip = flip; it->t_enq = now_ns();
    it->native = native; it->frame_number = frame_number; it->submitted_tick = submitted_tick;
    it->capture_path = capture_path;
    if (crop) { memcpy(it->crop, crop, sizeof it->crop); it->has_crop = 1; }
    uint64_t tk = ++g_p.in;
    WakeAllConditionVariable(&g_p.cv);
    ReleaseSRWLockExclusive(&g_p.lk);
    return tk;
}
void vkp_wait(uint64_t tk) {
    if (!g_p.thread || !tk) return;
    AcquireSRWLockExclusive(&g_p.lk);
    while (g_p.done < tk && g_p.thread) SleepConditionVariableSRW(&g_p.cv, &g_p.lk, 100, 0);
    ReleaseSRWLockExclusive(&g_p.lk);
}
void vkp_flush(void) { AcquireSRWLockShared(&g_p.lk); uint64_t h = g_p.in; ReleaseSRWLockShared(&g_p.lk); vkp_wait(h); }
uint64_t vkp_count(void) { return atomic_load(&g_p.count); }
uint64_t vkp_dropped(void) { return atomic_load(&g_p.dropped); }
double vkp_presented_time(uint64_t n) {
    AcquireSRWLockShared(&g_p.lk);
    double t = g_p.tring[n % TRING].n == n ? g_p.tring[n % TRING].t : 0;
    ReleaseSRWLockShared(&g_p.lk);
    return t;
}
void vkp_set_stall(uint64_t ns) { atomic_store(&g_p.stall_ns, ns); }
void vkp_info(int *w, int *h, int *mode, VkFormat *fmt) {
    if (w) *w = (int)g_p.ext.width; if (h) *h = (int)g_p.ext.height;
    if (mode) *mode = g_p.mode == VK_PRESENT_MODE_MAILBOX_KHR ? VKP_MAILBOX : g_p.mode == VK_PRESENT_MODE_IMMEDIATE_KHR ? VKP_IMMEDIATE : VKP_FIFO;
    if (fmt) *fmt = g_p.fmt;
}
void vkp_stats_line(char *out, size_t n) {
    snprintf(out, n, "%llu presents shown, %llu dropped, window %ux%u", (unsigned long long)atomic_load(&g_p.count), (unsigned long long)atomic_load(&g_p.dropped),
             g_p.ext.width, g_p.ext.height);
}

int vkp_capture_next(uint32_t **pixels, int *w, int *h, int *bgr, uint32_t timeout_ms) {
    *pixels = NULL;
    if (!g_p.cap_ok) return -1;
    free(g_p.cap_px); g_p.cap_px = NULL;
    ResetEvent(g_p.cap_ev); atomic_store(&g_p.cap_want, 1);
    if (WaitForSingleObject(g_p.cap_ev, timeout_ms) != WAIT_OBJECT_0 || !g_p.cap_px) { atomic_store(&g_p.cap_want, 0); return -1; }
    *pixels = g_p.cap_px; g_p.cap_px = NULL; *w = g_p.cap_w; *h = g_p.cap_h; *bgr = g_p.fmt == VK_FORMAT_B8G8R8A8_UNORM;
    return 0;
}
