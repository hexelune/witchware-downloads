# Gameplay checklist for v0.1.7-preview.1

Use a test profile with copies of saves. Keep the existing installation and shader cache.
For a runtime-only comparison, start Liftoff with `--runtime-override` pointing to the
standalone candidate runtime. Use the same driver, save, camera and 30 FPS Reference
pacing. Record the release, main build ID and install source in each result.

- [ ] **Deep Matter Caves.** Load the #31 co-op checkpoint at two of three energy beams.
  Cut the door on the same path and check that the cutting trail persists. Open the door
  and advance the objective. Load the starting checkpoint again and repeat. Mark the
  blocker fixed only after the door opens and progression succeeds. [Issue #31](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/31)
- [ ] **Tether and install parity.** At the same grapple point, compare the original runtime
  and candidate with the same game files. Fire into open space, attach and swing. The
  visible tether must follow the working projectile and player during each phase. Then
  compare base-only NUP and equivalent loose ExeFS/RomFS with identical file hashes, build
  and settings. Record shader counts, logo colours and controller icons. Revisit the scene
  with warm shaders. [Issue #32](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/32) · [Issue #24](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/24)
- [ ] **Tether diagnostics if invisible.** Save a Liftoff report soon after reproducing.
  For a focused trace, relaunch from a shell with `NXRT_VK_FLIGHT=1` and use F5 just after
  deploying the grapple, with the idle action and swing in the same camera shot. Keep
  `index.txt` and `rows.bin` from the flight capture. Compare frame rows using
  `python tools/claude_laptop/flight_read.py rows CAPTURE_DIR FRAME_NUMBER`.
  Look for missing shaders or buffers, unsupported primitives, and rows marked `mdi_cut`
  where `gpu_count` exceeds `draw_index`. The GPU count is sampled after the replayed work,
  so check ordering before treating a discrepancy as the cause. Review attachments before
  sharing. Save files and the raw frame recording are optional for the initial report.
- [ ] **3D and presentation.** On the supported main build, toggle F10 3D resolution
  between 540p, 900p and Default while staying in the same scene. Verify the 3D render
  targets change and confirm the HUD stays at output resolution. Repeat after a checkpoint
  reload. Test keeping and reverting window size, VSync and fullscreen changes. Relaunch
  separately at 16:9, 21:9 and 32:9 and compare scene edges, HUD and split-screen framing.
  [Issue #8](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/8)
- [ ] **FPS overlay.** On Windows and Linux, start gameplay, toggle the counter with F10,
  move it through all four corners and compare its reading against 30 FPS Reference.
  Switch window mode and VSync and confirm it remains visible and persists after relaunch.
  Repeat in Steam Deck Desktop and Gaming Mode with L + R + Plus. [Issue #23](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/23)
- [ ] **Remaining playback and performance.** Watch the startup logos and a story cinematic,
  then play and switch between wired and Bluetooth audio. Compare a repeated warm scene on
  AMD or Steam Deck with flight tracing off. Record frame times, GPU work and wait times
  for the same preset, resolution and scene. [Issue #4](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/4) · [Issue #11](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/11)
