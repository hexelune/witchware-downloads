"""Army of Two-specific signalling. No launcher account, public status or game files here.

Load the exact WitchWare transports from the verified game module. Each import is
private to this short-lived process. The Orbitals modules on disk are read-only.
"""
import contextlib
import hashlib
import importlib.util
import ipaddress
import re
import secrets
import select
import socket
import struct
import threading
import time
from pathlib import Path


def component(name):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def out(message):
    print(message, flush=True)


def validate(sdp):
    # A single libdatachannel SDP with numeric UDP candidates and a DTLS fingerprint.
    if (len(sdp) > 24576 or not sdp.isascii() or "\0" in sdp or not sdp.startswith("v=0")
            or sdp.count("m=") != 1 or not re.search(
                r"(?m)^m=application [0-9]+ UDP/DTLS/SCTP webrtc-datachannel\r?$", sdp)
            or len(re.findall(r"(?im)^a=fingerprint:", sdp)) != 1
            or not re.search(r"(?im)^a=fingerprint:sha-256 (?:[0-9a-f]{2}:){31}[0-9a-f]{2}\r?$", sdp)):
        raise ValueError
    lines = [row.split() for row in sdp.splitlines() if row.startswith("a=candidate:")]
    if not 1 <= len(lines) <= 64:
        raise ValueError
    for row in lines:
        if (len(row) < 8 or row[1] != "1" or row[2].lower() != "udp"
                or not row[5].isdigit() or not 1 <= int(row[5]) <= 65535
                or row[6] != "typ" or row[7] not in ("host", "srflx", "relay", "prflx")):
            raise ValueError
        addr = ipaddress.ip_address(row[4])
        if addr.is_multicast or addr.is_unspecified:
            raise ValueError
    return sdp


def text_codes(peer, console, host):
    codec = component("sdp_code")
    # Compact encoding is shared. Only Army prefixes enter or leave this game.
    def encode(sdp, role):
        body = codec.encode(validate(sdp), "ORB1-" + role + "-")
        return "WWA2-" + body[5:]

    def decode(text, role):
        if not text.startswith("WWA2-" + role + "-"):
            raise ValueError
        return validate(codec.decode("ORB2-" + text[5:], "ORB1-" + role + "-"))

    if host:
        offer = encode(peer.offer(), "H")
        out("@copy " + offer)
        answer = console.ask("@answer")
        peer.accept(decode(answer, "J"))
    else:
        offer = console.ask("@offer")
        answer = encode(peer.answer(decode(offer, "H")), "J")
        out("@copy " + answer)
    return hashlib.sha256((offer + "\n" + answer).encode("ascii")).digest()


def direct(peer, console, host, local):
    # Preserve the UDP/TCP port, TLS checks and ephemeral invitation workflow.
    ip = component("direct_room")
    ip.IDENTITY = "WitchWare-Army-IP1"
    old_encode, old_decode = ip.invite, ip.parse

    def encode(address, key):
        return "WAI1-" + old_encode(address, key)[4:]

    def decode(text, test=False):
        if not text.startswith("WAI1-"):
            raise ValueError
        return old_decode("IP1-" + text[5:], test)

    ip.invite, ip.parse = encode, decode
    ip.exchange(peer, console, host, validate, test=local)
    return b"Army-IP1"


