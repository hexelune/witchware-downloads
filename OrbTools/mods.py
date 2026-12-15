"""Local data mods for the Orbitals RomFS overlay. No installation scripts or game-file patches."""
import json
import hashlib
import os
from pathlib import Path
import re
import shutil
import stat
import sys
import tempfile
import time
import uuid
import zipfile

ROOT = Path(__file__).absolute().parents[1]
sys.path[:0] = [str(ROOT / "OrbTools"), str(ROOT / "Liftoff-Dev")]
import maintenance as m
from uninstall import _available, _installed, _walk

ALLOWED = {".pak", ".utoc", ".ucas", ".sig", ".bk2", ".bik", ".mp4", ".locres", ".locmeta",
           ".ttf", ".otf", ".uasset", ".uexp", ".ubulk", ".png", ".dds", ".ini"}
PAKS = {".pak", ".utoc", ".ucas", ".sig"}
MAX_BYTES = 16 * 1024**3
MAX_COUNT = 8192
ID = re.compile("[0-9a-f]{32}")


def _path(name):
    parts = m._name(name)
    if len(parts) > 24 or len(name.encode("utf-8")) > 900 or any(len(c.encode("utf-8")) > 220 for c in parts):
        raise ValueError("Слишком длинный путь внутри мода.")
    suffix = Path(parts[-1]).suffix.lower()
    if suffix not in ALLOWED:
        if parts[-1].lower() in {"readme", "readme.md", "readme.txt", "license", "license.txt", "описание.txt"}:
            return None
        raise ValueError("Неподдерживаемый тип файла в моде: " + parts[-1])
    # Permit a single wrapper, with or without an explicit RomFS directory.
    index = next((i for i, part in enumerate(parts[:-1]) if part in ("Engine", "Orbitals")
                  and parts[i+1] in {"Content", "Config", "Saved"}), None)
    if index is None and suffix in PAKS:
        return Path("Orbitals/Content/Paks/~mods") / parts[-1]
    if index is None or index > 4:
        raise ValueError("В моде нужна структура romfs/Orbitals или romfs/Engine.")
    rel = Path(*parts[index:])
    if len(rel.parts) < 3 or rel.parts[1] not in {"Content", "Config", "Saved"}:
        raise ValueError("Неизвестный каталог RomFS: " + str(rel))
    if suffix in PAKS and rel.parts[:3] != ("Orbitals", "Content", "Paks"):
        raise ValueError("Поместите пакеты в Orbitals/Content/Paks.")
    if rel.parts[1] == "Saved" and (suffix != ".ini" or rel.parts[:4] != ("Orbitals","Saved","Config","Switch2")):
        raise ValueError("В Saved допускаются только настройки игры Switch2.")
    if suffix == ".ini" and rel.parts[1] not in {"Config", "Saved"}:
        raise ValueError("INI вне каталога настроек игры.")
    return rel


def _inputs(source):
    if source.is_dir():
        # Keep the directory traversal single-pass. Zero means no known total.
        for path in _walk(source):
            yield path.relative_to(source).as_posix(), path.stat().st_size, 0, lambda: path.open("rb")
    elif source.suffix.lower() == ".pak":
        length = source.stat().st_size
        yield source.name, length, length, lambda: source.open("rb")
    elif source.suffix.lower() == ".zip":
        with zipfile.ZipFile(source) as archive:
            items = archive.infolist()
            if len(items) > MAX_COUNT * 2:
                raise ValueError("В ZIP слишком много файлов.")
            # Use only extractable file sizes in the progress denominator.
            # The existing checks below still validate every entry.
            total = sum(e.file_size for e in items if not e.is_dir() and Path(e.filename).suffix.lower() in ALLOWED)
            for entry in items:
                mode = stat.S_IFMT(entry.external_attr >> 16)
                if (entry.flag_bits & 1 or mode not in (0, stat.S_IFREG, stat.S_IFDIR)
                        or entry.orig_filename != entry.filename or entry.external_attr & 0x400):
                    raise ValueError("В ZIP есть ссылки, шифрование или недопустимые имена.")
                if entry.is_dir():
                    m._name(entry.filename[:-1])
                    continue
                yield entry.filename, entry.file_size, total, lambda: archive.open(entry)
    else:
        raise ValueError("Выберите ZIP, файл PAK или папку RomFS.")


