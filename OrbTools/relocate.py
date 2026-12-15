"""Move only WitchWare's local, installed Orbitals trees. No shell or external modules."""
import argparse
from collections import Counter
from contextlib import contextmanager, ExitStack
import ctypes as c
from ctypes import wintypes as w
import hashlib
import json
import msvcrt
import os
from pathlib import Path
import re
import shutil
import stat
import sys
import uuid
import zlib
import _winapi

KIT = Path("Liftoff-Dev")
GAME = KIT / "games/Orbitals"
ROOT_DIRS = {"Liftoff-Dev", "OrbTools", "Orbitals_components", "Orbitals_saved"}
ROOT_FILES = {".witchware-play.txt", ".witchware-atelier.txt", ".witchware-adventures.tsv"}
REQUIRED = {Path("OrbTools/kit.manifest.json"), KIT / "python/python.exe",
            GAME / "Orbitals.exe", GAME / "Orbitals_code.dll", GAME / "SDL3.dll",
            GAME / "Orbitals_data/exefs/main"}
ANCHORS = {KIT / "games/python": KIT / "python", KIT / "games/nxshader": KIT / "tools/nxshader"}
RECEIPT = ".witchware-move"
PROTECTED = "В папке обнаружена посторонняя ссылка или точка подключения."
CHANGED = "Файлы изменились после проверки. Перенос остановлен."
CLOSED = "Закройте игру и программы, использующие её файлы, затем повторите попытку."
kernel = c.WinDLL("kernel32", use_last_error=True)
crypt = c.WinDLL("crypt32", use_last_error=True)


def api(dll, name, result, *args):
    fn = getattr(dll, name)
    fn.restype, fn.argtypes = result, args
    return fn


open_win = api(kernel, "CreateFileW", w.HANDLE, w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE)
close_win = api(kernel, "CloseHandle", w.BOOL, w.HANDLE)
info_win = api(kernel, "GetFileInformationByHandleEx", w.BOOL, w.HANDLE, c.c_int, w.LPVOID, w.DWORD)
set_win = api(kernel, "SetFileInformationByHandle", w.BOOL, w.HANDLE, c.c_int, w.LPVOID, w.DWORD)
drive_type = api(kernel, "GetDriveTypeW", w.UINT, w.LPCWSTR)
volume = api(kernel, "GetVolumeInformationW", w.BOOL, w.LPCWSTR, w.LPWSTR, w.DWORD, w.LPVOID,
             w.LPVOID, w.LPVOID, w.LPWSTR, w.DWORD)
mtime = api(kernel, "SetFileTime", w.BOOL, w.HANDLE, w.LPVOID, w.LPVOID, w.LPVOID)
free = api(kernel, "LocalFree", w.HANDLE, w.HANDLE)


def require(ok, message=CHANGED):
    if not ok:
        raise ValueError(message)


def check(ok):
    if not ok:
        raise c.WinError(c.get_last_error())


def protected(data, encrypt):
    # Only a successfully copied, verified pair of physical trees authorizes cleanup.
    class Blob(c.Structure):
        _fields_ = [("length", w.DWORD), ("ptr", w.LPVOID)]
    src = c.create_string_buffer(data)
    msg, output = Blob(len(data), c.addressof(src)), Blob()
    fn = crypt.CryptProtectData if encrypt else crypt.CryptUnprotectData
    if not fn(c.byref(msg), None, None, None, None, 1, c.byref(output)):
        raise ValueError("Не удалось подтвердить перенос для этой учётной записи Windows.")
    try:
        return c.string_at(output.ptr, output.length)
    finally:
        free(output.ptr)


def syntax(p):
    require(p.is_absolute() and re.fullmatch(r"[a-zA-Z]:", p.drive) and p != Path(p.anchor)
            and all(not os.path.isreserved(n) and not n.endswith((".", " ")) for n in p.parts[1:]),
            "Выберите локальную папку без ссылок и специальных имён.")


