"""Local saves and maintenance for the Orbitals PC launcher. Standard library only.

The launching executable supplies the SHA-256 of its own embedded Kit.zip.
Neither that checksum nor the inventory authenticates an unknown executable.
No archive member is executed. The launcher serializes in-process calls through
its instance lock. Standalone commands take the same lock themselves.
"""
import argparse
from contextlib import contextmanager, nullcontext
from datetime import datetime
import hashlib
import io
import json
import os
from pathlib import Path
import re
import shutil
import stat
import tempfile
import uuid
import zipfile
import zlib

MANIFEST = "OrbTools/kit.manifest.json"
RUNTIME = "Liftoff-Dev/bin/runtime_win64_win32.exe"
GAME = "Liftoff-Dev/games/Orbitals"
EXE = GAME + "/Orbitals.exe"
SDL = GAME + "/SDL3.dll"
SDL_PACKAGE = "OrbTools/redist/SDL3-3.4.16-win32-x64.zip"
SDL_SIGNATURE = [2844160, "1f98969319302a100931f4385e5918a0bd53ab07773040682d22e7edb54858c0"]
SAVES = "Orbitals_data/save"
BACKUPS = "Orbitals_backups"
COMPONENTS = "Orbitals_components"
COMPONENT_INDEX = "orbitals-components.json"
TRIAL = COMPONENTS + "/.witchware-update.json"
UPDATE_ZIP = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}-[0-9]{6}_update\.zip")
INDEX = "orbitals-save.json"
SAVE_KINDS = {"user", "system", "device", "bcat", "cache", "temp"}
SAVE_NAMES = {"autosave", "orbinputusersettings", "profilesave", "sharedgamesettings"}
MAX_SAVE = 512 * 1024 * 1024
MAX_FILES = 4096
KEEP_AUTO = 20
STAMP = "%Y-%m-%d_%H-%M-%S-%f"
SNAPSHOT = re.compile(r"\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d-\d{6}_(auto|manual|before-restore)\.zip")
HEX = re.compile(r"[0-9a-f]{64}")
BROKEN = (OSError, ValueError, RuntimeError, zipfile.BadZipFile, zlib.error, EOFError)


def _local(path):
    """Do not follow a junction, symlink, remote share or reparse point."""
    path = Path(os.path.abspath(path))
    if str(path).startswith(("\\\\", "//")):
        raise ValueError("Выберите локальную папку без сетевых ссылок.")
    if os.name == "nt":
        import ctypes
        if ctypes.windll.kernel32.GetDriveTypeW(path.anchor) == 4:
            raise ValueError("Папка находится на сетевом диске.")
    for parent in (*reversed(path.parents), path):
        try:
            info = parent.lstat()
        except FileNotFoundError:
            break
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & 0x400:
            raise ValueError(f"Путь «{parent}» ведёт через ссылку.")
    return path


def _name(name):
    parts = name.split("/")
    if any(not p or p[-1] in " ." or re.search(r'[<>:"\\|?*\x00-\x1f]', p)
           or re.fullmatch(r"(?i)(con|aux|nul|prn|com[0-9¹²³]|lpt[0-9¹²³])", p.split(".")[0].rstrip())
           for p in parts):
        raise ValueError(f"В архиве недопустимый путь «{name}».")
    return parts


def _copy(stream, dest=None):
    sha = hashlib.sha256()
    length = 0
    while chunk := stream.read(1024 * 1024):
        length += len(chunk)
        sha.update(chunk)
        if dest is not None:
            dest.write(chunk)
    return [length, sha.hexdigest()]


def _digest(path):
    try:
        with path.open("rb") as stream:
            return _copy(stream)
    except FileNotFoundError:
        return None


def _entries(z):
    names = {}
    for info in z.infolist():
        name = info.filename
        key = name.casefold()
        _name(name)
        if (key in names or info.orig_filename != name or info.flag_bits & 1
                or stat.S_ISLNK(info.external_attr >> 16)):
            raise ValueError(f"Запись «{name}» в архиве повторяется или имеет неподдерживаемый тип.")
        names[key] = name
    return set(names.values())


def _encode(files, **extra):
    return (json.dumps(dict(schema=1, files=files, **extra), sort_keys=True,
                       separators=(",", ":"), ensure_ascii=False) + "\n").encode("utf-8")


