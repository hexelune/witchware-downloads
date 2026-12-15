"""Optional Discord Desktop Rich Presence for Orbitals. Windows CPython 3.12+.

Presence(application_id).set(status) publishes one of the fixed activities.
Keep the object alive until close(). No token, OAuth, account operations or
network sockets. A blank Application ID disables the worker completely.

CLI protocol for the Windows launcher: --stdio APPLICATION_ID accepts one
status key per line. In-game keys host, join and offline may have a suffix
from :1 to :12. Outputs active, rejected, or @discord-join. The last
event only requests the private code entry form in an already open launcher.
EOF or 'close' clears the activity. --self-test uses a private mock pipe.

Protocol: https://docs.discord.com/developers/topics/rpc
Direct RPC: https://docs.discord.com/developers/discord-social-sdk/development-guides/setting-rich-presence#rich-presence-without-authentication
"""

import argparse
import importlib.util
import json
import os
import re
import secrets
import struct
import sys
import threading
import time
import uuid

if os.name == "nt":
    import _winapi as win


def _load_chapters():
    # -I deliberately excludes the script directory from sys.path. Load only
    # the adjacent, fixed table without adding an import search directory.
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "chapters.py")
    spec = importlib.util.spec_from_file_location("_orbitals_chapters", path)
    chapters = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(chapters)
    return chapters


BRAND = "Hex3lune's WitchWare"
GAME = "Orbitals"
STUDIO = "Ателье «WitchWare»"
_CHAPTERS = _load_chapters()
_ROLES = {"host": "Вдвоём", "join": "Вдвоём", "offline": "Локально"}


def _episode_text(*, compact=False):
    """Keep the original chapter and goal in the launcher footer."""
    modes = {}
    for role, play_mode in _ROLES.items():
        partner = "Локально" if role == "offline" else "С напарником"
        for number, title in _CHAPTERS.TITLES.items():
            # The postgame minigames are not a twelfth story chapter.
            if compact:
                location = title if number == 12 else f"{title} · {number}/11"
                text = (STUDIO, f"{location} · {play_mode}")
            else:
                details = title if number == 12 else f"Глава {number} · {title}"
                text = (details, f"{partner} · {_CHAPTERS.GOALS[number]}")
            modes[f"{role}:{number}"] = text
    return modes


# Watching titles also stand alone in the member list. Sources, paths, room
# codes and hostnames cannot enter these strings. The UI appends live counts.
_INSTALL = {
    "resume": ("«Нити судьбы»", "Восстановление"),
    "kit": ("«Сундук чар»", "Подготовка"),
    "python": ("«Ручной питон»", "Установка Python"),
    "components": ("«Рецепт чар»", "Компоненты"),
    "extract": ("«Сундук с кодом»", "Orbitals · Распаковка"),
    "gcc": ("«Кузня рун»", "Установка GCC"),
    "vulkan": ("«Огни Вулкана»", "Настройка Vulkan"),
    "runtime": ("«Круг призыва»", "Подготовка среды"),
    "analysis": ("«Сердце кода»", "Orbitals · Анализ кода"),
    "generate": ("«Рождение рун»", "Генерация кода"),
    "compile": ("«Танец рун»", "Orbitals · Компиляция"),
    "link": ("«Плетение чар»", "Orbitals · Компоновка"),
    "verify": ("«Побег багов»", "Orbitals · Проверка"),
    "controls": ("«Руны кнопок»", "Значки геймпадов"),
    "shader_scan": ("«Звёздный атлас»", "Поиск шейдеров"),
    "shader_decode": ("«Свиток звёзд»", "Распаковка шейдеров"),
    "shaders": ("«Звёзды в 8 бит»", "Шейдеры"),
    "shader_save": ("«Архив звёзд»", "Сохранение кэша"),
    "shader_verify": ("«Парад планет»", "Проверка кэша"),
}
_WATCHING = {
    "idle": ("«Атлас миров»", "Выбирает игру"),
    "familiar": ("«Сны фамильяра»", "Кот уснул на WASD"),
    "settings": ("«Зеркало чар»", "Настройки Orbitals"),
    "update": ("«Патч гримуара»", "Обновление"),
    "mods": ("«Код зелья»", "Моды"),
    "backup": ("«Архив судеб»", "Копия сохранений"),
    "restore": ("«Петля времени»", "Возврат сейва"),
    "remove": ("«Пепел чар»", "Удаление Orbitals"),
    "host_wait": ("«Соседний мир»", "Ждёт напарника"),
    "web_invite": ("«Соседний мир»", "Ждёт напарника"),
    "connected": ("«Две звезды»", "Напарник здесь"),
    "join_wait": ("«Пинг портала»", "Подключение"),
    "launch": ("«Край галактики»", "Запуск Orbitals"),
    **{"install_" + phase: value for phase, value in _INSTALL.items()},
}
_ATELIER = {key: (name, STUDIO, state) for key, (name, state) in _WATCHING.items()}
_TEXT = {
    **{key: (STUDIO, state) for key, (_, state) in _WATCHING.items()},
    **{key: (STUDIO, state) for key, state in _ROLES.items()},
    **_episode_text(compact=True),
}
_HEADER = struct.Struct("<II")
_MAX_PAYLOAD = 65536
_HANDSHAKE, _FRAME, _CLOSE, _PING, _PONG = range(5)
# A public UI verb shared by every installation. It contains no room identifier,
# routing data, signalling code or permission to join a game.
_JOIN_ACTION = "orbitals-open-private-code"


