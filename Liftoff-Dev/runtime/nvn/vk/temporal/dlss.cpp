#include "dlss.h"

#include <string>
#include <type_traits>

namespace liftoff {

Dlss::~Dlss() {
    shutdown();
    if (loader_) FreeLibrary(loader_);
}

bool Dlss::load(const wchar_t *directory, bool frame_generation, sl::PFun_LogMessageCallback *log) {
    if (loader_ || !directory || !*directory) return false;
    const std::wstring path = std::wstring(directory) + L"\\sl.interposer.dll";
    loader_ = LoadLibraryExW(path.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!loader_) return false;
    auto init = reinterpret_cast<PFun_slInit *>(GetProcAddress(loader_, "slInit"));
    vulkan_ = reinterpret_cast<PFN_vkGetInstanceProcAddr>(GetProcAddress(loader_, "vkGetInstanceProcAddr"));
    shutdown_ = reinterpret_cast<PFun_slShutdown *>(GetProcAddress(loader_, "slShutdown"));
    supported_ = reinterpret_cast<PFun_slIsFeatureSupported *>(GetProcAddress(loader_, "slIsFeatureSupported"));
    token_ = reinterpret_cast<PFun_slGetNewFrameToken *>(GetProcAddress(loader_, "slGetNewFrameToken"));
    constants_ = reinterpret_cast<PFun_slSetConstants *>(GetProcAddress(loader_, "slSetConstants"));
    tag_ = reinterpret_cast<PFun_slSetTagForFrame *>(GetProcAddress(loader_, "slSetTagForFrame"));
    evaluate_ = reinterpret_cast<PFun_slEvaluateFeature *>(GetProcAddress(loader_, "slEvaluateFeature"));
    function_ = reinterpret_cast<PFun_slGetFeatureFunction *>(GetProcAddress(loader_, "slGetFeatureFunction"));
    free_ = reinterpret_cast<PFun_slFreeResources *>(GetProcAddress(loader_, "slFreeResources"));
    if (!init || !vulkan_ || !shutdown_ || !supported_ || !token_ || !constants_ ||
        !tag_ || !evaluate_ || !function_ || !free_) return false;
    sl::Preferences preferences{};
    const wchar_t *plugins[] = {directory};
    preferences.pathsToPlugins = plugins;
    preferences.numPathsToPlugins = 1;
    const sl::Feature features[] = {sl::kFeatureDLSS, sl::kFeatureDLSS_G, sl::kFeatureReflex, sl::kFeaturePCL};
    preferences.featuresToLoad = features;
    preferences.numFeaturesToLoad = frame_generation ? sizeof(features) / sizeof(features[0]) : 1;
    preferences.renderAPI = sl::RenderAPI::eVulkan;
    preferences.engine = sl::EngineType::eCustom;
    preferences.engineVersion = "Liftoff";
    preferences.projectId = "e6976824-7f6d-44c9-9196-11f0912b3a78";
    preferences.logMessageCallback = log;
    if (log) preferences.logLevel = sl::LogLevel::eVerbose;
    preferences.flags = sl::PreferenceFlags::eDisableCLStateTracking |
                        sl::PreferenceFlags::eUseFrameBasedResourceTagging |
                        sl::PreferenceFlags::eDisableDebugText;
    initialized_ = init(preferences, sl::kSDKVersion) == sl::Result::eOk;
    return initialized_;
}

sl::Result Dlss::supported(VkPhysicalDevice physical) const {
    return supported(sl::kFeatureDLSS, physical);
}

sl::Result Dlss::supported(sl::Feature feature, VkPhysicalDevice physical) const {
    if (!initialized_) return sl::Result::eErrorNotInitialized;
    if (!physical) return sl::Result::eErrorInvalidParameter;
    sl::AdapterInfo adapter{};
    adapter.vkPhysicalDevice = physical;
    return supported_(feature, adapter);
}

sl::Result Dlss::options(const sl::ViewportHandle &view, const sl::DLSSOptions &options) {
    if (!initialized_) return sl::Result::eErrorNotInitialized;
    void *symbol = nullptr;
    const auto result = function_(sl::kFeatureDLSS, "slDLSSSetOptions", symbol);
    if (result != sl::Result::eOk) return result;
    if (!symbol) return sl::Result::eErrorNoPlugins;
    return reinterpret_cast<PFun_slDLSSSetOptions *>(symbol)(view, options);
}

sl::Result Dlss::upscale(uint32_t frame_id, const sl::ViewportHandle &view, const sl::Constants &constants,
                        VkCommandBuffer commands, sl::Resource &color, sl::Resource &depth,
                        sl::Resource &motion, sl::Resource &output) {
    if (!initialized_) return sl::Result::eErrorNotInitialized;
    if (!commands || !color.native || !depth.native || !motion.native || !output.native ||
        color.native == output.native) return sl::Result::eErrorInvalidParameter;
    sl::FrameToken *frame = nullptr;
    auto result = begin_frame(frame_id, frame);
    if (result != sl::Result::eOk) return result;
    result = constants_(constants, *frame, view);
    if (result != sl::Result::eOk) return result;
    const sl::ResourceTag tags[] = {
        {&color, sl::kBufferTypeScalingInputColor, sl::eValidUntilEvaluate},
        {&depth, sl::kBufferTypeDepth, sl::eValidUntilEvaluate},
        {&motion, sl::kBufferTypeMotionVectors, sl::eValidUntilEvaluate},
        {&output, sl::kBufferTypeScalingOutputColor, sl::eValidUntilEvaluate},
    };
    return evaluate_upscale(*frame, view, commands, tags, 4);
}

sl::Result Dlss::upscale_tagged_frame(const sl::FrameToken &frame, const sl::ViewportHandle &view,
                                     VkCommandBuffer commands, sl::Resource &color, sl::Resource &output) {
    if (!initialized_) return sl::Result::eErrorNotInitialized;
    if (!commands || !color.native || !output.native || color.native == output.native)
        return sl::Result::eErrorInvalidParameter;
    const sl::ResourceTag tags[] = {
        {&color, sl::kBufferTypeScalingInputColor, sl::eValidUntilEvaluate},
        {&output, sl::kBufferTypeScalingOutputColor, sl::eValidUntilEvaluate},
    };
    return evaluate_upscale(frame, view, commands, tags, 2);
}

sl::Result Dlss::evaluate_upscale(const sl::FrameToken &frame, const sl::ViewportHandle &view,
                                 VkCommandBuffer commands, const sl::ResourceTag *tags, uint32_t count) {
    auto *cmd = reinterpret_cast<sl::CommandBuffer *>(commands);
    const auto result = tag_(frame, view, tags, count, cmd);
    if (result != sl::Result::eOk) return result;
    const sl::BaseStructure *parameters[] = {&view};
    return evaluate_(sl::kFeatureDLSS, frame, parameters, 1, cmd);
}

sl::Result Dlss::release(const sl::ViewportHandle &view) {
    if (!initialized_) return sl::Result::eErrorNotInitialized;
    return free_(sl::kFeatureDLSS, view);
}

sl::Result Dlss::disable(const sl::ViewportHandle &view) {
    sl::DLSSOptions off{};
    off.mode = sl::DLSSMode::eOff;
    const auto result = options(view, off);
    return result == sl::Result::eOk ? release(view) : result;
}

sl::Result Dlss::prepare_generation(VkPhysicalDevice physical) {
    auto result = supported(sl::kFeatureDLSS_G, physical);
    if (result != sl::Result::eOk) return result;
    result = supported(sl::kFeatureReflex, physical);
    if (result != sl::Result::eOk) return result;
    auto resolve = [this](sl::Feature feature, const char *name, auto *&function) {
        void *symbol = nullptr;
        const auto result = function_(feature, name, symbol);
        if (result != sl::Result::eOk) return result;
        if (!symbol) return sl::Result::eErrorNoPlugins;
        using FunctionPointer = std::remove_reference_t<decltype(function)>;
        function = reinterpret_cast<FunctionPointer>(symbol);
        return sl::Result::eOk;
    };
    result = resolve(sl::kFeatureDLSS_G, "slDLSSGGetState", generation_state_);
    if (result != sl::Result::eOk) return result;
    result = resolve(sl::kFeatureDLSS_G, "slDLSSGSetOptions", generation_options_);
    if (result != sl::Result::eOk) return result;
    result = resolve(sl::kFeatureReflex, "slReflexSleep", reflex_sleep_);
    if (result != sl::Result::eOk) return result;
    result = resolve(sl::kFeaturePCL, "slPCLSetMarker", marker_);
    if (result != sl::Result::eOk) return result;
    PFun_slReflexSetOptions *reflex_options = nullptr;
    result = resolve(sl::kFeatureReflex, "slReflexSetOptions", reflex_options);
    if (result != sl::Result::eOk) return result;
    sl::ReflexOptions reflex{};
    reflex.mode = sl::ReflexMode::eLowLatency;
    return reflex_options(reflex);
}

sl::Result Dlss::generation_state(const sl::ViewportHandle &view, sl::DLSSGState &state) const {
    if (!initialized_ || !generation_state_) return sl::Result::eErrorNotInitialized;
    return generation_state_(view, state, nullptr);
}

sl::Result Dlss::generation_options(const sl::ViewportHandle &view, uint32_t generated_frames) {
    if (!initialized_ || !generation_options_) return sl::Result::eErrorNotInitialized;
    if (generated_frames) {
        sl::DLSSGState state{};
        const auto result = generation_state(view, state);
        if (result != sl::Result::eOk) return result;
        if (generated_frames > state.numFramesToGenerateMax) return sl::Result::eErrorInvalidParameter;
    }
    sl::DLSSGOptions options{};
    if (generated_frames) {
        options.mode = sl::DLSSGMode::eOn;
        options.numFramesToGenerate = generated_frames;
    }
    return generation_options_(view, options);
}

sl::Result Dlss::begin_frame(uint32_t frame_id, sl::FrameToken *&frame) {
    if (!initialized_) return sl::Result::eErrorNotInitialized;
    frame = nullptr;
    const auto result = token_(frame, &frame_id);
    if (result != sl::Result::eOk) return result;
    return frame ? sl::Result::eOk : sl::Result::eErrorMissingInputParameter;
}

sl::Result Dlss::sleep(const sl::FrameToken &frame) {
    if (!initialized_ || !reflex_sleep_) return sl::Result::eErrorNotInitialized;
    return reflex_sleep_(frame);
}

sl::Result Dlss::mark(sl::PCLMarker marker, const sl::FrameToken &frame) {
    if (!initialized_ || !marker_) return sl::Result::eErrorNotInitialized;
    return marker_(marker, frame);
}

sl::Result Dlss::tag_generation(const sl::FrameToken &frame, const sl::ViewportHandle &view,
                                const sl::Constants &constants, VkCommandBuffer commands,
                                sl::Resource &depth, sl::Resource &motion, sl::Resource &hudless,
                                sl::Resource &ui_alpha) {
    if (!initialized_) return sl::Result::eErrorNotInitialized;
    if (!commands || !depth.native || !motion.native || !hudless.native || !ui_alpha.native)
        return sl::Result::eErrorInvalidParameter;
    const auto result = constants_(constants, frame, view);
    if (result != sl::Result::eOk) return result;
    const sl::ResourceTag tags[] = {
        {&depth, sl::kBufferTypeDepth, sl::eValidUntilPresent},
        {&motion, sl::kBufferTypeMotionVectors, sl::eValidUntilPresent},
        {&hudless, sl::kBufferTypeHUDLessColor, sl::eValidUntilPresent},
        {&ui_alpha, sl::kBufferTypeUIAlpha, sl::eValidUntilPresent},
    };
    return tag_(frame, view, tags, 4, reinterpret_cast<sl::CommandBuffer *>(commands));
}

void Dlss::shutdown() {
    if (initialized_) shutdown_();
    initialized_ = false;
}

} // namespace liftoff