def _decode(raw):
    data = json.loads(raw.decode("utf-8"))
    if not isinstance(data, dict) or data.get("schema") != 1 or not isinstance(data.get("files"), dict):
        raise ValueError("Неподдерживаемый формат списка файлов.")
    for entry in data["files"].values():
        if not (isinstance(entry, list) and len(entry) == 2 and type(entry[0]) is int and entry[0] >= 0
                and isinstance(entry[1], str) and HEX.fullmatch(entry[1])):
            raise ValueError("Некорректная контрольная сумма.")
    return data


def _inventory(z, index):
    names = _entries(z)
    if index not in names or z.getinfo(index).file_size > 4 * 1024 * 1024:
        raise ValueError("В архиве отсутствует корректный список файлов.")
    data = _decode(z.read(index))
    files = data["files"]
    if names != set(files) | {index} or index in files or not files:
        raise ValueError("Содержимое архива отличается от списка файлов.")
    for name, (size, _) in files.items():
        if z.getinfo(name).file_size != size:
            raise ValueError(f"Размер файла «{name}» отличается от ожидаемого.")
    return data


def _unpack(z, name, signature, dest=None):
    with z.open(name) as src, dest.open("xb") if dest else nullcontext() as out:
        if _copy(src, out) != signature:
            raise ValueError(f"Не совпадает SHA-256 файла «{name}».")


def _save_name(name):
    parts = _name(name)
    if len(parts) < 2 or parts[0] not in SAVE_KINDS:
        raise ValueError(f"Неизвестный путь сохранения «{name}».")


def _catalog(folder):
    files, total = {}, 0
    if not _local(folder).exists():
        return files
    pending = [folder]
    while pending:
        for path in pending.pop().iterdir():
            path = _local(path)
            if path.is_dir():
                pending.append(path)
                continue
            name = path.relative_to(folder).as_posix()
            _save_name(name)
            info = path.stat()
            total += info.st_size
            if not stat.S_ISREG(info.st_mode) or total > MAX_SAVE or len(files) >= MAX_FILES:
                raise ValueError("Неподдерживаемый размер или тип сохранения.")
            signature = _digest(path)
            if not signature or signature[0] != info.st_size:
                raise ValueError("Игра изменила сохранения. Закройте её и повторите.")
            files[name] = signature
    return files


def _save_count(emit, done, total):
    # Each iteration reports the previous successful file. Reserve N/N for
    # the committed operation, and bound UI traffic for large snapshots.
    if done and done * 100 // total == (done - 1) * 100 // total:
        return
    message = f"@save-count {done} {total}"
    if emit is print:
        print(message, flush=True)
    else:
        emit(message)


class _DamagedProfile(ValueError):
    """The backup must not replace a known-good automatic snapshot."""


def _read_save(path, stage=None, progress=None):
    with zipfile.ZipFile(_local(path)) as z:
        data = _inventory(z, INDEX)
        files = data["files"]
        if (data.get("game") != "Orbitals" or data.get("kind") not in ("manual", "auto", "before-restore")
                or len(files) > MAX_FILES or sum(x[0] for x in files.values()) > MAX_SAVE):
            raise ValueError("Недопустимый архив сохранений Orbitals.")
        for done, (name, signature) in enumerate(files.items()):
            if progress is not None:
                _save_count(progress, done, len(files))
            _save_name(name)
            target = stage / name if stage is not None else None
            if target:
                target.parent.mkdir(parents=True, exist_ok=True)
            _unpack(z, name, signature, target)
            # Keep even damaged originals for salvage before replacing a profile.
            # All regular snapshots and every restore must pass the same check.
            if (target or data["kind"] != "before-restore") and Path(name).name.lower() in SAVE_NAMES:
                with z.open(name) as stream:
                    if stream.read(4) != b"GVAS":
                        raise _DamagedProfile("Повреждено сохранение " + Path(name).name + ".")
            if target:
                # SaveDesk shows the checkpoint's time, not the time of extraction.
                try:
                    stamp = datetime(*z.getinfo(name).date_time).timestamp()
                    os.utime(target, (target.stat().st_atime, stamp))
                except (ValueError, OverflowError, OSError):
                    pass  # A missing or invalid legacy ZIP timestamp is non-fatal.
    return data


