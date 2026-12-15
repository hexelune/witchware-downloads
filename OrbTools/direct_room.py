"""One-use invitation for a reachable IPv4 host. No public rendezvous service.
The initial SDP exchange uses TLS 1.3 with a random PSK. WebRTC then owns
the UDP path and still verifies the certificate and the six-digit check.
"""
import base64
import ipaddress
import re
import secrets
import socket
import ssl
import struct
import time
import zlib

PORT = 47017
TTL = 180
IDENTITY = "WitchWare-IP1"
MAX_SDP = 24576
_BAD_CODE = "Проверьте код IP1- из окна ведущего и скопируйте его целиком."


def _ip(text, test=False):
    try:
        addr = ipaddress.IPv4Address(text)
        if ((test and addr.is_loopback) or
                (not test and addr.is_global and not addr.is_multicast and not addr.is_reserved)):
            return str(addr)
    except ValueError:
        pass
    raise ValueError("Для «По IP» нужен публичный IPv4 ведущего. За NAT выберите «Комната».")


def invite(host, key):
    body = socket.inet_aton(host) + key
    return "IP1-" + base64.urlsafe_b64encode(body + struct.pack("!I", zlib.crc32(body))).decode("ascii")


def parse(code, test=False):
    if not re.fullmatch(r"IP1-[a-zA-Z0-9_-]{32}", code):
        raise ValueError(_BAD_CODE)
    raw = base64.urlsafe_b64decode(code[4:])
    if raw[-4:] != struct.pack("!I", zlib.crc32(raw[:-4])):
        raise ValueError(_BAD_CODE)
    return _ip(raw[:4], test), raw[4:20]


def _context(host, key):
    if not getattr(ssl, "HAS_PSK", False):
        raise ValueError("Нужен комплект Python из лаунчера. Проверьте файлы через «Сервис».")
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER if host else ssl.PROTOCOL_TLS_CLIENT)
    ctx.minimum_version = ctx.maximum_version = ssl.TLSVersion.TLSv1_3
    if host:
        ctx.num_tickets = 0
        ctx.set_psk_server_callback(lambda identity: key if identity == IDENTITY else b"")
    else:
        # This connection is PSK-only. Reject certificate negotiation below.
        ctx.check_hostname = False
        ctx.verify_mode = ssl.CERT_NONE
        ctx.set_psk_client_callback(lambda hint: (IDENTITY, key))
    return ctx


def _check(sock):
    if not sock.session_reused or sock.getpeercert(binary_form=True) is not None:
        raise ssl.SSLError("Expected TLS 1.3 PSK")


def _exact(sock, count, ui):
    end = time.monotonic()+8
    data = bytearray()
    while len(data) < count:
        ui.check()
        if time.monotonic() >= end:
            raise TimeoutError()
        try:
            part = sock.recv(count-len(data))
        except socket.timeout:
            continue
        if not part:
            raise ConnectionError()
        data.extend(part)
    return bytes(data)


def _read(sock, ui):
    count, = struct.unpack("!H", _exact(sock, 2, ui))
    if not 1 <= count <= MAX_SDP:
        raise ValueError("Обмен данными комнаты не удался.")
    return _exact(sock, count, ui).decode("ascii")


def _send(sock, sdp):
    payload = sdp.encode("ascii")
    if len(payload) > MAX_SDP:
        raise ValueError("Слишком много адресов. Отключите лишние сетевые адаптеры.")
    sock.sendall(struct.pack("!H", len(payload))+payload)


def _endpoint(sdp, address, port=None):
    """Use one IPv4 endpoint, never forward unrelated adapter addresses or relay hints."""
    lines = sdp.splitlines()
    candidates = [s.split() for s in lines if s.startswith("a=candidate:")]
    ports = [int(c[5]) for c in candidates if len(c)>=8 and c[1]=="1" and c[2].lower()=="udp"
             and c[6:8]==["typ","host"] and c[5].isdigit() and 1024<=int(c[5])<=65535
             and ":" not in c[4]]
    if not ports or (port is not None and port not in ports):
        raise ValueError("Не удалось открыть UDP 47017. Закройте другую комнату или выберите «Интернет».")
    port = port or ports[0]
    result = []
    for line in lines:
        if line.startswith(("a=candidate:", "a=end-of-candidates", "a=remote-candidates:")):
            continue
        if line.startswith("c="):
            line = "c=IN IP4 " + address
        elif line.startswith("m=application "):
            line = "m=application " + str(port) + " UDP/DTLS/SCTP webrtc-datachannel"
        result.append(line)
    result.extend([f"a=candidate:1 1 UDP 2114977791 {address} {port} typ host", "a=end-of-candidates"])
    return "\r\n".join(result)+"\r\n"


def _host(peer, ui, validate, test):
    host = _ip(ui.ask("@publicip").strip(), test)
    key = secrets.token_bytes(16)
    ctx = _context(True, key)
    offer = _endpoint(peer.offer(), host, PORT)
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
        if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            listener.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        try:
            listener.bind(("127.0.0.1" if test else "0.0.0.0", PORT))
            listener.listen(2)
        except OSError:
            raise ValueError("TCP 47017 занят или недоступен. Закройте другую комнату или выберите «Интернет».") from None
        listener.settimeout(.25)
        print("@copy "+invite(host, key), flush=True)
        print("Приглашение действует 3 минуты. Обратный код не нужен.", flush=True)
        end = time.monotonic()+TTL
        while time.monotonic() < end:
            ui.check()
            try:
                raw, addr = listener.accept()
            except socket.timeout:
                continue
            with raw:
                committed = False
                try:
                    remote = _ip(addr[0], test)
                    raw.settimeout(min(3., max(.1, end-time.monotonic())))
                    secure = ctx.wrap_socket(raw, server_side=True)
                    with secure:
                        _check(secure)
                        if time.monotonic()>=end:
                            break
                        secure.settimeout(.5)
                        _send(secure, offer)
                        reply = _read(secure, ui)
                        sdp = _endpoint(validate(reply), remote)
                        committed = True
                        peer.accept(sdp)
                        secure.sendall(b"OK")
                        return
                except (OSError, ValueError):
                    if committed:
                        raise ConnectionError("Ответ прервался. Создайте новое приглашение.") from None
                    # An unauthenticated connection must not consume the invitation.
                    continue
    raise TimeoutError("Приглашение истекло. Проверьте доступность TCP 47017 у ведущего или выберите LAN / VPN.")


def _guest(peer, ui, validate, test):
    host, key = parse(ui.ask("@directinvite").strip(), test)
    ctx = _context(False, key)
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as raw:
            raw.settimeout(6)
            raw.connect((host, PORT))
            ui.check()
            with ctx.wrap_socket(raw) as secure:
                _check(secure)
                secure.settimeout(.5)
                offer = _endpoint(validate(_read(secure, ui)), host, PORT)
                # The host substitutes the peer's observed TCP IPv4. An ICE
                # peer-reflexive check can discover the guest's actual UDP port.
                reply = _endpoint(peer.answer(offer), "127.0.0.1")
                _send(secure, reply)
                if _exact(secure, 2, ui)!=b"OK":
                    raise ConnectionError()
    except OSError:
        raise ConnectionError("Комната недоступна. Проверьте срок кода и TCP 47017 у ведущего. "
                              "Без публичного IPv4 выберите «Комната».") from None


def exchange(peer, ui, host, validate, *, test=False):
    if host:
        _host(peer, ui, validate, test)
    else:
        _guest(peer, ui, validate, test)
