// The mode and generation requests are applied between finished submissions.
// The test uses one Vulkan device and the same view at every step.
void run_temporal_switch(Device &gpu, liftoff::Fsr &fsr, liftoff::Dlss &dlss, uint32_t &frame_id) {
    enum class Scale { Standard, Fsr, Dlss };
    struct Step { Scale scale; bool generate; const char *label; };
    constexpr Step steps[] = {
        {Scale::Standard, false, "Standard"},
        {Scale::Fsr, false, "FSR 3"},
        {Scale::Fsr, true, "FSR 3 + framegen"},
        {Scale::Fsr, true, "FSR 3 + framegen"},
        {Scale::Dlss, true, "DLSS + framegen"},
        {Scale::Dlss, true, "DLSS + framegen"},
        {Scale::Dlss, false, "DLSS"},
        {Scale::Standard, false, "Standard"},
        {Scale::Dlss, false, "DLSS"},
    };
    constexpr FfxApiDimensions2D render{480, 540}, output{960, 1080};
    constexpr auto fmt = VK_FORMAT_R8G8B8A8_UNORM;
    constexpr auto srv = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;
    constexpr auto uav = VK_IMAGE_LAYOUT_GENERAL;
    constexpr auto read = FFX_API_RESOURCE_STATE_COMPUTE_READ;
    constexpr auto write = FFX_API_RESOURCE_STATE_UNORDERED_ACCESS;
    constexpr VkDeviceSize plane = VkDeviceSize(render.width) * render.height * 4;
    constexpr VkDeviceSize out_plane = VkDeviceSize(output.width) * output.height * 4;
    Image color(gpu), depth(gpu), motion(gpu), result(gpu), generated(gpu);
    color.create(fmt, render);
    depth.create(VK_FORMAT_R32_SFLOAT, render);
    motion.create(VK_FORMAT_R32G32_SFLOAT, render);
    result.create(fmt, output);
    generated.create(fmt, output);
    HostBuffer upload(gpu), readback(gpu);
    upload.create(plane * 4, VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
    readback.create(out_plane * 2, VK_BUFFER_USAGE_TRANSFER_DST_BIT);

    const sl::ViewportHandle view(0);
    sl::DLSSOptions dlss_options{};
    dlss_options.mode = sl::DLSSMode::eMaxPerformance;
    dlss_options.outputWidth = output.width;
    dlss_options.outputHeight = output.height;
    dlss_options.colorBuffersHDR = sl::Boolean::eFalse;
    dlss_options.useAutoExposure = sl::Boolean::eTrue;
    auto constants = dlss_constants(render);
    const liftoff::FsrCamera camera{{0, 0, 0}, {0, 1, 0}, {1, 0, 0}, {0, 0, -1}};
    const VkImageBlit blit{{VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1}, {{0, 0, 0}, {480, 540, 1}},
                           {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1}, {{0, 0, 0}, {960, 1080, 1}}};
    Step previous = steps[0];
    uint32_t position = 0;
    for (const Step step : steps) {
        const bool changed = previous.scale != step.scale;
        if (changed) {
            if (previous.scale == Scale::Dlss) check_sl(dlss.disable(view), "Switch away from DLSS");
            if (previous.scale == Scale::Fsr) fsr.destroy_upscaler();
            if (step.scale == Scale::Dlss) check_sl(dlss.options(view, dlss_options), "Switch to DLSS");
            if (step.scale == Scale::Fsr)
                check_fsr(fsr.create_upscaler(liftoff::FsrUpscaler::Fsr3, render, output), "Switch to FSR 3");
        }
        if (previous.generate && !step.generate) fsr.destroy_generator();
        if (!previous.generate && step.generate)
            check_fsr(fsr.create_generator(render, output, FFX_API_SURFACE_FORMAT_R8G8B8A8_UNORM), "Switch framegen on");

        draw_test_pattern(upload, render, ++position);
        const liftoff::FsrFrame frame{gpu.cmd, color.resource(read), depth.resource(read), motion.resource(read),
                                      {0, 0}, {1, 1}, 1000.f / 60.f, 0.1f, 1000.f, 1.f, 1.f, 1.f,
                                      ++frame_id, changed};
        gpu.begin();
        upload.upload(color, 0);
        upload.upload(depth, plane);
        upload.upload(motion, plane * 2);
        if (step.scale == Scale::Standard) {
            color.transition(VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);
            result.transition(VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL);
            vkCmdBlitImage(gpu.cmd, color.image, color.layout, result.image, result.layout, 1, &blit, VK_FILTER_LINEAR);
        } else {
            result.clear(1, 0, 1, 1, uav);
            if (step.scale == Scale::Fsr) {
                check_fsr(fsr.upscale(frame, result.resource(write)), "Dispatch FSR after mode switch");
            } else {
                auto input = color.streamline_resource(), depths = depth.streamline_resource();
                auto motion_vectors = motion.streamline_resource(), out = result.streamline_resource();
                constants.reset = changed ? sl::Boolean::eTrue : sl::Boolean::eFalse;
                check_sl(dlss.upscale(frame_id, view, constants, gpu.cmd, input, depths, motion_vectors, out),
                         "Dispatch DLSS after mode switch");
            }
        }
        if (step.generate) {
            result.transition(srv);
            generated.clear(1, 0, 1, 1, uav);
            check_fsr(fsr.generate(frame, camera, result.resource(read), generated.resource(write)),
                      "Dispatch independent framegen");
            readback.read(generated, out_plane);
        }
        readback.read(result, 0);
        gpu.finish();

        const auto *pixels = readback.map();
        const double current_x = marker_x(pixels, output);
        const double generated_x = step.generate ? marker_x(pixels + out_plane, output) : current_x;
        readback.unmap();
        const double expected = (render.width / 4.0 + position * 8 + 40) * 2 - 0.5;
        if (std::abs(current_x - expected) > 4)
            throw std::runtime_error("Mode switch changed the native frame");
        const bool reset = changed || !previous.generate;
        const double expected_generated = reset ? current_x : current_x - 8;
        if (step.generate && std::abs(generated_x - expected_generated) > (reset ? 0.5 : 4.0))
            throw std::runtime_error("Frame generation kept history across an incompatible switch");
        std::printf("Switch frame %u: %s, native marker %.2f", position, step.label, current_x);
        if (step.generate) std::printf(", generated %.2f", generated_x);
        std::puts("");
        previous = step;
    }
    check_sl(dlss.disable(view), "Release last switched DLSS viewport");
}
