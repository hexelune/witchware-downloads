# v0.1.7 validation and settings compatibility

The integration starts at GitHub `dev` commit `8cc1c08`, which retains four original PR merges and five original contributor commits. The local release branch is `dev/v0.1.7`. The rollout starts with `v0.1.7-preview.1`. Historical candidate refs retain their original names. The table below records findings from the earlier integration. See the community test guide for current test scope. Use the [gameplay checklist](GAMEPLAY_VALIDATION_v0.1.7.md) to record results on the updated candidate. The GitHub integration run passed Ruff and the four Windows and Ubuntu Python jobs. [Launcher checks](https://github.com/Dimi-Sama/OrbitalsPCRecomp/actions/runs/46182550069)

## Issue status

| Issue | Finding and remaining validation |
| --- | --- |
| #31 Deep Matter Caves | Fixed. A RenderDoc capture of the door scene showed the ribbon's draws with valid positions but degenerate triangles: the index generator samples a two-texel table that the game binds as a buffer texture, and the renderer returned zeros for such a slot. Buffer textures read as images are now copied into small images. Tested from the reporter's checkpoint scene with the cut replayed and played by hand: the trail is drawn around the door's edge and the door opens. The reporter's confirmation on a real build is still awaited. The occlusion query pool retention is a separate fix. |
| #24 NUP and folder installs | Setup extracts the same base files from a synthetic mixed NUP as are present in the matching loose fixture. The report records the `0f8ef52cf4eee37628f366a539d5d6ad` executable for one run and two different shader inventories. For context, the alternate build in #31 has the larger inventory of 23,427 discovered and 23,417 prepared. That supports checking for content differences. A paired manifest, build ID and launch profile for each #24 installation would establish whether the files and icon settings matched. |
| #32 Invisible grappling tether | The reporter sees a working projectile and swing on an RTX 5070. #24 reports a grappling visual difference across installation paths on an RTX 4060. Its attachment does not identify a failed tether shader or show the indirect-count fallback. Vulkan replay does use a CPU count for indirect-count draws, which can skip draws before GPU-written counts are visible to the CPU. Shader or pipeline rejection, unsupported procedural primitives and buffer availability remain possible. The candidate records these outcomes in an opt-in capture. A matched capture with and without a grapple is needed to identify the tether draw and determine whether the reports share a cause. |
| #28 NUP metadata offsets | The integrated tests cover valid gap metadata, in-blob metadata, mixed packages, invalid extents, overlaps, hash failures and truncation. The contributor verified that the original archive installs. Real archive validation on this machine awaits the original game data. |
| #7 Campaign loading | The reported RDNA1 crash was resolved in v0.1.6 according to the reporter's two follow-up runs. No newer crash report appeared in the issue. Local RDNA1 campaign validation requires matching hardware and game data. |
| #22 Shader decoder | The failure path was the one-shot download of the pinned decoder source from GitHub Raw. Retries, progress, digest validation and cached offline rebuilds are in place. The Windows decoder rebuilt offline and exported the expected function. The original CachyOS network failure still needs confirmation on the reported system. |
| #8 Ultrawide and Skip Intro | The requested TV resolution, the actual source and the presented viewport are logged for comparison. The TV resolution hook is specific to the verified base build. Confirmation of the camera projection, HUD and split-screen at 21:9 and 32:9 requires side-by-side runs. Skip Intro requires identifying the startup clips and their initialization dependencies. It remains deferred. |
| #23 FPS counter | Both contributor commits are in local history with original author metadata. Launcher settings round-trip. The common overlay counts accepted swapchain presents. Actual corner placement, full-screen visibility, repeated resize behavior and Steam Deck Gaming Mode still need gameplay checks. |
| Audio report | A dedicated output worker already decoupled audio delivery from rendering in v0.1.6. Recovery and extra diagnostics now cover rejected output and stalled queues. Resolving the reported cinematic delay, movement echo and Bluetooth choppiness requires a comparable playback setup. |
| #4 Startup logo colors | Still open. The available logs do not identify a verified fix. Keep this separate from NUP parity until a matched input and profile test is available. |
| #2 Spaceship colors and #15 AMD corruption | Prior community fixes remain in the baseline. A new AMD gameplay replay is pending. |
| #11 AMD performance | Comparable frame-time and memory measurements require physical AMD hardware and the same scene and settings. No new performance numbers are claimed. |
| #1 Python, #13 moved installs, #14 portable data and #21 NUP setup | The earlier fixes remain in the baseline. The launcher suite exercises running from moved and portable profile layouts, compatible upgrades, failed setup rollback and NUP setup fixtures. The original Windows Python bootstrap failure remains closed. |

Sources for the most recent reports. [Deep Matter Caves](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/31) · [NUP versus folders](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/24) · [NUP offsets](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/28) · [Campaign loading](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/7) · [Shader decoder](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/22) · [Ultrawide](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/8) · [FPS counter](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/23) · [Audio report](https://www.reddit.com/r/SwitchPirates2/comments/1y5gh4h/release_orbitals_pc_recomp_v015_liftoff_first/)

## Settings compatibility

F10 changes saved by Liftoff sessions are imported when that game session exits. Steam Deck uses the Linux X11 path through Xwayland. Gaming Mode requires a test on the device.

| Setting | Windows | Linux and Steam Deck | Live application | Validation and limits |
| --- | --- | --- | --- | --- |
| Window mode | Liftoff and F10 | Liftoff and F10 | Swapchain resized with a 15-second rollback | Full-screen and minimized gameplay testing pending |
| Window resolution | Liftoff and F10 | Liftoff and F10 | Swapchain resize with rollback | F10 uses the 16:9 size presets. Wider and custom output sizes are selected in Liftoff |
| TV resolution and aspect ratio | Liftoff | Liftoff | Restart required | Guest hook is build-specific. Console-style, 21:9 and 32:9 viewport and camera comparisons remain pending |
| Internal 3D resolution | Liftoff and F10 | Liftoff and F10 | Live on main build `0f8ef52cf4eee37628f366a539d5d6ad` | F10 writes Unreal’s secondary screen percentage after frames begin. The synthetic test verifies reapplication to a replaced variable and restoration of its own default. Actual render-target changes and transition stability need gameplay checks |
| TV and Portable mode | Liftoff | Liftoff | Restart required | The mode is selected during guest startup |
| Graphics preset | Liftoff | Liftoff | Restart required | Presets seed Unreal settings at launch |
| Output upscaling and wide stretch | Liftoff | Liftoff | Restart required | Stretch changes presentation only |
| VSync | Liftoff and F10 | Liftoff and F10 | Swapchain recreated by the present thread | Unsupported immediate presentation falls back to FIFO. Repeated real-GPU switching remains pending |
| Frame rate and pacing mode | Liftoff and F10 | Liftoff | Restart required | F10 on Windows stores the choice for the next run. 60 FPS remains experimental |
| FPS counter and corner | Liftoff and F10 | Liftoff and F10 | Immediate | The contributor tested the original Windows overlay windowed and borderless at 4K. The adapted Vulkan path builds for Windows and X11, and launcher settings round-trip. Gameplay on both adapted builds and Gaming Mode are pending |
| Master volume | Liftoff and F10 | Liftoff and F10 | Immediate | Queue accounting tested. Playback hardware checks pending |
| Audio output device | System default | System default | Reopened on output failure | There is no in-game device picker. Live default-device changes on physical devices require validation |
| Keyboard player and mouse right stick | Liftoff and F10 | Liftoff, with capture toggle in game | Windows F10 updates immediately. Linux player assignment applies at launch | Linux F2 toggles mouse capture |
| Mouse sensitivity | Liftoff and F10 | Liftoff | Windows F10 updates immediately. Linux applies at launch | Settings persist in the launcher profile |
| Vibration | Liftoff and F10 | Runtime default | Immediate on Windows | Linux F10 has no vibration row |
| Controller icons | Liftoff | Liftoff | Restart required | Icon and button convention patches depend on the guest build |
| Gyro, pause button, sensitivities and calibration | Liftoff with SDL3 controller | Unavailable | Next launch | Linux gyro support remains unavailable |
| GPU write-back comparison | Liftoff | Liftoff | Restart required | Existing diagnostic switch |
| Skip Intro | Unavailable | Unavailable | Unavailable | Startup flow and save checks remain pending |

## Reports for maintainers

- **#31.** The report includes the checkpoint. The logs show the renderer ran out of occlusion query slots. The candidate fixes that allocator failure. Progression remains unverified until the player opens the door and continues past it after a checkpoint reload.
- **#24.** Compare both installs with the same base-only ExeFS and RomFS and the same Liftoff profile. The candidate records each install method and executable build ID, and reports the selected controller icon layout.
- **#22.** The candidate retries failed downloads and caches verified decoder source. If preparation still stops, the new launcher log names the failing component and server.
- **#32.** The working projectile and swing narrow the repro to rendering the tether. The next comparison needs the game build, install source and a capture from the same camera before and during a grapple.
