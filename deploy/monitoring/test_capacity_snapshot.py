import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("capacity", Path(__file__).with_name("capacity_snapshot.py"))
capacity = importlib.util.module_from_spec(spec)
spec.loader.exec_module(capacity)


class CapacitySnapshotTests(unittest.TestCase):
    def test_missing_proc_and_cgroup_are_unknown_not_invented_unlimited(self):
        """Catismayan Linux metriklerinden canli server tutumu uydurulmur."""
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            result = capacity.snapshot(root, root, root)
            self.assertEqual({}, result["host_memory_bytes"])
            self.assertFalse(result["cgroup_v2"]["available"])
            self.assertIsNone(result["cgroup_v2"]["memory_max"])

    def test_synthetic_cgroup_and_memory_are_parsed_without_process_or_secret_data(self):
        """Yalniz sintetik resurs saylari oxunur; proses/environment sirleri toplamirilir."""
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            for name, text in {"meminfo": "MemTotal: 2048 kB\nMemAvailable: 1024 kB\nSecret: hidden\n",
                               "cgroup.controllers": "cpu memory", "memory.current": "1024", "memory.max": "max",
                               "cpu.max": "150000 100000", "pids.current": "7", "pids.max": "128"}.items():
                (root / name).write_text(text)
            result = capacity.snapshot(root, root, root)
            self.assertEqual(2097152, result["host_memory_bytes"]["MemTotal"])
            self.assertEqual(1.5, result["cgroup_v2"]["cpu_quota_cores"])
            self.assertIsNone(result["cgroup_v2"]["memory_max"])
            self.assertEqual(7, result["cgroup_v2"]["pids_current"])
            self.assertNotIn("hidden", str(result))


if __name__ == "__main__":
    unittest.main()
