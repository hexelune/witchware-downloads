"""Opt-in WitchWare rooms. The caller still performs its six-digit check.

Only the host's ephemeral public key, its home-relay index and a single-room
capability travel in the invite. No arbitrary URL, hostname, or IP is accepted.
Iroh authenticates and encrypts QUIC, including paths via the public relays.
"""
import asyncio
import base64
import contextlib
import ctypes
import functools
import hashlib
import hmac
import io
import os
from pathlib import Path
import queue
import secrets
import stat
import struct
import sys
import tempfile
import threading
import time
import types
import zipfile


_WHEEL = "iroh-1.2.0-py3-none-win_amd64.whl"
_SHA256 = "1eedafeb906f57d4252b69379673b039894e28a35bbb9b54ddfdcae83411cfa5"
_REDIST = Path(__file__).absolute().parent / "redist"
_LOAD_LOCK = threading.Lock()
# The stable wire indices must not depend on relay_map() iteration order.
_RELAYS = tuple("https://" + region + "-1.relay.n0.iroh.link./"
                for region in ("aps1", "euc1", "use1", "usw1"))
_ALPN = b"witchware-room/1"
_INFO_BYTES = 10  # Three game components, ORB protocol and six-byte build ID.
_PREFIX = "WWQ1-"
_MAX = 4164
_CHUNK = 1000
_HEADER = struct.Struct("!IHB")
_LENGTH = struct.Struct("!H")
_WAIT_FOR_GUEST = 180
_WAIT_FOR_HOST = 40
_CLOSED = "Соединение с напарником закрыто."


@contextlib.contextmanager
def _locked(path, directory=False):
    """Pin each containing directory against rename, and the DLL against writes."""
    import msvcrt
    from ctypes import wintypes as w
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create = kernel.CreateFileW
    create.argtypes = (w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE)
    create.restype = w.HANDLE
    close = kernel.CloseHandle
    close.argtypes = (w.HANDLE,)
    close.restype = w.BOOL
    # OPEN_EXISTING, OPEN_REPARSE_POINT, BACKUP_SEMANTICS for directories.
    handle = create(str(path), 0x80 if directory else 0x80000000,
                    3 if directory else 1, None, 3,
                    0x00200000 | (0x02000000 if directory else 0), None)
    if handle == w.HANDLE(-1).value:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        info = path.lstat()
        if info.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise OSError("Reparse point")
        if directory:
            if not stat.S_ISDIR(info.st_mode):
                raise OSError("Directory required")
            yield
        else:
            if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1:
                raise OSError("Single-link regular file required")
            fd = msvcrt.open_osfhandle(handle, os.O_RDONLY | os.O_BINARY)
            handle = None
            with os.fdopen(fd, "rb") as stream:
                yield stream
    finally:
        if handle is not None:
            close(handle)


@functools.lru_cache(maxsize=1)
def _load():
    """Only import signed-off wheel bytes. Never import from a writable cache."""
    with contextlib.ExitStack() as locks:
        if _REDIST.drive.startswith("\\\\"):
            raise OSError("Local directory required")
        for folder in reversed(_REDIST.parents[:-1]):
            locks.enter_context(_locked(folder, True))
        locks.enter_context(_locked(_REDIST, True))
        with _locked(_REDIST / _WHEEL) as binary:
            data = binary.read(6048862 + 1)
        if hashlib.sha256(data).hexdigest() != _SHA256:
            raise OSError("Unexpected wheel")
        with zipfile.ZipFile(io.BytesIO(data)) as wheel:
            source = wheel.read("iroh/iroh_ffi.py")
            native = wheel.read("iroh/iroh_ffi.dll")
        cache = _REDIST / ("iroh-" + _SHA256[:16])
        cache.mkdir(exist_ok=True)
        locks.enter_context(_locked(cache, True))
        dll = cache / "iroh_ffi.dll"
        if not dll.exists():
            tmp = tempfile.NamedTemporaryFile(dir=cache, delete=False)
            try:
                with tmp:
                    tmp.write(native)
                # On Windows rename never replaces an existing file.
                with contextlib.suppress(FileExistsError):
                    os.rename(tmp.name, dll)
            finally:
                Path(tmp.name).unlink(missing_ok=True)
        with _locked(dll) as stream:
            if stream.read(len(native) + 1) != native:
                raise OSError("Unexpected DLL")
            # Preload by absolute path with system-only dependency lookup.
            name = "_witchware_iroh_ffi"
            mod = types.ModuleType(name)
            mod.__file__ = str(cache / "iroh_ffi.py")
            mod._native = ctypes.WinDLL(str(dll), winmode=0x800)
            sys.modules[name] = mod
            try:
                exec(compile(source, mod.__file__, "exec"), mod.__dict__)
            except BaseException:
                sys.modules.pop(name, None)
                raise
            return mod


