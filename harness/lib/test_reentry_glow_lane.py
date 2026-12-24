"""The times of RFX-1 (the glow of a replayed reentry), re-derived from the recording's points."""
import math
import os
import re
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "RFX-1-reentry-glow-on-replayed-descent.toml")
POINTS = os.path.join(
    HARNESS_ROOT, "fixtures", "saves", "kerbin-splashdown-recorded", "Parsek", "Recordings",
    "28b6e543d67c4d1c9e4763b451c01df5.prec.txt")
KERBIN_RADIUS = 600000.0
KERBIN_ROTATION_PERIOD = 21549.425183089826
# The landed B4 pod (W1 section 2): latitude, longitude, altitude.
POD = (-0.12039427646756619, 86.697704505109499, 152.476)
# The cell's search, watch entry and sampling, with room for a slow respawn.
CELL_SECONDS = 30.0


def _place(lat, lon, alt):
    r, la, lo = KERBIN_RADIUS + alt, math.radians(lat), math.radians(lon)
    return (r * math.cos(la) * math.cos(lo), r * math.sin(la), r * math.cos(la) * math.sin(lo))


class ReentryGlowLaneTests(unittest.TestCase):

    def test_the_cell_runs_while_the_descent_is_hot_and_in_watch_range(self):
        with open(SPEC, encoding="utf-8") as fh:
            jump_ut = float(re.search(r'cmd = "TimeJump", args = \{ ut = "([0-9.]+)"',
                                      fh.read()).group(1))
        with open(POINTS, encoding="utf-8") as fh:
            text = fh.read()
        points = {}
        for body in re.findall(r"POINT\n\s*\{(.*?)\}", text, re.S):
            v = dict(re.findall(r"(\w+) = (\S+)", body))
            points[float(v["ut"])] = tuple(float(v[k]) for k in ("lat", "lon", "alt"))
        start = jump_ut - KERBIN_ROTATION_PERIOD
        window = sorted(ut for ut in points if start - 1.0 <= ut <= start + CELL_SECONDS)
        self.assertGreater(len(window), 20)
        pod = _place(*POD)
        for a, b in zip(window, window[1:]):
            here = _place(*points[a])
            self.assertLess(math.dist(here, pod), 115000.0, "inside the 120 km drawing range")
            self.assertTrue(28000.0 < points[a][2] < 38000.0, points[a][2])
            self.assertGreater(math.dist(here, _place(*points[b])) / (b - a), 1350.0)


if __name__ == "__main__":
    unittest.main()
