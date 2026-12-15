"""x86-64-v3 game code: chosen only where the processor and the OS have it, checked again before launching."""
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from launcher import code_update, cpu_level, core

V3 = "flags\t\t: fpu sse sse2 ssse3 sse4_1 sse4_2 popcnt avx avx2 bmi1 bmi2 fma f16c movbe abm osxsave xsave\n"


class CpuLevelTest(unittest.TestCase):
    def cpuinfo(self, text):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        path = Path(tmp.name) / "cpuinfo"
        path.write_text(text, encoding="ascii")
        return path

    def test_linux_flags(self):
        self.assertTrue(cpu_level.linux_supports(self.cpuinfo("processor\t: 0\n" + V3)))
        self.assertFalse(cpu_level.linux_supports(self.cpuinfo(V3.replace(" avx2", ""))))
        self.assertFalse(cpu_level.linux_supports(self.cpuinfo(V3.replace(" osxsave", ""))))   # the OS does not save the AVX state
        self.assertFalse(cpu_level.linux_supports(Path(self.cpuinfo("")).with_name("missing")))

    def test_module_flags_come_from_the_manifest(self):
        tuned = {"inputs": {"options": {"compile": ["-O2", "-march=x86-64-v3"]}}}
        self.assertEqual(cpu_level.module_flags(tuned), [cpu_level.LEVEL_FLAG])
        self.assertEqual(cpu_level.module_flags({"inputs": {"options": {"compile": ["-O2"]}}}), [])
        self.assertEqual(cpu_level.module_flags(None), [])
        with mock.patch.object(cpu_level, "supports_v3", return_value=False):
            self.assertFalse(cpu_level.module_runs_here(tuned))
            self.assertTrue(cpu_level.module_runs_here({"inputs": {"options": {"compile": ["-O2"]}}}))

    def test_a_tuned_module_is_refused_on_a_processor_without_avx2(self):
        tuned = {"schema": 1, "inputs": {"options": {"compile": ["-march=x86-64-v3"]}}}
        game = mock.Mock(root=Path("nowhere"), exe=Path("nowhere/Orbitals.exe"))
        with mock.patch.object(code_update.build, "read_manifest", return_value=tuned), \
                mock.patch.object(code_update.build, "marker_value", return_value="c"), \
                mock.patch.object(cpu_level, "supports_v3", return_value=False):
            with self.assertRaisesRegex(core.LauncherError, "AVX2"):
                code_update.assert_launchable(game)

    def test_setup_gets_the_flags_only_when_asked(self):
        seen = []

        def fake(command, **kw):
            seen.append(kw["env"].get("SWR_CFLAGS"))
            raise OSError("stop")
        with tempfile.TemporaryDirectory() as tmp, mock.patch.object(core.subprocess, "Popen", side_effect=fake), \
                mock.patch.object(core, "source_lacks", return_value=()), mock.patch.object(core, "check_game_version"), \
                mock.patch.dict(core.os.environ, {"SWR_CFLAGS": "-O0"}):
            for flags in ((), [cpu_level.LEVEL_FLAG]):
                with self.assertRaises(OSError):
                    core.install_from_files(tmp, Path(tmp) / "games", command=["x"], cflags=flags)
        self.assertEqual(seen, [None, cpu_level.LEVEL_FLAG])


if __name__ == "__main__":
    unittest.main()


class StopRecompilationTest(unittest.TestCase):
    def test_stop_ends_the_setup_tree(self):
        import sys
        from launcher.tasks import Stopped, Task
        task = Task()
        command = [sys.executable, "-c", "import time; print('[4/5] Recompiling', flush=True); time.sleep(60); print('late')"]
        with tempfile.TemporaryDirectory() as tmp, mock.patch.object(core, "source_lacks", return_value=()), \
                mock.patch.object(core, "check_game_version"):
            with self.assertRaises(Stopped):
                core.install_from_files(tmp, Path(tmp) / "games", lambda step, total, text: task.stop(), command=command, task=task)
            log = core.setup_log(Path(tmp) / "games").read_text(encoding="utf-8")
        self.assertIn("Recompiling", log)
        self.assertNotIn("late", log)


class RecompileReasonTest(unittest.TestCase):
    def test_a_contract_change_says_why(self):
        game = mock.Mock(root=Path("nowhere"))
        with mock.patch.object(code_update.build, "read_manifest", return_value={"inputs": {"contract": "old"}}):
            self.assertEqual(code_update.recompile_reason(game), code_update.CONTRACT_CHANGE)
        same = {"inputs": {"contract": code_update.build.runtime_contract(), "options": {"recipe": "an older recipe"}}}
        with mock.patch.object(code_update.build, "read_manifest", return_value=same):
            self.assertEqual(code_update.recompile_reason(game), code_update.CONTRACT_CHANGE)
        with mock.patch.object(code_update.build, "read_manifest", return_value=None):
            self.assertIn("compatible game code", code_update.recompile_reason(game))
        self.assertIn("Saves, settings and shader caches are kept", code_update.KEPT)
