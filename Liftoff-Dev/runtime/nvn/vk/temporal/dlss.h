// Optional Windows Vulkan backend for NVIDIA Streamline.
#pragma once

#include <vulkan/vulkan.h>
#include <windows.h>
#include "sl.h"
#include "sl_dlss.h"
#include "sl_dlss_g.h"
#include "sl_pcl.h"
#include "sl_reflex.h"

namespace liftoff {

class Dlss {
public:
    Dlss() = default;
    ~Dlss();
    Dlss(const Dlss &) = delete;
    Dlss &operator=(const Dlss &) = delete;

    // Load before Vulkan device creation. The caller verifies the signed SDK.
    bool load(const wchar_t *sdk_directory, bool frame_generation = false,
              sl::PFun_LogMessageCallback *log = nullptr);
    PFN_vkGetInstanceProcAddr vulkan_loader() const { return vulkan_; }
    sl::Result supported(VkPhysicalDevice physical) const;
    sl::Result options(const sl::ViewportHandle &view, const sl::DLSSOptions &options);
    // Evaluate outside a rendering pass. The caller restores command-buffer state afterwards.
    sl::Result upscale(uint32_t frame_id, const sl::ViewportHandle &view, const sl::Constants &constants,
                       VkCommandBuffer commands, sl::Resource &color, sl::Resource &depth,
                       sl::Resource &motion, sl::Resource &output);
    sl::Result release(const sl::ViewportHandle &view);
    // At a frame boundary after submitted work stops using this viewport.
    sl::Result disable(const sl::ViewportHandle &view);
    sl::Result prepare_generation(VkPhysicalDevice physical);
    sl::Result generation_state(const sl::ViewportHandle &view, sl::DLSSGState &state) const;
    // Zero disables generation. The caller must wait for pending presents when switching modes.
    sl::Result generation_options(const sl::ViewportHandle &view, uint32_t generated_frames);
    sl::Result begin_frame(uint32_t frame_id, sl::FrameToken *&frame);
    sl::Result sleep(const sl::FrameToken &frame);
    sl::Result mark(sl::PCLMarker marker, const sl::FrameToken &frame);
    // Images must stay valid in their tagged layouts through the present.
    sl::Result tag_generation(const sl::FrameToken &frame, const sl::ViewportHandle &view,
                              const sl::Constants &constants, VkCommandBuffer commands,
                              sl::Resource &depth, sl::Resource &motion, sl::Resource &hudless,
                              sl::Resource &ui_alpha);
    // Reuse the token, depth, motion and constants already supplied to tag_generation.
    sl::Result upscale_tagged_frame(const sl::FrameToken &frame, const sl::ViewportHandle &view,
                                    VkCommandBuffer commands, sl::Resource &color, sl::Resource &output);
    // Flush GPU work before shutdown or release. Shutdown before destroying the Vulkan device.
    void shutdown();

private:
    sl::Result supported(sl::Feature feature, VkPhysicalDevice physical) const;
    sl::Result evaluate_upscale(const sl::FrameToken &frame, const sl::ViewportHandle &view,
                               VkCommandBuffer commands, const sl::ResourceTag *tags, uint32_t count);
    HMODULE loader_ = nullptr;
    PFN_vkGetInstanceProcAddr vulkan_ = nullptr;
    PFun_slShutdown *shutdown_ = nullptr;
    PFun_slIsFeatureSupported *supported_ = nullptr;
    PFun_slGetNewFrameToken *token_ = nullptr;
    PFun_slSetConstants *constants_ = nullptr;
    PFun_slSetTagForFrame *tag_ = nullptr;
    PFun_slEvaluateFeature *evaluate_ = nullptr;
    PFun_slGetFeatureFunction *function_ = nullptr;
    PFun_slFreeResources *free_ = nullptr;
    PFun_slDLSSGGetState *generation_state_ = nullptr;
    PFun_slDLSSGSetOptions *generation_options_ = nullptr;
    PFun_slReflexSleep *reflex_sleep_ = nullptr;
    PFun_slPCLSetMarker *marker_ = nullptr;
    bool initialized_ = false;
};

} // namespace liftoff
