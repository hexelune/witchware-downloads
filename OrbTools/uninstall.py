"""Remove a published Orbitals installation. No path supplied by the UI is a delete tree."""
import argparse
from contextlib import nullcontext
import ctypes
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import sys
import tempfile
import uuid

ROOT = Path(__file__).absolute().parents[1]
sys.path[:0] = [str(ROOT / "OrbTools"), str(ROOT / "Liftoff-Dev")]
import maintenance as m
from launcher import core

KEEP = "Orbitals_saved"
CONFIG = {"orbitals.ini", "orbitals-pc-settings.ini", "orbitals_data/gyro_calibration.txt"}
USER_CONFIG = {"orbinputusersettings", "sharedgamesettings"}
RUNTIME = set("""orbitals.exe orbitals_code.dll orbitals_code.build.json sdl3.dll
orbitals.discovered orbitals.discovered.sha256 orbitals.hints orbitals.log frames.csv input-polls.csv
play-orbitals.ps1 threads.txt orbitals.ini orbitals-pc-settings.ini .orbitals-installation
.orbitals-update-lock orbitals_build orbitals_data orbitals_lan_cache orbitals_nvn
pad_art orbitals_backups witchware_mods""".split())
DATA = {"exefs", "romfs", ".orbitals-nup.json", "save", "gyro_calibration.txt", "romfs_overlay"}


def _link(p):
    return bool(p.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT) if os.name == "nt" else p.is_symlink()


def _walk(directory, session=False):
    """Game folder must be a physical tree. For generated test sessions list only link entries."""
    stack = [m._local(directory)]
    while stack:
        folder = m._local(stack.pop())
        with os.scandir(folder) as entries:
            for e in entries:
                p = Path(e.path)
                if e.name.rstrip(" .").casefold().endswith(".nup"):
                    raise ValueError("Перенесите исходный файл игры за пределы удаляемой папки и повторите: " + str(p))
                if e.is_symlink() or (os.name == "nt" and e.stat(follow_symlinks=False).st_file_attributes & 0x400):
                    if session and os.name == "nt" and e.is_junction():
                        continue  # never traverse a session mount
                    raise ValueError("Обнаружена ссылка. Удаление остановлено: " + str(p))
                if e.is_dir(follow_symlinks=False):
                    stack.append(p)
                elif e.is_file(follow_symlinks=False):
                    yield p
                else:
                    raise ValueError("Необычный тип файла: " + str(p))


def _kept(rel):
    name = rel.as_posix().casefold()
    if name in CONFIG:
        return "settings"
    if name.startswith("orbitals_data/save/"):
        return "settings" if rel.name.casefold() in USER_CONFIG else "saves"
    if len(rel.parts) == 2 and rel.parts[0].casefold() == "orbitals_backups" and m.SNAPSHOT.fullmatch(rel.name):
        return "saves"


def _extras(game):
    for folder, known in ((game, RUNTIME), (game / "Orbitals_data", DATA)):
        for path in folder.iterdir():
            if path.name.casefold() not in known:
                yield path
    if (game / m.BACKUPS).is_dir():
        for path in (game / m.BACKUPS).iterdir():
            if not (path.is_file() and m.SNAPSHOT.fullmatch(path.name)):
                yield path


def _sessions(kit):
    """Only session copies of this specific installation, never development projects or profiles."""
    for key in ("level-test", "compare-vk", "compare-vk-reverse"):
        base = kit / "build" / key
        runs = m._local(base / "runs")
        if runs.is_dir():
            for case in runs.iterdir():
                if re.fullmatch(r"(Music|Gravity|Asteroids|Colour|Garden|Pump)-[a-z0-9_]{8}", case.name):
                    yield case
        results = m._local(base / "results")
        if results.is_dir():
            for batch in results.iterdir():
                if not re.fullmatch(r"\d{8}-\d{6}-(light|smooth)", batch.name):
                    continue
                folder = m._local(batch / "sessions")
                if folder.is_dir():
                    for case in folder.iterdir():
                        if re.fullmatch(r"\d{8}-\d{6}-[0-9a-f]{6}", case.name):
                            yield case


