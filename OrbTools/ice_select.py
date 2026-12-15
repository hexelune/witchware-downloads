"""Choose one responsive IPv4 STUN service for the WebRTC room, without logging addresses."""
import binascii
import ipaddress
import queue
import secrets
import socket
import struct
import threading
import time


_SERVICES = (("stun.l.google.com", 19302), ("global.stun.twilio.com", 3478))
_COOKIE = 0x2112A442
_BUDGET = 2.5
_FALLBACK_DELAY = .25


def _binding_ok(data, transaction):
    """RFC 8489 Binding success. Never reuse the test socket's mapped address for ICE."""
    if len(data) < 20 or len(data) % 4:
        return False
    header = struct.unpack_from("!HHI12s", data)
    if header != (0x0101, len(data) - 20, _COOKIE, transaction):
        return False
    pos, mapped = 20, False
    while pos < len(data):
        kind, size = struct.unpack_from("!HH", data, pos)
        end = pos + 4 + size
        if end > len(data):
            return False
        if kind == 0x0020:  # XOR-MAPPED-ADDRESS for the IPv4 request
            if size != 8 or mapped:
                return False
            family, port, address = struct.unpack_from("!xBHI", data, pos + 4)
            ip = ipaddress.IPv4Address(address ^ _COOKIE)
            if family != 1 or port == (_COOKIE >> 16) or not ip.is_global or ip.is_multicast:
                return False
            mapped = True
        elif kind == 0x8028:  # FINGERPRINT, optional and always last
            if size != 4 or end != len(data):
                return False
            if struct.unpack_from("!I", data, pos + 4)[0] != (binascii.crc32(data[:pos]) ^ 0x5354554e):
                return False
        pos = (end + 3) & ~3
    return mapped


def _probe(host, port, deadline, stop):
    addresses = socket.getaddrinfo(host, port, socket.AF_INET, socket.SOCK_DGRAM, socket.IPPROTO_UDP)
    seen = set()
    for *_, (address, _) in addresses:
        if stop.is_set() or time.monotonic() >= deadline or len(seen) >= 2:
            break
        ip = ipaddress.IPv4Address(address)
        if not ip.is_global or ip.is_multicast or ip in seen:
            continue
        seen.add(ip)
        transaction = secrets.token_bytes(12)
        request = struct.pack("!HHI12s", 1, 0, _COOKIE, transaction)
        try:
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
                # Only this resolved endpoint can answer. No server redirects.
                sock.connect((address, port))
                for interval in (.5, 1.):
                    now = time.monotonic()
                    if stop.is_set() or now >= deadline:
                        return None
                    sock.send(request)
                    until = min(deadline, now + interval)
                    while not stop.is_set() and (left := until - time.monotonic()) > 0:
                        sock.settimeout(min(.1, left))
                        try:
                            response = sock.recv(2048)
                        except TimeoutError:
                            continue
                        if _binding_ok(response, transaction):
                            # Pin the tested server, avoiding a second DNS lookup in libjuice.
                            return f"stun:{address}:{port}"
        except OSError:
            continue
    return None


def select_stun(check=lambda: None):
    """Return one verified STUN URI or [] for host-only ICE. check() may raise to cancel."""
    check()
    end = time.monotonic() + _BUDGET
    replies = queue.Queue()
    stop = threading.Event()

    def run(service):
        try:
            result = _probe(*service, end, stop)
        except (OSError, ValueError):
            result = None
        replies.put(result)

    # Windows getaddrinfo may outlive the budget. A late resolver must neither
    # block process shutdown nor open a socket after cancellation.
    fallback = time.monotonic() + _FALLBACK_DELAY
    pending = started = 0
    try:
        while True:
            check()
            now = time.monotonic()
            if now >= end:
                return []
            if started < len(_SERVICES) and (not pending or now >= fallback):
                threading.Thread(target=run, args=(_SERVICES[started],), daemon=True).start()
                started += 1
                pending += 1
            if not pending:
                return []
            try:
                result = replies.get(timeout=min(.05, end - now))
            except queue.Empty:
                continue
            pending -= 1
            if result:
                check()
                return [result] if time.monotonic() < end else []
    finally:
        stop.set()
