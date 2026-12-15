// C | Orbitals | SwitchRecomp 0.4.1 Vulkan, Windows/Linux | Unreal Engine 5, minor unknown
#ifndef ORBITALS_LOAD_WATCH_H
#define ORBITALS_LOAD_WATCH_H
#include <stdint.h>
#include "../../lan_transition.h"

// Sample sparse horizontal lines of the *game viewport*. The first two are
// black-background checks, the remainder cover the mascot and localized text.
enum { LOAD_ROWS = 26, LOAD_WIDTH = 2048 };
enum { LOAD_RGBA8, LOAD_BGRA8, LOAD_RGB10 };
static inline unsigned load_row(unsigned h, unsigned i) {
    if (i == 0) return h * 36 / 100;
    if (i == 1) return h * 55 / 100;
    return h * (695 + 6 * (i - 2)) / 1000;
}

// Only the two rows well above the loading animation can certify a scene.
// Require a band of lit pixels in both rows. Black fades, mascot flicker,
// text and a small overlay must never count as a visible movie.
static inline int load_scene_visible(const uint8_t *pixels, unsigned width, int format) {
    if (!pixels || width < 80 || width > LOAD_WIDTH) return 0;
    for (unsigned y = 0; y < 2; ++y) {
        unsigned lit = 0;
        for (unsigned x = 0; x < width; ++x) {
            const uint8_t *p = pixels + (y * width + x) * 4;
            unsigned peak = p[0] | p[1] | p[2];
            if (format == LOAD_RGB10)
                peak = ((p[1] & 3u) << 6) | (p[0] >> 2) |
                       ((p[2] & 15u) << 4) | (p[1] >> 4) |
                       ((p[3] & 63u) << 2) | (p[2] >> 6);
            if (peak > 15) ++lit;
        }
        if (lit < width / 10) return 0;
    }
    return 1;
}

static inline int load_visible(const uint8_t *pixels, unsigned width, int format) {
    unsigned outside = 0, left = 0, right = 0, text_rows = 0;
    if (!pixels || width < 80 || width > LOAD_WIDTH) return 0;
    for (unsigned y = 0; y < LOAD_ROWS; ++y) {
        unsigned ink = 0;
        for (unsigned x = 0; x < width; ++x) {
            const uint8_t *p = pixels + (y * width + x) * 4;
            unsigned r = p[format == LOAD_BGRA8 ? 2 : 0], g = p[1], b = p[format == LOAD_BGRA8 ? 0 : 2];
            if (format == LOAD_RGB10) {
                // Little-endian A2B10G10R10. Keep the upper eight bits per channel.
                r = (p[0] >> 2) | ((p[1] & 3u) << 6);
                g = (p[1] >> 4) | ((p[2] & 15u) << 4);
                b = (p[2] >> 6) | ((p[3] & 63u) << 2);
            }
            if ((r | g | b) <= 15) continue;
            // Dark padding on both sides and above distinguishes the loading
            // card from dialogue, title logos, subtitles and the split HUD.
            if (y < 2 || x < width / 9 || x >= width - width / 9) {
                if (++outside > width / 16) return 0;
            } else if (x < width * 45 / 100) {
                if (r + g + b > 100) ++left;
            } else if (r >= 45 && g >= 32 && b >= 20 && r + 6 >= g && g + 8 >= b) {
                ++ink;
            }
        }
        if (ink >= width / 90 + 1) ++text_rows;
        right += ink;
    }
    return left > width / 30 && right > width / 14 && text_rows >= 2 && text_rows <= 10;
}

typedef struct {
    uint64_t last_ns, first_ns, first_present;
    unsigned changes;
    int active;
} LoadWatch;

// Confirm a change twice. A pipeline stall can interrupt a genuine load
// for seconds. Discard partial evidence across a gap, never treat missing
// frames as ready. World wait can intentionally stop presentation during a
// movie read. Keep the active card until the transition's own time limit.
static inline int load_update(LoadWatch *s, uint64_t ns, uint64_t present, int visible, int world) {
    const uint64_t max_gap = world ? TR_WORLD_LIMIT_MS * 1000000ull : 15000000000ull;
    int lost = 0;
    if (s->last_ns && ns - s->last_ns > 1500000000ull) {
        s->changes = 0;
        if (ns - s->last_ns > max_gap) {
            lost = s->active;
            s->active = 0;
        }
    }
    s->last_ns = ns;
    if (visible == s->active) s->changes = 0;
    else if (!s->changes) {
        s->changes = 1;
        s->first_ns = ns;
        s->first_present = present;
    } else {
        // The mascot animation can disappear for 4-7 frames during the
        // same load. A slow disk can also stretch one frame for seconds.
        if (world && !visible && (ns - s->first_ns < 250000000ull ||
                                 present - s->first_present < 9)) return 0;
        s->active = visible;
        s->changes = 0;
        return visible ? 1 : -1;
    }
    return lost ? -2 : 0;
}

// Black is ambiguous even when the disk pauses for several seconds. Once
// a card was confirmed, keep it active through black frames until there is
// positive scene evidence. The transition deadline still runs on real time.
static inline int load_sample(LoadWatch *s, uint64_t ns, uint64_t present,
                              const uint8_t *pixels, unsigned width, int format, int world) {
    int card = load_visible(pixels, width, format);
    if (world && s->active && !card && !load_scene_visible(pixels, width, format)) card = 1;
    return load_update(s, ns, present, card, world);
}
#endif