def _available(exe):
    if os.name != "nt":
        return
    from ctypes import wintypes as w
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create = kernel.CreateFileW
    create.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE]
    create.restype = w.HANDLE
    handle = create(str(exe), 0x10000, 0, None, 3, 0x80, None)
    if handle == w.HANDLE(-1).value:
        raise ValueError("Файлы заняты или защищены. Закройте Orbitals и тестовые сеансы.")
    kernel.CloseHandle(w.HANDLE(handle))


def _installed(root):
    root = m._local(root)
    game = m._local(root / m.GAME)
    if not m._local(root / m.MANIFEST).is_file() or not all(
            m._local(game / name).is_file() for name in
            ("Orbitals.exe", "Orbitals_code.dll", "SDL3.dll", "Orbitals_data/exefs/main")):
        raise ValueError("Установка Orbitals в этой папке не найдена.")
    if m._local(root / ".witchware-install").exists():
        raise ValueError("Сначала завершите установку.")
    return game


def _inspect(root, game):
    # Inspect the complete tree, retaining paths only for user data.
    files = [p for p in _walk(game) if p.name.lower() in CONFIG or p.parent == game / m.BACKUPS
             or p.parent.name == "Orbitals_data" or p.is_relative_to(game / m.SAVES)]
    extra = list(_extras(game))
    sessions = []
    for case in _sessions(root / "Liftoff-Dev"):
        case = m._local(case)
        marker = m._local(case / "solo/.orbitals-installation")
        code = m._local(case / "solo/Orbitals_code.dll")
        if not (case.is_dir() and marker.is_file() and code.is_file() and
                code.samefile(game / "Orbitals_code.dll")):
            continue
        for _ in _walk(case, session=True):
            pass
        sessions.append(case)
    return files, extra, sessions


def estimate(root):
    game = _installed(root)
    # Windows provides these sizes in the directory listing. Avoid opening
    # 150k shader files or double-counting the active hard links to mods.
    stack, total = [game], 0
    while stack:
        folder = m._local(stack.pop())
        with os.scandir(folder) as entries:
            for entry in entries:
                name = entry.name.casefold()
                if folder == game and (name not in RUNTIME or name in CONFIG or name == "orbitals_backups"):
                    continue
                if folder == game / "Orbitals_data" and name not in ("exefs", "romfs", ".orbitals-nup.json"):
                    continue
                info = entry.stat(follow_symlinks=False)
                if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & 0x400:
                    continue
                if stat.S_ISDIR(info.st_mode):
                    stack.append(Path(entry.path))
                else:
                    total += info.st_size
    return total


def _sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def _copy_verified(src, out):
    out.parent.mkdir(parents=True, exist_ok=True)
    with m._local(src).open("rb") as data, m._local(out).open("xb") as target:
        shutil.copyfileobj(data, target, 1024 * 1024)
        target.flush()
        os.fsync(target.fileno())
    digest = _sha(out)
    if _sha(src) != digest:
        raise ValueError("Проверка копии не пройдена. Файлы игры не удалены.")
    return digest


def _prepare(game, files, saves, settings, target):
    index = {}
    for path in files:
        rel = path.relative_to(game)
        group = _kept(rel)
        if (group == "settings" and settings) or (group == "saves" and saves):
            index[rel.as_posix()] = _copy_verified(path, target / rel)
    if index:
        with (target / "orbitals-keep.json").open("x", encoding="utf-8") as fp:
            json.dump({"version": 1, "files": index}, fp)
            fp.flush()
            os.fsync(fp.fileno())
    return index