@contextmanager
def pin(p, kind, delete=False):
    # Open the entry itself. No FILE_SHARE_DELETE: pin its name while the handle is held.
    folder = kind != "file"
    access = (0x80 if folder else 0x80000000) | (0x10000 if delete else 0)
    h = open_win("\\\\?\\" + str(p), access, 3 if folder else 1, None, 3,
                 0x00200000 | (0x02000000 if folder else 0), None)
    check(h != w.HANDLE(-1).value)
    try:
        attrs = (w.DWORD * 2)()
        check(info_win(h, 9, attrs, c.sizeof(attrs)))  # FileAttributeTagInfo
        require(bool(attrs[0] & 16) == folder and bool(attrs[0] & 1024) == (kind == "link")
                and (kind != "link" or attrs[1] == stat.IO_REPARSE_TAG_MOUNT_POINT), PROTECTED)
        if delete:
            require(not (attrs[0] & 1), "Старая копия защищена от записи. Снимите защиту и повторите.")
        if folder:
            yield h
        else:
            streams = c.create_string_buffer(4096)
            check(info_win(h, 7, streams, len(streams)))  # FileStreamInfo
            # Never silently drop a second stream when removing a source file.
            require(not w.DWORD.from_buffer(streams).value and streams[24:38] == "::$DATA".encode("utf-16-le"),
                    "У файла есть дополнительные потоки NTFS. Проверьте его перед переносом: " + p.name)
            fd = msvcrt.open_osfhandle(h, os.O_RDONLY | os.O_BINARY)
            h = None
            with os.fdopen(fd, "rb") as f:
                yield f
    finally:
        if h is not None:
            close_win(h)


def discard(handle):
    # FileDispositionInfo applies to THIS handle, not to a potentially substituted path.
    flag = w.BOOL(1)
    check(set_win(handle, 4, c.byref(flag), c.sizeof(flag)))


def lock_root(stack, root):
    syntax(root)
    fs = c.create_unicode_buffer(32)
    require(drive_type(root.anchor) in (2, 3) and volume(root.anchor, None, 0, None, None, None,
            fs, len(fs)) and fs.value == "NTFS", "Выберите папку на локальном диске NTFS.")
    for p in (*reversed(root.parents), root):
        stack.enter_context(pin(p, "dir"))
    require(root.resolve(strict=True) == root, PROTECTED)
    require(not os.path.lexists(root / ".witchware-install"), "Сначала завершите установку игры.")


def ident(p):
    s = p.lstat()
    require(s.st_ino)
    return [s.st_dev, s.st_ino, s.st_birthtime_ns]


def stamp(p):
    s = p.lstat()
    return [s.st_dev, s.st_ino, s.st_birthtime_ns, s.st_size, s.st_mtime_ns]


def inspect_link(p):
    with pin(p, "link"):
        text = os.readlink(p)
        require(text.startswith("\\\\?\\"), PROTECTED)
        dst = Path(text[4:])
        syntax(dst)
        return dst


class Tree:
    def __init__(self, stack, root):
        self.root, self.stack = root, stack
        self.dirs, self.files, self.links = {}, {}, {}
        self.pins, self.link_ids = {}, {}
        for entry in root.iterdir():
            if entry.name in ROOT_DIRS | ROOT_FILES:
                self.walk(Path(entry.name))
        require(REQUIRED.issubset(self.files), "Не найдены файлы готовой установки Orbitals.")
        counts = Counter(tuple(info[:2]) for info in self.files.values())
        for rel, info in self.files.items():
            require(counts[tuple(info[:2])] == info[-1],
                    "Обнаружена жёсткая ссылка за пределами установки: " + rel.name)

    def walk(self, rel):
        path = self.root / rel
        name = path.name
        require(not os.path.isreserved(name) and not name.endswith((" ", "."))
                and not name.lower().endswith((".nup", ".nsp", ".xci"))
                and name.lower() not in ("witchware.exe", "hex3lune's witchware.exe", "witchware-dev"),
                "Переместите личные файлы и исходную копию игры за пределы служебной папки: " + name)
        s = path.lstat()
        if s.st_file_attributes & 1024:
            require(rel in ANCHORS or (rel.is_relative_to(KIT / "build")
                    and rel.name in ("exefs", "romfs", "save", "fonts", "nxshader", "pad_art", "romfs_overlay")
                    and any(x in rel.parts for x in ("sessions", "runs", "pairs"))), PROTECTED)
            self.links[rel] = inspect_link(path)
            self.link_ids[rel] = ident(path)
        elif stat.S_ISDIR(s.st_mode):
            require(len(rel.parts) > 1 or name in ROOT_DIRS, PROTECTED)
            lock = self.pins[rel] = ExitStack()
            self.stack.callback(lock.close)
            lock.enter_context(pin(path, "dir"))
            self.dirs[rel] = ident(path)
            for item in path.iterdir():
                self.walk(rel / item.name)
        else:
            require(stat.S_ISREG(s.st_mode) and s.st_ino and (len(rel.parts) > 1 or name in ROOT_FILES))
            self.files[rel] = [s.st_dev, s.st_ino, s.st_birthtime_ns, s.st_size, s.st_mtime_ns, s.st_nlink]

    def targets(self, old, repair=False):
        roots = {self.root}
        if repair and old != self.root:
            roots.add(old)
        if repair and old == self.root:
            for name, suffix in ANCHORS.items():
                target = self.links.get(name)
                if target is not None:
                    require(target.parts[-len(suffix.parts):] == suffix.parts, PROTECTED)
                    roots.add(target.parents[len(suffix.parts) - 1])
            require(len(roots) <= 2, PROTECTED)
        targets = {}
        for rel, absolute in self.links.items():
            matches = [absolute.relative_to(r) for r in roots if absolute.is_relative_to(r)
                       and absolute.relative_to(r) in self.dirs]
            require(len(matches) == 1, PROTECTED)
            value = matches[0]
            if rel in ANCHORS:
                require(value == ANCHORS[rel], PROTECTED)
            else:
                require(value == KIT / "tools/nxshader" or value == GAME / "pad_art"
                        or value.is_relative_to(GAME / "Orbitals_data") or value.is_relative_to(KIT / "build"), PROTECTED)
                require(not rel.is_relative_to(value), PROTECTED)
            targets[rel] = value
        return targets


