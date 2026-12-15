"""Clang (zig cc) as the optional game-code compiler: the driver, the setup switch and a module's compiler kept on recompilation."""
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
import switchrecomp  # noqa: E402
from launcher import code_update, core  # noqa: E402


class ClangTest(unittest.TestCase):
    def test_zig_runs_as_cc_for_the_host(self):
        self.assertEqual(switchrecomp.cc_cmd(["C:/t/zig.exe", "-O2", "-c", "a.c"])[:4], ["C:/t/zig.exe", "cc", "-target", switchrecomp.ZIG_TARGET])
        self.assertEqual(switchrecomp.cc_cmd(["gcc", "-O2"]), ["gcc", "-O2"])
        env = switchrecomp.cc_env("C:/t/zig.exe")
        self.assertIn("ZIG_GLOBAL_CACHE_DIR", env)
        self.assertNotIn("ZIG_GLOBAL_CACHE_DIR", switchrecomp.cc_env("C:/t/x86_64-w64-mingw32-gcc.exe"))

    def test_the_processor_level_is_spelled_as_zig_wants_it(self):
        command = switchrecomp.cc_cmd(["zig", "-O2", "-march=x86-64-v3", "-march=native", "-c", "a.c"])
        self.assertIn("-march=x86_64_v3", command)
        self.assertIn("-march=native", command)
        self.assertNotIn("-march=x86-64-v3", command)
        self.assertEqual(switchrecomp.cc_cmd(["gcc", "-march=x86-64-v3"]), ["gcc", "-march=x86-64-v3"])

    def test_a_clang_module_is_recognized(self):
        clang = {"inputs": {"compiler": {"driver": "zig-cc", "version": "clang version 20"}}}
        gcc = {"inputs": {"compiler": {"version": "gcc 16"}}}
        self.assertTrue(code_update.module_clang(clang))   # Windows and Linux: the driver is what counts
        self.assertFalse(code_update.module_clang(gcc))
        self.assertFalse(code_update.module_clang(None))

    @unittest.skipUnless(core.WINDOWS, "the Windows setup script")
    def test_setup_gets_the_switch_only_when_asked(self):
        seen = []

        def fake(command, **kw):
            seen.append("-Clang" in command)
            raise OSError("stop")
        with tempfile.TemporaryDirectory() as tmp, mock.patch.object(core.subprocess, "Popen", side_effect=fake), \
                mock.patch.object(core, "source_lacks", return_value=()), mock.patch.object(core, "check_game_version"), \
                mock.patch.object(core, "install_jobs", return_value=4):
            for clang in (False, True):
                with self.assertRaises(OSError):
                    core.install_from_files(tmp, Path(tmp) / "games", clang=clang)
        self.assertEqual(seen, [False, True])

    def test_linux_setup_provisions_shader_tools_and_uses_zig_when_needed(self):
        command = ["bash", "build-orbitals-linux.sh", "data", "games", "4"]
        ready = {"cxx": "/local/zig/zig"}
        with (tempfile.TemporaryDirectory() as tmp, mock.patch.object(core, "WINDOWS", False),
              mock.patch.object(core.sys, "platform", "linux"),
              mock.patch.object(core, "linux_install_command", return_value=command),
              mock.patch.object(core, "linux_dependencies", return_value=ready) as deps,
              mock.patch.object(core.os, "access", return_value=False),
              mock.patch.object(core, "source_lacks", return_value=()), mock.patch.object(core, "check_game_version"),
              mock.patch.object(core.subprocess, "Popen", side_effect=OSError("stop")) as spawn):
            local = Path(tmp) / "player data"
            for clang, gcc in ((False, None), (False, "/usr/bin/gcc"), (True, "/usr/bin/gcc")):
                with (self.subTest(clang=clang, gcc=gcc), self.assertRaises(OSError),
                      mock.patch.object(core.shutil, "which", return_value=gcc)):
                    core.install_from_files(tmp, Path(tmp) / "games", clang=clang, local=local)
                using_zig = clang or not gcc
                self.assertEqual(deps.call_args.args[:2], (local, ["dotnet", "spirv"] + (["zig"] if using_zig else [])))
                self.assertEqual(spawn.call_args.kwargs["env"].get("ORBITALS_CLANG"), "1" if using_zig else None)
                self.assertEqual(spawn.call_args.kwargs["env"].get("ORBITALS_ZIG"), ready["cxx"] if using_zig else None)


if __name__ == "__main__":
    unittest.main()
