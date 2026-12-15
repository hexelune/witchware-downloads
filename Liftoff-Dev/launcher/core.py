# SwitchRecomp - Copyright 2026 MZ Labs

"""Local installations, save profiles, and native game processes."""

import errno
import hashlib
import json
import logging
import mmap
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import threading
import time
from configparser import ConfigParser, Error as ConfigError
from contextlib import ExitStack, contextmanager
from dataclasses import dataclass
from datetime import datetime
from logging.handlers import RotatingFileHandler
from pathlib import Path
from types import SimpleNamespace
from uuid import uuid4

from module_build import staging_directory

from . import VERSION, graphics, lan, nup, nup_codec
from .tasks import Stopped, Task

REPO = Path(__file__).resolve().parent.parent
WINDOWS = os.name == "nt"
EXE = "Orbitals.exe" if WINDOWS else "Orbitals"
MODULE = "Orbitals_code.dll" if WINDOWS else "Orbitals_code.so"
DATA = "Orbitals_data"
MODULE_NAMES = ("rtld", "main", "sdk", *(f"subsdk{i}" for i in range(10)))
PAKS = ("global.ucas", "global.utoc", "Orbitals-Switch2.pak",
        "Orbitals-Switch2.ucas", "Orbitals-Switch2.utoc")
PAK_DIR = Path("Orbitals/Content/Paks")
SAVE_KINDS = {"user", "system", "device", "bcat", "cache", "temp"}
SAVE_NAMES = {"AutoSave", "OrbInputUserSettings", "ProfileSave", "SharedGameSettings"}
ISSUES_URL = "https://github.com/Dimi-Sama/OrbitalsPCRecomp/issues"
FOV_CHOICES = tuple(range(70, 151, 5))   # camera field of view in percent of the game's own (runtime key fov)
DEFAULT_SETTINGS = {
    "mode": "Portable", "display": "Windowed", "size": "1280x720",
    "upscale": "Standard", "stretch_wide": False, "vsync": True, "volume": 100, "keyboard": 1, "wb_gpu": None,
    "mouse_camera": None, "mouse_sensitivity": None, "vibration": True, "fps_counter": False, "fps_counter_corner": "Top left",
    "fps": "30 (reference)", "gfx_preset": "High", "tv_resolution": "1080p (console)", "fov": 100,
    "button_layout": "Nintendo", "gyro": "Off", "gyro_sensitivity_x": 1.5, "gyro_sensitivity_y": 1.5,
    "gyro_button": "Touchpad click", "gyro_button_mode": "Hold to pause", "gyro_calibrate": False,
    "sync_target_fence": False, "completion_wake": False, "fps_unlocked": False,
    "wb_base_device": False, "precise_fma": False,
}
# The in-game FPS counter's corners, in the order of the runtime's SWR_FPS_COUNTER_CORNER (0 to 3) and its fps_counter_corner
FPS_COUNTER_CORNERS = ("Top left", "Top right", "Bottom left", "Bottom right")
# Orbitals.ini values of the controls settings; Nintendo is the game as it is.
BUTTON_LAYOUTS = {"Nintendo": None, "Xbox": "xbox", "PlayStation": "playstation"}
GYRO_MODES = {"Off": "off", "Always": "always", "While aiming (left trigger)": "aim"}
GYRO_BUTTONS = {"Touchpad click": "touchpad", "Mute button": "mute", "Left paddle": "paddle_left", "Right paddle": "paddle_right",
                "L3": "l3", "R3": "r3", "None": "none"}
GYRO_BUTTON_MODES = {"Hold to pause": "pause", "Press to toggle": "toggle"}
GYRO_SENSITIVITIES = tuple(step / 4 for step in range(2, 17))   # 0.5 to 4.0
# setting values saved by the launcher's earlier French interface, read as today's
LEGACY_VALUES = {"Fenêtré": "Windowed", "Sans bordure": "Borderless",
                 "30 (référence)": "30 (reference)", "60 (expérimental)": "60 (experimental)"}
LOG = logging.getLogger("orbitals")


class LauncherError(ValueError):
    """An error that can be shown to a player; `copy`: a command the launcher puts on the clipboard with it (a package install)."""

    def __init__(self, message, copy=None):
        super().__init__(message)
        self.copy = copy


def data_home():
    if WINDOWS:
        return Path(os.environ.get("LOCALAPPDATA") or Path.home() / "AppData/Local") / "OrbitalsLauncher"
    return Path(os.environ.get("XDG_DATA_HOME") or Path.home() / ".local/share") / "orbitals-launcher"


def portable_kit():
    appimage = os.environ.get("ORBITALS_APPIMAGE")
    kit = Path(appimage).resolve().parent if appimage else REPO
    return kit if (kit / "portable.txt").is_file() else None


def stored_path(path, kit):
    path = Path(path).resolve()
    return str(path.relative_to(kit) if kit and path.is_relative_to(kit) else path)


def migrate_portable_data(source, destination, kit):
    if os.path.lexists(destination):
        raise LauncherError("The portable data folder already exists. Its contents were kept.")
    with instance_lock(source), staging_directory(destination.parent, ".portable-") as scratch:
        stage = Path(scratch) / "data"
        stage.mkdir()
        with read_local(source, Path("launcher.json")) as file:
            config = json.load(file)
        for key in ("install", "source"):
            if config.get(key) and Path(config[key]).is_absolute():
                config[key] = stored_path(config[key], kit)
        (stage / "launcher.json").write_bytes(json_bytes(config))

        def ignore_runs_and_check(directory, names):
            folder = Path(directory)
            ignored = {"runs"} if folder.parent in (source / "profiles", source / "archived-profiles") else set()
            for name in set(names) - ignored:
                safe_entry(folder / name)
            return ignored

        for name in ("profiles", "archived-profiles", "shader-cache"):
            folder = source / name
            if os.path.lexists(folder):
                safe_entry(folder)
                shutil.copytree(folder, stage / name, ignore=ignore_runs_and_check)
        if os.path.lexists(destination):
            raise LauncherError("The portable data folder already exists. Its contents were kept.")
        stage.rename(destination)


@contextmanager
def instance_lock(root):
    root.mkdir(parents=True, exist_ok=True)
    with (root / ".lock").open("a+b") as lock:
        lock.seek(0)
        try:
            if WINDOWS:
                import msvcrt
                msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(lock.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as exc:
            raise LauncherError("The launcher is already open for this data folder.") from exc
        yield


def log_failure(event, reason, paths=(), **fields):
    """An ERROR line that says why, on one line, without user folders or identifiers: players paste launcher.log into issues."""
    from .reports import scrub   # reports imports this module
    details = "".join(f" {name}={value}" for name, value in fields.items())
    lines = scrub(str(reason), paths).splitlines()
    LOG.error("event=%s%s reason=%s", event, details, " | ".join(lines)[:800])


@contextmanager
def setup_logging(root):
    directory = root / "logs"
    directory.mkdir(parents=True, exist_ok=True)
    handler = RotatingFileHandler(directory / "launcher.log", maxBytes=512_000,
                                  backupCount=3, encoding="utf-8")
    handler.setFormatter(logging.Formatter(
        "%(asctime)s %(levelname)s %(message)s", "%Y-%m-%dT%H:%M:%S%z"))
    LOG.setLevel(logging.INFO)
    LOG.addHandler(handler)
    LOG.info("event=start launcher=%s", VERSION)
    try:
        yield
    finally:
        LOG.removeHandler(handler)
        handler.close()


@contextmanager
def atomic_output(destination):
    destination.parent.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(dir=destination.parent, prefix=".orbitals-")
    os.close(fd)
    temporary = Path(name)
    try:
        yield temporary
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)


def json_bytes(value):
    return (json.dumps(value, ensure_ascii=False, indent=2) + "\n").encode("utf-8")


def write_text(path, text):
    with atomic_output(path) as temporary:
        temporary.write_text(text, encoding="utf-8")


def timestamp():
    return datetime.now().strftime("%Y%m%d-%H%M%S") + "-" + uuid4().hex[:8]


def safe_entry(path):
    info = path.lstat()
    if (path.is_symlink() or getattr(info, "st_file_attributes", 0) &
            getattr(stat, "FILE_ATTRIBUTE_REPARSE_POINT", 0)):
        raise LauncherError(f"Link or junction refused ({path.name}).")
    if not (stat.S_ISREG(info.st_mode) or stat.S_ISDIR(info.st_mode)):
        raise LauncherError(f"Unsupported file type ({path.name}).")
    return info


def tree_files(root, *, max_files=50_000):
    if not stat.S_ISDIR(safe_entry(root).st_mode):
        raise LauncherError(f"Select a folder ({root.name}).")
    files = {}
    stack = [root]
    seen = 0
    while stack:
        directory = stack.pop()
        for entry in sorted(directory.iterdir()):
            seen += 1
            if seen > max_files:
                raise LauncherError("This folder holds too many files.")
            info = safe_entry(entry)
            if stat.S_ISDIR(info.st_mode):
                stack.append(entry)
            else:
                files[entry.relative_to(root)] = info.st_size
    return files


@contextmanager
def read_local(root, relative):
    """Open a known relative path without traversing linked components below root."""
    if relative.anchor or not relative.parts or ".." in relative.parts:
        raise LauncherError("Invalid file path.")
    path = root
    safe_entry(root)
    for part in relative.parts:
        path /= part
        info = safe_entry(path)
    if not stat.S_ISREG(info.st_mode):
        raise LauncherError(f"A regular file was expected ({path.name}).")
    with path.open("rb") as stream:
        if not os.path.samestat(info, os.fstat(stream.fileno())):
            raise LauncherError(f"File changed while it was read ({path.name}).")
        yield stream


def copy_files(source, destination, files, progress=lambda _: None):
    written = 0
    for relative, size in files.items():
        target = destination / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        with read_local(source, relative) as input_file, target.open("xb") as output_file:
            remaining = size
            while remaining:
                block = input_file.read(min(4 * 1024 * 1024, remaining))
                if not block:
                    raise LauncherError(f"The file changed ({relative.name}).")
                output_file.write(block)
                remaining -= len(block)
                written += len(block)
                progress(written)
            if input_file.read(1):
                raise LauncherError(f"The file changed ({relative.name}).")


def build_ids(exefs):
    ids = {}
    for name in MODULE_NAMES:
        path = exefs / name
        if path.is_file():
            with path.open("rb") as file:
                header = file.read(0x60)
            if len(header) < 0x60 or header[:4] != b"NSO0" or not any(header[0x40:0x60]):
                raise LauncherError(f"Unreadable ExeFS module ({name}).")
            ids[name] = header[0x40:0x60].hex()
    if not {"main", "rtld", "sdk"}.issubset(ids) or not (exefs / "main.npdm").is_file():
        raise LauncherError("Incomplete ExeFS: Orbitals needs main, rtld, sdk and main.npdm.")
    return ids


# From v0.1.7 Liftoff supports game update 1.0.5 only (one executable build: its hooks, tests and shader caches). The base game
# 1.0.0 keeps working with OrbitalsPCRecomp v0.1.6; its support stays in the Git history.
SUPPORTED_MAIN_BUILD = "d6efcc0a51c1c792e1a83d986077ce97"
BASE_GAME_MAIN_BUILD = "0f8ef52cf4eee37628f366a539d5d6ad"
UNSUPPORTED_GAME_TEXT = ("This is version 1.0.0 of the game. From v0.1.7 Orbitals PC Recomp supports game update 1.0.5 only. Install it "
                         "from your own copy: a NUP with the base game and the 1.0.5 update, or the folder with both applied. Your saves "
                         "are kept: they belong to the profile. To keep playing 1.0.0, stay on Orbitals PC Recomp v0.1.6.")


def game_supported(ids):
    return ids.get("main", "")[:32] == SUPPORTED_MAIN_BUILD


def check_game_version(exefs):
    """Before setup: refuse a game build v0.1.7 does not support. An ExeFS whose main is not a readable NSO is left to setup's own checks."""
    try:
        with (Path(exefs) / "main").open("rb") as file:
            header = file.read(0x60)
    except OSError:
        return
    if len(header) == 0x60 and header[:4] == b"NSO0" and any(header[0x40:0x60]):
        require_supported_game({"main": header[0x40:0x60].hex()})


def require_supported_game(ids):
    if game_supported(ids):
        return
    main = ids.get("main", "")[:32]
    if main == BASE_GAME_MAIN_BUILD:
        raise LauncherError(UNSUPPORTED_GAME_TEXT)
    found = f"Found main build {main.upper()}. " if main else ""
    raise LauncherError(f"This game build is not supported. {found}Orbitals PC Recomp needs game update 1.0.5 "
                        f"with main build {SUPPORTED_MAIN_BUILD.upper()}.")


