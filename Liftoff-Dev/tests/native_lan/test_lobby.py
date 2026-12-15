# Python 3.10+ | Orbitals.exe | SwitchRecomp 0.4.1 Windows/Linux x64 | UE5 minor unknown
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager, redirect_stdout
import argparse
import io
from pathlib import Path
import socket
import sys
import tempfile
import unittest
from unittest import mock

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools" / "native_lan"))
import launch
import orbitals_lobby as lobby

HOST, JOIN = "127.0.0.1", "127.0.0.2"
ROOM = b"room1234"


@contextmanager
def sessions():
    with ThreadPoolExecutor(max_workers=1) as pool, socket.socket() as server, socket.socket() as client:
        server.bind((HOST, 0))
        server.listen(1)
        client.bind((JOIN, 0))
        client.connect(server.getsockname())
        with server.accept()[0] as accepted:
            task = pool.submit(lobby.Session, accepted, True, ROOM)
            join = lobby.Session(client, False, ROOM)
            yield task.result(timeout=6), join


class LobbyTests(unittest.TestCase):
    def setUp(self):
        self.pool = ThreadPoolExecutor(max_workers=2)
        self.addCleanup(self.pool.shutdown)
        self.output = io.StringIO()
        output = redirect_stdout(self.output)
        output.__enter__()
        self.addCleanup(output.__exit__, None, None, None)

    def test_interface_broadcasts(self):
        adapters = [("192.168.17.5", "255.255.252.0"), ("26.1.2.3", "255.0.0.0"),
                    ("100.100.1.2", "255.255.255.255"), ("127.0.0.1", "255.0.0.0"),
                    ("192.0.2.4", "255.255.255.0"), ("10.0.0.1", "255.255.255.254")]
        with mock.patch.object(lobby, "interfaces", return_value=adapters):
            self.assertEqual(lobby.networks(), {"192.168.17.5": "192.168.19.255", "26.1.2.3": "26.255.255.255"})

    def test_discovery_repeat_pair_and_launch(self):
        # Local unicast exercises the discovery wire format without touching the LAN.
        with lobby.listener(HOST, 0) as (tcp, udp), socket.socket() as client:
            port = tcp.getsockname()[1]
            with mock.patch.object(lobby, "networks", return_value={}):
                task = self.pool.submit(lobby.wait_for_player, tcp, udp, ROOM, launch.addresses)
                found = lobby.discover(launch.addresses, {JOIN: HOST}, port, seconds=0.85)
                self.assertEqual(found, [(ROOM, JOIN, HOST)])
                self.assertFalse(task.done())
                client.bind((JOIN, 0))
                client.connect((HOST, port))
                join = lobby.Session(client, False, found[0][0])
                host = task.result(timeout=6)
                self.addCleanup(host.sock.close)
                self.assertEqual(host.peer, join.local)
                self.assertEqual(host.value(b"game"), join.value(b"game"))
                self.assertNotEqual(host.value(b"probe"), join.value(b"game"))
                with mock.patch("builtins.input", return_value="") as enter:
                    peer = self.pool.submit(join.approve)
                    host.approve()
                    peer.result(timeout=6)
                    enter.assert_called_once()
                with mock.patch.object(lobby.time, "sleep"):
                    peer = self.pool.submit(join.countdown)
                    host.countdown()
                    peer.result(timeout=6)
                text = self.output.getvalue()
                self.assertEqual(text.count("Starting Orbitals!"), 2)
                self.assertNotIn(host.value(b"game")[:16].hex(), text)

    def test_stale_reply_and_bad_size_are_ignored(self):
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
            udp.bind((HOST, 0))
            udp.settimeout(2)

            def bad_reply():
                query, addr = udp.recvfrom(256)
                udp.sendto(lobby.OFFER + b"old request!" + ROOM, addr)
                udp.sendto(lobby.OFFER + query[-12:] + ROOM + b"x", addr)

            task = self.pool.submit(bad_reply)
            self.assertEqual(lobby.discover(launch.addresses, {JOIN: HOST}, udp.getsockname()[1], 0.25), [])
            task.result(timeout=3)

    def test_cancel_and_rescan(self):
        with mock.patch.object(lobby, "discover", side_effect=[[], [(ROOM, JOIN, HOST)]]), \
                mock.patch("builtins.input", side_effect=["r", "1"]):
            self.assertEqual(lobby.choose(launch.addresses), (ROOM, JOIN, HOST))
        with mock.patch.object(lobby, "discover", return_value=[]), \
                mock.patch("builtins.input", return_value="q"), self.assertRaises(lobby.Cancelled):
            lobby.choose(launch.addresses)

    def test_private_direct_fallback(self):
        with mock.patch.object(lobby, "discover", return_value=[]), \
                mock.patch("builtins.input", side_effect=["192.0.2.4", JOIN]):
            self.assertEqual(lobby.choose(launch.addresses), (lobby.EMPTY, HOST, JOIN))

    def test_fresh_game_key_on_retry(self):
        with sessions() as (host, join):
            first = host.value(b"game")
            self.assertEqual(first, join.value(b"game"))
        with sessions() as (host, join):
            self.assertNotEqual(first, join.value(b"game"))

    def test_host_decline(self):
        with sessions() as (host, join), mock.patch("builtins.input", return_value="n"):
            peer = self.pool.submit(join.approve)
            with self.assertRaises(lobby.Cancelled):
                host.approve()
            host.sock.close()
            with self.assertRaises(ConnectionError):
                peer.result(timeout=3)
        self.assertNotIn("Starting Orbitals!", self.output.getvalue())

    def test_leaving_during_countdown_stops_launch(self):
        with sessions() as (host, join):
            other = self.pool.submit(join.barrier, b"udp-passed")
            def leave_during_countdown(_):
                # Both peers must finish the UDP check before we simulate
                # a departure. Closing during the joiner's read races select().
                other.result(timeout=3)
                join.sock.close()

            with mock.patch.object(lobby.time, "sleep", side_effect=leave_during_countdown):
                with self.assertRaises(ConnectionError):
                    host.countdown()
        self.assertIn("Starting in 3...", self.output.getvalue())
        self.assertNotIn("Starting Orbitals!", self.output.getvalue())

    def test_quick_start_keeps_all_peer_acknowledgements(self):
        for legacy_join in (False, True):
            with sessions() as (host, join), mock.patch.object(lobby.time, "sleep") as pause:
                host.quick_start = True
                join.quick_start = not legacy_join
                with mock.patch.object(host, "barrier", wraps=host.barrier) as check:
                    other = self.pool.submit(join.countdown)
                    host.countdown()
                    other.result(timeout=3)
                    self.assertEqual(check.call_args_list, [mock.call(b"udp-passed")]
                                     + [mock.call(b"count" + bytes([i])) for i in (3, 2, 1)])
                    self.assertEqual(pause.call_count, 3 if legacy_join else 0)

    def test_quick_start_rejects_departed_peer(self):
        with sessions() as (host, join):
            host.quick_start = True
            def leave():
                join.barrier(b"udp-passed")
                join.sock.close()
            other = self.pool.submit(leave)
            with self.assertRaises(ConnectionError):
                host.countdown()
            other.result(timeout=3)
            self.assertNotIn("Starting Orbitals!", self.output.getvalue())

    def test_wrong_stage_cannot_approve(self):
        with sessions() as (host, join):
            join.sock.sendall(join.value(b"Jidentity"))
            with self.assertRaises(ValueError):
                host.barrier(b"approved")

    def test_menu_preserves_profiles(self):
        with mock.patch.object(launch, "build_id", return_value=launch.FULL_BUILD), \
                mock.patch.object(launch, "launch", side_effect=[None, 0]) as run, \
                mock.patch("builtins.input", side_effect=["r", "h", "j"]):
            self.assertEqual(launch.menu(wait_world=True), 0)
            a, b = [x.args[0] for x in run.call_args_list]
            self.assertEqual((a.role, b.role), ("host", "join"))
            self.assertTrue(a.wait_world and b.lobby and a.lobby)
            self.assertEqual((b.display, b.frames), ("1920x1200", "smooth"))

    def test_failed_game_probe_never_launches(self):
        with tempfile.TemporaryDirectory() as folder, mock.patch.object(launch, "lobby_module") as lib, \
                mock.patch.object(launch, "configure_graphics"), mock.patch.object(launch, "make_overlay"), \
                mock.patch.object(launch.subprocess, "run") as probe, mock.patch.object(launch, "run_game") as run:
            lib.return_value.Cancelled = lobby.Cancelled
            lib.return_value.PairingUnavailable = lobby.PairingUnavailable
            session = lib.return_value.connect.return_value.__enter__.return_value
            probe.return_value.returncode = 1
            args = argparse.Namespace(role="host", frames="game", port=47015, bind=None)
            path = Path(folder)
            with self.assertRaisesRegex(ValueError, "47015"):
                launch.launch_lobby(args, path / "Orbitals.exe", path, path, {"SWR_ORBITALS_DISPLAY": "game"})
            run.assert_not_called()
            session.countdown.assert_not_called()


if __name__ == "__main__":
    unittest.main(verbosity=2)
