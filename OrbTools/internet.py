"""Private two-player WebRTC transport for Liftoff, based on SwitchRecomp by MZ Labs.
AGPL-3.0 with NOTICE.txt. Only the authenticated Orbitals game datagrams pass.
"""
import base64
from collections import deque
from contextlib import contextmanager
import hashlib
import hmac
import ipaddress
import os
from pathlib import Path
import queue
import re
import secrets
import select
import socket
from statistics import median
import struct
import sys
import threading
import time
from types import SimpleNamespace
import zlib

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
VERSION = b"Orbitals-105-wait-v1"
GAME_PROTOCOL = 2  # ORB\x02 in runtime/lan_link.c
_GAME_MAGIC = b"ORB" + bytes([GAME_PROTOCOL])
MAX_SDP = 24576
_METER = b"ORBNET\x01\x00"
_INFO_NONCE = _METER + b"WCHINFO\x01"
# Capability in the existing random extension. Older endpoints read the
# unchanged version prefix, and only two capable peers use the fallback.
_PAIR_CAP = _INFO_NONCE + b"\x91\x21"
_PAIR_BACKUP = _METER + b"WPAIR\x01"
_INFO = struct.Struct("!BBBBB6s")  # role, game major/minor/patch, ORB version, runtime build ID
_PROBE = struct.Struct("!8sBBQ")
_TAG = 16
_PROBE_PERIOD = .5
_PROBE_TIMEOUT = 2.
_PREVIEW_PERIOD = .10
_MIN_PROBES = 5
_ASK_CHAPTER, _CHAPTER = 3, 4
_CHAPTER_PERIOD, _CHAPTER_TTL = 1.5, 6.

# Installed by the GUI for a real game session. On a guest, None means
# that the player did not request chapter sharing. The host can answer
# current() without running Discord. Neither endpoint shares save data.
chapter_bridge = None


class Cancelled(Exception):
    pass


def servers(check=lambda:None):
    # Optional short-lived TURN user/passwords belong to each player, never in the installer.
    from ice_select import select_stun
    path = HERE / "ice.txt"
    if not path.exists():
        result = select_stun(check)
        if result:
            print("STUN ответил. Ищу прямой маршрут к напарнику.", flush=True)
        else:
            print("Нет ответа от обоих STUN. Проверю доступные локальные адреса и IPv6.", flush=True)
    else:
        result = [s.strip() for s in path.read_text(encoding="utf-8-sig").splitlines()
                  if s.strip() and not s.lstrip().startswith("#")]
        if (len(result) > 3 or sum(s.startswith("stun:") for s in result) > 1
                or sum(s.startswith("turn:") for s in result) > 2
                or not all(s.startswith(("stun:", "turn:")) and len(s) <= 1024 for s in result)):
            raise ValueError("Проверьте OrbTools/ice.txt. Поддерживаются один STUN и два TURN по UDP.")
    return result


def pack(sdp, prefix):
    raw = sdp.encode("ascii")
    if len(raw) > MAX_SDP:
        raise ValueError("Слишком много сетевых интерфейсов. Отключите лишние VPN.")
    return prefix + base64.urlsafe_b64encode(zlib.compress(raw, 9)).decode().rstrip("=")


def unpack(code, prefix):
    if not isinstance(code, str) or len(code) > 8192:
        raise ValueError("Скопируйте целиком код из окна напарника.")
    try:
        if code.startswith("ORB2-"):
            import sdp_code
            sdp = sdp_code.decode(code, prefix)
        elif code.startswith(prefix):
            unpacker = zlib.decompressobj()
            token = code[len(prefix):]
            raw = base64.b64decode(token + "=" * (-len(token) % 4), altchars=b"-_", validate=True)
            sdp = unpacker.decompress(raw, MAX_SDP + 1).decode("ascii")
            if not unpacker.eof or unpacker.unused_data:
                raise ValueError()
        else:
            raise ValueError()
        return validate_sdp(sdp)
    except (ValueError, IndexError, UnicodeError, zlib.error):
        raise ValueError("Приглашение повреждено или не поддерживается этой версией.") from None


def validate_sdp(sdp):
    try:
        if (len(sdp) > MAX_SDP or "\0" in sdp
                or not sdp.startswith("v=0") or sdp.count("m=") != 1
                or "m=application " not in sdp or "webrtc-datachannel" not in sdp
                or not re.search(r"(?im)^a=fingerprint:sha-256 (?:[0-9a-f]{2}:){31}[0-9a-f]{2}\r?$",sdp)):
            raise ValueError()
        candidates = [s.split() for s in sdp.splitlines() if s.startswith("a=candidate:")]
        if not 1 <= len(candidates) <= 64:
            raise ValueError()
        for line in candidates:
            addr = ipaddress.ip_address(line[4])
            if (addr.is_multicast or addr.is_unspecified or not 1 <= int(line[5]) <= 65535
                    or line[2].lower() != "udp"):
                raise ValueError()
        return sdp
    except (ValueError, IndexError, UnicodeError, zlib.error):
        raise ValueError("Приглашение повреждено или не поддерживается этой версией.") from None


def packet(data, role):
    return (68 <= len(data) <= 4164 and data.startswith(_GAME_MAGIC) and data[5] == role
            and 1 <= data[4] <= 6 and int.from_bytes(data[6:8],"little") == len(data)-68)