def junction(path, physical_dir):
    require(not os.path.lexists(path))
    _winapi.CreateJunction(str(physical_dir), str(path))
    require(inspect_link(path) == physical_dir, PROTECTED)


def relink(tree, old):
    targets = tree.targets(old, repair=True)
    # Fix the anchors last so a retry can still infer the old location.
    for i, name in enumerate(sorted(targets, key=lambda n: n in ANCHORS)):
        rel = targets[name]
        path, target = tree.root / name, tree.root / rel
        if tree.links[name] != target:
            # Build the replacement first. Never remove the directory behind the link.
            temp = path.with_name(".junction-" + uuid.uuid4().hex)
            prior = path.with_name(".junction-" + uuid.uuid4().hex)
            junction(temp, target)
            require(inspect_link(path) == tree.links[name])
            path.rename(prior)
            try:
                temp.rename(path)
                require(inspect_link(path) == target)
            except BaseException:
                if not os.path.lexists(path):
                    prior.rename(path)
                raise
            with pin(prior, "link", delete=True) as handle:
                discard(handle)
        report((i + 1) * 99 // len(targets))


class Meter:
    def __init__(self, total, limit):
        self.done = 0
        self.total = max(total, 1)
        self.limit = limit

    def add(self, size):
        self.done += size
        report(min(self.limit, self.done * self.limit // self.total))


def digest(stream, meter, out=None):
    value = hashlib.sha256()
    while chunk := stream.read(1024 * 1024):
        value.update(chunk)
        if out is not None:
            out.write(chunk)
        meter.add(len(chunk))
    return value.hexdigest()


def size(tree):
    return sum({tuple(data[:2]): data[3] for data in tree.files.values()}.values())


def copy_files(old, new):
    needed = size(old)
    require(shutil.disk_usage(new).free >= needed, "В выбранной папке недостаточно места.")
    links = old.targets(old.root)
    report(2)
    remembered, hashes = {}, {}
    meter = Meter(2 * needed, 98)
    with ExitStack() as locks:
        for rel in old.dirs:
            directory = new / rel
            directory.mkdir()
            locks.enter_context(pin(directory, "dir"))
        for rel, data in old.files.items():
            src, dst = old.root / rel, new / rel
            key = tuple(data[:2])
            with pin(src, "file") as current:
                require(stamp(src) == data[:5])
                if key in remembered:
                    first = remembered[key]
                    with pin(new / first, "file"):
                        os.link(new / first, dst)
                    hashes[str(rel)] = hashes[str(first)]
                    continue
                with dst.open("xb") as out:
                    expected = digest(current, meter, out)
                    out.flush()
                    stamp_win = c.c_uint64(data[4] // 100 + 116444736000000000)
                    check(mtime(msvcrt.get_osfhandle(out.fileno()), None, None, c.byref(stamp_win)))
                require(stamp(src) == data[:5])
            with pin(dst, "file") as stored:
                require(digest(stored, meter) == expected, "Ошибка проверки SHA-256: " + dst.name)
            remembered[key] = rel
            hashes[str(rel)] = expected
        for rel, target in links.items():
            junction(new / rel, new / target)
        saved = Tree(locks, new)
        report(99)
        require(saved.targets(new) == links and old.dirs.keys() == saved.dirs.keys()
                and old.files.keys() == saved.files.keys())
        for rel, data in old.files.items():
            require(data[3:] == saved.files[rel][3:])
        receipt = {"source": inventory(old), "target": inventory(saved), "sha256": hashes}
        payload = json.dumps(receipt, ensure_ascii=False, separators=(",", ":")).encode()
        sealed = protected(zlib.compress(payload, 1), True)
        with (new / RECEIPT).open("xb") as f:
            f.write(sealed)
            f.flush()
            os.fsync(f.fileno())


def inventory(tree):
    # Bind every physical file identity, length, creation and modification time
    # without duplicating hundreds of thousands of records in the receipt.
    value = hashlib.sha256()
    def add(*row):
        value.update(json.dumps(row, ensure_ascii=False, separators=(",", ":")).encode() + b"\n")
    add("root", os.path.normcase(tree.root), ident(tree.root))
    for name in sorted(tree.dirs):
        add("dir", str(name), tree.dirs[name])
    for name in sorted(tree.links):
        add("link", str(name), tree.link_ids[name], str(tree.links[name]))
    for name in sorted(tree.files):
        add("file", str(name), tree.files[name])
    return value.hexdigest()


def cleanup(old, saved):
    # The receipt is authenticated for this Windows user. It is compared against a
    # fresh inventory. No path read from the receipt is EVER used as a deletion target.
    with pin(saved.root / RECEIPT, "file", delete=True) as f:
        require(os.fstat(f.fileno()).st_size <= 96 * 1024 * 1024, CHANGED)
        receipt = json.loads(zlib.decompress(protected(f.read(), False)))
        report(2)
        require(inventory(old) == receipt["source"] and inventory(saved) == receipt["target"])
        links = old.targets(old.root)
        require(links == saved.targets(saved.root))
        hashes = receipt["sha256"]
        require(set(hashes) == set(map(str, old.files)))
        # Do the entire preflight before marking ANYTHING for deletion. Holding
        # directory handles prevents an ancestor from being replaced with a junction.
        meter = Meter(2 * size(old), 80)
        seen = set()
        for rel, data in old.files.items():
            src, dst = old.root / rel, saved.root / rel
            key = tuple(data[:2])
            with pin(src, "file", delete=True) as a, pin(dst, "file") as b:
                require(stamp(src) == data[:5] and stamp(dst) == saved.files[rel][:5])
                if key not in seen:
                    require(digest(a, meter) == hashes[str(rel)] == digest(b, meter))
                    seen.add(key)
        for rel in links:
            with pin(old.root / rel, "link", delete=True):
                pass
        for rel in links:
            src, dst = old.root / rel, saved.root / rel
            require(inspect_link(src) == old.links[rel] and inspect_link(dst) == saved.links[rel])
            with pin(src, "link", delete=True) as h:
                require(ident(src) == old.link_ids[rel])
                discard(h)
        # Named source and destination entries must still be the verified files.
        for i, (rel, data) in enumerate(old.files.items()):
            src, dst = old.root / rel, saved.root / rel
            with pin(src, "file", delete=True) as original, pin(dst, "file"):
                require(stamp(src) == data[:5] and stamp(dst) == saved.files[rel][:5])
                discard(msvcrt.get_osfhandle(original.fileno()))
            report(80 + 18 * (i + 1) // len(old.files))
        for rel in reversed(old.dirs):
            src = old.root / rel
            old.pins[rel].close()
            with pin(src, "dir", delete=True) as hand:
                require(ident(src) == old.dirs[rel] and not any(src.iterdir()))
                discard(hand)
        discard(msvcrt.get_osfhandle(f.fileno()))


last = -1


def report(percent):
    global last
    if percent > last:
        print("@move", percent, flush=True)
        last = percent


def run(mode, source, target):
    global last
    last = -1
    report(0)
    syntax(source)
    syntax(target)
    with ExitStack() as stack:
        lock_root(stack, target)
        report(1)
        if mode == "relink":
            relink(Tree(stack, target), source)
        else:
            require(not (source.is_relative_to(target) or target.is_relative_to(source)),
                    "Папки должны быть разными и не должны находиться одна внутри другой.")
            lock_root(stack, source)
            require(ident(source) != ident(target))
            if mode == "copy":
                require(not any(target.iterdir()), "Выберите пустую папку для установки.")
                copy_files(Tree(stack, source), target)
            else:
                require(mode == "cleanup" and os.path.lexists(target / RECEIPT),
                        "Нет подтверждения успешного копирования. Исходные данные сохранены.")
                cleanup(Tree(stack, source), Tree(stack, target))
    report(100)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--target", type=Path, required=True)
    parser.add_argument("--mode", choices=("copy", "relink", "cleanup"), required=True)
    args = parser.parse_args()
    try:
        run(args.mode, args.source, args.target)
        return 0
    except OSError as exc:
        code = getattr(exc, "winerror", None) or exc.errno
        print(CLOSED if code in (5, 32, 33) else "Проверьте доступ к файлам, путь и место на диске. Код Windows: " + str(code))
    except ValueError as exc:
        print(str(exc) if type(exc) is ValueError else CHANGED)
    except Exception:
        print("Не удалось подтвердить целостность файлов. Операция остановлена.")
    return 1


if __name__ == "__main__":
    sys.exit(main())
