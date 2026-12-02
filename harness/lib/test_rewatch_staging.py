"""Mission Rewatch staging (docs/dev/design-mission-rewatch.md 6.4): a fresh save never
inherits another lane's return point. Drives run.clear_rewatch_return_points over a temp
instance."""

import os
import shutil
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(HERE))

import hlib  # noqa: E402
import run  # noqa: E402


class _MemLogger:
    def __init__(self):
        self.lines = []

    def info(self, step, msg):
        self.lines.append(("info", step, msg))

    def warn(self, step, msg):
        self.lines.append(("warn", step, msg))

    def verbose(self, step, msg):
        self.lines.append(("verbose", step, msg))

    def error(self, step, msg):
        self.lines.append(("error", step, msg))


class ClearRewatchReturnPointsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-rewatch-stage-")
        self.addCleanup(shutil.rmtree, self.tmp, True)

    def test_nothing_to_clear_logs_verbose(self):
        log = _MemLogger()
        self.assertEqual(0, run.clear_rewatch_return_points(self.tmp, log))
        self.assertEqual("verbose", log.lines[-1][0])

    def test_every_return_point_is_removed(self):
        root = os.path.join(self.tmp, *hlib.REWATCH_RETURN_POINT_SEGMENTS)
        os.makedirs(os.path.join(root, "lane-a", "copy"))
        with open(os.path.join(root, "lane-a", "rewatch-marker.cfg"), "w") as fh:
            fh.write("REWATCH_MARKER { phase = Ready }")
        with open(os.path.join(root, "stray.txt"), "w") as fh:
            fh.write("x")
        log = _MemLogger()
        self.assertEqual(2, run.clear_rewatch_return_points(self.tmp, log))
        self.assertEqual([], os.listdir(root))
        self.assertTrue(any(l[0] == "info" and "rewatch return points cleared: 2" in l[2] for l in log.lines))

    def test_the_path_is_the_instance_plugin_data(self):
        self.assertEqual(("GameData", "Parsek", "PluginData", "Rewatch"), hlib.REWATCH_RETURN_POINT_SEGMENTS)


if __name__ == "__main__":
    unittest.main()