class Compatibility:
    """Fixed-size, authenticated public version data, independent of game/session keys and diagnostics."""

    def __init__(self, game, build, emit, protocol=GAME_PROTOCOL):
        if len(game) != 3 or len(build) != 6:
            raise ValueError("Некорректные данные о версии игры.")
        self.info = _INFO.pack(0, *game, protocol, build)[1:]
        self.emit = emit

    @staticmethod
    def _fields(payload):
        if payload is None:
            return "-", "-", "-"
        _, major, minor, patch, proto, build = _INFO.unpack(b"\x00" + payload)
        game = f"{major}.{minor}.{patch}" if major else "-"
        return game, build.hex() if any(build) else "-", str(proto) if proto else "-"

    def report(self, status, other=None):
        self.emit(" ".join(("@compat", status, *self._fields(self.info), *self._fields(other))))

    def exchange(self, session, enabled, send, receive):
        if not enabled:
            self.report("unknown")
            return
        role = 1 if session.host else 2
        key = session.value(b"witchware-compat-v1")

        def signed(body):
            return body + hmac.digest(key, body, "sha256")[:_TAG]

        # Both endpoints send before reading, so the host can see the verdict
        # before manually approving the number. No user-supplied strings cross the wire.
        send(signed(bytes([role]) + self.info))
        data = receive(_INFO.size + _TAG)
        if (len(data) != _INFO.size + _TAG or data[0] != 3 - role
                or not hmac.compare_digest(data, signed(data[:-_TAG]))):
            self.report("unknown")
            raise ValueError("Не удалось подтвердить данные о версии напарника. Подключитесь заново.")
        self.compare(data[1:-_TAG])

    def compare(self, remote):
        # Caller verified either the session signature or the QUIC room proof.
        if len(remote) != _INFO.size - 1:
            raise ValueError("Некорректная версия игры у напарника.")
        mine, peer = self._fields(self.info), self._fields(remote)
        for field, attr in ((0, "игры"), (2, "сетевого протокола")):
            if "-" not in (mine[field], peer[field]) and mine[field] != peer[field]:
                self.report("conflict", remote)
                raise ValueError(f"Разные версии {attr}. У вас {mine[field]}, у напарника {peer[field]}. "
                                 "Установите одинаковые версии на обоих ПК.")
        if "-" in mine or "-" in peer:
            self.report("unknown", remote)
        elif mine[1] != peer[1]:
            # Runtime binaries can differ after a compatible rebuild. The game,
            # protocol, user approval and actual UDP check still have to pass.
            self.report("different", remote)
        else:
            self.report("ok", remote)

    def lan(self, session, enabled, receive):
        # Consecutive short lobby proofs need no Nagle delay. This option
        # affects only the existing TCP lobby socket, never gameplay UDP.
        try:
            session.sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        except OSError:
            pass
        self.exchange(session, enabled, session.sock.sendall, receive)


class _Chapters:
    """Optional one-way chapter answers. No changes to ping or game packets.

    Only the meter worker calls the broker. The receive callback just checks
    and queues one authenticated message, even if the broker is busy.
    """
    def __init__(self, role, key, clock):
        self.role, self.clock = role, clock
        self.key = hmac.digest(key, b"Orbitals/chapter/v1", "sha256")
        self.lock = threading.Lock()
        self.sent = deque(maxlen=3)
        self.sequence = self.accepted = 0
        self.next_query = 0.
        self.pending = self.owner = self.valid_until = None

    def _mask(self, number):
        # A fresh per-lobby key and a single reply per query number. Even
        # on LAN the numeric chapter must not be readable on the wire.
        return hmac.digest(self.key, b"mask" + number.to_bytes(8, "big"), "sha256")[0]

    def _encode(self, kind, number, value=0):
        word = (number << 8) | value
        body = _PROBE.pack(_METER, self.role, kind, word)
        return body + hmac.digest(self.key, body, "sha256")[:_TAG]

    def receive(self, data, kind, word):
        number, value = divmod(word, 256)
        if not number or (kind, self.role) not in ((_ASK_CHAPTER, 1), (_CHAPTER, 2)):
            return
        if not hmac.compare_digest(data[-_TAG:], hmac.digest(self.key, data[:-_TAG], "sha256")[:_TAG]):
            return
        now = self.clock()
        with self.lock:
            if number <= self.accepted:
                return
            if self.role == 1:
                if value:
                    return
            else:
                if not any(n == number and 0 <= now-t <= _PROBE_TIMEOUT for n, t in self.sent):
                    return
                value ^= self._mask(number)
                if value > 12:
                    return
            self.accepted = number
            self.pending = number, value, now

    @staticmethod
    def _publish(owner, value):
        try:
            owner.received(value)
        except Exception:
            pass  # A failed optional UI update must not end the network monitor.

    def tick(self, broker):
        now = self.clock()
        with self.lock:
            pending, self.pending = self.pending, None
            if self.owner is not broker:
                self.sent.clear()
                pending = None
        if self.owner is not broker:
            if self.valid_until is not None:
                self._publish(self.owner, 0)
            self.owner, self.valid_until = broker, None
        if broker is None:
            return
        if pending and now-pending[2] <= _PROBE_TIMEOUT:
            number, value, when = pending
            if self.role == 1:
                try:
                    value = broker.current()
                except Exception:
                    value = 0
                if type(value) is not int or not 0 <= value <= 12:
                    value = 0
                return self._encode(_CHAPTER, number, value ^ self._mask(number))
            self._publish(broker, value)
            self.valid_until = when + _CHAPTER_TTL if value else None
        if self.valid_until is not None and now >= self.valid_until:
            self.valid_until = None
            self._publish(broker, 0)
        if self.role == 2 and now >= self.next_query:
            self.next_query = now + _CHAPTER_PERIOD
            with self.lock:
                self.sequence += 1
                self.sent.append((self.sequence, now))
            return self._encode(_ASK_CHAPTER, self.sequence)