def _relay_id(uri):
    # Some URL serializers omit the absolute DNS dot or the trailing slash.
    # No hostnames, ports or paths outside this fixed list are ever accepted.
    for index, canonical in enumerate(_RELAYS):
        stem = canonical[:-2]
        if uri in (canonical, stem + ".", stem + "/", stem):
            return index
    raise ValueError("Неизвестный адрес ретранслятора.")


async def _home_relay(ep):
    # online() and addr() are independent snapshots during a network change.
    for attempt in range(21):
        current = ep.addr().relay_url()
        if current:
            return _RELAYS[_relay_id(current)]
        if attempt != 20:
            await asyncio.sleep(.1)
    raise ConnectionError("Адрес ретранслятора пока не назначен.")


def _encode(node, relay, secret, port=None):
    if port is None:
        location = bytes([_relay_id(relay)])
    else:
        location = b"\xff" + _LENGTH.pack(port)
    body = node + secret + location
    check = hashlib.blake2s(body, digest_size=3).digest()
    return _PREFIX + base64.urlsafe_b64encode(body + check).rstrip(b"=").decode("ascii")


def _decode(code, loopback=False):
    try:
        if not code.startswith(_PREFIX) or len(code) != (77 if loopback else 75):
            raise ValueError
        raw = base64.b64decode(code[len(_PREFIX):] + ("" if loopback else "=="),
                               altchars=b"-_", validate=True)
        if len(raw) != (54 if loopback else 52):
            raise ValueError
        node, secret = raw[:32], raw[32:48]
        if loopback:
            relay, port = None, _LENGTH.unpack(raw[49:51])[0]
            if not port:
                raise ValueError
        else:
            relay, port = _RELAYS[raw[48]], None
        # Reject any edits, noncanonical base64 and test invites on the live path.
        if _encode(node, relay, secret, port) != code:
            raise ValueError
        return node, relay, secret, port
    except (ValueError, IndexError):
        raise ValueError("Код комнаты повреждён. Скопируйте приглашение целиком.") from None


def _frames(data, seq):
    if len(data) <= _CHUNK:
        yield b"\0" + data
    else:
        for index, start in enumerate(range(0, len(data), _CHUNK)):
            yield b"\1" + _HEADER.pack(seq, len(data), index) + data[start:start+_CHUNK]


class _Fragments:
    """Bound the lifetime and memory of reordered, missing or invalid packets."""

    def __init__(self):
        self.parts = {}

    def add(self, data):
        if data[:1] == b"\0" and len(data) <= _CHUNK + 1:
            return data[1:]
        if data[:1] != b"\1" or len(data) <= 1 + _HEADER.size:
            return None
        key, size, index = _HEADER.unpack_from(data, 1)
        part = data[1 + _HEADER.size:]
        if not _CHUNK < size <= _MAX or len(part) != min(_CHUNK, size - index * _CHUNK):
            return None
        now = time.monotonic()
        while self.parts:
            first = next(iter(self.parts))
            if self.parts[first][0] > now:
                break
            self.parts.pop(first)
        if key not in self.parts:
            if len(self.parts) >= 64:
                self.parts.pop(next(iter(self.parts)))
            self.parts[key] = (now + 1.0, size, {})
        _, target, pieces = self.parts[key]
        if size == target:
            pieces.setdefault(index, part)
            count = (size + _CHUNK - 1) // _CHUNK
            if len(pieces) == count:
                del self.parts[key]
                return b"".join(pieces[i] for i in range(count))
        return None


