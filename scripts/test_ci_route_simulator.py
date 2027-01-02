"""tools/route-simulator/index.html is what its sources build, opens without the network, and its timing rules hold."""
import re
import shutil
import subprocess
import sys
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

TOOL = Path(__file__).resolve().parents[1] / "tools" / "route-simulator"


class RouteSimulatorTests(unittest.TestCase):
    def test_the_committed_page_is_the_built_one(self):
        run = subprocess.run([sys.executable, str(TOOL / "build.py"), "--check"], capture_output=True, text=True)
        self.assertEqual(0, run.returncode, run.stderr)

    def test_the_page_loads_nothing_from_outside(self):
        page = (TOOL / "index.html").read_text(encoding="utf-8")
        self.assertEqual([], re.findall(r"""(?:src|href)\s*=\s*["']?https?:|url\(\s*["']?https?:|@import|fetch\(""", page))

    @unittest.skipUnless(shutil.which("node"), "node is not on the PATH")
    def test_the_page_has_one_script_that_runs(self):
        # The parts are joined into one script: a name used in two of them leaves the whole page empty.
        scripts = re.findall(r"<script[^>]*>(.*?)</script>", (TOOL / "index.html").read_text(encoding="utf-8"), re.S)
        self.assertEqual(1, len(scripts))
        run = subprocess.run(["node", "--check", "-"], input=scripts[0], capture_output=True, text=True, encoding="utf-8")
        self.assertEqual(0, run.returncode, run.stderr[-300:])

    # Each check ends with exit code 1 and names what is wrong. A longer run of the last two: 300 routes instead of 60.
    @unittest.skipUnless(shutil.which("node"), "node is not on the PATH")
    def test_the_timing_rules_hold(self):
        for check in (
            ["examples.js"],
            ["larger.js"],
            ["ground.js"],
            ["flown-lanes.js"],
            ["game.js"],
            ["kinds.js"],
            ["push.js"],
            ["depot.js"],
            ["pairs.js", "--check", "7"],
            ["random-routes.js", "60", "stock", "1"],
            ["random-routes.js", "60", "opm", "1"],
            ["random-routes.js", "60", "x25", "1"],
            ["random-routes.js", "30", "jnsq", "1"],
        ):
            with self.subTest(check=" ".join(check)):
                run = subprocess.run(
                    ["node", str(TOOL / "check" / check[0]), *check[1:]], capture_output=True, text=True, timeout=120
                )
                self.assertEqual(0, run.returncode, run.stdout + run.stderr)
                self.assertIn("bad 0", run.stdout)

    # Every animation of the page, read off the page itself: about 80,000 pictures, so in parts side by side.
    @unittest.skipUnless(shutil.which("node"), "node is not on the PATH")
    def test_every_animation_shows_what_is_flown(self):
        checks = [["pictures.js", f"{n}/4"] for n in range(1, 5)] + [["two-stations.js", f"{n}/3"] for n in range(1, 4)]
        checks += [["pictures.js", "trips", "7/60"], ["pictures.js", "trips", "7/60", "opm"], ["pictures.js", "trips", "7/60", "jnsq"]]

        def look(check):
            return subprocess.run(["node", str(TOOL / "check" / check[0]), *check[1:]], capture_output=True, text=True, timeout=400)

        with ThreadPoolExecutor(4) as side:
            for check, run in zip(checks, side.map(look, checks)):
                with self.subTest(check=" ".join(check)):
                    self.assertEqual(0, run.returncode, run.stdout + run.stderr)
                    self.assertIn("bad 0", run.stdout)


if __name__ == "__main__":
    unittest.main()
