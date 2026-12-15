"""Проверка двух копий через LAN или двух геймпадов офлайн. Windows x64, Python 3.12+.

python -B OrbTools/test_pair.py run --seconds 600
python -B OrbTools/test_pair.py run --solo --height 720 --unlocked --interval 0
python -B OrbTools/test_pair.py status --last 20
python -B OrbTools/test_pair.py shot
python -B OrbTools/test_pair.py send --both A
python -B OrbTools/test_pair.py send --host LEFT --join RIGHT
python -B OrbTools/test_pair.py send --host "0:1,4000:2/3000"
python -B OrbTools/test_pair.py stop

Игра и сеть запускаются только командой run. Скрипт не принимает адреса извне.
Для каждой роли создаётся отдельный каталог. Сохранения пустые, ввод через
script_file движка, кадры через NXRT_VK_SHOT_FILE. Закрытие через WM_CLOSE
только у отдельных исполняемых файлов текущего теста. Нужен свежий снимок при
смене каждой сцены. Обмен пакетами сам по себе ничего не говорит об управлении.

В режиме --solo используется одна игра без LAN. Аргументы --host и --join
управляют P1 и P2. Каждая команда заменяет весь сценарий, неуказанный игрок
отпускает кнопки. Для замеров без автоснимков задайте --interval 0. Частоту
подачи кадров показывает status по последним секундам журнала frames.csv.
"""

import argparse
import csv
import ctypes
from ctypes import wintypes
import math
import os
from pathlib import Path
import re
import secrets
import socket
import subprocess
import sys
import time
from types import SimpleNamespace

KIT = Path(__file__).resolve().parents[1] / "Liftoff-Dev"
BASE = KIT / "build" / "pairs"
ROLES = ("host", "join")
IPS = ("127.0.0.1", "127.0.0.2")
PRESETS = {
    "A": "0:1", "B": "0:2", "X": "0:4", "Y": "0:8", "PLUS": "0:400",
    "LEFT": "0:10000000000/550", "UP": "0:20000000000/550",
    "RIGHT": "0:40000000000/550", "DOWN": "0:80000000000/550",
    "SKIP": "0:2/6500", "IDLE": "",
}


def sequence(text):
    if text.upper() in PRESETS:
        return PRESETS[text.upper()]
    item = r"[0-9]{1,7}:[0-9A-Fa-f]{1,12}(?:/[0-9]{1,7})?"
    if len(text) > 8000 or not re.fullmatch(rf"{item}(?:,{item})*", text):
        raise ValueError(f"Допустимы {', '.join(PRESETS)} или последовательность вида 0:1,500:2/450.")
    return text


def write(path, text):
    # Never publish half a step or a partially written screenshot path.
    tmp = path.with_suffix("." + secrets.token_hex(4) + ".tmp")
    tmp.write_bytes(text.encode("ascii"))
    for _ in range(10):
        try:
            tmp.replace(path)
            return
        except PermissionError:
            time.sleep(.04)
    tmp.replace(path)


def current():
    name = (BASE / "current.txt").read_text(encoding="ascii").strip()
    if not re.fullmatch(r"[0-9]{8}-[0-9]{6}-[a-f0-9]{6}", name):
        raise ValueError("Неизвестный каталог теста.")
    folder = BASE / name
    if folder.resolve().parent != BASE.resolve() or not folder.is_dir():
        raise ValueError("Каталог теста недоступен.")
    return folder


def roles_for(folder):
    return ("solo",) if (folder / "solo").is_dir() else ROLES


def send_inputs(folder, inputs):
    stamp = time.time_ns()
    if "solo" in roles_for(folder):
        # backend_win32.c keeps P2 connected only if its script line is nonempty.
        p1, p2 = (inputs.get(role) or "0:0" for role in ROLES)
        write(folder / "solo/pad.txt", f"step-{stamp}\n{p1}\n{p2}\n")
        print(f"P1 {p1} · P2 {p2}")
    else:
        for role, script in inputs.items():
            write(folder / role / "pad.txt", f"step-{stamp}\n{script}\n\n")
            print(role, script or "IDLE")


def capture(folder, wait=False):
    name = f"frame-{time.time_ns() // 1_000_000}.png"
    requested = []
    for role in roles_for(folder):
        run = folder / role
        control = run / "capture.txt"
        if control.exists():
            print(f"{role} ещё ждёт кадр по предыдущему запросу.")
            continue
        write(control, name)
        requested.append(run / name)
    if wait:
        until = time.monotonic() + 8
        for path in requested:
            while not png_complete(path) and time.monotonic() < until:
                time.sleep(.10)
            print("Кадр" if png_complete(path) else "Ожидается", path)


