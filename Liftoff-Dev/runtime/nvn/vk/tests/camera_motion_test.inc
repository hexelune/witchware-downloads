// Included by t_temporal_vulkan.cpp to reuse the Vulkan fixtures.
#include "camera_motion_spv.h"

struct CameraView {
    float clip_to_previous[16]{1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1};
    int32_t origin[2];
    int32_t extent[2];
    float jitter[4]{};

    CameraView(int32_t x, int32_t y, int32_t w, int32_t h) : origin{x, y}, extent{w, h} {}
};
static_assert(sizeof(CameraView) == 96 && offsetof(CameraView, jitter) == 80);

struct CameraMotionPipeline {
    Device &gpu;
    VkDescriptorSetLayout sets{};
    VkDescriptorPool pool{};
    VkPipelineLayout layout{};
    VkShaderModule module{};
    VkPipeline pipeline{};
    VkDescriptorSet descriptors{};

    explicit CameraMotionPipeline(Device &device) : gpu(device) {}
    ~CameraMotionPipeline() {
        if (pipeline) vkDestroyPipeline(gpu.device, pipeline, nullptr);
        if (module) vkDestroyShaderModule(gpu.device, module, nullptr);
        if (layout) vkDestroyPipelineLayout(gpu.device, layout, nullptr);
        if (pool) vkDestroyDescriptorPool(gpu.device, pool, nullptr);
        if (sets) vkDestroyDescriptorSetLayout(gpu.device, sets, nullptr);
    }

    void create(const Image &depth, const Image &motion) {
        constexpr auto stage = VK_SHADER_STAGE_COMPUTE_BIT;
        const VkDescriptorSetLayoutBinding bindings[] = {
            {0, VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, 1, stage, nullptr},
            {1, VK_DESCRIPTOR_TYPE_STORAGE_IMAGE, 1, stage, nullptr},
        };
        const VkDescriptorSetLayoutCreateInfo set_info{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO,
                                                       nullptr, 0, 2, bindings};
        check(vkCreateDescriptorSetLayout(gpu.device, &set_info, nullptr, &sets), "Create camera descriptor layout");

        const VkDescriptorPoolSize sizes[] = {{bindings[0].descriptorType, 1}, {bindings[1].descriptorType, 1}};
        const VkDescriptorPoolCreateInfo pool_info{VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, nullptr, 0, 1, 2, sizes};
        check(vkCreateDescriptorPool(gpu.device, &pool_info, nullptr, &pool), "Create camera descriptor pool");
        const VkDescriptorSetAllocateInfo alloc{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, nullptr, pool, 1, &sets};
        check(vkAllocateDescriptorSets(gpu.device, &alloc, &descriptors), "Allocate camera descriptor set");
        const VkDescriptorImageInfo images[] = {
            {VK_NULL_HANDLE, depth.view, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL},
            {VK_NULL_HANDLE, motion.view, VK_IMAGE_LAYOUT_GENERAL},
        };
        const VkWriteDescriptorSet writes[] = {
            {VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, nullptr, descriptors, 0, 0, 1, bindings[0].descriptorType, &images[0]},
            {VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, nullptr, descriptors, 1, 0, 1, bindings[1].descriptorType, &images[1]},
        };
        vkUpdateDescriptorSets(gpu.device, 2, writes, 0, nullptr);

        const VkPushConstantRange range{stage, 0, sizeof(CameraView)};
        const VkPipelineLayoutCreateInfo layout_info{VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, nullptr, 0, 1, &sets, 1, &range};
        check(vkCreatePipelineLayout(gpu.device, &layout_info, nullptr, &layout), "Create camera pipeline layout");
        const VkShaderModuleCreateInfo shader_info{VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, nullptr, 0,
                                                   sizeof(camera_motion_spv), camera_motion_spv};
        check(vkCreateShaderModule(gpu.device, &shader_info, nullptr, &module), "Create camera shader module");
        VkComputePipelineCreateInfo info{VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO};
        info.stage = {VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, nullptr, 0, stage, module, "main", nullptr};
        info.layout = layout;
        check(vkCreateComputePipelines(gpu.device, VK_NULL_HANDLE, 1, &info, nullptr, &pipeline), "Create camera compute pipeline");
    }

