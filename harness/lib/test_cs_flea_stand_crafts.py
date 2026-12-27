"""Drift and shape gates for `CS Flea Two Pods.craft` (KD-2) and `CS Flea Probe Antenna.craft`
(CS-8), both physically in `cs-career-mun4/Ships/VAB/`, their one consumer.

Both are DERIVED by `harness/tools/build_cs_flea_stand_crafts.py` from the CS Flea Probe
derivation. A hand edit, a change to either derivation or a part a lane presses that is not
on its craft reds here instead of in a flight.
"""
import importlib.util
import os
import re
import unittest

from _fixture_corpus import load_toml

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS = os.path.join(HARNESS_ROOT, "tools")
SCENARIOS = os.path.join(HARNESS_ROOT, "scenarios")


def _load(name):
    spec = importlib.util.spec_from_file_location(name, os.path.join(TOOLS, name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _parts(text):
    out = {}
    for blk in text.split("\nPART\n{\n")[1:]:
        out[re.match(r"\tpart = (\S+)\n", blk).group(1)] = blk.split("\n}", 1)[0] + "\n"
    return out


class CsFleaStandCraftTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.b = _load("build_cs_flea_stand_crafts")
        cls.parts = {}
        for ship in (cls.b.TWO_PODS, cls.b.PROBE_ANTENNA):
            with open(cls.b.out_path(ship), encoding="utf-8", newline="") as fh:
                cls.parts[ship] = _parts(fh.read())

    def test_the_committed_crafts_are_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], self.b.check())

    def test_the_part_lists(self):
        names = {ship: [t.rsplit("_", 1)[0] for t in parts] for ship, parts in self.parts.items()}
        two, probe = names[self.b.TWO_PODS], names[self.b.PROBE_ANTENNA]
        self.assertEqual((11, 2, 0), (len(two), two.count("mk1pod.v2"),
                                      two.count("probeCoreSphere.v2")))
        self.assertEqual((12, 1, 1, 1), (len(probe), probe.count("mk1pod.v2"),
                                         probe.count("probeCoreSphere.v2"),
                                         probe.count("SurfAntenna")))

    def test_every_child_is_linked_by_the_part_it_hangs_on(self):
        for ship, parts in self.parts.items():
            for token, blk in parts.items():
                hosts = [m for m in re.findall(r"(?m)^\tsrfN = srfAttach,(\S+)$", blk)]
                hosts += [m for m in re.findall(r"(?m)^\tattN = bottom,(\S+)_0\|", blk)
                          if m.startswith("fuelTankSmallFlat_")]
                for host in hosts:
                    with self.subTest(ship=ship, part=token):
                        self.assertIn("\tlink = %s\n" % token, parts[host])

    def test_every_persistent_id_is_fresh(self):
        pids = []
        for ship, parts in self.parts.items():
            pids += [int(re.search(r"(?m)^\tpersistentId = (\d+)$", b).group(1))
                     for b in parts.values()]
            pids.append(self.b.HEADER_PIDS[ship])
        self.assertEqual(len(pids), len(set(pids)))
        others = _load("build_cs_flea_probe_craft").build() + _load(
            "build_cs_flea_twin_probe_craft").build()
        self.assertFalse(set(pids) & {int(m) for m in re.findall(
            r"(?m)^\t?persistentId = (\d+)$", others)})

    def test_each_lane_launches_its_craft_and_presses_only_parts_it_has(self):
        for lane, ship in (("KD-2-two-kerbals-die-apart", self.b.TWO_PODS),
                           ("CS-8-science-after-the-landing-rest", self.b.PROBE_ANTENNA)):
            with self.subTest(lane=lane):
                steps = load_toml(os.path.join(SCENARIOS, lane + ".toml"))["driver"]["steps"]
                crafts = [s["args"]["craft"] for s in steps if s.get("cmd") == "GoToEditor"]
                self.assertEqual(ship, crafts[0])
                names = {t.rsplit("_", 1)[0] for t in self.parts[ship]}
                pressed = {s["args"]["part"] for s in steps if s.get("cmd") == "PartAction"}
                self.assertEqual(set(), pressed - names)


if __name__ == "__main__":
    unittest.main()
