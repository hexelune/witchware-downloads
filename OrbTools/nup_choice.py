"""Verify one explicitly selected Orbitals NUP and retain its Windows handle."""
from contextlib import contextmanager, ExitStack
import ctypes
import hashlib
import os
from pathlib import Path
import re
import stat

from launcher import nup


if os.name == "nt":
    import msvcrt
    from ctypes.wintypes import BOOL, DWORD, HANDLE, LPCWSTR, LPVOID

    _win = ctypes.WinDLL("kernel32", use_last_error=True)

    def _api(name, result, *args):
        fn = getattr(_win, name)
        fn.argtypes, fn.restype = args, result
        return fn

    _drive = _api("GetDriveTypeW", DWORD, LPCWSTR)
    _open = _api("CreateFileW", HANDLE, LPCWSTR, DWORD, DWORD, LPVOID, DWORD, DWORD, HANDLE)
    _close = _api("CloseHandle", BOOL, HANDLE)
    _info = _api("GetFileInformationByHandleEx", BOOL, HANDLE, DWORD, LPVOID, DWORD)
    _set = _api("SetFileInformationByHandle", BOOL, HANDLE, DWORD, LPVOID, DWORD)


def _validate_path(path):
    if (not path.is_absolute() or not re.fullmatch("[A-Za-z]:", path.drive)
            or any(p.endswith((" ", ".")) or re.search(r'[<>:"|?*\x00-\x1f]', p)
                   or os.path.isreserved(p) for p in path.parts[1:])
            or _drive(path.anchor) not in (2, 3)):
        raise ValueError("Укажите полный путь на локальном диске без ссылок и дополнительных потоков.")


def _open_handle(path, folder, delete=False):
    # Open each component itself, never a reparse target. Keep the ancestors
    # open without FILE_SHARE_DELETE so the selected path cannot be redirected.
    access = 0x80 if folder else 0x80000000  # FILE_READ_ATTRIBUTES or GENERIC_READ
    flags = 0x00200000 | (0x02000000 if folder else 0)
    handle = _open(str(path), access | (0x10000 if delete else 0),
                   3 if folder else 1, None, 3, flags, None)
    if handle == HANDLE(-1).value:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        attrs = (DWORD * 2)()
        if not _info(handle, 9, attrs, ctypes.sizeof(attrs)):  # FileAttributeTagInfo
            raise ctypes.WinError(ctypes.get_last_error())
        if attrs[0] & 0x400 or bool(attrs[0] & 0x10) != folder:
            raise ValueError("Путь к файлу содержит ссылку или точку подключения.")
        return handle
    except BaseException:
        _close(handle)
        raise


@contextmanager
def _locked(path, delete=False):
    _validate_path(path)
    with ExitStack() as stack:
        for parent in reversed(path.parents):
            stack.callback(_close, _open_handle(parent, True))
        handle = _open_handle(path, False, delete)
        try:
            fd = msvcrt.open_osfhandle(handle, os.O_RDONLY | os.O_BINARY)
        except BaseException:
            _close(handle)
            raise
        with os.fdopen(fd, "rb") as stream:
            yield stream


def _identity(path, stream):
    info = os.fstat(stream.fileno())
    if (not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or not info.st_ino):
        raise ValueError("Выберите отдельный обычный файл без жёстких ссылок.")
    # A plain filename may itself have named NTFS streams. Removing the
    # main stream would silently discard those too. Inspect this same handle.
    streams = ctypes.create_string_buffer(65536)
    if not _info(msvcrt.get_osfhandle(stream.fileno()), 7, streams, len(streams)):  # FileStreamInfo
        raise ValueError("Не удалось проверить дополнительные потоки выбранного файла.")
    # FILE_STREAM_INFO starts with NextEntryOffset, StreamNameLength, two
    # LARGE_INTEGERs and then the name of the first stream.
    offset = 0
    while True:
        step = DWORD.from_buffer(streams, offset).value
        length = DWORD.from_buffer(streams, offset + 4).value
        name = bytes(streams[offset + 24:offset + 24 + length]).decode("utf-16-le")
        # A browser's standard origin marker belongs to this file.
        if name not in ("::$DATA", ":Zone.Identifier:$DATA"):
            raise ValueError("Выбранный файл содержит дополнительные потоки. Файл сохранён.")
        if not step:
            break
        offset += step
        if step < 24 or offset + 24 > len(streams):
            raise ValueError("Не удалось проверить дополнительные потоки выбранного файла.")
    fields = (os.path.normcase(path), info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns)
    return hashlib.sha256(repr(fields).encode("utf-8")).hexdigest(), info.st_size


