// Standalone windowed presentation tests. The synthetic scene has no HUD.
struct PresentWindow {
    HWND handle{};

    ~PresentWindow() {
        if (handle) DestroyWindow(handle);
    }

    void open(bool foreground = false) {
        const auto instance = GetModuleHandleW(nullptr);
        const wchar_t *name = L"LiftoffTemporalVulkanTest";
        WNDCLASSW window_class{};
        window_class.lpfnWndProc = DefWindowProcW;
        window_class.hInstance = instance;
        window_class.lpszClassName = name;
        if (!RegisterClassW(&window_class)) throw std::runtime_error("Register Vulkan test window");
        constexpr DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU;
        RECT size{0, 0, 1280, 720};
        if (!AdjustWindowRect(&size, style, FALSE)) throw std::runtime_error("Size Vulkan test window");
        handle = CreateWindowExW(0, name, L"Liftoff Vulkan frame generation test", style,
                                 CW_USEDEFAULT, CW_USEDEFAULT, size.right - size.left, size.bottom - size.top,
                                 nullptr, nullptr, instance, nullptr);
        if (!handle) throw std::runtime_error("Create Vulkan test window");
        ShowWindow(handle, foreground ? SW_SHOW : SW_SHOWNOACTIVATE);
        if (foreground) SetForegroundWindow(handle);
    }

    void poll() {
        MSG message;
        while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) DispatchMessageW(&message);
        if (!IsWindow(handle)) throw std::runtime_error("Vulkan test window closed");
    }

    void require_foreground() {
        poll();
        if (GetForegroundWindow() != handle) {
            std::fputs("DLSS-G test window lost focus\n", stderr);
            throw std::runtime_error("DLSS-G test window lost focus");
        }
    }
};

struct TestSwapchain {
    Device &gpu;
    VkSwapchainKHR swapchain{};
    VkSemaphore acquired{};
    std::vector<VkSemaphore> ready;
    std::vector<VkImage> images;
    VkExtent2D extent{};

    explicit TestSwapchain(Device &device) : gpu(device) {}
    ~TestSwapchain() {
        vkDeviceWaitIdle(gpu.device);
        if (swapchain) vkDestroySwapchainKHR(gpu.device, swapchain, nullptr);
        for (auto semaphore : ready) if (semaphore) vkDestroySemaphore(gpu.device, semaphore, nullptr);
        if (acquired) vkDestroySemaphore(gpu.device, acquired, nullptr);
    }