def validate_romfs(romfs):
    paks = romfs / PAK_DIR
    if not all((paks / name).is_file() and (paks / name).stat().st_size for name in PAKS):
        raise LauncherError("Incomplete RomFS: the Orbitals-Switch2 and global containers are needed.")


def display_version(root):
    for relative in ("control.nacp", "control/control.nacp"):
        try:
            with read_local(root, Path(relative)) as file:
                file.seek(0x3060)
                value = file.read(16).split(b"\0", 1)[0].decode("ascii")
            if re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9.+ _-]{0,15}", value):
                return value
        except (OSError, LauncherError, UnicodeError):
            continue
    return None


@dataclass(frozen=True)
class Installation:
    root: Path
    exefs: Path
    romfs: Path
    ids: dict
    version: str | None

    @property
    def exe(self):
        return self.root / EXE

    @property
    def saves(self):
        return self.root / DATA / "save"


class InstallationLinksMissing(LauncherError):
    pass


def installation_root(root):
    try:
        root = root.resolve(strict=True)
    except (FileNotFoundError, NotADirectoryError) as error:
        raise LauncherError("The installation folder could not be found. Select the folder where you moved Orbitals.") from error
    if (root / ".orbitals-update.json").is_file() and any(not (root / name).is_file() for name in (EXE, MODULE)):
        from . import code_update

        with instance_lock(root / code_update.LOCK):
            code_update.recover(root)
    for name in (EXE, MODULE):
        file = root / name
        try:
            info = file.stat()
        except PermissionError as error:
            raise LauncherError(f"Windows denies access to {name}. Open a terminal as administrator and run:\n"
                                f'icacls "{file}" /reset') from error
        except (FileNotFoundError, NotADirectoryError):
            info = None
        if info is None or not stat.S_ISREG(info.st_mode) or info.st_size == 0:
            raise LauncherError(f"{name} is missing or empty.")
    with (root / EXE).open("rb") as file:
        header = file.read(4)
    if not (header.startswith(b"MZ") if WINDOWS else header == b"\x7fELF" and os.access(root / EXE, os.X_OK)):
        raise LauncherError("The executable does not match this platform or cannot be run.")
    return root


def installation(root, *, template=False):
    root = installation_root(root)
    required = ("exefs",) if template else ("exefs", "romfs")
    missing = [name for name in required if not (root / DATA / name).is_dir()]
    if missing:
        raise InstallationLinksMissing("The ExeFS or RomFS folder could not be found. "
                                       "Select this installation and reconnect the extracted game files.")
    exefs = (root / DATA / "exefs").resolve()
    romfs = (root / DATA / "romfs").resolve()
    ids = build_ids(exefs)
    if not template:
        validate_romfs(romfs)
    return Installation(root, exefs, romfs, ids, installed_game_version(root / DATA, ids["main"]))


def installed_game_version(data, build_id):
    try:
        with read_local(data, Path(".orbitals-nup.json")) as file:
            receipt = json.loads(file.read(4096))
        if isinstance(receipt, dict) and receipt.get("main_build_id") == build_id:
            version = receipt.get("version")
            if isinstance(version, str) and re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9.+ _-]{0,31}", version):
                return version
    except (OSError, LauncherError, ValueError):
        pass
    return display_version(data)


def repair_installation(root, source):
    """Reconnect missing data to the existing compiled native module."""
    root = installation_root(root)
    source = source.resolve()
    data = root / DATA
    if os.path.lexists(data):
        if not stat.S_ISDIR(safe_entry(data).st_mode):
            raise LauncherError("Orbitals_data must be a local directory.")
    targets = {name: (source / name).resolve() for name in ("exefs", "romfs")}
    if any(path.is_relative_to(data) for path in targets.values()):
        raise LauncherError("Select the extracted copy that contains the original ExeFS and RomFS folders.")
    ids = build_ids(targets["exefs"])
    validate_romfs(targets["romfs"])
    with (root / MODULE).open("rb") as file, mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as module:
        if any(module.find(bytes.fromhex(build_id)) < 0 for build_id in ids.values()):
            raise LauncherError("The extracted ExeFS does not match this recompiled game. Select the original copy.")

    missing = []
    for name in targets:
        path = data / name
        if not path.is_dir():
            if os.path.lexists(path) and not (path.is_symlink() or path.is_junction()):
                raise LauncherError(f"{name} already contains a file. Choose a different installation folder.")
            missing.append(name)
    if "exefs" not in missing and build_ids(data / "exefs") != ids:
        raise LauncherError("The selected game copy does not match the installation's ExeFS.")
    if "romfs" not in missing:
        validate_romfs(data / "romfs")
    data.mkdir(exist_ok=True)
    from . import code_update

    with instance_lock(root / code_update.LOCK), instance_lock(data), \
            staging_directory(data, ".reconnect-") as work:
        stage = Path(work)
        for name in missing:
            link_directory(stage / name, targets[name])
        backed_up = []
        added = []
        try:
            for name in missing:
                path = data / name
                if os.path.lexists(path):
                    if not (path.is_symlink() or path.is_junction()) or path.is_dir():
                        raise LauncherError(f"{name} changed while reconnecting the game. Select the installation again.")
                    path.rename(stage / (name + ".old"))
                    backed_up.append(name)
                (stage / name).rename(path)
                added.append(name)
            game = installation(root)
            code_update.assert_launchable(game)
            return game
        except (OSError, LauncherError):
            for name in reversed(added):
                (data / name).rename(stage / name)
            for name in reversed(backed_up):
                (stage / (name + ".old")).rename(data / name)
            raise


def detect_installation():
    candidates = (REPO / "games/Orbitals", REPO, REPO / "build/orbitals-linux",
                  REPO / "build/orbitals-debug/orbitals-dev-win64", REPO.parent / "Switch2RECOMP")
    for candidate in candidates:
        try:
            return installation(candidate)
        except (OSError, LauncherError):
            continue
    return None


GAMEPAD_INVENTORY = "Orbitals gamepad inventory v1"


def gamepad_inventory(game):
    """Run the same detection backend as the game without starting an Orbitals session."""
    bundled = "runtime_win64_win32.exe" if WINDOWS else "runtime_linux_x11"
    candidates = ([game.exe] if game else []) + [REPO / "bin" / bundled]
    for path in candidates:
        try:
            with path.open("rb") as binary, mmap.mmap(binary.fileno(), 0, access=mmap.ACCESS_READ) as data:
                # Older binaries treat unknown arguments as a request to start the game.
                if data.find(GAMEPAD_INVENTORY.encode("ascii")) < 0:
                    continue
        except (OSError, ValueError):
            continue
        try:
            env = dict(os.environ)
            env.pop("SWR_GAMEPAD_BACKEND", None)
            result = subprocess.run([str(path), "--list-gamepads"], cwd=path.parent, capture_output=True,
                                    encoding="utf-8", errors="replace", timeout=5, stdin=subprocess.DEVNULL,
                                    env=env,
                                    creationflags=subprocess.CREATE_NO_WINDOW if WINDOWS else 0)
        except (OSError, subprocess.SubprocessError) as err:
            raise LauncherError("Could not check the connected controllers.") from err
        lines = result.stdout.splitlines()
        if (result.returncode or len(lines) < 2 or lines[0] != GAMEPAD_INVENTORY
                or not lines[1].startswith("backend\t")):
            raise LauncherError("The runtime returned an invalid controller list.")
        devices = []
        for line in lines[2:]:
            kind, _, fields = line.partition("\t")
            mapped, _, name = fields.partition("\t")
            if kind == "pad" and mapped in ("0", "1") and name:
                devices.append((name[:96], mapped == "1"))
        return lines[1].split("\t", 1)[1], devices
    raise LauncherError("Controller detection needs an updated Orbitals runtime.")


# ---- Adaptive AOT: the functions the game ran in the interpreter, recorded on this PC for this exact game build ----
# The runtime appends every guest entry it had to interpret to Orbitals.hints next to its executable (the session folder). The launcher
# hands the installation's list to each session and merges the session's back after it, deduplicated and checked, tagged with the main
# build id; any compilation (setup, update, or the title screen's offer to optimize) compiles them ahead of time, together with the list the kit
# ships for that build (data/hints: addresses only). The installation's own list stays on this PC.
HINTS = "Orbitals.hints"
HINTS_BUILD = "Orbitals.hints.build"     # the main build id the recorded list belongs to
DISCOVERED = "Orbitals.discovered"       # switchrecomp's cache of the functions found in the executable itself
SESSION_ORIGIN = ".orbitals-installation"
GUEST_CODE = (0x8000000, 0x40000000)     # where the game's modules are loaded


def read_hint_file(path):
    found = set()
    try:
        with open(path, encoding="ascii", errors="replace") as stream:
            for line in stream:
                word = line.split()[0] if line.split() else ""
                if word.startswith("#"):
                    continue
                try:
                    value = int(word, 16)
                except ValueError:
                    continue
                if GUEST_CODE[0] <= value < GUEST_CODE[1] and not value & 3:
                    found.add(value)
    except OSError:
        pass
    return found


def recorded_hints(game):
    try:
        if (game.root / HINTS_BUILD).read_text(encoding="ascii").strip() != game.ids["main"]:
            return set()
    except OSError:
        return set() if (game.root / HINTS).is_file() else set()
    return read_hint_file(game.root / HINTS)


def merge_session_hints(run):
    """After a session: the entries the runtime recorded go back to the installation that started it (same game build only)."""
    try:
        root_text, build = (run / SESSION_ORIGIN).read_text(encoding="utf-8").splitlines()[:2]
    except (OSError, ValueError):
        return 0
    root = Path(root_text)
    session = read_hint_file(run / HINTS)
    if not session or not root.is_dir():
        return 0
    try:
        if build_ids(root / DATA / "exefs")["main"] != build:
            return 0
    except (OSError, LauncherError):
        return 0
    known = recorded_hints(SimpleNamespace(root=root, ids={"main": build}))
    added = session - known
    if not added:
        return 0
    with atomic_output(root / HINTS) as output:
        output.write_bytes("".join("%x\n" % value for value in sorted(known | session)).encode("ascii"))
    with atomic_output(root / HINTS_BUILD) as output:
        output.write_bytes((build + "\n").encode("ascii"))
    LOG.info("event=hints_merged added=%s total=%s", len(added), len(known | session))
    return len(added)


_STATUS = {}


def optimization_status(game):
    """What Tools > Optimize compiled game says: the entries the installed module compiled, the recorded ones it lacks, the discovered
    ones, and the module's processor level (None without a module). Cached while its files are unchanged (the Tools page asks often)."""
    from module_build import manifest_path
    import switchrecomp
    files = (manifest_path(game.root / MODULE), game.root / HINTS, game.root / HINTS_BUILD, game.root / DISCOVERED,
             Path(switchrecomp.bundled_hints_path((game.ids.get("main") or "")[:32])))
    key = (str(game.root), game.ids.get("main"), *(f.stat().st_mtime_ns if f.exists() else None for f in files))
    if _STATUS.get("key") != key:
        _STATUS.update(key=key, value=_optimization_status(game))
    return _STATUS["value"]


def kit_hints(game):
    """The entries the kit ships for this game's main build (switchrecomp.bundled_hints_path); empty when it has none."""
    import switchrecomp
    main = game.ids.get("main") or ""
    return read_hint_file(switchrecomp.bundled_hints_path(main[:32])) if main else set()


def _optimization_status(game):
    from module_build import read_manifest
    from . import cpu_level
    saved = read_manifest(game.root / MODULE) or {}
    compiled = set(saved.get("inputs", {}).get("hints") or ())
    recorded = recorded_hints(game) | kit_hints(game)   # what this PC saw and what the kit knows: a recompilation takes both
    discovered = read_hint_file(game.root / DISCOVERED)
    new = recorded - compiled
    return {"compiled": len(compiled), "recorded": len(recorded), "new": len(new), "discovered": len(discovered),
            "discovered_missing": len(discovered - compiled) if discovered else None,
            "available": bool(saved) and (bool(new) or not discovered or bool(discovered - compiled)),
            "level": ((cpu_level.module_flags(saved) or [""])[0]) if saved else None}


def local_binary_files(root):
    files = [root / EXE, root / MODULE]
    files.extend(root.glob("*.dll" if WINDOWS else "lib*.so*"))
    return sorted(set(files))


