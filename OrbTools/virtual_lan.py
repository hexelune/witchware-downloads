"""Opt-in Windows game LAN. Only the small native adapter process is elevated.

The application owns the room, authenticated game payload and all external
sockets. One local message pipe, bound to the exact helper process, carries
only UDP payloads. No exported routes, DNS defaults or access to other ports.
"""
import ctypes
from ctypes import wintypes as w
import ipaddress
import os
from pathlib import Path
import queue
import secrets
import threading
import time

# Only bundled, reviewed game profiles. Keep in sync with VirtualLanPackets.cs.
PROFILES = {"orbitals": (47015, 68, 4164)}
_BASE = int(ipaddress.IPv4Address(bytes((10,221,0,0))))
_MODE = "--witchware-game-adapter"
_ERROR = "Виртуальный адаптер не открылся. Проверьте права Windows или выберите обычную «Комнату»."


def endpoints(profile, role, subnet):
    if (profile not in PROFILES or type(role) is not int or role not in (1,2)
            or type(subnet) is not int or not 0 <= subnet < 16384):
        raise ValueError("Недопустимый профиль виртуальной сети.")
    addr = _BASE + 4*subnet
    return (str(ipaddress.IPv4Address(addr + role)), str(ipaddress.IPv4Address(addr + 3-role)),
            PROFILES[profile][0])


class _Execute(ctypes.Structure):
    _fields_ = [
        ("cbSize", w.DWORD), ("fMask", w.ULONG), ("hwnd", w.HWND),
        ("lpVerb", w.LPCWSTR), ("lpFile", w.LPCWSTR), ("lpParameters", w.LPCWSTR),
        ("lpDirectory", w.LPCWSTR), ("nShow", ctypes.c_int), ("hInstApp", w.HINSTANCE),
        ("lpIDList", w.LPVOID), ("lpClass", w.LPCWSTR), ("hkeyClass", w.HKEY),
        ("dwHotKey", w.DWORD), ("hIcon", w.HANDLE), ("hProcess", w.HANDLE)]


def _helper(args):
    # The path is provided by the running launcher, never by the peer.
    import _winapi
    launcher = Path(os.environ.get("WITCHWARE_LAUNCHER",""))
    if (not launcher.is_absolute() or launcher.drive.startswith("\\\\")
            or launcher.resolve() != launcher or launcher.suffix.lower()!=".exe" or not launcher.is_file()):
        raise ConnectionError("Откройте виртуальную LAN из лаунчера WitchWare на локальном диске.")
    shell = ctypes.WinDLL("shell32",use_last_error=True)
    launch = shell.ShellExecuteExW
    launch.argtypes = [ctypes.POINTER(_Execute)]
    launch.restype = w.BOOL
    request = _Execute()
    request.cbSize = ctypes.sizeof(request)
    request.fMask = 0x40 | 0x100 | 0x400  # process handle, synchronous startup, no shell error UI
    request.lpVerb = "runas"
    request.lpFile = str(launcher)
    request.lpParameters = " ".join(args)
    request.lpDirectory = os.environ.get("SystemRoot",str(launcher.parent))
    request.nShow = 0
    if not launch(ctypes.byref(request)) or not request.hProcess:
        if ctypes.get_last_error()==1223:
            raise ConnectionError("Windows не получила согласие на запуск виртуальной LAN.")
        raise ConnectionError(_ERROR)
    try:
        get_pid = ctypes.WinDLL("kernel32",use_last_error=True).GetProcessId
        get_pid.argtypes = [w.HANDLE]
        get_pid.restype = w.DWORD
        pid = get_pid(request.hProcess)
        if not pid:
            raise ConnectionError(_ERROR)
        return pid
    finally:
        _winapi.CloseHandle(request.hProcess)


