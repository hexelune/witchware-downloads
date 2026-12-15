"""Binary WebRTC transport for Orbitals. Uses the official libdatachannel 0.25.0 x64 DLL.

The caller exchanges the SDP over a trusted channel, then calls wait_open().
Stream 0 carries unordered UDP packets without retransmission. Stream 1 is
ordered and reliable. Both streams are negotiated explicitly by both ends.
"""
import atexit
import ctypes as C
import hashlib
import math
from pathlib import Path
import queue
import threading
import time


_DLL = Path(__file__).resolve().parent / "rtc/bin/datachannel.dll"
_SHA256 = "2c80edaf1900e09d62a8cc71c5495f91c2a2b4606565a49b4c0c248ddf5bf2bc"
_MAX = 36 + 4096 + 32  # native_lan header, guest payload and MAC
_i, _b, _p, _s = C.c_int, C.c_bool, C.c_void_p, C.c_char_p


# ABI from include/rtc/rtc.h in the pinned Windows package, with MSVC alignment.
class _Config(C.Structure):
    _fields_ = [
        ("iceServers", C.POINTER(_s)), ("iceServersCount", _i),
        ("proxyServer", _s), ("bindAddress", _s), ("certificateType", _i),
        ("certificatePemFile", _s), ("keyPemFile", _s), ("keyPemPass", _s),
        ("iceTransportPolicy", _i), ("enableIceTcp", _b), ("enableIceUdpMux", _b),
        ("disableAutoNegotiation", _b), ("forceMediaTransport", _b),
        ("portRangeBegin", C.c_uint16), ("portRangeEnd", C.c_uint16),
        ("mtu", _i), ("maxMessageSize", _i), ("disableFingerprintVerification", _b),
    ]


class _Reliability(C.Structure):
    _fields_ = [("unordered", _b), ("unreliable", _b), ("maxPacketLifeTime", C.c_uint),
                ("maxRetransmits", C.c_uint)]


class _Channel(C.Structure):
    _fields_ = [("reliability", _Reliability), ("protocol", _s), ("negotiated", _b),
                ("manualStream", _b), ("stream", C.c_uint16)]


_State = C.CFUNCTYPE(None, _i, _i, _p)
_Closed = C.CFUNCTYPE(None, _i, _p)
_Message = C.CFUNCTYPE(None, _i, _p, _i, _p)
_lib = None
_lifetime = threading.Lock()
_owners = {}


def _check(code):
    if code < 0:
        raise ConnectionError(f"Ошибка WebRTC ({code}). Проверьте конфигурацию и код подключения.")
    return code


def _load():
    if tuple(map(C.sizeof, (_Config, _Reliability, _Channel))) != (88, 12, 32):
        raise OSError("Для WebRTC необходим 64-разрядный Python под Windows.")
    if hashlib.sha256(_DLL.read_bytes()).hexdigest() != _SHA256:
        raise OSError("Контрольная сумма datachannel.dll отличается от версии 0.25.0 x64.")
    dll = C.CDLL(str(_DLL))
    for name, result, *args in (
        ("rtcInitLogger", None, _i, _p),
        ("rtcSetThreadPoolSize", _i, C.c_uint),
        ("rtcCreatePeerConnection", _i, C.POINTER(_Config)),
        ("rtcDeletePeerConnection", _i, _i),
        ("rtcSetGatheringStateChangeCallback", _i, _i, _State),
        ("rtcSetStateChangeCallback", _i, _i, _State),
        ("rtcSetRemoteDescription", _i, _i, _s, _s),
        ("rtcSetLocalDescription", _i, _i, _s),
        ("rtcGetLocalDescription", _i, _i, _p, _i),
        ("rtcGetSelectedCandidatePair", _i, _i, _p, _i, _p, _i),
        ("rtcCreateDataChannelEx", _i, _i, _s, C.POINTER(_Channel)),
        ("rtcDeleteDataChannel", _i, _i),
        ("rtcSetMessageCallback", _i, _i, _Message),
        ("rtcSetOpenCallback", _i, _i, _Closed),
        ("rtcSetClosedCallback", _i, _i, _Closed),
        ("rtcGetBufferedAmount", _i, _i),
        ("rtcIsOpen", _b, _i),
        ("rtcSendMessage", _i, _i, _s, _i),
        ("rtcCleanup", None),
    ):
        function = getattr(dll, name)
        function.restype, function.argtypes = result, args
    dll.rtcInitLogger(0, None)
    _check(dll.rtcSetThreadPoolSize(2))
    return dll