class NetworkMeter:
    """Measure round trips, never infer UDP loss from retransmitted control messages.

    Five quick probes, then two per second, maximum 24 in memory. A missed probe is one
    whose echo did not return within two seconds. RTT and variation are
    measured at this endpoint only; no clock synchronisation is needed.
    """
    def __init__(self, role, key, *, clock=time.monotonic):
        self.role, self.key, self.clock = role, key, clock
        self.lock = threading.Lock()
        self.seq = self.remote_seq = self.remote_mask = 0
        self.samples = deque(maxlen=24)
        self.started = self.next_ping = self.next_report = clock()
        self.last_ack = self.last_status = None
        self.terminal = False
        self.chapters = _Chapters(role, key, clock)

    def chapter(self, active=True):
        with self.lock:
            live = (active and not self.terminal and self.last_ack is not None
                    and self.clock() - self.last_ack < _CHAPTER_TTL)
        return self.chapters.tick(chapter_bridge if live else None)

    def _frame(self, kind, seq):
        frame = _PROBE.pack(_METER, self.role, kind, seq)
        return frame + hmac.digest(self.key, frame, "sha256")[:_TAG]

    def request(self):
        now = self.clock()
        with self.lock:
            if self.terminal or now < self.next_ping:
                return None
            self.seq += 1
            self.next_ping = now + (_PREVIEW_PERIOD if self.seq < _MIN_PROBES else _PROBE_PERIOD)
            self.samples.append([self.seq, now, None])
            return self._frame(1, self.seq)

    def receive(self, data):
        if len(data) != _PROBE.size + _TAG or not data.startswith(_METER):
            return None
        _, role, kind, seq = _PROBE.unpack_from(data)
        if role != 3 - self.role or not seq:
            return None
        if kind in (_ASK_CHAPTER, _CHAPTER):
            self.chapters.receive(data, kind, seq)
            return None
        if kind not in (1, 2):
            return None
        if not hmac.compare_digest(data[-_TAG:], hmac.digest(self.key, data[:-_TAG], "sha256")[:_TAG]):
            return None
        now = self.clock()
        with self.lock:
            if self.terminal:
                return None
            if kind == 1:
                # Only one equal-size reply per request. A small window
                # allows reordering without counting it as packet loss.
                if seq > self.remote_seq:
                    self.remote_mask = (self.remote_mask << min(32, seq-self.remote_seq)) & 0xffffffff
                    self.remote_seq = seq
                age = self.remote_seq - seq
                if age >= 32 or self.remote_mask & (1 << age):
                    return None
                self.remote_mask |= 1 << age
                return self._frame(2, seq)
            for sample in reversed(self.samples):
                if sample[0] == seq:
                    elapsed = now - sample[1]
                    if sample[2] is None and 0 <= elapsed <= _PROBE_TIMEOUT:
                        sample[2] = elapsed * 1000
                        self.last_ack = now
                    break
        return None

    def report(self, route, *, closed=False):
        now = self.clock()
        with self.lock:
            if closed:
                self.terminal = True
            age = now - (self.started if self.last_ack is None else self.last_ack)
            rtts = [r for _, _, r in self.samples if r is not None]
            due = [r for _, t, r in self.samples if now - t >= _PROBE_TIMEOUT]
            # Never include pending or only fast, successful echoes in the
            # denominator. A newly connected peer has no loss estimate yet.
            loss = round(due.count(None) * 100 / len(due)) if len(due) >= _MIN_PROBES else -1
            rtt = round(median(rtts)) if rtts else -1
            jitter = round(sum(abs(a-b) for a, b in zip(rtts, rtts[1:])) / (len(rtts)-1)) if len(rtts)>1 else -1
            if self.terminal:
                state = "lost"
            elif age >= _PROBE_TIMEOUT:
                state = "waiting"
            elif self.last_ack is None:
                state = "checking"
            elif jitter >= 40 or loss >= 10 or rtt >= 150:
                state = "unstable"
            else:
                state = "ok"
            if state in ("waiting", "lost"):
                rtt = jitter = -1
            status = route, state, jitter >= 0, loss >= 0
            if self.last_status == status and now < self.next_report:
                return None
            self.last_status = status
            self.next_report = now + 2.
            return f"@net {route} {rtt} {jitter} {loss} {state}"


incident_sink = None


def _show(line):
    if line:
        print(line + "\n", end="", flush=True)
        receiver=incident_sink
        if receiver:
            try:receiver(line)
            except Exception:pass


def enable_lan_preview(session_type):
    """GUI only. No probes until both players have approved the number."""
    approve = session_type.approve
    if getattr(approve, "_with_preview", False):
        return

    def approved(session):
        approve(session)
        if not session.has_info:  # no optional version handshake with this peer
            return
        ready = threading.Event()
        try:
            session._preview = _start_lan(session, (ready, session.sock)), ready
        except (OSError, RuntimeError):
            pass  # The ordinary post-countdown monitor can still try.

    approved._with_preview = True
    session_type.approve = approved


def monitor_lan(session):
    """After countdown the lobby's TCP socket belongs to the monitor."""
    preview = getattr(session, "_preview", None)
    if preview and preview[0].is_alive():
        worker, ready = preview
        ready.set()
        return worker
    return _start_lan(session)