def prepare(source, template, installs, progress):
    """Pair compatible player data with a local native build, publishing only complete installs."""
    exefs = source / "exefs"
    romfs = source / "romfs"
    safe_entry(source)
    exfiles, romfiles = tree_files(exefs), tree_files(romfs)
    validate_romfs(romfs)
    if build_ids(exefs) != template.ids:
        raise LauncherError("This ExeFS version does not match the build. Recompile this version with SwitchRecomp.")
    for name in ("global.utoc", "Orbitals-Switch2.utoc"):
        relative = PAK_DIR / name
        reference = template.romfs / relative
        if reference.is_file():
            with read_local(romfs, relative) as source_file, reference.open("rb") as trusted_file:
                if hashlib.file_digest(source_file, "sha256").digest() != hashlib.file_digest(
                        trusted_file, "sha256").digest():
                    raise LauncherError(f"RomFS version does not match ({name} differs from the reference build).")
    binaries = local_binary_files(template.root)
    total = sum(exfiles.values()) + sum(romfiles.values()) + sum(p.stat().st_size for p in binaries)
    installs.mkdir(parents=True, exist_ok=True)
    if shutil.disk_usage(installs).free < total + 64 * 1024 * 1024:
        raise LauncherError(f"Not enough disk space. Free at least {(total / 2**30):.1f} GiB and try again.")
    with staging_directory(installs, ".preparing-") as scratch:
        stage = Path(scratch) / "build"
        stage.mkdir()
        complete = 0
        for root, name, files in ((exefs, "exefs", exfiles), (romfs, "romfs", romfiles)):
            copy_files(root, stage / DATA / name, files, lambda done: progress(complete + done, total))
            complete += sum(files.values())
        for binary in binaries:
            shutil.copy2(binary, stage / binary.name)
            complete += binary.stat().st_size
            progress(complete, total)
        from module_build import manifest_path

        manifest = manifest_path(template.root / MODULE)
        if manifest.is_file():
            shutil.copy2(manifest, stage / manifest.name)
        ini = template.root / "Orbitals.ini"
        if ini.is_file():
            shutil.copy2(ini, stage / ini.name)
        version = display_version(source)
        if version:
            for relative in (Path("control.nacp"), Path("control/control.nacp")):
                try:
                    with read_local(source, relative) as metadata:
                        content = metadata.read(0x4000)
                    if content[0x3060:0x3070].split(b"\0", 1)[0].decode("ascii") == version:
                        (stage / DATA / "control.nacp").write_bytes(content)
                        break
                except (OSError, LauncherError, UnicodeError):
                    continue
        installation(stage)
        destination = installs / ("Orbitals-" + timestamp())
        stage.rename(destination)
    LOG.info("event=prepare bytes=%s", total)
    return installation(destination)


class Profiles:
    def __init__(self, root, *, kit=None):
        self.root = root
        self.kit = kit
        (root / "profiles").mkdir(parents=True, exist_ok=True)
        self.path = root / "launcher.json"
        self.data = (json.loads(self.path.read_text(encoding="utf-8")) if self.path.exists()
                     else {"profiles": {}, "active": None, "install": "", "issues": ISSUES_URL})
        if not self.data["profiles"]:
            self.create("Player")
        for profile_id in self.entries:
            if not re.fullmatch(r"[0-9a-f]{32}", profile_id):
                raise LauncherError("Invalid profile id.")
            path = root / "profiles" / profile_id
            archived = root / "archived-profiles" / profile_id
            if not path.exists() and archived.is_dir():
                archived.rename(path)
            if not (path / "save").exists():
                backups = path / "backups"
                previous = max(backups.glob("BeforeRestore-*"), default=None)
                if previous:
                    previous.rename(path / "save")

    def commit(self, data):
        with atomic_output(self.path) as output:
            output.write_bytes(json_bytes(data))
        self.data = data

    @property
    def active(self):
        return self.data["active"]

    @property
    def entries(self):
        return self.data["profiles"]

    @property
    def profile(self):
        return self.entries[self.active]

    @property
    def directory(self):
        if not re.fullmatch(r"[0-9a-f]{32}", self.active):
            raise LauncherError("Invalid profile id.")
        return self.root / "profiles" / self.active

    @property
    def saves(self):
        return self.directory / "save"

    @property
    def settings(self):
        stored = {key: LEGACY_VALUES.get(value, value) if isinstance(value, str) else value
                  for key, value in self.profile["settings"].items()}
        return DEFAULT_SETTINGS | stored

    def update(self, **changes):
        self.commit(self.data | changes)

    def location(self, key):
        value = self.data.get(key)
        if not value:
            return None
        path = Path(value)
        return self.kit / path if self.kit and not path.is_absolute() else path

    def select(self, profile_id):
        if profile_id not in self.entries:
            raise LauncherError("This profile cannot be found.")
        self.update(active=profile_id)
        LOG.info("event=profile_select")

    def create(self, name):
        name = self.validate_name(name, exclude=None)
        profile_id = uuid4().hex
        (self.root / "profiles" / profile_id / "save").mkdir(parents=True)
        self.update(profiles=self.entries | {profile_id: {"name": name, "settings": {}}}, active=profile_id)
        LOG.info("event=profile_create")

    def validate_name(self, name, *, exclude):
        name = name.strip()
        if not 1 <= len(name) <= 32 or any(ord(c) < 32 for c in name):
            raise LauncherError("Choose a name of 1 to 32 characters.")
        if any(pid != exclude and p["name"].casefold() == name.casefold()
               for pid, p in self.entries.items()):
            raise LauncherError("This profile name is already used.")
        return name

    def update_active(self, **changes):
        self.update(profiles=self.entries | {self.active: self.profile | changes})

    def rename(self, name):
        self.update_active(name=self.validate_name(name, exclude=self.active))
        LOG.info("event=profile_rename")

    def archive(self):
        entries = {pid: profile for pid, profile in self.entries.items() if pid != self.active}
        if not entries:
            raise LauncherError("Keep at least one local profile.")
        directory = self.directory
        destination = self.root / "archived-profiles" / directory.name
        destination.parent.mkdir(exist_ok=True)
        directory.rename(destination)
        try:
            self.update(profiles=entries, active=next(iter(entries)))
        except OSError:
            destination.rename(directory)
            raise
        LOG.info("event=profile_archive")

    def export(self, parent, *, prefix="Orbitals-Save"):
        files = save_files(self.saves)
        if not files:
            raise LauncherError("This profile has no save yet.")
        with staging_directory(parent, ".save-") as scratch:
            stage = Path(scratch) / "save"
            copy_files(self.saves, stage, files)
            destination = parent / (prefix + "-" + timestamp())
            stage.rename(destination)
        LOG.info("event=save_copy files=%s", len(files))
        return destination

    def backup(self):
        parent = self.directory / "backups"
        parent.mkdir(exist_ok=True)
        return self.export(parent, prefix="Backup")

    def restore(self, source):
        files = save_files(source)
        if not files:
            raise LauncherError("No SwitchRecomp save found in this folder.")
        with staging_directory(self.directory, ".restore-") as scratch:
            stage = Path(scratch) / "save"
            copy_files(source, stage, files)
            previous = self.directory / "backups"
            previous.mkdir(exist_ok=True)
            backup = previous / ("BeforeRestore-" + timestamp())
            self.saves.rename(backup)
            try:
                stage.rename(self.saves)
            except OSError:
                backup.rename(self.saves)
                raise
        LOG.info("event=save_restore files=%s", len(files))
        return backup


def save_files(root):
    files = tree_files(root, max_files=4096)
    if any(len(path.parts) < 2 or path.parts[0] not in SAVE_KINDS for path in files):
        raise LauncherError("Select the save folder that holds user, system or device.")
    if sum(files.values()) > 512 * 1024 * 1024:
        raise LauncherError("The save folder is larger than 512 MiB.")
    for path in files:
        if path.name in SAVE_NAMES:
            with read_local(root, path) as stream:
                if stream.read(4) != b"GVAS":
                    raise LauncherError(f"Unreadable Orbitals save ({path.name}).")
    return files


def link_directory(target, source):
    if WINDOWS:
        cmd = Path(os.environ["SystemRoot"]) / "System32/cmd.exe"
        command = 'cmd.exe /D /V:OFF /C mklink /J "%ORBITALS_LINK%" "%ORBITALS_TARGET%"'
        result = subprocess.run(command, executable=cmd, capture_output=True,
                                creationflags=subprocess.CREATE_NO_WINDOW,
                                env=os.environ | {"ORBITALS_LINK": str(target), "ORBITALS_TARGET": str(source)})
        if result.returncode:
            raise LauncherError("Cannot create a local junction. Use an NTFS volume.")
    else:
        target.symlink_to(source, target_is_directory=True)


def shader_tools(game):
    for parent in (game.root, *list(game.root.parents)[:3], REPO):
        for directory in (parent / "nxshader", parent / "tools/nxshader"):
            if (directory / "nxs_live.py").is_file():
                return directory
    return None


def session_directory(game, profiles, *, run=None, runtime_override=None):
    """Create a fresh executable layout that keeps the runtime's native saves profile-specific."""
    if run is None:
        run = profiles.directory / "runs" / timestamp()
    data = run / DATA
    data.mkdir(parents=True)
    try:
        for binary in local_binary_files(game.root):
            target = run / binary.name
            if binary.name == EXE and runtime_override is not None:
                shutil.copy2(runtime_override, target)
                continue
            try:
                os.link(binary.resolve(strict=True), target)
            except OSError:
                shutil.copy2(binary, target)
        for name, target in (("exefs", game.exefs), ("romfs", game.romfs), ("save", profiles.saves)):
            link_directory(data / name, target)
        fonts = game.root / DATA / "fonts"
        if fonts.is_dir():
            link_directory(data / "fonts", fonts.resolve())
        recorded = recorded_hints(game)   # the runtime starts from them and writes the whole list back (merge_session_hints)
        if recorded:
            (run / HINTS).write_text("".join("%x\n" % value for value in sorted(recorded)), encoding="ascii")
        (run / SESSION_ORIGIN).write_text(f"{game.root}\n{game.ids['main']}\n", encoding="utf-8")
        tools = shader_tools(game)
        if tools:
            link_directory(run / "nxshader", tools.resolve())
        safe_entry(profiles.saves)
        return run
    except (OSError, LauncherError):
        shutil.rmtree(run)
        raise


def gpu_writeback_mode(settings):
    enabled = settings.get("wb_gpu")
    return os.environ.get("NXRT_VK_WB_GPU", "1") if enabled is None else str(int(enabled))