# The DLL calls from its own threads. Keep these functions alive at module scope.
# Never hold an application lock, call the DLL or invoke user code from a callback.
@_State
def _gathering(pc, state, _):
    peer = _owners.get(pc)
    if peer and state == 2:
        peer._gathered.set()


@_Closed
def _closed(handle, _):
    peer = _owners.get(handle)
    if peer:
        peer._stop.set()
        peer._opening.set()


@_Closed
def _opened(handle, _):
    peer = _owners.get(handle)
    if peer:
        peer._opening.set()


@_State
def _state(pc, state, _):
    peer = _owners.get(pc)
    # libdatachannel 0.25 invokes remoteClose for RTC_DISCONNECTED as well
    # as RTC_FAILED. A traffic gap while still connected is handled upstream.
    if peer and state >= 3:
        peer._stop.set()
        peer._opening.set()


@_Message
def _message(channel, ptr, size, _):
    peer = _owners.get(channel)
    if not peer or peer._stop.is_set():
        return
    if not 0 <= size <= _MAX or (size and not ptr):
        peer._stop.set()
        return
    control = channel == peer._ctrl
    target = peer._commands if control else peer._incoming
    try:
        target.put_nowait(C.string_at(ptr, size) if size else b"")
    except queue.Full:
        if control:  # losing a command would desynchronize the two games
            peer._stop.set()
        else:
            peer.dropped += 1
            peer.incoming_overflow += 1


def _deadline(seconds):
    if not math.isfinite(seconds) or seconds < 0:
        raise ValueError("Укажите конечное неотрицательное время ожидания.")
    return time.monotonic() + seconds


def _ice_order(sdp):
    """Prefer direct UDP checks while keeping every TURN fallback and its ICE priority.

    Orbitals negotiates one application section. Some ICE agents start checks
    as soon as the first remote candidate is parsed. The engine is still the
    sole authority on reachability, nomination and any subsequent path change.
    """
    def rank(line):
        fields = line.split()
        if len(fields) < 8 or fields[6] != "typ":
            return (2, 0)
        try:
            priority = int(fields[3])
        except ValueError:
            return (2, 0)
        return (int(fields[7] == "relay"), -priority)

    lines = sdp.splitlines(keepends=True)
    slots = [i for i, line in enumerate(lines) if line.startswith("a=candidate:")]
    ordered = sorted((lines[i].rstrip("\r\n") for i in slots), key=rank)
    for i, candidate in zip(slots, ordered):
        lines[i] = candidate + lines[i][len(lines[i].rstrip("\r\n")):]
    return "".join(lines)


def _route(local, remote):
    # Do not log addresses, candidate strings, foundations or ICE credentials.
    types = []
    for candidate in (local, remote):
        fields = candidate.split()
        if len(fields) < 8 or fields[6] != b"typ":
            return "unknown"
        types.append(fields[7])
    if b"relay" in types:
        return "relay"
    return "direct" if all(t in (b"host", b"prflx", b"srflx") for t in types) else "unknown"


