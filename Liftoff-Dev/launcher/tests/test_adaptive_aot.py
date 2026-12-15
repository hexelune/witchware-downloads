"""Adaptive AOT: the interpreter entries a session records go back to the installation, checked and tied to the game build."""
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

from launcher import core
from launcher.tests.test_launcher import build_fixture


class AdaptiveAotTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        build_fixture(self.root / "game")
        self.game = core.installation(self.root / "game")
        self.profiles = core.Profiles(self.root / "launcher")
        import switchrecomp   # the fixture is the supported build: keep the kit's real list out of these tests
        (self.root / "no-kit-hints").mkdir()
        old, switchrecomp.BUNDLED_HINTS = switchrecomp.BUNDLED_HINTS, str(self.root / "no-kit-hints")
        self.addCleanup(setattr, switchrecomp, "BUNDLED_HINTS", old)

    def session(self):
        run = core.session_directory(self.game, self.profiles)
        self.addCleanup(core.prune_run_payload, run)
        return run

    def test_a_session_records_and_the_installation_keeps_its_entries(self):
        run = self.session()
        self.assertEqual((run / core.SESSION_ORIGIN).read_text(encoding="utf-8").splitlines(),
                         [str(self.game.root), self.game.ids["main"]])
        self.assertFalse((run / core.HINTS).exists())
        (run / core.HINTS).write_text("8021f60\n8026500\nnot hex\n8026501\n7000000\n8026500\n", encoding="ascii")
        self.assertEqual(core.merge_session_hints(run), 2)   # misaligned, outside the code and repeated entries are dropped
        self.assertEqual(core.recorded_hints(self.game), {0x8021f60, 0x8026500})
        self.assertEqual((self.game.root / core.HINTS_BUILD).read_text(encoding="ascii").strip(), self.game.ids["main"])
        nxt = self.session()   # the next session starts from them
        self.assertEqual(core.read_hint_file(nxt / core.HINTS), {0x8021f60, 0x8026500})
        (nxt / core.HINTS).write_text("8021f60\n8026500\n9000000\n", encoding="ascii")
        self.assertEqual(core.merge_session_hints(nxt), 1)
        self.assertEqual(len(core.recorded_hints(self.game)), 3)

    def test_entries_of_another_game_build_are_not_kept(self):
        run = self.session()
        (run / core.HINTS).write_text("8021f60\n", encoding="ascii")
        (run / core.SESSION_ORIGIN).write_text(f"{self.game.root}\n{'ab' * 32}\n", encoding="utf-8")
        self.assertEqual(core.merge_session_hints(run), 0)
        self.assertEqual(core.recorded_hints(self.game), set())
        (self.game.root / core.HINTS).write_text("8021f60\n", encoding="ascii")
        (self.game.root / core.HINTS_BUILD).write_text("cd" * 32, encoding="ascii")
        self.assertEqual(core.recorded_hints(self.game), set())   # a list from another build is ignored

    def test_the_status_counts_what_a_recompilation_would_add(self):
        manifest = self.game.root / "Orbitals_code.build.json"
        from module_build import digest
        inputs = {"hints": [0x8021f60]}
        manifest.write_text(json.dumps({"schema": 1, "inputs": inputs, "fingerprint": digest(inputs)}), encoding="utf-8")
        self.addCleanup(manifest.unlink, True)
        from module_build import manifest_path
        if manifest_path(self.game.root / core.MODULE) != manifest:
            self.skipTest("the manifest lives elsewhere")
        (self.game.root / core.HINTS).write_text("8021f60\n8026500\n", encoding="ascii")
        (self.game.root / core.HINTS_BUILD).write_text(self.game.ids["main"], encoding="ascii")
        status = core.optimization_status(self.game)
        self.assertEqual((status["compiled"], status["recorded"], status["new"]), (1, 2, 1))
        self.assertIsNone(status["discovered_missing"])
        self.assertTrue(status["available"])
        (self.game.root / core.DISCOVERED).write_text("# key\n8021f60\n", encoding="ascii")
        (self.game.root / core.HINTS).write_text("8021f60\n", encoding="ascii")
        status = core.optimization_status(self.game)
        self.assertEqual((status["new"], status["discovered_missing"], status["available"]), (0, 0, False))

    def test_the_kits_own_list_counts_and_is_tied_to_the_build(self):
        import switchrecomp
        manifest = self.game.root / "Orbitals_code.build.json"
        from module_build import digest, manifest_path
        inputs = {"hints": [0x8021f60]}
        manifest.write_text(json.dumps({"schema": 1, "inputs": inputs, "fingerprint": digest(inputs)}), encoding="utf-8")
        self.addCleanup(manifest.unlink, True)
        if manifest_path(self.game.root / core.MODULE) != manifest:
            self.skipTest("the manifest lives elsewhere")
        (self.game.root / core.DISCOVERED).write_text("# key\n8021f60\n", encoding="ascii")
        kit = self.root / "kit-hints"
        kit.mkdir()
        old, switchrecomp.BUNDLED_HINTS = switchrecomp.BUNDLED_HINTS, str(kit)
        self.addCleanup(setattr, switchrecomp, "BUNDLED_HINTS", old)
        self.assertEqual(core.kit_hints(self.game), set())
        self.assertFalse(core.optimization_status(self.game)["available"])
        (kit / ("main-%s.hints" % self.game.ids["main"][:32])).write_text("# numbers only\n8021f60\n8030000\n7000000\n", encoding="ascii")
        (kit / ("main-%s.hints" % ("ab" * 16))).write_text("9000000\n", encoding="ascii")   # another build's list is not read
        self.assertEqual(core.kit_hints(self.game), {0x8021f60, 0x8030000})
        status = core.optimization_status(self.game)
        self.assertEqual((status["recorded"], status["new"], status["available"]), (2, 1, True))

    def test_a_build_reads_the_kits_list_for_its_main_module_only(self):
        import switchrecomp
        kit = self.root / "kit-build"
        kit.mkdir()
        (kit / ("main-%s.hints" % ("0f" * 16))).write_text("8030000\n", encoding="ascii")
        old, switchrecomp.BUNDLED_HINTS = switchrecomp.BUNDLED_HINTS, str(kit)
        self.addCleanup(setattr, switchrecomp, "BUNDLED_HINTS", old)
        main = SimpleNamespace(name="main", build_id=bytes.fromhex("0f" * 16))
        self.assertEqual(switchrecomp.bundled_hints([main]), [0x8030000])
        self.assertEqual(switchrecomp.bundled_hints([SimpleNamespace(name="rtld", build_id=bytes.fromhex("0f" * 16))]), [])


if __name__ == "__main__":
    unittest.main()
