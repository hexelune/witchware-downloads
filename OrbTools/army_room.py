"""Private Army of Two room. This process has no access to the launcher's profile.
Only the two fixed endpoints of the local game and its three lobby services
are reachable. No addresses, listener ports or commands come from the peer.
"""
import contextlib
import errno
import hashlib
import importlib.util
import os
from pathlib import Path
import queue
import secrets
import select
import socket
import struct
import sys
import threading
import time

def transport_module(name="iroh_room"):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(name+".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module

transport = transport_module()
modes = transport_module("army_modes")
UDP = (1000, 1002, 18491)
TCP = (18480, 18485, 13505)
FPS = (60, 120, 144, 200, 240)
HELLO = struct.Struct("!4sBH32s")
OPEN, DATA, CLOSE = (b"O", b"D", b"X")
MAX_CONNECTIONS = 12
PENDING = (errno.EINPROGRESS, errno.EWOULDBLOCK, errno.EALREADY, 10035, 10036, 10037)

class Cancelled(Exception):
    pass

class PartnerLeft(Exception):
    pass

class BadPair(Exception):
    pass

def event(line):
    print(line + "\n", end="", flush=True)

class Input:
    def __init__(self):
        self.items = queue.Queue(4)
        self.stop = threading.Event()
        threading.Thread(target=self.read, name="Army launcher", daemon=True).start()

    def read(self):
        try:
            while not self.stop.is_set():
                line = sys.stdin.buffer.readline(8195)
                if not line.endswith(b"\n") or line.strip() == b"close":
                    return
                self.items.put_nowait(line.strip().decode("ascii"))
        except (ValueError, OSError, queue.Full):
            pass
        finally:
            self.stop.set()

    def check(self):
        if self.stop.is_set():
            raise Cancelled

    def ask(self, event_name):
        end = time.monotonic() + 180
        while time.monotonic() < end:
            self.check()
            try:
                return self.items.get(timeout=.1)
            except queue.Empty:
                pass
        raise TimeoutError

class ArmyPeer(transport.Peer):
    def __init__(self, host, datagram, *, local=False, virtual=False):
        super().__init__(host, datagram, _loopback=local)
        self._prefix = "WAL1-" if virtual else "WWA1-"
        label = b"witchware-army-lan/" if virtual else b"witchware-army/"
        self._protocol, self._fast, self._ack, self._resume = (
            label + bytes([ord('0') + i]) for i in range(1, 5))

def ordered(a, b, host):
    return a + b if host else b + a

def read_reply(peer, console, seconds):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        console.check()
        try:
            return peer.recv_control(.1)
        except TimeoutError:
            pass
    raise TimeoutError

def pair(peer, console, build, fps, binding=None):
    hello = HELLO.pack(b"AO2\x01", peer.host, fps, secrets.token_bytes(32))
    if binding is None:
        peer.exchange(console, hello=hello, info=build)
        other = read_reply(peer, console, 6)
        if peer.peer_info != build or not peer.resilient:
            raise BadPair("version")
    else:
        peer.send_control(build + hello)
        msg = read_reply(peer, console, 10)
        if not msg.startswith(build):
            raise BadPair("version")
        other = msg[len(build):]
    if len(other) != HELLO.size:
        raise BadPair("version")
    magic, role, target, _ = HELLO.unpack(other)
    if role != int(not peer.host) or magic != b"AO2\x01" or target not in FPS:
        raise BadPair("version")
    if target != fps:
        raise BadPair("fps " + str(target))
    digest = hashlib.sha256(build + (binding or b"") + ordered(hello, other, peer.host)).digest()
    event("@digits %06d" % (int.from_bytes(digest[:8], "big") % 1000000))
    if peer.host:
        end = time.monotonic() + 120
        while True:
            console.check()
            if peer.closed:
                raise ConnectionError
            if time.monotonic() >= end:
                raise TimeoutError
            try:
                if console.items.get(timeout=.1) != "approve":
                    raise Cancelled
                break
            except queue.Empty:
                pass
        peer.send_control(b"allow" + digest)
        if read_reply(peer, console, 12) != b"joined" + digest:
            raise BadPair("version")
        peer.send_control(b"play")
    else:
        if read_reply(peer, console, 135) != b"allow" + digest:
            raise BadPair("declined")
        peer.send_control(b"joined" + digest)
        if read_reply(peer, console, 12) != b"play":
            raise BadPair("version")
    return digest

def payload_ok(n, data):
    if n == 0:
        return 2 <= len(data) <= 4096
    if n == 1:
        return 16 <= len(data) <= 4096 and data.startswith(b"AO2L")
    return n == 2 and 8 <= len(data) <= 4096 and data.startswith(b"AO2I1 ")

class Channel:
    def __init__(self, sock, pending=False):
        self.sock, self.pending = sock, pending
        self.output = bytearray()
        self.expire = time.monotonic() + 8
        self.closing = False

class Bridge:
    def __init__(self, host):
        self.host = host
        self.game = "127.18.6.1" if host else "127.18.6.4"
        self.proxy = "127.18.6.2" if host else "127.18.6.3"
        self.udp, self.listeners, self.channels = [], [], {}
        self.sequence = 0
        self.enabled = False
        self.peer = None
        self.counts = [0] * 8

    def bind(self, port, kind):
        s = socket.socket(socket.AF_INET, kind)
        try:
            if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
                s.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
            s.setblocking(False)
            s.bind((self.proxy, port))
            if kind == socket.SOCK_STREAM:
                s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            return s
        except BaseException:
            s.close()
            raise

    def prepare(self):
        for port in UDP:
            self.udp.append(self.bind(port, socket.SOCK_DGRAM))
        if not self.host:
            for port in TCP:
                s = self.bind(port, socket.SOCK_STREAM)
                self.listeners.append(s)
                s.listen(4)

    def datagram(self, packet):
        if not self.enabled or not packet or not payload_ok(packet[0], packet[1:]):
            return
        n = packet[0]
        with contextlib.suppress(OSError):
            self.udp[n].sendto(packet[1:], (self.game, UDP[n]))
            self.counts[3 + n] += 1

    def send_local(self, s):
        n = self.udp.index(s)
        for _ in range(24):
            try:
                data, source = s.recvfrom(4097)
            except OSError:
                return
            if source == (self.game, UDP[n]) and payload_ok(n, data):
                if self.peer.send(bytes([n]) + data):
                    self.counts[n] += 1

    def accept(self, listener):
        s, source = listener.accept()
        if source[0] != self.game or len(self.channels) >= MAX_CONNECTIONS:
            s.close()
            return
        s.setblocking(False)
        s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        while True:
            self.sequence = self.sequence % 65535 + 1
            key = self.sequence.to_bytes(2, "big")
            if key not in self.channels:
                break
        self.channels[key] = Channel(s)
        self.peer.send_control(OPEN + key + bytes([self.listeners.index(listener)]))

    def drop(self, key, notify=True):
        chan = self.channels.pop(key, None)
        if chan:
            chan.sock.close()
            if notify and not chan.closing:
                self.peer.send_control(CLOSE + key)

    def control(self, frame):
        if frame == b"end":
            raise PartnerLeft
        if len(frame) < 3:
            raise BadPair("protocol")
        op, key, body = frame[:1], frame[1:3], frame[3:]
        chan = self.channels.get(key)
        if op == OPEN:
            if (not self.host or len(body) != 1 or body[0] >= len(TCP) or chan or
                    len(self.channels) >= MAX_CONNECTIONS):
                raise BadPair("protocol")
            s = self.bind(0, socket.SOCK_STREAM)
            self.channels[key] = Channel(s, True)
            result = s.connect_ex((self.game, TCP[body[0]]))
            if result == 0:
                self.channels[key].pending = False
            elif result not in PENDING:
                self.drop(key)
        elif op == CLOSE and not body:
            if chan and chan.output:
                chan.closing = True
                chan.expire = time.monotonic() + 3
            else:
                self.drop(key, False)
        elif op == DATA and 0 < len(body) <= 4096:
            # Opposite halves may close at the same time.
            if chan and not chan.closing:
                if len(chan.output) + len(body) > 131072:
                    self.drop(key)
                    return
                chan.output.extend(body)
                self.counts[7] += len(body)
        else:
            raise BadPair("protocol")

    def tick(self):
        for _ in range(20):
            try:
                frame = self.peer.recv_control(0)
            except TimeoutError:
                break
            self.control(frame)
        readers = self.udp + self.listeners + [c.sock for c in self.channels.values()
                                               if not c.pending and not c.closing]
        writers = [c.sock for c in self.channels.values() if c.output or c.pending]
        rd, wr, exc = select.select(readers, writers, writers, .003)
        for s in rd:
            if s in self.udp:
                self.send_local(s)
            elif s in self.listeners:
                with contextlib.suppress(BlockingIOError, ConnectionResetError):
                    self.accept(s)
        now = time.monotonic()
        for key, c in tuple(self.channels.items()):
            s = c.sock
            if s in exc or ((c.pending or c.closing) and now >= c.expire):
                self.drop(key)
                continue
            try:
                if s in wr:
                    if c.pending and s.getsockopt(socket.SOL_SOCKET, socket.SO_ERROR):
                        self.drop(key)
                        continue
                    c.pending = False
                    if c.output:
                        written = s.send(c.output)
                        del c.output[:written]
                    if c.closing and not c.output:
                        self.drop(key, False)
                        continue
                if s in rd:
                    data = s.recv(4096)
                    if data:
                        self.counts[6] += len(data)
                        self.peer.send_control(DATA + key + data)
                    else:
                        self.drop(key)
            except BlockingIOError:
                pass
            except OSError:
                self.drop(key)

    def serve(self, peer, console):
        self.peer = peer
        self.enabled = True
        event("@ready")
        next_check = 0
        last = ""
        while not peer.closed:
            console.check()
            if time.monotonic() > next_check:
                next_check = time.monotonic() + 2
                route = peer.route()
                if route != last:
                    last = route
                    event("@route " + route)
            self.tick()
        raise ConnectionError

    def leave(self, partner_first):
        # Distinguish a normal exit from an interrupted session. Wait briefly
        # for the other end to read the ordered message even on a relay.
        if not self.enabled or self.peer.closed:
            return
        self.enabled = False
        with contextlib.suppress(ConnectionError, TimeoutError):
            self.peer.send_control(b"ack" if partner_first else b"end")
            end = time.monotonic() + 0.6
            while not self.peer.closed and time.monotonic() < end:
                line = self.peer.recv_control(max(0, end - time.monotonic()))
                if line in (b"ack", b"end"):
                    break

    def close(self):
        self.enabled = False
        for s in self.udp + self.listeners + [c.sock for c in self.channels.values()]:
            s.close()

def run(host, build, fps, local=False, kind="room"):
    console = Input()
    bridge = Bridge(host)
    peer = binding = vlan = None
    try:
        try:
            bridge.prepare()
        except OSError:
            raise BadPair("busy") from None
        if kind in ("codes", "ip", "lan"):
            peer, binding = modes.open_rtc(kind, host, bridge.datagram, console, local)
        elif kind == "vlan":
            vlan = modes.LanLink(host, bridge.datagram, payload_ok)
            peer = ArmyPeer(host, vlan.receive, local=local, virtual=True)
        elif kind == "room":
            peer = ArmyPeer(host, bridge.datagram, local=local)
        else:
            raise BadPair("invite")
        digest = pair(peer, console, build, fps, binding)
        if vlan:
            event("@adapter")
            try:
                vlan.connect(peer, console, digest)
            except (OSError, ValueError):
                raise BadPair("adapter") from None
        bridge.serve(vlan or peer, console)
    except PartnerLeft:
        event("@ended")
        bridge.leave(True)
        return 0
    except Cancelled:
        bridge.leave(False)
        return 0
    except BadPair as err:
        event("@error " + str(err))
    except TimeoutError:
        event("@error timeout")
    except ConnectionError as err:
        if kind == "lan":
            event("@error lan")
        elif kind == "ip":
            event("@error ip")
        elif kind == "codes":
            event("@error rtc")
        elif "проверить компонент iroh" in str(err):
            event("@error module")
        elif "истёк" in str(err):
            event("@error expired")
        else:
            event("@error offline" if not bridge.enabled else "@error lost")
    except ValueError:
        event("@error invite")
    except OSError:
        event("@error " + ("lan" if kind=="lan" else "ip" if kind=="ip" else "module"))
    except Exception:
        if local:
            import traceback
            traceback.print_exc()
        event("@error system")
    finally:
        bridge.enabled = False
        if vlan:
            vlan.close()
        if peer:
            peer.close()
        bridge.close()
        if local:
            event("@counts " + " ".join(map(str, bridge.counts)))
    return 1

if __name__ == "__main__":
    if sys.argv[1:] == ["find"]:
        for ip in modes.discover():
            event("@found " + ip)
        raise SystemExit(0)
    if len(sys.argv) not in (4,5) or sys.argv[1] not in ("host", "guest") or len(sys.argv[2]) != 20:
        raise SystemExit(2)
    build_id = bytes.fromhex(sys.argv[2])
    rate = int(sys.argv[3])
    if len(build_id) != 10 or rate not in FPS:
        raise SystemExit(2)
    raise SystemExit(run(sys.argv[1] == "host", build_id, rate, kind=sys.argv[4] if len(sys.argv)==5 else "room"))
