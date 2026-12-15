# Changelog — Liftoff (Orbitals PC Recomp)

The upstream recompiler's own history is in [CHANGELOG.txt](CHANGELOG.txt).

## v0.1.7.6-rc1 — Release Candidate (performance)

A test build focused on CPU performance, for the testers of [#11](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/11). **The game code has to be recompiled once** (Liftoff offers it; saves, settings and shader caches are kept).

- Graphics translation: the second recording thread now hands its work over in blocks, and descriptor sets are reused by their contents. On an RTX 5070 Laptop the translation thread went from 14.8 to 10.7 ms per frame. The second thread is on from 8 processors.
- Recompiled game code: scalar SIMD floating point and some vector forms run inline, reciprocal (square root) estimates come from tables, the game's memcpy/memset run as host calls, and condition flags stay in local variables when only the next instructions read them. On 2 cores of the laptop: 41.6 → about 44 FPS; with all cores the game threads are the limit (no change).
- Unlocked frame rate: the console display's vsync events now follow the unlocked rate; before, they stayed at 60 Hz and capped the game near 60 FPS.
- Installation from a NUP extracts its files side by side, largest first: −14 % on an SSD ([#63](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/63)).
- Recompilation compiles the largest generated files first, so the last core is not left with a big file ([#62](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/62)).
- Not in this build: FSR / DLSS (coming later). Steam Deck: the GPU is the limit there, expect little change.

## v0.1.7.5

- The game no longer closes itself after the window stays minimized for about two minutes ([#64](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/64)). With nothing shown while minimized, the game waited for its frames to be displayed and its own watchdog stopped it (`svcBreak`). Frames dropped while minimized now count as shown. Checked on an RTX 5070 Laptop: minimized for 200 s, then restored with a correct picture.
- Esc no longer closes the game: it was too easy to press by accident. Close the window or press Alt+F4 to quit; Esc still closes the F1 and F10 menus.
- Quick Update is enough from v0.1.7: the recompiled game code is unchanged.

## v0.1.7.4

- AMD GPUs on Windows: fragment shaders that read their quad neighbour (light lines along triangle edges, speckles) now use the quad operations the driver guarantees, as on Intel ([#49](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/49), [#57](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/57)). Checked on an RX 6750 XT and another AMD card; not validated on an RX 9070 XT. `NXRT_VK_QUAD_SHUFFLE=0/1` forces it off or on.
- AMD GPUs whose driver cannot run fragment shaders on 32 lanes: shuffles stay inside each 32-lane group instead of reading out of range ([#49](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/49)). `NXRT_VK_LANES32=0/1` overrides.
- Ultrawide: full-screen movies are shown at 16:9 of the same height, so the subtitles, "Hold B" and the loading icon are no longer squeezed ([#8](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/8)). Tested at 2560x1080 and 3440x1440; not on a real ultrawide monitor. `NXRT_MOVIE_16X9=0` turns it off.
- Audio: when the output device stalls and the queue fills up, playback now runs up to 5 % faster until the backlog is gone, instead of staying seconds behind ([#36](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/36)). The log line once a second also shows how many frames the device played in the wall time, to spot a device clock that is not 48000 Hz. The cause of a slow device is not known and external DACs are not tested.
- Quick Update is enough from v0.1.7: the recompiled game code is unchanged.

## v0.1.7.3

- Windows: the game and its code no longer stay locked after Liftoff was run as administrator ([#50](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/50)). Setup, updates, save restores and portable data moves build in folders that keep the destination's permissions. An installation already affected can be repaired from an administrator terminal with `icacls "<file>" /reset` on `Orbitals.exe` and `Orbitals_code.dll`, or reinstalled.
- "Optimize for this processor" works with Clang again: Zig refused the way the processor level was written ([#49](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/49)).
- `launcher.log` says why an operation failed (shader preparation, background jobs, menu actions), with local folders masked. A failed shader preparation only logged `phase=error` ([#56](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/56)).
- A Switch 2 game started without the Vulkan renderer now says to start it from Liftoff or `Play-Orbitals.ps1`, instead of stopping with `svcBreak` ([#48](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/48)).
- Two test switches under General > Diagnostics, off by default: write-back snapshots in video memory ([#11](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/11)) and precise multiply-add in shaders ([#15](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/15), [#49](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/49)). Neither is validated as a fix yet.
- The frame rate no longer drops with the water gun ([#51](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/51)): a range written by several dispatches is compared once per submission, not after each one. One run each on an RTX 5070 Laptop at the largest arc: 6.8 to 30.0 FPS. `NXRT_VK_WB_COALESCE=0` turns it off for diagnosis. Vulkan also logs write-back ring statistics, and `NXRT_VK_WB_RING_MB` sets the ring's size.

## v0.1.7.2

- A complete Orbitals package that a dump marks as a standalone update is now accepted as the game when it carries both ExeFS and RomFS ([#54](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/54)). Archive integrity, size and SHA-256 checks are unchanged, and a patch-only update is still refused. The main build ID is checked as soon as `exefs/main` is extracted, so an unsupported build stops before the RomFS is written, and the message names the build found. Orbitals PC Recomp still needs main build D6EFCC0A51C1C792E1A83D986077CE97; another build needs its own validated recompilation.
- Windows waits up to about 10 s (was 1 s) for antivirus or indexing software to release the freshly built folder before it fails to publish the installation ([#50](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/50)). A permanent lock still fails with the staged build and compiler cache kept.
- Game update 1.0.5 now ships its Vulkan pipeline seed (`tools/nxshader/pipeline_seeds/d6efcc0a….tsv`: shader keys and pipeline states only). A fresh installation makes its 1437 known pipelines on background threads while the game boots, instead of at their first draw. In a 3-minute co-op session with an empty pipeline cache this removed 601 on-the-spot pipeline creations (1.6 s in total, up to 11 ms each) on an RTX laptop ([#55](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/55)). Whether this explains the reporter's stutter is not confirmed.

## v0.1.7.1

- Windows setup checks the destination for permissions, locks and directory rename support before recompiling. Liftoff and RecompLauncher keep the staged game code and compiler cache when finalization fails. Close any apps using the folder and retry with the same source, destination and compiler. [#50](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/50)
- Windows setup checks directory junctions before compiling. If the check fails, move the kit and installation folder to a writable local NTFS drive. [#52](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/52)
- On Linux and Steam Deck, Easy Setup and Liftoff install .NET 10 and SPIRV-Tools locally without `sudo`. Setup uses Zig if GCC is unavailable. The Linux archive and AppImage support Quick Update from v0.1.7 with compatible game code, saves and shader caches.

## v0.1.7

v0.1.7 fixes the Deep Matter Caves door, makes the game's floating-point maths match the console's, adds field of view and a real ultrawide
camera, and cuts the time the game code takes to recompile. Game update 1.0.5 only. The game code is recompiled once after updating.
[Release notes](docs/RELEASE_NOTES_v0.1.7.md) · [Validation and settings compatibility](docs/VALIDATION_v0.1.7.md)

**Fixed**

- The glowing cut trail around the door of the Deep Matter Caves never appeared, so the door could not be opened ([#31](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/31)). The Niagara ribbon's index generator reads a two-value table that the game binds as a buffer texture and the shader reads as a 2D texture; the renderer returned zeros, so every triangle had no area. Buffer textures read as images are now copied into small images.
- Vulkan validation is off by default on Windows and Linux. It used about three quarters of the translation thread's time in one profiled scene. Thanks to [overling](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/45).
- Undefined colours where a shader writes a float colour into an integer render target ([#47](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/47)).
- Controllers: a device that sends nothing gives up its slot after 30 s and a controller that is used takes player 1; the Windows log lists every gamepad SDL offers ([#34](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/34)).
- Xbox and PlayStation icons and menu buttons work with game update 1.0.5. RecompLauncher and Quiver can choose the layout for a session.
- RecompLauncher setup retries a transient Windows directory lock when moving the new installation into place.
- Quick update reuses compatible Linux game code compiled locally with Clang, including through RecompLauncher.
- The renderer adds a Vulkan query pool when its 4,096 occlusion queries are all in use and keeps the results in order.
- Saves show their real date instead of 01/01/1970. Thanks to [pherrymason](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/46).
- AMD proprietary Windows drivers with at least 6 GiB of device-local memory retain Vulkan command pool memory at reset. Thanks to [pherrymason](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/37).
- Fixed the installation folder picker. Thanks to [pherrymason](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/25).
- Liftoff accepts NUP package metadata stored between the table of contents and the file data ([#28](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/28)). Thanks to [mario841859784](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/30).
- Shader preparation retries interrupted downloads, checks each against its pinned digest and keeps the decoder source for offline rebuilds ([#22](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/22)).

**Floating-point fidelity**

- Fused multiply-add is rounded once, as on the console (hardware FMA when present, an exact integer emulation otherwise), and the compiler no longer fuses operations the console would not. Hence the one recompilation after updating.
- The SIMD and floating-point helpers honour FPCR flush-to-zero and ARM's NaN order where the host differs. A test suite runs random AArch64 instructions on the QEMU CPU and compares them with the generated code.

**New**

- Field of view setting (70-150 %) in Liftoff and F10, applied while playing.
- Ultrawide (Hor+): the gameplay camera keeps its vertical view and shows more at the sides. The title screen, the main menu and full-screen movies are shown at 16:9, centred.
- The TV resolution works on game update 1.0.5 and can change while playing from F10, without recompiling.
- F10 on Windows and Linux lists the window, TV and 3D resolutions and shows a timed confirmation for window and TV previews.
- F10 switches between Standard, Sharp and FSR 1 upscaling while playing on Windows and Linux.
- Opening F10 on Linux keeps keyboard focus on the game window and avoids an X11 error in Steam Deck Desktop Mode.
- Liftoff > Tools > **Optimize compiled game**: recompiles with the functions this PC ran in the interpreter and a processor level of your choice (x86-64-v3 where the CPU and OS allow it); it can be stopped and keeps the old code until the new code passes its checks.
- Optional **Clang** (zig cc) for the game code, on Windows and Linux (also on the Steam Deck, which has no compiler): about 2-3 times faster to compile, the same speed in game. GCC stays the default.
- First setup lets players choose GCC or Clang in Liftoff, including when Quiver opens it. RecompLauncher offers **Compile with Clang** in Easy Setup.
- **Game update 1.0.5 only.** Setup refuses the base game 1.0.0 and says what to do (install your own 1.0.5 update, or stay on v0.1.6); saves belong to the profile and are kept.
- Liftoff previews a NUP's game, publisher and packages and explains when the base game is required. Thanks to [pherrymason](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/26).
- Unlocked frame rate (benchmark) in Diagnostics, two opt-in GPU synchronization tests, and the optional FPS counter with four corners. The FPS counter was initially contributed by KingsmanZer0.
- Added launcher checks on Windows and Linux with Python 3.12 and 3.14. Thanks to [pherrymason](https://github.com/Dimi-Sama/OrbitalsPCRecomp/pull/27).

**Faster**

- Function discovery at setup: about 66,000 game functions that the analysis misses are found in your own executable and compiled (+8 % FPS on a 4-core test, about 16 % less work on the game thread). Liftoff keeps the functions each session still had to interpret for the next compile.
- NVIDIA on Windows: device-memory write-back snapshots are enabled by default on qualifying cards (1080p co-op 54.6 → 58.4 FPS on an RTX 5070 Laptop). Linux uses host snapshots while the slowdown report is investigated.
- Recompilation uses one compiler job per usable logical processor within free RAM (25-37 % less compile time in constrained runs).
- Measurements: [docs/PERFORMANCE_v0.1.7.md](docs/PERFORMANCE_v0.1.7.md) · other recompilations: [docs/REFERENCE_PROJECTS_v0.1.7.md](docs/REFERENCE_PROJECTS_v0.1.7.md).

**Diagnostics**

- Where an AMD GPU stopped is recorded in stall and device-lost reports (VK_AMD_buffer_marker), for [#35](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/35).
- Guest threads are named "guest N" for profilers; audio output reopens the default device when the backend stalls, and logs show the device format, queue depth and underruns.

## v0.1.6

Liftoff adds quick updates, base-game installation from mixed NUP archives, portable profiles, new controller layouts and Windows gyro aiming.
TV mode adds high-resolution and experimental ultrawide output through 5120×1440. The runtime includes rendering fixes for NVIDIA and
RADV RDNA1, as well as a fix for long RomFS paths when launching through RecompLauncher or Quiver on Windows. [Release notes](docs/RELEASE_NOTES_v0.1.6.md)

## v0.1.5 — first public release

The first release in the public repository. It gathers the private developer previews v0.1.5-preview.1 to .3 on top of v0.1.0;
details in [docs/RELEASE_NOTES_v0.1.5.md](docs/RELEASE_NOTES_v0.1.5.md).

- **Launcher**: a new title screen, a demoscene screen for the recompile and another for the shader preparation, the installation
  bar following the recompile, outdated-game detection with a recompile that keeps the saves, update checks and downloads (checked
  against the release's SHA-256), Linux dependency messages per distribution.
- **Linux AppImage** (`tools/release/make_appimage.sh`).
- **Prepare shaders**: the 23,134 shaders translated before the first session; no console windows on Windows.
- **Rendering**: fires, smoke, exhaust, thrusters and the rainbow curtain drawn; the flashes after the opening film fixed; on AMD,
  Intel and the Steam Deck, 32-lane subgroups and shared memory kept in order (the space scene's sprites, the cutscene's curtain).
- **Linux**: memory checks without `/proc/self/maps` (the stutter, and movies behind their sound).
- **Performance**: the Performance preset (720p 3D), long submissions handed to the GPU every 4 ms, the flight recorder off for
  players.

The entries below are the private history before v0.1.5.

## v0.1.0 — Private Developer Preview

- Includes the RC4 runtime, launcher, installer and AOT function discovery.
- Adds optional offline shader prewarm for existing NVN2 captures. It verifies capture keys, validates SPIR-V, reuses verified cache entries and reports progress as JSON. [Offline shader prewarm](docs/SHADER_PREWARM.md)
- 30 FPS is recommended. 60 FPS is experimental. First-session shader pauses, graphics differences and Linux or Steam Deck limitations remain possible. Network play is unavailable. [Known issues](KNOWN_ISSUES.md)
- The planned GitHub distribution is a prerelease in the private repository. The archives contain the runtime, launcher and tools. Installation requires the player's own game data. [Building and installation](BUILDING.md)

## v0.1.0-rc4 — Private Release Candidate (2026-11-23)

- The recompiler discovers more native entry points from packed relative relocations in the game executable, before the first launch.
- A transient Windows file lock can be retried by the live shader translator. The retry keeps the original shader and cache format.
- Vulkan preserves copies into storage-backed 3D textures across later uploads and groups the synchronization around GPU memory readbacks.
- The runtime skips the interpreter bookkeeping lock for previously recorded entry points and logs the native module's entry count.
- Existing Windows installations can rebuild the game module with `-RebuildCode`.


## v0.1.0-rc3 — Private Release Candidate (2026-11-23)

- The launcher's **Controls** tab lists gamepads, saves the keyboard and mouse player, and configures the mouse camera and sensitivity per profile.
- Both players can receive rumble on compatible controllers. The runtime converts Switch HD Rumble commands to PC motor intensities.
- Keyboard and mouse take over Player 1 when its controller is absent. Assign them to Player 2 for co-op with one controller.
- Mouse camera and trigger clicks work through the desktop backends. F2 toggles capture during play.


## v0.1.0-rc2 — Private Release Candidate (2026-11-23)

- Linux x86-64 can install from ExeFS and RomFS in the launcher with a native GCC build and the runtime included in the archive.
- The launcher opens the signed-in GitHub release page for private previews and offers separate scene and output resolutions.
- Windows offers live 3D resolution in the F1 menu. The 30 FPS async replay mode is available in Graphics.
- CPU work is reduced in Vulkan descriptor binding and write-back bookkeeping, and in selected ARM vector instructions.
- Live shader translation prioritizes requests from the current session, publishes ready shaders sooner and handles Windows cache replacements.
- Windows audio output retains packet deadlines when a busy CPU delays a wakeup.


## v0.1.0-rc1 — Private Release Candidate (2026-11-22)

The candidate for v0.1.0, for a fresh-install test on other PCs. Everything below under v0.1.0, plus:

- First session validated on a fresh install with the stepped test (`tools/visual_suite/stepper.py`, each input sent when the game shows
  the screen it expects; its clock leaves out the shader waits): title to the colony corridor in co-op, 0 draws skipped, the corridor lit
  as in the next session (player 2's view: mean luma 53.9 vs 51.9), 134 s of shader pauses in 392 s; 202 s and no pause with the cache.
- Launcher in English (values saved by the earlier French interface still load), `Orbitals-Launcher.bat`, the monitor's native
  resolution first in the output sizes, the release / commit / Vulkan device in bug reports and on the home page.
- The runtime's log names the release and the commit it was built from (`switchrecomp.py release_id`, a `COMMIT` file in archives).
- Graphics settings: the user layer's `DeviceProfiles.ini` is ignored by the game; individual quality variables through `Scalability.ini`
  apply but changed nothing measurable (Intel UHD 4.0 vs 4.0 FPS): no new setting offered (GRAPHICS_SETTINGS.md).
- The French development logs and the first PC settings prototype leave the public tree; their findings are in
  docs/DEVELOPMENT_NOTES.md.

## Developer Preview baseline before RC1

These are the features and measurements that preceded the release candidates. [Known issues](KNOWN_ISSUES.md)

### What works

- Windows 10/11 x64 and Linux x64 / Steam Deck: boot, menus, intro video, character select, the opening chapter, two-player local co-op
  in split screen, controllers and keyboard, audio, Bink cutscenes, saves.
- The 30 FPS reference mode (the game's own pacing) and an **experimental** 60 FPS mode (`ue_fps=60`, real frames, game speed preserved).
- NVN2 → Vulkan renderer with shaders translated while the game runs, shader and pipeline caches per game folder.
- A reproducible build from your own copy of the game: `tools/release/setup-windows.ps1` (Windows) and the Linux / Steam Deck cross
  build (BUILDING.md), every build tool downloaded from its official source and checked against a pinned SHA-256.
- A desktop launcher (profiles, settings, bug reports) and a command-line bug report exporter that never includes saves or game files.
- Launcher **Install from my files** (Windows): the player's own `exefs/` + `romfs/` go through the setup (official build tools,
  pinned SHA-256, the game's code recompiled on the PC), with step progress and a log; the new installation is selected at the end.
- Launcher **Graphics** tab: presets High (the game's own rendering, 3D 1920×1080) and Low (the game's handheld 3D resolution,
  1600×900: +30 % co-op FPS on an Intel UHD), Custom; 30 FPS reference / 60 FPS experimental with its warning; output size kept apart
  from the 3D resolution; display mode, VSync; reset; saved per profile and applied per session. Unreal's scalability groups,
  `r.ScreenPercentage` and the game's dynamic resolution were measured and are not offered (GRAPHICS_SETTINGS.md).
- The SwitchRECOMP startup screen (required by NOTICE.txt) is now shown by the Vulkan renderer too; it was only drawn by the OpenGL
  one. The window title is the game's name (the credit stays on the startup screen and in the README).
- Clean-install test of the Windows archive (fresh folder, launcher path, the player's own files): it found and fixed a setup that could
  not start `Install.bat` from the launcher; the full install then took 36 minutes on the laptop (downloads 30 s, recompilation the rest).
- First session on a fresh install: before a command list is replayed, the shaders it binds that are not translated yet are sent to the
  translator in one batch and the renderer waits for them (`NXRT_SHADER_WAIT_MS`, 15 s cap, on when the live translator runs). Measured
  on a clean install: 350,318 draws skipped and a much darker colony corridor before; 0 skipped, 88 s of pauses in a 9-minute first session
  after. Later sessions are unchanged (cache).
- Linux: the game stops on SIGTERM again (Steam's Stop, the launcher, `orbitals-deck.sh`): SDL's signal handlers had turned it into a
  quit event nobody read. The launcher's first session reuses the game folder's shader cache (a Steam Deck cannot translate shaders).

### Graphics fixes included (since the first playable builds)

- Main menu: the illustrated planes and the logo were invisible (vertex fetch buffers taken for 2D images by a SPIR-V edit).
- High-five cutscene: Maki and Omura disappeared for 18 frames (same cause).
- Left half of the menu darkened, pink title screen (layered render targets: every layer is now rendered).
- Black views inside environments (walls not rendered: same vertex fetch defect).
- NVN2 buffer reads: bindless storage images and buffer textures bound (`img_ubo`, `tbuf_ubo`, `tex_ubo`).
- Translator SPIR-V edits: wrapped bindless fetches as texel buffers (`5b84511`), size queries of bound volume textures (`6925916`),
  vertex fetch buffers whose id equals a capability number (`0ac42cb`: the 59 corrected modules of the reference cache, about 45
  vertex shaders with Unreal's manual vertex fetch and 4 compute shaders, all passing `spirv-val`; `tools/nxshader/nxs_reedit.py`
  applies the current edits to an existing cache without retranslating).
- **New in v0.1 — Intel GPUs:** white triangle edges on dark surfaces. Fragment shaders compute derivatives with subgroup shuffles across
  the 2×2 quad; Intel's driver leaves helper invocations out of plain shuffles. In-quad shuffles now go through
  `OpGroupNonUniformQuadSwap` (helpers take part) on Intel; `NXRT_VK_QUAD_SHUFFLE=0|1` overrides. Same pictures on NVIDIA with the
  path forced on (GRAPHICS_ACCURACY.md).
- **New in v0.1 — devices without `shaderStorageImageReadWithoutFormat`:** compute shaders reading storage texel buffers declared
  without a format get a variant that declares the bound view's format when the device cannot read that format without one
  (`VK_FORMAT_FEATURE_2_STORAGE_READ_WITHOUT_FORMAT_BIT`); `NXRT_VK_TBUF_TYPED=0|1|2`. `tools/vk_format_probe.c` prints what a GPU
  supports.

### Performance (measured, see PERFORMANCE_ROADMAP.md)

- Lazy write-back shadows (`NXRT_VK_SHADOW_LAZY`, on): laptop co-op at 60 mode 46.6 → 51.7 FPS, translation thread 18.8 → 16.2 ms CPU a
  frame, no image change (check mode: 0 differences).
- GPU comparison of write-backs (`NXRT_VK_WB_GPU=1`, on in the launch scripts): +4.9 % co-op FPS on the Steam Deck, 534,027 ranges
  checked against the CPU comparison with 0 differences.
- Linux: `GetCurrentThreadId` cached per thread (a system call each time before): +19 % co-op FPS on the Steam Deck.
- NVN translation on its own thread, inline AdvSIMD floating point forms in the recompiled code, Steam Deck GPU clock policy with a
  validated restore on exit.

### Not included

Online and LAN play (postponed; experimental branches are kept apart), temporal FSR, DLSS, XeSS, frame generation, 120 FPS.