def launch_options(game, run, cache, settings):
    validate_settings(settings)
    args = [str(run / EXE), "--renderer=vulkan",
            f"--docked={int(graphics.effective_mode(settings.get('gfx_preset', 'High'), settings['mode']) != 'Portable')}",
            f"--fullscreen={int(settings['display'] == 'Borderless')}",
            f"--keyboard_player={settings['keyboard']}"]
    if settings["mouse_camera"] is not None:
        args.append(f"--mouse_right_stick={int(settings['mouse_camera'])}")
    if settings["mouse_sensitivity"] is not None:
        args.append(f"--mouse_sensitivity={settings['mouse_sensitivity'] / 100:.2f}")
    if WINDOWS and not settings["vibration"]:
        args.append("--vibration=0")
    env = {key: value for key, value in os.environ.items()
           if not key.startswith(("SWR_", "NXRT_", "SENTRY_"))}
    env.update(SWR_GPU="nvn", NXRT_GFX="vulkan", SWR_WINDOW_SIZE=settings["size"],
               NXRT_VK_PRESENT="fifo" if settings["vsync"] and not settings["fps_unlocked"] else "immediate",   # the benchmark: no display cap
               NXRT_VK_UPSCALE=settings["upscale"].lower(),
               NXRT_VK_STRETCH_WIDE=str(int(settings["stretch_wide"])),
               SWR_AUDIO_VOLUME=str(settings["volume"]),
               SWR_FPS_COUNTER=str(int(settings["fps_counter"])),
               SWR_FPS_COUNTER_CORNER=str(FPS_COUNTER_CORNERS.index(settings["fps_counter_corner"])),
               NXRT_SHADER_CACHE=str(cache / "cache"), NXRT_VK_CACHE_DIR=str(cache / "vk"),
               NXRT_VK_WB_GPU=gpu_writeback_mode(settings),
               NXRT_VK_VALIDATION="1" if os.environ.get("NXRT_VK_VALIDATION") == "1" else "0",
               # The flight recorder (the last 120 frames and every draw, for F5 / gamectl captures) is a development tool: ~440 MB of host memory
               # and a frame copy each present. Off for players; NXRT_VK_FLIGHT=1 in the environment keeps it
               NXRT_VK_FLIGHT=os.environ.get("NXRT_VK_FLIGHT", "0"))
    if os.environ.get("ORBITALS_DIAGNOSTICS") == "1":   # the 3D resolution the game draws at in the log (tools/release/bench_report.py)
        env["NXRT_VK_LOG_RES"] = "1"
        for key, pattern in (("SWR_TRACE_SYNC", r"[0-9]+(?::(?:[0-9]+|trace))?"),
                             ("SWR_TRACE", r"(?:[0-9]+|hotkey)(?::[0-9]+)?"),
                             ("SWR_ASYNC_SUBMIT", r"[01]"),
                             ("NXRT_VK_WB_BASE_DEVICE_FAIL", r"[0-9]+")):
            value = os.environ.get(key, "")
            if re.fullmatch(pattern, value):
                env[key] = value
        for key in ("NXRT_VK_COMPLETION_WAKE", "SWR_SYNC_TARGET_FENCE"):
            if os.environ.get(key) == "1":
                env[key] = "1"
    # Opt-in GPU synchronization A/B (Diagnostics): players compare them without environment variables (#11, #33)
    if settings["sync_target_fence"]:
        env["SWR_SYNC_TARGET_FENCE"] = "1"
    if settings["completion_wake"]:
        env["NXRT_VK_COMPLETION_WAKE"] = "1"
    # AMD tests, off by default: #11 (snapshots in video memory, NVIDIA's default) and #15 / #49 (Fma kept as written)
    if settings["wb_base_device"]:
        env["NXRT_VK_WB_BASE_DEVICE"] = "1"
    if settings["precise_fma"]:
        env["NXRT_VK_NO_CONTRACT"] = "3"
    # Keep explicit A/B overrides while filtering other runtime variables from launcher sessions.
    for key in ("NXRT_VK_SHARED_VOLATILE", "NXRT_VK_SUBGROUP32", "NXRT_VK_SHADOW_LAZY",
                "NXRT_VK_WARP_SYNC", "NXRT_VK_NO_CONTRACT", "NXRT_VK_WB_BASE_DEVICE", "NXRT_VK_CB_RELEASE",
                "NXRT_VK_WB_COALESCE", "NXRT_VK_LANES32", "NXRT_VK_QUAD_SHUFFLE"):
        value = os.environ.get(key)
        if value in ("0", "1") or key == "NXRT_VK_NO_CONTRACT" and value in ("2", "3", "4"):
            env[key] = value
    seed = pipeline_seed(game)
    if seed:
        env["NXRT_VK_PIPELINE_SEED"] = str(seed)   # pipelines built while the game boots, not at their first draw (tools/nxshader/pipeline_seeds)
    if WINDOWS:
        python = Path(sys.executable).with_name("python.exe")
        if python.is_file():
            env["SWR_PYTHON"] = str(python)
        add_shader_toolchain(game, env)
    else:
        env["SWR_PYTHON"] = sys.executable
        env["LD_LIBRARY_PATH"] = os.pathsep.join(
            path for path in (str(run), str(game.root / "lib"), env.get("LD_LIBRARY_PATH")) if path)
    return args, env


def add_shader_toolchain(game, env):
    """The .NET runtime and SPIRV-Tools the shader translator uses (Windows: the installation's toolchain folder), into env."""
    if not WINDOWS:
        return env
    for parent in (game.root, game.root.parent, REPO / "build/orbitals-debug"):
        toolchain = parent / "toolchain"
        dotnet, vulkan = toolchain / "dotnet10", toolchain / "vulkan-bin"
        if dotnet.is_dir():
            env["DOTNET_ROOT"] = str(dotnet)
            env["PATH"] = str(dotnet) + os.pathsep + env.get("PATH", "")
        if vulkan.is_dir():
            env["NXSHADER_TOOLS"] = str(vulkan)
            env["PATH"] = str(vulkan) + os.pathsep + env.get("PATH", "")
        if dotnet.is_dir() or vulkan.is_dir():
            break
    return env


# Shader preparation: every shader of the game translated to SPIR-V from the user's own files before the first session
# (tools/nxshader/nxs_prepare.py), so the first session does not stop to translate them. Vulkan pipelines are still built by the
# driver when a draw first needs one (the runtime keeps them in its pipeline cache).
SHADER_PREP_TIMEOUT = 4 * 3600
SHADER_PUBLISH_GATE = "NXSHADER_PREP_PUBLISH_GATE"


def pipeline_seed(game):
    """The Vulkan pipeline seed list of this game build (tools/nxshader/pipeline_seeds/<main build id>.tsv), or None."""
    tools = shader_tools(game)
    if tools is None:
        return None
    seed = tools / "pipeline_seeds" / (game.ids["main"][:32] + ".tsv")
    return seed if seed.is_file() else None


def shader_cache_root(game, profiles):
    return profiles.root / "shader-cache" / game.ids["main"]


def shader_preparation(game, profiles):
    """The summary of the last finished preparation of this build's shader cache (its PREPARED file), or None."""
    path = shader_cache_root(game, profiles) / "cache" / "PREPARED"
    try:
        info = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return None
    return info if isinstance(info, dict) and info.get("discovered") else None


def run_shader_tool(task, args, timeout, env, on_progress):
    """Forward JSON progress from a shader setup tool while it runs."""
    events = []
    timed_out = threading.Event()
    with tempfile.TemporaryFile() as stderr, task.process(
            args, env=env, stdout=subprocess.PIPE, stderr=stderr, text=True, stdin=subprocess.DEVNULL) as process:
        tree = task.tree

        def terminate():
            timed_out.set()
            tree.end()

        timer = threading.Timer(timeout, terminate)
        timer.daemon = True
        timer.start()
        try:
            for line in process.stdout:
                try:
                    event = json.loads(line)
                except ValueError:
                    continue
                if isinstance(event, dict):
                    events.append(event)
                    if event.get("phase") not in ("built", "error"):
                        on_progress(event)
            code = process.wait()
        finally:
            timer.cancel()
            timer.join()
        task.check("The shader preparation was stopped.")
        if timed_out.is_set():
            raise LauncherError(f"{Path(args[2]).name} timed out while setting up shader preparation.")
        stderr.seek(0, os.SEEK_END)
        stderr.seek(max(0, stderr.tell() - 300))
        error = stderr.read().decode("utf-8", errors="replace").strip()
    return code, events, error


def linux_dependencies(local, components, env, on_progress=lambda event: None, task=None):
    """Provision the selected Linux tools in the launcher's persistent data folder."""
    script = REPO / "tools/nxshader/nxs_deps.py"
    args = [sys.executable, "-B", str(script), "--dest", str(Path(local) / "tools/shader-deps"),
            "--only", ",".join(components)]
    code, events, error = run_shader_tool(task or Task(), args, 3600, env, on_progress)
    ready = next((event for event in events if event.get("phase") == "deps_ready"), None)
    if code or not ready:
        last = events[-1] if events else {}
        raise LauncherError("The local Linux tools could not be set up: " + str(last.get("error") or error or f"exit {code}"))
    return ready


def linux_kit_zig():
    zig = REPO / "tools/linux-cross/zig-x86_64-linux-0.15.2/zig"
    return zig if os.access(zig, os.X_OK) else None


