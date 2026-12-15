# SwitchRecomp - Copyright 2026 MZ Labs

import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
from zipfile import ZipFile

from launcher import core, lan, reports


def build_fixture(path, build_byte=b"n"):
    data = path / core.DATA
    exefs = data / "exefs"
    paks = data / "romfs" / core.PAK_DIR
    exefs.mkdir(parents=True)
    paks.mkdir(parents=True)
    for name in ("main", "rtld", "sdk"):   # main: game update 1.0.5's build (the only one v0.1.7 installs), then the fixture's bytes
        ident = bytes.fromhex(core.SUPPORTED_MAIN_BUILD) + build_byte * 16 if name == "main" else build_byte * 32
        (exefs / name).write_bytes(b"NSO0" + bytes(60) + ident)
    (exefs / "main.npdm").write_bytes(b"META")
    for pak in core.PAKS:
        (paks / pak).write_bytes(b"Empty test container")
    (path / core.EXE).write_bytes(b"MZ\0\0" if core.WINDOWS else b"\x7fELF")
    (path / core.EXE).chmod(0o755)
    (path / core.MODULE).write_bytes(b"Fixture, no game code")
    return data


class SupportedGameTest(unittest.TestCase):
    def test_only_game_update_1_0_5_is_installed(self):
        core.require_supported_game({"main": core.SUPPORTED_MAIN_BUILD + "0" * 32})
        with self.assertRaisesRegex(core.LauncherError, "version 1.0.0.*1.0.5.*saves.*v0.1.6"):
            core.require_supported_game({"main": core.BASE_GAME_MAIN_BUILD + "0" * 32})
        with self.assertRaisesRegex(core.LauncherError, "not supported"):
            core.require_supported_game({"main": "ab" * 32})
        self.assertFalse(core.game_supported({"main": core.BASE_GAME_MAIN_BUILD + "0" * 32}))

    def test_a_1_0_0_folder_is_refused_before_setup_runs(self):
        with tempfile.TemporaryDirectory() as tmp:
            data = build_fixture(Path(tmp) / "dump")
            main = data / "exefs" / "main"
            main.write_bytes(b"NSO0" + bytes(60) + bytes.fromhex(core.BASE_GAME_MAIN_BUILD) + bytes(16))
            with self.assertRaisesRegex(core.LauncherError, "1.0.5"):
                core.install_from_files(data, Path(tmp) / "games", command=["unused"])


class RenameInstallationTest(unittest.TestCase):
    def locked(self, failures, winerror=5):
        calls = []

        def rename(path, target):
            calls.append(target)
            if len(calls) <= failures:
                error = PermissionError(winerror, "locked")
                error.winerror = winerror
                raise error
        return calls, rename

    def test_a_lock_that_lasts_several_seconds_is_waited_out(self):
        calls, rename = self.locked(30)
        with patch.object(Path, "rename", rename), patch.object(core.time, "sleep") as sleep:
            core.rename_installation(Path("a"), Path("b"), windows=True)
        self.assertEqual(len(calls), 31)
        self.assertEqual(sleep.call_count, 30)

    def test_a_permanent_lock_fails_after_about_ten_seconds(self):
        calls, rename = self.locked(10 ** 6)
        with patch.object(Path, "rename", rename), patch.object(core.time, "sleep") as sleep:
            with self.assertRaises(PermissionError):
                core.rename_installation(Path("a"), Path("b"), windows=True)
        self.assertEqual(len(calls), core.RENAME_ATTEMPTS)
        self.assertLessEqual(sleep.call_count * 0.25, 10)

    def test_other_errors_and_other_systems_are_not_retried(self):
        for windows, winerror in ((True, 2), (False, 5)):
            calls, rename = self.locked(10 ** 6, winerror)
            with patch.object(Path, "rename", rename), patch.object(core.time, "sleep") as sleep:
                with self.assertRaises(PermissionError):
                    core.rename_installation(Path("a"), Path("b"), windows=windows)
            self.assertEqual((len(calls), sleep.call_count), (1, 0))


class ShippedPipelineSeedTest(unittest.TestCase):
    def test_the_supported_build_ships_a_seed_of_plain_pipeline_lines(self):
        seed = core.REPO / "tools/nxshader/pipeline_seeds" / (core.SUPPORTED_MAIN_BUILD + ".tsv")
        lines = seed.read_text(encoding="ascii").splitlines()
        self.assertGreater(len(lines), 1000)
        for line in lines:
            fields = line.split("	")
            self.assertIn((fields[0], len(fields)), (("G", 7), ("C", 2)), line)
            for field in fields[1:]:
                self.assertRegex(field, r"^[0-9a-f/:v.f-]+$")


class InstallJobsTest(unittest.TestCase):
    def test_jobs_follow_the_usable_processors_and_the_override(self):
        with patch.dict(os.environ, {"ORBITALS_COMPILE_JOBS": ""}):
            jobs = core.install_jobs()
            self.assertTrue(1 <= jobs <= 16)
            with patch.object(core.os, "process_cpu_count", return_value=4, create=True):
                self.assertLessEqual(core.install_jobs(), 4)
        with patch.dict(os.environ, {"ORBITALS_COMPILE_JOBS": "3"}):
            self.assertEqual(core.install_jobs(), 3)
        with patch.dict(os.environ, {"ORBITALS_COMPILE_JOBS": "0"}):
            self.assertTrue(1 <= core.install_jobs() <= 16)