    void record(const CameraView &view) {
        vkCmdBindPipeline(gpu.cmd, VK_PIPELINE_BIND_POINT_COMPUTE, pipeline);
        vkCmdBindDescriptorSets(gpu.cmd, VK_PIPELINE_BIND_POINT_COMPUTE, layout, 0, 1, &descriptors, 0, nullptr);
        vkCmdPushConstants(gpu.cmd, layout, VK_SHADER_STAGE_COMPUTE_BIT, 0, sizeof(view), &view);
        vkCmdDispatch(gpu.cmd, (view.extent[0] + 7) / 8, (view.extent[1] + 7) / 8, 1);
    }
};

float camera_test_depth(int x, int y) {
    if (y == 2 && x == 3) return 0.0f;
    if (y == 2 && x == 16) return 1.25f;
    return 0.2f * (1 + (x + y) % 4);
}

void run_camera_motion(Device &gpu) {
    constexpr int width = 27, height = 16;
    constexpr float sentinel_x = -99.0f, sentinel_y = 77.0f;
    constexpr FfxApiDimensions2D atlas{width, height};
    Image depth(gpu), motion(gpu);
    depth.create(VK_FORMAT_R32_SFLOAT, atlas);
    motion.create(VK_FORMAT_R32G32_SFLOAT, atlas);
    HostBuffer upload(gpu), result(gpu);
    upload.create(width * height * sizeof(float), VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
    result.create(width * height * 2 * sizeof(float), VK_BUFFER_USAGE_TRANSFER_DST_BIT);
    auto *pixels = reinterpret_cast<float *>(upload.map());
    for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) pixels[y * width + x] = camera_test_depth(x, y);
    upload.unmap();

    CameraView translated(1, 1, 13, 11);
    translated.jitter[0] = 0.125f;
    translated.jitter[1] = -0.5f;
    translated.jitter[2] = -0.25f;
    translated.jitter[3] = 0.25f;
    // Clip translation includes a known displacement and the change in jitter.
    translated.clip_to_previous[12] = (3.25f - 0.375f) * 2 / translated.extent[0];
    translated.clip_to_previous[13] = (-2.5f + 0.75f) * -2 / translated.extent[1];
    CameraView perspective(14, 1, 11, 11);
    perspective.clip_to_previous[8] = 0.25f;
    perspective.clip_to_previous[9] = -0.75f;
    perspective.clip_to_previous[11] = 0.5f;
    CameraView invalid(1, 12, 7, 3);
    invalid.clip_to_previous[15] = -1;

    CameraMotionPipeline pipeline(gpu);
    pipeline.create(depth, motion);
    gpu.begin();
    upload.upload(depth, 0);
    motion.clear(sentinel_x, sentinel_y, 0, 0, VK_IMAGE_LAYOUT_GENERAL);
    pipeline.record(translated);
    pipeline.record(perspective);
    pipeline.record(invalid);
    result.read(motion, 0);
    gpu.finish();

    float max_error = 0.0f;
    const auto *output = reinterpret_cast<const float *>(result.map());
    for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) {
        float expected_x = sentinel_x, expected_y = sentinel_y;
        const float z = camera_test_depth(x, y);
        if (y >= 1 && y < 12 && x >= 1 && x < 14) {
            expected_x = z > 0 ? 3.25f : 0;
            expected_y = z > 0 ? -2.5f : 0;
        } else if (y >= 1 && y < 12 && x >= 14 && x < 25) {
            expected_x = expected_y = 0;
            if (z <= 1) {
                const float factor = 1 / (1 + 0.5f * z);
                expected_x = (x - 19) * (factor - 1) + 1.375f * z * factor;
                expected_y = (y - 6) * (factor - 1) + 4.125f * z * factor;
            }
        } else if (y >= 12 && y < 15 && x >= 1 && x < 8) {
            expected_x = expected_y = 0;
        }
        const float error_x = std::abs(output[(y * width + x) * 2] - expected_x);
        const float error_y = std::abs(output[(y * width + x) * 2 + 1] - expected_y);
        if (!(error_x < 0.0001f && error_y < 0.0001f)) {
            result.unmap();
            std::fprintf(stderr, "Camera motion mismatch at %d,%d, error %.6f,%.6f pixels\n", x, y, error_x, error_y);
            throw std::runtime_error("Incorrect camera motion");
        }
        max_error = std::fmax(max_error, std::fmax(error_x, error_y));
    }
    result.unmap();
    std::printf("Camera motion: %d pixels checked, maximum error %.8f pixels\n", width * height, max_error);
}
