"""Windows front end to the pinned Liftoff dev checkout. AGPL-3.0, see NOTICE.txt.
Based on OrbitalsPCRecomp, SwitchRecomp by MZ Labs. All game files stay local.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack, contextmanager
import hashlib
import os
from pathlib import Path
import queue
import re
import shutil
import select
import stat
import struct
import subprocess
import sys
import tempfile
import threading
from types import SimpleNamespace

HOME = Path(__file__).resolve().parents[1]
KIT = HOME / "Liftoff-Dev"
GAME = KIT / "games/Orbitals"
GCC = KIT / "gcc/Library/bin"
TEMP = KIT / "build/temp"
sys.path[:0] = [str(HOME / "OrbTools"), str(KIT), str(KIT / "tools/linux-cross"), str(KIT / "tool")]
from launcher import core
from launcher.tasks import Task, Stopped
from tools.native_lan import launch


def emit(line):
    print(line, flush=True)


class InstallProgress:
    """Only allowlisted phase names and measured counters leave the installer."""
    phases = ("components", "extract", "gcc", "vulkan", "runtime", "analysis",
              "generate", "compile", "link", "verify", "controls", "shader_scan",
              "shader_decode", "shaders", "shader_save", "shader_verify")

    def __init__(self):
        self.phase = self.percent = -1
        self.done = self.total = 0
        self.detailed = False
        self.result = None

    def update(self, key, done=0, total=0, *, percent=None):
        phase = self.phases.index(key)
        if (phase < self.phase or type(done) is not int or type(total) is not int
                or not 0 <= done <= total):
            return
        if total:
            percent = done * 100 // total
        elif percent is None:
            percent = -1
        elif key != "shaders" or type(percent) is not int or not 0 <= percent <= 100:
            return
        if phase == self.phase:
            if percent < self.percent:
                return
            # One percent may span many files or megabytes. Keep each real
            # advance and allow a shader count to refine a percentage alone.
            if percent == self.percent and (not total or (total == self.total and done <= self.done)):
                return
        self.phase, self.percent = phase, percent
        self.done, self.total = done, total
        value = f" {percent}" if percent >= 0 else ""
        counts = f" {done} {total}" if total else ""
        emit(f"@install {key}{value}{counts}")

    def setup(self, step, line):
        if step == 4:
            line = line.strip()
            counts = re.match(r"(C generated:|compiled) ([0-9]{1,12})/([0-9]{1,12})(?:\s|$)", line)
            if counts:
                key = "compile" if counts[1] == "compiled" else "generate"
                if int(counts[3]):
                    self.update(key, int(counts[2]), int(counts[3]))
            elif line.startswith("Translating ARM64 to C"):
                self.update("generate")
            elif line.startswith("Compiling with "):
                self.update("compile")
            elif line.startswith("Linking Orbitals_code."):
                self.update("link")
            else:
                self.update("analysis")
        elif step in (1, 2, 3, 5):
            self.update({1: "gcc", 2: "vulkan", 3: "runtime", 5: "verify"}[step])

    def shader(self, line):
        if line.startswith("@nxprep"):
            record = re.fullmatch(r"@nxprep (shader_scan|shader_decode|shaders|shader_save|shader_verify|summary)"
                                  r"(?: ([0-9]{1,15}) ([0-9]{1,15}))?", line)
            if not record:
                return
            key = record[1]
            done, total = int(record[2] or 0), int(record[3] or 0)
            if done > total or (record[3] and not total):
                return
            self.detailed = True
            if key == "summary":
                if done:
                    self.result = done, total
                    # The cache manifest counts validated entries and skipped
                    # keys separately, both of which have now been inspected.
                    self.update("shader_verify", total, total)
            elif key in ("shaders", "shader_verify"):
                self.update(key, done, total)
            elif not total:
                self.update(key)
            return
        if self.detailed:
            return
        # Older kit versions only provide human-readable progress.
        match = re.fullmatch(r"Translating shaders ([0-9]{1,3})%", line)
        if match:
            self.update("shaders", percent=int(match[1]))
            return
        # Fresh translation and cache reuse both print actual shader counts.
        number = r"([0-9]{1,3}(?:,[0-9]{3}){1,4}|[0-9]{1,15})"
        match = re.match(rf"(?:Prepared|Using) {number} of {number} (?:pretranslated )?shaders\.", line)
        if match:
            done, total = (int(n.replace(",", "")) for n in match.groups())
            if 0 < done <= total:
                self.result = done, total
                self.update("shaders", done, total)


def init():
    os.chdir(KIT)
    TEMP.mkdir(parents=True, exist_ok=True)
    for var in ("TMP", "TEMP", "TMPDIR", "DOTNET_CLI_HOME"):
        os.environ[var] = str(TEMP)
    tempfile.tempdir = str(TEMP)
    os.environ.update(PATH=str(GCC) + os.pathsep + os.environ["PATH"], PYTHONUTF8="1")
    for name in tuple(os.environ):
        if name.startswith(("SWR_", "NXRT_", "ORBITALS_")):
            del os.environ[name]


def prefetch(task, status=None):
    # Use the same packages, destinations and pinned hashes as Liftoff.
    # Some networks stall on individual conda-forge objects. Retry independently.
    import get_deps
    import fetch_zig
    from tools.release import get_orbitals_deps as deps
    items = [(get_deps.URL + k, v, KIT / "gcc/_downloads" / Path(k).name)
             for k, v in get_deps.WIN_PKGS.items()]
    items += [(u, h, KIT / "games/toolchain/_downloads" / Path(u).name)
              for u, h, _ in deps.PKGS.values()]
    zig_cache = Path(fetch_zig.HERE) / fetch_zig.CACHE
    zig_exe = Path(fetch_zig.HERE) / fetch_zig.NAME / fetch_zig.EXE
    items.append((fetch_zig.URL, fetch_zig.SHA, zig_cache))
    curl = Path(os.environ["SystemRoot"]) / "System32/curl.exe"

    def get(job):
        task.check()
        url, digest, path = job
        if path == zig_cache and zig_exe.is_file():
            return True  # setup-windows.ps1 reuses the installed compiler
        path.parent.mkdir(parents=True, exist_ok=True)
        if path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest() == digest:
            return True
        bundled = HOME / "OrbTools/redist" / path.name
        if bundled.is_file() and hashlib.sha256(bundled.read_bytes()).hexdigest() == digest:
            shutil.copyfile(bundled, path)
            return True
        for suffix, timeout in [("", 60), ("?source=liftoff", 180)]:
            task.check()
            p = subprocess.run([str(curl), "--disable", "--fail", "--silent", "--location",
                                "--proto", "=https", "--proto-redir", "=https", "--connect-timeout", "18",
                                "--max-time", str(timeout), url + suffix], stdout=subprocess.PIPE)
            task.check()
            if p.returncode == 0 and hashlib.sha256(p.stdout).hexdigest() == digest:
                with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as f:
                    f.write(p.stdout)
                Path(f.name).replace(path)
                return True
        return False  # fall back to the project's standard downloader

    emit("Загружаю и проверяю компоненты для сборки…")
    if status is not None:
        status.update("components", 0, len(items))
    ready = 0
    with ThreadPoolExecutor(max_workers=5) as pool:
        for i, (job, done) in enumerate(zip(items, pool.map(get, items)), 1):
            path = job[2]
            progress = f"Компоненты для сборки  {i} / {len(items)}"
            if not done and path == zig_cache:
                # Run Liftoff's normal SHA-256-checked fallback before the long NUP extraction.
                emit(progress + "   •   Повторно загружаю компилятор Zig…")
                task.check()
                with task.process([sys.executable, "-B", "-I", fetch_zig.__file__, "--download-only"],
                                  stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as proc:
                    log = proc.communicate()[0].decode("utf-8", errors="replace").strip()
                task.check()
                if proc.returncode or not zig_cache.is_file():
                    if log:
                        emit(log.splitlines()[-1])
                    raise ValueError("Не удалось подготовить Zig. Проверьте подключение к ziglang.org "
                                     "и повторите установку в этой же папке.")
                emit(progress + "   •   Архив Zig проверен")
                done = True
            else:
                emit(progress + ("" if done else f"   •   Установщик повторит загрузку {path.name}"))
            if done and status is not None:
                ready += 1
                status.update("components", ready, len(items))


def cancellable(*, controls=None):
    task = Task()
    if sys.stdin is None or sys.stdin.isatty():
        return task
    fd = sys.stdin.fileno()
    pipe = stat.S_ISFIFO(os.fstat(fd).st_mode)
    closed = threading.Event()
    if os.name == "nt" and pipe:
        import _winapi
        import msvcrt
        handle = msvcrt.get_osfhandle(fd)

    def listen():
        tail = b""
        try:
            while True:
                if os.name == "nt" and pipe:
                    # A blocked CRT read(0) can hold the descriptor lock while
                    # CPython shuts down and the launcher waits for our exit.
                    final_poll = closed.is_set()
                    available, _ = _winapi.PeekNamedPipe(handle, 0)
                    if not available:
                        if final_poll:
                            return
                        closed.wait(.05)
                        continue
                    chunk, error = _winapi.ReadFile(handle, min(available, 1024))
                    if error:
                        break
                else:
                    if closed.is_set():
                        return
                    chunk = os.read(fd, 1024)
                if not chunk:
                    break
                data = tail + chunk
                if b"!cancel" in data:
                    task.stop()
                    return
                tail = data[-6:]
        except OSError:
            pass
        # Only the launcher's live control pipe carries a lifetime signal.
        # A normal CLI invocation with stdin redirected from NUL still works.
        if pipe and controls is not None and not closed.is_set():
            task.stop()

    listener = threading.Thread(target=listen, daemon=True, name="Installer controls")
    listener.start()
    if controls is not None:
        # On Windows the pipe reader never blocks. Drain queued cancellation
        # before handing stdin to the lobby, which must be its only reader.
        controls.callback(listener.join, None if os.name == "nt" and pipe else .3)
        controls.callback(closed.set)
    emit("@cancellable")
    return task


def _nup_cover(stream):
    # Only the verified JPEG from the supported NUP is accepted. Metadata
    # paths, filenames and arbitrary image payloads never reach the library.
    digest = "7b561289d1f06bd3d7801691a28ac6ff1fd8609a84a90922dfb6c22e11bb6fb7"
    nup = core.nup
    nup.install_plan(stream)  # Validate the archive without unpacking any game files.
    stream.seek(0)
    toc, length, _, count, _ = nup.read_toc(stream)
    for index in range(count):
        record = nup.PACKAGE.unpack_from(toc, nup.TOC.size + index * nup.PACKAGE.size)
        title, kind = record[0], record[5]
        if (kind not in (nup.KIND_BASE, nup.KIND_UPDATE)
                or (title & nup.TITLE_FAMILY_MASK) not in nup.ORBITALS_TITLE_IDS):
            continue
        offset, size = record[-3:-1]
        nup.check_metadata_extent(offset, size, nup.HEADER.size + len(toc), length)
        stream.seek(offset)
        end = offset + size
        while end - stream.tell() >= nup.META.size:
            field, reserved, size = nup.META.unpack(nup.read_exact(stream, nup.META.size))
            if reserved or size > end - stream.tell():
                return None
            if field != 3 or size != 29055:
                stream.seek(size, os.SEEK_CUR)
                continue
            image = nup.read_exact(stream, size)
            if hashlib.sha256(image).hexdigest() == digest:
                return image
    return None


def install_cover(source):
    """Best-effort copy of the original 256x256 Orbitals cover, never user artwork."""
    target = HOME / "OrbTools/art/discord/orbitals.jpg"
    try:
        if (not source or Path(source).suffix.lower() != ".nup" or os.path.lexists(target)
                or target.parent.resolve() != target.parent):
            return False
        with Path(source).open("rb") as stream:
            image = _nup_cover(stream)
        if not image:
            return False
        target.parent.mkdir(parents=True, exist_ok=True)
        if target.parent.resolve() != target.parent:
            return False
        # Publish only a complete file. Preserve even artwork created by
        # another process while the NUP was open.
        tmp = tempfile.NamedTemporaryFile(dir=target.parent, delete=False)
        path = Path(tmp.name)
        try:
            with tmp:
                tmp.write(image)
            if os.name == "nt":
                path.rename(target)  # Windows refuses an existing destination.
            else:
                os.link(path, target)
        finally:
            path.unlink(missing_ok=True)
        return True
    except (OSError, ValueError, RuntimeError, struct.error):
        return False


def published_game():
    """Only reuse a complete published folder. Staging and its receipts belong to core."""
    import maintenance
    from launcher import code_update

    maintenance._local(GAME)
    if not GAME.exists() or (GAME.is_dir() and not any(GAME.iterdir())):
        return False
    emit("Проверяю файлы предыдущей сборки и совместимость модуля игры.")
    try:
        for name in (core.EXE, core.MODULE, "Orbitals_code.build.json", "SDL3.dll"):
            maintenance._local(GAME / name)
        game = core.installation(GAME)
        core.require_supported_game(game.ids)
        if maintenance._digest(GAME / "SDL3.dll") != maintenance.SDL_SIGNATURE:
            raise ValueError("Отсутствует или повреждён SDL3.dll.")
        code_update.assert_launchable(game, require_identity=True)
    except (OSError, ValueError, core.LauncherError) as exc:
        raise ValueError("Не удалось подтвердить готовую сборку в games/Orbitals. "
                         "Проверьте компоненты в меню «Сервис». Перед повторной установкой "
                         "сохраните эту папку отдельно. " + str(exc)) from exc
    return True


def install(source, task):
    status = InstallProgress()
    task.check()
    if published_game():
        emit("Игра уже собрана. Продолжаю проверку и подготовку без повторной распаковки.")
    else:
        if not source or not source.is_file() or source.suffix.lower() != ".nup":
            raise ValueError("Для первой установки укажите путь к вашей лицензионной копии игры.")
        if not core.nup.describe(source).packages:
            raise ValueError("Архив не содержит игровых данных.")
        prefetch(task, status)
        task.check()
        last = None

        def extracted(event):
            nonlocal last
            status.update("extract", event.done, event.total)
            if event.text == "Checking saved files" and not event.total:
                emit("Проверяю уже распакованные файлы перед продолжением установки.")
                return
            n = event.done * 100 // max(event.total, 1)
            if n != last:
                emit(f"Проверяю и распаковываю игру   {n}%")
                last = n

        def progress(step, total, line):
            nonlocal last
            status.setup(step, line)
            if step == 4 and task.held:
                task.hold(False)
            if step == 5:
                task.hold(True)
            labels = ("Запускаю сборку", "Устанавливаю GCC", "Готовлю инструменты для Vulkan",
                      "Собираю среду выполнения с LAN", "Компилирую игру для Windows x64",
                      "Проверяю готовые файлы")
            if line and line != last:
                m = re.search(r"compiled (\d+)/(\d+)", line)
                gen = re.search(r"C generated: (\d+)/(\d+)", line)
                if m:
                    reused = re.search(r"(\d+) reused", line)
                    extra = "   •   Из кэша " + reused[1] if reused and int(reused[1]) else ""
                    emit(f"Компиляция   {m[1]} из {m[2]} файлов" + extra)
                elif gen:
                    if "(verified)" in line:
                        emit(f"Подтверждены готовые исходные файлы   {gen[1]} из {gen[2]}")
                    else:
                        emit(f"Подготовка исходного кода   {gen[1]} из {gen[2]} файлов")
                elif step <= 5 and not line.startswith("#"):
                    emit(f"{labels[step]}   •   {line[:100]}")
            last = line

        core.stage_install(source, from_nup=True, clang=True, resume=True, on_extract=extracted, task=task,
                           on_progress=progress, local=KIT / "portable-data")
    task.hold(False)
    task.check()
    status.update("verify")
    verify()
    task.check()
    install_cover(source)
    task.check()
    import uninstall
    if uninstall.restore_kept(HOME):
        emit("Оставленные данные Orbitals проверены и восстановлены.")
    defaults()
    task.check()
    controller_art(status)
    prepare(task, status)


def defaults():
    # Replace only the generator's exact four-line stub, never a user's settings.
    import switchrecomp
    ini = GAME / "Orbitals.ini"
    if ini.exists() and ini.read_text(encoding="utf-8", errors="replace") != switchrecomp.INI % {"title": "Orbitals"}:
        return
    with ini.open("w", encoding="ascii") as f:
        f.write("language=10\ndocked=1\nfullscreen=1\ndisplay_resolution=1440\n"
                "scene_resolution=0\nresolution=1\ndynamic_resolution=0\ngame_dynamic_resolution=0\nshadows=1\n"
                "button_layout=auto\nkeyboard_player=1\nlsfg=0\nue_fps=0\nfps_unlocked=0\n")


def controller_art(status=None):
    if status is not None:
        status.update("controls")
        emit("Готовлю декодер и изображения геймпадов.")
    import pad_art
    try:
        pad_art.ensure(GAME)
    except (OSError, ValueError, RuntimeError, ImportError, subprocess.SubprocessError) as exc:
        emit("Оригинальный рисунок DualSense недоступен. Использую стандартный рисунок. " + str(exc))
    for side in ("l", "r"):
        name = f"xbox_{side}.bgra"
        src, dest = HOME / "OrbTools/art" / name, GAME / "pad_art" / name
        try:
            if not src.is_file() or src.stat().st_size != 2048 * 1024 * 4:
                raise ValueError("Не найден файл " + name)
            if dest.is_file() and hashlib.sha256(dest.read_bytes()).digest() == hashlib.sha256(src.read_bytes()).digest():
                continue
            dest.parent.mkdir(exist_ok=True)
            with tempfile.TemporaryDirectory(dir=dest.parent) as tmp:
                shutil.copyfile(src, Path(tmp) / name)
                (Path(tmp) / name).replace(dest)
        except (OSError, ValueError) as exc:
            emit("Рисунок Xbox недоступен. Использую стандартный рисунок. " + str(exc))


def verify():
    game = core.installation(GAME)
    core.require_supported_game(game.ids)
    markers = game.exe.read_bytes()
    if any(x not in markers for x in (b"--check-lan", b"SWR_LAN_WAIT_WORLD", b"LAN: scene ",
                                      b"NXRT_VK_STAGGER_COOLING")):
        raise ValueError("Версия Orbitals.exe не поддерживает сетевые комнаты с синхронизацией.")
    subprocess.run([str(game.exe), "--check-code"], cwd=GAME, check=True, timeout=60)
    with ExitStack() as stack:
        launch.lobby_module().Exchange(stack)
    emit("Модуль игры и поддержка LAN проверены.")


def prepare(task, status=None):
    task.check()
    env = os.environ.copy()
    if status is not None:
        env["ORBITALS_PREP_PROGRESS"] = "1"
        status.update("shader_scan")
    emit("Ищу шейдеры и проверяю кэш. В первый раз подготовка может занять больше часа.")
    source = HOME / "OrbTools/redist/kraken.cpp"
    local = GAME / "Orbitals_lan_cache/prepare/decoder/kraken.cpp"
    if source.is_file() and not local.exists():
        local.parent.mkdir(exist_ok=True, parents=True)
        shutil.copyfile(source,local)
    cmd = [sys.executable, "-B", "-X", "utf8", "-u", launch.__file__, "prepare"]
    labels = {"shader_decode": "Распаковываю шейдеры.", "shaders": "Обрабатываю шейдеры.",
              "shader_save": "Сохраняю кэш шейдеров.", "shader_verify": "Проверяю кэш шейдеров."}
    with task.process(cmd, cwd=KIT, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as p:
        for line in p.stdout:
            text = line.decode("utf-8", "replace").rstrip()
            if status is not None:
                previous = status.phase
                status.shader(text)
                if status.phase != previous and status.phases[status.phase] in labels:
                    emit(labels[status.phases[status.phase]])
            if not text.startswith("@nxprep"):
                emit(text)
        rc = p.wait()
    task.check()
    if rc:
        raise ValueError("Не удалось подготовить шейдеры. Повторите этот шаг из меню.")
    if status is not None and status.result:
        ok, total = status.result
        emit(f"Готово шейдеров {ok} из {total}. Пропущено {total - ok}.")
        if ok < total:
            emit(f"@shader-skipped {total - ok}")


def lobby_for_gui(compatibility=None):
    # Keep upstream discovery, cryptography and approval protocol. Adapt console I/O.
    mod = original_lobby()
    mod.Session.quick_start = True
    if compatibility is not None:
        mod.Session.compatibility = compatibility.lan
        import internet
        internet.enable_lan_preview(mod.Session)
    replies = queue.Queue()
    cancelled = threading.Event()

    def reader():
        buf = b""
        while chunk := os.read(sys.stdin.fileno(), 1024):
            buf += chunk
            while b"\n" in buf:
                line, buf = buf.split(b"\n", 1)
                reply = line.decode("utf-8-sig", "replace").strip()
                if reply == "!cancel":
                    cancelled.set()
                    replies.put(reply)
                    return
                replies.put(reply)
        cancelled.set()
        replies.put("!cancel")

    def ask(prompt):
        confirm = prompt.startswith("Compare both numbers")
        emit("@confirm" if confirm else "@choose")
        answer = replies.get()
        if cancelled.is_set() or answer == "!cancel":
            raise mod.Cancelled()
        if confirm:
            return "" if answer == "!approve" else "N"
        return answer

    def wait(*args):
        if cancelled.is_set():
            raise mod.Cancelled()
        return select.select(*args)

    def log(line, **kwargs):
        line = line.strip()
        if "Pairing number" in line:
            emit("@pair " + line.split()[-1])
        elif "Open lobby" in line:
            emit("Открыта комната   " + line.split()[0])
        elif "address for direct join" in line:
            emit(line.split()[0] + "   " + line.split()[-1])
        elif line.startswith("Waiting for player 2"):
            emit("Жду второго игрока. На его ПК выберите «Присоединиться».")
        elif line.startswith("Searching for"):
            emit("Ищу открытые комнаты…")
        elif line.startswith("No open"):
            emit("Комнаты не найдены. Можно ввести IPv4 ведущего вручную.")
        elif line.startswith("Choose a listed"):
            emit("Введите номер из списка или частный IPv4 ведущего.")
        elif line.startswith("Tell the host"):
            emit("Сообщите код ведущему и дождитесь подтверждения.")
        elif line.startswith("Both ready"):
            emit("Оба игрока готовы. Запуск через " + line.split()[-1])
        elif line.startswith("Starting Orbitals"):
            emit("Запускаю Orbitals…")
        else:
            emit(line)

    mod.input, mod.print, mod.select = ask, log, SimpleNamespace(select=wait)
    threading.Thread(target=reader, daemon=True).start()
    return mod


original_lobby = launch.lobby_module


def unlock_engine(root, data):
    # Apply Liftoff's benchmark settings in a session-only layer. For LAN the
    # driver's own Engine.ini (including both peers) must stay in the same file.
    for relative, extra in ((core.graphics.ENGINE, core.UNLOCKED_ENGINE),
                            (core.graphics.GUS, core.UNLOCKED_GUS)):
        target = root / relative
        current = target if target.exists() else data / "romfs_overlay" / relative
        original = current.read_text(encoding="utf-8-sig") if current.is_file() else ""
        target.parent.mkdir(exist_ok=True, parents=True)
        target.write_text(original + extra, encoding="utf-8")


@contextmanager
def benchmark(role, enabled):
    if not enabled:
        yield
    elif role == "offline":
        with tempfile.TemporaryDirectory(dir=TEMP) as folder:
            unlock_engine(Path(folder), GAME / core.DATA)
            os.environ["SWR_ROMFS_EXTRA_OVERLAY"] = folder
            try:
                yield
            finally:
                os.environ.pop("SWR_ROMFS_EXTRA_OVERLAY", None)
    else:
        create = launch.make_overlay
        def overlay(root, data, *args):
            create(root, data, *args)
            unlock_engine(root, data)
        launch.make_overlay = overlay
        try:
            yield
        finally:
            launch.make_overlay = create


def renderer_options(profile, buttons=None, flicker=False):
    env = dict(SWR_FPS_COUNTER="1", NXRT_VK_LOG_RES="1", NXRT_VK_VALIDATION="0")
    if buttons:
        env["SWR_BUTTON_LAYOUT"] = buttons
    if flicker:
        env["NXRT_VK_FLICKER"] = "1"
    if profile not in ("smooth", "light"):
        raise ValueError("Invalid PC profile")
    env["SWR_PC_PROFILE"] = profile
    # Wait until translation is finished before reusing guest resources.
    # Button polling is independent of the display and network clocks.
    env.update(SWR_SYNC_TARGET_FENCE="0", SWR_INPUT_POLL_HZ="480" if profile == "smooth" else "240",
               NXRT_VK_RT_UNBIND_KEEP="1", NXRT_VK_DEFER_FAST="1",
               NXRT_VK_DESC_STREAM="15", NXRT_VK_RANGE_REVISION="1",
               NXRT_VK_TEX_REVISION="1", NXRT_VK_BATCH="1",
               NXRT_VK_HOT_GAP="8", NXRT_VK_STAGING_MB="384" if profile == "smooth" else "256",
               NXRT_VK_REPLAY_PLAN="3", NXRT_VK_SPLIT_MS="2",
               NXRT_VK_DRAW_CACHE="11", NXRT_VK_TEX_DIRECT="1",
               NXRT_VK_MIP_REUSE="1", NXRT_VK_SEQUENCE="1", NXRT_VK_TARGET_WAKE="1",
               NXRT_VK_BIND_PLAN="1", NXRT_VK_MEM_PLAN="1", NXRT_VK_FENCE_SLOTS="1",
               NXRT_VK_SUBMIT_WAKE="1", NXRT_VK_TEXIO_LEVEL="1")
    if profile == "smooth":
        env["NXRT_VK_TEX_WORKER"] = "1"
    if profile == "light":
        # Spatial upscale only above native size. Explicit F10 choices win.
        env["NXRT_VK_UPSCALE"] = "fsr1"
    return env


def local_pipeline_cache(game):
    # This optional cache is built by playing levels on this PC. Never
    # distribute it or redirect a different game build to it. The renderer
    # also checks the GPU and driver pipelineCacheUUID before loading.
    identity = launch.build_id(game / "Orbitals_data")
    cache = game / "Orbitals_nvn" / ("warm-vk-" + identity)
    if (cache / "pipelines.tsv").is_file() and cache.resolve() == cache:
        return cache
    return None


def network_compatibility(game):
    """Use the verified ExeFS identity and actual runtime, independent of user settings and compiler flags."""
    import internet
    core.require_supported_game(game.ids)
    if game.ids["main"][:32] != launch.FULL_BUILD:
        raise ValueError("Для сетевой комнаты нужна полная версия Orbitals 1.0.5.")
    runtime = game.exe
    if os.environ.get("SWR_LAN_TEST_SIDECAR") == "1":
        runtime = runtime.with_name("Orbitals_Wait.exe")
    with runtime.open("rb") as stream:
        build = hashlib.file_digest(stream, "sha256").digest()[:6]
    # Keep the original handshake byte-for-byte when no mods are active.
    # Only the combined build identifier is shared, never the mod filenames.
    import mods
    active = mods.network_digest(game.exe.parent)
    if active:
        build = hashlib.sha256(b"Witchware-overlay-v1" + build + active).digest()[:6]
        emit("Моды активны. Сверяю состав файлов с напарником.")
    return internet.Compatibility((1, 0, 5), build, emit)


def play(role, profile, buttons=None, flicker=False, presence=False):
    game = core.installation(GAME)
    core.require_supported_game(game.ids)
    defaults()
    import maintenance
    maintenance.backup(GAME, emit=emit, automatic=True)
    env = os.environ.copy()
    status = None
    if not launch.configure_graphics(GAME, env) or not env.get("NXRT_SHADER_CACHE") or not launch.prepared_counts(Path(env["NXRT_SHADER_CACHE"])):
        emit("@preparing")
        emit("Кэш шейдеров не готов. Начинаю подготовку перед запуском.")
        status = InstallProgress()
    if status is not None:
        with ExitStack() as controls:
            pipe = (os.name == "nt" and sys.stdin is not None
                    and stat.S_ISFIFO(os.fstat(sys.stdin.fileno()).st_mode))
            task = cancellable(controls=controls) if pipe else Task()
            controller_art(status)
            prepare(task, status)
        task.check()
        emit("@prepared")
    else:
        controller_art()
    import incident_watch
    record_incidents=incident_watch.enabled(HOME)
    os.environ.update(renderer_options(profile, buttons, flicker or record_incidents))
    import effects
    effects.configure(HOME, GAME, emit)
    cache = local_pipeline_cache(GAME)
    if cache:
        os.environ["NXRT_VK_CACHE_DIR"] = str(cache)
    if flicker:
        emit("Проверяю яркость обеих половин экрана. Результат будет в отчёте FPS.")
    online = role.startswith("web-")
    role = role.removeprefix("web-")
    args = SimpleNamespace(role=role, lobby=True, exe=GAME / "Orbitals.exe", bind=None,
                           check=False, port=47015, frames="smooth",
                           display="game", sync_loads=True, wait_world=True)
    if role == "offline":
        emit("Открываю игру без сети. Смена режима окна — F11.")
    else:
        args.compatibility = network_compatibility(game)
        args.compatibility.report("checking")
        launch.lobby_module = lambda: lobby_for_gui(args.compatibility)
    import game_status
    import game_health
    if flicker and game_health.enable_timing(GAME):
        emit("Запишу интервалы опроса ввода на один сеанс.")
    with incident_watch.observe(HOME,profile,role,emit) as record:
        if record:
            emit("Журнал событий включён. Сохраню только неполадки на этом ПК.")
        status_emit=record.status if record else emit
        with game_status.observe(GAME, role, presence, status_emit), game_health.observe(launch, HOME, profile, emit, record):
            if online:
                import internet
                return internet.play(launch, args)
            return launch.launch(args)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("action", choices=["install", "verify", "prepare", "host", "join", "offline",
                                      "web-host", "web-join"])
    ap.add_argument("--source", type=Path)
    ap.add_argument("--profile", choices=["smooth", "light"], default="smooth")
    ap.add_argument("--buttons", choices=["auto", "xbox", "playstation", "nintendo"])
    ap.add_argument("--flicker", action="store_true")
    ap.add_argument("--presence", action="store_true")
    args = ap.parse_args()
    source = args.source.resolve() if args.source else None
    init()
    with core.instance_lock(KIT / "build/orbitals-pc"), ExitStack() as controls:
        if args.action == "install":
            install(source, cancellable(controls=controls))
        elif args.action == "verify":
            verify()
        elif args.action == "prepare":
            prepare(cancellable(controls=controls), InstallProgress())
        else:
            return play(args.action, args.profile, args.buttons, args.flicker, args.presence)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Stopped:
        emit("Операция остановлена. Запустите установку или подготовку шейдеров повторно.")
        sys.exit(2)
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError, core.LauncherError) as exc:
        message = str(exc)
        if isinstance(exc, core.nup.NupError) and message == "The NUP archive is truncated.":
            message = "Файл игры неполный. Дождитесь окончания копирования и выберите файл ещё раз."
        elif isinstance(exc, core.LauncherError):
            message = re.sub(r"The installation failed \(code (\d+)\)\. The details are in ",
                             r"Сборка остановилась (код \1). Журнал сборки — ", message)
        emit("Ошибка запуска или установки. " + message)
        sys.exit(1)
