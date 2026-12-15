// C17 | Orbitals.exe | SwitchRecomp NVN Vulkan | UE5, minor version unverified
#include "../runtime/nvn/vk/vk_page_cooling.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>

enum { N = 16385 };
static uint8_t hot[N + 1], streak[N + 1];
static uint64_t uploaded[N + 1];
static _Atomic uint8_t pending[N + 1];

static void check(uint64_t base, size_t n) {
    memset(hot, 1, sizeof hot);
    memset(streak, 3, sizeof streak);
    for (size_t i = 0; i <= N; ++i) uploaded[i] = i + 1;
    uint64_t above = 0;
    for (unsigned tick = 0; tick < VKM_COOL_PERIOD; ++tick) {
        uint64_t count = vkm_cool_pages(base, n, 187 + tick, hot, streak, uploaded, pending, 1);
        assert(count <= (n / (VKM_COOL_PERIOD * VKM_COOL_GROUP) + 1) * VKM_COOL_GROUP);
        assert(!vkm_cool_pages(base, n, 187 + tick, hot, streak, uploaded, pending, 1));
        above += count;
    }
    assert(above == n);
    for (size_t i = 0; i < n; ++i) assert(!hot[i] && !streak[i] && !uploaded[i]);
    assert(hot[n] == 1 && streak[n] == 3 && uploaded[n] == n + 1);

    for (size_t i = 0; i < n; ++i) {
        hot[i] = i % 2;
        streak[i] = 2;
        uploaded[i] = 999;
    }
    assert(vkm_cool_pages(base, n, 240, hot, streak, uploaded, pending, 0) == n / 2);
    for (size_t i = 0; i < n; ++i) {
        assert(!hot[i]);
        assert(streak[i] == (i % 2 ? 0 : 2));
        assert(uploaded[i] == (i % 2 ? 0 : 999));
    }
}

static void check_pending(int stagger) {
    enum { PAGES = 2 * VKM_COOL_GROUP + 1 };
    const uint64_t base = UINT64_C(0x101000000);
    for (unsigned i = 0; i < PAGES; ++i) {
        hot[i] = 1;
        streak[i] = 3;
        uploaded[i] = 100 + i;
        atomic_store(&pending[i], 0);
    }
    // Two writes share a page. A different write covers the partial last group.
    atomic_store(&pending[3], 2);
    atomic_store(&pending[PAGES - 1], 1);
    uint64_t remaining = PAGES;
    for (unsigned period = 1; period <= 3; ++period) {
        const unsigned ticks = stagger ? VKM_COOL_PERIOD : 1;
        for (unsigned tick = 0; tick < ticks; ++tick) {
            uint64_t frame = period * VKM_COOL_PERIOD + tick;
            uint64_t count = vkm_cool_pages(base, PAGES, frame, hot, streak, uploaded, pending, stagger);
            assert(count <= remaining);
            remaining -= count;
        }
        assert(remaining == 3 - period);
        for (unsigned i = 0; i < PAGES; ++i) {
            int held = (i == 3 && period < 3) || (i == PAGES - 1 && period == 1);
            assert(hot[i] == held);
            assert(streak[i] == (held ? 3 : 0));
            assert(uploaded[i] == (held ? 100 + i : 0));
        }
        assert(atomic_load(&pending[3]) == 3 - period);
        assert(atomic_load(&pending[PAGES - 1]) == (period == 1));
        if (period < 3) atomic_fetch_sub(&pending[3], 1);
        if (period == 1) atomic_fetch_sub(&pending[PAGES - 1], 1);
    }
}

int main(void) {
    const size_t lengths[] = {0, 1, 15, 16, 17, 1024, 3839, 3840, 3841, N};
    for (size_t i = 0; i < sizeof lengths / sizeof lengths[0]; ++i)
        for (unsigned pool = 0; pool < 39; ++pool)
            check(UINT64_C(0x101000000) + pool * UINT64_C(0x400000), lengths[i]);
    check_pending(0);
    check_pending(1);
    puts("390 Vulkan cooling cases and 2 pending write-back cases passed");
    return 0;
}
