# LAN lobbies for Orbitals 1.0.5 Full

The World Wait launcher can discover a host and coordinate two independent starts. It requires the updated launcher on both PCs. The [World Wait guide](LAN_WORLD_WAIT.md) covers runtime dependencies, build commands and the automatic loading waits. Manual key mode and offline play remain available.

## Connect

1. On Windows, run **Test World Wait.cmd** from the updated installation on each machine. In a configured checkout use the command below with the matching Full game and runtime. Keep `orbitals_lobby.py` beside the launcher script.
2. Press **H** on the host and leave its window open. It lists a random room name and waits without booting the game.
3. On the second PC press **J** and select the matching lobby number. If two routes appear, select LAN for the home network or Radmin for the VPN. Press **R** to refresh. You can also type the host's LAN, Tailscale or Radmin IPv4 in this prompt.
4. Compare the six digits over voice or on both screens. The host presses **Enter** only if the numbers match and the player is expected. Use **N** to reject a request. A rejected player must rejoin a new lobby. The joining side waits up to 90 seconds for approval.
5. A connection test runs automatically using the installed game executable. Leave both consoles open through the countdown. Once both games show **A Start**, press **Space** and choose **Play Local** in both. Check the connected lobby says **Play Online**. Ready up in both games. Only the host starts the level.

```sh
python -B tools/native_lan/launch.py menu --frames smooth --wait-world
```

A source checkout can use the normal updated runtime. The supplied Windows launcher sets `SWR_LAN_TEST_SIDECAR=1` to use the additional `Orbitals_Wait.exe`. Existing options **4** and **5** still support manual keys. The lobby is a separate step before the title screen. It does not set either player's in-game ready state, select a save, or automate inputs.

## Troubleshooting

* If H or J is missing, check the Full game identity and make sure both players use the new launcher and its companion Python module. Use the supplied Windows Python runtime or Python 3.10+ with OpenSSL 3. Windows uses the Python installation's libcrypto-3.dll and Linux uses libcrypto.so.3.
* Search uses subnet broadcasts on private IPv4 LANs and the Radmin range. It sends short queries for about 2.4 seconds. Router isolation, virtual adapters, firewall rules and VPNs can block broadcasts. On Tailscale, enter the host's Tailscale IPv4 directly in J.
* The host listens on UDP 47016 for discovery and TCP 47016 for joining. Both games use UDP 47015 for the SDK check and gameplay. Allow the launcher and game on the intended private network. No public port forwarding is needed.
* If the other player leaves, choose H again and refresh with J. A probe failure prevents launch. If a machine crashes at the instant of launch, the peer can still start alone. Close it and reopen the lobby.
* To compare load timing, leave the opening movie unskipped and check a later level change. After normal exit, compare the two files in `games/Orbitals/LAN Reports`. These start with game activity. For a prelaunch failure, record the launcher error instead.

## Protocol and checks

Discovery replies echo a fresh search nonce and return a random room ID. The browser lists the source address of each valid reply once per route. Search does not send a game key. Direct joining uses the same TCP handshake as discovery. Each side creates an ephemeral X25519 key with OpenSSL. The joiner commits to its public key before the host sends its own. Both derive a comparison number, role-specific proofs and distinct keys for the connection probe and gameplay. Discovery is unauthenticated. Comparing the numbers with the intended player is important.

The host accepts one player and stops advertising. Both sides must confirm the pairing and complete the SDK probe before counting down. During the three-second countdown the launchers exchange a fresh stage-specific proof each second using TCP. After the last exchange both launch their local game. No synchronized wall clocks are required. Latency, CPU scheduling, disk speed and shader preparation can still change when each window or scene appears.

Run the automated checks from the repository root with the project compiler on PATH.

```sh
python -B -m unittest discover -v -s tests/native_lan -p "test*.py"
```

The Windows suite passed 55 checks including the optional installed SDK test. In a separate test, two launcher processes used loopback broadcast, matched pairing numbers and game keys, ran the actual UDP check, then completed the countdown. At the gameplay boundary each invoked a second installed SDK check to verify the new session.

The [two-PC Windows test](LAN_WORLD_WAIT.md#two-pc-test-on-windows) used the lobby with a laptop host and a desktop client. Both reports ended in the same eight-character ID. The opening cutscene started together and the desktop returned to the launcher after the host left the game. VPN discovery, Windows–Linux pairing and later levels remain unverified in this build.
