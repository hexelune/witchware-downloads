# Experimental LAN loading coordination

Both games opt in. The faster player sees **LAN WAIT** in the top left while movement and action buttons are held. The scenes can still look different during this interval. A loading screen can fade, audio can play and a cutscene can advance. Unreal continues running on both PCs.

## Run on both PCs

Use the same game version and a runtime built with these changes. Use Vulkan. Follow the [LAN setup guide](NATIVE_LAN.md) for addresses, the shared key and local prerequisites. With the source launcher, run the following from the repository root on each machine.

```shell
python -B tools/native_lan/launch.py menu --sync-loads
```

Linux can use `python3`. The option also works with the `host` and `join` subcommands. Other launchers can set `SWR_LAN_SYNC=1` in the game process environment for a LAN session. Clear it for the baseline. The optional Windows test package supplies a separate **Test LAN Sync.cmd** that selects the test executable. The normal launcher still uses the original executable.

1. Choose **5** on the host and **4** on the other PC. Enter the other PC’s LAN or VPN address and the same fresh key. Connection checks **2** and **3** test the SDK only.
2. At **A Start** on both screens, press Space and choose **Play Local** on each. The connected lobby should say **Play Online**. Join, start, continue and pick characters.
3. Let the loading screens clear without any special keys. Look for **LAN WAIT** on the faster machine. A short wait may be invisible. Release held action buttons and press again after the banner disappears.
4. Check movement from both PCs, then a shared action and a checkpoint reload. Repeat with a chapter change and a return to the lobby. Try swapping which machine hosts. Record the observed destination, any one-sided cutscene or skipped checkpoint, and whether either player moved early. Watch for a mismatched objective even if both logs show release.
5. Exit normally on both PCs. The Python launcher writes one text file per run in `games/Orbitals/LAN Reports` for the default layout. Compare the **host** and **join** files. They include allow-listed events with local timestamps, paired IDs, wait durations and queue totals. They exclude keys, addresses, paths, raw game packets and screenshots. The game’s own log remains local. A force-closed launcher may leave only the original log.

## What the runtime measures

- The Vulkan presentation pass samples 26 short horizontal lines from the game viewport at most eight times a second. It reuses the per-frame fence, with no extra wait. No images leave the machine. RGBA8, BGRA8 and packed A2B10G10R10 are supported when the swapchain permits transfer reads.
- Two consecutive samples confirm a visible loading card or its disappearance. A gap over 1.5 seconds clears partial evidence. A gap over 15 seconds invalidates a previously visible card. A missing frame is never counted as an exit.
- The link starts exchanging status only after an authenticated session has sent and consumed guest data. A detected card has a local monotonically increasing ID. Only overlapping observations from both peers can hold controls. An unpaired card can be skipped without offsetting all subsequent IDs.
- Type 5 carries an authenticated 12-byte snapshot in the existing v2 envelope. Bytes 0 and 1 are version 1 and phase, bytes 2 and 3 are zero, then two little-endian 32-bit IDs for the local card and its peer match. States are idle, loading, cleared, traffic, release and cancel (0 through 5). This uses the same session nonces, role check, MAC and replay window. Older control snapshots cannot replace newer ones. The game receives only its own datagrams.
- The snapshot is repeated at 150 ms intervals during transitions and about once per second otherwise. The ordinary heartbeat continues. A legacy peer ignores the extension. The extension cannot maintain a dead session on its own.
- After the local card clears, the game must consume a nonempty datagram queued after that event. Peeks and pre-exit backlog do not count. The host releases after local traffic and matching peer readiness. The joining side waits for the host’s release with the matching pair. A host can log release directly from cleared when both conditions arrive together.
- While paired, the runtime filters the local pad and touch states it publishes to HID. Plus and minus remain available. The network pump, rendering, audio, normal guest datagram delivery and Unreal replication continue. The wait ends on peer cancellation, a superseding transition, disconnect, four seconds without status, 20 seconds after the local card disappears or 45 seconds after local detection, whichever applies first. A timeout restores input and logs cancellation.
- Queue totals separately count missing endpoints, wrong peer ports, full queues and pending datagrams discarded on disconnect. Peak depth refers to one socket. These counters alone cannot establish network packet loss.

## Limits

This coordinates **controls**. No verified map identifier, game-ready callback or checkpoint acknowledgment is available here. A consumed game datagram says that the guest is reading again. It does not identify a playable world. The detector can miss very short, differently styled or localized cards. It can also match unrelated screens. Unpaired transitions proceed normally. A level transition without a recognized card has no barrier. The next step for map-level synchronization is to correlate actual game travel and ready events with these IDs and validate both peers’ checkpoint and actor state.

## Reproduce the checks

Build the runtime using the usual project dependencies. From a configured Windows source checkout with MinGW-w64, Python, Vulkan headers and glslang on PATH, the optional side-by-side executable can be built in PowerShell with these commands.

```powershell
python -B tools/build_nvn.py --jobs 3
$env:RT_EXTRA = '-DSWR_LAN_TEST_SIDECAR'
python -B -c "import switchrecomp as s; s.build_runtime('x86_64-w64-mingw32-gcc','build/Orbitals_Sync.exe',True,'win32',print)"
Remove-Item Env:RT_EXTRA
python -B tests/native_lan/test_native_lan.py
```

On Linux, use the normal Linux runtime build with `python3 -B tools/build_nvn.py --linux` and run `python3 -B tests/native_lan/test_native_lan.py` with GCC and libcrypto.so.3. No game files are required for the fixture tests. For the optional installed-SDK test, set `ORBITALS_LAN_TEST_EXE` to the full path of a local runtime alongside the matching game module and data. The check exercises both roles without starting gameplay.

### Local validation on December 13, 2026

The base was upstream dev `42a1cc0`. Both Windows processes used the full 1.0.5 build on one laptop over loopback. They authenticated, exchanged game traffic, reached the connected lobby and character selection, displayed the loading screen and matched load 1 to load 1. The joining game observed its card about 2.56 seconds before it matched the host. The test stopped under memory pressure before either card cleared. This measures detection and matching only.

The final Windows build added packed 10-bit sampling and disabled sampling for an explicit offline role. The installed SDK passed in both directions. The native suite passed 34 tests. A separate detector check classified 17 loading and 107 other saved frames as expected in both RGBA and BGRA. A two-process replay used rows from real loading and gameplay frames, with a simulated 500 ms difference and the faster role reversed on the second transition. The host and join waits were 563/63 ms and 32/531 ms in the final replay. These figures are fixture timings. Live release, checkpoint changes, Windows–Linux gameplay and VPN behavior still need a two-machine run.