def snapshots(game):
    """Return launcher snapshots newest first. The restore step verifies the archive again."""
    folder = _local(Path(game) / BACKUPS)
    if not folder.exists():
        return []
    return sorted((p for p in folder.iterdir() if SNAPSHOT.fullmatch(p.name)
                   and _local(p).is_file()), reverse=True)


def _snapshot(game, files, kind, emit):
    if not files:
        return None
    folder = _local(game / BACKUPS)
    folder.mkdir(exist_ok=True)
    autos = [p for p in snapshots(game) if p.name.endswith("_auto.zip")] if kind == "auto" else []
    if autos:
        try:
            if _read_save(autos[0])["files"] == files:
                return autos[0]
        except BROKEN:
            emit("Последняя автокопия повреждена. Сохраняю новую отдельно.")
    dest = folder / (datetime.now().strftime(STAMP) + "_" + kind + ".zip")
    with tempfile.TemporaryDirectory(dir=folder, prefix=".copy-") as temp:
        part = Path(temp) / "backup.zip"
        with zipfile.ZipFile(part, "x", zipfile.ZIP_DEFLATED) as z:
            for done, name in enumerate(sorted(files)):
                if kind == "manual":
                    _save_count(emit, done, len(files))
                z.write(_local(game / SAVES / name), name)
            z.writestr(INDEX, _encode(files, game="Orbitals", kind=kind))
        if _read_save(part)["files"] != files or dest.exists():
            raise ValueError("Не удалось проверить резервную копию.")
        part.rename(dest)
    if kind == "manual":
        _save_count(emit, len(files), len(files))
    emit("Резервная копия сохранений  " + dest.name)
    for old in autos[KEEP_AUTO-1:]:
        try:
            if _read_save(old)["kind"] == "auto":
                old.unlink()
        except BROKEN:
            emit("Старая копия оставлена без изменений  " + old.name)
    return dest


def backup(game, emit=print, automatic=True, *, require_user=False):
    """Back up all save namespaces, keeping the 20 most recent distinct automatic snapshots."""
    game = _local(game)
    if require_user and not _local(game / SAVES / "user").is_dir():
        return None
    files = _catalog(game / SAVES)
    if require_user and not any(name.startswith("user/") for name in files):
        return None
    if not files and not automatic:
        emit("Сохранений пока нет. Сначала запустите игру.")
    try:
        return _snapshot(game, files, "auto" if automatic else "manual", emit)
    except _DamagedProfile as exc:
        if not automatic or require_user:
            raise
        emit(f"{exc} Автокопия пропущена. Предыдущие копии сохранены.")
        return None
    except (zipfile.BadZipFile, zlib.error, EOFError) as exc:
        raise ValueError("Не удалось проверить новую резервную копию. Сохранения не изменены.") from exc


def restore(game, source, emit=print):
    """Verify before touching progress. Return the backup of the replaced progress, if any."""
    game = _local(game)
    current = _local(game / SAVES)
    if not current.parent.is_dir():
        raise ValueError("Данные игры не установлены.")
    with tempfile.TemporaryDirectory(dir=current.parent, prefix=".restore-") as temp:
        stage = Path(temp) / "save"
        stage.mkdir()
        expected = _read_save(source, stage, progress=emit)["files"]
        if _catalog(stage) != expected:
            raise ValueError("Проверка распакованной копии не пройдена.")
        before = _catalog(current)
        saved = _snapshot(game, before, "before-restore", emit)
        # Keep the old directory outside temporary cleanup, even if rollback itself fails.
        old = current.with_name(".previous-" + uuid.uuid4().hex)
        moved = current.exists()
        if moved:
            current.rename(old)
        try:
            if moved and _catalog(old) != before:
                raise ValueError("Сохранения изменились. Закройте игру и повторите.")
            stage.rename(current)
        except BaseException:
            if moved:
                old.rename(current)
            raise
        if moved:
            try:
                shutil.rmtree(old)
            except OSError:
                emit("Предыдущая папка сохранений оставлена в " + str(old))
    _save_count(emit, len(expected), len(expected))
    emit("Сохранения восстановлены из " + Path(source).name)
    return saved


