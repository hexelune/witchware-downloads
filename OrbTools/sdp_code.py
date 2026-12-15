"""Reversible ORB2 offer/answer encoding for WitchWare. No lookup service.

The wire format only reduces text size. The caller validates SDP and confirms
the peer identity as usual. The checksum catches copy errors, not forgery.
"""
import base64
import ipaddress
import re
import struct
import zlib

_MAX_SDP = 24576
_MAX_CODE = 8192
_PREFIX = {"ORB1-H-": "ORB2-H-", "ORB1-J-": "ORB2-J-"}
_ERROR = "Код подключения повреждён. Скопируйте его целиком или создайте новую комнату."
# Versioned wire constants. Changing the template or dictionary requires a new prefix.
_SINGLE = (
    "v=0\r\no=rtc {0} 0 IN IP4 127.0.0.1\r\ns=-\r\nt=0 0\r\na=group:BUNDLE 0\r\n"
    "a=msid-semantic:WMS *\r\na=ice-options:ice2 trickle\r\na=fingerprint:sha-256 {1}\r\n"
    "m=application {5} UDP/DTLS/SCTP webrtc-datachannel\r\nc=IN IP4 {4}\r\n"
    "a=mid:0\r\na=sendrecv\r\na=sctp-port:5000\r\na=max-message-size:4164\r\n"
    "a=setup:{6}\r\na=ice-ufrag:{2}\r\na=ice-pwd:{3}\r\n"
    "a=candidate:1 1 UDP 2114977791 {4} {5} typ host\r\na=end-of-candidates\r\n"
)
_FIELDS = struct.Struct("!I32s4s22s4sH")
_DICT = _SINGLE.encode("ascii") + (
    b"a=setup:actpass\r\na=ice-ufrag:\r\na=ice-pwd:\r\na=setup:active\r\na=ice-ufrag:"
    b"\r\na=candidate:2 1 UDP 1677729535  typ srflx raddr 0.0.0.0 rport 0"
    b"\r\na=candidate:3 1 UDP  typ relay raddr \r\nc=IN IP6 \r\na=end-of-candidates\r\n"
)
_FP = b"a=fingerprint:sha-256 "
_UPPER = re.compile(rb"(?m)^a=fingerprint:sha-256 ((?:[0-9A-F]{2}:){31}[0-9A-F]{2})\r?$")


def _expand(data, prefix):
    session, digest, ufrag, pwd, addr, port = _FIELDS.unpack(data)
    if not port or not re.fullmatch(rb"[A-Za-z0-9+/]{26}", ufrag + pwd):
        raise ValueError(_ERROR)
    return _SINGLE.format(session, digest.hex(":").upper(), ufrag.decode("ascii"),
                          pwd.decode("ascii"), ipaddress.IPv4Address(addr), port,
                          "actpass" if prefix == "ORB1-H-" else "active").encode("ascii")


def _payload(raw, prefix):
    match = _UPPER.search(raw)
    if match:
        digest = bytes.fromhex(match[1].replace(b":", b"").decode("ascii"))
        # A layout guess is accepted only if it reproduces EVERY byte. Unknown
        # attributes, extra candidates, IPv6 and alternate layouts use DEFLATE.
        rows = raw.split(b"\r\n")
        try:
            fields = _FIELDS.pack(int(rows[1].split()[1]), digest, rows[15].split(b":")[1],
                                  rows[16].split(b":")[1], ipaddress.IPv4Address(
                                      rows[9].split()[2].decode("ascii")).packed,
                                  int(rows[8].split()[1]))
            if _expand(fields, prefix) == raw:
                return b"S" + fields
        except (ValueError, IndexError, struct.error):
            pass
    head = b"D"
    if match and raw.find(_FP) + len(_FP) == match.start(1):
        head = b"F" + digest
        raw = raw[:match.start(1)] + raw[match.end(1):]
    compressor = zlib.compressobj(9, wbits=-15, zdict=_DICT)
    return head + compressor.compress(raw) + compressor.flush()


def _restore(data, prefix):
    if data[:1] == b"S":
        return _expand(data[1:], prefix)
    if data[:1] not in (b"D", b"F"):
        raise ValueError(_ERROR)
    split = 33 if data[:1] == b"F" else 1
    decoder = zlib.decompressobj(wbits=-15, zdict=_DICT)
    raw = decoder.decompress(data[split:], _MAX_SDP + 1)
    if not decoder.eof or decoder.unused_data or decoder.unconsumed_tail:
        raise ValueError(_ERROR)
    if split == 33:
        at = raw.index(_FP) + len(_FP)
        raw = raw[:at] + data[1:33].hex(":").upper().encode("ascii") + raw[at:]
    return raw


def _checksum(tag, data):
    return struct.pack("!I", zlib.crc32(tag.encode("ascii") + data))


def _text(data):
    return base64.urlsafe_b64encode(data).decode("ascii").rstrip("=")


def encode(sdp: str, prefix: str) -> str:
    tag = _PREFIX.get(prefix)
    if (not tag or not isinstance(sdp, str) or not 1 <= len(sdp) <= _MAX_SDP
            or not sdp.isascii() or "\0" in sdp or not sdp.startswith("v=0")):
        raise ValueError(_ERROR)
    data = _payload(sdp.encode("ascii"), prefix)
    code = tag + _text(data + _checksum(tag, data))
    if len(code) > _MAX_CODE:
        raise ValueError("Слишком много сетевых адресов. Отключите лишние VPN.")
    return code


def decode(code: str, prefix: str) -> str:
    tag = _PREFIX.get(prefix)
    if (not tag or not isinstance(code, str) or not len(tag) < len(code) <= _MAX_CODE
            or not code.startswith(tag)):
        raise ValueError(_ERROR)
    try:
        token = code[len(tag):]
        packet = base64.b64decode(token + "=" * (-len(token) % 4), altchars=b"-_", validate=True)
        data = packet[:-4]
        if len(data) < 2 or _text(packet) != token or packet[-4:] != _checksum(tag, data):
            raise ValueError(_ERROR)
        raw = _restore(data, prefix)
        if len(raw) > _MAX_SDP or b"\0" in raw or not raw.startswith(b"v=0"):
            raise ValueError(_ERROR)
        return raw.decode("ascii")
    except (ValueError, struct.error, zlib.error):
        raise ValueError(_ERROR) from None
