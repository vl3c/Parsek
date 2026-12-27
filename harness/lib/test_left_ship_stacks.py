"""Drift and shape gates for the fixtures `harness/tools/build_left_ship_stacks.py` derives
(hosts of SPW-13, ASR-12 and DKN-12; read its docstring for why they exist).
"""
import importlib.util
import math
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_left_ship_stacks.py")
KERBIN_GM = 3.5316e12
MUN_GM = 6.5138398e10
MINMUS_SOI = 2247428.4
MUN_SOI = 2429559.1
# Stock Minmus: SMA, ECC, INC, LPE, LAN, MNA at epoch 0.
MINMUS = (47000000.0, 0.0, 6.0, 38.0, 78.0, 0.9)
KEYS = ("SMA", "ECC", "INC", "LPE", "LAN", "MNA")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_left_ship_stacks", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _sfs(leaf):
    with open(os.path.join(HARNESS_ROOT, "fixtures", "saves", leaf, "persistent.sfs"),
              encoding="utf-8") as fh:
        return fh.read()


def _spec(prefix):
    folder = os.path.join(HARNESS_ROOT, "scenarios")
    name, = [n for n in os.listdir(folder) if n.startswith(prefix + "-")]
    with open(os.path.join(folder, name), "rb") as fh:
        return tomllib.load(fh)


def _position(elements, seconds):
    sma, ecc, inc, lpe, lan, mna = elements
    m = mna + math.sqrt(KERBIN_GM / sma ** 3) * seconds
    e = m
    for _ in range(60):
        e -= (e - ecc * math.sin(e) - m) / (1.0 - ecc * math.cos(e))
    nu = 2.0 * math.atan2(math.sqrt(1.0 + ecc) * math.sin(e / 2.0),
                          math.sqrt(1.0 - ecc) * math.cos(e / 2.0))
    r, u = sma * (1.0 - ecc * math.cos(e)), nu + math.radians(lpe)
    i, n = math.radians(inc), math.radians(lan)
    return (r * (math.cos(n) * math.cos(u) - math.sin(n) * math.sin(u) * math.cos(i)),
            r * (math.sin(n) * math.cos(u) + math.cos(n) * math.sin(u) * math.cos(i)),
            r * math.sin(u) * math.sin(i))


class LeftShipStackTests(unittest.TestCase):

    def test_the_committed_fixtures_are_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], _load_builder().check())

    def test_each_derivation_changes_only_its_own_lines(self):
        builder = _load_builder()
        orbit = {"SMA", "ECC", "INC", "LPE", "LAN", "MNA", "alt"}
        want = {
            "minmus-crossing-stack": orbit | {"hgt"},
            "mun-fall-target-stack": orbit | {"sit", "EPH", "REF"},
            "root-autostrut-stack": orbit | {"EPH", "REF", "autostrutMode"},
        }
        for leaf, source in builder.SOURCES.items():
            a, b = _sfs(source).split("\n"), _sfs(leaf).split("\n")
            self.assertEqual(len(a), len(b), leaf)
            changed = {y.strip().split(" = ")[0] for x, y in zip(a, b) if x != y}
            self.assertEqual(want[leaf], changed, leaf)

    def test_the_minmus_crossing_meets_minmus_only_after_two_laps(self):
        builder = _load_builder()
        sfs = _sfs("minmus-crossing-stack")
        ut = float(builder.save_ut(sfs))
        ship = tuple(float(builder.orbit_values(sfs, builder.SHIP)[k]) for k in KEYS)
        lap = 2.0 * math.pi * math.sqrt(ship[0] ** 3 / KERBIN_GM)
        # Clear of the Mun's sphere at every point of the orbit.
        self.assertGreater(ship[0] * (1.0 - ship[1]), 12000000.0 + MUN_SOI)
        first = next(t for t in range(0, 4000000, 2000)
                     if math.dist(_position(ship, t), _position(MINMUS, ut + t)) < MINMUS_SOI)
        self.assertGreater(first, 2.0 * lap)
        self.assertLess(first, 2000000.0)

    def test_the_falling_rock_hits_the_mun_inside_the_lanes_window(self):
        builder = _load_builder()
        sfs = _sfs("mun-fall-target-stack")
        orbit = builder.orbit_values(sfs, builder.ROCK)
        sma, ecc = float(orbit["SMA"]), float(orbit["ECC"])
        self.assertEqual("2", orbit["REF"])
        self.assertEqual(builder.save_ut(sfs), orbit["EPH"])
        self.assertLess(sma * (1.0 - ecc), builder.MUN_RADIUS)

        def fall(radius):
            e = math.acos((1.0 - radius / sma) / ecc)
            return ((e - ecc * math.sin(e) - math.pi) / -math.sqrt(MUN_GM / sma ** 3))
        ut = float(builder.save_ut(sfs))
        # Ground between sea level and the Mun's highest terrain (about 7.1 km).
        lo, hi = ut + fall(builder.MUN_RADIUS + 7100.0), ut + fall(builder.MUN_RADIUS)
        steps = _spec("ASR-12")["driver"]["steps"]
        exit_at = next(i for i, s in enumerate(steps) if s["cmd"] == "ExitToSpaceCenter")
        past = [float(s["args"]["ut"]) for s in steps[exit_at:] if s["cmd"] == "WarpToUT"]
        self.assertGreater(lo, 1430.0)
        self.assertLess(hi, 1460.0)
        self.assertGreater(min(past), hi + 60.0)

    def test_the_root_part_alone_is_strutted(self):
        builder = _load_builder()
        sfs = _sfs("root-autostrut-stack")
        start, end = builder.vessel_span(sfs, builder.SHIP)
        parts = sfs[start:end].split("\n\t\t\tPART\n")[1:]
        self.assertEqual(41, len(parts))
        modes = [re.search(r"autostrutMode = (\w+)", p).group(1) for p in parts]
        self.assertEqual(["Heaviest"] + ["Off"] * 40, modes)
        self.assertIn("name = mk1-3pod\n", parts[0])
        # The core decoupler and the twelve parts under it leave with the stage.
        pids = [re.search(r"\n\t\t\t\tpersistentId = (\d+)\n", p).group(1) for p in parts]
        parent = [int(re.search(r"\n\t\t\t\tparent = (\d+)\n", p).group(1)) for p in parts]
        gone = {pids.index("2923926328")}
        for i in range(len(parts)):
            if parent[i] in gone and i not in gone:
                gone.add(i)
        self.assertEqual(13, len(gone))


if __name__ == "__main__":
    unittest.main()
