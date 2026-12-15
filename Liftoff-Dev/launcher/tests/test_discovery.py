"""switchrecomp.discover_entries: function starts the analysis did not reach, from the executable's own marks."""
import struct
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
import switchrecomp  # noqa: E402

PACIASP, BTI_C, NOP, RET, ADD = 0xd503233f, 0xd503245f, 0xd503201f, 0xd65f03c0, 0x91000400


def module(words, base=0x8000000):
    image = struct.pack("<%dI" % len(words), *words)
    return SimpleNamespace(name="main", base=base, text=(0, len(image)), image=image, build_id=b"\x12" * 32)


def program(*spans):
    return SimpleNamespace(funcs={s: SimpleNamespace(start=s, addrs=list(range(s, e + 1, 4))) for s, e in spans})


class DiscoveryTest(unittest.TestCase):
    def test_marks_and_starts_after_known_code(self):
        words = [ADD, RET,                 # 0x00 known function
                 NOP, 0,                   # padding
                 ADD, ADD, RET,            # 0x10 start of uncovered code after a known end and padding
                 PACIASP, ADD, RET,        # 0x1c a signed function start inside uncovered code
                 BTI_C, RET,               # 0x28 a branch target
                 ADD, RET]                 # 0x30 known function
        b = 0x8000000
        found = switchrecomp.discover_entries(program((b, b + 4), (b + 0x30, b + 0x34)), [module(words)])
        self.assertEqual(found, [b + 0x10, b + 0x1c, b + 0x28])

    def test_marks_inside_known_functions_are_not_new(self):
        words = [PACIASP, ADD, BTI_C, RET]
        self.assertEqual(switchrecomp.discover_entries(program((0x8000000, 0x800000c)), [module(words)]), [])

    def test_the_cache_belongs_to_one_executable(self):
        mods = [module([RET])]
        with tempfile.TemporaryDirectory() as tmp:
            path = str(Path(tmp) / "Orbitals.discovered")
            key = switchrecomp.discovery_key(mods)
            switchrecomp.write_discovered(path, key, [0x8000010, 0x8000020])
            self.assertEqual(switchrecomp.read_discovered(path, key), [0x8000010, 0x8000020])
            other = [module([RET])]
            other[0].build_id = b"\x34" * 32
            self.assertIsNone(switchrecomp.read_discovered(path, switchrecomp.discovery_key(other)))


if __name__ == "__main__":
    unittest.main()