def _start_lan(session, preview=None):
    # Reuse the released UDP discovery port. No game port or extra listener.
    role = 1 if session.host else 2
    port = (session.sock.getsockname() if session.host else session.sock.getpeername())[1]
    key = session.value(b"meter-v1")
    control = session.sock.dup()
    worker = threading.Thread(target=_lan_worker, name="Orbitals LAN network", daemon=True,
                              args=(control, session.local, session.peer, port, role, key, preview))
    try:
        worker.start()
    except RuntimeError:
        control.close()
        raise
    return worker


def _lan_preview(udp, control, meter, ready, original):
    """Use only the authenticated side channel during the game's own UDP check.

    A beta.11 peer begins listening only after countdown. Silence here is
    inconclusive, and never an input to the connection decision.
    """
    _show(meter.report("lan"))
    while not ready.is_set():
        if original.fileno() < 0:
            return ready.is_set()
        try:
            request = meter.request()
            if request:
                udp.send(request)
            if meter.last_ack is not None:
                _show(meter.report("lan"))
            # The next lobby barrier wakes select. Leave ALL bytes to its
            # owner and wait for the explicit post-countdown handoff.
            remaining = max(0, meter.next_ping-time.monotonic())
            readers = select.select([control, udp], [], [], min(.025, remaining))[0]
            if control in readers:
                while not ready.wait(.2):
                    if original.fileno() < 0:
                        return ready.is_set()
            elif udp in readers:
                reply = meter.receive(udp.recv(128))
                if reply:
                    udp.send(reply)
        except (BlockingIOError, ConnectionResetError, ConnectionRefusedError):
            # Windows may report ICMP port unreachable before a legacy
            # listener opens. Do not retry faster than scheduled.
            ready.wait(max(0, meter.next_ping-time.monotonic()))
    return True


def _lan_worker(control, local, peer, port, role, key, preview=None):
    def support(who):
        return hmac.digest(key, _METER + bytes([who]), "sha256")

    meter = None
    try:
        with control, socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
            udp.bind((local, port))
            udp.connect((peer, port))
            udp.setblocking(False)
            if preview:
                meter = NetworkMeter(role, key)
                if not _lan_preview(udp, control, meter, *preview):
                    return
            control.settimeout(3)
            control.sendall(support(role))
            received = bytearray()
            deadline = time.monotonic() + 3
            while len(received) < 32:
                control.settimeout(max(.01, deadline-time.monotonic()))
                block = control.recv(32-len(received))
                if not block:
                    return
                received.extend(block)
            if not hmac.compare_digest(received, support(3-role)):
                return
            if meter is None or meter.last_ack is None:
                # Do not count pre-listener probes as gameplay losses. Keep
                # sequence numbers monotone for a peer that did receive one.
                seq = meter.seq if meter else 0
                meter = NetworkMeter(role, key)
                meter.seq = seq
                _show(meter.report("lan"))
            while True:
                # Sample the broker before starting the next RTT clock. In
                # particular, LAN receives pongs on this same worker.
                extra = meter.chapter() if time.monotonic() >= meter.next_ping else None
                request = meter.request()
                if request:
                    udp.send(request)
                if extra:
                    try:
                        udp.send(extra)
                    except BlockingIOError:
                        pass  # Congestion drops optional updates, not the meter.
                # UDP discovery can be firewalled separately from the game.
                # A failed measurement must not declare the game disconnected.
                if meter.last_ack is not None:
                    _show(meter.report("lan"))
                elif time.monotonic()-meter.started > 6:
                    return
                ready = select.select([control, udp], [], [], max(0, meter.next_ping-time.monotonic()))[0]
                if control in ready:
                    return
                if udp in ready:
                    reply = meter.receive(udp.recv(128))
                    if reply:
                        udp.send(reply)
    except OSError:
        # Older launchers close their TCP socket immediately after countdown.
        return
    finally:
        if meter is not None:
            meter.chapter(False)
        # A failed optional UDP measurement is not a gameplay disconnect.
        _show("@net lan -1 -1 -1 legacy")


class Console:
    def __init__(self):
        self.done = threading.Event()
        self.inbox = queue.Queue()
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        buf = b""
        while chunk := os.read(sys.stdin.fileno(), 1024):
            buf += chunk
            if len(buf) > 16384:
                break
            while b"\n" in buf:
                line, buf = buf.split(b"\n", 1)
                reply = line.decode("utf-8-sig", "replace").strip()
                if reply == "!cancel":
                    self.done.set()
                    return
                self.inbox.put(reply)
        self.done.set()

    def check(self):
        if self.done.is_set():
            raise Cancelled()

    def ask(self, prompt, *, peer=None, timeout=None):
        print(prompt, flush=True)
        deadline = time.monotonic() + timeout if timeout is not None else None
        view = prompt.startswith("@pair-view ")
        replay = time.monotonic() + 2.
        while True:
            self.check()
            if view and time.monotonic() >= replay:
                print(prompt, flush=True)
                replay = time.monotonic() + 4.
            if peer is not None and peer.closed:
                raise ConnectionError("Связь прервалась до сверки цифр. Создайте новую комнату.")
            wait = .25
            if deadline is not None:
                wait = min(wait, deadline - time.monotonic())
                if wait <= 0:
                    if view or prompt == "@pair-ui":
                        raise TimeoutError("Не удалось показать цифры в лаунчере. Перезапустите WitchWare.")
                    raise TimeoutError("Время сверки истекло. Создайте новую комнату.")
            try:
                return self.inbox.get(timeout=wait)
            except queue.Empty:
                pass