class LocalStateTest(unittest.TestCase):
    def setUp(self):
        def shader_dependencies(local, components, env, on_progress=lambda event: None, task=None):
            tools = local / "tools/shader-deps"
            ready = {"phase": "deps_ready", "dotnet": str(tools / "dotnet10/dotnet"),
                     "spirv_tools": str(tools / "spirv-tools/bin"), "cxx": str(tools / "zig/zig")}
            on_progress(ready)
            return ready

        self.enterContext(patch.object(core, "linux_dependencies", autospec=True, side_effect=shader_dependencies))
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name).resolve()
        self.profiles = core.Profiles(self.root / "launcher")
        self.native = self.root / "build with spaces"
        self.data = build_fixture(self.native)

    def test_move_reconnects_broken_links_without_touching_binaries(self):
        copy = build_fixture(self.root / "original copy")
        for name in ("exefs", "romfs"):
            shutil.rmtree(self.data / name)
            core.link_directory(self.data / name, copy / name)
        moved_copy = copy.parent.with_name("moved copy")
        copy.parent.rename(moved_copy)
        moved = self.native.with_name("moved installation")
        self.native.rename(moved)
        module = moved / core.MODULE
        native_code = b"compiled metadata" + bytes.fromhex(core.SUPPORTED_MAIN_BUILD) + b"n" * 16 + b"n" * 32
        module.write_bytes(native_code)
        with self.assertRaisesRegex(core.LauncherError, "folder could not be found"):
            core.installation(self.native)
        with self.assertRaises(core.InstallationLinksMissing):
            core.installation(moved)
        wrong = build_fixture(self.root / "wrong copy", b"x")
        with self.assertRaisesRegex(core.LauncherError, "does not match"):
            core.repair_installation(moved, wrong)
        repaired = core.repair_installation(moved, moved_copy / core.DATA)
        self.assertEqual(repaired.exefs, moved_copy / core.DATA / "exefs")
        self.assertEqual(repaired.romfs, moved_copy / core.DATA / "romfs")
        self.assertEqual(module.read_bytes(), native_code)

    def test_migration_copies_profile_saves_and_cache_then_survives_moving_kit(self):
        kit = self.root / "kit"
        game = kit / "game"
        build_fixture(game)
        self.profiles.update(install=str(game), source=str(self.data))
        saves = self.profiles.saves / "user"
        saves.mkdir()
        (saves / "AutoSave").write_bytes(b"GVAS-test")
        runs = self.profiles.directory / "runs"
        runs.mkdir()
        core.link_directory(runs / "old", self.data)
        cache = self.profiles.root / "shader-cache"
        cache.mkdir()
        (cache / "compiled").write_bytes(b"shader")
        destination = kit / "portable-data"
        core.migrate_portable_data(self.profiles.root, destination, kit)
        with self.assertRaisesRegex(core.LauncherError, "already exists"):
            core.migrate_portable_data(self.profiles.root, destination, kit)
        moved = kit.with_name("moved kit")
        kit.rename(moved)
        portable = core.Profiles(moved / "portable-data", kit=moved)
        self.assertEqual(portable.location("install"), moved / "game")
        self.assertEqual(portable.location("source"), self.data)
        self.assertEqual((portable.saves / "user" / "AutoSave").read_bytes(), b"GVAS-test")
        self.assertEqual((portable.root / "shader-cache" / "compiled").read_bytes(), b"shader")
        self.assertFalse((portable.directory / "runs").exists())
        self.assertTrue((saves / "AutoSave").is_file())

    def test_controller_scan_never_runs_an_older_runtime(self):
        game = core.installation(self.native)
        with patch.object(core, "REPO", self.root), patch.object(core.subprocess, "run") as run:
            with self.assertRaisesRegex(core.LauncherError, "updated Orbitals runtime"):
                core.gamepad_inventory(game)
            run.assert_not_called()

    def test_controller_scan_lists_recognized_and_unmapped_devices(self):
        game = core.installation(self.native)
        with game.exe.open("ab") as image:
            image.write(core.GAMEPAD_INVENTORY.encode("ascii"))
        output = f"{core.GAMEPAD_INVENTORY}\nbackend\tSDL\npad\t1\tTest pad\npad\t0\tUSB joystick\n"
        with patch.object(core.subprocess, "run", return_value=SimpleNamespace(stdout=output, returncode=0)) as run:
            self.assertEqual(core.gamepad_inventory(game), ("SDL", [("Test pad", True), ("USB joystick", False)]))
            self.assertEqual(run.call_args.args[0], [str(game.exe), "--list-gamepads"])

    def test_mouse_settings_inherit_existing_ini_until_overridden(self):
        game = core.installation(self.native)
        args, _ = core.launch_options(game, self.root, self.root / "cache", self.profiles.settings)
        self.assertIn("--keyboard_player=1", args)
        self.assertFalse(any(arg.startswith("--mouse_") for arg in args))
        self.profiles.update_active(settings={"keyboard": 2, "mouse_camera": True, "mouse_sensitivity": 145})
        args, _ = core.launch_options(game, self.root, self.root / "cache", self.profiles.settings)
        self.assertTrue({"--keyboard_player=2", "--mouse_right_stick=1", "--mouse_sensitivity=1.45"}.issubset(args))
        with self.assertRaises(core.LauncherError):
            core.validate_settings(self.profiles.settings | {"mouse_sensitivity": 501})

    def test_in_game_settings_follow_the_profile_that_started_the_session(self):
        first = self.profiles.active
        self.profiles.update_active(settings={"mouse_sensitivity": 145})
        run = self.profiles.directory / "runs" / "session"
        run.mkdir(parents=True)
        (run / "orbitals-pc-settings.ini").write_text(
            "[Settings]\nborderless=1\nwindow_height=720\nvsync=0\nfps=60\nscene_height=900\n"
            "volume=65\nkeyboard=2\nmouse=1\nvibration=0\n", encoding="ascii")
        self.profiles.create("Second player")
        core.finish_session(run, 0, self.profiles)
        self.assertEqual(self.profiles.settings, core.DEFAULT_SETTINGS)
        self.profiles.select(first)
        settings = self.profiles.settings
        self.assertEqual(settings, core.DEFAULT_SETTINGS | {
            "display": "Borderless", "size": "1280x720", "vsync": False, "fps": "60 (experimental)",
            "mode": "1600x900", "gfx_preset": "Custom", "volume": 65, "keyboard": 2, "mouse_camera": True,
            "mouse_sensitivity": 145, "vibration": False,
        })
        game = core.installation(self.native)
        args, env = core.launch_options(game, run, self.root / "cache", settings)
        self.assertIn("--fullscreen=1", args)
        self.assertIn("--keyboard_player=2", args)
        if core.WINDOWS:
            self.assertIn("--vibration=0", args)
        self.assertEqual(env["SWR_AUDIO_VOLUME"], "65")
        self.assertEqual(env["NXRT_VK_PRESENT"], "immediate")

    def test_in_game_mouse_sensitivity_updates_the_next_launch(self):
        run = self.profiles.directory / "runs" / "session"
        run.mkdir(parents=True)
        config = run / "orbitals-pc-settings.ini"
        config.write_text("[Settings]\nmouse_sensitivity=175\n", encoding="ascii")
        core.import_pc_settings(run, self.profiles)
        self.assertEqual(self.profiles.settings["mouse_sensitivity"], 175)
        config.write_text("[Settings]\nmouse_sensitivity=501\n", encoding="ascii")
        core.import_pc_settings(run, self.profiles)
        args, _ = core.launch_options(core.installation(self.native), run, self.root / "cache", self.profiles.settings)
        self.assertIn("--mouse_sensitivity=1.75", args)

    def test_in_game_upscaling_filter_updates_the_next_launch(self):
        run = self.profiles.directory / "runs" / "session"
        run.mkdir(parents=True)
        config = run / "orbitals-pc-settings.ini"
        config.write_text("[Settings]\nupscale=2\n", encoding="ascii")
        core.import_pc_settings(run, self.profiles)
        self.assertEqual(self.profiles.settings["upscale"], "FSR1")
        config.write_text("[Settings]\nupscale=3\n", encoding="ascii")
        core.import_pc_settings(run, self.profiles)
        _, env = core.launch_options(core.installation(self.native), run, self.root / "cache", self.profiles.settings)
        self.assertEqual(env["NXRT_VK_UPSCALE"], "fsr1")

    def test_fps_counter_reaches_the_game_and_comes_back_from_it(self):
        game = core.installation(self.native)
        run = self.profiles.directory / "runs" / "session"
        run.mkdir(parents=True)
        _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
        self.assertEqual((env["SWR_FPS_COUNTER"], env["SWR_FPS_COUNTER_CORNER"]), ("0", "0"))
        self.profiles.update_active(settings={"fps_counter": True, "fps_counter_corner": "Bottom right"})
        _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
        self.assertEqual((env["SWR_FPS_COUNTER"], env["SWR_FPS_COUNTER_CORNER"]), ("1", "3"))
        with self.assertRaises(core.LauncherError):
            core.validate_settings(self.profiles.settings | {"fps_counter_corner": "Middle"})
        (run / "orbitals-pc-settings.ini").write_text("[Settings]\nfps_counter=0\nfps_counter_corner=1\n", encoding="ascii")
        core.import_pc_settings(run, self.profiles)
        self.assertEqual((self.profiles.settings["fps_counter"], self.profiles.settings["fps_counter_corner"]), (False, "Top right"))
        (run / "orbitals-pc-settings.ini").write_text("[Settings]\nfps_counter=1\nfps_counter_corner=7\n", encoding="ascii")
        core.import_pc_settings(run, self.profiles)
        self.assertEqual((self.profiles.settings["fps_counter"], self.profiles.settings["fps_counter_corner"]), (True, "Top right"))

    def fake_shader_tools(self, prepare_body):
        tools = self.native / "nxshader"
        tools.mkdir()
        (tools / "nxs_live.py").write_text("", encoding="utf-8")
        (tools / "nxs_kraken.py").write_text(
            "import json, os, sys\nout = sys.argv[sys.argv.index('--out') + 1]\nos.makedirs(out, exist_ok=True)\n"
            "open(os.path.join(out, 'ooz_kraken.dll' if os.name == 'nt' else 'libooz_kraken.so'), 'wb').write(b'x')\n"
            "print(json.dumps({'phase': 'built'}))\n", encoding="utf-8")
        (tools / "nxs_prepare.py").write_text(prepare_body, encoding="utf-8")
        return tools

    def test_pipeline_seed_of_the_installed_build_reaches_the_runtime(self):
        tools = self.fake_shader_tools("")
        game = core.installation(self.native)
        run = self.root / "run"
        run.mkdir()
        _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
        self.assertNotIn("NXRT_VK_PIPELINE_SEED", env)
        (tools / "pipeline_seeds").mkdir()
        seed = tools / "pipeline_seeds" / (game.ids["main"][:32] + ".tsv")
        seed.write_text("C\t0123456789abcdef\n", encoding="utf-8")
        _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
        self.assertEqual(env["NXRT_VK_PIPELINE_SEED"], str(seed))

    def test_writeback_comparison_switch_reaches_the_next_launch(self):
        game = core.installation(self.native)
        run = self.root / "run"
        cache = self.root / "cache"
        with patch.dict("os.environ", {"NXRT_VK_WB_GPU": "2"}):
            _, env = core.launch_options(game, run, cache, self.profiles.settings)
            self.assertEqual(env["NXRT_VK_WB_GPU"], "2")
            for enabled in (False, True):
                self.profiles.update_active(settings={"wb_gpu": enabled})
                restored = core.Profiles(self.profiles.root).settings
                _, env = core.launch_options(game, run, cache, restored)
                self.assertEqual(env["NXRT_VK_WB_GPU"], str(int(enabled)))

    def test_shader_preparation_relays_progress_and_records_the_summary(self):
        self.fake_shader_tools(
            "import json, os, sys\nargs = sys.argv\ncache = args[args.index('--cache') + 1]\nos.makedirs(cache, exist_ok=True)\n"
            "assert os.path.isfile(args[args.index('--decoder') + 1])\n"
            "print(json.dumps({'phase': 'translate', 'discovered': 4, 'cached': 1, 'translated': 2, 'failed': 1}))\n"
            "done = {'phase': 'done', 'discovered': 4, 'cached': 1, 'translated': 2, 'failed': 1, 'validated': 3, 'seconds': 60}\n"
            "open(os.path.join(cache, 'PREPARED'), 'w').write(json.dumps(done))\nprint(json.dumps(done))\n")
        game = core.installation(self.native)
        self.assertIsNone(core.shader_preparation(game, self.profiles))
        events = []
        summary = core.prepare_shaders(game, self.profiles, on_progress=events.append)
        phases = [] if core.WINDOWS else ["deps_ready"]
        self.assertEqual([e["phase"] for e in events], phases + ["decoder", "translate", "done"])
        self.assertEqual(summary["validated"], 3)
        self.assertEqual(core.shader_preparation(game, self.profiles)["discovered"], 4)
        decoder = self.profiles.root / "tools" / "kraken"
        self.assertTrue(any(decoder.iterdir()))

    def test_shader_preparation_error_is_reported(self):
        self.fake_shader_tools("import json\nprint(json.dumps({'phase': 'error', 'error': 'no Unreal IoStore container'}))\nraise SystemExit(1)\n")
        game = core.installation(self.native)
        with self.assertRaisesRegex(core.LauncherError, "no Unreal IoStore container"):
            core.prepare_shaders(game, self.profiles)
        self.assertIsNone(core.shader_preparation(game, self.profiles))

    def test_diagnostics_pass_explicit_profiling_options_only_when_asked(self):
        game = core.installation(self.native)
        run = self.root / "run"
        run.mkdir()
        options = {"NXRT_VK_LOG_RES": "1", "NXRT_VK_COMPLETION_WAKE": "1", "SWR_SYNC_TARGET_FENCE": "1"}
        for trace, sync, replay in (("3000:30", "600:3000", "1"), ("hotkey:30", "600:trace", "0")):
            config = options | {"SWR_TRACE_SYNC": sync, "SWR_TRACE": trace, "SWR_ASYNC_SUBMIT": replay}
            with self.subTest(trace=trace), patch.dict(core.os.environ, config | {"ORBITALS_DIAGNOSTICS": "0"}):
                _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
                self.assertFalse(config.keys() & env.keys())
            with self.subTest(trace=trace), patch.dict(core.os.environ, config | {"ORBITALS_DIAGNOSTICS": "1"}):
                _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
                self.assertEqual({key: env[key] for key in config}, config)

    def test_vulkan_validation_requires_explicit_opt_in(self):
        game = core.installation(self.native)
        for value, expected in ((None, "0"), ("0", "0"), ("1", "1"), ("bad", "0")):
            with self.subTest(value=value), patch.dict(core.os.environ):
                if value is None:
                    core.os.environ.pop("NXRT_VK_VALIDATION", None)
                else:
                    core.os.environ["NXRT_VK_VALIDATION"] = value
                _, env = core.launch_options(game, self.root / "run", self.root / "cache", self.profiles.settings)
                self.assertEqual(env["NXRT_VK_VALIDATION"], expected)

    def test_flight_recorder_is_off_for_players_unless_asked(self):
        game = core.installation(self.native)
        run = self.root / "run"
        run.mkdir()
        _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
        self.assertEqual(env["NXRT_VK_FLIGHT"], "0")
        with patch.dict(core.os.environ, {"NXRT_VK_FLIGHT": "1"}):
            _, env = core.launch_options(game, run, self.root / "cache", self.profiles.settings)
        self.assertEqual(env["NXRT_VK_FLIGHT"], "1")

    def test_only_valid_graphics_test_overrides_are_forwarded(self):
        game = core.installation(self.native)
        flags = ("NXRT_VK_SHARED_VOLATILE", "NXRT_VK_SUBGROUP32", "NXRT_VK_SHADOW_LAZY",
                 "NXRT_VK_WARP_SYNC", "NXRT_VK_NO_CONTRACT", "NXRT_VK_CB_RELEASE")
        for value in ("0", "1", "", "bad"):
            overrides = {name: value for name in flags}
            with self.subTest(value=value), patch.dict(core.os.environ, overrides | {"NXRT_EXIT_AT_PRESENT": "1"}):
                _, env = core.launch_options(game, self.root / "run", self.root / "cache", self.profiles.settings)
                self.assertEqual({name: env[name] for name in flags if name in env},
                                 overrides if value in ("0", "1") else {})
                self.assertNotIn("NXRT_EXIT_AT_PRESENT", env)

    def test_shader_translator_finds_headers_through_session_link(self):
        link = self.root / "nxshader"
        core.link_directory(link, core.REPO / "tools/nxshader")
        self.addCleanup(link.rmdir if core.WINDOWS else link.unlink)
        result = subprocess.run([sys.executable, "-I", str(link / "nxs_live.py"), "--help"],
                                cwd=self.root, capture_output=True, text=True, timeout=15)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("--cache", result.stdout)

    def test_prepares_matching_data_and_reports_progress(self):
        dumps = self.root / "source"
        shutil.copytree(self.data, dumps)
        (dumps / "control").mkdir()
        (dumps / "control/control.nacp").write_bytes(bytes(0x3060) + b"7.2.1\0")
        progress = []
        dest = core.prepare(dumps, core.installation(self.native), self.root / "installs",
                            lambda done, total: progress.append((done, total)))
        self.assertEqual(dest.ids, core.installation(self.native).ids)
        self.assertEqual(dest.version, "7.2.1")
        self.assertEqual(progress[-1][0], progress[-1][1])
        self.assertTrue((dumps / "exefs/main").is_file())

    def test_missing_files_and_inaccessible_source(self):
        (self.data / "romfs" / core.PAK_DIR / core.PAKS[0]).unlink()
        with self.assertRaisesRegex(core.LauncherError, "Incomplete RomFS"):
            core.installation(self.native)
        self.assertEqual(core.installation(self.native, template=True).root, self.native)
        with self.assertRaises(FileNotFoundError):
            core.prepare(self.root / "absent", core.installation(self.native, template=True),
                         self.root / "installs", lambda *_: None)
        with patch("launcher.core.tree_files", side_effect=PermissionError("Permission denied")):
            with self.assertRaises(PermissionError):
                core.prepare(self.data, core.installation(self.native, template=True),
                             self.root / "installs", lambda *_: None)

    def test_rejects_mismatched_exefs_and_romfs(self):
        template = core.installation(self.native)
        alternative = build_fixture(self.root / "alt", build_byte=b"x")
        target = self.root / "installs"
        with self.assertRaisesRegex(core.LauncherError, "ExeFS version does not match"):
            core.prepare(alternative, template, target, lambda *_: None)
        (alternative / "exefs/main").write_bytes((self.data / "exefs/main").read_bytes())
        (alternative / "exefs/sdk").write_bytes((self.data / "exefs/sdk").read_bytes())
        (alternative / "exefs/rtld").write_bytes((self.data / "exefs/rtld").read_bytes())
        (alternative / "romfs" / core.PAK_DIR / "global.utoc").write_bytes(b"Different table")
        with self.assertRaisesRegex(core.LauncherError, "RomFS version does not match"):
            core.prepare(alternative, template, target, lambda *_: None)

    def test_disk_space_check_and_interrupted_prepare(self):
        template = core.installation(self.native)
        target = self.root / "installs"
        with patch("launcher.core.shutil.disk_usage", return_value=SimpleNamespace(free=0)):
            with self.assertRaisesRegex(core.LauncherError, "Not enough disk space"):
                core.prepare(self.data, template, target, lambda *_: None)
        completed = core.prepare(self.data, template, target, lambda *_: None)

        def interrupted(*_):
            raise InterruptedError

        with self.assertRaises(InterruptedError):
            core.prepare(self.data, template, target, interrupted)
        self.assertEqual(list(target.iterdir()), [completed.root])

    def test_preparation_and_import_reject_links(self):
        folder = self.root / "outside"
        folder.mkdir()
        evil = self.data / "romfs" / "link"
        core.link_directory(evil, folder)
        self.addCleanup(evil.rmdir if core.WINDOWS else evil.unlink)
        with self.assertRaisesRegex(core.LauncherError, "junction"):
            core.prepare(self.data, core.installation(self.native), self.root / "installs", lambda *_: None)
        copied = self.root / "fake-save"
        copied.mkdir()
        core.link_directory(copied / "user", folder)
        with self.assertRaisesRegex(core.LauncherError, "junction"):
            self.profiles.restore(copied)

    def test_settings_are_profile_specific_and_validate_arguments(self):
        main = self.profiles.active
        self.profiles.update_active(settings={"volume": 25, "display": "Borderless"})
        self.profiles.create("Passager")
        self.profiles.rename("Nova")
        self.assertEqual(self.profiles.settings["volume"], 100)
        with self.assertRaisesRegex(core.LauncherError, "already used"):
            self.profiles.create("nova")
        self.profiles.select(main)
        settings = self.profiles.settings
        self.assertEqual(settings["volume"], 25)
        game = core.installation(self.native)
        argv, env = core.launch_options(game, self.root, self.root / "cache", settings)
        self.assertIn("--fullscreen=1", argv)
        self.assertEqual(env["SWR_AUDIO_VOLUME"], "25")
        with self.assertRaises(core.LauncherError):
            core.launch_options(game, self.root, self.root / "cache", settings | {"size": "10x10"})

    def test_launch_layout_uses_active_profile_and_preserves_source_saves(self):
        first = self.profiles.active
        game = core.installation(self.native)
        original = game.saves / "user"
        original.mkdir(parents=True)
        (original / "AutoSave").write_bytes(b"GVAS original")
        first_run = core.session_directory(game, self.profiles)
        (first_run / core.DATA / "save/user").mkdir()
        (first_run / core.DATA / "save/user/AutoSave").write_bytes(b"GVAS active")
        self.profiles.create("Nova")
        second_run = core.session_directory(game, self.profiles)
        self.assertFalse((second_run / core.DATA / "save/user/AutoSave").exists())
        self.profiles.select(first)
        self.assertEqual((self.profiles.saves / "user/AutoSave").read_bytes(), b"GVAS active")
        core.prune_run_payload(first_run)
        core.prune_run_payload(second_run)
        self.assertEqual((original / "AutoSave").read_bytes(), b"GVAS original")

    def test_backup_export_restore_and_archive(self):
        active = self.profiles.active
        save = self.profiles.saves / "user/AutoSave"
        save.parent.mkdir()
        save.write_bytes(b"GVAS original")
        backup = self.profiles.backup()
        self.assertEqual((backup / "user/AutoSave").read_bytes(), b"GVAS original")
        out = self.profiles.export(self.root)
        save.write_bytes(b"GVAS changed")
        previous = self.profiles.restore(out)
        self.assertEqual((previous / "user/AutoSave").read_bytes(), b"GVAS changed")
        self.assertEqual(save.read_bytes(), b"GVAS original")
        with self.assertRaisesRegex(core.LauncherError, "at least one"):
            self.profiles.archive()
        self.profiles.create("Second")
        self.profiles.select(active)
        self.profiles.archive()
        archive = self.profiles.root / "archived-profiles" / active / "save/user/AutoSave"
        self.assertEqual(archive.read_bytes(), b"GVAS original")

    def test_interrupted_restore_recovers_previous_save(self):
        save = self.profiles.saves / "user/AutoSave"
        save.parent.mkdir()
        save.write_bytes(b"GVAS previous")
        backups = self.profiles.directory / "backups"
        backups.mkdir()
        self.profiles.saves.rename(backups / "BeforeRestore-test")
        reloaded = core.Profiles(self.profiles.root)
        self.assertEqual((reloaded.saves / "user/AutoSave").read_bytes(), b"GVAS previous")

    def test_launch_nonblocking_and_persists_normal_and_abnormal_exit(self):
        game = core.installation(self.native)
        popen = subprocess.Popen
        for expected in (0, 17):
            def stand_in(command, **kwargs):
                if isinstance(command, str):
                    return popen(command, **kwargs)
                self.assertEqual(command[0], str(kwargs["cwd"] / core.EXE))
                self.assertIn("--renderer=vulkan", command)
                return popen([sys.executable, "-c", f"import sys; print('fixture'); sys.exit({expected})"], **kwargs)
            with patch("launcher.core.subprocess.Popen", side_effect=stand_in):
                process, run = core.launch(game, self.profiles)
            code = process.wait(timeout=10)
            core.finish_session(run, code)
            self.assertEqual(code, expected)
            self.assertEqual(json.loads((run / "exit.json").read_bytes())["exit_code"], expected)
            self.assertIn("fixture", (run / "console.log").read_text())
            self.assertFalse((run / core.EXE).exists())

    def test_lan_uses_the_active_profile_and_cleans_up_its_overlay(self):
        game = core.installation(self.native)
        with (game.root / core.EXE).open("ab") as runtime:
            runtime.write(b"--check-lan")
        (game.romfs / "UECommandLine.txt").write_text("Orbitals.uproject", encoding="utf-8")
        key = "a" * 32
        session = lan.Session.create("join", "127.0.0.2", key)
        self.assertNotIn(key, repr(session))
        popen = subprocess.Popen

        def stand_in(command, **kwargs):
            if "cwd" not in kwargs:
                return popen(command, **kwargs)
            run, env = kwargs["cwd"], kwargs["env"]
            overlay = run / lan.OVERLAY
            self.assertEqual(env["SWR_LAN_ROLE"], "join")
            self.assertEqual(env["SWR_LAN_PEER"], "127.0.0.2")
            self.assertEqual(env["SWR_LAN_KEY"], key)
            self.assertEqual(Path(env["SWR_ROMFS_EXTRA_OVERLAY"]), overlay)
            self.assertEqual((run / core.DATA / "save").resolve(), self.profiles.saves.resolve())
            self.assertIn("127.0.0.2:7777", (overlay / "UECommandLine.txt").read_text())
            self.assertNotIn(key, " ".join(command))
            return popen([sys.executable, "-c", "pass"], **kwargs)

        with patch("launcher.core.subprocess.Popen", side_effect=stand_in):
            process, run = core.launch(game, self.profiles, lan_session=session)
        core.finish_session(run, process.wait(timeout=10))
        self.assertFalse((run / lan.OVERLAY).exists())
        self.assertEqual((game.romfs / "UECommandLine.txt").read_text(), "Orbitals.uproject")

    def launched_ini(self, **settings):
        """The session's Orbitals.ini of a launch with these profile settings (the game is a stand-in process)."""
        self.profiles.update_active(settings=self.profiles.profile["settings"] | settings)
        game = core.installation(self.native)
        process, run = self.launch_stand_in(game)
        process.wait(timeout=10)
        return {line.partition("=")[0]: line.partition("=")[2] for line in (run / "Orbitals.ini").read_text().splitlines() if "=" in line}

    def launch_stand_in(self, game):
        popen = subprocess.Popen
        with patch("launcher.core.subprocess.Popen", side_effect=lambda c, **k: popen([sys.executable, "-c", "pass"], **k)):
            return core.launch(game, self.profiles)

    CONTROL_KEYS = {"button_layout", "gyro", "gyro_sensitivity_x", "gyro_sensitivity_y", "gyro_button", "gyro_button_mode", "gyro_calibrate"}

    def test_controls_defaults_leave_nintendo_and_gyro_off(self):
        ini = self.launched_ini()
        self.assertEqual({key: ini[key] for key in self.CONTROL_KEYS & set(ini)}, {})
        self.assertNotIn("button_accept_bottom", ini)

    def test_button_layout_xbox_and_playstation(self):
        for layout, value in (("Xbox", "xbox"), ("PlayStation", "playstation")):
            ini = self.launched_ini(button_layout=layout)
            self.assertEqual(ini["button_layout"], value)
            self.assertEqual(ini["button_accept_bottom"], "1")
        ini = self.launched_ini(button_layout="Nintendo")
        self.assertNotIn("button_layout", ini)
        self.assertNotIn("button_accept_bottom", ini)

    def test_retired_checkbox_does_not_override_layout(self):
        for legacy in (True, False):
            for layout in ("Xbox", "PlayStation"):
                self.assertEqual(self.launched_ini(button_layout=layout, button_accept_bottom=legacy)["button_accept_bottom"], "1")
            self.assertNotIn("button_accept_bottom", self.launched_ini(button_layout="Nintendo", button_accept_bottom=legacy))

    def test_nintendo_clears_previous_game_ini_accept_override(self):
        (self.native / "Orbitals.ini").write_text("button_layout=playstation\nbutton_accept_bottom=1\n")
        ini = self.launched_ini(button_layout="Nintendo")
        self.assertNotIn("button_layout", ini)
        self.assertNotIn("button_accept_bottom", ini)

    def test_gyro_always_writes_the_five_keys(self):
        ini = self.launched_ini(gyro="Always", gyro_sensitivity_x=2.25, gyro_sensitivity_y=0.5, gyro_button="Right paddle",
                                gyro_button_mode="Press to toggle")
        self.assertEqual({key: ini[key] for key in self.CONTROL_KEYS - {"button_layout", "gyro_calibrate"}},
                         {"gyro": "always", "gyro_sensitivity_x": "2.25", "gyro_sensitivity_y": "0.50", "gyro_button": "paddle_right",
                          "gyro_button_mode": "toggle"})
        self.assertNotIn("gyro_calibrate", ini)
        self.assertEqual(self.launched_ini(gyro="While aiming (left trigger)")["gyro"], "aim")
        defaults = self.launched_ini(gyro="Always", gyro_sensitivity_x=1.5, gyro_button="None")
        self.assertEqual((defaults["gyro_sensitivity_x"], defaults["gyro_button"]), ("1.50", "none"))

    def test_gyro_off_writes_no_gyro_key_even_when_set_up(self):
        ini = self.launched_ini(gyro="Off", gyro_sensitivity_x=3.0, gyro_calibrate=True)
        self.assertFalse({key for key in ini if key.startswith("gyro")})
        self.assertTrue(self.profiles.settings["gyro_calibrate"])

    def test_gyro_calibrate_is_written_once(self):
        self.assertEqual(self.launched_ini(gyro="Always", gyro_calibrate=True)["gyro_calibrate"], "1")
        self.assertFalse(self.profiles.settings["gyro_calibrate"])
        self.assertEqual(core.Profiles(self.profiles.root).settings["gyro"], "Always")
        self.assertNotIn("gyro_calibrate", self.launched_ini())

    def test_calibration_save_failure_preserves_running_process(self):
        self.profiles.update_active(settings={"gyro": "Always", "gyro_calibrate": True})
        game = core.installation(self.native)
        with patch.object(self.profiles, "update_active", side_effect=OSError("disk full")):
            process, run = self.launch_stand_in(game)
        process.wait(timeout=10)
        self.assertTrue(self.profiles.settings["gyro_calibrate"])
        self.assertIn("gyro_calibrate=1", (run / "Orbitals.ini").read_text())

    def test_controls_settings_are_validated(self):
        core.validate_settings(core.DEFAULT_SETTINGS | {"gyro_sensitivity_x": 4, "gyro_sensitivity_y": 0.5})
        for key, value in (("button_layout", "Sega"), ("gyro", "Sometimes"), ("gyro_button", "Select"), ("gyro_button_mode", "Hold"),
                           ("gyro_sensitivity_x", 0.25), ("gyro_sensitivity_y", 4.25), ("gyro_sensitivity_x", 1.6),
                           ("gyro_sensitivity_x", "1.5"), ("gyro_sensitivity_y", True), ("gyro_calibrate", 1), ("gyro_calibrate", None)):
            with self.subTest(key=key, value=value), self.assertRaises(core.LauncherError):
                core.validate_settings(core.DEFAULT_SETTINGS | {key: value})

    def test_old_control_keys_of_the_game_ini_are_replaced(self):
        old = "".join(f"{key}=old\n" for key in self.CONTROL_KEYS) + "gyro_extra=keep\n"
        (self.native / "Orbitals.ini").write_text(old)
        ini = self.launched_ini()
        self.assertEqual({key: ini[key] for key in self.CONTROL_KEYS & set(ini)}, {})
        self.assertEqual(ini["gyro_extra"], "keep")
        game = core.installation(self.native)
        self.profiles.update_active(settings={"button_layout": "Xbox", "gyro": "Always"})
        process, run = self.launch_stand_in(game)
        process.wait(timeout=10)
        text = (run / "Orbitals.ini").read_text()
        for key, value in (("button_layout", "xbox"), ("gyro", "always"), ("gyro_button", "touchpad")):
            self.assertEqual(text.count(f"\n{key}="), 1)
            self.assertIn(f"\n{key}={value}\n", text)
        self.assertNotIn("old", text)

    def test_os_process_error_keeps_active_saves(self):
        game = core.installation(self.native)
        original = subprocess.Popen

        def deny_game(command, **options):
            if isinstance(command, list) and command[0].endswith(core.EXE):
                raise PermissionError("blocked")
            return original(command, **options)

        with patch("launcher.core.subprocess.Popen", side_effect=deny_game):
            with self.assertRaises(PermissionError):
                core.launch(game, self.profiles)
        self.assertTrue(self.profiles.saves.is_dir())
        self.assertFalse((core.latest_run(self.profiles) / core.EXE).exists())