class Peer:
    def __init__(self, host: bool, servers: list[str], on_datagram, *, _loopback=False, bind_port=None):
        global _lib
        if not callable(on_datagram):
            raise TypeError("on_datagram должен принимать пакет bytes.")
        if any(not uri or "\0" in uri for uri in servers):
            raise ValueError("Проверьте адреса STUN и TURN.")
        addresses = (_s * len(servers))(*(uri.encode("utf-8") for uri in servers))
        config = _Config(iceServers=addresses, iceServersCount=len(servers),
                         disableAutoNegotiation=True, maxMessageSize=_MAX)
        if bind_port is not None:
            if not host or servers or not 1024 <= bind_port <= 65535:
                raise ValueError("Неверная конфигурация комнаты.")
            config.portRangeBegin = config.portRangeEnd = bind_port
        if _loopback:
            config.bindAddress = b"127.0.0.1"
        self._host = host
        self._guard = threading.Lock()
        self._stop = threading.Event()
        self._opening = threading.Event()
        self._gathered = threading.Event()
        self._commands = queue.Queue(64)
        self._incoming = queue.Queue(64)
        self._pc = self._data = self._ctrl = None
        self._worker = None
        self._phase = "new"
        self.dropped = self.incoming_overflow = 0
        try:
            with _lifetime:
                if _lib is None:
                    _lib = _load()
                self._pc = _check(_lib.rtcCreatePeerConnection(C.byref(config)))
                _owners[self._pc] = self
            _check(_lib.rtcSetGatheringStateChangeCallback(self._pc, _gathering))
            _check(_lib.rtcSetStateChangeCallback(self._pc, _state))
            self._data = self._channel(0, b"game", True)
            self._ctrl = self._channel(1, b"control", False)
            self._worker = threading.Thread(target=self._deliver, args=(on_datagram,),
                                            name="Orbitals-UDP", daemon=True)
            self._worker.start()
        except BaseException:
            self.close()
            raise

    def _channel(self, stream, label, datagram):
        opts = _Channel(reliability=_Reliability(datagram, datagram, 0, 0),
                        negotiated=True, manualStream=True, stream=stream)
        dc = _check(_lib.rtcCreateDataChannelEx(self._pc, label, C.byref(opts)))
        _owners[dc] = self
        try:
            _check(_lib.rtcSetOpenCallback(dc, _opened))
            _check(_lib.rtcSetClosedCallback(dc, _closed))
            _check(_lib.rtcSetMessageCallback(dc, _message))
            return dc
        except BaseException:
            _owners.pop(dc, None)
            _lib.rtcDeleteDataChannel(dc)
            raise

    def _deliver(self, callback):
        while not self._stop.is_set():
            try:
                packet = self._incoming.get(timeout=0.2)
            except queue.Empty:
                continue
            if packet is None or self._stop.is_set():
                break
            try:
                callback(packet)
            except Exception:
                self._stop.set()
                break

    def _active(self):
        if self._stop.is_set():
            raise ConnectionError("Соединение WebRTC закрыто.")

    def _remote(self, sdp, kind):
        if not sdp or len(sdp) > 65536 or "\0" in sdp:
            raise ValueError("Некорректное описание подключения.")
        _check(_lib.rtcSetRemoteDescription(self._pc, _ice_order(sdp).encode("utf-8"), kind))

    def _local(self, offer):
        with self._guard:
            self._active()
            if self._phase != "new":
                raise ValueError("Для повторного подключения создайте новый сеанс.")
            if offer is not None:
                self._remote(offer, b"offer")
            self._phase = "gathering"
            _check(_lib.rtcSetLocalDescription(self._pc, b"offer" if self._host else b"answer"))
        end = _deadline(25)
        while not self._gathered.wait(0.1):
            self._active()
            if time.monotonic() >= end:
                raise TimeoutError("Не удалось собрать адреса ICE за 25 секунд.")
        with self._guard:
            self._active()
            buf = C.create_string_buffer(65537)
            _check(_lib.rtcGetLocalDescription(self._pc, buf, len(buf)))
            sdp = buf.value.decode("utf-8")
            if "a=candidate:" not in sdp:
                raise ConnectionError("ICE не нашёл доступных сетевых адресов.")
            self._phase = "offered" if self._host else "paired"
            return sdp

    def offer(self) -> str:
        if not self._host:
            raise ValueError("Приглашение создаёт хост.")
        return self._local(None)

    def answer(self, offer: str) -> str:
        if self._host or not offer:
            raise ValueError("Для присоединения нужно приглашение хоста.")
        return self._local(offer)

    def accept(self, answer: str):
        with self._guard:
            self._active()
            if not self._host or self._phase != "offered":
                raise ValueError("Сначала создайте приглашение хоста.")
            self._remote(answer, b"answer")
            self._phase = "paired"

    @property
    def connected(self) -> bool:
        with self._guard:
            return (not self._stop.is_set() and _lib.rtcIsOpen(self._ctrl)
                    and _lib.rtcIsOpen(self._data))

    def route(self):
        local, remote = C.create_string_buffer(1024), C.create_string_buffer(1024)
        with self._guard:
            if self._stop.is_set() or self._pc is None:
                return "unknown"
            n = _lib.rtcGetSelectedCandidatePair(self._pc, local, len(local), remote, len(remote))
        return _route(local.value, remote.value) if n > 0 else "unknown"

    @property
    def closed(self):
        return self._stop.is_set()

    def wait_open(self, timeout=40):
        end = _deadline(timeout)
        while True:
            # A channel can open between the readiness check and wait().
            # Clear first, then verify both channels under the ordinary guard.
            self._opening.clear()
            if self.connected:
                return True
            if self._stop.is_set():
                raise ConnectionError("WebRTC не установил связь. Повторите обмен кодами, "
                                      "вставьте ответ в течение 25 секунд. Если не поможет, "
                                      "попробуйте TURN или режим LAN через VPN.")
            remaining = end - time.monotonic()
            if remaining <= 0:
                raise TimeoutError("Прямое соединение не установлено. Проверьте адреса STUN и TURN.")
            self._opening.wait(min(remaining, 0.025))

    @staticmethod
    def _validate(data):
        if not isinstance(data, bytes) or len(data) > _MAX:
            raise ValueError(f"Ожидается пакет bytes до {_MAX} байт.")

    def send(self, data: bytes) -> bool:
        """Return immediately. Drop datagrams when the local send queue is congested."""
        self._validate(data)
        with self._guard:
            if self._stop.is_set() or not _lib.rtcIsOpen(self._data):
                return False
            buffered = _lib.rtcGetBufferedAmount(self._data)
            if buffered < 0 or buffered + len(data) > 64 * 1024:
                self.dropped += 1
                return False
            if _lib.rtcSendMessage(self._data, data, len(data)) < 0:
                self.dropped += 1
                return False
            return True

    def send_control(self, data: bytes):
        self._validate(data)
        with self._guard:
            self._active()
            if not _lib.rtcIsOpen(self._ctrl):
                raise ConnectionError("Служебный канал WebRTC не открыт.")
            if _check(_lib.rtcGetBufferedAmount(self._ctrl)) > 64 * 1024:
                raise ConnectionError("Очередь служебного канала переполнена.")
            _check(_lib.rtcSendMessage(self._ctrl, data, len(data)))

    def recv_control(self, timeout: float) -> bytes:
        end = _deadline(timeout)
        while True:
            try:
                return self._commands.get(timeout=max(0, min(0.1, end - time.monotonic())))
            except queue.Empty:
                self._active()
                if time.monotonic() >= end:
                    raise TimeoutError("Истекло время ожидания команды от второго игрока.") from None

    def close(self):
        self._stop.set()
        self._opening.set()
        try:
            self._incoming.put_nowait(None)
        except queue.Full:
            pass
        with self._guard, _lifetime:
            if self._pc is None:
                return
            for dc in (self._data, self._ctrl):
                if dc is not None:
                    _owners.pop(dc, None)
                    _lib.rtcDeleteDataChannel(dc)
            _owners.pop(self._pc, None)
            _lib.rtcDeletePeerConnection(self._pc)
            self._pc = None
            if not _owners:
                _lib.rtcCleanup()
        if self._worker and self._worker.ident and self._worker is not threading.current_thread():
            self._worker.join(timeout=1)