def linux_shader_environment(local, env, on_progress=lambda event: None, task=None, *, decoder=False):
    zig = linux_kit_zig() if decoder else None
    components = ("dotnet", "spirv", "zig") if decoder and zig is None else ("dotnet", "spirv")
    ready = linux_dependencies(local, components, env, on_progress, task)
    dotnet = Path(ready["dotnet"]).parent
    env = dict(env, DOTNET_ROOT=str(dotnet), NXSHADER_TOOLS=ready["spirv_tools"],
               PATH=os.pathsep.join((str(dotnet), ready["spirv_tools"], env.get("PATH", ""))))
    env.setdefault("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "1")
    return env, ready.get("cxx") or zig


def shader_decoder(profiles, tools, env, on_progress=lambda event: None, cxx=None, task=None):
    """The Kraken decoder for the game's shader archives, built once on this PC from ooz's source (tools/nxshader/nxs_kraken.py)."""
    folder = profiles.root / "tools" / "kraken"
    library = folder / ("ooz_kraken.dll" if WINDOWS else "libooz_kraken.so")
    if library.is_file() and library.stat().st_size:
        return library
    on_progress({"phase": "decoder", "status": "building"})
    if WINDOWS:
        for gcc in (REPO / "gcc/Library/bin", REPO.parent / "gcc/Library/bin"):
            if (gcc / "x86_64-w64-mingw32-g++.exe").is_file():
                env = dict(env, PATH=str(gcc) + os.pathsep + env.get("PATH", ""))
                break
    args = [sys.executable, "-B", str(tools / "nxs_kraken.py"), "--out", str(folder), *(["--cxx", str(cxx)] if cxx else [])]
    code, events, error = run_shader_tool(task or Task(), args, 600, env, on_progress)
    event = events[-1] if events else {}
    if code or event.get("phase") != "built" or not library.is_file() or not library.stat().st_size:
        raise LauncherError("The shader archive decoder could not be built: " + str(event.get("error") or error or f"exit {code}"))
    LOG.info("event=shader_decoder_built")
    return library


PREPARE_TOOLS = ("nxs_prepare.py", "nxs_kraken.py")   # Prepare shaders came with v0.1.5: an installation made by an older kit has neither


def shader_stop_available(game):
    tools = shader_tools(game)
    try:
        return tools is not None and SHADER_PUBLISH_GATE in (tools / "nxs_prepare.py").read_text(encoding="utf-8")
    except (OSError, UnicodeError):
        return False


def prepare_shaders(game, profiles, on_progress=lambda event: None, task=None):
    """Translate every shader of this build's game files into its shader cache. Returns the final summary (nxs_prepare.py "done").
    Stopping `task` keeps what is translated: nxs_prepare.py does the rest the next time."""
    task = task or Task()
    tools = shader_tools(game)
    if tools is None:
        raise LauncherError("The shader translator (nxshader) is missing from this installation.")
    if not all((tools / name).is_file() for name in PREPARE_TOOLS):
        old = game_release(game)
        raise LauncherError(f"This installation was made by {'version ' + old if old else 'an older version'}, which cannot prepare "
                            "shaders. Choose UPDATE THE GAME on the title screen first: it recompiles the game with this version and "
                            "keeps your saves. Then prepare the shaders.")
    env = add_shader_toolchain(game, {key: value for key, value in os.environ.items() if not key.startswith(("SWR_", "NXRT_"))})
    cxx = None
    if not WINDOWS:
        decoder = profiles.root / "tools/kraken/libooz_kraken.so"
        needs_decoder = not (decoder.is_file() and decoder.stat().st_size)
        env, cxx = linux_shader_environment(profiles.root, env, on_progress, task, decoder=needs_decoder)
    decoder = shader_decoder(profiles, tools, env, on_progress, cxx, task)
    dotnet = Path(env["DOTNET_ROOT"]) / ("dotnet.exe" if WINDOWS else "dotnet") if env.get("DOTNET_ROOT") else Path("dotnet")
    cache = shader_cache_root(game, profiles)
    cache.mkdir(parents=True, exist_ok=True)
    args = [sys.executable, "-B", str(tools / "nxs_prepare.py"), "--romfs", str(game.romfs), "--cache", str(cache / "cache"),
            "--work", str(profiles.root / "shader-prep" / game.ids["main"]), "--decoder", str(decoder), "--dotnet", str(dotnet)]
    LOG.info("event=shader_preparation_started")
    last = {}
    stopped = "The shader preparation was stopped. Completed shader translations are kept for the next run."
    timed_out = threading.Event()
    with tempfile.TemporaryDirectory(prefix="shader-prep-", dir=cache) as working, tempfile.TemporaryFile() as stderr:
        gate = Path(working) / "publish"
        env[SHADER_PUBLISH_GATE] = str(gate)
        with task.process(args, env=env, stdout=subprocess.PIPE, stderr=stderr, text=True, stdin=subprocess.DEVNULL) as process:
            tree = task.tree

            def timeout():
                timed_out.set()
                tree.end()

            timer = threading.Timer(SHADER_PREP_TIMEOUT, timeout)
            timer.daemon = True
            timer.start()
            try:
                for line in process.stdout:
                    if not line.startswith("{"):
                        continue
                    try:
                        event = json.loads(line)
                    except ValueError:
                        continue
                    last = event
                    if event.get("phase") == "publish_wait":
                        timer.cancel()
                        timer.join()
                        if timed_out.is_set():
                            break
                        task.finish_without_stop(stopped)
                        gate.touch()
                    on_progress(event)
                code = process.wait()
            finally:
                timer.cancel()
                timer.join()
        stderr.seek(max(0, stderr.seek(0, os.SEEK_END) - 1024))
        error = stderr.read().decode("utf-8", errors="replace")
    if timed_out.is_set():
        raise LauncherError("Shader preparation timed out. Start it again to reuse completed work.")
    if last.get("phase") != "done" or code not in (0, 2):
        if task.stopped:
            LOG.info("event=shader_preparation_stopped")
            raise Stopped(stopped)
        reason = str(last.get("error") or error.strip()[-300:] or f"exit {code}")
        log_failure("shader_preparation_failed", reason, (game.root, profiles.root), phase=last.get("phase"), exit=code)
        raise LauncherError("Shader preparation stopped: " + reason)
    LOG.info("event=shader_preparation_done discovered=%s translated=%s cached=%s failed=%s seconds=%s", last.get("discovered"),
             last.get("translated"), last.get("cached"), last.get("failed"), last.get("seconds"))
    return last


def validate_settings(settings):
    width, separator, height = settings["size"].partition("x")
    if (not separator or not width.isascii() or not height.isascii() or
            not width.isdecimal() or not height.isdecimal() or len(width) > 4 or len(height) > 4 or
            not (320 <= int(width) <= 8192 and 240 <= int(height) <= 8192)):
        raise LauncherError("Enter a valid window size, for example 1280x720.")
    if (settings["mode"] not in graphics.RENDER_MODES or settings["display"] not in {"Windowed", "Borderless"}
            or settings["upscale"] not in {"Standard", "Sharp", "FSR1"}
            or not isinstance(settings["stretch_wide"], bool)
            or settings["keyboard"] not in (1, 2) or not 0 <= settings["volume"] <= 100
            or not isinstance(settings["vsync"], bool)
            or settings.get("wb_gpu") is not None and type(settings["wb_gpu"]) is not bool
            or not isinstance(settings["vibration"], bool)
            or not isinstance(settings["sync_target_fence"], bool) or not isinstance(settings["completion_wake"], bool)
            or not isinstance(settings["wb_base_device"], bool) or not isinstance(settings["precise_fma"], bool)
            or not isinstance(settings["fps_unlocked"], bool)
            or not isinstance(settings["fps_counter"], bool) or settings["fps_counter_corner"] not in FPS_COUNTER_CORNERS
            or settings["mouse_camera"] is not None and type(settings["mouse_camera"]) is not bool
            or settings["mouse_sensitivity"] is not None and (
                type(settings["mouse_sensitivity"]) is not int or not 10 <= settings["mouse_sensitivity"] <= 500)
            or settings["tv_resolution"] not in graphics.TV_RESOLUTIONS
            or type(settings["fov"]) is not int or settings["fov"] not in FOV_CHOICES
            or settings["fps"] not in graphics.FPS_MODES
            or settings["button_layout"] not in BUTTON_LAYOUTS or settings["gyro"] not in GYRO_MODES
            or settings["gyro_button"] not in GYRO_BUTTONS or settings["gyro_button_mode"] not in GYRO_BUTTON_MODES
            or any(type(settings[key]) not in (int, float) or settings[key] not in GYRO_SENSITIVITIES
                   for key in ("gyro_sensitivity_x", "gyro_sensitivity_y"))
            or type(settings["gyro_calibrate"]) is not bool):
        raise LauncherError("A profile setting is invalid.")
    try:
        graphics.validate(graphics_settings(settings))
    except ValueError as err:
        raise LauncherError(f"Invalid graphics setting: {err}") from err


# Update check: the public repository's releases on GitHub ("owner/name"; empty until the repository is published: no request then).
# Only GET https://api.github.com/repos/<owner/name>/releases/latest is made, on demand or at start when the player enables it;
# with auto-update on, the release's archive for this platform is downloaded, checked against the release's SHA256SUMS.txt and
# unpacked beside this kit (download_update); the player's game is then recompiled by the new kit (outdated_release).
UPDATE_REPOSITORY = "Dimi-Sama/OrbitalsPCRecomp"
RELEASES_URL = f"https://github.com/{UPDATE_REPOSITORY}/releases"
MANAGED = os.environ.get("RECOMPLAUNCHER") == "1"
MANAGED_TEXT = "Check for updates in the launcher that installed this copy."


def version_tuple(text):
    """Comparable form of "v0.1.0", "0.1.0-rc1": a release candidate sorts before its release (0.1.0-rc1 < 0.1.0-rc2 < 0.1.0)."""
    main, _, pre = text.strip().lstrip("vV").partition("-")
    numbers = re.findall(r"\d+", main)
    base = tuple(int(n) for n in numbers[:4]) + (0,) * (4 - min(4, len(numbers)))
    if not pre:
        return base + (1, 0)
    rc = re.search(r"\d+", pre)
    return base + (0, int(rc[0]) if rc else 0)


def check_update(current=VERSION, repository=None, opener=None):
    """{"latest", "url", "newer", "notes"} of the repository's latest release, or None when no repository is configured.
    Raises LauncherError when GitHub cannot be reached or answers something unexpected."""
    if MANAGED:
        raise LauncherError(MANAGED_TEXT)
    repository = UPDATE_REPOSITORY if repository is None else repository
    if not repository:
        return None
    if not re.fullmatch(r"[\w.-]+/[\w.-]+", repository):
        raise LauncherError("Invalid update repository (expected: owner/name).")
    import urllib.error
    import urllib.request
    request = urllib.request.Request(f"https://api.github.com/repos/{repository}/releases/latest",
                                     headers={"Accept": "application/vnd.github+json", "User-Agent": f"OrbitalsPCRecomp-Launcher/{current}"})
    try:
        with (opener or urllib.request.urlopen)(request, timeout=8) as response:
            data = json.loads(response.read(1 << 20).decode("utf-8"))
        tag, url = str(data["tag_name"]), str(data["html_url"])
    except urllib.error.HTTPError as err:
        err.close()
        if err.code in (401, 403, 404):
            raise LauncherError("GitHub could not show a release to the launcher. Use Open releases and sign in to GitHub for private previews.") from err
        raise LauncherError("Cannot check for updates (GitHub unreachable or unexpected answer).") from err
    except (OSError, ValueError, KeyError, TypeError) as err:
        raise LauncherError("Cannot check for updates (GitHub unreachable or unexpected answer).") from err
    if not url.startswith("https://github.com/"):
        raise LauncherError("Unexpected update answer.")
    LOG.info("event=update_check latest=%s", tag)
    assets = {}
    for asset in data.get("assets") or ():
        try:
            name, link = str(asset["name"]), str(asset["browser_download_url"])
        except (KeyError, TypeError):
            continue
        if link.startswith("https://github.com/"):
            assets[name] = link
    return {"latest": tag, "url": url, "newer": version_tuple(tag) > version_tuple(current), "notes": str(data.get("body") or "")[:2000],
            "assets": assets}


def kit_archive(version, platform=None):
    """The release archive that holds this platform's kit (tools/release/package.py names)."""
    platform = platform or ("windows" if WINDOWS else "linux")
    return f"OrbitalsPCRecomp-{version}-windows-x64.zip" if platform == "windows" else f"OrbitalsPCRecomp-{version}-linux-x64.tar.gz"


def _fetch(url, opener, timeout=30):
    import urllib.request
    return (opener or urllib.request.urlopen)(urllib.request.Request(url, headers={"User-Agent": f"OrbitalsPCRecomp-Launcher/{VERSION}"}),
                                              timeout=timeout)


def download_update(info, parent=None, on_progress=lambda done, total: None, opener=None, platform=None, task=None):
    """Download the new kit of `info` (check_update), check its SHA-256 against the release's SHA256SUMS.txt and unpack it in
    `parent` (default: the folder holding this kit). Returns the new kit's folder; an existing one is reused, nothing is
    overwritten, and this kit, the game and the saves are left as they are."""
    if MANAGED:
        raise LauncherError(MANAGED_TEXT)
    version = info["latest"].lstrip("vV")
    name = kit_archive(version, platform)
    assets = info.get("assets") or {}
    if name not in assets or "SHA256SUMS.txt" not in assets:
        raise LauncherError(f"The release {info['latest']} has no {name} with its SHA256SUMS.txt: download it from the release page.")
    parent = Path(parent or REPO.parent).resolve()
    target = parent / f"OrbitalsPCRecomp-{version}"
    if (target / "launcher" / "__main__.py").is_file():
        return target
    if os.path.lexists(target):
        raise LauncherError("The update folder already exists. Move it before downloading the update.")
    stopped = "The download was stopped. Nothing was changed."
    if task:
        task.check(stopped)
    try:
        with _fetch(assets["SHA256SUMS.txt"], opener) as response:
            sums = response.read(1 << 20).decode("utf-8", errors="replace")
    except OSError as err:
        raise LauncherError("Cannot download the update's SHA256SUMS.txt (GitHub unreachable).") from err
    expected = next((line.split()[0].lower() for line in sums.splitlines()
                     if len(line.split()) == 2 and line.split()[1].lstrip("*") == name), None)
    if not expected or not re.fullmatch(r"[0-9a-f]{64}", expected):
        raise LauncherError(f"SHA256SUMS.txt of {info['latest']} does not list {name}.")
    digest = hashlib.sha256()
    with staging_directory(parent, ".orbitals-update-") as working:
        part = Path(working) / "download.part"
        staging = Path(working) / "unpacking"
        try:
            if task:
                task.check(stopped)
            with _fetch(assets[name], opener, timeout=30) as response, part.open("wb") as out:
                total = int(response.headers.get("Content-Length") or 0) if getattr(response, "headers", None) else 0
                done = 0
                while chunk := response.read(1 << 20):
                    out.write(chunk)
                    digest.update(chunk)
                    done += len(chunk)
                    on_progress(done, total)
                    if task:
                        task.check(stopped)
        except OSError as err:
            if task:
                task.check(stopped)
            raise LauncherError("The update download stopped (network or disk). Nothing was changed.") from err
        if task:
            task.finish_without_stop(stopped)
        if digest.hexdigest() != expected:
            raise LauncherError("The downloaded update does not match its SHA-256: it was discarded, nothing was changed.")
        unpack_kit(part, staging, name)
        inner = list(staging.iterdir())
        root = inner[0] if len(inner) == 1 and inner[0].is_dir() else staging
        if not (root / "launcher" / "__main__.py").is_file():
            raise LauncherError("The downloaded archive is not an Orbitals PC Recomp kit.")
        if os.path.lexists(target):
            raise LauncherError("The update folder appeared during the download. It was kept as it is.")
        root.rename(target)
    LOG.info("event=update_unpacked version=%s", version)
    return target


def unpack_kit(archive, dest, name):
    """Unpack without letting a member land outside dest (absolute paths, '..', links)."""
    dest.mkdir(parents=True)
    root = dest.resolve()
    if name.endswith(".zip"):
        import zipfile
        with zipfile.ZipFile(archive) as z:
            for member in z.infolist():
                path = (root / member.filename).resolve()
                if root not in path.parents and path != root:
                    raise LauncherError("The update archive has a file outside its folder: it was discarded.")
            z.extractall(root)
    else:
        import tarfile
        with tarfile.open(archive) as t:
            t.extractall(root, filter="data")


def launch_kit(kit, local=None, game=None, portable=None):
    """Start the launcher of another kit (an update just unpacked) in its own folder, with this Python (it has Tk; the Python
    bundled for the recompiler has none)."""
    if MANAGED:
        raise LauncherError(MANAGED_TEXT)
    options = {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP} if WINDOWS else {"start_new_session": True}
    args = [sys.executable, "-B", "-m", "launcher"]
    if local is not None:
        args += ["--data-dir", str(local)]
    if game is not None:
        args += ["--game-dir", str(game.root)]
    if portable is not None:
        args += ["--portable-kit", str(portable)]
    subprocess.Popen(args, cwd=kit, **options)


SETUP_STEPS = 5
# Each setup step's share of the installation time (setup-windows.ps1 / build-orbitals-linux.sh): the game code recompile is most of it.
SETUP_WEIGHTS = (0.03, 0.08, 0.05, 0.82, 0.02)


def install_fraction(step, total, text):
    """The installation's progress in [0, 1] from its step and last line: inside the recompile step, switchrecomp.py's
    "compiled N/M" count moves the bar (a step-only bar sat at 70 % for the whole recompile)."""
    weights = SETUP_WEIGHTS if total == len(SETUP_WEIGHTS) else (1 / max(1, total),) * max(1, total)
    step = max(1, min(int(step or 1), len(weights)))
    done = sum(weights[:step - 1])
    m = re.search(r"compiled (\d+)/(\d+)", str(text or ""))
    inside = int(m[1]) / max(1, int(m[2])) if m else 0.0
    return max(0.0, min(1.0, done + weights[step - 1] * min(1.0, inside)))


def install_jobs():
    """Compiler jobs for the game's recompilation: one per logical processor the process may use, as many as the free RAM holds
    (about 0.5 GB a job, 3 GB left to the system), at most 16.

    Measured 2026-12-01 on 48 of the 1.0.5 module's files (i7-14650HX held to some of its P-cores by affinity): 4 cores / 4 threads
    258 s with 2 jobs (the old half-the-threads rule) -> 162 s with 4; 4c/8t 161 -> 107 s; 6c/6t 195 -> 125 s; 6c/12t 125 -> 94 s;
    all 24 threads 125 s at 6 jobs (the old cap) -> 87 s at 16, 85 s at 22. A job peaked at 0.35-0.4 GB."""
    cpu_count = getattr(os, "process_cpu_count", None)
    logical = (cpu_count() if cpu_count else None) or (len(os.sched_getaffinity(0)) if hasattr(os, "sched_getaffinity") else os.cpu_count()) or 4
    jobs = max(1, min(16, logical))
    available = None
    if WINDOWS:
        try:
            import ctypes

            class MemoryStatus(ctypes.Structure):
                _fields_ = [("length", ctypes.c_uint32), ("load", ctypes.c_uint32), ("total", ctypes.c_uint64), ("available", ctypes.c_uint64),
                            ("pt", ctypes.c_uint64), ("pa", ctypes.c_uint64), ("vt", ctypes.c_uint64), ("va", ctypes.c_uint64), ("ex", ctypes.c_uint64)]
            m = MemoryStatus(); m.length = ctypes.sizeof(m)
            if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m)):
                available = m.available
        except (OSError, AttributeError):
            pass
    else:
        try:
            with open("/proc/meminfo", encoding="ascii") as meminfo:
                fields = dict(line.split(":", 1) for line in meminfo if ":" in line)
            available = int(fields["MemAvailable"].split()[0]) * 1024
        except (OSError, KeyError, ValueError):
            pass
    if available is not None:
        jobs = max(1, min(jobs, int((available / 2**30 - 3) / 0.5)))
    override = os.environ.get("ORBITALS_COMPILE_JOBS", "")   # advanced: a fixed job count (1-64) for the recompilation
    if override.isdigit() and 1 <= int(override) <= 64:
        jobs = int(override)
    return jobs


