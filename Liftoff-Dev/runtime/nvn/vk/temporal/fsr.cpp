#include "fsr.h"

#include <algorithm>
#include <cmath>
#include <string>
#include <string_view>
#include <vector>

namespace liftoff {
namespace {

bool valid(const FsrFrame &frame) {
    return frame.commands &&
           std::isfinite(frame.delta_ms) && frame.delta_ms > 0 &&
           std::isfinite(frame.vertical_fov) && frame.vertical_fov > 0 &&
           std::isfinite(frame.near_plane) && frame.near_plane > 0 &&
           std::isfinite(frame.far_plane) && frame.far_plane > frame.near_plane &&
           std::isfinite(frame.view_space_to_meters) && frame.view_space_to_meters > 0 &&
           std::isfinite(frame.jitter.x) && std::isfinite(frame.jitter.y) &&
           std::isfinite(frame.motion_scale.x) && frame.motion_scale.x != 0 &&
           std::isfinite(frame.motion_scale.y) && frame.motion_scale.y != 0;
}

bool matches(FfxApiResource image, FfxApiDimensions2D size) {
    return image.resource && image.description.width == size.width && image.description.height == size.height;
}

bool matches(const FsrFrame &frame, FfxApiDimensions2D size) {
    return valid(frame) && matches(frame.depth, size) && matches(frame.motion, size);
}

constexpr bool provider_matches(std::string_view version, FsrUpscaler mode) {
    if (version.substr(0, 4) == "FSR ") version.remove_prefix(4);
    const char major = mode == FsrUpscaler::Fsr3 ? '3' : '4';
    return version.size() >= 3 && version[0] == major && version[1] == '.' &&
           version[2] >= '0' && version[2] <= '9';
}

static_assert(provider_matches("3.1.6", FsrUpscaler::Fsr3));
static_assert(provider_matches("4.1.2", FsrUpscaler::Fsr4));
static_assert(provider_matches("FSR 4.1.2 *", FsrUpscaler::Fsr4));
static_assert(!provider_matches("FSR 3.1.6 *", FsrUpscaler::Fsr4));
static_assert(!provider_matches("FSR 4.", FsrUpscaler::Fsr4));

} // namespace

Fsr::~Fsr() {
    destroy_generator();
    destroy_upscaler();
    if (loader_) FreeLibrary(loader_);
}

bool Fsr::load(const wchar_t *directory, VkDeviceContext device) {
    if (loader_ || !directory || !*directory || !device.vkDevice ||
        !device.vkPhysicalDevice || !device.vkDeviceProcAddr) return false;
    const std::wstring path = std::wstring(directory) + L"\\amd_fidelityfx_loader_vk.dll";
    loader_ = LoadLibraryExW(path.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!loader_) return false;
    create_ = reinterpret_cast<PfnFfxCreateContext>(GetProcAddress(loader_, "ffxCreateContext"));
    destroy_ = reinterpret_cast<PfnFfxDestroyContext>(GetProcAddress(loader_, "ffxDestroyContext"));
    configure_ = reinterpret_cast<PfnFfxConfigure>(GetProcAddress(loader_, "ffxConfigure"));
    query_ = reinterpret_cast<PfnFfxQuery>(GetProcAddress(loader_, "ffxQuery"));
    dispatch_ = reinterpret_cast<PfnFfxDispatch>(GetProcAddress(loader_, "ffxDispatch"));
    if (!create_ || !destroy_ || !configure_ || !query_ || !dispatch_) {
        FreeLibrary(loader_);
        loader_ = nullptr;
        return false;
    }
    backend_ = {{FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_VK}, device};
    return true;
}

uint64_t Fsr::find_upscaler_version(FsrUpscaler mode) {
    uint64_t count = 0;
    ffxQueryDescGetVersions versions{{FFX_API_QUERY_DESC_TYPE_GET_VERSIONS}, FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE,
                                    &backend_.deviceContext, &count};
    if (query_(nullptr, &versions.header) != FFX_API_RETURN_OK || !count) return 0;
    std::vector<uint64_t> ids(count);
    std::vector<const char *> names(count);
    versions.versionIds = ids.data();
    versions.versionNames = names.data();
    if (query_(nullptr, &versions.header) != FFX_API_RETURN_OK) return 0;
    for (size_t i = 0; i < std::min<size_t>(count, names.size()); i++)
        if (names[i] && provider_matches(names[i], mode)) return ids[i];
    return 0;
}

ffxReturnCode_t Fsr::create_upscaler(FsrUpscaler mode, FfxApiDimensions2D render, FfxApiDimensions2D output,
                                    FsrUpscaleInput input) {
    if (!loader_ || upscale_ || !render.width || !render.height ||
        output.width < render.width || output.height < render.height) return FFX_API_RETURN_ERROR_PARAMETER;
    const uint64_t id = find_upscaler_version(mode);
    if (!id) return FFX_API_RETURN_NO_PROVIDER;
    ffxCreateContextDescUpscaleVersion api{{FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE_VERSION, &backend_.header},
                                          FFX_UPSCALER_VERSION};
    ffxOverrideVersion provider{{FFX_API_DESC_TYPE_OVERRIDE_VERSION, &api.header}, id};
    ffxCreateContextDescUpscale desc{{FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE, &provider.header}};
    desc.flags = FFX_UPSCALE_ENABLE_DEPTH_INVERTED | FFX_UPSCALE_ENABLE_AUTO_EXPOSURE;
    if (input.hdr) desc.flags |= FFX_UPSCALE_ENABLE_HIGH_DYNAMIC_RANGE;
    if (input.infinite_depth) desc.flags |= FFX_UPSCALE_ENABLE_DEPTH_INFINITE;
    desc.maxRenderSize = render;
    desc.maxUpscaleSize = output;
    const auto result = create_(&upscale_, &desc.header, nullptr);
    if (result == FFX_API_RETURN_OK) {
        const char *selected = upscaler_version();
        if (!selected || !provider_matches(selected, mode)) {
            destroy_upscaler();
            return FFX_API_RETURN_NO_PROVIDER;
        }
        up_render_ = render;
        up_output_ = output;
    }
    return result;
}

ffxReturnCode_t Fsr::create_generator(FfxApiDimensions2D render, FfxApiDimensions2D output,
                                      FfxApiSurfaceFormat format, bool infinite_depth) {
    if (!loader_ || generate_ || !render.width || !render.height ||
        output.width < render.width || output.height < render.height) return FFX_API_RETURN_ERROR_PARAMETER;
    ffxCreateContextDescFrameGenerationVersion api{{FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATION_VERSION, &backend_.header},
                                                   FFX_FRAMEGENERATION_VERSION};
    ffxCreateContextDescFrameGeneration desc{{FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATION, &api.header}};
    desc.flags = FFX_FRAMEGENERATION_ENABLE_DEPTH_INVERTED;
    if (infinite_depth) desc.flags |= FFX_FRAMEGENERATION_ENABLE_DEPTH_INFINITE;
    desc.displaySize = output;
    desc.maxRenderSize = render;
    desc.backBufferFormat = format;
    const auto result = create_(&generate_, &desc.header, nullptr);
    if (result == FFX_API_RETURN_OK) {
        fg_render_ = render;
        fg_output_ = output;
    }
    return result;
}

const char *Fsr::version(ffxContext &context) {
    if (!context) return nullptr;
    ffxQueryGetProviderVersion result{{FFX_API_QUERY_DESC_TYPE_GET_PROVIDER_VERSION}};
    return query_(&context, &result.header) == FFX_API_RETURN_OK ? result.versionName : nullptr;
}

const char *Fsr::upscaler_version() { return version(upscale_); }
const char *Fsr::generator_version() { return version(generate_); }

ffxReturnCode_t Fsr::upscale(const FsrFrame &frame, FfxApiResource output) {
    if (!upscale_ || !matches(frame, up_render_) || !matches(frame.color, up_render_) || !matches(output, up_output_) ||
        !std::isfinite(frame.pre_exposure) || frame.pre_exposure <= 0 ||
        output.resource == frame.color.resource || output.resource == frame.depth.resource ||
        output.resource == frame.motion.resource) return FFX_API_RETURN_ERROR_PARAMETER;
    ffxDispatchDescUpscale desc{{FFX_API_DISPATCH_DESC_TYPE_UPSCALE}};
    desc.commandList = frame.commands;
    desc.color = frame.color;
    desc.depth = frame.depth;
    desc.motionVectors = frame.motion;
    desc.output = output;
    desc.jitterOffset = frame.jitter;
    desc.motionVectorScale = frame.motion_scale;
    desc.renderSize = up_render_;
    desc.upscaleSize = up_output_;
    desc.frameTimeDelta = frame.delta_ms;
    desc.preExposure = frame.pre_exposure;
    desc.reset = frame.reset;
    desc.cameraNear = frame.near_plane;
    desc.cameraFar = frame.far_plane;
    desc.cameraFovAngleVertical = frame.vertical_fov;
    desc.viewSpaceToMetersFactor = frame.view_space_to_meters;
    return dispatch_(&upscale_, &desc.header);
}

ffxReturnCode_t Fsr::generate(const FsrFrame &frame, const FsrCamera &camera,
                              FfxApiResource present_color, FfxApiResource generated) {
    if (!generate_ || !matches(frame, fg_render_) ||
        !matches(present_color, fg_output_) || !matches(generated, fg_output_) ||
        present_color.resource == generated.resource || generated.resource == frame.depth.resource ||
        generated.resource == frame.motion.resource) return FFX_API_RETURN_ERROR_PARAMETER;
    const bool reset = frame.reset || !fg_history_ || frame.id != fg_frame_id_ + 1;
    fg_history_ = false;

    ffxConfigureDescFrameGeneration cfg{{FFX_API_CONFIGURE_DESC_TYPE_FRAMEGENERATION}};
    cfg.frameGenerationEnabled = true;
    cfg.flags = FFX_FRAMEGENERATION_FLAG_NO_SWAPCHAIN_CONTEXT_NOTIFY;
    cfg.generationRect.left = 0;
    cfg.generationRect.top = 0;
    cfg.generationRect.width = fg_output_.width;
    cfg.generationRect.height = fg_output_.height;
    cfg.frameID = frame.id;
    auto result = configure_(&generate_, &cfg.header);
    if (result != FFX_API_RETURN_OK) return result;

    ffxDispatchDescFrameGenerationPrepareV2 prep{{FFX_API_DISPATCH_DESC_TYPE_FRAMEGENERATION_PREPARE_V2}};
    prep.frameID = frame.id;
    prep.commandList = frame.commands;
    prep.renderSize = fg_render_;
    prep.jitterOffset = frame.jitter;
    prep.motionVectorScale = frame.motion_scale;
    prep.frameTimeDelta = frame.delta_ms;
    prep.reset = reset;
    prep.cameraNear = frame.near_plane;
    prep.cameraFar = frame.far_plane;
    prep.cameraFovAngleVertical = frame.vertical_fov;
    prep.viewSpaceToMetersFactor = frame.view_space_to_meters;
    prep.depth = frame.depth;
    prep.motionVectors = frame.motion;
    std::copy_n(camera.position, 3, prep.cameraPosition);
    std::copy_n(camera.up, 3, prep.cameraUp);
    std::copy_n(camera.right, 3, prep.cameraRight);
    std::copy_n(camera.forward, 3, prep.cameraForward);
    result = dispatch_(&generate_, &prep.header);
    if (result != FFX_API_RETURN_OK) return result;

    ffxDispatchDescFrameGeneration desc{{FFX_API_DISPATCH_DESC_TYPE_FRAMEGENERATION}};
    desc.commandList = frame.commands;
    desc.presentColor = present_color;
    desc.outputs[0] = generated;
    desc.numGeneratedFrames = 1;
    desc.reset = reset;
    desc.backbufferTransferFunction = FFX_API_BACKBUFFER_TRANSFER_FUNCTION_SRGB;
    desc.generationRect = cfg.generationRect;
    desc.frameID = frame.id;
    result = dispatch_(&generate_, &desc.header);
    if (result == FFX_API_RETURN_OK) {
        fg_frame_id_ = frame.id;
        fg_history_ = true;
    }
    return result;
}

void Fsr::destroy_upscaler() {
    if (upscale_) destroy_(&upscale_, nullptr);
    upscale_ = nullptr;
}

void Fsr::destroy_generator() {
    if (generate_) destroy_(&generate_, nullptr);
    generate_ = nullptr;
    fg_history_ = false;
}

} // namespace liftoff
