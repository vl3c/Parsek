"""Drift and shape gates for the `collision-pair-lko` fixture (COL-1's host), built by
`harness/tools/build_collision_pair_lko.py` from `lab-lko-sandbox` plus donor part texts.

They pin what makes the collision do what the lane reads: which columns meet and which stay
clear, which tank is soft and which is heavy, the stagger, and that the turned half comes back
over the other one at the node, straight down, at 15 m/s."""
import math
import os
import sys
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS = os.path.join(HARNESS_ROOT, "tools")
if TOOLS not in sys.path:
    sys.path.insert(0, TOOLS)

import build_collision_pair_lko as b  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

dkn, akf = b.dkn, b.akf
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "COL-1-two-ships-shed-in-one-collision.toml")
SAVE_UT = 355.83153320304433
# crashTolerance of both tanks, m/s (the FL-T200's is quoted by GS-1; the FL-T400 broke in AIR-3).
TOLERANCE = 6.0
STEP_S = 0.02
RADIUS = {"probeCoreOcto.v2": 0.32}       # every other part is a 1.25 m one


class CollisionPairLkoTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.lines = akf._read(os.path.join(akf.SAVES, b.LEAF, "persistent.sfs")).split(akf.LF)
        blocks = akf.vessel_blocks(cls.lines)
        assert len(blocks) == 1
        cls.ship = cls.lines[blocks[0][0]:blocks[0][1]]
        cls.parts = [cls.ship[s:e] for s, e in akf.part_ranges(cls.ship)]
        cls.pos = [tuple(float(x) for x in akf._value(p, akf._P, "position").split(","))
                   for p in cls.parts]
        cls.el = dkn.read_orbit(cls.ship)
        steps = load_toml(SPEC)["driver"]["steps"]
        cls.waits = [float(s["args"]["ut"]) for s in steps if s["cmd"] == "WarpToUT"]
        cls.shift = [s for s in steps if s["cmd"] == "SetVesselOrbit"][0]["args"]

    def _name(self, i):
        return akf._value(self.parts[i], akf._P, "name")

    def _tonnes(self, i):
        amounts = [float(l.split(" = ")[1]) for l in self.parts[i]
                   if l.startswith(akf._P + "\tamount = ")] if "fuelTank" in self._name(i) else []
        return float(akf._value(self.parts[i], akf._P, "mass")) + 0.005 * sum(amounts)

    def _apart(self, i, j):
        """How far the two parts' round columns stay clear of each other (negative: they meet)."""
        (xi, _, zi), (xj, _, zj) = self.pos[i], self.pos[j]
        return math.hypot(xi - xj, zi - zj) - sum(
            RADIUS.get(self._name(k), 0.625) for k in (i, j))

    def test_the_committed_fixture_is_a_fresh_derivation(self):
        self.assertEqual([], b.committed_problems())

    def test_one_upright_ship_and_no_recording(self):
        for key, want in (("name", b.SHIP), ("persistentId", "2710541000"), ("type", "Ship"),
                          ("sit", "ORBITING"), ("rot", "0,0,0,1")):
            self.assertEqual(want, akf._value(self.ship, "\t\t\t", key))
        self.assertIn("\t\tactiveVessel = 0", self.lines)
        self.assertNotIn("RECORDING_TREE", "\n".join(self.lines))

    def test_the_decoupler_splits_the_two_halves_without_a_push(self):
        parent = [int(akf._value(p, akf._P, "parent")) for p in self.parts]
        self.assertTrue(all(q < i for i, q in enumerate(parent) if i))
        below = [i for i in range(len(parent)) if i == b.HEAD_B or parent[i] == b.HEAD_B
                 or parent[parent[i]] == b.HEAD_B]
        self.assertEqual(sorted(b.UPPER), below)
        self.assertEqual(b.DECOUPLER, parent[b.HEAD_B])
        block = self.parts[b.DECOUPLER]
        self.assertIn(akf._P + "\tejectionForcePercent = 0", block)
        self.assertIn(akf._P + "\tisDecoupled = False", block)
        self.assertIn(akf._P + "attN = top, %d" % b.HEAD_B, block)
        self.assertEqual(1, sum(self._name(i) == "Decoupler.1" for i in range(len(parent))))
        for half in (b.LOWER, b.UPPER):
            self.assertEqual(1, sum(self._name(i) == "probeCoreOcto.v2" for i in half))

    def test_only_the_soft_tanks_meet_a_heavy_one(self):
        # The command parts stand behind the heavy tanks, seen from the other ship.
        self.assertLess(self.pos[b.OKTO_A][1], self.pos[b.HEAD_A][1] - b.T400_HALF)
        self.assertGreater(self.pos[b.OKTO_B][1], self.pos[b.HEAD_B][1] + b.T400_HALF)
        pairs = [(i, j) for i in b.LOWER for j in b.UPPER if b.OKTO_A != i and b.OKTO_B != j]
        meets = {(i, j) for i, j in pairs if self._apart(i, j) < 0}
        self.assertEqual({(b.SOFT_A, b.HEAD_B)} | {(b.HEAD_A, s) for s in
                                                   (b.SOFT_B1, b.SOFT_B2, b.SOFT_B3)}, meets)
        # The two ships drift a few centimetres sideways; nothing comes near either limit.
        for i, j in pairs:
            self.assertGreater(abs(self._apart(i, j)), 0.30, (i, j))

    def test_the_soft_tank_dies_and_the_heavy_one_lives(self):
        closing = self._closing()
        self.assertAlmostEqual(15.05, closing, delta=0.1)
        for soft in b.EMPTY:
            self.assertAlmostEqual(0.125, self._tonnes(soft), places=6)
            self.assertLess(closing * self._tonnes(soft), 0.5 * TOLERANCE)
        for heavy in (b.HEAD_A, b.HEAD_B):
            self.assertAlmostEqual(2.25, self._tonnes(heavy), places=6)
            self.assertGreater(closing * self._tonnes(heavy), 2 * TOLERANCE)

    def test_the_leaves_two_to_keep_and_two_small_fragments(self):
        # SmallCrashFragment: under 3 parts AND under 0.5 t.
        for leaf in (b.PIECE_A, b.PIECE_B):
            self.assertAlmostEqual(1.125, self._tonnes(leaf), places=6)
        for leaf in (b.CONE_1, b.CONE_2):
            self.assertAlmostEqual(0.075, self._tonnes(leaf), places=6)

    def test_the_tank_that_strikes_first_carries_one_piece_of_each_kind(self):
        # A later tank meets whatever closing speed the first impact left.
        parent = [int(akf._value(p, akf._P, "parent")) for p in self.parts]
        first = min((b.SOFT_B1, b.SOFT_B2, b.SOFT_B3), key=lambda i: self.pos[i][1])
        self.assertEqual([first, first], [parent[b.PIECE_B], parent[b.CONE_1]])
        self.assertGreater(math.dist(self.pos[b.PIECE_B], self.pos[b.CONE_1]), 1.35)

    def test_the_halves_start_apart_and_break_one_physics_step_after_another(self):
        top_a = self.pos[b.HEAD_A][1] + b.T400_HALF
        self.assertAlmostEqual(top_a, self.pos[b.SOFT_A][1] + b.T200_HALF, places=5)
        self.assertAlmostEqual(b.GAP_M, self.pos[b.HEAD_B][1] - b.T400_HALF - top_a, places=5)
        gaps = [self.pos[s][1] - b.T200_HALF - top_a
                for s in (b.SOFT_B1, b.SOFT_B2, b.SOFT_B3)]
        for got, want in zip(gaps, (0.12, 0.42, 0.72)):
            self.assertAlmostEqual(want, got, places=5)
        self.assertAlmostEqual(STEP_S, b.STAGGER_M / self._closing(), delta=0.001)

    # ---- the turn -------------------------------------------------------------------------

    def _closing(self):
        speed = dkn._norm(dkn.state_from_elements(self.el, b.LEAD_S)[1])
        return 2 * speed * math.sin(math.radians(b.SHIFT_DEG) / 2)

    def test_the_turned_half_comes_down_on_the_other_at_the_node(self):
        decouple_ut, shift_ut, after_ut = self.waits
        self.assertEqual("shift", self.shift["op"])
        self.assertEqual(b.SHIFT_DEG, float(self.shift["dInc"]))
        for bearing in range(0, 360, 45):
            with self.subTest(bearing=bearing):
                self._fly(math.radians(bearing), decouple_ut - SAVE_UT, shift_ut - SAVE_UT,
                          after_ut - SAVE_UT)

    def _fly(self, bearing, t_split, t_shift, t_end):
        # The upper half's centre of mass is about 1.5 m to one side of the lower's and 2 m up.
        off = (1.5 * math.cos(bearing), 1.5 * math.sin(bearing), 2.0)
        ra, va = dkn.state_from_elements(self.el, t_split)
        lower = dkn.elements_from_state(ra, va)
        upper = dkn.elements_from_state(tuple(p + q for p, q in zip(ra, off)), va)
        turned = dict(upper, INC=upper["INC"] + b.SHIFT_DEG)

        def offset(t):
            p, q = (dkn.state_from_elements(el, t - t_split) for el in (lower, turned))
            return [y - x for x, y in zip(p[0], q[0])], [y - x for x, y in zip(p[1], q[1])]

        # Up, past the 200 m where stock takes it off rails and inside the 2.2 km load range;
        # a slower seam only makes it lower.
        self.assertTrue(400 < offset(t_shift)[0][2] < 700, offset(t_shift)[0][2])
        self.assertGreater(offset(t_shift + 12)[0][2], 210)
        lo, hi = t_shift, t_end
        for _ in range(60):
            mid = (lo + hi) / 2
            lo, hi = (mid, hi) if offset(mid)[0][2] > off[2] - b.GAP_M else (lo, mid)
        self.assertAlmostEqual(b.LEAD_S, lo, delta=1.5)
        d, v = offset(lo)
        self.assertLess(math.hypot(d[0] - off[0], d[1] - off[1]), 0.15)
        self.assertAlmostEqual(-self._closing(), v[2], delta=0.05)
        self.assertLess(math.hypot(v[0], v[1]), 0.15)
        # The crash window (0.5 s) and the split checks close well before the last wait ends.
        self.assertGreater(t_end - lo, 5.0)


if __name__ == "__main__":
    unittest.main()
