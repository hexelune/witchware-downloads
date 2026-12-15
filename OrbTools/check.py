"""Local smoke checks for the launcher. No external peers or game data needed."""
from contextlib import ExitStack
from pathlib import Path
import queue
import socket
import subprocess
import sys
import tempfile
import threading

sys.path.insert(0, str(Path(__file__).resolve().parent))
import bridge
import fps


def check_install_progress():
    from unittest.mock import patch
    import presence
    progress = bridge.InstallProgress()
    # The Windows launcher supplies the two stages before Python is ready.
    assert tuple(presence._INSTALL) == ("resume", "kit", "python", *progress.phases)
    assert all("install_" + key in presence._TEXT for key in progress.phases)
    events = []
    with patch.object(bridge, "emit", events.append):
        progress.update("components", 2, 25)
        progress.update("extract", 5_000_000_000, 10_000_000_000)
        progress.setup(4, "Analyzing the code...")
        progress.setup(4, "C generated: 2/1044 chunks (2s)")
        for n in (10, 11, 11, 10, 0, 1001):
            progress.setup(4, f"compiled {n}/1000 (1s)")
        progress.setup(4, "Unexpected diagnostic")
        progress.setup(4, "Linking Orbitals_code.dll ...")
        progress.setup(5, "Completing the game folder")
        progress.shader("Translating shaders 42%")
        progress.shader("Prepared 425 of 1,000 shaders. 575 could not be translated.")
        progress.shader("Translating shaders 42%")
    assert events == [
        "@install components 8 2 25", "@install extract 50 5000000000 10000000000",
        "@install analysis", "@install generate 0 2 1044", "@install compile 1 10 1000",
        "@install compile 1 11 1000", "@install link", "@install verify",
        "@install shaders 42", "@install shaders 42 425 1000",
    ], events
    print("Installer activity keys and measured progress OK")


def check_shader_progress():
    """Run the JSON-to-launcher protocol with synthetic local data only."""
    from contextlib import nullcontext, redirect_stdout
    from io import StringIO
    from unittest.mock import Mock, patch
    from types import SimpleNamespace

    def replay(env):
        state = bridge.launch.ShaderProgress(env)
        out = StringIO()
        with redirect_stdout(out):
            state.send("shader_scan")
            state.event(dict(phase="decode", container="private"))
            state.event(dict(phase="decode", status="done"))
            for n in (1, 1, 7):
                state.event(dict(phase="translate", cached=2, translated=n, failed=1, discovered=10))
            state.event(dict(phase="translate", discovered=1, translated=2))
            state.event(dict(phase="publish"))
            state.event(dict(phase="validate", checked=0, total=10))
            state.event(dict(phase="validate", checked=4, total=10))
            state.send("summary", 9, 10)
        return out.getvalue().splitlines()

    assert replay({}) == ["Translating shaders 40%", "Translating shaders 100%"]
    lines = replay({"ORBITALS_PREP_PROGRESS": "1"})
    assert len(lines) == 8 and all(s.startswith("@nxprep ") and "private" not in s for s in lines)
    task = Mock()
    task.process.return_value = nullcontext(SimpleNamespace(stdout=[s.encode() for s in lines], wait=lambda: 0))
    out = []
    with patch.object(bridge, "HOME", Path(__file__).parent / "unused"), patch.object(bridge, "emit", out.append):
        bridge.prepare(task, bridge.InstallProgress())
    assert task.process.call_args.kwargs["env"]["ORBITALS_PREP_PROGRESS"] == "1"
    assert [s for s in out if s.startswith("@")] == [
        "@install shader_scan", "@install shader_decode", "@install shaders 40 4 10",
        "@install shaders 100 10 10", "@install shader_save", "@install shader_verify 0 0 10",
        "@install shader_verify 40 4 10", "@install shader_verify 100 10 10", "@shader-skipped 1",
    ], out
    assert any("Пропущено 1" in s for s in out)
    print("Shader scan, decode, processing, cache publication and validation OK")


def local_role(role, port):
    bridge.init()
    lobby = bridge.lobby_for_gui()
    # Do not advertise to any other machine, including through VPNs.
    lobby.interfaces = lambda: iter([("127.0.0.2", "255.0.0.0")])
    lobby.networks = lambda: {"127.0.0.2": "127.0.0.1"}
    host = role == "host"
    with lobby.connect(host, bridge.launch.addresses, bind="127.0.0.1", port=port) as session:
        assert session.peer == ("127.0.0.2" if host else "127.0.0.1")
        session.barrier(b"bridge-test")
        assert session.quick_start
        session.countdown()
        print("matched", session.value(b"example")[:4].hex(), flush=True)


