#include "vk_spv_issue2.h"
#include <stdio.h>
#include <stdlib.h>

#define WORDS(a) (sizeof(a) / sizeof((a)[0]))
#define INST(n, op) (((n) << 16) | (op))
#define CHECK(test) do { if (!(test)) { fprintf(stderr, "line %d: %s\n", __LINE__, #test); return 1; } } while (0)

enum {
    TYPE_VOID = 19, TYPE_INT = 21, TYPE_FLOAT = 22, TYPE_POINTER = 32, TYPE_FUNCTION = 33,
    CONSTANT = 43, FUNCTION = 54, FUNCTION_END = 56, VARIABLE = 59, LOAD = 61, STORE = 62,
    DECORATE = 71, DECORATION_GROUP = 73, GROUP_DECORATE = 74, FNEGATE = 127, FADD = 129, FMUL = 133,
    CONTROL_BARRIER = 224, MEMORY_BARRIER = 225, LABEL = 248, BRANCH = 249, RETURN = 253
};

static int count_op(const uint32_t *module, size_t n, unsigned op) {
    int count = 0;
    for (size_t i = 5; i < n; i += module[i] >> 16)
        if ((module[i] & 0xffff) == op) ++count;
    return count;
}

static int test_no_contraction(void) {
    // The FAdd is already decorated directly, the FMul through a group.
    const uint32_t fragment[] = {
        0x07230203, 0x00010300, 0, 14, 0,
        INST(3, DECORATE), 7, 42,
        INST(2, DECORATION_GROUP), 11,
        INST(3, DECORATE), 11, 42,
        INST(3, GROUP_DECORATE), 11, 8,
        INST(3, TYPE_FLOAT), 1, 32,
        INST(5, FADD), 1, 7, 5, 6,
        INST(5, FMUL), 1, 8, 5, 6,
        INST(4, FNEGATE), 1, 9, 8
    };
    size_t n;
    unsigned added;
    uint32_t *out = vkspv_no_contraction(fragment, WORDS(fragment), &n, &added, 0);
    CHECK(out && added == 1 && n == WORDS(fragment) + 3);
    CHECK(out[16] == INST(3, DECORATE) && out[17] == 9 && out[18] == 42 && out[19] == INST(3, TYPE_FLOAT));
    CHECK(!vkspv_no_contraction(out, n, &n, &added, 0) && !added);
    free(out);
    CHECK(!vkspv_no_contraction(fragment, WORDS(fragment) - 1, &n, &added, 0) && !added);
    return 0;
}

static int test_no_contraction_fma(void) {
    // %2 = OpExtInstImport "GLSL.std.450"; an Fma (50) and a Sqrt (31) of it: only the Fma is decorated, and only when asked
    const uint32_t shader[] = {
        0x07230203, 0x00010300, 0, 12, 0,
        INST(6, 11), 2, 0x4c534c47, 0x6474732e, 0x3035342e, 0,
        INST(3, TYPE_FLOAT), 1, 32,
        INST(8, 12), 1, 7, 2, 50, 5, 5, 6,
        INST(6, 12), 1, 8, 2, 31, 7
    };
    size_t n;
    unsigned added;
    CHECK(!vkspv_no_contraction(shader, WORDS(shader), &n, &added, 0) && !added);
    uint32_t *out = vkspv_no_contraction(shader, WORDS(shader), &n, &added, 1);
    CHECK(out && added == 1 && n == WORDS(shader) + 3);
    CHECK(out[11] == INST(3, DECORATE) && out[12] == 7 && out[13] == 42);
    CHECK(!vkspv_no_contraction(out, n, &n, &added, 1) && !added);
    free(out);
    return 0;
}