def _write(source, stage, progress=None):
    size, seen, packages = 0, set(), set()
    free = shutil.disk_usage(stage).free
    percent = 0
    next_report = 0.
    for name, length, total, reader in _inputs(source):
        rel = _path(name)
        if rel is None:
            continue
        if rel in seen:
            raise ValueError("Дублирующийся путь в моде: " + str(rel))
        seen.add(rel)
        size += length
        if len(seen) > MAX_COUNT or size > MAX_BYTES or length <= 0:
            raise ValueError("В моде есть пустые файлы или превышен лимит 8192 файлов / 16 ГиБ.")
        if size > free:
            raise ValueError("Не хватает места для установки мода.")
        dest = m._local(stage / "romfs" / rel)
        if not dest.is_relative_to(stage / "romfs"):
            raise ValueError("Недопустимый путь внутри мода.")
        dest.parent.mkdir(parents=True, exist_ok=True)
        with reader() as src, dest.open("xb") as out:
            remaining = length
            while remaining:
                data = src.read(min(remaining, 1024 * 1024))
                if not data:
                    raise ValueError("Обрыв данных в моде.")
                out.write(data)
                remaining -= len(data)
                if progress and total:
                    written = (size - remaining) * 100 // total
                    # Completion is confirmed by the catalog after validation and activation.
                    if percent < written < 100:
                        percent = written
                        progress("percent", percent)
            if src.read(1):
                raise ValueError("Неверный размер файла мода.")
        if rel.suffix.lower() in PAKS:
            packages.add(rel)
        if rel.suffix.lower() == ".pak":
            with dest.open("rb") as file:
                file.seek(max(0, length-65536))
                if b"\xe1\x12\x6f\x5a" not in file.read():
                    raise ValueError("Не найдена сигнатура Unreal PAK: " + rel.name)
        if progress and not total and time.monotonic() >= next_report:
            progress("files", len(seen))
            next_report = time.monotonic() + .25
    if not seen:
        raise ValueError("В выбранном моде нет поддерживаемых файлов игры.")
    for p in packages:
        if p.suffix.lower() == ".utoc" and p.with_suffix(".ucas") not in packages:
            raise ValueError("К UTOC не приложен UCAS с тем же именем.")
        if p.suffix.lower() == ".ucas" and p.with_suffix(".utoc") not in packages:
            raise ValueError("К UCAS не приложен UTOC с тем же именем.")


def _entries(mod, overlay):
    title = m._local(mod / "name.txt")
    if not title.is_file() or title.stat().st_size > 1024 or {x.name for x in mod.iterdir()} != {"romfs", "name.txt"}:
        raise ValueError("Повреждена папка мода " + mod.name)
    name = title.read_text("utf-8").strip()
    if not name or len(name)>128 or any(ord(c)<32 for c in name):
        raise ValueError("Недопустимое имя мода.")
    pairs = []
    size = 0
    for src in _walk(mod / "romfs"):
        rel = src.relative_to(mod / "romfs")
        if _path(rel.as_posix()) != rel:
            raise ValueError("Проверьте содержимое папки мода " + name)
        dest = m._local(overlay / rel)
        size += src.stat().st_size
        pairs.append((src, dest, dest.is_file() and src.samefile(dest)))
    if not pairs:
        raise ValueError("В папке мода нет файлов: " + name)
    return dict(id=mod.name, name=name, size=size, enabled=any(p[2] for p in pairs)), pairs


def _toggle(pairs, on, overlay):
    if on:
        for _, dst, linked in pairs:
            if not linked and dst.exists():
                raise ValueError("Этот файл уже занят. Отключите конфликтующий мод: " + str(dst.relative_to(overlay)))
    changed = []
    try:
        for src, dst, linked in pairs:
            if linked == on:
                continue
            if on:
                dst.parent.mkdir(parents=True, exist_ok=True)
                os.link(m._local(src), m._local(dst))
            elif m._local(dst).samefile(src):
                dst.unlink()
            else:
                raise ValueError("Файл мода изменился. Обновите список.")
            changed.append((src, dst))
    except BaseException:
        for src, dst in reversed(changed):
            if on:
                if dst.is_file() and dst.samefile(src):
                    dst.unlink()
            else:
                os.link(src, dst)
        raise
    if not on:
        for _, dst in changed:
            parent = dst.parent
            while parent != overlay and parent.is_relative_to(overlay):
                try:
                    parent.rmdir()
                except OSError:
                    break
                parent = parent.parent