class Tunnel:
    def __init__(self, host, console, config, *, compatibility=None, direct=False, room=False, virtual=False):
        self.virtual = virtual
        if (room and direct) or (virtual and not room):
            raise ValueError("Выберите один режим подключения.")
        if room:
            from iroh_room import Peer
        else:
            from rtc import Peer
        self.room = room
        self.host, self.console = host, console
        self.direct, self.loopback = direct, config is None
        self.compatibility = compatibility
        self.role = 1 if host else 2
        self.local = "127.0.0." + str(self.role)
        self.peer = "127.0.0." + str(3-self.role)
        self.sent = self.received = 0
        self.drop_out = self.drop_in = 0
        self.drop_mark = None
        self.udp_blocked = False
        self.meter = self.game_key = self.last_game = self.previous_stage = None
        self.game_sender = self.game_seq = 0
        self.game_end = threading.Event()
        self._pair_fallback = False
        self._pair_expected = self._late_identity = None
        self._pair_retry = None
        self._pair_arrived = threading.Event()
        self.monitor = self.repeat = None
        self.stop = threading.Event()
        self.sock = None
        self.port = None
        try:
            if not virtual:
                self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                self.sock.bind((self.peer, 0))
                self.port = self.sock.getsockname()[1]
                self.sock.connect((self.local, self.port))
                # A socket timeout applies to both directions. Keep the 200 ms
                # idle wait in the reader only, never on every delivery to the game.
                self.sock.setblocking(False)
            if room:
                self.rtc = Peer(host, self.receive, _loopback=self.loopback, virtual=virtual)
            elif direct and host:
                from direct_room import PORT
                self.rtc = Peer(True, [], self.receive, _loopback=self.loopback, bind_port=PORT)
            else:
                self.rtc = Peer(host, config or [], self.receive, _loopback=self.loopback)
        except BaseException:
            if self.sock is not None:
                self.sock.close()
            raise
        self.pump = threading.Thread(target=self.forward,daemon=True)

    def receive(self, data):
        if self.stop.is_set():
            return
        if data.startswith(_METER):
            expected = self._pair_expected
            if expected is not None and hmac.compare_digest(data, expected):
                self._pair_arrived.set()
                return
            reply = self.meter.receive(data) if self.meter else None
            if reply:
                self.rtc.send(reply)
            return
        if self.sock is None or not packet(data,3-self.role):
            return
        # A healthy path is not a new game session. Ignore the earlier
        # --check-lan instance (different key) and stop showing a live status
        # after an authenticated BYE or the native 10 s peer deadline.
        if self.game_key and data[4] in (2, 3, 4, 6) and not self.game_end.is_set():
            now = time.monotonic()
            sender, echo, seq = struct.unpack_from("<QQQ", data, 8)
            if (sender and echo and self.game_sender in (0, sender) and seq > self.game_seq
                    and self._signed(data)):
                self.game_sender, self.game_seq = sender, seq
                if data[4] in (4, 6) or (self.last_game is not None and now-self.last_game >= 10):
                    self.game_end.set()
                else:
                    self.last_game = now
        try:
            try:
                self.sock.send(data)
            except BlockingIOError:
                # A short local send stall may clear in the current 60 Hz
                # frame. Bound the retry per stall, not per queued datagram.
                if self.udp_blocked:
                    raise
                self.udp_blocked = True
                if not select.select([], [self.sock], [], 1 / 60)[1]:
                    raise
                self.sock.send(data)
            self.udp_blocked = False
            self.received += 1
        except OSError:
            self.drop_in += 1

    def _drops(self):
        # The WebRTC transmit counter includes failures already counted in
        # drop_out. Only the distinct incoming callback overflow belongs here.
        return self.drop_out, self.drop_in, self.rtc.incoming_overflow

    def _flush_drops(self):
        if self.drop_mark is None:
            return
        current = self._drops()
        if current == self.drop_mark:
            return
        delta = tuple(n - old for n, old in zip(current, self.drop_mark))
        self.drop_mark = current
        receiver = incident_sink
        if receiver:
            try:
                receiver("@localdrop %d %d %d" % delta)
            except Exception:
                pass  # Diagnostics must not interrupt forwarding or teardown.

    def _signed(self, data):
        return hmac.compare_digest(data[-32:], hmac.digest(self.game_key, data[:-32], "sha256"))

    def _repeat_stage(self, data):
        # Duplicate only the first signed READY/RELEASE snapshot. The receiver
        # accepts its sequence number once, even if both copies arrive.
        if not self.stop.is_set() and not self.game_end.is_set():
            self.rtc.send(data)

    def _stage(self, data):
        if len(data) != 80 or data[32:36] != bytes(4) or data[36] != 4 or not self._signed(data):
            return
        stage = data[37], data[40:48]
        if stage == self.previous_stage:
            return
        self.previous_stage = stage
        if self.repeat:
            self.repeat.cancel()
        if stage[0] in (3, 4) and all(struct.unpack("<II", stage[1])):
            self.repeat = threading.Timer(.022, self._repeat_stage, args=(data,))
            self.repeat.daemon = True
            self.repeat.start()

    def _watch(self):
        try:
            self._watch_network()
        finally:
            self.meter.chapter(False)

    def _watch_network(self):
        route = self.rtc.route()
        refresh = time.monotonic() + 2.
        while not self.stop.is_set():
            now = time.monotonic()
            if self.rtc.closed or self.game_end.is_set() or (self.last_game and now-self.last_game >= 10):
                self.game_end.set()
                _show(self.meter.report(route, closed=True))
                return
            if now >= refresh:
                self._flush_drops()
                route = self.rtc.route()
                refresh = now + 2.
            request = self.meter.request()
            if request:
                self.rtc.send(request)
            extra = self.meter.chapter(self.last_game is not None and now-self.last_game < _CHAPTER_TTL)
            if extra:
                self.rtc.send(extra)
            _show(self.meter.report(route))
            self.stop.wait(max(0, self.meter.next_ping - time.monotonic()))

    def forward(self):
        readers = [self.sock]
        while not self.stop.is_set():
            try:
                if not self.virtual and not select.select(readers, [], [], .2)[0]:
                    continue
                # Drain a burst in order without one readiness check per packet.
                while not self.stop.is_set():
                    data = self.sock.recv(.2 if self.virtual else 8192)
                    if data is None:
                        break
                    if not packet(data, self.role):
                        continue
                    try:
                        sent = self.rtc.send(data)
                    except (RuntimeError, OSError):
                        sent = False
                    if sent:
                        self.sent += 1
                    else:
                        self.drop_out += 1
                    if self.game_key and data[4] == 5:
                        try:
                            self._stage(data)
                        except (RuntimeError, OSError):
                            pass  # A missed optional retry isn't a dropped packet.
            except OSError:
                if self.virtual:
                    if not self.stop.is_set():
                        self.game_end.set()
                        print("Виртуальная LAN отключена. Создайте комнату заново.", flush=True)
                    return
                # Includes WouldBlock at the end of a burst and pre-game ICMP.
                continue

    def message(self, timeout, stage=None, *, identity=False):
        start = time.monotonic()
        end = start + timeout
        notice = start + 6
        # The stream remains authoritative for all normal traffic. Only the
        # guest's signed "shown" receipt has a datagram fallback, never approval.
        repeats = iter((.8, 2., 5., 10., 20., 32.))
        retry = next(repeats) if identity and self._pair_retry else float("inf")
        while time.monotonic() < end:
            self.console.check()
            try:
                data = self.rtc.recv_control(min(.4, max(.01,end-time.monotonic())))
            except TimeoutError:
                now = time.monotonic()
                if identity and self._pair_expected is not None and self._pair_arrived.is_set():
                    self._late_identity = self.value(b"\x02identity")
                    print("Напарник видит цифры. Сработал резервный канал сверки.", flush=True)
                    return self._late_identity
                if now - start >= retry:
                    self.rtc.send(self._pair_retry)
                    retry = next(repeats, float("inf"))
                if self.room and stage and now >= notice:
                    print("Жду напарника. Этап — " + stage + ".",flush=True)
                    notice = float("inf") if identity else now + 10
                continue
            if self._late_identity is not None and hmac.compare_digest(data, self._late_identity):
                # Ordered QUIC may subsequently deliver the original proof.
                # It must never count as a later barrier or consume its timeout.
                self._late_identity = None
                continue
            return data
        if stage:
            raise TimeoutError(f"Нет ответа за {timeout} с. Этап — {stage}. Создайте новое приглашение.")
        raise TimeoutError("Не получен ответ от напарника.")

    def value(self, purpose):
        return hmac.digest(self.key, VERSION + b"/" + purpose, "sha256")

    def _send_ready(self, name):
        self.rtc.send_control(self.value(bytes([self.role]) + name))

    def _wait_ready(self, name, timeout, stage):
        expected = self.value(bytes([3-self.role]) + name)
        if not hmac.compare_digest(expected, self.message(timeout, stage, identity=name == b"identity")):
            raise ValueError("Напарник перезапустил комнату или использует другую версию.")

    def barrier(self, name, timeout):
        self._send_ready(name)
        stage = ("подтверждение шести цифр" if name == b"identity" else
                 "создание виртуальной LAN" if name == b"virtual-adapter" else
                 "проверка игрового канала" if name == b"udp-passed" else "синхронизация запуска")
        self._wait_ready(name, timeout, stage)

    def _verify_digits(self):
        # Keep the existing identity frames and their role-specific MACs. A
        # successful QUIC write does not prove that the reply reached the guest.
        # The guest has always sent its frame without waiting for the host.
        ui = self.room and os.environ.get("WITCHWARE_PAIR_UI") == "1"
        if self.room and self.host:
            if ui:
                print("@pair-wait", flush=True)
            try:
                self._wait_ready(b"identity", 40, "готовность напарника к сверке")
            finally:
                self._pair_expected = None
        number = int.from_bytes(self.value(b"compare")[:4], "big") % 1000000
        atomic = ui and not self.host and os.environ.get("WITCHWARE_PAIR_VIEW") == "1"
        if not atomic:
            print(f"@pair {number:06d}", flush=True)
        if self.host:
            reply = (self.console.ask("@confirm", peer=self.rtc, timeout=115) if ui
                     else self.console.ask("@confirm"))
            if reply != "!approve":
                raise Cancelled()
            if self.room:
                self._send_ready(b"identity")
                return
        else:
            # Local UI acknowledgement is NOT permission to start the game.
            view = f"@pair-view {number:06d}" if atomic else "@pair-ui"
            if ui and self.console.ask(view, peer=self.rtc, timeout=15) != "!shown":
                raise Cancelled()
            if ui:
                print("Цифры показаны. Передаю готовность ведущему.", flush=True)
            print("Сверьте шесть цифр с ведущим. Он подтвердит подключение.", flush=True)
        self.barrier(b"identity", 120)

    def pair(self):
        print("Открываю комнату…" if self.room else "Подготовка прямого соединения…",flush=True)
        prefix = _INFO_NONCE if self.compatibility else _METER
        if self.room and self.compatibility:
            prefix = _PAIR_CAP
        nonce = prefix + secrets.token_bytes(32-len(prefix))
        if self.room:
            self.rtc.exchange(self.console, hello=VERSION + nonce,
                              info=self.compatibility.info if self.compatibility else None)
        elif self.direct:
            import direct_room
            direct_room.exchange(self.rtc, self.console, self.host, validate_sdp, test=self.loopback)
        elif self.host:
            offer = self.rtc.offer()
            import sdp_code
            invite = pack(offer, "ORB1-H-") if self.loopback else sdp_code.encode(offer, "ORB1-H-")
            print("@copy " + invite, flush=True)
            answer = self.console.ask("@response")
            self.rtc.accept(unpack(answer, "ORB1-J-"))
        else:
            offer = self.console.ask("@invite")
            sdp = self.rtc.answer(unpack(offer, "ORB1-H-"))
            import sdp_code
            encode = sdp_code.encode if offer.startswith("ORB2-H-") else pack
            answer = encode(sdp, "ORB1-J-")
            print("@copy " + answer,flush=True)
            print("Отправьте ответ ведущему. Он должен вставить его в своё окно.",flush=True)
        deadline = time.monotonic() + 35
        while True:
            self.console.check()
            try:
                self.rtc.wait_open(timeout=.5)
                break
            except (TimeoutError, ConnectionError) as exc:
                if isinstance(exc, TimeoutError) and time.monotonic() < deadline:
                    continue
                if self.room:
                    raise ConnectionError("Комната недоступна. Создайте новое приглашение или выберите «Другие способы» → «Два кода».") from None
                if self.direct:
                    raise ConnectionError("Приглашение принято, но UDP не прошёл. Ведущему нужен доступный UDP 47017.") from None
                print("@route-failed", flush=True)
                raise ConnectionError("Обмен кодами завершён, но канал не открылся. Создайте новую комнату "
                                      "и сразу вставьте ответ. Если повторится, вернитесь к обычной комнате.") from None
        # Keep the 32-byte nonce and meter prefix for beta.4. At least
        # 128 fresh random bits remain. Only two new peers exchange info.
        if not self.room:
            self.rtc.send_control(VERSION + nonce)
        else:
            route = {"relay":"через ретранслятор", "direct":"напрямую"}.get(self.rtc.route(), "через iroh")
            print("Напарник подключён " + route + ". Проверяю протокол комнаты…", flush=True)
        other = self.message(30 if self.room else 15, "протокол комнаты")
        if len(other) != len(VERSION)+32 or not other.startswith(VERSION):
            if self.compatibility:
                version = other[:-32]
                mismatch = version != VERSION and re.fullmatch(rb"Orbitals-[0-9]{3}-wait-v[0-9]{1,3}", version)
                self.compatibility.report("conflict" if mismatch else "unknown")
            raise ValueError("Не удалось согласовать версию сетевого подключения.")
        remote = other[-32:]
        self.key = hashlib.sha256(VERSION + (nonce + remote if self.host else remote + nonce)).digest()
        if self.compatibility:
            if self.room and self.rtc.peer_info is not None:
                if not remote.startswith(_INFO_NONCE):
                    raise ValueError("Неверное приветствие комнаты.")
                self.compatibility.compare(self.rtc.peer_info)
            else:
                if self.room and remote.startswith(_INFO_NONCE):
                    print("Сверяю версии игры и моды…",flush=True)
                self.compatibility.exchange(self, remote.startswith(_INFO_NONCE), self.rtc.send_control,
                                            lambda _: self.message(30 if self.room else 10, "сверка версий игры"))
        if self.room and self.compatibility and remote.startswith(_PAIR_CAP):
            self._pair_fallback = True
            receipt = _PAIR_BACKUP + self.value(b"\x02pair-screen-ready-v1")
            if self.host:
                self._pair_expected = receipt
            else:
                self._pair_retry = receipt
        self._verify_digits()
        self._pair_retry = None
        if self.virtual:
            import virtual_lan
            subnet = int.from_bytes(self.value(b"virtual-lan-subnet-v1")[:2],"big") & 0x3fff
            print("Включаю виртуальную LAN. Подтвердите запрос Windows на обоих ПК.",flush=True)
            device = virtual_lan.Adapter("orbitals", self.role, subnet, self.console.check)
            self.local, self.peer, self.port = device.local, device.peer, device.port
            self.sock = device
            self.barrier(b"virtual-adapter",100)
            print("Виртуальная LAN готова. Проверяю игровой канал…",flush=True)
        if remote.startswith(_METER):
            self.meter = NetworkMeter(self.role, self.value(b"meter"))
            self.monitor = threading.Thread(target=self._watch, name="Orbitals network", daemon=True)
            self.monitor.start()
        else:
            _show(f"@net {self.rtc.route()} -1 -1 -1 legacy")
        self.pump.start()

    @property
    def coordinated_probe(self):
        return self.room and getattr(self.rtc, "resilient", False)

    def probe_result(self, attempt, passed):
        """Both peers must pass the same pre-launch game probe."""
        if not self.coordinated_probe or attempt not in (0, 1):
            raise ValueError("Ошибка согласования проверки UDP.")
        def result(role, ok):
            return self.value(b"udp-check/v1/" + bytes((attempt, role, int(ok))))
        self.rtc.send_control(result(self.role, passed))
        other = self.message(55, "результат проверки UDP")
        if hmac.compare_digest(other, result(3 - self.role, True)):
            return passed
        if not hmac.compare_digest(other, result(3 - self.role, False)):
            raise ValueError("Не удалось сверить результат проверки UDP.")
        return False

    def countdown(self):
        self.barrier(b"udp-passed",50)
        print("Проверка UDP пройдена. Подтверждаю готовность напарника…", flush=True)
        if self.room:
            route = {"relay": "через ретранслятор", "direct": "напрямую"}.get(self.rtc.route())
            if route:
                print("Соединение после проверки UDP — " + route + ".", flush=True)
        # Preserve every control message and deadline for older peers. The
        # game probes have already exited on both PCs at this point.
        for i in (3,2,1):
            self.console.check()
            # One peer can still be waiting for udp-passed (50 s) if it took
            # the fallback. Give that peer the same deadline on the first ACK.
            # Leave room for the same authenticated peer to reconnect during
            # countdown. No extra sleeping or work on a healthy connection.
            limit = 30 if self.room and getattr(self.rtc, "resilient", False) else 6
            self.barrier(bytes([i]), 50 if self._pair_fallback and i == 3 else limit)
        self.drop_mark = self._drops()  # exclude the short-lived LAN test
        self.game_key = self.value(b"game")[:16]

    def close(self):
        self.stop.set()
        if self.pump.is_alive():
            self.pump.join(1)
        if self.repeat:
            self.repeat.cancel()
            self.repeat.join(1)
        if self.monitor:
            self.monitor.join(1)
        self.rtc.close()
        if self.sock is not None:
            self.sock.close()
        self._flush_drops()
        if not self.pump.ident and self.sent == self.received == 0:
            return  # Early pairing errors have no game traffic to report.
        queue_name = "iroh" if self.room else "WebRTC"
        print(f"Пакеты игры   отправлено {self.sent}   принято {self.received}   "
              f"локально отброшено {self.drop_out + self.drop_in} "
              f"(к напарнику {self.drop_out}, к игре {self.drop_in}). "
              f"Переполнения входной очереди {queue_name}   {self.rtc.incoming_overflow}", flush=True)