@atexit.register
def _shutdown():
    for peer in set(_owners.values()):
        peer.close()


def _probe(host, pipe):
    inbox = queue.Queue()
    peer = Peer(host, [], inbox.put_nowait, _loopback=True)
    try:
        if host:
            pipe.send(peer.offer())
            if not pipe.poll(15):
                raise TimeoutError("Нет ответа второго процесса.")
            peer.accept(pipe.recv())
        else:
            if not pipe.poll(15):
                raise TimeoutError("Нет приглашения от первого процесса.")
            pipe.send(peer.answer(pipe.recv()))
        peer.wait_open(10)
        packet = bytes(range(256)) * 16 + bytes(range(68))
        if host:
            for n in range(10):
                peer.send_control(bytes([0, n, 0]))
            if peer.recv_control(5) != b"ready" or not peer.send(packet):
                raise RuntimeError("Ошибка отправки.")
            if inbox.get(timeout=5) != packet[::-1]:
                raise RuntimeError("Повреждение пакета.")
            peer.send_control(b"done")
            if not pipe.poll(5) or pipe.recv() != "ok":
                raise RuntimeError("Нет подтверждения второго процесса.")
        else:
            for n in range(10):
                if peer.recv_control(5) != bytes([0, n, 0]):
                    raise RuntimeError("Нарушен порядок команд.")
            peer.send_control(b"ready")
            if inbox.get(timeout=5) != packet or not peer.send(packet[::-1]):
                raise RuntimeError("Ошибка передачи пакета.")
            if peer.recv_control(5) != b"done":
                raise RuntimeError("Нет подтверждения пакета.")
            pipe.send("ok")
    finally:
        peer.close()
        pipe.close()


def _self_test():
    import multiprocessing
    ctx = multiprocessing.get_context("spawn")
    parent, child = ctx.Pipe()
    process = ctx.Process(target=_probe, args=(False, child))
    process.start()
    child.close()
    try:
        _probe(True, parent)
        process.join(12)
        if process.exitcode != 0:
            raise RuntimeError("Второй процесс не завершил проверку.")
    finally:
        if process.is_alive():
            process.terminate()
            process.join(2)
        process.close()
    print("WebRTC OK | 2 processes | loopback only | 4164 bytes each way | ordered control OK")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--self-test", action="store_true", required=True)
    parser.parse_args()
    _self_test()