def _connect(profile, role, subnet, check, start):
    import _winapi as k
    from multiprocessing.connection import PipeConnection
    endpoints(profile, role, subnet)
    check()
    label = secrets.token_hex(16)
    name = "\\\\.\\pipe\\WitchWare.Game." + label
    pipe = k.CreateNamedPipe(name, k.PIPE_ACCESS_DUPLEX | k.FILE_FLAG_OVERLAPPED |
                             k.FILE_FLAG_FIRST_PIPE_INSTANCE, k.PIPE_TYPE_MESSAGE |
                             k.PIPE_READMODE_MESSAGE | k.PIPE_WAIT | 8, 1, 262144,262144,0,0)
    conn = PipeConnection(pipe)
    try:
        pending = k.ConnectNamedPipe(pipe, overlapped=True)
        try:
            pid = start([_MODE,str(os.getpid()),label,profile,str(role),str(subnet)])
            deadline = time.monotonic()+12
            while k.WaitForSingleObject(pending.event,100) != 0:
                check()
                if time.monotonic() >= deadline:
                    raise TimeoutError("Помощник виртуальной сети не ответил.")
        finally:
            pending.cancel()
            _, err = pending.GetOverlappedResult(True)
        actual = w.ULONG()
        query = ctypes.WinDLL("kernel32",use_last_error=True).GetNamedPipeClientProcessId
        query.argtypes = [w.HANDLE,ctypes.POINTER(w.ULONG)]
        query.restype = w.BOOL
        if err or not query(pipe,ctypes.byref(actual)) or not pid or actual.value != pid:
            raise ConnectionError("Не удалось подтвердить процесс сетевого адаптера.")
        check()
        conn.send_bytes(bytes([1]))
        deadline = time.monotonic() + 40
        while not conn.poll(.1):
            check()
            if time.monotonic() >= deadline:
                raise TimeoutError("Windows не успела создать виртуальную LAN.")
        status = conn.recv_bytes(1)
        if status != bytes([1]):
            raise ConnectionError({2:"Для включения виртуальной LAN нужны права администратора.",
                                   3:"Не удалось назначить адрес виртуальной LAN. Создайте новое приглашение."
                                   }.get(status[0] if status else 0,_ERROR))
        return conn
    except (EOFError, BrokenPipeError):
        conn.close()
        raise ConnectionError("Помощник виртуальной LAN завершился при подключении.") from None
    except BaseException:
        conn.close()
        raise


class Adapter:
    def __init__(self,profile,role,subnet,check,*,_start=None):
        self.local,self.peer,self.port = endpoints(profile,role,subnet)
        self.minimum, self.maximum = PROFILES[profile][1:]
        self.stop = threading.Event()
        self.pending = queue.Queue(128)
        self.pipe = _connect(profile,role,subnet,check,_helper if _start is None else _start)
        self.sender = threading.Thread(target=self._send,daemon=True,name="WitchWare game adapter")
        self.sender.start()

    def _send(self):
        try:
            while not self.stop.is_set():
                data=self.pending.get()
                if data is None:break
                self.pipe.send_bytes(data)
        except (OSError,ValueError,EOFError):
            self.stop.set()

    def send(self,data):
        if self.stop.is_set() or not self.minimum <= len(data) <= self.maximum:
            raise OSError("Виртуальная LAN закрыта.")
        try:
            self.pending.put_nowait(data)
        except queue.Full:
            raise OSError("Очередь адаптера заполнена.") from None

    def recv(self,timeout):
        if self.stop.is_set():
            raise ConnectionError("Виртуальная LAN закрыта.")
        try:
            if self.pipe.poll(timeout):
                return self.pipe.recv_bytes(self.maximum)
        except (OSError, ValueError, EOFError):
            self.stop.set()
            raise ConnectionError("Адаптер виртуальной LAN отключён.") from None
        return None

    def close(self):
        self.stop.set()
        try:self.pending.put_nowait(None)
        except queue.Full:pass
        self.sender.join(.25)
        self.pipe.close()