def _match(stream, game):
    plan = nup.install_plan(stream)
    if plan.version != "1.0.5":
        raise ValueError("Для удаления выберите исходный файл установленной игры.")
    entries = [e for p, e, copy in plan.entries if copy and p.as_posix() == "exefs/main"]
    if len(entries) != 1 or entries[0].size == 0:
        raise ValueError("В выбранном файле отсутствует основной модуль игры.")
    extent = entries[0]
    with _locked(game / "Orbitals_data/exefs/main") as main:
        info = os.fstat(main.fileno())
        if (not stat.S_ISREG(info.st_mode) or info.st_size != extent.size
                or hashlib.file_digest(main, "sha256").digest() != extent.digest):
            raise ValueError("Выбранный файл не соответствует установленной игре.")
    # Check the data itself too. A valid TOC alone cannot establish that the
    # source still contains the bytes of the installed executable.
    zstd = None
    if extent.codec:
        try:
            from compression import zstd
        except ImportError as exc:
            raise ValueError("Для проверки сжатого файла необходим модуль Zstandard.") from exc
    digest, size = hashlib.sha256(), 0
    try:
        for block in nup.file_blocks(stream, extent, zstd):
            size += len(block)
            if size > extent.size:
                break
            digest.update(block)
    except Exception as exc:
        raise ValueError("Не удалось прочитать основной модуль в выбранном файле.") from exc
    if size != extent.size or digest.digest() != extent.digest:
        raise ValueError("Контрольная сумма основного модуля в файле не совпадает.")


class _Choice:
    def __init__(self, path, stream):
        self._path, self._stream = path, stream
        self.token, self.size = _identity(path, stream)
        self._used = False

    def delete(self):
        if self._used or self._stream.closed:
            raise ValueError("Срок подтверждения истёк. Выберите исходный файл заново.")
        self._used = True
        if _identity(self._path, self._stream) != (self.token, self.size):
            raise ValueError("Исходный файл изменился. Выберите его заново.")
        handle = msvcrt.get_osfhandle(self._stream.fileno())
        mark = ctypes.c_ubyte(1)
        if not _set(handle, 4, ctypes.byref(mark), ctypes.sizeof(mark)):  # FileDispositionInfo
            raise ValueError("Windows не разрешила удалить выбранный файл.")


@contextmanager
def selected(path: Path, game: Path):
    """Only delete() inside this context can mark the verified file for deletion."""
    if os.name != "nt":
        raise ValueError("Удаление исходного файла доступно только в Windows.")
    with ExitStack() as stack:
        try:
            path = Path(path)
            if path.suffix.casefold() != ".nup":
                raise ValueError("Выберите исходный файл игры.")
            stream = stack.enter_context(_locked(path, delete=True))
            choice = _Choice(path, stream)
            _match(stream, Path(game))
        except nup.NupError as exc:
            raise ValueError("Выбранный файл повреждён или имеет неподдерживаемый формат.") from exc
        except OSError as exc:
            raise ValueError("Не удалось проверить исходный файл и установленную игру. Закройте программы, использующие эти файлы, и проверьте доступ.") from exc
        yield choice
