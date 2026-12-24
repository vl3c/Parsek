"""tools/route-simulator/index.html is what its sources build, opens without the network, and its timing rules hold."""
import re
import shutil
import subprocess
import sys
import unittest
from pathlib import Path

TOOL = Path(__file__).resolve().parents[1] / "tools" / "route-simulator"


class RouteSimulatorTests(unittest.TestCase):
    def test_the_committed_page_is_the_built_one(self):
        run = subprocess.run([sys.executable, str(TOOL / "build.py"), "--check"], capture_output=True, text=True)
        self.assertEqual(0, run.returncode, run.stderr)

    def test_the_page_loads_nothing_from_outside(self):
        page = (TOOL / "index.html").read_text(encoding="utf-8")
        self.assertEqual([], re.findall(r"""(?:src|href)\s*=\s*["']?https?:|url\(\s*["']?https?:|@import|fetch\(""", page))

    # Each check ends with exit code 1 and names what is wrong. A longer run of the last two: 300 routes instead of 60.
    @unittest.skipUnless(shutil.which("node"), "node is not on the PATH")
    def test_the_timing_rules_hold(self):
        for check in (
            ["examples.js"],
            ["ground.js"],
            ["flown-lanes.js"],
            ["pairs.js", "--check", "7"],
            ["random-routes.js", "60", "stock", "1"],
            ["random-routes.js", "60", "opm", "1"],
        ):
            with self.subTest(check=" ".join(check)):
                run = subprocess.run(
                    ["node", str(TOOL / "check" / check[0]), *check[1:]], capture_output=True, text=True, timeout=120
                )
                self.assertEqual(0, run.returncode, run.stdout + run.stderr)
                self.assertIn("bad 0", run.stdout)


if __name__ == "__main__":
    unittest.main()