def valid_id(value):
    text = str(value).strip()
    return bool(re.fullmatch(r"[1-9][0-9]{16,19}", text)) and int(text) < 2**64


def _activity(status, party=None, *, named=True):
    args = {"pid": os.getpid()}
    if status is not None:
        details, state = _TEXT[status]
        atelier = status in _ATELIER
        args["activity"] = {"type": 3 if atelier else 0, "details": details}
        if named:
            args["activity"]["name"] = _ATELIER[status][0] if atelier else GAME
        if state:
            args["activity"]["state"] = state
        if status == "web_invite" and party:
            args["activity"]["party"] = {"id": party, "size": [1, 2]}
            args["activity"]["secrets"] = {"join": _JOIN_ACTION}
    # Discord's reference client omits the activity field when clearing it.
    return {"cmd": "SET_ACTIVITY", "args": args, "nonce": secrets.token_hex(16)}


def _encode(op, payload):
    if not isinstance(payload, bytes):
        payload = json.dumps(payload, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    return _HEADER.pack(op, len(payload)) + payload


class _Pipe:
    """Unbuffered CPython Win32 calls. PIPE_NOWAIT also bounds stale-pipe writes."""

    def __init__(self, handle):
        self.handle = handle
        self.buffer = bytearray()

    @classmethod
    def open(cls, path):
        # OPEN_EXISTING, SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION.
        h = win.CreateFile(path, win.GENERIC_READ | win.GENERIC_WRITE, 0, 0,
                           win.OPEN_EXISTING, 0x00110000, 0)
        try:
            win.SetNamedPipeHandleState(h, 1, None, None)  # byte mode, PIPE_NOWAIT
            return cls(h)
        except OSError:
            win.CloseHandle(h)
            raise

    def close(self):
        if self.handle is not None:
            win.CloseHandle(self.handle)
            self.handle = None

    def send(self, op, payload):
        frame = _encode(op, payload)
        count, err = win.WriteFile(self.handle, frame)
        if err or count != len(frame):
            raise BrokenPipeError()

    def poll(self):
        # A read may contain a partial header, partial payload or several frames.
        while True:
            if len(self.buffer) >= _HEADER.size:
                op, size = _HEADER.unpack_from(self.buffer)
                if size > _MAX_PAYLOAD:
                    raise ValueError("RPC frame too large")
                end = _HEADER.size + size
                if len(self.buffer) >= end:
                    data = bytes(self.buffer[_HEADER.size:end])
                    del self.buffer[:end]
                    return op, data
            available, _ = win.PeekNamedPipe(self.handle, 0)
            if not available:
                return None
            chunk, err = win.ReadFile(self.handle, min(available, 16384))
            if err or not chunk:
                raise BrokenPipeError()
            self.buffer.extend(chunk)


class _Rejected(Exception):
    pass


class Presence:
    """All I/O happens on one background thread. Only the latest mode is queued."""

    _interval = 3.0
    _poll = 0.25
    _retry = 8.0
    _timeout = 12.0

    def __init__(self, application_id, *, on_state=None, on_join=None):
        self._id = str(application_id).strip() if valid_id(application_id) else ""
        self._notify = on_state
        self._on_join = on_join
        self._next_join = 0.
        self._mode = None
        self._stop = threading.Event()
        self._wake = threading.Event()
        self._lock = threading.Lock()
        self._thread = None
        self.state = "waiting" if self.enabled else "disabled"

    @property
    def enabled(self):
        return bool(self._id) and os.name == "nt" and not self._stop.is_set()

    def set(self, status: str):
        if status not in _TEXT:
            raise ValueError("Unknown Rich Presence status")
        with self._lock:
            if not self.enabled or self._mode == status:
                return
            self._mode = status
            if self._thread is None:
                self._thread = threading.Thread(target=self._worker, name="Orbitals Discord IPC", daemon=True)
                self._thread.start()
            self._wake.set()

    def close(self):
        with self._lock:
            self._stop.set()
            self._wake.set()
            worker = self._thread
        if worker is not None and worker is not threading.current_thread():
            worker.join(timeout=.35)
        self.state = "closed"

    def _state(self, value):
        if value == self.state or self._stop.is_set():
            return
        self.state = value
        if self._notify and value in ("active", "rejected"):
            self._notify(value)

    def _open(self):
        for index in range(10):
            try:
                return _Pipe.open(r"\\?\pipe\discord-ipc-" + str(index))
            except OSError:
                continue
        raise FileNotFoundError()

    def _worker(self):
        while not self._stop.is_set():
            try:
                pipe = self._open()
                try:
                    self._state("connecting")
                    self._session(pipe)
                finally:
                    pipe.close()
            except _Rejected:
                self._state("rejected")
                self._stop.wait(60)
            except (OSError, ValueError, RecursionError):
                self._state("waiting")
                self._stop.wait(self._retry)

    def _session(self, pipe):
        pipe.send(_HANDSHAKE, {"v": 1, "client_id": self._id})
        ready = False
        sent = pending = None
        subscription = None
        subscribed = invitation = False
        named = True
        deadline = time.monotonic() + self._timeout
        next_update = 0.0
        while not self._stop.is_set():
            self._wake.clear()
            message = pipe.poll()
            if message is not None:
                op, body = message
                if op == _PING:
                    pipe.send(_PONG, body)
                elif op == _CLOSE:
                    reason = json.loads(body) if body else {}
                    if isinstance(reason, dict) and reason.get("code") in range(4000, 4006):
                        raise _Rejected()
                    raise BrokenPipeError()
                elif op == _FRAME:
                    event = json.loads(body)
                    if not isinstance(event, dict):
                        raise ValueError("Invalid RPC message")
                    if event.get("evt") == "ERROR":
                        if subscription and event.get("nonce") == subscription:
                            # Older clients may only support ordinary presence.
                            subscription = None
                        elif invitation and pending and event.get("nonce") == pending:
                            subscribed = invitation = False
                            sent = pending = None  # retry as a plain activity
                        elif named and pending and event.get("nonce") == pending:
                            # Older clients may require the registered application name.
                            named = False
                            sent = pending = None
                        else:
                            raise _Rejected()
                    elif event.get("evt") == "READY" and event.get("cmd") == "DISPATCH" and not ready:
                        ready = True
                        self._state("connected")
                        if self._on_join:
                            subscription = secrets.token_hex(16)
                            pipe.send(_FRAME, {"cmd": "SUBSCRIBE", "evt": "ACTIVITY_JOIN",
                                               "args": {}, "nonce": subscription})
                    elif subscription and event.get("cmd") == "SUBSCRIBE" and event.get("nonce") == subscription:
                        subscribed = True
                        subscription = None
                        if sent == "web_invite" and not pending:
                            sent = None
                    elif subscribed and event.get("cmd") == "DISPATCH" and event.get("evt") == "ACTIVITY_JOIN":
                        data = event.get("data")
                        with self._lock:
                            idle = self._mode in ("idle", "familiar")
                        if (idle and isinstance(data, dict) and data.get("secret") == _JOIN_ACTION
                                and time.monotonic() >= self._next_join and not self._stop.is_set()):
                            self._next_join = time.monotonic() + 5
                            self._on_join()
                    elif (pending and event.get("cmd") == "SET_ACTIVITY"
                          and event.get("nonce") == pending and event.get("evt") is None):
                        pending = None
                        if sent == "web_invite" and subscribed and not invitation:
                            sent = None
                        self._state("active")
                elif op != _PONG:
                    raise ValueError("Unknown RPC opcode")
            now = time.monotonic()
            if (not ready or pending) and now >= deadline:
                raise TimeoutError()
            with self._lock:
                mode = self._mode
            if ready and not pending and mode != sent and now >= next_update and not self._stop.is_set():
                invitation = subscribed and mode == "web_invite"
                # This display-only party UUID is unrelated to the two-player
                # exchange. Receiving it or the public verb cannot connect a peer.
                command = _activity(mode, uuid.uuid4().hex if invitation else None, named=named)
                pipe.send(_FRAME, command)
                sent, pending = mode, command["nonce"]
                next_update = now + self._interval
                deadline = now + self._timeout
            if message is None:
                self._wake.wait(self._poll)
        if sent:
            pipe.send(_FRAME, _activity(None))


def _stdio(application_id):
    presence = Presence(application_id, on_state=lambda value: print(value, flush=True),
                        on_join=lambda: print("@discord-join", flush=True))
    if not presence.enabled:
        if application_id:
            print("rejected", flush=True)
        return
    try:
        for line in sys.stdin:
            status = line.strip().lstrip("\ufeff")
            if status == "close":
                break
            if status in _TEXT:
                presence.set(status)
    finally:
        presence.close()


def _self_test():
    """A private local server with a random, non-Discord pipe name. Never use a real ID."""
    import io
    import unittest
    from unittest.mock import call, patch

    synthetic_id = str(2**63)
    test = unittest.TestCase()
    bad_modes = ("unapproved arbitrary text", "host:0", "join:13", "offline:01", "host:+1",
                 "host:1:2", "host:１", "host:1\x00", "web_invite:5", "idle:12",
                 "join_wait:3", "host_wait:3", "join:12 secret", "offline:MusicHulk")
    script = "\ufeffidle\n" + "\n".join(bad_modes) + "\nhost_wait\nhost\nhost:10\njoin:1\noffline:12\n"
    with patch.object(sys, "stdin", io.StringIO(script)), \
            patch.object(sys, "stdout", io.StringIO()) as output, \
            patch.object(sys.modules[__name__], "Presence") as fake:
        _stdio(synthetic_id)
        test.assertEqual(fake.return_value.method_calls,
                         [call.set("idle"), call.set("host_wait"), call.set("host"),
                          call.set("host:10"), call.set("join:1"), call.set("offline:12"), call.close()])
        fake.call_args.kwargs["on_state"]("active")
        fake.call_args.kwargs["on_join"]()
        test.assertEqual(output.getvalue(), "active\n@discord-join\n")
    test.assertEqual(len(_TEXT), 71)
    test.assertEqual(len(_ATELIER), 32)
    for mode, name, state in (
        ("install_resume", "«Нити судьбы»", "Восстановление"),
        ("install_kit", "«Сундук чар»", "Подготовка"),
        ("install_python", "«Ручной питон»", "Установка Python"),
        ("install_components", "«Рецепт чар»", "Компоненты"),
        ("install_extract", "«Сундук с кодом»", "Orbitals · Распаковка"),
        ("install_gcc", "«Кузня рун»", "Установка GCC"),
        ("install_vulkan", "«Огни Вулкана»", "Настройка Vulkan"),
        ("install_runtime", "«Круг призыва»", "Подготовка среды"),
        ("install_analysis", "«Сердце кода»", "Orbitals · Анализ кода"),
        ("install_generate", "«Рождение рун»", "Генерация кода"),
        ("install_compile", "«Танец рун»", "Orbitals · Компиляция"),
        ("install_link", "«Плетение чар»", "Orbitals · Компоновка"),
        ("install_verify", "«Побег багов»", "Orbitals · Проверка"),
        ("install_controls", "«Руны кнопок»", "Значки геймпадов"),
        ("install_shader_scan", "«Звёздный атлас»", "Поиск шейдеров"),
        ("install_shader_decode", "«Свиток звёзд»", "Распаковка шейдеров"),
        ("install_shaders", "«Звёзды в 8 бит»", "Шейдеры"),
        ("install_shader_save", "«Архив звёзд»", "Сохранение кэша"),
        ("install_shader_verify", "«Парад планет»", "Проверка кэша"),
        ("idle", "«Атлас миров»", "Выбирает игру"),
        ("familiar", "«Сны фамильяра»", "Кот уснул на WASD"),
        ("settings", "«Зеркало чар»", "Настройки Orbitals"),
        ("update", "«Патч гримуара»", "Обновление"),
        ("mods", "«Код зелья»", "Моды"),
        ("backup", "«Архив судеб»", "Копия сохранений"),
        ("restore", "«Петля времени»", "Возврат сейва"),
        ("remove", "«Пепел чар»", "Удаление Orbitals"),
        ("host_wait", "«Соседний мир»", "Ждёт напарника"),
        ("web_invite", "«Соседний мир»", "Ждёт напарника"),
        ("connected", "«Две звезды»", "Напарник здесь"),
        ("join_wait", "«Пинг портала»", "Подключение"),
        ("launch", "«Край галактики»", "Запуск Orbitals"),
    ):
        test.assertEqual(_activity(mode)["args"]["activity"], {
            "type": 3, "name": name, "details": "Ателье «WitchWare»", "state": state,
        })
    for mode in _TEXT:
        activity = _activity(mode, "must-never-leak")["args"]["activity"]
        test.assertEqual(activity["details"], STUDIO)
        if mode in _ATELIER:
            test.assertEqual(activity["type"], 3)
            test.assertRegex(activity["name"], r"\A«[А-ЯЁ][а-яё]+(?: [А-Яа-яЁё0-9]+)*»\Z")
            test.assertLessEqual(len(activity["name"]), 16)
            if mode.startswith("install_"):
                test.assertLessEqual(len((activity["state"] + " 100% (≈ 23 ч 59 мин)").encode("utf-8")), 128)
        else:
            test.assertEqual(activity["type"], 0)
            test.assertEqual(activity["name"], GAME)
        for field in ("details", "state", "name"):
            test.assertTrue(activity[field].strip())
            test.assertFalse(any(c in activity[field] for c in "\t\r\n"))
            test.assertLessEqual(len(activity[field].encode("utf-8")), 128)
        no_name = _activity(mode, named=False)["args"]["activity"]
        test.assertEqual(no_name, {k: activity[k] for k in ("type", "details", "state")})
        if mode != "web_invite":
            test.assertLessEqual(set(activity), {"type", "name", "details", "state"})
    test.assertEqual(_episode_text()["host:10"],
                     ("Глава 10 · Тайные сады", "С напарником · Исследовать сады вдвоём"))
    for role in ("host", "join", "offline"):
        partner = "Локально" if role == "offline" else "Вдвоём"
        for number in range(1, 13):
            chapter = _CHAPTERS.TITLES[number]
            progress = "" if number == 12 else f" · {number}/11"
            test.assertEqual(_activity(f"{role}:{number}")["args"]["activity"], {
                "type": 0, "name": GAME, "details": STUDIO,
                "state": chapter + progress + " · " + partner,
            })
    for bad in (None, "", "not-an-id", "0", str(2**64)):
        disabled = Presence(bad)
        disabled.set("idle")
        test.assertIsNone(disabled._thread)
        disabled.close()

    def wait(fn):
        until = time.monotonic() + 4
        while time.monotonic() < until:
            value = fn()
            if value:
                return value
            time.sleep(.005)
        test.fail("Timed out waiting for the local IPC mock")

    def listen():
        path = r"\\?\pipe\Orbitals-IPC-test-" + secrets.token_hex(16)
        # FILE_FLAG_FIRST_PIPE_INSTANCE, PIPE_ACCESS_DUPLEX, PIPE_REJECT_REMOTE_CLIENTS.
        return path, _Pipe(win.CreateNamedPipe(path, 0x80003, 8, 1, 8192, 8192, 0, 0))

    def receive(server):
        op, data = wait(server.poll)
        return op, json.loads(data)

    states, joins = [], []
    presence = Presence(synthetic_id, on_state=states.append, on_join=lambda: joins.append(True))
    presence._poll = presence._interval = .01
    presence._retry = .04
    presence._timeout = 2
    servers = [listen() for _ in range(3)]
    attempts = iter([None, *servers])

    def only_mock():
        endpoint = next(attempts, None)
        if endpoint is None:
            raise FileNotFoundError()
        return _Pipe.open(endpoint[0])

    def handshake(server, subscribe=None):
        wait(lambda: presence.state == "connecting")
        test.assertEqual(receive(server), (_HANDSHAKE, {"v": 1, "client_id": synthetic_id}))
        blob = _encode(_PING, b"hello") + _encode(_FRAME, {"cmd": "DISPATCH", "evt": "READY"})
        win.WriteFile(server.handle, blob[:5])
        time.sleep(.03)
        win.WriteFile(server.handle, blob[5:])
        test.assertEqual(wait(server.poll), (_PONG, b"hello"))
        if subscribe is not None:
            op, command = receive(server)
            test.assertEqual((op, command["cmd"], command["evt"], command["args"]),
                             (_FRAME, "SUBSCRIBE", "ACTIVITY_JOIN", {}))
            server.send(_FRAME, {"cmd": "SUBSCRIBE", "evt": None if subscribe else "ERROR",
                                 "nonce": command["nonce"], "data": {"evt": "ACTIVITY_JOIN"}})

    def accept(server, mode, invite=False, named=True):
        op, command = receive(server)
        test.assertEqual(op, _FRAME)
        test.assertEqual(command["cmd"], "SET_ACTIVITY")
        activity = command["args"]["activity"]
        if invite:
            test.assertRegex(activity["party"]["id"], r"^[0-9a-f]{32}$")
            test.assertEqual(activity["party"]["size"], [1, 2])
            test.assertEqual(activity["secrets"], {"join": "orbitals-open-private-code"})
            del activity["party"], activity["secrets"]
        test.assertEqual(command["args"], _activity(mode, named=named)["args"])
        test.assertLessEqual(set(activity), {"type", "name", "details", "state"})
        server.send(_FRAME, {"cmd": "SET_ACTIVITY", "evt": None, "nonce": command["nonce"]})

    def request(server, verb):
        server.send(_FRAME, {"cmd": "DISPATCH", "evt": "ACTIVITY_JOIN", "data": {"secret": verb}})

    with patch.object(Presence, "_open", staticmethod(only_mock)):
        try:
            for bad in bad_modes:
                with test.assertRaises(ValueError):
                    presence.set(bad)
            test.assertIsNone(presence._thread)
            presence.set("idle")
            first, second, third = (s[1] for s in servers)
            handshake(first, True)
            accept(first, "idle")
            request(first, "anything-else")
            request(first, _JOIN_ACTION)
            request(first, _JOIN_ACTION)
            wait(lambda: joins)
            for mode in _TEXT:
                if mode == "idle":
                    continue
                presence.set(mode)
                presence.set(mode)
                accept(first, mode, mode == "web_invite")
            # A chapter update must replace the entire invitation, even when
            # the user is still subscribed to the Discord join action.
            presence.set("web_invite")
            accept(first, "web_invite", True)
            presence.set("host:10")
            accept(first, "host:10")
            presence._next_join = 0.
            request(first, _JOIN_ACTION)
            presence.set("host:11")
            accept(first, "host:11")
            test.assertEqual(joins, [True])
            test.assertEqual(states, ["active"])
            first.close()
            handshake(second, False)
            accept(second, "host:11")
            wait(lambda: states == ["active", "active"])
            presence.set("web_invite")
            accept(second, "web_invite")
            second.send(_FRAME, {"cmd": "SET_ACTIVITY", "evt": "ERROR"})
            wait(lambda: presence.state == "rejected")
            test.assertEqual(states[-1], "rejected")
            presence.close()
            presence = Presence(synthetic_id)
            presence._poll = presence._interval = .01
            presence.set("host")
            handshake(third)
            _, rejected = receive(third)
            test.assertEqual(rejected["args"]["activity"]["name"], GAME)
            third.send(_FRAME, {"cmd": "SET_ACTIVITY", "evt": "ERROR", "nonce": rejected["nonce"]})
            accept(third, "host", named=False)
            presence.set("host:10")
            accept(third, "host:10", named=False)
            wait(lambda: presence.state == "active")
            presence.close()
            op, clear = receive(third)
            test.assertEqual((op, clear["cmd"], clear["args"]), (_FRAME, "SET_ACTIVITY", {"pid": os.getpid()}))
            test.assertFalse(presence._thread.is_alive())
        finally:
            presence.close()
            for _, server in servers:
                server.close()
    print(f"OK: {len(_TEXT)} activities, chapter changes, invites, allowlist, fragmented IPC, ping, reconnect, "
          "rejection, privacy, disable and clear.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Orbitals Discord Desktop IPC")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--self-test", action="store_true")
    mode.add_argument("--stdio", metavar="APPLICATION_ID")
    args = parser.parse_args()
    if args.self_test:
        if os.name != "nt":
            parser.error("The named pipe test requires Windows.")
        _self_test()
    else:
        sys.stdin.reconfigure(encoding="utf-8-sig", errors="replace")
        _stdio(args.stdio)
