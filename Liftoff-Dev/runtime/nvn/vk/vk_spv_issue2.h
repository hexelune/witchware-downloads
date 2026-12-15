#pragma once
#include <stddef.h>
#include <stdint.h>

// Return a replacement module owned by the caller, or NULL. Return counts of zero
// for unchanged modules and leave the input untouched.
// fma: GLSL.std.450 Fma results too, so that a driver computes them fused and as written (#15, #49: AMD).
uint32_t *vkspv_no_contraction(const uint32_t *words, size_t n, size_t *out_n, unsigned *count, int fma);
uint32_t *vkspv_warp_sync(const uint32_t *words, size_t n, size_t *out_n, unsigned *control, unsigned *memory);
// #49, #57: a fragment shader written for 32 lanes, run on more. It reads its lane modulo 32, shuffles stay in its own 32 lanes and a
// ballot's first word is that group's. *count is the number of instructions rewritten.
uint32_t *vkspv_lanes32(const uint32_t *words, size_t n, size_t *out_n, unsigned *count);
