"""Drift gate for the `career-earned-ksc-jeb-home` fixture (RW-29's host): `career-earned-ksc`
plus the one `KerbalRecovered` row that frees Jebediah Kerman, written by
`harness/tools/build_career_earned_ksc_jeb_home.py`.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_career_earned_ksc_jeb_home.py")
GAME_ACTION_CS = os.path.join(os.path.dirname(HARNESS_ROOT), "Source", "Parsek", "GameActions",
                              "GameAction.cs")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_career_earned_ksc_jeb_home", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class CareerEarnedKscJebHomeFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()
        cls.files = cls.b.expected_files()

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], self.b.check())

    def test_the_row_closes_jebs_open_hold(self):
        text = self.files[self.b.LEDGER].decode("utf-8").replace("\r\n", "\n")
        rows = [dict(re.findall(r"^\t(\w+) = (.*)$", block, re.M))
                for block in re.findall(r"GAME_ACTION\n\{\n(.*?)\n\}", text, re.S)]
        holds = [r for r in rows if r["type"] == "11" and r["endState"] == "0"]
        closes = [r for r in rows if r["type"] == "34"]
        self.assertEqual(1, len(holds))
        self.assertEqual(1, len(closes))
        for key in ("recordingId", "kerbalName", "kerbalRole"):
            self.assertEqual(holds[0][key], closes[0][key], key)
        self.assertGreater(float(closes[0]["ut"]), float(holds[0]["endUT"]))
        self.assertEqual(len(rows), len({r["actionId"] for r in rows}))

    def test_the_row_type_is_the_mods(self):
        with open(GAME_ACTION_CS, encoding="utf-8") as fh:
            self.assertIn("KerbalRecovered = 34,", fh.read())


if __name__ == "__main__":
    unittest.main()