def restore_kept(root):
    """Called under the install lock, after the new game folder has been published."""
    kept = m._local(root / KEEP)
    if not kept.exists():
        return 0
    game = m._local(root / m.GAME)
    marker = m._local(kept / "orbitals-keep.json")
    if not marker.is_file() or marker.stat().st_size > 4 * 1024 * 1024:
        raise ValueError("Проверьте папку Orbitals_saved. Данные не перезаписаны.")
    record = json.loads(marker.read_text("utf-8"))
    index = record["files"]
    actual = {f.relative_to(kept).as_posix() for f in _walk(kept) if f != marker}
    if record.get("version") != 1 or not index or actual != set(index):
        raise ValueError("Набор файлов в Orbitals_saved изменён. Проверка остановлена.")
    todo = []
    for name in actual:
        rel = Path(name)
        src, dst = m._local(kept / rel), m._local(game / rel)
        if not _kept(rel) or not dst.is_relative_to(game) or _sha(src) != index[name]:
            raise ValueError("Файл из Orbitals_saved не прошёл проверку.")
        if dst.exists():
            if _sha(dst) == index[name]:
                continue
            if name.casefold() != "orbitals.ini" or not _generated_ini(dst):
                raise ValueError("Уже есть новые данные. Оба варианта сохранены. Сравните с Orbitals_saved: " + name)
        todo.append((src, dst))
    for src, dst in todo:
        tmp = dst.with_name(".keep-" + uuid.uuid4().hex)
        try:
            _copy_verified(src, tmp)
            if dst.exists() and dst.name.casefold() == "orbitals.ini" and _generated_ini(dst):
                os.replace(tmp, dst)
            else:
                tmp.rename(dst)  # Windows refuses to replace an existing destination.
        finally:
            tmp.unlink(missing_ok=True)
    for name in index:
        if _sha(m._local(game / name)) != index[name]:
            raise ValueError("Копия сохранена в Orbitals_saved. Проверьте восстановленные файлы.")
    # Retire only the verified files. A crash before this rename simply retries the merge.
    done = root / (".orbitals-restored-" + uuid.uuid4().hex)
    kept.rename(done)
    for name in index:
        m._local(done / name).unlink()
    (done / marker.name).unlink()
    for folder, _, _ in os.walk(done, topdown=False):
        Path(folder).rmdir()
    return len(index)


def _generated_ini(path):
    import switchrecomp
    default = ("language=10\ndocked=1\nfullscreen=1\ndisplay_resolution=1440\n"
               "scene_resolution=0\nresolution=1\ndynamic_resolution=0\ngame_dynamic_resolution=0\nshadows=1\n"
               "button_layout=auto\nkeyboard_player=1\nlsfg=0\nue_fps=0\nfps_unlocked=0\n")
    return path.read_text("utf-8", errors="replace") in (default, switchrecomp.INI % {"title": "Orbitals"})


def _source(path, game):
    import nup_choice
    if not Path(path).is_absolute() or Path(path).is_relative_to(game):
        raise ValueError("Перенесите исходный файл игры за пределы папки установленной игры.")
    root = game.parents[2]
    if any(Path(path).is_relative_to(root / name) for name in
           ("Witchware-Dev", "Orbitals_components", "Witchware_updates", KEEP)):
        raise ValueError("Файлы из служебных папок удалять нельзя.")
    return nup_choice.selected(Path(path), game)


def _discard(folder, *, session=False):
    """Only for the renamed installation and positively identified disposable test sessions."""
    m._local(folder)
    for entry in folder.iterdir():
        if entry.name.rstrip(" .").casefold().endswith(".nup"):
            raise ValueError("Исходный файл игры сохранён: " + str(entry))
        if _link(entry):
            if session and entry.is_junction():
                entry.rmdir()  # remove the junction itself, never its target
            else:
                raise ValueError("Обнаружена ссылка: " + str(entry))
        elif entry.is_dir():
            _discard(entry, session=session)
        else:
            entry.unlink()
    folder.rmdir()