def _component(name):
    """Only kit-owned trees can be updated. Game files are never archive destinations."""
    parts = _name(name)
    if len(parts) < 2 or parts[0] not in ("Liftoff-Dev", "OrbTools"):
        raise ValueError(f"Неизвестный компонент «{name}».")
    if parts[0] == "Liftoff-Dev":
        if (parts[1].casefold() in {"games", "build", "portable-data", "gcc", "python", ".git", "bin"}
                and name != RUNTIME):
            raise ValueError(f"Путь «{name}» не относится к комплекту.")
    elif len(parts) > 2 and parts[1] not in {"redist", "rtc", "art"}:
        raise ValueError(f"Неизвестный каталог компонентов «{name}».")
    if name.casefold() == MANIFEST.casefold() or Path(name).suffix.lower() in {".nup", ".nca", ".xci"}:
        raise ValueError(f"Недопустимый компонент «{name}».")


def add_manifest(z):
    """Call once after adding all ordinary files to the open Kit.zip."""
    files = {}
    for name in sorted(_entries(z)):
        _component(name)
        with z.open(name) as stream:
            files[name] = _copy(stream)
    if not files:
        raise ValueError("Комплект пуст.")
    content = _encode(files)
    z.writestr(MANIFEST, content)
    return hashlib.sha256(content).hexdigest()


def _previous(path):
    if not path.is_file() or path.stat().st_size > 4 * 1024 * 1024:
        return {}
    try:
        return _decode(path.read_bytes())["files"]
    except (ValueError, RecursionError):
        return {}


def _trial(root):
    """Only recognize a bounded receipt belonging to this launcher."""
    path = _local(root / TRIAL)
    if not path.exists():
        return None
    if path.is_file() and path.stat().st_size <= 1024:
        data = json.loads(path.read_bytes())
        if (isinstance(data, dict) and data.get("schema") == 1
                and data.get("state") in ("pending", "blocked")
                and set(data) == {"schema", "state", "previous", "candidate", "archive", "sha256"}
                and isinstance(data["archive"], str) and UPDATE_ZIP.fullmatch(data["archive"])
                and all(isinstance(data[k], str) and HEX.fullmatch(data[k])
                        for k in ("previous", "candidate", "sha256"))):
            return data
    raise ValueError("Повреждена запись о последнем обновлении компонентов.")


def _write_trial(root, scratch, record):
    _trial(root)  # Do not replace an unrelated file at the reserved name.
    dest = _local(root / TRIAL)
    if record is None:
        dest.unlink(missing_ok=True)
    else:
        part = scratch / ("receipt-" + uuid.uuid4().hex)
        part.write_text(json.dumps(record, sort_keys=True), encoding="ascii")
        part.replace(dest)


def _preserve(root, changes, scratch, action):
    replaced = {name: old for name, old, _, _ in changes if old is not None}
    if not replaced:
        return None
    directory = _local(root / COMPONENTS)
    directory.mkdir(exist_ok=True)
    dest = directory / (datetime.now().strftime(STAMP) + "_" + action + ".zip")
    part = scratch / "old.zip"
    with zipfile.ZipFile(part, "x", zipfile.ZIP_DEFLATED) as z:
        for name in replaced:
            z.write(_local(root / name), name)
        added = [name for name, old, _, _ in changes if old is None]
        z.writestr(COMPONENT_INDEX, _encode(replaced, added=added))
    with zipfile.ZipFile(part) as z:
        for name, signature in replaced.items():
            _unpack(z, name, signature)
    if dest.exists():
        raise ValueError("Имя резервной копии занято.")
    part.rename(dest)
    return dest


def _verify_applied(root, expected):
    # Check the final state as a whole, including files installed before the
    # manifest and unchanged dependencies. Never rewrite a local source edit.
    for name, signature in expected.items():
        if _digest(_local(root / name)) != signature:
            raise ValueError(f"Итоговая проверка файла «{name}» не пройдена.")


