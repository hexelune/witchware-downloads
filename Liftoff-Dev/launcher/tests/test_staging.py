# Orbitals PC Recomp, based on SwitchRecomp by MZ Labs. AGPL-3.0 with NOTICE.txt terms.
"""Files built in a staging folder must keep the permissions of the folder they end up in."""

import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import module_build
from launcher import core


def access_list(path):
    output = subprocess.run(["icacls", str(path)], capture_output=True, check=True).stdout
    lines = output.replace(str(path).encode("mbcs"), b"").split(b"\r\n\r\n")[0]
    return sorted(line.strip() for line in lines.splitlines() if line.strip())


class StagingTest(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name) / "game"
        self.root.mkdir()

    def test_the_folder_is_removed_with_its_read_only_files(self):
        with module_build.staging_directory(self.root, ".link-") as work:
            file = Path(work) / "locked"
            file.write_bytes(b"x")
            file.chmod(0o400)
        self.assertEqual(list(self.root.iterdir()), [])

    @unittest.skipUnless(os.name == "nt", "Windows access lists")
    def test_a_moved_file_has_the_access_list_of_an_ordinary_one(self):
        (self.root / "ordinary").write_bytes(b"x")
        with module_build.staging_directory(self.root, ".recompile-") as work:
            (Path(work) / "built").write_bytes(b"x")
            (Path(work) / "built").replace(self.root / "built")
        self.assertEqual(access_list(self.root / "built"), access_list(self.root / "ordinary"))

    def test_a_denied_file_is_not_reported_as_missing(self):
        stat = Path.stat

        def denied(path, **kwargs):
            if path.name == core.EXE:
                raise PermissionError(13, "denied")
            return stat(path, **kwargs)

        with mock.patch.object(Path, "stat", denied), self.assertRaisesRegex(core.LauncherError, "denies access.*\\n.*icacls"):
            core.installation_root(self.root)


if __name__ == "__main__":
    unittest.main()