def _commit(root, game, keep_saves, keep_settings, choice, emit):
    emit("Проверяю папку Orbitals и тестовые сеансы…")
    files, extras, sessions = _inspect(root, game)
    for name in ("Orbitals.exe", "Orbitals_code.dll", "SDL3.dll"):
        _available(game / name)
    retained = m._local(root / KEEP)
    if retained.exists():
        raise ValueError("В Orbitals_saved уже есть данные. Сохраните их отдельно перед повторной попыткой.")
    remove_files = []
    if not keep_settings:
        remove_files += ["OrbTools/frame-mode.txt", ".witchware-play.txt"]
    if not keep_saves:
        remove_files.append(".witchware-adventures.tsv")
    remove_files += ["OrbTools/art/discord/orbitals.jpg", "Liftoff-Dev/games/setup.log"]
    leftovers = [m._local(root / name) for name in remove_files]
    for target in leftovers:
        if target.exists() and not target.is_file():
            raise ValueError("Неожиданный тип файла: " + target.name)
    emit("Проверяю копии выбранных данных…")
    ident = uuid.uuid4().hex
    retired = game.parent / (".orbitals-removed-" + ident)
    personal = root / ("Orbitals_personal-" + ident[:8])
    if os.path.lexists(retired) or os.path.lexists(personal):
        raise ValueError("Не удалось создать временную папку. Повторите попытку.")
    with tempfile.TemporaryDirectory(prefix=".orbitals-keep-", dir=root) as tmp:
        pending = Path(tmp) / "data"
        index = _prepare(game, files, keep_saves, keep_settings, pending)
        # One rename makes the previous installation unavailable to new launches.
        game.rename(retired)
        try:
            if index:
                pending.rename(retained)
        except BaseException:
            retired.rename(game)
            raise
    try:
        if index:
            emit("Оставленные данные проверены и сохранены в Orbitals_saved.")
        for path in extras:
            rel = path.relative_to(game)
            destination = personal / rel
            m._local(destination.parent).mkdir(parents=True, exist_ok=True)
            m._local(retired / rel).rename(destination)
        if extras:
            emit("Дополнительные файлы перенесены в " + personal.name)
        emit("Удаляю файлы игры, кэш шейдеров и тестовые копии…")
        for case in sessions:
            _discard(case, session=True)
        for target in leftovers:
            m._local(target).unlink(missing_ok=True)
        _discard(retired)
    except (OSError, ValueError) as exc:
        raise ValueError("Удаление не завершено. Проверьте оставшиеся данные в " + str(retired)
                         + ". Исходный файл игры не удалён. " + str(exc)) from exc
    if choice is not None:
        try:
            choice.delete()  # deliberately last, and only through the verified open file
        except (ValueError, OSError) as exc:
            raise ValueError("Игра удалена. Исходный файл остался на диске. " + str(exc)) from exc
        emit("Выбранный исходный файл удалён.")
    else:
        emit("Исходные файлы игры оставлены без изменений.")
    emit("Orbitals удалена. Лаунчер и общие инструменты доступны.")


def remove(root, keep_saves=True, keep_settings=True, *, nup=None, confirm=None, emit=print):
    root = m._local(root)
    game = _installed(root)
    if (nup is None) != (confirm is None):
        raise ValueError("Для удаления исходного файла требуется отдельное подтверждение.")
    m._local(game.parent / ".lock")
    with m._lock(root), core.instance_lock(game.parent):
        _installed(root)
        with (_source(nup, game) if nup else nullcontext()) as choice:
            if choice and (not confirm or choice.token != confirm):
                raise ValueError("Исходный файл изменился. Выберите его заново и проверьте путь.")
            _commit(root, game, keep_saves, keep_settings, choice, emit)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("action", choices=("estimate", "inspect-nup", "remove-orbitals"))
    parser.add_argument("--discard-saves", action="store_true")
    parser.add_argument("--discard-settings", action="store_true")
    parser.add_argument("--nup", type=Path)
    parser.add_argument("--confirm-nup")
    args = parser.parse_args()
    if args.action == "estimate":
        print(estimate(ROOT))
    elif args.action == "inspect-nup":
        if not args.nup:
            parser.error("Укажите исходный файл игры")
        with _source(args.nup, _installed(ROOT)) as source:
            print(source.token, source.size)
    else:
        remove(ROOT, not args.discard_saves, not args.discard_settings, nup=args.nup,
               confirm=args.confirm_nup)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RuntimeError, core.LauncherError) as exc:
        print(str(exc))
        sys.exit(1)