def _apply(root, changes, scratch, action, emit, expected=None, previous=None):
    archive = _preserve(root, changes, scratch, action)
    if archive:
        emit("Предыдущие версии файлов сохранены в " + str(archive))
    record = None
    if action == "update" and previous and archive:
        for name, old, new, _ in changes:
            if name == MANIFEST and old:
                record = dict(schema=1, state="pending", previous=old[1], candidate=new[1],
                              archive=archive.name, sha256=_digest(_local(archive))[1])
                break
    installed = []
    try:
        for change in changes:
            name, old, new, part = change
            dest = _local(root / name)
            if _digest(dest) != old:
                raise ValueError(f"Файл «{name}» изменился во время проверки.")
            dest.parent.mkdir(parents=True, exist_ok=True)
            if new is None:  # Remove only a verified file introduced by this update.
                dest.unlink()
            elif old is None:
                # On Windows rename refuses to overwrite a file created since the check.
                part.rename(dest)
            else:
                part.replace(dest)
            installed.append(change)
            if _digest(_local(dest)) != new:
                raise ValueError(f"Не удалось проверить записанный файл «{name}».")
        if expected is not None:
            _verify_applied(root, expected)
        if action in ("update", "repair", "recover"):
            _write_trial(root, scratch, record)
    except BaseException as exc:
        failed = []
        for name, old, new, part in reversed(installed):
            try:
                dest = _local(root / name)
                if _digest(dest) != new:
                    raise ValueError(name)
                if old is None:
                    dest.unlink()
                else:
                    with zipfile.ZipFile(archive) as z:
                        _unpack(z, name, old, part)
                    if _digest(_local(dest)) != new:
                        raise ValueError(name)
                    if new is None:
                        part.rename(dest)
                    else:
                        part.replace(dest)
                if _digest(_local(dest)) != old:
                    raise ValueError(name)
            except BROKEN:
                failed.append(name)
        if failed:
            raise ValueError("Не удалось вернуть предыдущие версии файлов " + ", ".join(failed[:5])
                             + ". Запустите восстановление компонентов.") from exc
        if record and installed:
            _write_trial(root, scratch, dict(record, state="blocked"))
            emit("Обновление прервано. Возвращены прежние компоненты. Сохранения не изменены.")
        raise


def _undo_update(root, record, scratch, emit):
    """Prepare a reverse transaction from the exact previous and installed kits."""
    manifest = _local(root / MANIFEST)
    if manifest.stat().st_size > 4 * 1024 * 1024:
        raise ValueError("Повреждён список установленных компонентов.")
    raw = manifest.read_bytes()
    if hashlib.sha256(raw).hexdigest() != record["candidate"]:
        raise ValueError("После обновления состав комплекта изменился.")
    current = _decode(raw)["files"]
    archive = _local(root / COMPONENTS / record["archive"])
    with archive.open("rb") as stream:
        if _copy(stream)[1] != record["sha256"]:
            raise ValueError("Не совпадает контрольная сумма копии прежнего комплекта.")
        stream.seek(0)
        with zipfile.ZipFile(stream) as z:
            data = _inventory(z, COMPONENT_INDEX)
            saved, added = data["files"], data.get("added")
            old_index = saved.get(MANIFEST)
            if (not old_index or old_index[0] > 4 * 1024 * 1024 or old_index[1] != record["previous"]
                    or not isinstance(added, list) or not all(isinstance(n, str) for n in added)
                    or len({n.casefold() for n in [*saved, *added]}) != len(saved) + len(added)):
                raise ValueError("Не удалось подтвердить состав прежнего комплекта.")
            previous = _decode(z.read(MANIFEST))["files"]
            # Never accept arbitrary destinations from a backup. Game data,
            # profiles, the generated code module and mods are not kit members.
            changes = []
            for name in [*(n for n in saved if n != MANIFEST), *added, MANIFEST]:
                old = saved.get(name)
                if name == MANIFEST:
                    new, prior = [len(raw), record["candidate"]], old_index
                elif name == SDL and SDL_PACKAGE in current:
                    new, prior = SDL_SIGNATURE, SDL_SIGNATURE if SDL_PACKAGE in previous else None
                else:
                    key = RUNTIME if name == EXE else name
                    _component(key)
                    new, prior = current.get(key), previous.get(key)
                # An added member must be absent in the previous inventory.
                # An edited receipt may not label an existing file as disposable.
                if (not new or prior != old or old == new
                        or _digest(_local(root / name)) != new):
                    raise ValueError(f"Файл «{name}» изменён. Автоматический откат отменён.")
                part = scratch / str(len(changes))
                if old is not None:
                    _unpack(z, name, old, part)
                changes.append((name, new, old, part))
    _apply(root, changes, scratch, "rollback", emit,
           {name: old for name, _, old, _ in changes})