def pair():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    with ExitStack() as stack:
        messages = queue.Queue()
        def start(role):
            cmd = [sys.executable, "-X", "utf8", "-I", "-B", "-u", __file__, role, str(port)]
            p = stack.enter_context(subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                                   encoding="utf-8", stderr=subprocess.STDOUT))
            stack.callback(lambda: p.kill() if p.poll() is None else None)
            def read():
                for line in p.stdout:
                    messages.put((role, line.strip()))
                messages.put((role, "EOF"))
            threading.Thread(target=read, daemon=True).start()
            return p
        host, join = start("host"), None
        codes, result = {}, {}
        ready = approved = listed = False
        while len(result) != 2:
            who, line = messages.get(timeout=15)
            if line == "EOF" and who not in result:
                raise RuntimeError("Lobby check failed on " + who)
            if line.startswith("Жду второго") and join is None:
                join = start("join")
            elif "1/2" in line and "127.0.0.1" in line:
                listed = True
            elif line == "@choose":
                assert listed
                join.stdin.write("1\n")
                join.stdin.flush()
            elif line.startswith("@pair "):
                codes[who] = line.split()[1]
            elif line == "@confirm":
                ready = True
            elif line.startswith("matched "):
                result[who] = line.split()[1]
            if ready and len(codes) == 2 and not approved:
                assert codes["host"] == codes["join"] and len(codes["host"]) == 6
                approved = True
                host.stdin.write("!approve\n")
                host.stdin.flush()
        assert result["host"] == result["join"]
        assert host.wait(timeout=10) == join.wait(timeout=10) == 0
    print("Local launcher discovery, pairing confirmation and session agreement OK")


def check_defaults():
    game = bridge.GAME
    try:
        with tempfile.TemporaryDirectory() as test:
            import switchrecomp
            bridge.GAME = Path(test)
            ini = bridge.GAME / "Orbitals.ini"
            ini.write_text(switchrecomp.INI % {"title": "Orbitals"}, encoding="ascii")
            bridge.defaults()
            keys = dict(line.split("=", 1) for line in ini.read_text().splitlines())
            assert keys["language"] == "10" and keys["display_resolution"] == "1440"
            assert keys["scene_resolution"] == keys["lsfg"] == keys["dynamic_resolution"] == "0"
            assert keys["shadows"] == keys["fullscreen"] == keys["docked"] == "1"
            assert keys["button_layout"] == "auto"
            ini.write_bytes(b"keyboard_player=2\n")
            bridge.defaults()
            assert ini.read_bytes() == b"keyboard_player=2\n"
            work = Path(test)
            data = work / bridge.core.DATA
            project = data / "romfs/UECommandLine.txt"
            project.parent.mkdir(parents=True)
            project.write_text("Test", encoding="utf-8")
            source = data / "romfs_overlay" / bridge.launch.ENGINE
            source.parent.mkdir(parents=True)
            source.write_text("[Test]\n", encoding="utf-8")
            overlay = work / "online"
            with bridge.benchmark("host", True):
                bridge.launch.make_overlay(overlay, data, True, "127.0.0.1", "127.0.0.2")
            engine = (overlay / bridge.launch.ENGINE).read_text()
            assert "[Test]" in engine and "NetDriverDefinitions" in engine and "t.MaxFPS=0" in engine
            assert "FrameRateLimit=0" in (overlay / bridge.core.graphics.GUS).read_text()
            assert source.read_text() == "[Test]\n"
    finally:
        bridge.GAME = game
    print("First launch and existing preferences OK")


def check_setup_path():
    """Run the actual PowerShell entry point up to its first data check, offline."""
    import os
    import shutil
    if os.name != "nt":
        return
    ps = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    with tempfile.TemporaryDirectory() as test:
        root = Path(test) / "Orbitals [NUP]"
        script = root / "Liftoff-Dev/tools/release/setup-windows.ps1"
        script.parent.mkdir(parents=True)
        shutil.copyfile(bridge.KIT / "tools/release/setup-windows.ps1", script)
        data = root / "Копия [1]"
        data.mkdir()
        result = subprocess.run([ps, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                                 "-File", script, "-GameData", data], cwd=root,
                                stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                                stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW,
                                timeout=30, encoding="utf-8")
        log = "".join(result.stdout.splitlines())
        assert result.returncode == 1 and "Копия [1]" in log and "is missing" in log, log
        assert "ParameterArgumentValidationErrorNullNotAllowed" not in log
    print("Windows setup accepts bracketed paths and UTF-8 logs OK")