def png_complete(path):
    try:
        with path.open("rb") as f:
            f.seek(-12, 2)
            return f.read() == b"\x00\x00\x00\x00IEND\xaeB\x60\x82"
    except OSError:
        return False


def latest(run):
    return next((p for p in sorted(run.glob("frame-*.png"), reverse=True) if png_complete(p)), None)


def read_log(path, size=None):
    if not path.is_file():
        return ""
    with path.open("rb") as stream:
        if size:
            stream.seek(max(0, path.stat().st_size - size))
        return stream.read().decode("utf-8", "replace")


def report_frames(run, last):
    # frames.csv uses the runtime's monotonic clock, independent of scripted inputs.
    frames = run / "frames.csv"
    if not frames.is_file():
        return False
    try:
        here = str(Path(__file__).resolve().parent)
        if here not in sys.path:
            sys.path.insert(0, here)
        from fps import describe, measure, timestamps
        with frames.open(encoding="utf-8-sig", errors="replace", newline="") as stream:
            data = measure(timestamps(stream), last=last)
        describe(data)
        return True
    except (ImportError, OSError, csv.Error, ValueError, OverflowError) as error:
        print(f"Замер FPS пока недоступен. {error}")
        return False


def summarize(folder, last=15):
    print(folder)
    roles = roles_for(folder)
    success = True
    for role in roles:
        run = folder / role
        log = read_log(run / "launcher.log")
        tail = read_log(run / "Orbitals.log", 131072)
        newest = latest(run)
        events = [s for s in tail.splitlines() if any(
            k in s for k in ("input script file:", "input test:", "LAN: ", "screenshot:", "FATAL", "Exit."))]
        title = "Офлайн · P1 и P2" if role == "solo" else role
        print(f"\n{title} · последний кадр {newest or 'пока нет'}")
        print("\n".join(log.splitlines()[-5:] + events[-4:]))
        frames = report_frames(run, last)
        if role == "solo":
            print("Получен снимок офлайн." if newest else "Снимка пока нет. Для ручного снимка используйте shot.")
            return frames or newest is not None
        success &= "Game packets exchanged." in log and (frames or newest is not None)
    print("Есть двусторонний игровой трафик и кадры от двух процессов." if success
          else "Двусторонний трафик и оба кадра пока не подтверждены.")
    print("Для проверки кооператива сравните движения обоих героев на двух экранах.")
    return success


def close_owned_windows(executables):
    """The runtime may relaunch for address space. Match only test image paths."""
    user, kernel = ctypes.WinDLL("user32"), ctypes.WinDLL("kernel32")
    cb = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    user.EnumWindows.argtypes = cb, wintypes.LPARAM
    user.GetClassNameW.argtypes = wintypes.HWND, wintypes.LPWSTR, ctypes.c_int
    user.GetWindowThreadProcessId.argtypes = wintypes.HWND, ctypes.POINTER(wintypes.DWORD)
    user.PostMessageW.argtypes = wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM
    kernel.OpenProcess.argtypes = wintypes.DWORD, wintypes.BOOL, wintypes.DWORD
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = (wintypes.HANDLE,)
    kernel.QueryFullProcessImageNameW.argtypes = (
        wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD))

    @cb
    def visit(hwnd, unused):
        name = ctypes.create_unicode_buffer(96)
        user.GetClassNameW(hwnd, name, len(name))
        if name.value != "SwitchRecompWnd":
            return True
        pid = wintypes.DWORD()
        user.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        handle = kernel.OpenProcess(0x1000, False, pid.value)  # PROCESS_QUERY_LIMITED_INFORMATION
        if handle:
            try:
                buf = ctypes.create_unicode_buffer(32768)
                n = wintypes.DWORD(len(buf))
                if (kernel.QueryFullProcessImageNameW(handle, 0, buf, ctypes.byref(n))
                        and Path(buf.value) in executables):
                    user.PostMessageW(hwnd, 0x0010, 0, 0)
            finally:
                kernel.CloseHandle(handle)
        return True

    user.EnumWindows(visit, 0)


def free_port():
    # Request a port on loopback only. Both peers must use the same local port.
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as host, \
            socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as join:
        host.bind((IPS[0], 0))
        port = host.getsockname()[1]
        join.bind((IPS[1], port))
        return port


