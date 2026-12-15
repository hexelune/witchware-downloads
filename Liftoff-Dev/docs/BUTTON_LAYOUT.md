# Button layouts

Orbitals.ini supports two opt-in settings (restart after changing them):

```ini
button_layout=playstation
button_accept_bottom=1
```

`button_layout` accepts `auto` (Windows launcher default), `nintendo`, `xbox`, or `playstation`. Nintendo
installs no button hooks and creates no overlay. `button_accept_bottom` defaults
to `0`; with Xbox or PlayStation, `1` uses bottom accept and right back without
moving jump from the bottom button. Other runtime defaults are unchanged.
The Win32 backend publishes local controller families to the prompt wrappers.
Auto keeps the original action mapping and selects the symbol set at lookup.
Shared offline prompts follow the latest controller button press. Networked
prompts use local slot zero. Cached widgets can refresh on the next menu open.
Keyboard prompts are preserved.

The Windows Vulkan renderer recognizes the lobby's original flipbooks by
size, format and content hash. It selects a local replacement for each slot.
Mixed layouts use per-side join icons in the matching lobby passes. Missing
images fall back to the original. The PC launcher prepares pad_art locally.
Room peers exchange only the selected layout code in unused virtual port
fields of authenticated v2 CONFIRM messages. Legacy peers use the local layout.
The environment override SWR_BUTTON_LAYOUT lasts for a single launch.

## Build and integration

The hooks target game update 1.0.5. Rebuild the runtime **and regenerate the game
code module** with this checkout's `switchrecomp.py`. Both icon lookups use
`CALLDYN`, including tail calls. Before installing the hooks, the runtime verifies
the game build and instruction signatures. The icon hooks also check the module's
`swr_dynamic_calls` export. Liftoff requires a matching module at startup, so
existing installations need a one-time recompilation.

The dedicated `runtime/orbitals_buttons.c` API is independent of gyro. Its private
helper header is compiled by the real-C regression fixtures. The action wrapper
collects bounded, validated icon pairs before calling the game and subsequently
touches only the caller's output slot. Missing, NULL, ambiguous or malformed
replacements retain the original icon. The separate per-key lookup falls back to
the original platform when the selected layout has no usable texture.

Bottom acceptance swaps the checked EKeys accept/back copies after their static
initializer; it does not swap physical face-button input. Enhanced Input redirects
are made identity mappings before the original virtual call, excluding destructors,
with no object reads after that call. A generated Game.ini overlay supplies the PC
UI contexts only when bottom acceptance and a non-Nintendo layout are both enabled.
Selecting Nintendo on restart stops applying that overlay.

Bottom acceptance requires directory-backed RomFS and permission to write the generated
overlay beside the executable. The runtime verifies that the generated `Game.ini`
was mounted before enabling the accept/back and input redirect hooks. With
`romfs.bin` or a failed overlay, it keeps the original button positions and can
still use the selected prompt graphics.

**Limitation:** the redirect wrappers cover shared UObject virtual functions, so
unrelated objects also pay the receiver check. This is the original implementation's
broad hook, not a verified narrow Enhanced Input consumer hook. The observed paths
worked, but that does not prove every future context is covered.

## Evidence and limits

Extracted from `d393b41` on `night/orbitals-20261126`. The original implementation's
`docs/dev4k/BUTTON_LAYOUT.md` records live PlayStation/Xbox prompts, bottom accept,
right back, both players' pause/settings flows, seat exits and bottom-button jumps.
That source also records the unsuccessful controller-artwork experiment; its hook
is excluded here. Historical screenshots and benchmark logs are not distributed
with this extraction.

The source's `docs/dev4k/LAYOUT_BENCH.md` records eight alternating Nintendo/PlayStation
co-op runs: mean FPS differences of approximately +0.14% at 1800p and -0.21% at 2160p,
within repeated-run variation. These are historical results for the original full
runtime, not performance measurements of this branch or evidence of stable 60 FPS.

Asset-free tests exercise real C wrappers and generated A64 caller fixtures,
including fallback, malformed maps, object retirement, preserved registers and
outputs, and bounded trace logging.
Run `python3 -m unittest discover -s tests -p test_button_layout.py -v`.
Set `ORBITALS_MAIN_BIN` to your own decompressed 1.0.5 main.bin to verify the icon
and menu key signatures against the game image. That check skips when the local
file is unavailable. `SWR_ICON_TRACE=1` enables bounded prompt diagnostics.

Review confirmed the default/build-ID guards, capability refusal and destructor
exclusion by inspection (and destructor addresses against the binary). The current
tests do not independently catch removal of each of those installation guards or
the NULL Switch-texture skip; these remain coverage gaps, not live-game validation.
