# Liftoff v0.1.7

v0.1.7 fixes the Deep Matter Caves door, makes the game's floating-point maths match the console's, adds field of view and a real ultrawide
camera, and cuts the time the game code takes to recompile. It supports game update 1.0.5 only.

## Before you update

- **Game update 1.0.5 only.** Setup refuses the base game 1.0.0 with an explanation; an existing 1.0.0 installation shows "1.0.0: INSTALL 1.0.5"
  and asks before it starts. Install the 1.0.5 update from your own copy (a NUP with the base game and the update, or a folder with the update
  applied), or stay on v0.1.6 to keep playing 1.0.0. Saves belong to the Liftoff profile and are kept: the same save loads on 1.0.0 and 1.0.5.
- **One recompilation after updating.** The generated game code changed for floating-point accuracy and controller layouts, so Liftoff recompiles your copy of
  the game once. Liftoff checks the executable build, the module fingerprint and the runtime contract and says whether it is a **Quick update**
  or **Recompilation required**. Existing shader translations are reused; a changed runtime can rebuild driver pipelines as needed.
- Nothing of the game is included or downloaded. Everything specific to it is generated on your PC from your own copy.

## Fixed

| Issue | What was wrong | In v0.1.7 |
|---|---|---|
| [#31](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/31) Deep Matter Caves door | The laser hit the door and made sparks, but the glowing trail around its edge never appeared, so the door could not be opened. | Fixed. The trail is a Niagara GPU ribbon. The compute shader that builds its triangles reads a two-value table (0 and 1, the side of each vertex) that the game binds as a buffer texture while the shader reads it as a 2D texture. The renderer returned zeros for that combination, so every triangle had no area. Buffer textures read as images are now copied into small images. The door opens once its whole edge is cut. |
| [#47](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/47) Split-screen glitches in the reactor cassette mission | A shader wrote a float colour into an integer render target, which leaves undefined values in Vulkan. | The shader now writes the same bits as on the console. The reported mission still needs a retest. |
| [#45](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/45) Vulkan validation layer on by default | The shipped build requested `VK_LAYER_KHRONOS_validation` on every launch. The layer used about three quarters of the translation thread's time in one heavy scene. | Validation is off by default on Windows and Linux across all launch paths. |
| [#34](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/34) Controllers do not control anything | A wireless receiver or virtual pad lists a device that sends nothing, and it kept player 1. | A device that sends nothing gives up its slot after 30 s, once a session, and a controller you use takes player 1. The Windows log lists every gamepad SDL offers, with its VID:PID. |
| Xbox and PlayStation layouts | Game update 1.0.5 kept the Nintendo menu buttons and icons when another layout was selected. | Xbox uses A to confirm and B to go back. PlayStation uses Cross to confirm and Circle to go back. Both layouts keep jump on the bottom button. |
| [#28](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/28) NUP metadata outside the blob region | Valid NUP v1 archives were rejected. | Package metadata between the table of contents and the file data is accepted. |
| [#22](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/22) Shader archive decoder could not be built | The one-shot download of the decoder source failed. | Interrupted downloads are retried, each download is checked against its pinned digest, and the decoder source is kept for offline rebuilds. |
| Save dates | The continue screen showed 01/01/1970. | Saves carry the real date and time. |
| Occlusion queries | The renderer ran out of its 4,096 occlusion queries near some scenes. | A new query pool is added when all slots are in use and results keep their order. |
| AMD Windows frame pacing | Releasing command pool memory on every reset led to frequent kernel allocations on AMD's proprietary driver. | The driver keeps command pool memory at reset when its largest device-local heap is at least 6 GiB. |
| Installation folder | Choosing a custom installation folder raised an error. | Works on Windows and Linux. |

## The game's floating-point maths now matches the console's

The recompiled code used to round a few operations differently from the console's ARM cores. v0.1.7 fixes this at the source:

- **Fused multiply-add** is rounded once, as on the console: with the hardware instruction when the PC has it, with an exact integer emulation
  otherwise, and the compiler is told not to fuse operations the console would not. 20 million random operations show no difference against
  the reference.
- **FPCR flush-to-zero and ARM's NaN order** are honoured in the SIMD and floating-point helpers where the PC's hardware differs.
- A test suite runs random AArch64 instructions on the QEMU CPU and compares them with the generated code, so no ARM machine is needed.

## New

- **Field of view** (Liftoff Graphics > Display and F10 Graphics): 70 % to 150 % of the game's own, applied while playing.
- **Ultrawide (Hor+).** With a TV resolution wider than 16:9 the gameplay camera keeps its vertical view and shows more at the sides, instead of
  side bars or a cropped split screen. The title screen, the main menu and full-screen movies are shown at 16:9, centred, instead of stretched
  or smeared.
- **TV resolution while playing.** On game update 1.0.5, F10 can change TV resolution during a session. The Windows and Linux menus list the same
  window, TV and 3D resolutions. TV includes 2560×1440, 2880×1620 and 3200×1800 alongside 1080p, 4K and ultrawide modes.
  Window and TV previews show **Keep** and **Revert** buttons and return to the previous setting after 15 seconds.
  The Linux menu keeps keyboard focus on the game window, which avoids an X11 error on Steam Deck Desktop Mode.
- **Upscaling filter.** Switch between Standard, Sharp and FSR 1 in F10 on Windows and Linux. The filter applies when the window
  enlarges the game's picture.
- **Optimize compiled game** (Liftoff Tools). Recompiles the game code with the functions this PC actually ran in the interpreter, and with a
  processor level of your choice: "For any processor" or "For this processor" (x86-64-v3, AVX2) where the CPU and the OS allow it. It can be stopped, and the
  old code stays in use until the new code passes its checks.
- **Clang as an optional compiler, on Windows and Linux.** Choose GCC (default) or Clang (zig cc, downloaded once and checked: 88 MB on Windows, 54 MB on
  Linux). Clang compiles the game code about 2 to 3 times faster with less memory, and the game runs at the same speed. `setup-windows.ps1 -Clang` does the
  same from the command line. With the prebuilt Linux runtime, Clang can compile game code on Steam Deck without GCC. The 1.0.5 module compiled on a
  Steam Deck OLED in 58 minutes (plus 4 to link), and the game ran from it.
- **Compiler choice at setup.** Select **GCC** or **Clang** before pressing **Install** in Liftoff. This also applies when Quiver opens Liftoff.
  In RecompLauncher, enable **Compile with Clang** in Easy Setup to use it when the game code needs to be built.
- **Unlocked frame rate (benchmark)** in Settings > General > Diagnostics removes the 60 FPS cap to measure a PC's headroom. It is a measurement
  mode, not frame generation, and it is off by default.
- The FPS counter is optional, with four corners, and F10 opens PC Settings on Windows and X11 (on a controller, L + R + Plus). Window size changes
  revert after 15 seconds unless kept.
- Two opt-in tests for slow GPU synchronization ("Wait on the GPU target fence", "Wake the completion thread") for players with slow frame pacing.
- Liftoff previews a NUP's game, publisher and package information, and explains when the base game is required.
- **RecompLauncher and Quiver.** The shared manifest offers Nintendo, Xbox and PlayStation button layouts for the current session.
  Choose **Liftoff profile** to use the saved layout. RecompLauncher uses **Prepare** to update game code. Quiver opens Liftoff when the installation needs an update.

## Performance

Gains depend on the PC and the scene. The measurements, the method and what was tried without a gain are in
[PERFORMANCE_v0.1.7.md](PERFORMANCE_v0.1.7.md); how the other Switch 2 recompilations compare is in [REFERENCE_PROJECTS_v0.1.7.md](REFERENCE_PROJECTS_v0.1.7.md).

- **Function discovery.** Setup finds about 66,000 game functions that the analysis misses, from your own executable, and compiles them: no
  interpreter for them. +8 % FPS on a 4-core test and about 16 % less work on the game thread.
- **Adaptive compilation.** Liftoff keeps the functions each session still had to interpret, tied to the game's build ID, for the next compile.
- **NVIDIA on Windows:** the snapshot used to compare each compute dispatch's write-back is taken in GPU memory by default on qualifying discrete cards.
  That change went from 54.6 to 58.4 FPS in 1080p co-op on an RTX 5070 Laptop. Linux uses host snapshots while the reported Linux slowdown is investigated.
- **Recompilation:** one compiler job per logical processor that free memory allows (it used half of them, at most 6): 25 to 37 % less compile time.
  `ORBITALS_COMPILE_JOBS=<n>` fixes the count.
- **Validation off** by default (see #45 above).

## Diagnostics

- Where an AMD GPU stopped is recorded in stall and device-lost reports (VK_AMD_buffer_marker), for [#35](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/35).
- Guest threads are named "guest N" for profilers and debuggers on Windows.
- An opt-in Vulkan capture records why draws were skipped and whether indirect arguments came from the GPU.
- Audio output attempts to reopen the default device if the backend stops consuming samples or rejects a write. Logs include the device format,
  queue depth and underruns.

## Known issues

- **Audio:** the game produces at most one audio buffer ring (2,048 frames) per game frame. Below about 24 FPS, for example co-op on a Steam Deck, the
  sound has short gaps; progressive distortion and gaps reported on some PCs are still being investigated. [#36](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/36)
- **Picture freezes after the first cutscene in co-op on an RX 9070 XT** ([#35](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/35)): the cause is not found; this
  version records more where the GPU stops.
- **Low frame rates** still need testing on the affected PCs. Follow-up reports from AMD and NVIDIA systems are tracked in [#11](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/11), including the RTX 5070 Ti report moved from [#33](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/33).
- **NVIDIA on Linux.** The performance and stutter report on an RTX 5080 with shaders already prepared still needs a same-scene comparison.
- **NUP and folder installs.** The closure of [#24](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/24) cites fixes for startup colours, the tether and PlayStation prompts. A same-profile comparison of shader counts is still pending.
- **Steam Deck report on v0.1.6** ([#48](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/48)) needs the reporter's log.
- The game's online and LAN modes are not part of this project.

## Planned for a future version

Temporal FSR, DLSS and frame generation.

## Credits

- **pherrymason** fixed the installation folder picker, added the NUP preview and the cross-platform launcher checks, kept command pool memory at reset on AMD's Windows driver, and fixed
  the save dates. [PR #25](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/25) · [PR #26](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/26) · [PR #27](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/27) · [PR #37](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/37) · [PR #46](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/46)
- **mario841859784** diagnosed and fixed the NUP metadata offset handling. [PR #30](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/30)
- **Xarishark** built the RecompLauncher setup and play integration used by the updated manifest. [Community credits](../README.md#community-credits)
- **overling** found that v0.1.6 shipped with the Vulkan validation layer on, measured its cost with the built-in profiler and shared the data. [Issue #45](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/45)
- **Gertjan777** reported the Deep Matter Caves door with a checkpoint and a detailed co-op reproduction that made the fix possible. [Issue #31](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/31)
- **ViniciusStanula** gathered diagnostics and frame data for the freeze on an RX 9070 XT. [Issue #35](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/35)
- **Gustavoxmv** reported the glitches of the reactor cassette mission. [Issue #47](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/47) ·
  **ShayneVi** reported the controllers that did nothing and asked for `.nup` support. [Issue #34](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/34) ·
  **Kendoismebutmaybenot** ([#33](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/33)), **Grazorus** ([#11](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/11)),
  **gsorrelm** ([#32](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/32)), **slimx** ([#22](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/22)) and **rodrigeoBR** ([#24](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/24)) reported performance, grappling hook, shader preparation and installation problems.
- **xxpenetratorxx12-source55** and **nyle1910** reported the audio problems. [Issue #36](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/36)
- **KingsmanZer0** contributed the in-game FPS settings and the Vulkan present overlay. [Issue #23](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/23)
- **asdad3mgg-boop** asked for ultrawide support, which led to Hor+. [Issue #8](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/8)

The earlier community credits are in the [README](../README.md#community-credits).
