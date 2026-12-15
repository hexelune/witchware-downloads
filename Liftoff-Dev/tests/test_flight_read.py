"""Check old and new Vulkan flight rows without requiring guest data."""
import importlib.util
import unittest
from pathlib import Path

script = Path(__file__).resolve().parents[1] / "tools" / "claude_laptop" / "flight_read.py"
spec = importlib.util.spec_from_file_location("flight_read", script)
flight_read = importlib.util.module_from_spec(spec)
spec.loader.exec_module(flight_read)


def row(flags, cpu_count=0, slot=1, primitive=0):
    values = [1, 2, 3, flags, 0, 1, cpu_count, 0, slot, 0,
              10, 20, 30, 40, 50, primitive, 60, 70, 80, 90, 100, 110]
    return flight_read.ROW.unpack(flight_read.ROW.pack(*values))


class FlightArgumentsTests(unittest.TestCase):
    def test_compares_cpu_cut_with_captured_gpu_count(self):
        result = flight_read.describe(row(4 | 8 | 128 | 32768, cpu_count=0))
        self.assertIn("draw_index 1 cpu_count 0", result)
        self.assertIn("gpu_count 110", result)
        self.assertNotIn("gpu_args", result)

    def test_unreadable_count_and_args_do_not_invent_values(self):
        result = flight_read.describe(row(4 | 8 | 512 | 16384))
        self.assertIn("cpu_count unreadable", result)
        self.assertIn("gpu_args [60, 70, 80, 90]", result)
        self.assertNotIn("gpu_count", result)
        self.assertNotIn("gpu", flight_read.describe(row(4 | 8 | 128, slot=0)))

    def test_reads_primitive_and_legacy_format(self):
        self.assertEqual(flight_read.ROW.size, 96)
        self.assertIn("primitive 6", flight_read.describe(row(1024, slot=0, primitive=6)))
        self.assertIn("gpu [60, 70, 80, 90, 100, 110] (legacy)", flight_read.describe(row(4)))