def linux_install_command(game_data, install_dir, game_dir=None):
    script = REPO / "tools/build-orbitals-linux.sh"
    if not script.is_file():
        raise LauncherError("tools/build-orbitals-linux.sh is missing. Extract the full Linux archive.")
    bash = shutil.which("bash")
    if not bash:
        raise LauncherError("Orbitals setup needs Bash.")
    return [bash, str(script), str(game_data), str(game_dir or install_dir / "Orbitals"), str(install_jobs())]


SOURCE_NEEDS = ("exefs/main", "exefs/main.npdm", "romfs")


def source_lacks(folder):
    """What a folder lacks to be the one extracted from the player's copy."""
    return [need for need in SOURCE_NEEDS if not (Path(folder) / need).exists()]


def setup_log(install_dir=None):
    return Path(install_dir or REPO / "games").resolve() / "setup.log"


def install_from_files(game_data, install_dir=None, on_progress=lambda step, total, text: None, command=None, rebuild=False,
                       *, game_dir=None, object_cache=None, cflags=(), task=None, clang=False, local=None, resume=False):
    """Build from the player's ExeFS and RomFS and record progress in setup.log. `command` supplies a test installer.
    rebuild: recompile the game code even where a compiled one is already there (an update in place)."""
    game_data = Path(game_data).resolve()
    for need in source_lacks(game_data):
        raise LauncherError(f"{need} is missing in {game_data.name}: choose the folder extracted from your copy, with exefs and romfs.")
    check_game_version(game_data / "exefs")
    install_dir = Path(install_dir or REPO / "games").resolve()
    game_dir = Path(game_dir).resolve() if game_dir is not None else install_dir / "Orbitals"
    native_linux = command is None and not WINDOWS and sys.platform.startswith("linux")
    if command is None:
        if WINDOWS:
            script = REPO / "tools/release/setup-windows.ps1"
            if not script.is_file():
                raise LauncherError("tools/release/setup-windows.ps1 is missing. Extract the full Windows archive.")
            command = [str(Path(os.environ.get("SystemRoot", "C:/Windows")) / "System32/WindowsPowerShell/v1.0/powershell.exe"),
                       "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(script),
                       "-GameData", str(game_data), "-InstallDir", str(install_dir), "-Jobs", str(install_jobs())]
            if game_dir != install_dir / "Orbitals":
                command[-2:-2] = ["-GameDir", str(game_dir)]
            if rebuild:
                command[-2:-2] = ["-RebuildCode"]
            if clang:
                command[-2:-2] = ["-Clang"]
        elif sys.platform.startswith("linux"):
            command = linux_install_command(game_data, install_dir, game_dir)
        else:
            raise LauncherError("Orbitals setup supports Windows and Linux x86-64.")
    install_dir.mkdir(parents=True, exist_ok=True)
    log_path = setup_log(install_dir)
    env = dict(os.environ, ORBITALS_PYTHON=sys.executable)
    env.pop("ORBITALS_CLANG", None)
    env.pop("ORBITALS_RESUME_SETUP", None)
    if resume:
        env["ORBITALS_RESUME_SETUP"] = "1"
        # A resumable install never uses an external, potentially shared object directory.
        env.pop("ORBITALS_OBJECT_CACHE", None)
        env.pop("ORBITALS_NO_COPY_DATA", None)
    if native_linux:
        env.pop("ORBITALS_ZIG", None)
        clang = clang or not shutil.which("gcc")
        components = ["dotnet", "spirv"]
        zig = linux_kit_zig() if clang else None
        if clang and zig is None:
            components.append("zig")

        def progress(event):
            if event.get("phase") == "deps":
                on_progress(1, SETUP_STEPS, f"Local tools: {event['component']} ({event['status']})")

        ready = linux_dependencies(local or data_home(), components, env, progress, task)
        if clang:
            env.update(ORBITALS_CLANG="1", ORBITALS_ZIG=str(zig or ready["cxx"]))
    LOG.info("event=install_start jobs=%s compiler=%s", command[-1], "clang" if clang else "gcc")
    if object_cache is not None:
        env.update(ORBITALS_OBJECT_CACHE=str(object_cache), ORBITALS_NO_COPY_DATA="1")
    env.pop("SWR_CFLAGS", None)
    if cflags:   # the processor level (cpu_level.py); switchrecomp records it in the module's manifest
        env["SWR_CFLAGS"] = " ".join(cflags)
    options = dict(cwd=REPO, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                   creationflags=subprocess.CREATE_NO_WINDOW if WINDOWS else 0, env=env)
    # with a task (Tools > Optimize compiled game) Stop ends the whole tree: PowerShell, Python and every compiler
    with log_path.open("w", encoding="utf-8", errors="replace") as log, (
            task.process(command, **options) if task is not None else subprocess.Popen(command, **options)) as process:
        step, last = 0, ""
        for raw in process.stdout:
            line = raw.decode("utf-8", errors="replace").rstrip()
            log.write(line + "\n"); log.flush()
            m = re.match(r"\s*\[(\d)/(\d)\]\s*(.*)", line)
            if m:
                step, last = int(m.group(1)), m.group(3)
            elif line.strip():
                last = line.strip()[:120]
            on_progress(step, SETUP_STEPS, last)
        code = process.wait()
    if task is not None and task.stopped:
        LOG.info("event=install_stopped")
        raise Stopped("The recompilation was stopped. The game code in use did not change.")
    if code:
        raise LauncherError(f"The installation failed (code {code}). The details are in {log_path}.")
    LOG.info("event=install_done")
    return installation(game_dir)


@dataclass(frozen=True)
class NupProgress:
    text: str
    done: int = 0
    total: int = 0


OCCUPIED_INSTALL_DIR = "The installation folder contains files. Choose an empty or new folder to keep those files."


def inspect_install_destination(path):
    """Return the canonical destination, an existing installation, and the identity of an empty directory."""
    path = Path(path).expanduser().absolute()
    if not path.name:
        raise LauncherError("Choose an installation folder inside the drive.")
    path = path.parent.resolve() / path.name
    if not os.path.lexists(path):
        return path, None, None
    info = safe_entry(path)
    if not stat.S_ISDIR(info.st_mode):
        raise LauncherError("The installation path is a file. Choose a folder.")
    if not any(path.iterdir()):
        if path.is_mount():
            raise LauncherError("Choose a folder inside the mounted drive for the installation.")
        return path, None, info
    try:
        return path, installation(path), None
    except (OSError, LauncherError) as error:
        raise LauncherError(OCCUPIED_INSTALL_DIR) from error


class InstallFinalizationError(LauncherError):
    def __init__(self, destination, work, error):
        super().__init__(f"Could not finish installing to {destination}. {error}\n\n"
                         f"Setup work is saved in {work}. Close Orbitals and any apps using the folder. "
                         "Make sure the destination is writable and clear any new files from it after backing them up. "
                         "Retry with the same game source, compiler and destination to reuse the compiled code.")


@contextmanager
def install_workspace(destination, prefix, identity=None, *, resume=False):
    if identity is None:
        with tempfile.TemporaryDirectory(prefix=prefix, dir=destination.parent) as work:
            yield Path(work)
        return
    receipt = json_bytes([str(destination), *identity])
    work = destination.parent / (prefix + hashlib.sha256(receipt).hexdigest()[:20])
    marker = work / "inputs.json"
    keep = resume
    try:
        if resume:
            # A crash while writing the receipt must not leave the stable name unusable.
            with tempfile.TemporaryDirectory(prefix=".orbitals-init-", dir=destination.parent) as tmp:
                pending = Path(tmp) / "stage"
                pending.mkdir()
                (pending / marker.name).write_bytes(receipt)
                pending.rename(work)
        else:
            work.mkdir()
    except FileExistsError:
        if not stat.S_ISDIR(safe_entry(work).st_mode):
            raise LauncherError(f"Setup cannot reuse {work}. Move that folder aside before retrying.")
        try:
            with read_local(work, Path(marker.name)) as saved:
                matches = saved.read(len(receipt) + 1) == receipt
        except FileNotFoundError:
            matches = False
        if not matches:
            raise LauncherError(f"Setup cannot reuse {work}. Move that folder aside before retrying.")
        keep = True  # a failed retry must also keep the earlier build
    else:
        if not resume:
            try:
                marker.write_bytes(receipt)
            except OSError:
                shutil.rmtree(work, ignore_errors=True)
                raise
    try:
        yield work
    except InstallFinalizationError:
        keep = True
        raise
    else:
        keep = False
    finally:
        if not keep and resume:
            # The verified tree has been published. Never recursively delete an old workspace:
            # interrupted writes, damaged files and anything placed there by the user stay outside the game.
            try:
                marker.unlink(missing_ok=True)
                if any(work.iterdir()):
                    recovered = destination.parent / (".orbitals-recovered-" + uuid4().hex)
                    work.rename(recovered)
                    LOG.info("event=install_recovered_files path=%s", recovered)
                else:
                    work.rmdir()
            except OSError:
                LOG.warning("event=install_cleanup_failed path=%s", work, exc_info=True)
        elif not keep:
            shutil.rmtree(work, ignore_errors=True)


RENAME_ATTEMPTS = 40   # 0.25 s apart: about 10 s for antivirus and indexers to release a freshly built folder


def rename_installation(source, destination, *, windows=None):
    # Antivirus and indexing software can briefly lock a newly built directory.
    if windows is None:
        windows = WINDOWS
    for attempt in range(RENAME_ATTEMPTS):
        try:
            source.rename(destination)
            return
        except OSError as error:
            if not windows or getattr(error, "winerror", None) not in {5, 32, 33} or attempt == RENAME_ATTEMPTS - 1:
                raise
            time.sleep(0.25)


