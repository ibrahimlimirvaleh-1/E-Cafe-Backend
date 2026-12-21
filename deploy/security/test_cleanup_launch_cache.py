"""Pure command-boundary tests; never invokes Docker."""
import importlib.util
from pathlib import Path
import unittest

SPEC = importlib.util.spec_from_file_location('cache_cleanup', Path(__file__).with_name('cleanup_launch_cache.py'))
cleanup = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(cleanup)


class CacheBoundaryTests(unittest.TestCase):
    def test_only_known_defaults_can_be_explicitly_adapted(self):
        for original in cleanup.DEFAULTS:
            candidate = cleanup.manual_command(original)
            self.assertIn('until=24h', candidate)
            self.assertIn('8GB', candidate)
            self.assertNotIn('--all', candidate)
            self.assertEqual(original, tuple('until=168h' if item == 'until=24h' else item for item in candidate))

    def test_other_deletion_scopes_or_relaxed_reserves_are_rejected(self):
        for candidate in (('system','prune'), ('image','prune'), ('volume','prune'), ('rm','anything'),
                          ('builder','prune','--all'), ('builder','prune','--force','--filter','until=24h'),
                          tuple('1GB' if item=='8GB' else item for item in next(iter(cleanup.DEFAULTS)))):
            with self.subTest(candidate=candidate), self.assertRaises(ValueError):
                cleanup.manual_command(candidate)


if __name__ == '__main__':
    unittest.main()