class Peer:
    """Adapter for internet.Tunnel. No networking occurs until exchange()."""

    def __init__(self, host, on_datagram, *, _loopback=False, virtual=False):
        self.host = host
        self._loopback = _loopback
        self._prefix = "WWL1-" if virtual else _PREFIX
        self._protocol = b"witchware-game-lan/1" if virtual else _ALPN
        self._fast = b"witchware-game-lan/2" if virtual else b"witchware-room/2"
        self._ack = b"witchware-game-lan/3" if virtual else b"witchware-room/3"
        self._resume = b"witchware-game-lan/4" if virtual else b"witchware-room/4"
        self.resilient = False
        self._issued = self._consumed = 0
        self._pending = {}
        self._pinned = self._deadline = None
        self._attempt = 0
        self.peer_info = None
        self._receive = on_datagram
        self._stopped = threading.Event()
        self._opened = threading.Event()
        self._guard = threading.Lock()
        self._worker = self._task = self._conn = None
        self._out = queue.Queue(32)
        self._commands = queue.Queue(32)
        self._invite = queue.Queue(1)
        self._seq = self.incoming_overflow = self.dropped = 0
        self._error = _CLOSED

    def exchange(self, console, *, hello=None, info=None):
        if self._worker or self.closed:
            raise ConnectionError("Создайте новую комнату.")
        console.check()
        # The proof is always exactly 32 bytes. Coalesce only our first
        # framed, public protocol greeting. Older readers consume the same
        # bytes in the same order, independent of QUIC packet boundaries.
        self._hello = b""
        if hello is not None:
            self._validate(hello)
            self._hello = _LENGTH.pack(len(hello)) + hello
        if info is not None and (not isinstance(info, bytes) or len(info) != _INFO_BYTES
                                 or hello is None or not 32 < len(hello) <= 128):
            raise ValueError("Некорректная версия игры для комнаты.")
        self._info = info
        self._protocols = [self._resume, self._ack, self._fast, self._protocol] if info is not None else [self._protocol]
        remote = None
        if not self.host:
            code = console.ask("@iroh-invite").strip()
            if not code.startswith(self._prefix):
                raise ValueError("Выберите один режим на обоих ПК и вставьте новое приглашение.")
            remote = _decode(_PREFIX + code[len(self._prefix):], self._loopback)
        try:
            with _LOAD_LOCK:
                self._api = _load()
        except Exception:
            raise ConnectionError("Не удалось проверить компонент iroh. Восстановите файлы лаунчера.") from None
        self._worker = threading.Thread(target=self._run, args=(remote,), name="WitchWare QUIC", daemon=True)
        self._worker.start()
        try:
            while not self.connected:
                console.check()
                if self.closed:
                    raise ConnectionError(self._error)
                try:
                    code = self._invite.get_nowait()
                except queue.Empty:
                    pass
                else:
                    print("@copy " + code + "\n", end="", flush=True)
                    del code
                self._opened.wait(.05)
        except BaseException:
            self.close()
            raise

    def _run(self, remote):
        try:
            asyncio.run(self._session(remote))
        except (Exception, asyncio.CancelledError):
            # The native exceptions can contain network attributes.
            pass
        finally:
            self._stopped.set()
            self._opened.set()

    def _relay_mode(self, excluded):
        api = self._api
        mode = api.RelayMode.default_mode()
        table = mode.relay_map()
        urls = table.urls()
        indices = [_relay_id(url) for url in urls]
        if sorted(indices) != list(range(len(_RELAYS))):
            raise ValueError
        if excluded is None:
            return mode
        # Preserve the SDK's QUIC settings. Never modify the shared default map.
        alternate = api.RelayMap.empty()
        for index, url in zip(indices, urls):
            if index != excluded:
                config = table.get(url)
                if config is None or _relay_id(config.url) != index:
                    raise ValueError
                alternate.insert(config)
        return api.RelayMode.custom(alternate)

    async def _endpoint(self):
        api = self._api
        self._wake = asyncio.Event()
        self._invite_relay = None
        deadline = asyncio.get_running_loop().time() + 40
        # A previous failed room may have picked a relay unreachable by
        # the guest. Apply this one-shot hint only before issuing a new code.
        avoid = os.environ.get("WITCHWARE_AVOID_RELAY", "")
        excluded = (int(avoid) if self.host and not self._loopback and
                    avoid in ("0", "1", "2", "3") else None)
        for attempt in range(2):
            if self.closed:
                raise asyncio.CancelledError
            if attempt or excluded is not None:
                self._progress("@room-relay")
            self._error = "Не удалось открыть сетевой канал iroh. Проверьте подключение."
            builder = api.EndpointBuilder()
            builder.apply_minimal()  # Crypto only. No address discovery service or publishing.
            if self._loopback:
                builder.relay_mode(api.RelayMode.disabled())
                builder.bind_addr("127.0.0.1:0")
                builder.bind_addr("[::1]:0")
            else:
                builder.relay_mode(self._relay_mode(excluded))
            builder.alpns(self._protocols if self.host else [])
            ep = None
            ready = False
            try:
                async with asyncio.timeout_at(deadline):
                    async with asyncio.timeout(10):
                        ep = await builder.bind()
                    if not self._loopback:
                        self._error = ("Не удалось подключиться к узлам iroh. Проверьте "
                                       "интернет или выберите другой способ подключения.")
                        async with asyncio.timeout(18):
                            await ep.online()
                        if self.host:
                            self._error = "Узел iroh ответил, но адрес комнаты недоступен. Создайте комнату заново."
                            relay = await _home_relay(ep)
                            if _relay_id(relay) == excluded:
                                raise ConnectionError
                            self._invite_relay = relay
                if self.closed:
                    raise asyncio.CancelledError
                ready = True
                return ep
            except (OSError, api.IrohError):
                if attempt or self._loopback:
                    raise
                # Only a host may change its home relay, and only before sharing
                # the invite. If no candidate was known, retry the full map.
                if excluded is not None:
                    # Restore the complete map if the alternate path is offline.
                    excluded = None
                elif ep is not None and self.host:
                    with contextlib.suppress(OSError, api.IrohError):
                        candidate = ep.addr().relay_url()
                        if candidate:
                            excluded = _relay_id(candidate)
            finally:
                if ep is not None and not ready:
                    with contextlib.suppress(Exception):
                        await asyncio.wait_for(ep.close(), 2)

    async def _session(self, remote):
        self._task = asyncio.current_task()
        if self.closed:
            return
        ep = await self._endpoint()
        try:
            if self.host:
                self._conn, tx, rx = await asyncio.wait_for(self._listen(ep), _WAIT_FOR_GUEST)
            else:
                self._error = "Не удалось войти в комнату. Проверьте приглашение ведущего."
                self._conn, tx, rx = await asyncio.wait_for(self._join(ep, *remote), _WAIT_FOR_HOST)
            resilient = self._conn.alpn() == self._resume
            self.resilient = resilient
            if self.host:
                # The only eligible replacement is the pinned endpoint with
                # the original authenticated payload. Never issue another invite.
                ep.set_alpns([self._resume] if resilient else [])
            self._error = _CLOSED
            self._opened.set()
            recoveries = []
            while not self.closed:
                conn = self._conn
                try:
                    await self._serve(tx, rx, resilient)
                    return
                except Exception as exc:
                    if not resilient or self.closed or not self._transport_fault(exc):
                        raise
                    if "WW-finish" in (conn.close_reason() or ""):
                        return
                now = time.monotonic()
                recoveries = [t for t in recoveries if now - t < 60.]
                if len(recoveries) >= 3:
                    self._error = "Связь с напарником часто прерывается. Поменяйтесь ролями и создайте новую комнату."
                    return
                recoveries.append(now)
                self._progress("@room-resume")
                with self._guard:
                    self._conn = None
                with contextlib.suppress(Exception):
                    conn.close(1, b"WW-retry")
                self._error = "Не удалось восстановить связь. Создайте новую комнату."
                async with asyncio.timeout(25.):
                    if self.host:
                        self._attempt = 0
                        self._deadline = now + 25.
                        new_conn, tx, rx = await self._admit(ep, *self._room)
                    else:
                        await asyncio.sleep(.2)
                        new_conn, tx, rx = await self._join(ep, *remote)
                with self._guard:
                    self._conn = new_conn
                self._error = _CLOSED
                self._progress("@room-restored")
        finally:
            self._stopped.set()
            self._opened.set()
            with self._guard:
                if self._conn is not None:
                    self._conn.close(0, b"WW-finish")
                    self._conn = None
            await asyncio.wait_for(ep.close(), 2)

    async def _serve(self, tx, rx, resilient):
        readers = (self._read_numbered(rx), self._write_numbered(tx)) if resilient else (
            self._read_control(rx), self._write_control(tx))
        tasks = [asyncio.create_task(coro) for coro in (*readers, self._read_data())]
        try:
            done, _ = await asyncio.wait(tasks, return_when=asyncio.FIRST_COMPLETED)
            # Do not mask an invalid control frame with a simultaneous disconnect.
            errors = [task.exception() for task in done if not task.cancelled() and task.exception()]
            for error in errors:
                if not self._transport_fault(error):
                    raise error
            if errors:
                raise errors[0]
        finally:
            for task in tasks:
                task.cancel()
            await asyncio.gather(*tasks, return_exceptions=True)

    # Only /4 uses this envelope. Sequence zero is a heartbeat or an ACK.
    # Replay bounded control messages (not game datagrams) in original order.
    # Delivery ACKs can never satisfy a game barrier or approve the six digits.
    _FRAME = struct.Struct("!IIH")

    async def _read_numbered(self, rx):
        while True:
            async with asyncio.timeout(5.):
                seq, ack, size = self._FRAME.unpack(await rx.read_exact(self._FRAME.size))
                if size > _MAX or (not seq and size) or ack > self._issued:
                    raise ValueError
                data = await rx.read_exact(size) if size else b""
            for index in tuple(self._pending):
                if index <= ack:
                    del self._pending[index]
            if seq:
                if seq > self._consumed + 1:
                    raise ConnectionError("Пропущено служебное сообщение.")
                if seq == self._consumed + 1:
                    self._commands.put_nowait(data)
                    self._consumed = seq
                self._wake.set()

    async def _write_numbered(self, tx):
        sent = 0
        while True:
            self._wake.clear()
            while not self._out.empty():
                if len(self._pending) >= 32:
                    raise ValueError
                self._issued += 1
                self._pending[self._issued] = self._out.get_nowait()
            frames = [(i, data) for i, data in self._pending.items() if i > sent]
            async with asyncio.timeout(5.):
                for seq, data in frames or [(0, b"")]:
                    await tx.write_all(self._FRAME.pack(seq, self._consumed, len(data)) + data)
                    sent = max(sent, seq)
            try:
                await asyncio.wait_for(self._wake.wait(), 1.)
            except TimeoutError:
                # Retry unacknowledged frames even if the reverse path is live.
                sent = 0

    async def _listen(self, ep):
        node = ep.id().to_bytes()
        secret = secrets.token_bytes(16)
        port = None
        if self._loopback:
            addr = next(a for a in ep.bound_sockets() if a.startswith("127.0.0.1:"))
            port = int(addr.rsplit(":", 1)[1])
        self._error = "Узел ответил, но адрес комнаты ещё не готов. Создайте комнату заново."
        relay = self._invite_relay
        code = _encode(node, relay, secret, port)
        if relay is not None:
            self._progress("@room-node " + str(_relay_id(relay)))
        self._invite.put_nowait(self._prefix + code[len(_PREFIX):])
        self._error = "Срок ожидания напарника истёк. Создайте новую комнату."
        self._room = (node, secret)
        return await self._admit(ep, node, secret)

    async def _admit(self, ep, node, secret):
        while not self.closed:
            remaining = None if self._deadline is None else self._deadline - time.monotonic()
            if remaining is not None and remaining <= 0:
                raise TimeoutError
            request = await asyncio.wait_for(ep.accept_next(), remaining)
            if request is None:
                break
            try:
                limit = 30 if self._info else 10
                if self._deadline is not None:
                    limit = min(limit, self._deadline - time.monotonic())
                return await asyncio.wait_for(self._accept(request, node, secret), limit)
            except Exception:
                # Invalid attempts never consume the invite. Once a valid guest
                # is pinned, only that same authenticated guest may retry.
                continue
        raise ConnectionError

    def _proof(self, secret, name, identity, fast):
        # The v2 proof covers the complete hello and the fixed-width version
        # fields, bound to this invitation, ALPN, role and both TLS identities.
        # Older endpoints keep their original proof and two control messages.
        payload = self._hello + self._info if fast else self._hello
        covered = name + identity + (payload if fast else b"")
        return hmac.digest(secret, covered, "sha256") + payload

    @staticmethod
    async def _verify(rx, secret, name, identity, fast):
        proof = await rx.read_exact(32)
        payload = b""
        if fast:
            header = await rx.read_exact(2)
            size, = _LENGTH.unpack(header)
            if not 32 < size <= 128:
                raise ValueError
            payload = header + await rx.read_exact(size + _INFO_BYTES)
        expected = hmac.digest(secret, name + identity + payload, "sha256")
        if not hmac.compare_digest(proof, expected):
            raise ValueError
        return payload

    def _greeting(self, payload):
        if payload:
            self.peer_info = payload[-_INFO_BYTES:]
            self._commands.put_nowait(payload[2:-_INFO_BYTES])

    @staticmethod
    def _progress(event):
        if os.environ.get("WITCHWARE_PAIR_UI") == "1":
            print(event + "\n", end="", flush=True)

    @staticmethod
    def _receipt(secret, identity, guest, host):
        # A transport receipt only. User approval still travels separately.
        return hmac.digest(secret, b"received/" + identity + guest + host, "sha256")

    async def _accept(self, request, node, secret):
        conn = None
        try:
            # One silent attempt must not consume the entire admission window.
            async with asyncio.timeout(6.):
                pending = await request.accept()
                conn = await pending.connect()
                protocol = conn.alpn()
                if protocol not in self._protocols:
                    raise ValueError
                fast = protocol != self._protocol
                identity = protocol + node + conn.remote_id().to_bytes()
                if self._pinned is not None and self._pinned[0] != identity:
                    raise ValueError
                stream = await conn.accept_bi()
                tx, rx = stream.send(), stream.recv()
                payload = await self._verify(rx, secret, b"join", identity, fast)
            if protocol in (self._resume, self._ack):
                # A local write is not evidence that the peer received our
                # answer. Reserve the invitation for the verified guest only.
                if self._pinned is None:
                    self._pinned = (identity, payload)
                    self._deadline = time.monotonic() + _WAIT_FOR_HOST
                    self._error = "Напарник не подтвердил получение ответа комнаты. Создайте новую комнату и поменяйтесь ролями."
                    self._progress("@room-contact")
                elif self._pinned != (identity, payload):
                    raise ValueError
                elif not self._opened.is_set():
                    self._progress("@room-retry")
                self._attempt += 1
                challenge = secrets.token_bytes(16)
                proof = self._proof(secret, b"host", identity + challenge, True)
                expected = self._receipt(secret, identity + challenge, payload, proof[32:])
                # Release the old attempt even if its stream has stopped
                # making progress. Never extend the original room lifetime.
                limit = (8., 12., 40.)[min(self._attempt - 1, 2)]
                async with asyncio.timeout(min(limit, self._deadline - time.monotonic())):
                    await tx.write_all(challenge + proof)
                    received = await rx.read_exact(32)
                if not hmac.compare_digest(received, expected):
                    raise ValueError
            else:
                await tx.write_all(self._proof(secret, b"host", identity, fast))
            if not self._opened.is_set():
                self._greeting(payload)
            return conn, tx, rx
        except BaseException:
            if conn is not None:
                with contextlib.suppress(Exception):
                    conn.close(1, b"WW-retry")
            raise

    def _transport_fault(self, exc):
        if isinstance(exc, (TimeoutError, ConnectionError)):
            return True
        if not isinstance(exc, self._api.IrohError):
            return False
        kind = self._api.IrohErrorKind
        return exc.kind() in (kind.CONNECT, kind.CONNECTION, kind.STREAM,
                              kind.CLOSED, kind.TIMEOUT, kind.RELAY, kind.DATAGRAM)

    async def _join(self, ep, node, relay, secret, port):
        api = self._api
        local = [f"127.0.0.1:{port}"] if self._loopback else []
        address = api.EndpointAddr(api.EndpointId.from_bytes(node), relay, local)
        resuming = self._opened.is_set()
        protocol = self._protocols[0]
        negotiated = resuming
        reported = False
        for attempt, window in enumerate((6., 10., _WAIT_FOR_HOST)):
            if attempt:
                if not resuming:
                    self._progress("@room-retry")
                await asyncio.sleep(.3 if attempt == 1 else .8)
            conn = None
            try:
                # The outer 40 s budget also covers connect, stream creation
                # and both writes. A successful old protocol is never replayed.
                async with asyncio.timeout(window) as scope:
                    self._error = "Не удалось связаться с ведущим. Проверьте, что комната открыта."
                    while True:
                        try:
                            conn = await ep.connect(address, protocol)
                            break
                        except api.IrohError as exc:
                            if negotiated or protocol == self._protocol or not exc.message().endswith(
                                    "error 120: peer doesn't support any known protocol"):
                                raise
                            protocol = self._protocols[self._protocols.index(protocol)+1]
                    if conn.alpn() != protocol or conn.remote_id().to_bytes() != node:
                        raise ValueError
                    negotiated = True
                    acknowledged = protocol in (self._resume, self._ack)
                    if not acknowledged:
                        scope.reschedule(None)  # Only the outer deadline for older hosts.
                    self._error = "Канал с ведущим прервался до отправки запроса. Создайте новую комнату."
                    stream = await conn.open_bi()
                    tx, rx = stream.send(), stream.recv()
                    identity = protocol + node + ep.id().to_bytes()
                    fast = protocol != self._protocol
                    request = self._proof(secret, b"join", identity, fast)
                    await tx.write_all(request)
                    if not reported and not resuming:
                        self._progress("@room-reply")
                        reported = True
                    self._error = "Запрос отправлен, но ответ ведущего не получен. Создайте новую комнату и поменяйтесь ролями."
                    if acknowledged:
                        challenge = await rx.read_exact(16)
                        payload = await self._verify(rx, secret, b"host", identity + challenge, True)
                        if resuming and self._host_payload != payload:
                            raise ValueError
                        self._error = "Не удалось подтвердить доставку ответа ведущему. Создайте новую комнату."
                        await tx.write_all(self._receipt(secret, identity + challenge, request[32:], payload))
                    else:
                        payload = await self._verify(rx, secret, b"host", identity, fast)
                    if not resuming:
                        self._host_payload = payload
                        self._greeting(payload)
                    return conn, tx, rx
            except BaseException as exc:
                if conn is not None:
                    with contextlib.suppress(Exception):
                        conn.close(1, b"WW-retry")
                if isinstance(exc, ValueError):
                    self._error = "Не удалось подтвердить подлинность ответа. Попросите новое приглашение."
                    raise
                if (attempt == 2 or self.closed or not self._transport_fault(exc)
                        or protocol not in (self._resume, self._ack)):
                    raise

    async def _read_control(self, rx):
        while True:
            size, = _LENGTH.unpack(await rx.read_exact(2))
            if size > _MAX:
                raise ValueError
            self._commands.put_nowait(await rx.read_exact(size) if size else b"")

    async def _write_control(self, tx):
        while True:
            await self._wake.wait()
            self._wake.clear()
            while not self._out.empty():
                data = self._out.get_nowait()
                await tx.write_all(_LENGTH.pack(len(data)) + data)

    async def _read_data(self):
        fragments = _Fragments()
        while True:
            data = fragments.add(await self._conn.read_datagram())
            if data is not None and not self.closed:
                self._receive(data)

    @property
    def connected(self):
        return self._opened.is_set() and not self.closed

    @property
    def closed(self):
        return self._stopped.is_set()

    def wait_open(self, timeout=40):
        if not self._opened.wait(timeout):
            raise TimeoutError("Соединение с напарником ещё не установлено.")
        if self.closed:
            raise ConnectionError(self._error)
        return True

    def route(self):
        with self._guard:
            if self.connected:
                with contextlib.suppress(Exception):
                    for path in self._conn.paths():
                        if path.is_selected:
                            if path.is_relay:
                                return "relay"
                            if path.is_ip:
                                return "direct"
        return "unknown"

    @staticmethod
    def _validate(data):
        if not isinstance(data, bytes) or len(data) > _MAX:
            raise ValueError(f"Ожидается пакет bytes до {_MAX} байт.")

    def send(self, data):
        self._validate(data)
        with self._guard:
            if not self.connected or self._conn is None:
                return False
            try:
                self._seq = (self._seq + 1) & 0xFFFFFFFF
                if self._conn.datagram_send_buffer_space() >= len(data) + 40:
                    for part in _frames(data, self._seq):
                        self._conn.send_datagram(part)
                    return True
            except Exception:
                pass
            self.dropped += 1
            return False

    def send_control(self, data):
        self._validate(data)
        if not self.connected:
            raise ConnectionError(_CLOSED)
        try:
            self._out.put_nowait(data)
            self._task.get_loop().call_soon_threadsafe(self._wake.set)
        except queue.Full:
            raise ConnectionError("Очередь служебного канала переполнена.") from None
        except RuntimeError:
            raise ConnectionError(_CLOSED) from None

    def recv_control(self, timeout):
        until = time.monotonic() + timeout
        while True:
            try:
                return self._commands.get(timeout=max(0, min(.1, until - time.monotonic())))
            except queue.Empty:
                if self.closed:
                    raise ConnectionError(self._error) from None
                if time.monotonic() >= until:
                    raise TimeoutError("Истекло время ожидания команды от второго игрока.") from None

    def close(self):
        if not self.closed:
            self._stopped.set()
            self._opened.set()
            if self._task:
                with contextlib.suppress(RuntimeError):
                    self._task.get_loop().call_soon_threadsafe(self._task.cancel)
        if self._worker and self._worker is not threading.current_thread():
            self._worker.join(3)