def play(launch, args, *, local_test=False):
    ui = Console()
    room = not local_test and os.environ.get("WITCHWARE_ROOM") == "1"
    virtual = room and os.environ.get("WITCHWARE_VLAN") == "1"
    direct = not local_test and os.environ.get("WITCHWARE_DIRECT") == "1"
    try:
        config = None if local_test else [] if direct or room else servers(ui.check)
    except Cancelled:
        return 0
    session = Tunnel(args.role=="host",ui,config,direct=direct,room=room,virtual=virtual,
                     compatibility=getattr(args, "compatibility", None))

    @contextmanager
    def connection(*unused):
        yield session

    original = launch.lobby_module
    try:
        try:
            session.pair()
        except (OSError, ValueError, RuntimeError) as error:
            print("@pair-failed", flush=True)
            reason = str(error) if isinstance(error,(TimeoutError,ConnectionError,ValueError)) and not getattr(error, "errno", None) else ""
            print(reason or "Не удалось подключиться. Проверьте сеть и создайте новую комнату.",flush=True)
            return 1
        args.port = session.port
        launch.lobby_module = lambda: SimpleNamespace(connect=connection, Cancelled=Cancelled,
                                                     PairingUnavailable=ConnectionError)
        return launch.launch(args)
    except Cancelled:
        print("Подключение отменено.", flush=True)
        return 0
    finally:
        launch.lobby_module = original
        session.close()