def check_windows_delete_access(path):
    """Ask Windows for the access a rename needs, without moving or deleting the selected path."""
    import ctypes
    from ctypes import wintypes

    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    open_file = kernel.CreateFileW
    open_file.argtypes = (wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, wintypes.LPVOID,
                          wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE)
    open_file.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = (wintypes.HANDLE,)
    # DELETE, share read/write/delete, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS (directories).
    handle = open_file(str(path), 0x10000, 7, None, 3, 0x02000000, None)
    if handle == wintypes.HANDLE(-1).value:
        error = ctypes.get_last_error()
        raise OSError(0, ctypes.FormatError(error).strip(), str(path), error)
    kernel.CloseHandle(handle)


def windows_install_preflight(destination, work, existing=()):
    """Probe a move from staging into the final parent on the actual volume."""
    try:
        for path in existing:
            check_windows_delete_access(path)
        probe_target = destination.parent / (".orbitals-probe-" + uuid4().hex)
        with tempfile.TemporaryDirectory(dir=work) as probe:
            rename_installation(Path(probe), probe_target)
            probe_target.rmdir()
    except OSError as error:
        raise LauncherError(f"Windows could not prepare {destination} for installation. Close Orbitals and any apps "
                            f"using the folder, or choose a writable folder on a local NTFS drive.\n\n{error}") from error


def publish_installation(stage, destination, empty_directory):
    """Publish on the destination volume, replacing only the same empty directory selected by the player."""
    removed = False
    if os.path.lexists(destination):
        current = safe_entry(destination)
        if empty_directory is None or not os.path.samestat(empty_directory, current):
            raise LauncherError(OCCUPIED_INSTALL_DIR)
        try:
            destination.rmdir()
        except OSError as error:
            if any(destination.iterdir()):
                raise LauncherError(OCCUPIED_INSTALL_DIR) from error
            raise
        removed = True
    try:
        rename_installation(stage, destination)
    except OSError:
        if removed:
            try:
                destination.mkdir(exist_ok=True)
            except OSError:
                LOG.warning("event=install_empty_directory_restore_failed path=%s", destination, exc_info=True)
        raise


RESUME_STOPPED = "Setup stopped. Choose the same NUP to verify and continue the saved work."
EXTRACT_STOPPED = "NUP extraction stopped. The temporary data was removed. Choose Install to start again."


def extract_install_data(archive, game_data, local, notify, task=None, *, resume=False):
    last_progress = 0.0

    def extraction_progress(done, total):
        nonlocal last_progress
        if task:
            task.check(RESUME_STOPPED if resume else EXTRACT_STOPPED)
        now = time.monotonic()
        if done in (0, total) or now - last_progress >= 0.1:
            notify(NupProgress("Extracting and verifying game data", done, total))
            last_progress = now

    def get_zstd():
        cache = Path(local or data_home()) / "dependencies"
        return nup_codec.load_zstd(cache, lambda: notify(NupProgress("Preparing Zstandard")))

    retry = resume and os.path.lexists(game_data)
    notify(NupProgress("Checking saved files" if retry else "Checking the NUP archive"))
    version = nup.extract_game(archive, game_data, get_zstd, extraction_progress, check_exefs=check_game_version,
                               resume=retry, recovery=game_data.parent.parent)
    ids = build_ids(game_data / "exefs")
    require_supported_game(ids)
    validate_romfs(game_data / "romfs")
    if version:
        write_text(game_data / ".orbitals-nup.json", json.dumps({"version": version, "main_build_id": ids["main"]}) + "\n")


def copy_compatible_module(game, game_data, stage):
    """Seed setup with the existing AOT module for the same verified build inputs."""
    from module_build import game_inputs, manifest_path, read_manifest, runtime_contract

    module = game.root / MODULE
    saved = read_manifest(module)
    if not saved or saved["inputs"].get("contract") != runtime_contract():
        return
    exefs, romfs = game_data / "exefs", game_data / "romfs"
    if game.ids != build_ids(exefs) or saved["inputs"].get("game") != game_inputs(exefs, romfs):
        return
    for file in (module, manifest_path(module), game.root / "Orbitals.hints"):
        if file.is_file():
            shutil.copy2(file, stage / file.name)


def check_resume_stage(stage, install_dir, custom):
    """Setup writes into an interrupted build tree. Refuse redirected paths before starting any tools."""
    links = {"nxshader": REPO / "tools/nxshader", "toolchain": install_dir / "toolchain",
             "python": REPO / "python"} if custom else {}
    outputs = {DATA, EXE, MODULE, "Orbitals_code.build.json", "Orbitals_build", "Orbitals.ini", "Orbitals.hints",
               "Orbitals.discovered", "Orbitals.discovered.sha256", "SDL3.dll", "Play-Orbitals.ps1"}
    stack = [stage]
    while stack:
        directory = stack.pop()
        for path in directory.iterdir():
            if directory == stage and path.name in links and path.resolve() == links[path.name].resolve():
                continue
            info = safe_entry(path)
            if directory == stage and path.name not in outputs:
                if not re.fullmatch(r"\.recompile-[0-9a-f]{16}|tmp[a-z0-9_]{8}", path.name):
                    raise LauncherError(f"Unexpected item in the temporary installation ({path.name}).")
            if directory == stage / "Orbitals_build" and path.name.casefold() in {"cpu.h", "module_abi.h", "cpu_helpers.c"}:
                raise LauncherError(f"Unexpected local compiler include ({path.name}).")
            if stat.S_ISDIR(info.st_mode):
                if path != stage / DATA:  # checked against the archive by nup.extract_game
                    stack.append(path)
            elif info.st_nlink != 1:
                raise LauncherError(f"Hard link refused in the temporary installation ({path.name}).")


def stage_install(source, destination=None, *, from_nup=False, install_dir=None, local=None, task=None,
                  on_extract=lambda event: None, on_progress=lambda step, total, text: None, reuse_game=None, clang=False,
                  resume=False):
    """Run the existing installer in a temporary directory on the final installation volume."""
    source = Path(source).resolve()
    install_dir = Path(install_dir or REPO / "games").resolve()
    default = install_dir / "Orbitals"
    requested = Path(destination or default)
    resume = bool(resume and WINDOWS and from_nup)
    try:
        destination, existing, empty_directory = inspect_install_destination(requested)
        if existing:
            raise LauncherError("Orbitals is already installed in this folder. Select the existing installation or choose another folder.")
        if (destination == install_dir or install_dir.is_relative_to(destination)
                or any(destination.is_relative_to(install_dir / name)
                       for name in ("toolchain", "nxshader", "python", ".lock", "setup.log"))):
            raise LauncherError("Choose a game folder outside the kit's shared tools.")
        if from_nup and not source.is_file():
            raise LauncherError("Choose a readable .nup file.")
        if not from_nup and (destination.is_relative_to(source) or source.is_relative_to(destination)):
            raise LauncherError("Choose a different folder for the installation and the extracted game files.")
        identity = None
        if WINDOWS:
            identity = [str(REPO), VERSION, str(install_dir), str(source), from_nup, clang]
            if from_nup:
                info = source.stat()
                identity.extend((info.st_ino, info.st_size, info.st_mtime_ns))
                if resume:
                    # The verified TOC includes every effective file digest. Do not hash the entire NUP again.
                    identity.extend(("resume-v1", nup.game_fingerprint(source)))
        with instance_lock(install_dir), install_workspace(destination, ".orbitals-stage-", identity, resume=resume) as work:
            stage = work / "Orbitals"
            staged_game = None
            try:
                if empty_directory is not None:
                    with tempfile.TemporaryFile(dir=destination):
                        pass  # check write access to the selected folder before running the build
                if WINDOWS:
                    windows_install_preflight(destination, work, [destination] if empty_directory is not None else [])
                    # Code updates and game-data repairs also need local junctions on this volume.
                    for folder in (work, install_dir):
                        with tempfile.TemporaryDirectory(dir=folder) as probe:
                            try:
                                link_directory(Path(probe) / "junction", folder)
                            except LauncherError as error:
                                raise LauncherError(f"Windows setup cannot create a junction in {folder}. "
                                                    "Move the kit and installation folder to a writable local NTFS drive.") from error
                stage.mkdir(exist_ok=True)
                if not stat.S_ISDIR(safe_entry(stage).st_mode):
                    raise LauncherError(f"Setup cannot use {stage}.")
                custom = destination != default
                if resume:
                    check_resume_stage(stage, install_dir, custom)
                shader_source = REPO / "tools/nxshader"
                if custom and shader_source.is_dir() and not (stage / "nxshader").exists():
                    link_directory(stage / "nxshader", shader_source)
                game_data = source
                if from_nup:
                    game_data = stage / DATA
                    if resume:
                        extract_install_data(source, game_data, local, on_extract, task, resume=True)
                    elif not (work / "extracted").is_file():
                        if WINDOWS and os.path.lexists(game_data):
                            # An interrupted extraction can leave incomplete data in this workspace.
                            if not stat.S_ISDIR(safe_entry(game_data).st_mode):
                                raise LauncherError(f"Setup cannot use {game_data}.")
                            shutil.rmtree(game_data)
                        extract_install_data(source, game_data, local, on_extract, task)
                        if WINDOWS:
                            (work / "extracted").touch()
                    if task:
                        task.finish_without_stop(RESUME_STOPPED if resume else EXTRACT_STOPPED)
                if reuse_game and not (stage / MODULE).exists():
                    copy_compatible_module(reuse_game, game_data, stage)
                options = dict(task=task, resume=True) if resume else {}
                staged_game = install_from_files(game_data, install_dir, on_progress, game_dir=stage, clang=clang,
                                                 local=local, **options)
                if custom and WINDOWS:
                    for name, target in (("toolchain", install_dir / "toolchain"), ("python", REPO / "python")):
                        if target.is_dir() and not (stage / name).exists():
                            link_directory(stage / name, target)
                publish_installation(stage, destination, empty_directory)
            except (OSError, LauncherError) as error:
                if WINDOWS and (staged_game is not None or (stage / "Orbitals_code.build.json").is_file()
                                or any((stage / "Orbitals_build/objects-v1").glob("*.o"))):
                    raise InstallFinalizationError(destination, work, error) from error
                raise
            LOG.info("event=install_published source_kind=%s exefs_main_build_id=%s",
                     "nup" if from_nup else "folder", staged_game.ids["main"])
            try:
                with (install_dir / "setup.log").open("a", encoding="utf-8") as log:
                    log.write(f"\nPublished installation: {destination}\n")
            except OSError:
                LOG.warning("event=install_publication_log_failed")
    except (nup.NupError, nup_codec.CodecError) as error:
        raise LauncherError(str(error)) from error
    except PermissionError as error:
        raise LauncherError(f"Permission denied while installing to {requested}. Choose a writable folder and try again.\n\n{error}") from error
    except OSError as error:
        raise LauncherError(f"Could not install Orbitals to {requested}.\n\n{error}") from error
    return installation(destination)


def graphics_settings(settings):
    """The graphics part of a profile's settings (keys gfx_preset and gfx_<option>) as launcher/graphics.py takes it."""
    return {"preset": settings.get("gfx_preset", "High"), "mode": settings["mode"],
            **{key[4:]: value for key, value in settings.items() if key.startswith("gfx_") and key != "gfx_preset"}}


# Diagnostics > Unlocked frame rate (benchmark): with the runtime's fps_unlocked (no 60 Hz display grid, no present cadence, no vblank
# pacing), Unreal's frame-rate limits are lifted in the session's config layer. Measured, RTX 5070 Laptop, 1.0.5 co-op at 540p: 58.4 FPS
# held at 60 -> 68.7 FPS. -ExecCmds="t.MaxFPS 0" alone did not lift it; these sections do. A measurement mode, not a play setting
UNLOCKED_ENGINE = "\n[/Script/Engine.Engine]\nbSmoothFrameRate=False\nbUseFixedFrameRate=False\n[SystemSettings]\nt.MaxFPS=0\n"
UNLOCKED_GUS = "\n[/Script/Engine.GameUserSettings]\nFrameRateLimit=0.000000\n"


