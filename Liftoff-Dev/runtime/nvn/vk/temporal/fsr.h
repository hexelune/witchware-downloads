// Optional Windows Vulkan backend for AMD FSR SDK 2.4.
// The caller owns the device, command buffers, image layouts, and GPU lifetimes.
#pragma once

#include "vk/ffx_api_vk.h"
#include "ffx_framegeneration.h"
#include "ffx_upscale.h"

#include <windows.h>

namespace liftoff {

struct FsrFrame {
    // Per-view images. Depth is reversed. Motion is current-to-previous,
    // with jitter excluded. The scale converts it to render-resolution pixels.
    VkCommandBuffer commands;
    FfxApiResource color; // Only upscaling uses the render-resolution color and pre-exposure.
    FfxApiResource depth;
    FfxApiResource motion;
    FfxApiFloatCoords2D jitter;
    FfxApiFloatCoords2D motion_scale;
    float delta_ms;
    float near_plane;
    float far_plane;
    float vertical_fov;
    float view_space_to_meters;
    float pre_exposure;
    uint64_t id;
    bool reset;
};

struct FsrCamera {
    float position[3];
    float up[3];
    float right[3];
    float forward[3];
};

enum class FsrUpscaler { Fsr3, Fsr4 };

struct FsrUpscaleInput {
    bool hdr = false;
    bool infinite_depth = false;
};

class Fsr {
public:
    Fsr() = default;
    ~Fsr();
    Fsr(const Fsr &) = delete;
    Fsr &operator=(const Fsr &) = delete;

    // The development caller supplies the directory of a verified SDK copy.
    bool load(const wchar_t *sdk_directory, VkDeviceContext device);
    ffxReturnCode_t create_upscaler(FsrUpscaler mode, FfxApiDimensions2D render, FfxApiDimensions2D output,
                                   FsrUpscaleInput input = {});
    ffxReturnCode_t create_generator(FfxApiDimensions2D render, FfxApiDimensions2D output,
                                    FfxApiSurfaceFormat format, bool infinite_depth = false);
    const char *upscaler_version();
    const char *generator_version();

    ffxReturnCode_t upscale(const FsrFrame &frame, FfxApiResource output);
    // Generates one intermediate image from tone-mapped SDR scene color before UI.
    // The application owns pacing, input lifetimes and composition.
    ffxReturnCode_t generate(const FsrFrame &frame, const FsrCamera &camera,
                             FfxApiResource present_color, FfxApiResource generated);
    // The caller must wait for all submitted SDK work before resetting or destroying.
    void destroy_upscaler();
    void destroy_generator();

private:
    uint64_t find_upscaler_version(FsrUpscaler mode);
    const char *version(ffxContext &context);
    HMODULE loader_ = nullptr;
    PfnFfxCreateContext create_ = nullptr;
    PfnFfxDestroyContext destroy_ = nullptr;
    PfnFfxConfigure configure_ = nullptr;
    PfnFfxQuery query_ = nullptr;
    PfnFfxDispatch dispatch_ = nullptr;
    ffxCreateBackendVKDesc backend_{};
    ffxContext upscale_ = nullptr;
    ffxContext generate_ = nullptr;
    FfxApiDimensions2D up_render_{}, up_output_{};
    FfxApiDimensions2D fg_render_{}, fg_output_{};
    uint64_t fg_frame_id_ = 0;
    bool fg_history_ = false;
};

} // namespace liftoff
