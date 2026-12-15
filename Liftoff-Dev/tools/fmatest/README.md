# FMA differential test

`fma_diff.c` builds the module's own fused multiply-add paths (`cpu.h`, `cpu_helpers.c`, compiled without `-mfma` as setup builds
the module) and compares them with the CPU's FMA instruction, which rounds once as the console does: random values, cancellations
(`c` close to `-a*b`), signed zeros, infinities, subnormals and the largest and smallest exponents. The second argument forces the
path of a CPU without FMA (`swr_fma_hw=0`). Needs an x86-64 CPU with FMA for the reference.

    x86_64-w64-mingw32-gcc -O2 -fno-strict-aliasing -fwrapv -w -I runtime tools/fmatest/fma_diff.c -o fma_diff.exe -lm
    fma_diff.exe 20000000      # hardware path
    fma_diff.exe 20000000 0    # emulated path

Results (i7-14650HX, 20,000,000 random cases, a quarter of them cancellations, plus the edge-case grid):

| Path | Before | After |
|---|---|---|
| f32 scalar / FMLA32 / v_fmla32 (both paths) | 2 differ | 0 |
| f64 without hardware FMA | 1,782,655 of 5 M differ (every cancellation) | 0 |
| f64 software (fma_sw64_), random bit patterns incl. subnormal results | | 0 |
| edge cases f32 / f64 | | 0 of 2,744 / 0 of 4,096 |

Without FMA the f64 path is an exact integer FMA (128-bit product and sum, one rounding to nearest even, subnormals and overflow).