def _catalog(store, overlay):
    if not store.is_dir():
        return []
    out = []
    for mod in store.iterdir():
        if ID.fullmatch(mod.name):
            item, _ = _entries(m._local(mod), overlay)
            out.append(item)
    return sorted(out, key=lambda row: (row["name"].casefold(), row["id"]))


def _add(source, game, store, overlay, progress=None):
    if not source.is_absolute():
        raise ValueError("Выберите локальный мод.")
    source = m._local(source)
    if (source.is_relative_to(game) or store.is_relative_to(source)
            or not (source.is_file() or source.is_dir())):
        raise ValueError("Выберите файл или папку вне установленной игры.")
    target = store / uuid.uuid4().hex
    with tempfile.TemporaryDirectory(dir=store, prefix=".import-") as work:
        stage = Path(work) / "data"
        stage.mkdir()
        _write(source, stage, progress)
        name = source.name if source.is_dir() else source.stem
        (stage/"name.txt").write_text(name[:128], encoding="utf-8")
        _entries(stage, overlay)
        stage.rename(target)
        try:
            _, pairs = _entries(target, overlay)
            _toggle(pairs, True, overlay)
        except BaseException:
            target.rename(stage)
            raise


def manage(root, action, value=None, *, progress=None):
    root = m._local(root)
    game = _installed(root)
    store = m._local(game / "Witchware_mods")
    overlay = m._local(game / "Orbitals_data/romfs_overlay")
    if action == "list":
        return _catalog(store, overlay)
    if (not m._local(game / "Orbitals_data/romfs").is_dir()
            or (game / "Orbitals_data/romfs.bin").exists()):
        raise ValueError("Для модов нужна установленная игра с распакованным RomFS.")
    with m._lock(root):
        _available(game / "Orbitals.exe")
        store.mkdir(exist_ok=True)
        if action == "add":
            _add(Path(value), game, store, overlay, progress)
        elif action in {"enable","disable","remove"}:
            if not ID.fullmatch(value or ""):
                raise ValueError("Выберите мод из списка.")
            mod = m._local(store / value)
            _, pairs = _entries(mod, overlay)
            _toggle(pairs, action == "enable", overlay)
            if action == "remove":
                for src, _, _ in pairs:
                    m._local(src).unlink()
                (mod / "name.txt").unlink()
                for folder, _, _ in os.walk(mod, topdown=False):
                    m._local(folder).rmdir()
        elif action != "folder":
            raise ValueError("Неизвестное действие.")
        return _catalog(store, overlay)


def network_digest(game):
    """Fingerprint active data only, once before pairing. Do not send local paths or filenames."""
    overlay = m._local(game / "Orbitals_data/romfs_overlay")
    if not overlay.is_dir():
        return None
    h = hashlib.sha256()
    files = sorted(_walk(overlay), key=lambda p:p.relative_to(overlay).as_posix())
    for path in files:
        h.update(path.relative_to(overlay).as_posix().encode("utf-8")+b"\0")
        with path.open("rb") as f:
            h.update(hashlib.file_digest(f, "sha256").digest())
    return h.digest() if files else None


if __name__ == "__main__":
    def report(unit, value):
        # stdout is reserved for the catalog. No source names on the progress channel.
        print(f"@mod {unit} {value}", file=sys.stderr, flush=True)

    try:
        if not 2 <= len(sys.argv) <= 3:
            raise ValueError("Ожидалось действие с модом.")
        result = manage(ROOT, sys.argv[1], sys.argv[2] if len(sys.argv)==3 else None, progress=report)
        print(json.dumps(result, ensure_ascii=False))
    except (OSError, ValueError, RuntimeError, zipfile.BadZipFile, EOFError, TypeError) as err:
        print(str(err))
        sys.exit(1)
