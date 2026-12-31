"""Gate of `dkn-dock-rewound`, the host of WSH-7.

The save is WSH-5's own after its rewind with the station's end orbit dated a physics tick back, so
its last sample is newer than it, and the first 0.04 s of its flight stored as an orbit. Without
either one the map no longer takes the orbit from the last samples and the lane does not reach its
subject (run 2026-12-31_0006 had only the first).

Stdlib only; ASCII only; no em dashes.
"""
import math
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NAME = "dkn-dock-rewound"
SFS = os.path.join(HARNESS_ROOT, "fixtures", "saves", NAME, "persistent.sfs")
LANE = os.path.join(HARNESS_ROOT, "scenarios",
                    "WSH-7-station-whose-last-sample-is-newer-than-its-end-orbit.toml")
STATION = "b8f3ad341e6b4215883cdc4fdaa356ae"
TUG = "bf47eb6bccaf4b4487c39a0c5c330c3b"
JOINED = "e3fd53782ce249c7ae2239ffd3425780"
# The end orbit as WSH-5 recorded it, and Kerbin's gravity.
FLOWN_EPOCH, FLOWN_ANOMALY, MU = 371.97153320302965, 1.8292403054223116, 3.5316e12


class DknDockRewoundTests(unittest.TestCase):
    def setUp(self):
        with open(SFS, encoding="utf-8") as f:
            self.text = f.read()
        parts = re.split(r"\n\t+RECORDING\n", self.text)[1:]
        self.rows = {re.search(r"recordingId = (\S+)", p).group(1): p for p in parts}

    @staticmethod
    def _value(row, key):
        found = re.search(r"^\t+%s = (.*)$" % key, row, re.M)
        return found.group(1).strip() if found else None

    def _number(self, row, key):
        return float(self._value(self.rows[row], key))

    def test_the_stations_last_sample_is_one_tick_newer_than_its_end_orbit(self):
        self.assertEqual({STATION, TUG, JOINED}, set(self.rows))
        self.assertEqual("0", self._value(self.rows[STATION], "terminalState"))
        self.assertAlmostEqual(FLOWN_EPOCH, self._number(STATION, "explicitEndUT"), 9)
        self.assertAlmostEqual(0.02, FLOWN_EPOCH - self._number(STATION, "tOrbEpoch"), 9)
        # The same orbit, dated earlier.
        rate = math.sqrt(MU / self._number(STATION, "tOrbSma") ** 3)
        self.assertAlmostEqual(FLOWN_ANOMALY - 0.02 * rate, self._number(STATION, "tOrbMna"), 12)
        # The joined ship ends the usual way.
        self.assertGreater(self._number(JOINED, "tOrbEpoch"), self._number(JOINED, "explicitEndUT"))

    def test_the_stations_flight_begins_with_an_orbit_segment(self):
        mirror = os.path.join(os.path.dirname(SFS), "Parsek", "Recordings", STATION + ".prec.txt")
        with open(mirror, encoding="utf-8") as f:
            text = f.read()
        self.assertEqual(1, text.count("ORBIT_SEGMENT"))
        first = text[:text.index("TRACK_SECTION", text.index("TRACK_SECTION") + 1)]
        self.assertIn("ORBIT_SEGMENT", first)
        self.assertNotIn("POINT", first)
        self.assertIn("isPredicted = False", first)
        start, end = (float(re.search(r"\t\t%s = (\S+)" % k, first).group(1)) for k in ("startUT", "endUT"))
        self.assertAlmostEqual(0.04, end - start, 9)
        # The orbit is the stored end orbit, and the samples go on after it.
        for key, stored in (("sma", "tOrbSma"), ("ecc", "tOrbEcc"), ("epoch", "tOrbEpoch")):
            self.assertEqual(self._number(STATION, stored),
                             float(re.search(r"\t\t%s = (\S+)" % key, first).group(1)))
        self.assertGreater(self._number(STATION, "explicitEndUT"), end + 5.0)

    def test_the_docking_comes_before_the_joined_ships_first_sample(self):
        dock = float(re.search(r"BRANCH_POINT\n\t+\{\n\t+id = \S+\n\t+ut = (\S+)", self.text).group(1))
        mirror = os.path.join(os.path.dirname(SFS), "Parsek", "Recordings", JOINED + ".prec.txt")
        with open(mirror, encoding="utf-8") as f:
            first = min(float(v) for v in re.findall(r"^\s+ut = (\S+)", f.read(), re.M))
        self.assertGreater(first, dock + 1e-3)

    def test_nothing_of_the_pc_is_in_it(self):
        self.assertNotIn("logFile", self.text)
        self.assertEqual([], re.findall(r"rewindSave = \S+", self.text))

    def test_the_lane_flies_this_save_and_names_its_recordings(self):
        with open(LANE, "rb") as f:
            spec = tomllib.load(f)
        self.assertEqual("fixtures/saves/" + NAME, spec["fixture"]["saveTemplate"])
        self.assertIn(STATION, "\n".join(spec["expectations"]["logContracts"]["required"]))
        self.assertEqual([STATION, JOINED, STATION], [s["args"]["rec"] for s in spec["driver"]["steps"]
                                             if s["cmd"] == "ReadVesselResources"])


if __name__ == "__main__":
    unittest.main()