def finish_launch(root, *, early_failure=False, emit=print):
    """Consume the first actual game process's outcome under the launcher's lock.

    Lobby and setup errors are not launches. Never re-launch the game here.
    """
    try:
        root = _local(root)
        record = _trial(root)
        if not record or record["state"] != "pending":
            return False
        if not early_failure:
            _write_trial(root, None, None)
            return False
        with tempfile.TemporaryDirectory(dir=root, prefix=".rollback-") as temp:
            scratch = Path(temp)
            # Consume before doing any work, even if a changed file prevents
            # rollback. Only a matching previous manifest activates the block.
            _write_trial(root, scratch, dict(record, state="blocked"))
            _undo_update(root, record, scratch, emit)
        emit("Возвращены предыдущие компоненты. Сохранения не изменены. Запустите игру ещё раз.")
        return True
    except BROKEN as exc:
        emit("Проверка обновления компонентов не завершена. " + str(exc))
        return False


def _known_install(root, files):
    # A launcher may have stopped before its final manifest write. Require content
    # from both trees in that case, never infer ownership from a directory name.
    def matches(name):
        return name in files and _digest(_local(root / name)) == files[name]

    return matches(MANIFEST) or (
        any(matches(n) for n in ("Liftoff-Dev/tools/bootstrap-python.ps1", "Liftoff-Dev/NOTICE.txt", RUNTIME))
        and any(matches(n) for n in ("OrbTools/art/hex3lune.png", "OrbTools/redist/python.nupkg",
                                     "OrbTools/maintenance.py", "OrbTools/kit-files.txt")))


def _incomplete(z, name, old):
    # A shorter user edit isn't necessarily a partial write. Require an exact prefix.
    if old[0] >= z.getinfo(name).file_size:
        return False
    with z.open(name) as stream:
        return hashlib.sha256(stream.read(old[0])).hexdigest() == old[1]


def _manage(root, z, action, scratch, emit):
    files = _inventory(z, MANIFEST)["files"]
    for name in files:
        _component(name)
    previous = _previous(_local(root / MANIFEST))
    # A portable source kit might not have a compiled game. Never fabricate one.
    targets = {name: name for name in files}
    published = (_local(root / GAME / "Orbitals_code.dll").is_file() and
                 _local(root / GAME / "Orbitals_data/exefs/main").is_file())
    if (action != "recover" or published) and RUNTIME in files and (_local(root / EXE).is_file()
                             or _local(root / GAME / "Orbitals_code.dll").is_file()):
        targets[EXE] = RUNTIME
        if SDL_PACKAGE in files:
            targets[SDL] = SDL
            files[SDL] = SDL_SIGNATURE
    raw = z.read(MANIFEST)
    files[MANIFEST] = [len(raw), hashlib.sha256(raw).hexdigest()]
    targets[MANIFEST] = MANIFEST  # the installed version changes last
    if action == "update":
        trial = _trial(root)
        if trial and trial["state"] == "blocked" and trial["candidate"] == files[MANIFEST][1]:
            installed = _digest(_local(root / MANIFEST))
            if installed and installed[1] == trial["previous"]:
                emit("Оставлен прежний комплект. Повторить обновление можно через восстановление компонентов.")
                return 0
    recovering = action == "recover"
    known = recovering and _known_install(root, files)
    changes, different, modified, unknown = [], [], [], []
    for i, (name, member) in enumerate(targets.items()):
        dest = _local(root / name)
        old, new = _digest(dest), files[member]
        part = None
        if old != new:
            different.append(name)
            binary = dest.suffix.lower() in {".dll", ".exe", ".zip", ".nupkg", ".conda", ".wwpack", ".xz", ".so", ".a", ".lib"}
            if recovering and old and not (known and (
                    member == MANIFEST or previous.get(member) == old or binary or _incomplete(z, member, old))):
                raise ValueError(f"Файл «{name}» отличается от комплекта. Он оставлен без изменений. "
                                 "Сохраните его отдельно и повторите установку.")
            if action == "update" and old and member != MANIFEST and previous.get(member) != old:
                # Local sources can predate our first inventory. Retain edits until
                # the user explicitly repairs them. Never silently adopt a foreign binary.
                (unknown if binary else modified).append(name)
            elif scratch:
                part = scratch / str(i)
                changes.append((name, old, new, part))
        if member == SDL:
            # Only the pinned DLL inside the offline redistributable can be installed.
            if files[SDL_PACKAGE][0] > 4 * 1024 * 1024:
                raise ValueError("Неверный размер архива SDL.")
            with zipfile.ZipFile(io.BytesIO(z.read(SDL_PACKAGE))) as package:
                if "SDL3.dll" not in _entries(package) or package.getinfo("SDL3.dll").file_size != new[0]:
                    raise ValueError("Не удалось подтвердить SDL3.dll в комплекте.")
                _unpack(package, "SDL3.dll", new, part)
        else:
            _unpack(z, member, new, part)
    if modified:
        emit("Оставлены локальные изменения в " + ", ".join(modified[:5])
             + f". Всего изменённых файлов — {len(modified)}.")
    if unknown:
        raise ValueError("Не удалось подтвердить версии компонентов " + ", ".join(unknown[:5])
                         + ". Автообновление отменено. Выберите восстановление компонентов.")
    if action == "check":
        if different:
            emit("Отсутствуют или отличаются от комплекта " + ", ".join(different[:8])
                 + f". Всего расхождений — {len(different)}.")
        else:
            emit(f"Контрольные суммы всех файлов комплекта совпадают ({len(targets)}).")
    elif changes:
        expected = None
        if action == "update":
            backup(root / GAME, emit=emit, automatic=True, require_user=True)
            expected = {name: files[member] for name, member in targets.items() if name not in modified}
        _apply(root, changes, scratch, action, emit, expected, previous)
        emit(("Восстановлено файлов — " if action == "repair" else "Обновлено файлов — ") + str(len(changes)))
    elif not modified:
        emit("Компоненты комплекта актуальны.")
    return len(different)