def launch_args(role, run, port):
    options = []
    if role != "solo":
        idx = ROLES.index(role)
        options = [IPS[1 - idx], "--bind", IPS[idx], "--port", str(port), "--wait-world"]
    return [sys.executable, "-B", "-u", str(KIT / "tools/native_lan/launch.py"),
            "offline" if role == "solo" else role, *options, "--frames", "smooth",
            "--exe", str(run / "Orbitals.exe")]


def shader_env(launch, game, env):
    # Resolve everything from the actual installation. It is four levels up from
    # some session directories, beyond the native runtime's three-parent search.
    tools = launch.configure_graphics(game.root, env)
    if tools is None or not all(p.is_file() for p in (
            Path(env.get("SWR_PYTHON", "")), Path(env.get("DOTNET_ROOT", "")) / "dotnet.exe",
            Path(env.get("NXSHADER_TOOLS", "")) / "spirv-val.exe")):
        raise ValueError("Нет транслятора, Python, .NET или SPIR-V Tools в исходной установке.")
    if "NXRT_SHADER_CACHE" in env:
        prepared = Path(env["NXRT_SHADER_CACHE"]).resolve(strict=True)
        if not launch.prepared_counts(prepared):
            raise ValueError("Подготовленный кэш не прошёл проверку.")
        env["NXRT_SHADER_CACHE"] = str(prepared)
        print(f"Подготовленные шейдеры в {prepared}")
    else:
        # Unprepared runs still use the installed live translator and a persistent cache.
        fallback = BASE / "cache" / "shaders"
        fallback.mkdir(parents=True, exist_ok=True)
        env["NXRT_SHADER_CACHE"] = str(fallback)
        print("Подготовленного кэша нет. Возможны паузы при переводе шейдеров.")
    return tools.resolve(strict=True)


def game_environment(env, vk, role):
    # One audible mix on this PC. Only a second, simultaneous test client
    # is silent, to avoid playing the same dialogue twice with an echo.
    result = dict(env, NXRT_VK_CACHE_DIR=str(vk))
    if role == "join":
        result["SWR_AUDIO_MUTE"] = "1"
    return result