def check_pad_drawings():
    import pad_art
    expected = {"nintendo_join", "xbox_join", "playstation_join", "playstation_l", "playstation_r"}
    assert set(pad_art.TEXTURES) == expected
    for key, texture in pad_art.TEXTURES.items():
        assert texture.size == (65536 if key.endswith("_join") else 8388608)
    home = Path(__file__).resolve().parent
    left, right = [(home / "art" / f"xbox_{side}.bgra").read_bytes() for side in ("l","r")]
    assert len(left) == len(right) == 8388608 and left != right
    print("Controller drawings and local cache metadata OK")


def check_profiles():
    import os
    from unittest.mock import patch
    with patch.dict(os.environ, {"ORBITALS_VK_TRIAL": "1111", "SWR_PC_PROFILE": "light",
                                 "NXRT_VK_PARALLEL": "1"}):
        bridge.init()
        assert not any(k in os.environ for k in ("SWR_PC_PROFILE", "NXRT_VK_PARALLEL", "ORBITALS_VK_TRIAL"))
    import test_pair
    clean = {}
    for role in ("join", "solo", "host"):
        child = test_pair.game_environment(clean, Path("cache") / role, role)
        assert child.get("SWR_AUDIO_MUTE") == ("1" if role == "join" else None)
    assert not clean
    for mode in ("smooth", "light"):
        env = bridge.renderer_options(mode, "auto")
        bridge.launch.apply_frame_profile(env, "smooth")
        assert env["SWR_PC_PROFILE"] == mode and env["SWR_BUTTON_LAYOUT"] == "auto"
        assert env["SWR_INPUT_POLL_HZ"] == ("480" if mode == "smooth" else "240")
        assert env.get("NXRT_VK_UPSCALE") == ("fsr1" if mode == "light" else None)
        assert env["SWR_ASYNC_SUBMIT"] == "1" and env["SWR_SYNC_TARGET_FENCE"] == "0"
        assert env.get("NXRT_VK_TEX_WORKER") == ("1" if mode == "smooth" else None)
        assert "NXRT_VK_MULTI" not in env
        assert "SWR_DISPLAY_UNLOCKED" not in env
        for key in ("DEFER_FAST", "RT_UNBIND_KEEP", "RANGE_REVISION", "TEX_REVISION", "BATCH",
                    "STAGGER_COOLING", "COMPLETION_WAKE", "TEX_DIRECT", "MIP_REUSE", "SEQUENCE",
                    "TARGET_WAKE", "BIND_PLAN", "MEM_PLAN", "FENCE_SLOTS", "SUBMIT_WAKE"):
            assert env.get("NXRT_VK_" + key) == "1", key
        for key, value in dict(PRESENT="mailbox", DESC_STREAM="15", HOT_GAP="8", SPLIT_MS="2",
                               REPLAY_PLAN="3", DRAW_CACHE="11",
                               STAGING_MB="384" if mode == "smooth" else "256").items():
            assert env.get("NXRT_VK_" + key) == value, key
        for key in ("FLICKER", "FLIGHT", "ACQUIRE_PACE", "TEXTURE_AUDIT", "BIND_PAGES",
                    "STAGING_CACHED", "DEFER_STATS", "PHASES", "PARALLEL", "UPLOAD_QUEUE"):
            assert "NXRT_VK_" + key not in env, key
        probe = bridge.renderer_options(mode, "playstation", True)
        assert probe["SWR_BUTTON_LAYOUT"] == "playstation" and probe["NXRT_VK_FLICKER"] == "1"
    print("Rendering profiles, one-session diagnostics and controller overrides OK")


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] in ("host", "join"):
        local_role(sys.argv[1], int(sys.argv[2]))
    else:
        check_install_progress()
        check_shader_progress()
        check_defaults()
        check_setup_path()
        check_pad_drawings()
        check_profiles()
        fps.self_test()
        pair()