def components(root, archive, sha256, action="check", emit=print):
    """Check, explicitly repair, or conservatively update from the launcher's local Kit.zip."""
    if action not in ("check", "repair", "update", "recover"):
        raise ValueError("Неизвестная операция.")
    root = _local(root)
    if not root.is_dir():
        raise ValueError("Не найдена папка установки.")
    with _local(archive).open("rb") as stream:
        if not HEX.fullmatch(sha256.lower()) or _copy(stream)[1] != sha256.lower():
            raise ValueError("Контрольная сумма установочного архива не совпадает. Изменений нет.")
        stream.seek(0)
        with zipfile.ZipFile(stream) as z:
            if action == "check":
                return _manage(root, z, action, None, emit)
            with tempfile.TemporaryDirectory(dir=root, prefix=".kit-") as temp:
                return _manage(root, z, action, Path(temp), emit)


@contextmanager
def _lock(root):
    # Match launcher.core.instance_lock without importing from a damaged installation.
    path = _local(root / "Liftoff-Dev/build/orbitals-pc/.lock")
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("a+b") as lock:
        lock.seek(0)
        try:
            if os.name == "nt":
                import msvcrt
                msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(lock.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as exc:
            raise ValueError("Закройте игру и дождитесь завершения других операций.") from exc
        yield


def main(argv=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("action", choices=["backup", "restore", "list", "check", "repair", "update", "recover"])
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--kit", type=Path)
    parser.add_argument("--sha256")
    parser.add_argument("--automatic", action="store_true")
    parser.add_argument("--source", type=Path)
    args = parser.parse_args(argv)
    root = _local(args.root)
    if not root.is_dir():
        raise ValueError("Папка установки не найдена.")
    game = root / GAME
    with nullcontext() if args.action in ("list", "check") else _lock(root):
        if args.action == "list":
            for path in snapshots(game):
                print(path)
        elif args.action == "backup":
            saved = backup(game, automatic=args.automatic)
            if not saved and not args.automatic:
                return 1
        elif args.action == "restore":
            if not args.source:
                parser.error("--source")
            restore(game, args.source)
        else:
            if not args.kit or not args.sha256:
                parser.error("--kit --sha256")
            count = components(root, args.kit, args.sha256, args.action)
            if args.action == "check" and count:
                return 3
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except BROKEN as error:
        print("Ошибка обслуживания. " + str(error))
        raise SystemExit(1)
