"""Drift and shape gates for the `eva2-lko-descent` fixture (EVA-25's host), derived from
`eva2-lko-crewed` by `harness/tools/build_eva2_lko_descent.py`."""
import os
import sys
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS = os.path.join(HARNESS_ROOT, "tools")
if TOOLS not in sys.path:
    sys.path.insert(0, TOOLS)

import build_eva2_lko_descent as b  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

dkn, akf = b.dkn, b.akf
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "EVA-25-cut-keeps-removed-part-off.toml")


def altitude(el, dt):
    return dkn._norm(dkn.state_from_elements(el, dt)[0]) - dkn.KERBIN_RADIUS


class Eva2LkoDescentTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.lines = akf._read(os.path.join(akf.SAVES, b.LEAF, "persistent.sfs")).split(akf.LF)
        cls.vessels = {n: cls.lines[s:e] for s, e, n in akf.vessel_blocks(cls.lines)}
        cls.el = {n: dkn.read_orbit(v) for n, v in cls.vessels.items()}
        cls.waits = [float(s["args"]["ut"]) for s in load_toml(SPEC)["driver"]["steps"]
                     if s["cmd"] == "WarpToUT"]

    def test_the_committed_fixture_is_a_fresh_derivation(self):
        self.assertEqual([], b.check())

    def test_the_ship_flies_and_the_save_holds_no_recording(self):
        self.assertEqual([b.SHIP, b.PROBE], [n for _s, _e, n in akf.vessel_blocks(self.lines)])
        self.assertIn("\t\tactiveVessel = 0", self.lines)
        self.assertNotIn("RECORDING_TREE", "\n".join(self.lines))

    def test_an_engineer_sits_in_the_pod_and_the_scientist_is_free(self):
        seats = [l.strip() for l in self.vessels[b.SHIP] if l.startswith("\t\t\t\tcrew = ")]
        self.assertEqual(["crew = Valentina Kerman", "crew = Bill Kerman"], seats)
        for name, want in ((b.IN_CREW, ("Engineer", "Assigned", "1")),
                           (b.OUT_CREW, ("Scientist", "Available", "-1"))):
            s, e = b.kerbal_block(self.lines, name)
            self.assertEqual(want, tuple(akf._value(self.lines[s:e], b._ROSTER_KEY, k)
                                         for k in ("trait", "state", "idx")))

    def test_the_engineer_carries_nothing(self):
        s, e = b.kerbal_block(self.lines, b.IN_CREW)
        bill = self.lines[s:e]
        at = bill.index("\t\t\tINVENTORY")
        self.assertEqual(["\t\t\tINVENTORY", "\t\t\t{", "\t\t\t\tSTOREDPARTS", "\t\t\t\t{",
                          "\t\t\t\t}", "\t\t\t}"], bill[at:akf._block_end(bill, at)])

    def test_the_part_the_lane_takes_off_is_a_leaf_in_reach_of_the_hatch(self):
        ship = self.vessels[b.SHIP]
        parts = [ship[s:e] for s, e in akf.part_ranges(ship)]
        parents = {akf._value(p, akf._P, "parent") for p in parts[1:]}
        root = akf._value(parts[0], akf._P, "name")
        self.assertEqual("mk1-3pod", root)
        panels = [i for i, p in enumerate(parts) if akf._value(p, akf._P, "name") == "solarPanels5"]
        self.assertEqual(28, len(parts))
        self.assertEqual(4, len(panels))
        for i in panels:
            self.assertNotIn(str(i), parents)
            pos = [float(x) for x in akf._value(parts[i], akf._P, "position").split(",")]
            self.assertLess(sum(x * x for x in pos) ** 0.5, 2.0)

    def test_the_fall_crosses_the_atmosphere_edge_between_the_lanes_marks(self):
        ut0 = float(akf._value(self.lines, "\t\t", "UT"))
        self.assertEqual(ut0, self.el[b.SHIP]["EPH"])
        edge = ut0 + dkn.DESCENT_LEAD_S
        self.assertAlmostEqual(dkn.ATMOSPHERE_M, altitude(self.el[b.SHIP], dkn.DESCENT_LEAD_S),
                               delta=1.0)
        self.assertAlmostEqual(546.2, edge, delta=0.05)
        # The recording ends 5 s or more past the cut (the optimizer's floor for a half) and
        # still above 65 km; the replay's mark stands before the edge and its end after it.
        first, end_of_flight, mark, end = self.waits
        self.assertLess(first, 430.0)
        self.assertGreater(end_of_flight, edge + 15.0)
        self.assertGreater(altitude(self.el[b.SHIP], end_of_flight - ut0), 65000.0)
        self.assertLess(mark, edge - 15.0)
        self.assertGreater(end, edge + 8.0)

    def test_the_probe_falls_beside_the_ship_the_whole_way(self):
        for dt in (0.0, 60.0, 125.0, 145.0):
            a, _ = dkn.state_from_elements(self.el[b.SHIP], dt)
            p, _ = dkn.state_from_elements(self.el[b.PROBE], dt)
            gap = dkn._norm(tuple(p[k] - a[k] for k in range(3)))
            self.assertTrue(55.0 < gap < 65.0, (dt, gap))


if __name__ == "__main__":
    unittest.main()
