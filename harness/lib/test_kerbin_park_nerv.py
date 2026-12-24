"""Drift gate of the hosts `harness/tools/build_kerbin_park_nerv.py` derives, and the flight of
their nodes.

The two lanes (TOF-1, TOF-2) burn on a node computed when they were written, so nothing in the
game would notice a wrong number until the ship has missed its planet. These cells fly the
committed bytes and the committed specs through a two-body model: the saved orbit, the burn at
constant thrust, Kerbin's sphere, the Sun orbit, and how close the target planet comes.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import math
import os
import sys
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANES = {"kerbin-park-nerv-duna": "TOF-1-slow-duna-trip-record",
         "kerbin-park-nerv-jool": "TOF-2-fast-jool-trip-record"}

MU_SUN = 1.1723328e18
KERBIN_SOI = 84159286.0
KERBIN_YEAR_ORBIT = (13599840256.0, 0.0, 0.0, 0.0, 0.0, 3.14)
MUN = ((12000000.0, 0.0, 0.0, 0.0, 0.0, 1.7), 2429559.0)
MINMUS = ((47000000.0, 0.0, 6.0, 78.0, 38.0, 0.9), 2247428.0)
# Stock orbits (sma, ecc, inc, LAN, arg of periapsis, mean anomaly at 0), sphere of influence.
TARGETS = {"Duna": ((20726155264.0, 0.051, 0.06, 135.5, 0.0, 3.14), 47921949.0),
           "Jool": ((68773560320.0, 0.05, 1.304, 52.0, 0.0, 0.1), 2455985200.0)}
THRUST, EXHAUST = 60000.0, 800.0 * 9.80665
DRY_KG = 7020.0  # B18's burnout reading of this ship (B19's header)


def _load_builder():
    path = os.path.join(HARNESS_ROOT, "tools", "build_kerbin_park_nerv.py")
    sys.path.insert(0, os.path.dirname(path))
    spec = importlib.util.spec_from_file_location("build_kerbin_park_nerv", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def dot(a, b):
    return sum(x * y for x, y in zip(a, b))


def add(a, b, k=1.0):
    return tuple(x + k * y for x, y in zip(a, b))


def norm(a):
    return math.sqrt(dot(a, a))


def at(orbit, mu, ut):
    """Position and velocity of a closed orbit at `ut`, +z north."""
    a, e, inc, lan, arg, m0 = orbit
    n = math.sqrt(mu / a ** 3)
    m = m0 + n * ut
    ea = m
    for _ in range(40):
        ea -= (ea - e * math.sin(ea) - m) / (1.0 - e * math.cos(ea))
    b, rate = a * math.sqrt(1.0 - e * e), n / (1.0 - e * math.cos(ea))
    flat = ((a * (math.cos(ea) - e), b * math.sin(ea)),
            (-a * math.sin(ea) * rate, b * math.cos(ea) * rate))
    w, i, o = (math.radians(x) for x in (arg, inc, lan))
    p = (math.cos(o) * math.cos(w) - math.sin(o) * math.sin(w) * math.cos(i),
         math.sin(o) * math.cos(w) + math.cos(o) * math.sin(w) * math.cos(i),
         math.sin(w) * math.sin(i))
    q = (-math.cos(o) * math.sin(w) - math.sin(o) * math.cos(w) * math.cos(i),
         -math.sin(o) * math.sin(w) + math.cos(o) * math.cos(w) * math.cos(i),
         math.cos(w) * math.sin(i))
    return tuple(tuple(x * p[k] + y * q[k] for k in range(3)) for x, y in flat)


def coast(r0, v0, dt, mu):
    """The two-body state `dt` seconds on (open and closed orbits; universal variable)."""
    size, radial = norm(r0), dot(r0, v0) / norm(r0)
    alpha, root = 2.0 / size - dot(v0, v0) / mu, math.sqrt(mu)

    def stumpff(z):
        if z > 1e-8:
            s = math.sqrt(z)
            return (1.0 - math.cos(s)) / z, (s - math.sin(s)) / s ** 3
        if z < -1e-8:
            s = math.sqrt(-z)
            return (math.cosh(s) - 1.0) / -z, (math.sinh(s) - s) / s ** 3
        return 0.5, 1.0 / 6.0

    def seconds_past(x):
        c, s = stumpff(alpha * x * x)
        return (size * radial / root * x * x * c + (1.0 - alpha * size) * x ** 3 * s
                + size * x) / root - dt

    lo, hi = 0.0, 1.0
    while seconds_past(hi) < 0.0:
        lo, hi = hi, hi * 2.0
    for _ in range(100):
        mid = 0.5 * (lo + hi)
        lo, hi = (lo, mid) if seconds_past(mid) > 0.0 else (mid, hi)
    x = 0.5 * (lo + hi)
    c, s = stumpff(alpha * x * x)
    r = add(tuple((1.0 - x * x / size * c) * k for k in r0), v0, dt - x ** 3 * s / root)
    fd = root / (norm(r) * size) * (alpha * x ** 3 * s - x)
    return r, add(tuple(fd * k for k in r0), v0, 1.0 - x * x / norm(r) * c)


class PlannedNodeFlightTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()
        cls.specs = {}
        for name, lane in LANES.items():
            with open(os.path.join(HARNESS_ROOT, "scenarios", lane + ".toml"), "rb") as fh:
                cls.specs[name] = tomllib.load(fh)

    def _saved(self, name):
        """(ut, orbit values, LiquidFuel aboard) of the committed save's only vessel."""
        with open(os.path.join(self.b.akf.SAVES, name, "persistent.sfs"), encoding="utf-8") as fh:
            lines = fh.read().split("\n")
        blocks = self.b.akf.vessel_blocks(lines)
        self.assertEqual(1, len(blocks))
        ship = lines[blocks[0][0]:blocks[0][1]]
        start = ship.index("\t\t\tORBIT")
        orbit = dict(l.strip().split(" = ") for l in ship[start + 2:start + 12] if " = " in l)
        fuel = sum(float(ship[i + 1].split(" = ")[1]) for i, l in enumerate(ship)
                   if l == "\t\t\t\t\tname = LiquidFuel")
        ut = next(float(l.split(" = ")[1]) for l in lines if l.startswith("\t\tUT = "))
        return ut, orbit, fuel

    def _fly(self, name):
        """The committed node from the committed orbit; what the planet's own orbit makes of it."""
        ut0, orbit, fuel = self._saved(name)
        params = self.specs[name]["driver"]["missionParams"]
        node_ut, dv = params["plannedNodeUt"], params["plannedNodeProgradeMps"]
        mu, radius = self.b.MU_KERBIN, float(orbit["SMA"])
        rate = math.sqrt(mu / radius ** 3)

        def park(ut):
            t = float(orbit["MNA"]) + rate * (ut - float(orbit["EPH"]))
            return ((radius * math.cos(t), radius * math.sin(t), 0.0),
                    (-radius * rate * math.sin(t), radius * rate * math.cos(t), 0.0))
        aim = tuple(k / (radius * rate) for k in park(node_ut)[1])
        mass, flow = DRY_KG + 5.0 * fuel, THRUST / EXHAUST
        start = node_ut - mass / flow * (1.0 - math.exp(-dv / 2.0 / EXHAUST))
        self.assertGreater(start - ut0, 1200.0)  # the load and the turn onto the node
        steps = 1500
        h = mass / flow * (1.0 - math.exp(-dv / EXHAUST)) / steps
        r, v = park(start)
        for _ in range(steps):
            # Half drift, kick, half drift.
            r = add(r, v, h / 2.0)
            pull = add(tuple(-mu / norm(r) ** 3 * k for k in r), aim,
                       THRUST / (mass - flow * h / 2.0))
            v = add(v, pull, h)
            r = add(r, v, h / 2.0)
            mass -= flow * h
        end = start + steps * h
        lo, hi = 0.0, 400000.0
        for _ in range(50):
            mid = 0.5 * (lo + hi)
            lo, hi = (lo, mid) if norm(coast(r, v, mid, mu)[0]) > KERBIN_SOI else (mid, hi)
        moons = min(norm(add(coast(r, v, hi * k / 100.0, mu)[0],
                             at(moon, mu, end + hi * k / 100.0)[0], -1.0)) / soi
                    for k in range(1, 101) for moon, soi in (MUN, MINMUS))
        out = coast(r, v, hi, mu)
        kerbin = at(KERBIN_YEAR_ORBIT, MU_SUN, end + hi)
        sun = (add(kerbin[0], out[0]), add(kerbin[1], out[1]))
        return end + hi, sun, moons

    def _meeting(self, name, first, last):
        """(closest distance, its UT, Sun state at the edge, edge UT, nearest moon)."""
        edge_ut, sun, moons = self._fly(name)
        planet = TARGETS[self.b.LEGS[name].target][0]

        def apart(ut):
            return norm(add(coast(sun[0], sun[1], ut - edge_ut, MU_SUN)[0],
                            at(planet, MU_SUN, ut)[0], -1.0))
        ut = min((first + (last - first) * k / 60.0 for k in range(61)), key=apart)
        step = (last - first) / 60.0
        for _ in range(30):
            step /= 1.6
            ut = min((ut - step, ut, ut + step), key=apart)
        return apart(ut), ut, sun, edge_ut, moons

    def test_the_committed_fixtures_match_a_fresh_derivation(self):
        self.assertEqual([], [p for n in self.b.LEGS for p in self.b.problems(n)])

    def test_the_specs_fly_the_builders_nodes(self):
        for name, spec in self.specs.items():
            params, leg = spec["driver"]["missionParams"], self.b.LEGS[name]
            self.assertEqual("fixtures/saves/" + name, spec["fixture"]["saveTemplate"])
            self.assertEqual((leg.node_ut, leg.node_dv, leg.target),
                             (params["plannedNodeUt"], params["plannedNodeProgradeMps"],
                              params["targetBodyName"]))

    def test_the_slow_trip_meets_duna_on_its_second_turn(self):
        miss, ut, sun, edge, moons = self._meeting("kerbin-park-nerv-duna", 59.7e6, 60.6e6)
        self.assertLess(miss, TARGETS["Duna"][1])
        self.assertGreater(moons, 2.0)
        turned, last = 0.0, sun[0]
        for k in range(1, 401):
            here = coast(sun[0], sun[1], (ut - edge) * k / 400.0, MU_SUN)[0]
            turned += math.atan2(last[0] * here[1] - last[1] * here[0], dot(last, here))
            last = here
        self.assertAlmostEqual(1.61, turned / (2.0 * math.pi), delta=0.02)
        # The first correction waits until Duna is within one turn, and not much longer.
        period = 2.0 * math.pi * math.sqrt(
            (2.0 / norm(sun[0]) - dot(sun[1], sun[1]) / MU_SUN) ** -3 / MU_SUN)
        hold = self.specs["kerbin-park-nerv-duna"]["driver"]["missionParams"]["correctionHoldUt"]
        self.assertGreater(hold, ut - period + 1.0e6)
        self.assertLess(hold, ut - 0.8 * period)

    def test_the_fast_trip_meets_jool_on_an_open_path(self):
        miss, ut, sun, edge, moons = self._meeting("kerbin-park-nerv-jool", 43.6e6, 44.6e6)
        self.assertLess(miss, 0.5 * TARGETS["Jool"][1])
        self.assertGreater(moons, 2.0)
        self.assertLess(ut - edge, 0.4 * 24.3e6)  # the usual half turn takes 24.3 million s
        self.assertGreater(dot(sun[1], sun[1]) / 2.0 - MU_SUN / norm(sun[0]), 0.0)


if __name__ == "__main__":
    unittest.main()
