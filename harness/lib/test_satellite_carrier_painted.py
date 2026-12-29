"""Gates for the `satellite-carrier-painted` fixture and the lane that flies it, PP-114 (todo
TECHNICOLOR-PAINT-ON-REPLAYS).

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import re
import unittest

import hlib
from _fixture_corpus import load_toml

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_PROBE, _STACK = 1700000300, 2923926328     # the two decouplers PP-114 fires


def _load_builder():
    path = os.path.join(_HARNESS, "tools", "build_satellite_carrier_painted.py")
    spec = importlib.util.spec_from_file_location("build_satellite_carrier_painted", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class PaintedCarrierTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()
        cls.donor = cls.b.donor
        cls.lane = load_toml(os.path.join(_HARNESS, "scenarios", "PP-114-painted-staging-replay.toml"))

    def _parts(self, leaf):
        text = self.donor._text(leaf)
        start, end = self.donor.vessel_span(text, self.donor.VESSEL_NAME)
        return self.donor.parts_of(text[start:end])

    def test_committed_bytes_match_the_builder(self):
        self.assertEqual([], self.b.check())

    def test_the_paint_is_last_in_each_painted_part_and_nothing_else_changed(self):
        plain, painted = self._parts(self.donor.LEAF), self._parts(self.b.FIXTURE_NAME)
        self.assertEqual(len(plain), len(painted))
        count = {}
        for before, after in zip(plain, painted):
            name = self.donor.field(before, "name")
            if before == after:
                self.assertNotIn(name, self.b.PAINT)
                continue
            count[name] = count.get(name, 0) + 1
            module = self.b.module_text(name)
            self.assertTrue(after.endswith(module + "\n\t\t\t}"))
            variant = self.b.PAINT[name][0]
            if variant:
                before = self.donor._set(before, "moduleVariantName", variant)
            self.assertEqual(before, after.replace(module, ""))
        self.assertEqual({"mk1-3pod": 1, "Decoupler.2": 2, "Rockomax16.BW": 1, "Rockomax32.BW": 3,
                          "radialDecoupler1-2": 4, "fuelTank": 4}, count)

    def test_pp114_is_valid_and_fires_a_painted_radial_and_a_painted_stack_decoupler(self):
        registry = load_toml(os.path.join(_HARNESS, "coverage", "registry.toml"))
        self.assertEqual((), tuple(hlib.validate_spec(self.lane, registry).errors))
        self.assertEqual("modded-pbr", self.lane["instanceProfile"])
        self.assertEqual("fixtures/saves/" + self.b.FIXTURE_NAME, self.lane["fixture"]["saveTemplate"])
        total = sum(int(s.get("budget", 0) or 0) for s in self.lane["driver"]["steps"])
        self.assertGreaterEqual(self.lane["runtime"]["budgetSeconds"], total)
        names = {self.donor.field(p, "persistentId"): self.donor.field(p, "name")
                 for p in self._parts(self.b.FIXTURE_NAME)}
        fired = [(s["args"]["part"], int(s["args"]["partPid"])) for s in self.lane["driver"]["steps"]
                 if s["cmd"] == "PartAction"]
        self.assertEqual([("radialDecoupler1-2", _PROBE), ("Decoupler.2", _STACK)], fired)
        self.assertEqual([p for p, _ in fired], [names[str(pid)] for _, pid in fired])

    def test_pp114_reads_the_saved_paint_and_both_decouplings(self):
        contracts = self.lane["expectations"]["logContracts"]
        met = lambda text: [bool(re.search(p, text)) for p in contracts["required"]]
        fired = ("[Parsek][INFO][TestCommands] partaction applied button=decouple pid=3620499050 part='%s' "
                 "partId=417 event=Decouple newPid=%d newName='Kerbal X Probe' vessels=6->7 ")
        shown = "[Parsek][VERBOSE][GhostVisual]   TechnicolorPaint part='%s' pid=3 look=%s meshes=%d shared=1 own=0 kept=4"
        gone = ("[Parsek][VERBOSE][GhostPartEvents] apply family=Decoupled surface=visibility rec=0 pid=%d "
                "applied=3 skipped=0 reason=none")
        painted = ["mk1-3pod", "Decoupler.2", "Rockomax32.BW", "radialDecoupler1-2", "fuelTank"]
        lines = [fired % ("radialDecoupler1-2", 7), fired % ("Decoupler.2", 8)]
        lines += [shown % (p, self.b.look(p), 2) for p in painted]
        lines += [shown % ("RCSBlock.v2", "tc;main=porkjetWhite/porkjetBlack", 1),
                  "MISSIONMARK label=pp114-replay ut=420.0", gone % _PROBE, gone % _STACK,
                  "MISSIONMARK label=pp114-replay-done ut=444.0"]
        self.assertEqual([True] * 9, met("\n".join(lines)))
        # A decoupler that let nothing go, paint that reached no mesh, a decoupling the replay misses.
        self.assertEqual([n != 1 for n in range(9)], met("\n".join(lines).replace("newPid=8", "newPid=0")))
        for i, part in enumerate(painted):
            bare = "\n".join(lines).replace(shown % (part, self.b.look(part), 2), shown % (part, self.b.look(part), 0))
            self.assertEqual([n != 2 + i for n in range(9)], met(bare), part)
        self.assertEqual([n != 8 for n in range(9)], met("\n".join(l for l in lines if l != gone % _STACK)))
        self.assertFalse(any(re.search(p, "\n".join(lines)) for p in contracts["forbidden"]))


if __name__ == "__main__":
    unittest.main()