static int test_warp_sync(void) {
    // One cross-block write, two local read/write transitions and an existing
    // workgroup barrier. The last read needs no extra barrier.
    static const uint32_t compute[] = {
        0x07230203, 0x00010300, 0, 18, 0,
        INST(2, 17), 1,                        // Shader capability
        INST(3, 14), 0, 1,                     // Logical GLSL450
        INST(5, 15), 5, 9, 0x6e69616d, 0,      // GLCompute main
        INST(6, 16), 9, 17, 32, 1, 1,          // LocalSize
        INST(2, TYPE_VOID), 1,
        INST(4, TYPE_INT), 2, 32, 0,
        INST(4, TYPE_POINTER), 3, 4, 2,
        INST(3, TYPE_FUNCTION), 4, 1,
        INST(4, CONSTANT), 2, 5, 2,
        INST(4, CONSTANT), 2, 6, 0x108,
        INST(4, CONSTANT), 2, 7, 0,
        INST(4, VARIABLE), 3, 8, 4,
        INST(5, FUNCTION), 1, 9, 0, 4,
        INST(2, LABEL), 10,
        INST(3, STORE), 8, 7,
        INST(2, BRANCH), 11,
        INST(2, LABEL), 11,
        INST(4, LOAD), 2, 12, 8,
        INST(3, STORE), 8, 12,
        INST(4, LOAD), 2, 13, 8,
        INST(4, CONTROL_BARRIER), 5, 5, 6,
        INST(3, STORE), 8, 13,
        INST(4, CONTROL_BARRIER), 5, 5, 6,
        INST(4, LOAD), 2, 14, 8,
        INST(1, RETURN),
        INST(1, FUNCTION_END)
    };
    size_t n;
    unsigned added_control, added_memory;
    uint32_t *out = vkspv_warp_sync(compute, WORDS(compute), &n, &added_control, &added_memory);
    CHECK(out && added_control == 2 && added_memory == 1);
    CHECK(out[3] == 19 && n == WORDS(compute) + 4 + 8 + 3);
    CHECK(count_op(out, n, CONTROL_BARRIER) == 4 && count_op(out, n, MEMORY_BARRIER) == 1);
    for (size_t i = 5; i < n; i += out[i] >> 16) {
        unsigned op = out[i] & 0xffff;
        if (op == MEMORY_BARRIER)
            CHECK(out[i + 1] == 18 && out[i + 2] == 6 && out[i + 3] == INST(4, LOAD));
        if (op == CONTROL_BARRIER && out[i + 1] != 5)
            CHECK(out[i + 1] == 18 && out[i + 2] == 18 && out[i + 3] == 6);
    }
    CHECK(!vkspv_warp_sync(out, n, &n, &added_control, &added_memory) && !added_control && !added_memory);
    free(out);
    return 0;
}

static int test_lanes32(void) {
    // %9 is the lane builtin, %1 uint, %2 uvec4: one load of the lane, one shuffle, one ballot.
    const uint32_t fragment[] = {
        0x07230203, 0x00010300, 0, 20, 0,
        INST(4, DECORATE), 9, 11, 41,
        INST(4, TYPE_INT), 1, 32, 0,
        INST(5, FUNCTION), 3, 4, 0, 5,
        INST(2, LABEL), 6,
        INST(4, LOAD), 1, 10, 9,
        INST(6, 345), 1, 11, 7, 10, 10,
        INST(5, 339), 2, 12, 7, 8,
        INST(1, RETURN),
        INST(1, FUNCTION_END)
    };
    size_t n;
    unsigned count;
    uint32_t *out = vkspv_lanes32(fragment, WORDS(fragment), &n, &count);
    CHECK(out && count == 3 && out[3] > fragment[3]);
    CHECK(count_op(out, n, CONSTANT) == 3);
    CHECK(count_op(out, n, LOAD) == 3);        // the lane for the load, the shuffle and the ballot
    CHECK(count_op(out, n, 199) == 3);         // OpBitwiseAnd: the load, the shuffle's group and its source
    CHECK(count_op(out, n, 197) == 1);         // OpBitwiseOr: the shuffle's source
    CHECK(count_op(out, n, 77) == 1 && count_op(out, n, 82) == 1);   // the ballot word of the lane's group, put first
    CHECK(count_op(out, n, 345) == 1 && count_op(out, n, 339) == 1);
    int kept = 0;   // the rewritten results keep their ids, so their users are untouched
    for (size_t i = 5; i < n; i += out[i] >> 16) {
        unsigned op = out[i] & 0xffff;
        if (op == 199 && out[i + 2] == 10) ++kept;
        if (op == 345 && out[i + 2] == 11 && out[i + 5] != 10) ++kept;
        if (op == 82 && out[i + 2] == 12) ++kept;
    }
    CHECK(kept == 3);
    free(out);
    const uint32_t plain[] = {0x07230203, 0x00010300, 0, 4, 0, INST(4, TYPE_INT), 1, 32, 0};
    CHECK(!vkspv_lanes32(plain, WORDS(plain), &n, &count) && !count);
    return 0;
}

int main(void) {
    return test_no_contraction() || test_no_contraction_fma() || test_warp_sync() || test_lanes32();
}
