"""tools/route-simulator/index.html is what its sources build, and opens without the network."""
import re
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


if __name__ == "__main__":
    unittest.main()
