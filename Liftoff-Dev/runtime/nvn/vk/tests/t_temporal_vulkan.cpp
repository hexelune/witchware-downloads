// Optional Windows GPU smoke test with the vendor SDKs and synthetic input frames.
// Build and run with tools/test-temporal-vulkan.ps1.
#ifdef LIFTOFF_TEST_TEMPORAL_PRESENT
#define VK_USE_PLATFORM_WIN32_KHR
#include <windows.h>
#endif
extern "C" {
#include "../vk_fn.h"
}
#include "../temporal/fsr.h"
#ifdef LIFTOFF_TEST_DLSS
#include "../temporal/dlss.h"
#endif

#include <cmath>
#include <cstddef>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <algorithm>
#include <chrono>
#include <thread>
#include <stdexcept>
#include <vector>

namespace {

void check(VkResult result, const char *what) {
    if (result != VK_SUCCESS) {
        std::fprintf(stderr, "%s: VkResult %d\n", what, result);
        throw std::runtime_error(what);
    }
}

void check_fsr(ffxReturnCode_t result, const char *what) {
    if (result != FFX_API_RETURN_OK) {
        std::fprintf(stderr, "%s: FFX result %u\n", what, result);
        throw std::runtime_error(what);
    }
}

struct Device {
    VkInstance instance{};
    VkPhysicalDevice physical{};
    VkDevice device{};
    VkQueue queue{};
    VkCommandPool pool{};
    VkCommandBuffer cmd{};
    VkSurfaceKHR surface{};
    VkPhysicalDeviceMemoryProperties memory{};
#ifdef LIFTOFF_TEST_DLSS
    liftoff::Dlss *streamline = nullptr;
#endif
    ~Device() {
        if (device) {
            vkDeviceWaitIdle(device);
#ifdef LIFTOFF_TEST_DLSS
            if (streamline) streamline->shutdown();
#endif
            if (pool) vkDestroyCommandPool(device, pool, nullptr);
            vkDestroyDevice(device, nullptr);
        }
        if (surface) vkDestroySurfaceKHR(instance, surface, nullptr);
        if (instance) vkDestroyInstance(instance, nullptr);
    }
    void start(PFN_vkGetInstanceProcAddr proxy = nullptr, bool fsr_device = false, void *window = nullptr) {
        if (proxy) {
            vkGetInstanceProcAddr = proxy;
            vkCreateInstance = reinterpret_cast<PFN_vkCreateInstance>(proxy(nullptr, "vkCreateInstance"));
        } else if (vkf_load_global()) {
            throw std::runtime_error("Vulkan loader");
        }
        if (!vkCreateInstance) throw std::runtime_error("Vulkan instance creation function");
        VkApplicationInfo app{VK_STRUCTURE_TYPE_APPLICATION_INFO};
        app.pApplicationName = "Liftoff FSR smoke test";
        app.apiVersion = VK_API_VERSION_1_3;
        VkInstanceCreateInfo info{VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO};
        info.pApplicationInfo = &app;
#ifdef LIFTOFF_TEST_TEMPORAL_PRESENT
        const char *surface_extensions[] = {VK_KHR_SURFACE_EXTENSION_NAME, VK_KHR_WIN32_SURFACE_EXTENSION_NAME};
        if (window) {
            info.enabledExtensionCount = 2;
            info.ppEnabledExtensionNames = surface_extensions;
        }
#else
        (void)window;
#endif
        check(vkCreateInstance(&info, nullptr, &instance), "vkCreateInstance");
        if (vkf_load_instance(instance)) throw std::runtime_error("Vulkan instance functions");
#ifdef LIFTOFF_TEST_TEMPORAL_PRESENT
        if (window) {
            auto create_surface = reinterpret_cast<PFN_vkCreateWin32SurfaceKHR>(
                vkGetInstanceProcAddr(instance, "vkCreateWin32SurfaceKHR"));
            if (!create_surface) throw std::runtime_error("Win32 Vulkan surface function");
            VkWin32SurfaceCreateInfoKHR surface_info{VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR};
            surface_info.hinstance = GetModuleHandleW(nullptr);
            surface_info.hwnd = static_cast<HWND>(window);
            check(create_surface(instance, &surface_info, nullptr, &surface), "vkCreateWin32SurfaceKHR");
        }
#endif
        uint32_t count = 0;
        check(vkEnumeratePhysicalDevices(instance, &count, nullptr), "Enumerate Vulkan devices");
        if (!count) throw std::runtime_error("No Vulkan GPU");
        std::vector<VkPhysicalDevice> adapters(count);
        check(vkEnumeratePhysicalDevices(instance, &count, adapters.data()), "Read Vulkan devices");
        physical = adapters.front();
        for (auto gpu : adapters) {
            VkPhysicalDeviceProperties props{};
            vkGetPhysicalDeviceProperties(gpu, &props);
            if (props.deviceType == VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU) {
                physical = gpu;
                break;
            }
        }
        VkPhysicalDeviceProperties props{};
        vkGetPhysicalDeviceProperties(physical, &props);
        std::printf("GPU %s\n", props.deviceName);
        vkGetPhysicalDeviceMemoryProperties(physical, &memory);
        vkGetPhysicalDeviceQueueFamilyProperties(physical, &count, nullptr);
        std::vector<VkQueueFamilyProperties> families(count);
        vkGetPhysicalDeviceQueueFamilyProperties(physical, &count, families.data());
        uint32_t family = 0;
        const VkQueueFlags required = VK_QUEUE_GRAPHICS_BIT | VK_QUEUE_COMPUTE_BIT;
        for (; family < count; ++family) {
            if ((families[family].queueFlags & required) != required) continue;
            if (surface) {
                VkBool32 present = VK_FALSE;
                check(vkGetPhysicalDeviceSurfaceSupportKHR(physical, family, surface, &present),
                      "Check presentation queue");
                if (!present) continue;
            }
            break;
        }
        if (family == count) throw std::runtime_error("No graphics/compute queue");
        float priority = 1.0f;
        VkDeviceQueueCreateInfo q{VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO};
        q.queueFamilyIndex = family;
        q.queueCount = 1;
        q.pQueuePriorities = &priority;
        VkPhysicalDeviceVulkan13Features f13{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES};
        VkPhysicalDeviceVulkan12Features f12{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES, &f13};
        VkPhysicalDeviceVulkan11Features f11{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_1_FEATURES, &f12};
        VkPhysicalDeviceFeatures2 features{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2, &f11};
        VkPhysicalDeviceComputeShaderDerivativesFeaturesKHR derivatives{
            VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_COMPUTE_SHADER_DERIVATIVES_FEATURES_KHR};
        const char *derivatives_extension = VK_KHR_COMPUTE_SHADER_DERIVATIVES_EXTENSION_NAME;
        if (fsr_device) {
            uint32_t extension_count = 0;
            check(vkEnumerateDeviceExtensionProperties(physical, nullptr, &extension_count, nullptr), "Count device extensions");
            std::vector<VkExtensionProperties> extensions(extension_count);
            check(vkEnumerateDeviceExtensionProperties(physical, nullptr, &extension_count, extensions.data()),
                  "Read device extensions");
            for (const auto &extension : extensions) {
                if (std::strcmp(extension.extensionName, derivatives_extension) == 0) {
                    f13.pNext = &derivatives;
                    break;
                }
            }
        }
        vkGetPhysicalDeviceFeatures2(physical, &features);
        if (!f13.synchronization2) throw std::runtime_error("Vulkan synchronization2 required");
        VkDeviceCreateInfo device_info{VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO, &features};
        device_info.queueCreateInfoCount = 1;
        device_info.pQueueCreateInfos = &q;
        const char *device_extensions[3];
        if (f13.pNext) device_extensions[device_info.enabledExtensionCount++] = derivatives_extension;
        if (surface) {
            device_extensions[device_info.enabledExtensionCount++] = VK_KHR_SWAPCHAIN_EXTENSION_NAME;
            if (proxy) {
                // Vulkan requires a present-ID extension alongside Streamline's VK_NV_low_latency2.
                device_extensions[device_info.enabledExtensionCount++] = VK_KHR_PRESENT_ID_EXTENSION_NAME;
            }
        }
        device_info.ppEnabledExtensionNames = device_extensions;
        check(vkCreateDevice(physical, &device_info, nullptr, &device), "vkCreateDevice");
        if (vkf_load_device(device)) throw std::runtime_error("Vulkan device functions");
        vkGetDeviceQueue(device, family, 0, &queue);
        VkCommandPoolCreateInfo pool_info{VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, nullptr, 0, family};
        check(vkCreateCommandPool(device, &pool_info, nullptr, &pool), "vkCreateCommandPool");
        VkCommandBufferAllocateInfo alloc{VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, nullptr, pool,
                                           VK_COMMAND_BUFFER_LEVEL_PRIMARY, 1};
        check(vkAllocateCommandBuffers(device, &alloc, &cmd), "vkAllocateCommandBuffers");
    }
    void begin() {
        check(vkResetCommandPool(device, pool, 0), "vkResetCommandPool");
        VkCommandBufferBeginInfo info{VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO};
        check(vkBeginCommandBuffer(cmd, &info), "vkBeginCommandBuffer");
    }
    void finish(VkSemaphore acquired = {}, VkSemaphore ready = {}) {
        check(vkEndCommandBuffer(cmd), "vkEndCommandBuffer");
        VkCommandBufferSubmitInfo command{VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, nullptr, cmd};
        VkSemaphoreSubmitInfo wait{VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO};
        wait.semaphore = acquired;
        wait.stageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT;
        VkSemaphoreSubmitInfo signal{VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO};
        signal.semaphore = ready;
        signal.stageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT;
        VkSubmitInfo2 submit{VK_STRUCTURE_TYPE_SUBMIT_INFO_2};
        submit.commandBufferInfoCount = 1;
        submit.pCommandBufferInfos = &command;
        if (acquired) {
            submit.waitSemaphoreInfoCount = 1;
            submit.pWaitSemaphoreInfos = &wait;
        }
        if (ready) {
            submit.signalSemaphoreInfoCount = 1;
            submit.pSignalSemaphoreInfos = &signal;
        }
        check(vkQueueSubmit2(queue, 1, &submit, VK_NULL_HANDLE), "vkQueueSubmit2");
        check(vkQueueWaitIdle(queue), "vkQueueWaitIdle");
    }
    VkDeviceMemory reserve(VkMemoryRequirements requirements, VkMemoryPropertyFlags flags) const {
        for (uint32_t i = 0; i < memory.memoryTypeCount; ++i) {
            if (!(requirements.memoryTypeBits & (1u << i)) ||
                (memory.memoryTypes[i].propertyFlags & flags) != flags) continue;
            VkMemoryAllocateInfo info{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, nullptr, requirements.size, i};
            VkDeviceMemory result;
            check(vkAllocateMemory(device, &info, nullptr, &result), "vkAllocateMemory");
            return result;
        }
        throw std::runtime_error("No suitable memory type");
    }
};

struct Image {
    Device &gpu;
    VkImage image{};
    VkImageView view{};
    VkDeviceMemory memory{};
    VkImageCreateInfo info{VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO};
    VkImageLayout layout = VK_IMAGE_LAYOUT_UNDEFINED;
    explicit Image(Device &device) : gpu(device) {}
    ~Image() {
        if (view) vkDestroyImageView(gpu.device, view, nullptr);
        if (image) vkDestroyImage(gpu.device, image, nullptr);
        if (memory) vkFreeMemory(gpu.device, memory, nullptr);
    }
    void create(VkFormat format, FfxApiDimensions2D size) {
        info.imageType = VK_IMAGE_TYPE_2D;
        info.format = format;
        info.extent = {size.width, size.height, 1};
        info.mipLevels = info.arrayLayers = 1;
        info.samples = VK_SAMPLE_COUNT_1_BIT;
        info.usage = VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT |
                     VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_STORAGE_BIT;
        check(vkCreateImage(gpu.device, &info, nullptr, &image), "vkCreateImage");
        VkMemoryRequirements req;
        vkGetImageMemoryRequirements(gpu.device, image, &req);
        memory = gpu.reserve(req, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
        check(vkBindImageMemory(gpu.device, image, memory, 0), "vkBindImageMemory");
        VkImageViewCreateInfo view_info{VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO};
        view_info.image = image;
        view_info.viewType = VK_IMAGE_VIEW_TYPE_2D;
        view_info.format = format;
        view_info.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
        check(vkCreateImageView(gpu.device, &view_info, nullptr, &view), "vkCreateImageView");
    }
    void transition(VkImageLayout next) {
        VkImageMemoryBarrier2 b{VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2};
        b.srcStageMask = b.dstStageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT;
        b.srcAccessMask = layout == VK_IMAGE_LAYOUT_UNDEFINED ? 0 : VK_ACCESS_2_MEMORY_WRITE_BIT | VK_ACCESS_2_MEMORY_READ_BIT;
        b.dstAccessMask = VK_ACCESS_2_MEMORY_WRITE_BIT | VK_ACCESS_2_MEMORY_READ_BIT;
        b.oldLayout = layout;
        b.newLayout = next;
        b.srcQueueFamilyIndex = b.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
        b.image = image;
        b.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
        VkDependencyInfo d{VK_STRUCTURE_TYPE_DEPENDENCY_INFO};
        d.imageMemoryBarrierCount = 1;
        d.pImageMemoryBarriers = &b;
        vkCmdPipelineBarrier2(gpu.cmd, &d);
        layout = next;
    }
    void clear(float r, float g, float b, float a, VkImageLayout next) {
        transition(VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL);
        VkClearColorValue c{{r, g, b, a}};
        VkImageSubresourceRange range{VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
        vkCmdClearColorImage(gpu.cmd, image, layout, &c, 1, &range);
        transition(next);
    }
    FfxApiResource resource(uint32_t state) const {
        return ffxApiGetResourceVK(reinterpret_cast<void *>(image), ffxApiGetImageResourceDescriptionVK(image, info, 0), state);
    }
#ifdef LIFTOFF_TEST_DLSS
    sl::Resource streamline_resource() const {
        sl::Resource result(sl::ResourceType::eTex2d, reinterpret_cast<void *>(image),
                            reinterpret_cast<void *>(memory), reinterpret_cast<void *>(view), layout);
        result.width = info.extent.width;
        result.height = info.extent.height;
        result.nativeFormat = info.format;
        result.mipLevels = info.mipLevels;
        result.arrayLayers = info.arrayLayers;
        result.flags = info.flags;
        result.usage = info.usage;
        return result;
    }
#endif
};

struct HostBuffer {
    Device &gpu;
    VkBuffer buffer{};
    VkDeviceMemory memory{};
    explicit HostBuffer(Device &device) : gpu(device) {}
    ~HostBuffer() {
        if (buffer) vkDestroyBuffer(gpu.device, buffer, nullptr);
        if (memory) vkFreeMemory(gpu.device, memory, nullptr);
    }
    void create(VkDeviceSize size, VkBufferUsageFlags usage) {
        VkBufferCreateInfo info{VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, nullptr, 0, size, usage};
        check(vkCreateBuffer(gpu.device, &info, nullptr, &buffer), "vkCreateBuffer");
        VkMemoryRequirements req;
        vkGetBufferMemoryRequirements(gpu.device, buffer, &req);
        memory = gpu.reserve(req, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT);
        check(vkBindBufferMemory(gpu.device, buffer, memory, 0), "vkBindBufferMemory");
    }
    VkBufferImageCopy region(const Image &image, VkDeviceSize offset) {
        VkBufferImageCopy copy{};
        copy.bufferOffset = offset;
        copy.imageSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
        copy.imageExtent = image.info.extent;
        return copy;
    }
    void read(Image &source, VkDeviceSize offset) {
        source.transition(VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);
        const auto copy = region(source, offset);
        vkCmdCopyImageToBuffer(gpu.cmd, source.image, source.layout, buffer, 1, &copy);
    }
    void upload(Image &destination, VkDeviceSize offset) {
        destination.transition(VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL);
        const auto copy = region(destination, offset);
        vkCmdCopyBufferToImage(gpu.cmd, buffer, destination.image, destination.layout, 1, &copy);
        destination.transition(VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);
    }
    unsigned char *map() {
        void *mapped;
        check(vkMapMemory(gpu.device, memory, 0, VK_WHOLE_SIZE, 0, &mapped), "vkMapMemory");
        return static_cast<unsigned char *>(mapped);
    }
    void unmap() { vkUnmapMemory(gpu.device, memory); }
};

#ifdef LIFTOFF_TEST_CAMERA_MOTION
#include "camera_motion_test.inc"
#endif

void draw_test_pattern(HostBuffer &upload, FfxApiDimensions2D size, uint64_t frame) {
    const size_t count = size_t(size.width) * size.height;
    auto *color = upload.map();
    auto *depth = reinterpret_cast<float *>(color + count * 4);
    auto *motion = depth + count;
    const uint32_t shift = 8;
    const uint32_t left = size.width / 4 + uint32_t(frame) * shift;
    for (uint32_t y = 0; y < size.height; y++) {
        for (uint32_t x = 0; x < size.width; x++) {
            const size_t pixel = size_t(y) * size.width + x;
            const bool inside = x >= left && x < left + 80 && y >= size.height / 3 && y < size.height * 2 / 3;
            const unsigned char background = ((x / 20) ^ (y / 20)) & 1 ? 60 : 90;
            color[pixel * 4] = inside ? 225 : 40;
            color[pixel * 4 + 1] = inside ? 30 : background;
            color[pixel * 4 + 2] = inside ? 25 : background;
            color[pixel * 4 + 3] = 255;
            depth[pixel] = inside ? 0.75f : 0.2f;
            motion[pixel * 2] = inside ? -float(shift) : 0;
            motion[pixel * 2 + 1] = 0;
        }
    }
    upload.unmap();
}

double marker_x(const unsigned char *rgba, FfxApiDimensions2D size) {
    uint64_t x_sum = 0;
    uint64_t count = 0;
    for (uint32_t y = 0; y < size.height; y++) for (uint32_t x = 0; x < size.width; x++) {
        const auto *pixels = rgba + (size_t(y) * size.width + x) * 4;
        if (pixels[0] > 170 && pixels[1] < 65 && pixels[2] < 65) {
            x_sum += x;
            count++;
        }
    }
    if (!count) throw std::runtime_error("The output is missing the red marker");
    return double(x_sum) / double(count);
}

void run_fsr_hdr(Device &gpu, liftoff::Fsr &fsr) {
    constexpr FfxApiDimensions2D render{480, 540}, output{960, 1080};
    constexpr auto srv = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;
    constexpr auto uav = VK_IMAGE_LAYOUT_GENERAL;
    constexpr auto read = FFX_API_RESOURCE_STATE_COMPUTE_READ;
    Image color(gpu), depth(gpu), motion(gpu), upscaled(gpu);
    color.create(VK_FORMAT_R16G16B16A16_SFLOAT, render);
    depth.create(VK_FORMAT_R32_SFLOAT, render);
    motion.create(VK_FORMAT_R32G32_SFLOAT, render);
    upscaled.create(VK_FORMAT_R16G16B16A16_SFLOAT, output);
    HostBuffer result(gpu);
    result.create(VkDeviceSize(output.width) * output.height * 8, VK_BUFFER_USAGE_TRANSFER_DST_BIT);
    check_fsr(fsr.create_upscaler(liftoff::FsrUpscaler::Fsr3, render, output, {true, true}), "Create HDR FSR");

    gpu.begin();
    color.clear(1.5f, 0.25f, 0.5f, 1, srv);
    depth.clear(0.375f, 0, 0, 0, srv);
    motion.clear(0, 0, 0, 0, srv);
    upscaled.clear(0, 0, 0, 0, uav);
    const liftoff::FsrFrame frame{gpu.cmd, color.resource(read), depth.resource(read), motion.resource(read),
                                  {0, 0}, {1, 1}, 1000.0f / 60.0f, 0.1f, 1000.0f, 1.0f, 1.0f, 1.0f, 1, true};
    check_fsr(fsr.upscale(frame, upscaled.resource(FFX_API_RESOURCE_STATE_UNORDERED_ACCESS)), "Dispatch HDR FSR");
    result.read(upscaled, 0);
    gpu.finish();

    const size_t center = (size_t(output.height / 2) * output.width + output.width / 2) * 4;
    const auto *pixels = reinterpret_cast<const uint16_t *>(result.map());
    const uint16_t red = pixels[center];
    result.unmap();
    if (red < 0x3d00 || red > 0x3f00) throw std::runtime_error("HDR FSR lost the highlight above 1.0");
    fsr.destroy_upscaler();
    std::puts("FSR HDR highlight and reversed infinite depth passed");
}

void run(Device &gpu, liftoff::Fsr &fsr, FfxApiDimensions2D render, FfxApiDimensions2D output,
         bool infinite_depth = false) {
    constexpr VkFormat color_format = VK_FORMAT_R8G8B8A8_UNORM;
    constexpr uint32_t read = FFX_API_RESOURCE_STATE_COMPUTE_READ;
    constexpr uint32_t write = FFX_API_RESOURCE_STATE_UNORDERED_ACCESS;
    Image color(gpu), depth(gpu), motion(gpu), upscaled(gpu), interpolated(gpu);
    color.create(color_format, render);
    depth.create(VK_FORMAT_R32_SFLOAT, render);
    motion.create(VK_FORMAT_R32G32_SFLOAT, render);
    upscaled.create(color_format, output);
    interpolated.create(color_format, output);
    const VkDeviceSize input_plane = VkDeviceSize(render.width) * render.height * 4;
    const VkDeviceSize output_plane = VkDeviceSize(output.width) * output.height * 4;
    HostBuffer upload(gpu), result(gpu);
    upload.create(input_plane * 4, VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
    result.create(output_plane * 2, VK_BUFFER_USAGE_TRANSFER_DST_BIT);
    check_fsr(fsr.create_upscaler(liftoff::FsrUpscaler::Fsr3, render, output, {false, infinite_depth}),
              "Create FSR upscaling context");
    check_fsr(fsr.create_generator(render, output, FFX_API_SURFACE_FORMAT_R8G8B8A8_UNORM, infinite_depth),
              "Create FSR interpolation context");
    const char *up = fsr.upscaler_version(), *fg = fsr.generator_version();
    std::printf("Rendering %ux%u -> %ux%u through FSR %s and FG %s\n",
                render.width, render.height, output.width, output.height, up ? up : "unknown", fg ? fg : "unknown");
    const liftoff::FsrCamera camera{{0, 0, 0}, {0, 1, 0}, {1, 0, 0}, {0, 0, -1}};
    constexpr auto srv = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;

    double previous_x = 0;
    for (uint64_t id = 1; id <= 9; id++) {
        if (id == 8) continue; // Drop a native frame without replacing the generator.
        const bool reset = id == 1 || id == 5;
        const bool interpolate = id != 6;
        const uint64_t position = id >= 5 ? id + 8 : id;
        if (id == 6) fsr.destroy_generator();
        if (id == 7)
            check_fsr(fsr.create_generator(render, output, FFX_API_SURFACE_FORMAT_R8G8B8A8_UNORM, infinite_depth),
                      "Re-enable frame generation");
        draw_test_pattern(upload, render, position);
        gpu.begin();
        upload.upload(color, 0);
        upload.upload(depth, input_plane);
        upload.upload(motion, input_plane * 2);
        upscaled.clear(1, 0, 1, 1, VK_IMAGE_LAYOUT_GENERAL);
        const liftoff::FsrFrame frame{gpu.cmd, color.resource(read), depth.resource(read), motion.resource(read),
                                      {0, 0}, {1, 1}, 1000.0f / 60.0f, 0.1f, 1000.0f, 1.0f, 1.0f, 1.0f,
                                      id, reset};
        check_fsr(fsr.upscale(frame, upscaled.resource(write)), "Dispatch FSR upscaling");
        if (interpolate) {
            interpolated.clear(1, 0, 1, 1, VK_IMAGE_LAYOUT_GENERAL);
            upscaled.transition(srv);
            auto generation_frame = frame;
            generation_frame.color = {};
            generation_frame.pre_exposure = 0;
            check_fsr(fsr.generate(generation_frame, camera, upscaled.resource(read), interpolated.resource(write)),
                      "Dispatch FSR interpolation");
            result.read(interpolated, output_plane);
        }
        result.read(upscaled, 0);
        gpu.finish();
        const auto pixels = result.map();
        const double current_x = marker_x(pixels, output);
        const double generated_x = interpolate ? marker_x(pixels + output_plane, output) : current_x;
        result.unmap();
        if (!interpolate) {
            const double expected = (render.width / 4.0 + position * 8 + 40) * output.width / render.width - 0.5;
            if (std::abs(current_x - expected) > 4)
                throw std::runtime_error("Upscaling changed when frame generation was disabled");
            std::printf("frame %llu marker x %.2f (framegen disabled)\n", static_cast<unsigned long long>(id), current_x);
            continue;
        }
        std::printf("frame %llu marker x %.2f (upscaled), %.2f (generated)\n",
                    static_cast<unsigned long long>(id), current_x, generated_x);
        const bool generation_reset = reset || id == 7 || id == 9;
        if (generation_reset && std::abs(generated_x - current_x) > 0.5)
            throw std::runtime_error("Frame generation kept stale history at a camera cut");
        if (!generation_reset && (previous_x + 1.0 >= generated_x || generated_x >= current_x - 1.0 ||
                                   std::abs(generated_x - (previous_x + current_x) * 0.5) > 4.0))
            throw std::runtime_error("The generated marker is not between the two native frames");
        previous_x = current_x;
    }
    fsr.destroy_generator();
    fsr.destroy_upscaler();
}

#ifdef LIFTOFF_TEST_DLSS
void check_sl(sl::Result result, const char *what) {
    if (result != sl::Result::eOk) {
        std::fprintf(stderr, "%s: Streamline result %d\n", what, static_cast<int>(result));
        throw std::runtime_error(what);
    }
}

sl::Constants dlss_constants(FfxApiDimensions2D render) {
    sl::Constants constants{};
    auto identity = sl::float4x4{{{1, 0, 0, 0}, {0, 1, 0, 0}, {0, 0, 1, 0}, {0, 0, 0, 1}}};
    constants.cameraNear = 0.1f;
    constants.cameraFar = 1000.0f;
    constants.cameraFOV = 1.0f;
    constants.cameraAspectRatio = float(render.width) / float(render.height);
    const float h = 1 / std::tan(constants.cameraFOV * 0.5f);
    const float w = h / constants.cameraAspectRatio;
    const float a = constants.cameraNear / (constants.cameraFar - constants.cameraNear);
    const float b = constants.cameraFar * a;
    constants.cameraViewToClip = {{{w, 0, 0, 0}, {0, h, 0, 0}, {0, 0, a, -1}, {0, 0, b, 0}}};
    constants.clipToCameraView = {{{1 / w, 0, 0, 0}, {0, 1 / h, 0, 0}, {0, 0, 0, 1 / b}, {0, 0, -1, a / b}}};
    constants.clipToPrevClip = identity;
    constants.prevClipToClip = identity;
    constants.clipToLensClip = identity;
    constants.jitterOffset = {0, 0};
    constants.mvecScale = {1.0f / float(render.width), 1.0f / float(render.height)};
    constants.cameraPinholeOffset = {0, 0};
    constants.cameraPos = {0, 0, 0};
    constants.cameraUp = {0, 1, 0};
    constants.cameraRight = {1, 0, 0};
    constants.cameraFwd = {0, 0, -1};
    constants.depthInverted = sl::Boolean::eTrue;
    constants.cameraMotionIncluded = sl::Boolean::eTrue;
    constants.motionVectors3D = sl::Boolean::eFalse;

    return constants;
}

void run_dlss(Device &gpu, liftoff::Dlss &dlss, FfxApiDimensions2D render, FfxApiDimensions2D output,
              uint32_t &frame_id) {
    Image color(gpu), depth(gpu), motion(gpu), upscaled(gpu);
    color.create(VK_FORMAT_R8G8B8A8_UNORM, render);
    depth.create(VK_FORMAT_R32_SFLOAT, render);
    motion.create(VK_FORMAT_R32G32_SFLOAT, render);
    upscaled.create(VK_FORMAT_R8G8B8A8_UNORM, output);
    const VkDeviceSize input_plane = VkDeviceSize(render.width) * render.height * 4;
    HostBuffer upload(gpu), readback(gpu);
    upload.create(input_plane * 4, VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
    readback.create(VkDeviceSize(output.width) * output.height * 4, VK_BUFFER_USAGE_TRANSFER_DST_BIT);
    const sl::ViewportHandle view(0);
    sl::DLSSOptions options{};
    options.mode = sl::DLSSMode::eMaxPerformance;
    options.outputWidth = output.width;
    options.outputHeight = output.height;
    options.colorBuffersHDR = sl::Boolean::eFalse;
    options.useAutoExposure = sl::Boolean::eTrue;
    check_sl(dlss.options(view, options), "Select DLSS Performance");
    std::printf("Rendering %ux%u -> %ux%u through DLSS\n", render.width, render.height, output.width, output.height);

    auto constants = dlss_constants(render);

    for (uint32_t id = 1; id <= 4; id++) {
        draw_test_pattern(upload, render, id);
        gpu.begin();
        upload.upload(color, 0);
        upload.upload(depth, input_plane);
        upload.upload(motion, input_plane * 2);
        upscaled.clear(1, 0, 1, 1, VK_IMAGE_LAYOUT_GENERAL);
        auto source = color.streamline_resource(), depth_input = depth.streamline_resource();
        auto motion_input = motion.streamline_resource(), out = upscaled.streamline_resource();
        constants.reset = id == 1 ? sl::Boolean::eTrue : sl::Boolean::eFalse;
        check_sl(dlss.upscale(++frame_id, view, constants, gpu.cmd, source, depth_input, motion_input, out), "Evaluate DLSS");
        readback.read(upscaled, 0);
        gpu.finish();
        const auto data = readback.map();
        const double x = marker_x(data, output);
        readback.unmap();
        const double expected = (render.width / 4.0 + id * 8 + 40) * output.width / render.width - 0.5;
        std::printf("DLSS frame %u marker x %.2f (expected %.2f)\n", id, x, expected);
        if (std::abs(x - expected) > 4) throw std::runtime_error("DLSS moved the test marker");
    }
    check_sl(dlss.disable(view), "Turn DLSS off and release the viewport");
}
#include "temporal_switch_test.inc"
#endif
#ifdef LIFTOFF_TEST_TEMPORAL_PRESENT
#include "temporal_present_test.inc"
#endif

} // namespace

int wmain(int argc, wchar_t **argv) {
    std::setvbuf(stdout, nullptr, _IONBF, 0);
#if defined(LIFTOFF_TEST_DLSS) || defined(LIFTOFF_TEST_TEMPORAL_PRESENT)
    constexpr int max_args = 3;
#else
    constexpr int max_args = 2;
#endif
    if (argc < 2 || argc > max_args) {
        std::fputs("Usage: temporal-vulkan-test <absolute AMD DLL folder> [absolute NVIDIA DLL folder]\n", stderr);
#ifdef LIFTOFF_TEST_TEMPORAL_PRESENT
        std::fputs("       temporal-vulkan-test --fsr-present <absolute AMD DLL folder>\n", stderr);
#ifdef LIFTOFF_TEST_DLSS
        std::fputs("       temporal-vulkan-test --dlssg-present <absolute NVIDIA DLL folder>\n", stderr);
#endif
#endif
        return 2;
    }
    try {
#ifdef LIFTOFF_TEST_TEMPORAL_PRESENT
        if (argc == 3 && std::wcscmp(argv[1], L"--fsr-present") == 0) {
            run_fsr_present(argv[2]);
            return 0;
        }
#endif
#if defined(LIFTOFF_TEST_TEMPORAL_PRESENT) && defined(LIFTOFF_TEST_DLSS)
        if (argc == 3 && std::wcscmp(argv[1], L"--dlssg-present") == 0) {
            run_dlssg_present(argv[2]);
            return 0;
        }
#endif
#ifdef LIFTOFF_TEST_CAMERA_MOTION
        if (argc == 2 && std::wcscmp(argv[1], L"--camera-motion") == 0) {
            Device gpu;
            gpu.start();
            run_camera_motion(gpu);
            return 0;
        }
#endif
        {
            Device gpu;
            gpu.start(nullptr, true);
            liftoff::Fsr fsr;
            if (!fsr.load(argv[1], {gpu.device, gpu.physical, vkGetDeviceProcAddr}))
                throw std::runtime_error("Could not load the AMD Vulkan SDK");
            run_fsr_hdr(gpu, fsr);
            run(gpu, fsr, {640, 360}, {1280, 720});
            run(gpu, fsr, {960, 540}, {1920, 1080}, true);
            const auto fsr4 = fsr.create_upscaler(liftoff::FsrUpscaler::Fsr4, {960, 540}, {1920, 1080});
            if (fsr4 == FFX_API_RETURN_NO_PROVIDER) std::puts("FSR 4 is unavailable on the selected GPU");
            else {
                check_fsr(fsr4, "Create FSR 4 context");
                std::printf("FSR 4 context provider %s\n", fsr.upscaler_version());
                fsr.destroy_upscaler();
            }
        }
#ifdef LIFTOFF_TEST_DLSS
        if (argc == 3) {
            liftoff::Dlss dlss;
            if (!dlss.load(argv[2])) throw std::runtime_error("Could not load NVIDIA Streamline");
            Device gpu;
            gpu.streamline = &dlss;
            gpu.start(dlss.vulkan_loader(), true);
            check_sl(dlss.supported(gpu.physical), "Check DLSS support");
            liftoff::Fsr fsr;
            if (!fsr.load(argv[1], {gpu.device, gpu.physical, vkGetDeviceProcAddr}))
                throw std::runtime_error("Could not load the AMD Vulkan SDK for the mode switch test");
            uint32_t frame_id = 0;
            run_dlss(gpu, dlss, {640, 360}, {1280, 720}, frame_id);
            run_dlss(gpu, dlss, {960, 540}, {1920, 1080}, frame_id);
            run_temporal_switch(gpu, fsr, dlss, frame_id);
        }
#endif
        return 0;
    } catch (const std::exception &error) {
        std::fprintf(stderr, "%s\n", error.what());
        return 1;
    }
}