if __name__ == "__main__":
    # Test subprocesses never connect to external ICE servers.
    import bridge
    role = sys.argv[1]
    assert role in ("host", "join")
    if len(sys.argv) == 3:
        exe = Path(sys.argv[2])
        assert exe.resolve().is_relative_to(bridge.KIT / "build/pairs")
        args = SimpleNamespace(role=role, lobby=True, exe=exe, bind=None, check=False, port=47015,
                               frames="smooth", display="game", sync_loads=True, wait_world=True)
        sys.exit(play(bridge.launch, args, local_test=True))
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        session = Tunnel(role == "host", Console(), None)
        try:
            sock.bind((session.local, session.port))
            sock.connect((session.peer, session.port))
            sock.settimeout(8)
            session.pair()
            session.barrier(b"local-test",10)
            body = secrets.token_bytes(4156)
            sock.send(b"ORB\x02\x03" + bytes([session.role,0,16]) + body)
            assert packet(sock.recv(8192),3-session.role)
            # Only the two-process loopback test reaches this branch. Measure
            # the full UDP -> WebRTC -> UDP path, including its return trip.
            start = time.perf_counter()
            session.countdown()
            ready_ms = (time.perf_counter() - start) * 1000
            timings = []
            pattern = bytes(range(256)) * 17
            for n in range(110):
                length = (0, 64, 256, 1024, 4096)[n % 5]
                probe = (b"ORB\x02\x03\x01" + length.to_bytes(2, "little")
                         + n.to_bytes(4, "little") + pattern[:56+length])
                echo = probe[:5] + b"\x02" + probe[6:]
                if session.host:
                    start = time.perf_counter()
                    sock.send(probe)
                    if sock.recv(8192) != echo:
                        raise RuntimeError("Нарушена целостность ответа.")
                    if n >= 10:
                        timings.append((time.perf_counter() - start) * 1000)
                else:
                    if sock.recv(8192) != probe:
                        raise RuntimeError("Нарушена целостность запроса.")
                    sock.send(echo)
            if timings:
                timings.sort()
                print(f"Local loopback WebRTC ready {ready_ms:.3f} ms, 100 RTT samples, "
                      f"p50 {timings[49]:.3f} ms, p95 {timings[94]:.3f} ms, "
                      f"max {timings[-1]:.3f} ms", flush=True)
            session.barrier(b"finished",10)
            time.sleep(.25)
            print("UDP 4164 OK", flush=True)
        finally:
            session.close()