    void create() {
        if (!vkCreateSwapchainKHR || !vkAcquireNextImageKHR || !vkQueuePresentKHR ||
            !vkGetSwapchainImagesKHR || !vkDestroySwapchainKHR)
            throw std::runtime_error("Vulkan presentation functions unavailable");
        VkSurfaceCapabilitiesKHR caps{};
        check(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(gpu.physical, gpu.surface, &caps), "Read surface capabilities");
        uint32_t count = 0;
        check(vkGetPhysicalDeviceSurfaceFormatsKHR(gpu.physical, gpu.surface, &count, nullptr), "Count surface formats");
        std::vector<VkSurfaceFormatKHR> formats(count);
        check(vkGetPhysicalDeviceSurfaceFormatsKHR(gpu.physical, gpu.surface, &count, formats.data()), "Read surface formats");
        auto format = std::find_if(formats.begin(), formats.end(), [](VkSurfaceFormatKHR item) {
            return (item.format == VK_FORMAT_B8G8R8A8_UNORM || item.format == VK_FORMAT_R8G8B8A8_UNORM) &&
                   item.colorSpace == VK_COLOR_SPACE_SRGB_NONLINEAR_KHR;
        });
        if (format == formats.end()) throw std::runtime_error("No SDR UNORM surface format");
        check(vkGetPhysicalDeviceSurfacePresentModesKHR(gpu.physical, gpu.surface, &count, nullptr), "Count present modes");
        std::vector<VkPresentModeKHR> modes(count);
        check(vkGetPhysicalDeviceSurfacePresentModesKHR(gpu.physical, gpu.surface, &count, modes.data()), "Read present modes");
        const bool immediate = std::find(modes.begin(), modes.end(), VK_PRESENT_MODE_IMMEDIATE_KHR) != modes.end();
        const VkImageUsageFlags usage = VK_IMAGE_USAGE_TRANSFER_DST_BIT | VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
        if ((caps.supportedUsageFlags & usage) != usage) throw std::runtime_error("Surface lacks transfer or render support");
        extent = caps.currentExtent;
        if (!extent.width || !extent.height || extent.width == UINT32_MAX)
            throw std::runtime_error("Invalid window extent");
        VkSwapchainCreateInfoKHR info{VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR};
        info.surface = gpu.surface;
        info.minImageCount = caps.maxImageCount ? std::min(caps.maxImageCount, caps.minImageCount + 1)
                                               : caps.minImageCount + 1;
        info.imageFormat = format->format;
        info.imageColorSpace = format->colorSpace;
        info.imageExtent = extent;
        info.imageArrayLayers = 1;
        info.imageUsage = usage;
        info.preTransform = caps.currentTransform;
        info.compositeAlpha = VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR;
        info.presentMode = immediate ? VK_PRESENT_MODE_IMMEDIATE_KHR : VK_PRESENT_MODE_FIFO_KHR;
        info.clipped = VK_TRUE;
        check(vkCreateSwapchainKHR(gpu.device, &info, nullptr, &swapchain), "vkCreateSwapchainKHR");
        check(vkGetSwapchainImagesKHR(gpu.device, swapchain, &count, nullptr), "Count swapchain images");
        images.resize(count);
        check(vkGetSwapchainImagesKHR(gpu.device, swapchain, &count, images.data()), "Read swapchain images");
        ready.resize(count);
        VkSemaphoreCreateInfo semaphore{VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
        check(vkCreateSemaphore(gpu.device, &semaphore, nullptr, &acquired), "Create acquire semaphore");
        for (auto &item : ready)
            check(vkCreateSemaphore(gpu.device, &semaphore, nullptr, &item), "Create present semaphore");
        std::printf("Swapchain %ux%u, %u images, present mode %d\n", extent.width, extent.height, count, info.presentMode);
    }

    void copy(uint32_t index, Image &source) {
        VkImageMemoryBarrier2 barrier{VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2};
        barrier.dstStageMask = VK_PIPELINE_STAGE_2_BLIT_BIT;
        barrier.dstAccessMask = VK_ACCESS_2_TRANSFER_WRITE_BIT;
        barrier.newLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
        barrier.srcQueueFamilyIndex = barrier.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
        barrier.image = images.at(index);
        barrier.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
        VkDependencyInfo dependency{VK_STRUCTURE_TYPE_DEPENDENCY_INFO};
        dependency.imageMemoryBarrierCount = 1;
        dependency.pImageMemoryBarriers = &barrier;
        vkCmdPipelineBarrier2(gpu.cmd, &dependency);
        source.transition(VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);
        VkImageBlit blit{};
        blit.srcSubresource = blit.dstSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
        blit.srcOffsets[1] = blit.dstOffsets[1] = {int32_t(extent.width), int32_t(extent.height), 1};
        vkCmdBlitImage(gpu.cmd, source.image, source.layout, barrier.image, barrier.newLayout, 1, &blit, VK_FILTER_NEAREST);
        source.transition(VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);
        barrier.srcStageMask = barrier.dstStageMask;
        barrier.srcAccessMask = barrier.dstAccessMask;
        barrier.dstStageMask = VK_PIPELINE_STAGE_2_NONE;
        barrier.dstAccessMask = VK_ACCESS_2_NONE;
        barrier.oldLayout = barrier.newLayout;
        barrier.newLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;
        vkCmdPipelineBarrier2(gpu.cmd, &dependency);
    }

    uint32_t acquire() {
        uint32_t image = 0;
        check(vkAcquireNextImageKHR(gpu.device, swapchain, 4000000000ull, acquired, {}, &image),
              "vkAcquireNextImageKHR");
        return image;
    }

    void show(uint32_t image) {
        VkPresentInfoKHR present{VK_STRUCTURE_TYPE_PRESENT_INFO_KHR};
        present.waitSemaphoreCount = 1;
        present.pWaitSemaphores = &ready[image];
        present.swapchainCount = 1;
        present.pSwapchains = &swapchain;
        present.pImageIndices = &image;
        check(vkQueuePresentKHR(gpu.queue, &present), "vkQueuePresentKHR");
    }
};

void run_fsr_present(const wchar_t *sdk) {
    PresentWindow window;
    window.open();
    Device gpu;
    gpu.start(nullptr, true, window.handle);
    liftoff::Fsr fsr;
    if (!fsr.load(sdk, {gpu.device, gpu.physical, vkGetDeviceProcAddr}))
        throw std::runtime_error("Load AMD FSR for presentation");
    HostBuffer upload(gpu);
    Image color(gpu), depth(gpu), motion(gpu), upscaled(gpu), interpolated(gpu);
    TestSwapchain swap(gpu);
    swap.create();
    const FfxApiDimensions2D output{swap.extent.width, swap.extent.height};
    const FfxApiDimensions2D render{output.width / 2, output.height / 2};
    constexpr auto scene_format = VK_FORMAT_B10G11R11_UFLOAT_PACK32;
    constexpr auto read = FFX_API_RESOURCE_STATE_COMPUTE_READ;
    constexpr auto write = FFX_API_RESOURCE_STATE_UNORDERED_ACCESS;
    constexpr auto srv = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;
    const VkDeviceSize plane = VkDeviceSize(render.width) * render.height * 4;
    upload.create(plane * 4, VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
    color.create(VK_FORMAT_R8G8B8A8_UNORM, render);
    depth.create(VK_FORMAT_R32_SFLOAT, render);
    motion.create(VK_FORMAT_R32G32_SFLOAT, render);
    upscaled.create(scene_format, output);
    interpolated.create(scene_format, output);
    check_fsr(fsr.create_upscaler(liftoff::FsrUpscaler::Fsr3, render, output), "Create FSR upscaler for presentation");
    const liftoff::FsrCamera camera{{0, 0, 0}, {0, 1, 0}, {1, 0, 0}, {0, 0, -1}};
    uint64_t frame_id = 0;
    for (bool generate : {false, true, false}) {
        if (generate) {
            check_fsr(fsr.create_generator(render, output, FFX_API_SURFACE_FORMAT_R11G11B10_FLOAT),
                      "Enable FSR generation");
            const char *up = fsr.upscaler_version(), *fg = fsr.generator_version();
            std::printf("FSR upscaler %s, generator %s\n", up ? up : "unknown", fg ? fg : "unknown");
        }
        uint32_t native = 0, generated = 0;
        // Use the first input after a mode switch solely to initialize history.
        for (uint32_t i = 0; i <= 12; ++i) {
            window.poll();
            const auto start = std::chrono::steady_clock::now();
            draw_test_pattern(upload, render, i);
            gpu.begin();
            upload.upload(color, 0);
            upload.upload(depth, plane);
            upload.upload(motion, plane * 2);
            upscaled.transition(VK_IMAGE_LAYOUT_GENERAL);
            const liftoff::FsrFrame frame{gpu.cmd, color.resource(read), depth.resource(read), motion.resource(read),
                                          {0, 0}, {1, 1}, 25.0f, 0.1f, 1000.0f, 1.0f, 1.0f, 1.0f,
                                          ++frame_id, i == 0};
            check_fsr(fsr.upscale(frame, upscaled.resource(write)), "Upscale presented FSR frame");
            if (generate) {
                upscaled.transition(srv);
                interpolated.transition(VK_IMAGE_LAYOUT_GENERAL);
                check_fsr(fsr.generate(frame, camera, upscaled.resource(read), interpolated.resource(write)),
                          "Generate presented FSR frame");
            }
            if (generate && i) {
                const uint32_t image = swap.acquire();
                swap.copy(image, interpolated);
                gpu.finish(swap.acquired, swap.ready[image]);
                swap.show(image);
                generated++;
                std::this_thread::sleep_until(start + std::chrono::microseconds(12500));
                gpu.begin();
            }
            const uint32_t image = swap.acquire();
            swap.copy(image, upscaled);
            gpu.finish(swap.acquired, swap.ready[image]);
            swap.show(image);
            if (i) native++;
            std::this_thread::sleep_until(start + std::chrono::milliseconds(25));
        }
        check(vkDeviceWaitIdle(gpu.device), "Wait before switching FSR generation");
        if (generate) fsr.destroy_generator();
        std::printf("FSR %ux: %u native and %u generated presents\n", generate ? 2 : 1, native, generated);
    }
}

#ifdef LIFTOFF_TEST_DLSS
void run_dlssg_present(const wchar_t *sdk) {
    liftoff::Dlss dlss;
    const auto logger = [](sl::LogType type, const char *message) {
        std::fprintf(stderr, "Streamline [%d] %s", int(type), message);
    };
    if (!dlss.load(sdk, true, logger)) throw std::runtime_error("Load Streamline with DLSS Frame Generation");
    PresentWindow window;
    window.open(true);
    Device gpu;
    gpu.streamline = &dlss;
    gpu.start(dlss.vulkan_loader(), false, window.handle);
    SetForegroundWindow(window.handle);
    window.require_foreground();
    check_sl(dlss.prepare_generation(gpu.physical), "Check DLSS Frame Generation and Reflex support");
    const sl::ViewportHandle view(0);
    sl::DLSSGState state{};
    check_sl(dlss.generation_state(view, state), "Read DLSS Frame Generation capabilities");
    const uint32_t maximum = state.numFramesToGenerateMax;
    const uint32_t minimum = state.minWidthOrHeight;
    std::printf("DLSS-G maximum %ux, minimum dimension %u\n", maximum + 1, minimum);
    if (maximum < 2) throw std::runtime_error("Multi Frame Generation unavailable");
    if (dlss.generation_options(view, maximum + 1) != sl::Result::eErrorInvalidParameter)
        throw std::runtime_error("DLSS-G accepted a multiplier beyond the SDK maximum");

    uint32_t frame_id = 0;
    struct Mode {
        uint32_t generated;
        bool upscale;
    };
    const Mode modes[] = {{0, false}, {1, false}, {maximum, false}, {maximum, true}, {0, false}};
    for (const auto mode : modes) {
        const uint32_t generated = mode.generated;
        Image color(gpu), depth(gpu), motion(gpu), ui(gpu), upscaled(gpu);
        HostBuffer upload(gpu), readback(gpu);
        TestSwapchain swap(gpu);
        check_sl(dlss.generation_options(view, generated), "Set DLSS Frame Generation mode");
        swap.create();
        FfxApiDimensions2D size{swap.extent.width, swap.extent.height};
        if (size.width < minimum || size.height < minimum) throw std::runtime_error("Swapchain below DLSS-G minimum");
        const FfxApiDimensions2D render = mode.upscale ? FfxApiDimensions2D{size.width / 2, size.height / 2} : size;
        color.create(VK_FORMAT_R8G8B8A8_UNORM, render);
        depth.create(VK_FORMAT_R32_SFLOAT, render);
        motion.create(VK_FORMAT_R32G32_SFLOAT, render);
        ui.create(VK_FORMAT_R8_UNORM, size);
        if (mode.upscale) {
            upscaled.create(VK_FORMAT_R8G8B8A8_UNORM, size);
            sl::DLSSOptions options{};
            options.mode = sl::DLSSMode::eMaxPerformance;
            options.outputWidth = size.width;
            options.outputHeight = size.height;
            options.useAutoExposure = sl::Boolean::eTrue;
            check_sl(dlss.options(view, options), "Enable DLSS Super Resolution alongside DLSS-G");
            readback.create(VkDeviceSize(size.width) * size.height * 4, VK_BUFFER_USAGE_TRANSFER_DST_BIT);
        }
        const VkDeviceSize plane = VkDeviceSize(render.width) * render.height * 4;
        upload.create(plane * 4, VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
        auto constants = dlss_constants(render);
        uint32_t displayed = 0;
        constexpr uint32_t warmup = 8, frames = 24;
        for (uint32_t frame_index = 0; frame_index < warmup + frames; ++frame_index) {
            const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(25);
            window.require_foreground();
            sl::FrameToken *token = nullptr;
            check_sl(dlss.begin_frame(++frame_id, token), "DLSS-G frame token");
            check_sl(dlss.sleep(*token), "Reflex Sleep");
            const auto mark = [&](sl::PCLMarker marker) { check_sl(dlss.mark(marker, *token), "Reflex marker"); };
            mark(sl::PCLMarker::eSimulationStart);
            draw_test_pattern(upload, render, frame_index);
            mark(sl::PCLMarker::eSimulationEnd);
            mark(sl::PCLMarker::eRenderSubmitStart);
            const uint32_t image = swap.acquire();
            gpu.begin();
            upload.upload(color, 0);
            upload.upload(depth, plane);
            upload.upload(motion, plane * 2);
            if (!frame_index) ui.clear(0, 0, 0, 0, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);
            if (generated) {
                constants.reset = frame_index ? sl::Boolean::eFalse : sl::Boolean::eTrue;
                if (mode.upscale) upscaled.transition(VK_IMAGE_LAYOUT_GENERAL);
                auto scene = (mode.upscale ? upscaled : color).streamline_resource();
                // Streamline uses the tagged scene layout during Present, after the swapchain copy.
                scene.state = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;
                auto depth_input = depth.streamline_resource();
                auto vectors = motion.streamline_resource(), ui_alpha = ui.streamline_resource();
                check_sl(dlss.tag_generation(*token, view, constants, gpu.cmd, depth_input, vectors, scene, ui_alpha),
                         "Tag DLSS-G inputs");
                if (mode.upscale) {
                    auto input = color.streamline_resource(), output = upscaled.streamline_resource();
                    check_sl(dlss.upscale_tagged_frame(*token, view, gpu.cmd, input, output),
                             "Evaluate DLSS Super Resolution on the DLSS-G frame");
                }
            }
            const bool verify_upscaler = mode.upscale && frame_index == warmup;
            if (verify_upscaler) readback.read(upscaled, 0);
            swap.copy(image, mode.upscale ? upscaled : color);
            gpu.finish(swap.acquired, swap.ready[image]);
            if (verify_upscaler) {
                const double x = marker_x(readback.map(), size);
                readback.unmap();
                const double expected = (render.width / 4.0 + frame_index * 8 + 40) * size.width / render.width - 0.5;
                std::printf("DLSS-G combined test: upscaled marker %.2f (expected %.2f)\n", x, expected);
                if (std::abs(x - expected) > 4) throw std::runtime_error("DLSS moved the test marker");
            }
            mark(sl::PCLMarker::eRenderSubmitEnd);
            mark(sl::PCLMarker::ePresentStart);
            swap.show(image);
            mark(sl::PCLMarker::ePresentEnd);
            check_sl(dlss.generation_state(view, state), "Read DLSS-G presentation count");
            if (frame_index >= warmup && state.status != sl::DLSSGStatus::eOk) {
                std::fprintf(stderr, "DLSS-G %ux runtime status 0x%x\n", generated + 1, unsigned(state.status));
                throw std::runtime_error("DLSS-G declined to generate frames");
            }
            if (frame_index >= warmup) displayed += state.numFramesActuallyPresented;
            std::this_thread::sleep_until(deadline);
        }
        std::printf("DLSS-G %ux%s: %u SDK presents across %u app frames\n",
                    generated + 1, mode.upscale ? " with DLSS Super Resolution" : "", displayed, frames);
        check(vkDeviceWaitIdle(gpu.device), "Wait before switching DLSS-G mode");
        if (mode.upscale) check_sl(dlss.disable(view), "Release DLSS Super Resolution resources");
        if (displayed != frames * (generated + 1)) {
            check_sl(dlss.generation_options(view, 0), "Disable DLSS-G after a failed test");
            throw std::runtime_error("SDK presentation count misses the requested multiplier");
        }
    }
}
#endif