LAN_PORT = 47019
LAN_PROBE = 47020
LAN_TAG = b"WitchWare-Army/LAN1"
LAN_RANGES = [ipaddress.ip_network(cidr) for cidr in (
    "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "26.0.0.0/8", "100.64.0.0/10", "169.254.0.0/16")]


def private_ip(value, test=False):
    try:
        addr = ipaddress.IPv4Address(value)
        if test:
            return addr.is_loopback
        return any(addr in net and addr not in (net.network_address, net.broadcast_address) for net in LAN_RANGES)
    except ValueError:
        return False


def interfaces(test=False):
    if test:
        return ["127.0.0.1"]
    addresses = []
    for *_, (ip, _) in socket.getaddrinfo(socket.gethostname(), 0, socket.AF_INET, socket.SOCK_DGRAM):
        if private_ip(ip) and ip not in addresses:
            addresses.append(ip)
    # First offer VPN addresses, just as on the Orbitals page.
    return sorted(addresses, key=lambda a: not a.startswith(("26.", "100.")))


def _beacons(stop, test):
    with socket.socket(type=socket.SOCK_DGRAM) as listen:
        listen.bind(("127.0.0.1" if test else "", LAN_PROBE))
        listen.settimeout(.18)
        while not stop.is_set():
            try:
                packet, addr = listen.recvfrom(128)
                if (private_ip(addr[0], test) and packet.startswith(LAN_TAG+b"?")
                        and len(packet) == len(LAN_TAG)+13):
                    listen.sendto(LAN_TAG+b"!" + packet[-12:], addr)
            except TimeoutError:
                pass
            except OSError:
                return


def discover(test=False):
    # A local broadcast only on the explicit search action. No IP or port scanning.
    nonce = secrets.token_bytes(12)
    found = set()
    with contextlib.ExitStack() as stack:
        queries = []
        for ip in interfaces(test):
            with contextlib.suppress(OSError):
                s = stack.enter_context(socket.socket(type=socket.SOCK_DGRAM))
                s.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
                s.bind((ip, 0))
                s.setblocking(False)
                s.sendto(LAN_TAG+b"?"+nonce, ("127.0.0.1" if test else "255.255.255.255", LAN_PROBE))
                queries.append(s)
        until = time.monotonic() + 1.65
        while queries and time.monotonic() < until:
            for s in select.select(queries, [], [], .08)[0]:
                with contextlib.suppress(OSError):
                    data, addr = s.recvfrom(128)
                    if (len(found) < 16 and addr[1] == LAN_PROBE and private_ip(addr[0], test)
                            and data == LAN_TAG+b"!"+nonce):
                        found.add(addr[0])
    return sorted(found)


def lan(peer, console, host, local):
    # Restrict ICE to the two endpoints of the selected LAN connection.
    ip = component("direct_room")
    if host:
        addresses = interfaces(local)
        if not addresses:
            raise ConnectionError("lan")
        with socket.socket() as listener:
            listener.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
            listener.bind(("127.0.0.1" if local else "", LAN_PORT))
            listener.listen(2)
            listener.settimeout(.15)
            stop = threading.Event()
            def advertise():
                with contextlib.suppress(OSError):
                    _beacons(stop, local)
            announcer = threading.Thread(target=advertise, daemon=True)
            announcer.start()
            try:
                raw = peer.offer()
                out("@lan " + " ".join(addresses[:8]))
                end = time.monotonic() + 180
                while True:
                    console.check()
                    if time.monotonic() >= end:
                        raise TimeoutError
                    try:
                        s, remote = listener.accept()
                    except TimeoutError:
                        continue
                    with s:
                        address = s.getsockname()[0]
                        if address not in addresses or not private_ip(remote[0], local):
                            continue
                        s.settimeout(.4)
                        try:
                            if ip._exact(s, len(LAN_TAG), console) != LAN_TAG:
                                continue
                            offer = ip._endpoint(raw, address, LAN_PORT)
                            ip._send(s, offer)
                            answer = validate(ip._read(s, console))
                            safe = ip._endpoint(answer, remote[0])
                            if safe != answer:
                                continue
                        except (OSError, ValueError):
                            continue
                        peer.accept(safe)
                        s.sendall(b"OK")
                        break
            finally:
                stop.set()
                announcer.join(.35)
    else:
        address = console.ask("@lan-ip")
        if not private_ip(address, local):
            raise ValueError
        with socket.socket() as s:
            s.settimeout(6)
            s.connect((address, LAN_PORT))
            s.settimeout(.4)
            s.sendall(LAN_TAG)
            offer = validate(ip._read(s, console))
            if ip._endpoint(offer, address, LAN_PORT) != offer:
                raise ValueError
            answer = ip._endpoint(peer.answer(offer), s.getsockname()[0])
            ip._send(s, answer)
            if ip._exact(s, 2, console) != b"OK":
                raise ConnectionError("lan")
    return hashlib.sha256((offer + "\n" + answer).encode("ascii")).digest()


def open_rtc(kind, host, incoming, console, local):
    rtc = component("rtc")
    servers = []
    if kind == "codes" and not local:
        servers = component("ice_select").select_stun(console.check)
        out("@stun " + ("google" if servers and servers[0].endswith(":19302")
                        else "twilio" if servers else "local"))
    port = {"ip": 47017, "lan": LAN_PORT}.get(kind) if host else None
    peer = rtc.Peer(host, servers, incoming, _loopback=local, bind_port=port)
    peer.host = host
    try:
        if kind == "codes":
            transcript = text_codes(peer, console, host)
        elif kind == "ip":
            transcript = direct(peer, console, host, local)
        else:
            transcript = lan(peer, console, host, local)
        until = time.monotonic() + 40
        while True:
            console.check()
            if time.monotonic() >= until:
                raise TimeoutError
            try:
                peer.wait_open(timeout=.15)
                return peer, transcript
            except TimeoutError:
                pass
    except BaseException:
        peer.close()
        raise


class LanLink:
    """Optional one-session Wintun adapter, restricted to Army's UDP frame.

    Only game messages travel through the driver. The ordered control channel
    remains available for setup, fixed lobby services and normal shutdown.
    """
    def __init__(self, host, deliver, valid):
        self.role = 1 if host else 2
        self.deliver = deliver
        self.valid = valid
        self.stop = threading.Event()
        self.sock = self.device = self.reader = self.writer = None
        self.transport = None

    def connect(self, peer, console, digest):
        self.transport = peer
        self.send_control = peer.send_control
        self.recv_control = peer.recv_control
        self.route = peer.route
        # A separate module instance. No changes to the installed Orbitals profile.
        driver = component("virtual_lan")
        driver.PROFILES = {"army": (47018, 8, 4102)}
        driver._MODE = "--witchware-army-adapter"
        subnet = int.from_bytes(digest[:2], "big") % 16384
        self.device = driver.Adapter("army", self.role, subnet, console.check)
        self.sock = socket.socket(type=socket.SOCK_DGRAM)
        self.sock.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        self.sock.bind((self.device.local, self.device.port))
        self.sock.connect((self.device.peer, self.device.port))
        self.sock.settimeout(.18)
        self.reader = threading.Thread(target=self._from_driver, daemon=True)
        self.writer = threading.Thread(target=self._to_game, daemon=True)
        self.reader.start()
        self.writer.start()
        # Launch neither game until both adapters are up.
        self.send_control(b"AO2A" + digest)
        limit = time.monotonic() + 85
        while time.monotonic() < limit and not self.closed:
            console.check()
            try:
                if self.recv_control(.15) != b"AO2A" + digest:
                    raise ConnectionError
                return
            except TimeoutError:
                continue
        raise TimeoutError

    @property
    def closed(self):
        return self.stop.is_set() or self.transport.closed

    def check_frame(self, packet, role):
        return (8 <= len(packet) <= 4102 and packet.startswith(b"AO2W")
                and packet[4] == role and self.valid(packet[5], packet[6:]))

    def _from_driver(self):
        try:
            while not self.closed:
                packet = self.device.recv(.12)
                if packet and self.check_frame(packet, self.role):
                    self.transport.send(packet)
        except (OSError, ValueError):
            self.stop.set()

    def _to_game(self):
        try:
            while not self.closed:
                try:
                    data = self.sock.recv(4103)
                except (TimeoutError, ConnectionResetError):
                    continue
                if self.check_frame(data, 3-self.role):
                    self.deliver(data[5:])
        except (OSError, ValueError):
            self.stop.set()

    def receive(self, data):
        if self.device and not self.closed and self.check_frame(data, 3-self.role):
            try:
                self.device.send(data)
            except OSError:
                self.stop.set()

    def send(self, packet):
        if not packet or not self.valid(packet[0], packet[1:]) or self.closed:
            return False
        frame = b"AO2W" + bytes([self.role]) + packet
        try:
            return self.sock.send(frame) == len(frame)
        except (TimeoutError, ConnectionResetError, BlockingIOError):
            return False

    def close(self):
        self.stop.set()
        for worker in (self.reader, self.writer):
            if worker and worker.ident is not None:
                worker.join(.38)
        if self.sock:
            self.sock.close()
        if self.device:
            self.device.close()