def apply_graphics(run, text, settings):
    """Writes the session's Unreal user config layer (RomFS overlay) and returns Orbitals.ini with the graphics keys."""
    options = graphics_settings(settings)
    _, ini, files = graphics.launch_changes(options)
    if settings.get("fps_unlocked"):   # the benchmark mode: Unreal's own frame limits off too (the runtime lifts its 60 Hz display)
        files = dict(files)
        files[graphics.ENGINE] = files.get(graphics.ENGINE, "") + UNLOCKED_ENGINE
        files[graphics.GUS] = files.get(graphics.GUS, "") + UNLOCKED_GUS
        ini = dict(ini, fps_unlocked="1")
    for relative, body in files.items():
        write_text(run / DATA / "romfs_overlay" / Path(relative), body)
    for key, value in ini.items():
        text = re.sub(rf"(?m)^\s*{re.escape(key)}\s*=.*$", "", text)
        text = text.rstrip() + f"\n{key}={value}\n"
    text = re.sub(r"(?m)^[ \t]*display_resolution[ \t]*=.*(?:\n|$)", "", text)
    resolution = graphics.TV_RESOLUTIONS[settings["tv_resolution"]]
    if resolution and graphics.effective_mode(options["preset"], options["mode"]) != "Portable":
        text = text.rstrip() + f"\ndisplay_resolution={resolution}\n"
    return text


def launch(game, profiles, *, overrides=None, run=None, runtime_override=None, lan_session=None):
    from . import code_update

    settings = profiles.settings | (overrides or {})
    validate_settings(settings)
    with ExitStack() as locks:
        try:
            locks.enter_context(instance_lock(game.root / code_update.LOCK))
        except OSError as error:
            if error.errno not in {errno.EACCES, errno.EPERM, errno.EROFS} or (game.root / code_update.JOURNAL).exists():
                raise
        code_update.recover(game.root)
        game = installation(game.root)
        if runtime_override is None:
            code_update.assert_launchable(game)
        else:
            runtime_override = Path(runtime_override).resolve()
            if not runtime_override.is_file():
                raise LauncherError("The selected test runtime is missing.")
        run = session_directory(game, profiles, run=run, runtime_override=runtime_override)
    cache = profiles.root / "shader-cache" / game.ids["main"]
    try:
        if runtime_override is not None:
            code_update.assert_launchable(game, runtime=run / EXE)
            LOG.info("event=runtime_override")
        args, env = launch_options(game, run, cache, settings)
        if lan_session is not None:
            lan_session.configure(run / EXE, game.root / DATA, game.ids["main"], env)
        if not WINDOWS and (run / "nxshader").is_dir():
            env, _ = linux_shader_environment(profiles.root, env)
        seed_cache(game, cache)
        cache.mkdir(parents=True, exist_ok=True)
        ini = game.root / "Orbitals.ini"
        text = ini.read_text(encoding="utf-8-sig", errors="replace") if ini.is_file() else ""
        fps = graphics.FPS_MODES[settings["fps"]]
        keys = ("ue_fps", "display_resolution", "fov", "fps_unlocked", "button_layout", "button_accept_bottom", "gyro", "gyro_sensitivity_x", "gyro_sensitivity_y", "gyro_button",
                "gyro_button_mode", "gyro_calibrate")
        text = re.sub(rf"(?m)^\s*({'|'.join(keys)})\s*=.*$", "", text)
        text = text.rstrip() + f"\nue_fps={fps}\nfov={settings['fov']}\n"
        if layout := BUTTON_LAYOUTS[settings["button_layout"]]:
            # Layout selects both glyphs and menu convention. Ignore the retired experimental profile checkbox.
            text += f"button_layout={layout}\nbutton_accept_bottom=1\n"
        calibrate = settings["gyro"] != "Off" and settings["gyro_calibrate"]
        if settings["gyro"] != "Off":
            text += (f"gyro={GYRO_MODES[settings['gyro']]}\ngyro_sensitivity_x={settings['gyro_sensitivity_x']:.2f}\n"
                     f"gyro_sensitivity_y={settings['gyro_sensitivity_y']:.2f}\ngyro_button={GYRO_BUTTONS[settings['gyro_button']]}\n"
                     f"gyro_button_mode={GYRO_BUTTON_MODES[settings['gyro_button_mode']]}\n" + ("gyro_calibrate=1\n" if calibrate else ""))
        write_text(run / "Orbitals.ini", apply_graphics(run, text, settings))
        with (run / "console.log").open("wb") as console:
            process = subprocess.Popen(args, cwd=run, env=env, stdout=console, stderr=subprocess.STDOUT,
                                       stdin=subprocess.DEVNULL)
    except (ValueError, OSError):
        prune_run_payload(run)
        raise
    if calibrate and profiles.settings["gyro_calibrate"]:   # consume the saved request after one successful start
        try:
            profiles.update_active(settings=profiles.profile["settings"] | {"gyro_calibrate": False})
        except (OSError, LauncherError):
            LOG.warning("event=calibration_request_save_failed")
    LOG.info("event=play pid=%s args=%s fps=%s", process.pid, " ".join(args[1:]), fps)
    return process, run


def seed_cache(game, cache):
    """Seed each per-build cache from any earlier sessions in the installation folder."""
    own = game.root / "Orbitals_nvn"
    for name in ("cache", "vk"):
        source, target = own / name, cache / name
        if source.is_dir() and not target.exists() and any(source.iterdir()):
            LOG.info("event=cache_seeded part=%s", name)
            shutil.copytree(source, target, ignore=shutil.ignore_patterns("dumps"))


def prune_run_payload(run):
    """Only remove the staged links and binaries, leaving logs and guest-created files."""
    paths = [*local_binary_files(run), run / "nxshader"]
    paths.extend(run / DATA / name for name in ("save", "exefs", "romfs", "fonts"))
    for path in paths:
        try:
            if WINDOWS and path.is_junction():
                path.rmdir()
            elif path.is_symlink() or path.is_file():
                path.unlink()
        except OSError:
            LOG.warning("event=session_cleanup_failed")
    overlay = run / lan.OVERLAY
    try:
        if stat.S_ISDIR(safe_entry(overlay).st_mode) and overlay.resolve().parent == run.resolve():
            shutil.rmtree(overlay)
    except FileNotFoundError:
        pass
    except (OSError, LauncherError):
        LOG.warning("event=lan_overlay_cleanup_failed")


def import_pc_settings(run, profiles):
    profile_id = run.parent.parent.name
    profile = profiles.entries.get(profile_id)
    if profile is None or run.parent != profiles.root / "profiles" / profile_id / "runs":
        return
    config = ConfigParser(interpolation=None)
    try:
        with read_local(run, Path("orbitals-pc-settings.ini")) as stream:
            config.read_string(stream.read(4096).decode("ascii"))
        raw = config["Settings"]
    except FileNotFoundError:
        return
    changes = {}
    if raw.get("borderless") in ("0", "1"):
        changes["display"] = "Borderless" if raw["borderless"] == "1" else "Windowed"
    if raw.get("window_height") in ("540", "720", "900", "1080"):
        height = int(raw["window_height"])
        changes["size"] = f"{height * 16 // 9}x{height}"
    if raw.get("vsync") in ("0", "1"):
        changes["vsync"] = raw["vsync"] == "1"
    upscale_modes = {"0": "Standard", "1": "Sharp", "2": "FSR1"}
    if raw.get("upscale") in upscale_modes:
        changes["upscale"] = upscale_modes[raw["upscale"]]
    fps = {str(value): label for label, value in graphics.FPS_MODES.items()}
    if raw.get("fps") in fps:
        changes["fps"] = fps[raw["fps"]]
    if raw.get("scene_height") in ("540", "720", "900", "1080"):
        height = int(raw["scene_height"])
        changes["mode"] = "TV" if height == 1080 else f"{height * 16 // 9}x{height}"
        changes["gfx_preset"] = "Custom"
    if re.fullmatch(r"[0-9]{1,3}", raw.get("volume", "")) and int(raw["volume"]) <= 100:
        changes["volume"] = int(raw["volume"])
    if raw.get("keyboard") in ("1", "2"):
        changes["keyboard"] = int(raw["keyboard"])
    if raw.get("mouse") in ("0", "1"):
        changes["mouse_camera"] = raw["mouse"] == "1"
    sensitivity = raw.get("mouse_sensitivity", "")
    if re.fullmatch(r"[0-9]{2,3}", sensitivity) and 10 <= int(sensitivity) <= 500:
        changes["mouse_sensitivity"] = int(sensitivity)
    if raw.get("vibration") in ("0", "1"):
        changes["vibration"] = raw["vibration"] == "1"
    if raw.get("fps_counter") in ("0", "1"):
        changes["fps_counter"] = raw["fps_counter"] == "1"
    if raw.get("fps_counter_corner") in ("0", "1", "2", "3"):
        changes["fps_counter_corner"] = FPS_COUNTER_CORNERS[int(raw["fps_counter_corner"])]
    if changes:
        updated = profile | {"settings": profile["settings"] | changes}
        profiles.update(profiles=profiles.entries | {profile_id: updated})
        LOG.info("event=pc_settings_imported fields=%s", ",".join(changes))


def finish_session(run, code, profiles=None):
    LOG.info("event=exit code=%s", code)
    try:
        with atomic_output(run / "exit.json") as output:
            output.write_bytes(json_bytes({"exit_code": code, "ended": datetime.now().astimezone().isoformat()}))
    except OSError:
        LOG.warning("event=exit_record_failed")
    try:
        merge_session_hints(run)
    except (OSError, LauncherError, ValueError):
        LOG.warning("event=hints_merge_failed")
    if profiles is not None:
        try:
            import_pc_settings(run, profiles)
        except (ConfigError, KeyError, LauncherError, OSError, UnicodeError):
            LOG.warning("event=pc_settings_import_failed")
    prune_run_payload(run)


RELEASE_IN_EXE = re.compile(rb"(?<![\w.])(\d+\.\d+\.\d+(?:\.\d+)?(?:-[A-Za-z0-9.]+)?) ([0-9a-f]{7,40}(?:-modified)?|unknown)\x00")


def game_release(game):
    """The release that compiled this installation's executable ("0.1.5-preview.1"), read from the SWR_RELEASE string the runtime
    embeds (runtime/main.c, switchrecomp.py release_id); None when it cannot be read (a development build says "dev")."""
    try:
        data = game.exe.read_bytes()
    except OSError:
        return None
    match = RELEASE_IN_EXE.search(data)
    return match[1].decode("ascii") if match else None


UNSTAMPED = "0.1.0 or older"   # what an executable without any release string was made by


def outdated_release(game, current=VERSION):
    """The older release this installation was compiled by, or None when it matches this launcher (or cannot be told).
    The release string came with the v0.1.5 previews: an executable without it was made by v0.1.0 or an earlier kit (UNSTAMPED);
    a development build without a stamp says "dev unknown" and is not called outdated."""
    if not game:
        return None
    release = game_release(game)
    if release:
        return release if version_tuple(release) < version_tuple(current) else None
    try:
        data = game.exe.read_bytes()
    except OSError:
        return None
    return None if b"dev unknown" in data else UNSTAMPED


def game_source(game):
    """The folder with exefs and romfs this installation was made from (its links point there), or None."""
    parent = game.exefs.parent
    if game.romfs.parent == parent and (parent / "exefs/main").is_file() and (parent / "exefs/main.npdm").is_file():
        return parent
    return None


def carry_saves(old, new):
    """Copy the old installation's saves into the new one when it has none yet; the old ones stay where they are."""
    if old is None or new is None or old.saves.resolve() == new.saves.resolve() or not old.saves.is_dir():
        return False
    if new.saves.is_dir() and any(new.saves.iterdir()):
        return False
    shutil.copytree(old.saves, new.saves, dirs_exist_ok=True)
    LOG.info("event=saves_carried from=%s", old.root)
    return True


def latest_run(profiles):
    runs = profiles.directory / "runs"
    return max((p for p in runs.iterdir() if p.is_dir()), default=None) if runs.is_dir() else None


def runtime_info(folders):
    for folder in folders:
        if folder is None:
            continue
        try:
            with read_local(folder, Path("Orbitals.log")) as stream:
                header = stream.read(16384).decode("utf-8", errors="replace")
            match = re.search(r"SwitchRecomp - Orbitals \(runtime ([\w.\-]+), built ([^)]+)\)", header)
            if match:
                info = {"recomp_version": match[1], "recomp_built": match[2]}
                release = re.search(r"\] release ([\w.\- ]+)", header)   # "<VERSION> <commit>" (switchrecomp.py release_id)
                if release:
                    info["release"], _, info["commit"] = release[1].strip().partition(" ")
                device = re.search(r"\[vk\] device: ([^\r\n]+)", header)
                if device:
                    info["vulkan_device"] = device[1].strip()
                return info
        except (OSError, LauncherError):
            continue
    return {}
