# From Play Local to two-PC co-op

**Review status.** Two Windows PCs ran Full 1.0.5 with the same code from `1072647` on top of `dev` at `26ed24c`. The tester saw both characters move correctly on both screens, with stutters. **One PC sometimes finished a loading screen before the other.** This is an open issue. Both copies can exchange traffic while one is still loading. The current implementation has no explicit check that both players can control their characters in the same loaded world.

Start with the [build and play instructions](NATIVE_LAN.md) for reproduction or jump to [the loading investigation](#when-one-pc-finishes-loading-first). This document separates the implementation, observations from the two-PC test and proposed follow-up work for [issue #67](https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues/67).

## What a player sees

| Mode | Who runs the game | What connects the players |
| --- | --- | --- |
| Offline or ordinary local split-screen | One PC, one process | Existing local input and split-screen. LAN is opt-in. |
| Experimental host and join | One independent copy on each PC | The title's Unreal networking over a private IPv4 connection between two players. |
| Remote peers on Radmin VPN or Tailscale | Same two-process design, one PC per player | The VPN supplies a route between the selected addresses. Live VPN play remains unverified. |

The player-facing distinction is **where the session starts**. Launching normally and choosing Play Local keeps the original local path. With Host and Join, the launcher has already asked Unreal to host or connect during startup. The two machines can exchange game datagrams before either player presses Space. **Play Local** was the menu route into that existing session. The lobby then displayed **Play Online**. The patch does not rename the button, discover accounts or turn every local session into a network session.

Each player keeps their own keyboard or controller. On a keyboard, use player 1 on **each** PC. The respective game instances own the local input. The character chosen in the game determines who moves. Both displays retain the game's split-screen presentation, even when the resolutions differ. Each PC renders both views, plays audio and loads assets locally. The link carries game datagrams. It sends no screen images, audio, save directories or synthetic second-controller stream.

### Reproduce the successful route

1. Install the same runtime and supported full build on both PCs. Prepare shaders on each. Pick addresses from the same private LAN or VPN. Give each launcher the other PC's address. Share one fresh key privately. The connection-only options **2** and **3** are useful before testing gameplay.
2. Select **5** on the host. Wait for **Host is listening**. Select **4** on the other PC. Keep the host at **A Start** until the client is also at **A Start**. Let both machines finish warming their pipelines. A successful key exchange alone is too early.
3. Press **Space** on each. Select **Play Local** on both. Confirm the connected lobby shows **Play Online**, join on both, and wait for two ready players. Have only the host start the session. No second controller is required on either PC.
4. Select a shared chapter through the host. In the opening test the host selected Maki and the client selected Omura. Confirm both choices. To skip a movie, wait for the prompt on both, then hold **B** (keyboard **Z**) on both. Release and press again if a key was held across the transition.
5. At each load, leave the faster side idle until both players see the same area and have control. Test one character at a time, then simultaneous movement. Compare a prompted interaction and a checkpoint separately. This waiting step is a manual workaround. It does not pause world simulation or guarantee equal state.

**Known wrong turn.** In an earlier failed join the client sent 19 guest packets to port 7777 without a reply. A separate reproduction of selecting the main menu's Play Online option too early closed the original listener and opened port 14001. This is distinct from one PC finishing a later load first. If the launcher reports the port switch and the client stays black, close both games, preserve the two logs, and retry from step 2.

## How the connection works

```mermaid
sequenceDiagram
    participant H as Host game
    participant A as Host runtime
    participant B as Joining runtime
    participant J as Joining game
    H->>A: Listen on virtual UDP 7777
    A->>B: Authenticated session setup on UDP 47015
    B->>A: Confirm peer and session
    J->>B: Browse to host on virtual UDP 7777
    B->>A: Carry Unreal datagram with guest ports
    A->>H: Deliver to virtual listener
    H->>A: Reply to client guest port
    A->>B: Carry Unreal response
    B->>J: Deliver to joining socket
    Note over H,J: Wait for both title screens, then Play Local on each
    Note over H,J: Lobby ready, host starts, each machine loads independently
    Note over H,J: No extra per-level readiness barrier in the bridge
```

The diagram shows the working order in this run. The launcher chooses the two endpoints explicitly. There is no central rendezvous server, public lobby search, Steam Remote Play, console matchmaking or requirement to forward a public router port.

### 1. Process setup and lifetime

- [The command launcher](../tools/native_lan/Orbitals%20LAN.cmd) uses the bundled Python. [`launch.py`](../tools/native_lan/launch.py) verifies the extracted main module's build ID, checks the requested role and selects a local IPv4 address through the Windows route to the peer. The CLI accepts an explicit `--bind` for multiple adapters. Full 1.0.5 was tested on both sides. Friend's Pass cannot host through this launcher and its gameplay join remains unverified.
- `make_overlay` creates a temporary directory for one launch. It combines the existing overlay's Switch2 `Engine.ini`, if present, with the LAN settings and writes a process-specific `UECommandLine.txt` using the installed project arguments. [`romfs_build`](../runtime/svc_fs.c) mounts the ordinary overlay, the session overlay and then the layout overlay. Normal context exit removes the temporary directory. The game packages are unchanged. Saves and driver caches stay local.
- `engine_config` requests the Null online subsystem, replaces both Engine and GameEngine driver lists for GameNetDriver and BeaconNetDriver with `OnlineSubsystemUtils.IpNetDriver`, selects `IpConnection`, disables port search and requests `net.IpNetDriverUseReceiveThread=0`. These are launch requests. The logs do not independently trace every internal subsystem selection.
- The host opens `/Game/Orbitals/Maps/MainMenu/P_FrontEnd?listen?bIsLanMatch=1`. The client supplies the numeric host and guest port 7777. A command-line URL alone did not initiate traffic in this build. Clearing the client's default map and placing that destination in `LocalMapOptions` produced a connection attempt. Both command lines specify the game port and selected interface via `-MULTIHOME`.
- Offline launch clears inherited `SWR_LAN_*` settings. The ordinary runtime leaves the bridge inactive when the role is absent or off. The scripted-controller change in [the Windows backend](../runtime/backend_win32.c) avoids claiming player 2 solely because a script file exists. Physical devices, keyboard player 2 and an explicit second script still have their own paths.

### 2. Game sockets and the Windows transport

| Component | Responsibility | Review boundary |
| --- | --- | --- |
| [Runtime lifecycle](../runtime/main.c) | Installs the bridge after ordinary high-level services, polls it in the frontend loop and closes it on exit. | `--check-lan` uses a separate diagnostic path without starting a level. |
| [SDK adapter](../runtime/native_lan.c) | Resolves 43 SDK exports by name. Validates distinct, aligned targets within SDK text and the dispatch range before installation. Supplies the selected IPv4 address, network availability, UDP operations, numeric lookup, event counters, poll and select. | Covers the calls used here. General BSD, NIFM, LDN, DNS and Nintendo online services are outside its scope. |
| [Transport](../runtime/lan_link.c) | Uses a single connected nonblocking Windows UDP socket per PC and a preselected remote peer. Preserves guest source and destination ports inside the datagram. | Default outer port 47015 on both PCs. Guest port 7777 stays inside the link. Guest broadcasts reach only the paired machine. |
| [Game and Unreal](NATIVE_LAN.md#implementation-and-limits) | Handle game connection, player ownership, lobby, travel, gameplay replication, corrections and game-level reliability. | The bridge does not decode or replace actor state, checkpoint RPCs or the game's save logic. |

The adapter pumps network traffic both on frontend ticks and on guest socket calls. A lock serializes access to the shared link. A guest endpoint queues up to 64 incoming datagrams, each at most 4,096 bytes. An absent endpoint, mismatched connected source port or full queue can drop an incoming datagram. Guest select and poll waits are capped at 10 ms. A game that stops consuming packets during a load may fall behind even when the peer still answers pings. There are no per-reason queue loss counters in this capture.

The two roles retry setup at roughly 300 ms intervals and send confirmation traffic at roughly one-second intervals once paired. The key is 16 random bytes encoded as 32 hexadecimal characters. The link uses HMAC-SHA256, fresh nonces, roles and a 64-packet sequence window. It expires after more than ten seconds without accepted peer traffic when polled. A clean shutdown sends a best-effort goodbye. Losing the link clears queued guest traffic. Re-establishing the transport alone cannot reconstruct a previous Unreal world or guarantee a rejoin.

Only setup and keepalive traffic is repeated by the link. The game's packets retain their original reliability semantics. The transport authenticates payloads and leaves encryption to the private network or VPN. Do not post keys, addresses, raw traces, game content, saves or driver cache binaries. If using a VPN, use both VPN addresses, a matching port and the correct route. Success over a home LAN leaves relay delay, MTU, loss and reconnect behavior on VPNs unmeasured.

## When one PC finishes loading first

**Observed by the tester.** The loading screens sometimes finish at different times. Both characters were seen moving correctly on both displays, with stutters. A loading-time difference is real even if players eventually see the same scene. The reports alone cannot tell whether the faster player's controls or a world event became active while the other PC was still loading.

### What the clocks actually say

These are seconds after **each runtime's own start** from the December 13 test. The laptop started first. Subtracting the two columns will not give a loading-screen duration.

| Milestone | Host laptop | Joining desktop | What it proves |
| --- | ---: | ---: | --- |
| SDK bindings installed | 0.44 | 1.48 | The SDK adapter is active. |
| First swapchain | 3.08 | 19.89 | The local renderer created a presentation surface. |
| Authenticated peer | 19.74 | 2.05 | The private UDP link is up. |
| First guest datagram sent | 68.16 | 50.44 | A guest socket transmitted data. |
| First guest datagram received | 68.15 | 50.48 | The bridge accepted traffic into a guest queue. |
| Startup pipeline list finished | 3.52 | 53.19 | Each driver finished the selected list of 1,437 entries. |
| Session stopped | 438.29 | 426.43 | The runtime stopped the LAN adapter. Both processes exited with code 0. |

The host bound virtual UDP 7777 at 5.53 s. Its first game request came from guest port 49152. Both runtimes showed roughly **48.4 s between authentication and first two-way game traffic**. On the client the first guest datagrams even preceded the end of pipeline warmup. This is why the launcher distinguishes a listener, an accepted key and two-way traffic. None is an acknowledgment that both worlds are playable.

The host reported 18,022 sends and 17,256 receives. The client reported 17,258 sends and 18,022 receives. These count successful sends and queued arrivals at different points, with separate shutdown times. The two-count difference cannot establish a loss rate. The client recorded one disconnect at 420.61 s, approximately aligned with host shutdown when measured from peer authentication. There was no disconnect event inside the measured gameplay window.

### Four different symptoms to check

| Symptom | Evidence needed | What to do in this build |
| --- | --- | --- |
| One machine still shows a loading screen | Per-PC load start, first world image and time input becomes effective | Wait on the faster side. Record which machine finishes first and by how many seconds. |
| A frozen image during play | Vulkan present gaps, replay and pipeline times, upload and GPU waits, log activity on the other PC | Keep the caches and repeat the exact section. Check whether the other player continued moving. |
| Both PCs are playable but disagree on a door, player or checkpoint | Same chapter, travel attempt, authoritative result and each visible result after both are ready | Record the exact action and whether the disagreement persists, corrects or duplicates on re-entry. |
| One side stops responding indefinitely | Last two-way game traffic, peer timeout, game socket lifecycle and last present on each PC | Keep both logs before retrying. Distinguish the wrong-menu port change from a timeout or renderer stall. |

### What the stutters show

See [the matched two-PC measurements](NATIVE_LAN.md#two-windows-pcs-on-the-dev-integration). Each player marked gameplay once. The recorder kept the rest of each run, so the analysis used the same 160 seconds relative to authentication with the games in focus. These were private recording markers. The source launcher does not require F9. Per-process clocks, log timestamps and game submissions have different origins. Observed frame flushes align them approximately. Rendering and guest submission also run asynchronously.

| Around the largest pause | Host | Client |
| --- | ---: | ---: |
| Longest gap between displayed Vulkan presents | 5,026.65 ms | 9,018.18 ms |
| Slow replay frame and logged time | 20,462 · 5,034 ms | 16,115 · 9,018 ms |
| Pipeline creation on that replay frame | 4,534 ms | 4,154 ms |
| GPU waits / texture uploads on that frame | 15 / 3 ms | 3 / 2 ms |
| New graphics + compute pipelines in the surrounding counter interval | 77 + 4 | 79 + 4 |
| Median / p95 ICMP round trip during the focused sample | 1 / 3 ms | 1 / 2 ms |

The replay frames ended about 351.56 s and 355.74 s after authentication. Subtracting replay duration puts both starts near 346.6 s. That timing is consistent with both machines encountering an expensive transition together and finishing at different times. **The reports do not identify the map, cutscene, loading UI or exact cause of the remaining client time.** The gaps cannot be equated with world divergence or assigned entirely to compilation. The 9 s client presentation gap is not evidence of 9 s of network silence.

Both machines reported 23,417 prepared shaders out of 23,427 discovered. No shader translation wait was logged. A translated shader can participate in multiple Vulkan pipelines with different vertex formats, render targets and blend states. The [pipeline implementation](../runtime/nvn/vk/vk_pipe.c) prewarms known combinations on two background threads. On a miss the renderer still creates a pipeline at first use. Both runs ended with 141 graphics and 9 compute creations outside the prewarmed list.

A copy of the laptop's new local manifest and driver cache warmed all 1,587 entries in an isolated startup. That check stopped after 400 presents without playing the level. The practical repeat test is to keep **each machine's own** files in `Orbitals_nvn/vk`, relaunch without replacing the installation, and replay the same route. Record how many entries were made ahead or skipped and whether the same transitions still stall. The original [seed format](../tools/nxshader/pipeline_seeds/README.md) stores pipeline descriptions. Keep driver binaries local.

The Smooth setting spreads [hot-page checks](../runtime/nvn/vk/vk_page_cooling.h) over 240 frames and requests per-process timing changes. It does not coordinate level transitions. Earlier offline measurements also showed a different hitch with 100 ms of uploads and 64 ms of GPU waiting on nearby frames with zero pipeline creation. Keep both diagnoses in view when comparing repeat runs.

## What to instrument before changing synchronization

The following is a review proposal. This PR does **not** add a new in-game load barrier, per-actor serializer, replicated save system or automatic reconnect.

1. **Identify the transition.** On the host and client, find verified game events for a travel request, destination world activation, player possession, loading UI removal, input enabled and first accepted movement. Record a monotonic time, role, session-local travel number and destination identifier. Loading a checkpoint in the same map must get a new travel number. The existing `orbitals_scene_poll` controls resolution and is unsuitable as a readiness signal.
2. **Identify where waiting happens.** Record game tick gaps, longest interval between network pumps, guest queue high-water marks, rejects by reason, delivered counts, pipeline creation time, upload time, GPU waits and any timeout. A renderer freeze can coexist with active networking. A stalled guest consumer can also fill the queue without causing a peer disconnect. Record counts without packet contents or session keys.
3. **Check existing Unreal behavior first.** The observed build contains names such as `UpdateLobbyReadyState_Server`, `OnSelectedChapter_Multicast`, `InitiateCheckpointLoad_Multicast`, `SetCheckpoint_Multicast` and `SetTriggerCount_Server`. Treat these as investigation leads. Their presence cannot establish call order, ownership, argument layout or successful replication. Determine if the game already delays possession, interaction or world progression during travel. Lobby Ready and destination readiness are separate questions.
4. **Only if early progression is confirmed**, prefer the game's verified travel/readiness mechanism. A possible design is a host-owned transition number. Each player reports ready for that destination after its local world and controllable player are valid. The host waits for both, rejects stale reports, handles duplicates and releases gameplay once. Keep networking, the loading UI, cancellation and disconnect handling running throughout. A bounded wait should offer a safe retry or return to lobby if a peer leaves. Avoid a fixed sleep or blocking the network pump. Agree on the world and the first actionable state, regardless of when the last image on either loading screen disappears.
5. **Verify recovery.** Test a late join, slow load, skipped movie, same-map checkpoint reload, canceled travel and a peer leaving during load. Ensure the following session can start cleanly and a late message from an old transition cannot trigger a new one.

## Proposed integration in the PC launcher

Keep the current offline and local option unchanged. A separate **Host LAN** or **Join LAN** action can call the existing launch path with the verified game build, selected network interface, other player's address and a fresh private key. Show peer authentication, two-way game traffic and **local** pipeline warmup as separate status lines. Show the actual Play Local instruction until both players reach the connected lobby. Only display a remote world-ready indicator when an explicit game event supports it. The current implementation is the [standalone LAN menu](../tools/native_lan/launch.py).

| Scenario | Pass condition | Current evidence |
| --- | --- | --- |
| Normal local split-screen | One PC can enter gameplay with two local inputs and LAN disabled | Earlier one-process scripted gameplay passed. The integrated runtime also passed an offline startup check. Repeat with physical devices. |
| SDK diagnostic | Each role receives the expected guest-socket response | Passed sequentially with the installed SDK and a small loopback peer. No map is loaded in this test. |
| Two full Windows copies | Both users can join, take separate roles and see both characters move | Confirmed by the tester on this revision, with stutters and unequal load completion times. |
| Local input vs network | Each player moves only their own character while both copies display the result | Test host alone, client alone and both simultaneously. Repeat with keyboards and controllers. |
| Travel and cutscenes | Both reach the same destination and regain control. Skip and watch paths each work. | Loading mismatch reported. Measure both sides before declaring the transition reliable. |
| Objects and physics | A prompted switch, carried object or physics interaction converges on both displays | Pending. An earlier door attempt lacked a visible response. |
| Progression | Both see a shared event once, reach a checkpoint, retry and resume consistently | Pending. Test on disposable saves. Check which progress each PC actually persists. |
| Latency and interruption | No indefinite load, duplicated interaction or stale session after disconnect and restart | Automated link tests cover selected failure cases. In-game recovery remains open. |
| VPN | Same menu path and movement on two remote networks, with reconnect and travel checked | Separate Radmin and Tailscale trials needed. |
| Frame pacing | Repeat the same route on both machines, comparing first and subsequent runs | Sustained 60 FPS has not been demonstrated. |

For a follow-up report give the two roles, build, display modes, chapter and transition, whether the game was already warm, elapsed load time per PC, what each player could do before the other finished and whether state agreed after both gained control. Include summarized frame and queue counters. Preserve the raw reports privately. [Transport tests](../tests/native_lan/test_native_lan.py), the [C fixture](../tests/native_lan/harness.c) and the [original source credits](NATIVE_LAN.md#attribution) provide the implementation and test references.
