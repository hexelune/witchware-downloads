/* C | Orbitals | SwitchRecomp Windows/Linux x64 | UE5, minor version unverified */
#ifndef SWR_LAN_CONTROLS_H
#define SWR_LAN_CONTROLS_H
#include "rt.h"

/* Filter only the HID copy. Keep +/- available for menus and do not turn
   an action held through the release into a fresh button press. */
static inline PadState lan_filter_pad(PadState raw, int waiting, u64 *held) {
    const u64 menu=3ull<<10;
    *held&=raw.buttons;
    if (waiting) {
        *held=raw.buttons & ~menu;
        return (PadState){.buttons=raw.buttons & menu};
    }
    raw.buttons&=~*held;
    return raw;
}
#endif