def web_pair(procs, env, folder=None):
    import threading
    import queue
    events = queue.Queue()
    def output(role, process):
        logfile = (folder / role / "launcher.log").open("xb") if folder else None
        try:
            for line in process.stdout:
                txt = line.decode("utf-8","replace").strip()
                if txt.startswith(("@pair ", "@copy ", "@confirm")):
                    events.put((role,txt))
                elif logfile:
                    logfile.write(line)
                    logfile.flush()
                elif txt:
                    print(role,txt,flush=True)
        finally:
            if logfile:
                logfile.close()
            events.put((role,"EOF"))
    for role in ROLES:
        cmd = [sys.executable, "-B","-u","-X","utf8",str(Path(__file__).with_name("internet.py")),role]
        child_env = env
        if folder:
            vk = BASE / "cache" / role / "vk"
            vk.mkdir(exist_ok=True, parents=True)
            child_env = game_environment(env, vk, role)
            cmd.append(str(folder / role / "Orbitals.exe"))
        p = procs[role] = subprocess.Popen(cmd,cwd=KIT,env=child_env,stdin=subprocess.PIPE,
                         stdout=subprocess.PIPE, stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
        threading.Thread(target=output,args=(role,p),daemon=True).start()
    codes = {}
    confirm = False
    try:
        while not confirm or len(codes) != 2:
            role, msg = events.get(timeout=40)
            if msg == "EOF":
                raise RuntimeError("Второй процесс не завершил обмен кодами.")
            if msg.startswith("@copy "):
                dst = procs["join" if role=="host" else "host"].stdin
                dst.write(msg[6:].encode("ascii")+b"\n")
                dst.flush()
            if msg.startswith("@pair "):
                codes[role] = msg[6:]
            if msg == "@confirm":
                confirm = True
        if codes["host"] != codes["join"]:
            raise RuntimeError("Коды подтверждения не совпадают.")
        procs["host"].stdin.write(b"!approve\n")
        procs["host"].stdin.flush()
        print("WebRTC    приглашение, ответ и шестизначный код проверены.",flush=True)
    except BaseException:
        for p in procs.values():
            p.stdin.close()
        raise


def run_pair(seconds, interval, solo=False, unlocked=False, height=720, internet=False, *, benchmark=None):
    if benchmark and (not solo or internet or unlocked):
        raise ValueError('Автотест работает только в отдельной локальной сессии.')
    if os.name != "nt":
        raise ValueError("Требуется Windows.")
    sys.path.insert(0, str(KIT))
    from launcher import core
    from tools.native_lan import launch

    game = core.installation(KIT / "games" / "Orbitals")
    core.require_supported_game(game.ids)
    if launch.build_id(game.root / core.DATA) != launch.FULL_BUILD:
        raise ValueError("Нужна полная версия 1.0.5.")
    exe = benchmark.runtime if benchmark else game.root / core.EXE
    markers = exe.read_bytes()
    if b"NXRT_VK_STAGGER_COOLING" not in markers or (not solo and not all(
            word in markers for word in (b"--check-lan", b"SWR_LAN_WAIT_WORLD"))):
        raise ValueError("Сборка не поддерживает LAN, World Wait или Smooth.")
    roles = ("solo",) if solo else ROLES
    port = None if solo else free_port()
    folder = BASE / (time.strftime("%Y%m%d-%H%M%S-") + secrets.token_hex(3))
    folder.mkdir(parents=True)
    env = {k: v for k, v in os.environ.items() if not k.startswith(("NXRT_", "SWR_"))}
    tools = shader_env(launch, game, env)
    if benchmark:
        env.update(benchmark.settings)
    env.update(SWR_PORTRAIT_WINDOW="1",
               SWR_WINDOW_SIZE="2560x1440" if height == 1440 else "720x405",
               SWR_FPS_COUNTER="1", SWR_INPUT_CLOCK="game", NXRT_VK_SHOT_FILE="capture.txt",
               NXRT_VK_LOG_RES="1", PYTHONUTF8="1")
    if unlocked:
        env.update(SWR_DISPLAY_UNLOCKED="1", NXRT_VK_PRESENT="immediate")
    if not solo:
        env.update(SWR_LAN_KEY=secrets.token_hex(16), SWR_LAN_REPORT_ID=secrets.token_hex(4))
    mode = "Офлайн с двумя геймпадами" if solo else f"Две локальные роли на UDP {port}"
    target = "без лимита" if unlocked else "цель 60 FPS"
    display_h = 1080 if env.get("SWR_PC_PROFILE")=="light" else height
    print(f"{mode} · {display_h}p · {target}. Результаты в {folder}", flush=True)
    for role in roles:
        saves = folder / ("saves-" + role)
        saves.mkdir()
        if benchmark:
            benchmark.copy_saves(saves, folder)
        # A fresh executable image gives event routing an unambiguous per-role path.
        run = core.session_directory(game, SimpleNamespace(saves=saves), run=folder / role,
                                     runtime_override=exe)
        if (game.root / "pad_art").is_dir():
            core.link_directory(run / "pad_art", (game.root / "pad_art").resolve())
        if unlocked:
            sys.path.insert(0, str(Path(__file__).resolve().parent))
            import bridge
            overlay = run / core.DATA / "romfs_overlay"
            if overlay.resolve() != overlay.absolute():
                raise ValueError("Для теста требуется изолированная папка настроек.")
            bridge.unlock_engine(overlay, run / core.DATA)
        local_tools = launch.check_shader_layout(run, env)
        if local_tools is None or local_tools.resolve(strict=True) != tools:
            raise ValueError("В папке теста недоступен штатный транслятор шейдеров.")
        # The script controller timer pauses during stalls. The game timeout uses
        # wall time and guards against the parent being closed before WM_CLOSE.
        pads = "script=0:0\nscript2=0:0\n" if solo else ""
        size = ("display_resolution=1440\nscene_resolution=0\nresolution=1\n"
                "game_dynamic_resolution=0\ndynamic_resolution=0\nshadows=1" if height == 1440
                else f"scene_resolution={height}")
        write(run / "Orbitals.ini", f"fullscreen=0\ndocked=1\nlanguage=10\n{size}\n"
              "keyboard_player=1\nmouse_right_stick=0\nvibration=0\nlsfg=0\nscript_file=pad.txt\n"
              f"{pads}seconds={seconds + 25}\n")
        write(run / "pad.txt", "boot\n0:0\n0:0\n" if solo else "boot\n\n\n")
    write(BASE / "current.txt", folder.name)
    procs = {}
    try:
        if internet:
            web_pair(procs,env,folder)
        for role in (() if internet else roles):
            run = folder / role
            vk = (benchmark.cache if benchmark else None) or BASE / "cache" / role / "vk"
            vk.mkdir(parents=True, exist_ok=True)
            with (run / "launcher.log").open("xb") as log:
                procs[role] = subprocess.Popen(launch_args(role, run, port), cwd=KIT,
                    env=game_environment(env, vk, role),
                    stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT,
                    creationflags=subprocess.CREATE_NO_WINDOW)
        start = time.monotonic()
        deadline = start + seconds
        next_shot = start + min(12, interval, seconds / 2)
        while time.monotonic() < deadline and not (folder / "STOP").exists():
            if any(p.poll() is not None for p in procs.values()):
                break
            if benchmark:
                benchmark.tick(folder)
                if benchmark.done:
                    break
            if interval and time.monotonic() >= next_shot:
                capture(folder)
                next_shot = time.monotonic() + interval
            time.sleep(min(.012 if benchmark else .25, max(0, deadline - time.monotonic())))
    finally:
        # Only send an ordinary close request. The runtime timer is a fallback.
        until = time.monotonic() + 22
        while any(p.poll() is None for p in procs.values()) and time.monotonic() < until:
            close_owned_windows({folder / role / core.EXE for role in procs})
            time.sleep(.7)
        codes = {role: p.poll() for role, p in procs.items()}
        print("Коды завершения", codes)
        write(folder / "finished.txt", str(codes))
        if None in codes.values():
            print("Не все окна ответили на WM_CLOSE. Остаётся таймер движка.")
    return 0 if summarize(folder) and all(c == 0 for c in codes.values()) else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    cmds = parser.add_subparsers(dest="action", required=True)
    run = cmds.add_parser("run")
    run.add_argument("--seconds", type=int, default=600)
    run.add_argument("--interval", type=int, default=25, help="интервал автоснимков, секунд. Ноль отключает их")
    run.add_argument("--solo", action="store_true", help="одна игра офлайн с двумя виртуальными геймпадами")
    run.add_argument("--internet", action="store_true", help="Два процесса через WebRTC только на этом ПК")
    cmds.add_parser("channel")
    run.add_argument("--unlocked", action="store_true", help="измерить производительность без лимита кадров")
    run.add_argument("--height", type=int, choices=(540, 720, 1080, 1440), default=1440, help="высота 3D-сцены")
    send = cmds.add_parser("send")
    send.add_argument("--host")
    send.add_argument("--join")
    send.add_argument("--both")
    send.add_argument("--after", type=float, default=2.5, help="снимки через N секунд, 0 отключает")
    for name in ("shot", "stop"):
        cmds.add_parser(name)
    status = cmds.add_parser("status")
    status.add_argument("--last", type=float, default=15, help="последние N секунд записи frames.csv")
    args = parser.parse_args()
    if args.action == "channel":
        processes = {}
        web_pair(processes,dict(os.environ))
        codes = [p.wait(timeout=20) for p in processes.values()]
        return int(any(codes))
    if args.action == "run":
        if not (10 <= args.seconds <= 1800 and (args.interval == 0 or 5 <= args.interval <= 1800)):
            parser.error("Время теста 10–1800 секунд, интервал 0 или 5–1800 секунд.")
        if args.solo and args.internet:
            parser.error("Нельзя совместить --solo и --internet")
        return run_pair(args.seconds, args.interval, args.solo, args.unlocked, args.height, args.internet)
    folder = current()
    if args.action == "status":
        if not math.isfinite(args.last) or args.last <= 0:
            parser.error("Укажите положительное число секунд.")
        summarize(folder, args.last)
        return 0
    if (folder / "finished.txt").exists():
        raise ValueError("Этот тест завершён.")
    if args.action == "stop":
        write(folder / "STOP", "stop")
        return 0
    if args.action == "send":
        if not (args.both or args.host or args.join) or (args.both and (args.host or args.join)):
            parser.error("Укажите --both либо --host и/или --join.")
        if not 0 <= args.after <= 180:
            parser.error("Задержка снимка 0–180 секунд.")
        inputs = {role: sequence(args.both or getattr(args, role))
                  for role in ROLES if args.both or getattr(args, role)}
        send_inputs(folder, inputs)
        if not args.after:
            return 0
        time.sleep(args.after)
    capture(folder, wait=True)
    return 0


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        if stream is not None and not stream.isatty():
            stream.reconfigure(encoding="utf-8")
    try:
        sys.exit(main())
    except (OSError, ValueError, RuntimeError) as error:
        sys.exit(str(error))