class FailureLogTest(unittest.TestCase):
    def test_the_reason_is_logged_on_one_line_without_local_folders(self):
        folder = Path(tempfile.gettempdir()) / "orbitals-private-name"
        with self.assertLogs(core.LOG, "ERROR") as logs:
            core.log_failure("shader_preparation_failed",
                             f"decoding global failed (exit 1):{chr(10)}cannot open {folder / 'cache'}", (folder,), phase="error")
        self.assertEqual(len(logs.records), 1)
        line = logs.records[0].getMessage()
        self.assertIn("phase=error reason=decoding global failed (exit 1): | cannot open <local folder>", line)
        self.assertNotIn("orbitals-private-name", line)


class ReportTest(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name).resolve()
        self.profiles = core.Profiles(self.root / "launcher")
        self.game_path = self.root / "game"
        self.data = build_fixture(self.game_path)
        self.game = core.installation(self.game_path)
        self.logs = self.profiles.root / "logs"
        self.logs.mkdir()

    def test_manifests_log_redaction_integrity_and_no_network(self):
        (self.game_path / "Orbitals.log").write_text(
            "SwitchRecomp - Orbitals (runtime 0.4.1, built Nov 20 2026)\n"
            f"failure at {self.root} and {Path.home()}\nToken: sample-secret\n"
            "client 8.8.8.8; email player@example.org; ghp_fakestring000999\n",
            encoding="utf-8")
        (self.logs / "launcher.log").write_text("started", encoding="utf-8")
        with patch("socket.socket", side_effect=AssertionError("unexpected network access")):
            report = reports.create_report({"title": "Écran noir"}, {
                "game_logs": True, "launcher_logs": True, "version": True, "settings": True,
            }, self.profiles, self.game)
            path = report.write(self.root)
        with ZipFile(path) as bundle:
            self.assertIsNone(bundle.testzip())
            manifest = json.loads(bundle.read("manifest.json"))
            self.assertIn("logs/crash.log", manifest["missing"])
            self.assertIn("logs/launcher.log", bundle.namelist())
            self.assertFalse(any(name.startswith("saves/") for name in bundle.namelist()))
            for row in manifest["files"]:
                content = bundle.read(row["path"])
                self.assertEqual(len(content), row["bytes"])
                self.assertEqual(hashlib.sha256(content).hexdigest(), row["sha256"])
            log = bundle.read("logs/Orbitals.log").decode()
            for sensitive in (str(self.root), str(Path.home()), "sample-secret", "8.8.8.8",
                              "player@example.org", "ghp_fakestring000999"):
                self.assertNotIn(sensitive, log)
        self.assertIn("0.4.1", report.issue)
        self.assertEqual(path.with_name("issue.md").read_text(encoding="utf-8"), report.issue)

    def test_saves_require_selection_and_reject_game_data(self):
        user = self.profiles.saves / "user"
        user.mkdir()
        (user / "AutoSave").write_bytes(b"GVAS valid fixture")
        (user / "game.dll").write_bytes(b"MZ\x00\x00 proprietary fixture")
        (user / "prod.keys").write_bytes(b"key")
        name = Path("user/AutoSave")
        self.assertEqual(reports.report_saves(self.profiles.saves), {name: 18})
        bypass = reports.create_report({}, {}, self.profiles, self.game, selected_saves=(name,))
        self.assertNotIn("saves/user/AutoSave", bypass.files)
        report = reports.create_report({}, {"saves": True}, self.profiles, self.game, selected_saves=(name,))
        self.assertEqual(report.files["saves/user/AutoSave"], (user / "AutoSave").read_bytes())
        with self.assertRaises(core.LauncherError):
            reports.create_report({}, {"saves": True}, self.profiles, self.game,
                                  selected_saves=(Path("user/game.dll"),))

    def test_missing_logs_empty_form_and_hardware(self):
        with patch("launcher.reports.gpu_info", return_value={}), patch(
                "launcher.reports.system_info", return_value={"os": "Fixture", "os_release": "0", "architecture": "x64"}):
            report = reports.create_report({}, {"hardware": True, "game_logs": True, "version": True},
                                           self.profiles)
        self.assertIn("To be filled in", report.issue)
        self.assertIn("Fixture", report.issue)
        self.assertIn("system/gpu_info.json", report.missing)
        self.assertIn("logs/Orbitals.log", report.missing)
        self.assertNotIn("logs/Orbitals.log", report.files)

    def test_log_size_and_total_size(self):
        (self.logs / "launcher.log").write_bytes(b"head\n" + b"x" * reports.LOG_LIMIT + b"\ntail")
        report = reports.create_report({}, {"launcher_logs": True}, self.profiles)
        data = report.files["logs/launcher.log"]
        self.assertTrue(data.startswith(b"head"))
        self.assertTrue(data.endswith(b"tail"))
        self.assertIn(b"middle omitted", data)
        self.assertLess(len(data), reports.LOG_LIMIT + 100)
        with patch("launcher.reports.REPORT_LIMIT", 500):
            with self.assertRaisesRegex(core.LauncherError, "24 MB"):
                reports.create_report({}, {"launcher_logs": True}, self.profiles)

    def test_long_game_logs_keep_vulkan_startup_fields_and_the_tail(self):
        run = self.root / "run"
        run.mkdir()
        graphics = (b"[   1.10] [vk] device: Fixture GPU\n"
                    b"[   1.10] [vk] subgroup size: default 32 lanes, range 32 to 32\n"
                    b"[   1.10] [vk] driver properties: radv (id 3), Mesa 26.0.0\n"
                    b"[   1.10] [vk] driver Fixture (id 4): shared memory accesses volatile\n"
                    b"[   1.10] [vk] shader workarounds: warp sync on, hull NoContraction off\n"
                    b"[   1.10] [vk] Vulkan startup options: NXRT_VK_SUBGROUP32=0, NXRT_VK_SHARED_VOLATILE=1\n"
                    b"[   1.10] [vk] shader corpus needs: subgroup ops (size 32)\n")
        for name in ("Orbitals.log", "console.log"):
            (run / name).write_bytes(b"first\n" + b"x" * 80_000 + b"\n" + graphics +
                                     b"y\n" * reports.LOG_LIMIT + b"last\n")
        report = reports.create_report({}, {"game_logs": True}, self.profiles, run=run)
        for name in ("Orbitals.log", "console.log"):
            exported = report.files["logs/" + name]
            self.assertTrue(exported.startswith(b"first\n"))
            self.assertTrue(exported.endswith(b"last\n"))
            self.assertIn(graphics, exported)
            self.assertLessEqual(len(exported), reports.LOG_LIMIT)
        self.assertIn("**Vulkan driver** · radv (id 3), Mesa 26.0.0", report.issue)
        self.assertIn("**Vulkan subgroups** · default 32 lanes", report.issue)
        self.assertIn("**Vulkan options** · NXRT_VK_SUBGROUP32=0, NXRT_VK_SHARED_VOLATILE=1", report.issue)


if __name__ == "__main__":
    unittest.main()

class OutputResolutionTest(unittest.TestCase):
    setUp = LocalStateTest.setUp
    launched_ini = LocalStateTest.launched_ini
    launch_stand_in = LocalStateTest.launch_stand_in

    def test_resolution_choices_replace_only_owned_ini(self):
        from launcher import graphics
        original = 'display_resolution=999\nunknown_future_setting=keep\n'
        (self.native / 'Orbitals.ini').write_text(original)
        for name, height in graphics.TV_RESOLUTIONS.items():
            with self.subTest(name=name):
                ini = self.launched_ini(tv_resolution=name)
                self.assertEqual(ini.get('display_resolution'), str(height) if height else None)
                self.assertEqual(ini['unknown_future_setting'], 'keep')
                self.assertEqual((self.native / 'Orbitals.ini').read_text(), original)
        for invalid in ('4K', 2160, None, '1080p'):
            with self.subTest(invalid=invalid), self.assertRaises(core.LauncherError):
                core.validate_settings(core.DEFAULT_SETTINGS | {'tv_resolution': invalid})
        self.profiles.update_active(settings={})
        self.assertEqual(self.profiles.settings['tv_resolution'], '1080p (console)')
