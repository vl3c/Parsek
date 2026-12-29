"""Gate of `rover-two-flights-unmarked`, the host of FW-44.

The save is FW-43's own after its rewind with one line taken out, the mark that says the first
recording's end spawn belongs to the second one. If a harvest or a repair puts the mark back, the
lane still flies green and proves nothing.

Stdlib only; ASCII only; no em dashes.
"""
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NAME = "rover-two-flights-unmarked"
SFS = os.path.join(HARNESS_ROOT, "fixtures", "saves", NAME, "persistent.sfs")
LANE = os.path.join(HARNESS_ROOT, "scenarios", "FW-44-landed-ship-stands-with-no-mark.toml")
FIRST = "019042c3b8f347fd8c030a274e3372f3"
LATER = "c0438749-c126-40aa-be93-f0c49b842508"


class RoverTwoFlightsUnmarkedTests(unittest.TestCase):
    def setUp(self):
        with open(SFS, encoding="utf-8") as f:
            text = f.read()
        self.text = text
        parts = re.split(r"\n\t+RECORDING\n", text)[1:]
        self.rows = {re.search(r"recordingId = (\S+)", p).group(1): p for p in parts}

    @staticmethod
    def _value(row, key):
        found = re.search(r"^\t+%s = (.*)$" % key, row, re.M)
        return found.group(1).strip() if found else None

    def test_the_link_is_there_and_the_mark_is_not(self):
        self.assertEqual({FIRST, LATER}, set(self.rows))
        self.assertNotIn("terminalSpawnSupersededBy", self.text)
        link = self._value(self.rows[FIRST], "childBranchPointId")
        self.assertTrue(link)
        self.assertEqual(link, self._value(self.rows[LATER], "parentBranchPointId"))
        for key in ("vesselPersistentId", "recordedVesselGuid"):
            self.assertEqual(self._value(self.rows[FIRST], key), self._value(self.rows[LATER], key))

    def test_the_first_flight_lands_and_a_pause_follows(self):
        self.assertEqual("1", self._value(self.rows[FIRST], "terminalState"))
        pause = (float(self._value(self.rows[LATER], "explicitStartUT"))
                 - float(self._value(self.rows[FIRST], "explicitEndUT")))
        self.assertGreater(pause, 200.0)

    def test_the_lane_flies_this_save_and_names_its_recordings(self):
        with open(LANE, "rb") as f:
            spec = tomllib.load(f)
        self.assertEqual("fixtures/saves/" + NAME, spec["fixture"]["saveTemplate"])
        required = "\n".join(spec["expectations"]["logContracts"]["required"])
        self.assertIn(FIRST, required)
        self.assertIn(LATER, required)
        tree = self._value(self.rows[FIRST], "treeId")
        self.assertIn(tree, [s.get("args", {}).get("tree") for s in spec["driver"]["steps"]])


if __name__ == "__main__":
    unittest.main()
