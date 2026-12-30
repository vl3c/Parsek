"""Fixture gates for `eva2-lko-shroud` and the two lanes that fly it, PP-93 and PP-94 (todo
DECOUPLER-SHROUD-SUPPORT).

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import re
import unittest

import hlib
import partparity
from _fixture_corpus import load_toml

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
_PP93 = "PP-93-part-parity-decoupler-shroud.toml"
_PP94 = "PP-94-decoupler-shroud-staging-replay.toml"


def _load_builder():
    path = os.path.join(_HARNESS, "tools", "build_eva2_lko_shroud.py")
    spec = importlib.util.spec_from_file_location("build_eva2_lko_shroud", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _spec(name):
    return load_toml(os.path.join(_HARNESS, "scenarios", name))


class Eva2LkoShroudFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()

    def test_committed_bytes_match_the_builder(self):
        self.assertEqual([], self.builder.check())

    def test_the_save_is_the_donor_plus_one_module_on_the_ships_decoupler(self):
        b = self.builder
        base = b.read_text(os.path.join(_HARNESS, "fixtures", "saves", b.BASE_NAME, "persistent.sfs"))
        lines = b.build_save(base).split("\n")
        start, end = b.decoupler_span(lines)
        part = lines[start:end]
        module = b.module_lines("\t\t\t\t")
        # Last in the part, where the mod's ModuleManager patch puts it.
        self.assertEqual(module, part[-len(module):])
        self.assertIn("\t\t\t\tattN = top, 1", part)
        self.assertEqual(1, sum(l.strip() == "name = ModuleDecouplerShroud" for l in lines))
        rest = lines[:end - len(module)] + lines[end:]
        self.assertEqual(base.split("\n")[4:], rest[4:])


class DecouplerShroudLaneTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.pp93 = _spec(_PP93)
        cls.pp94 = _spec(_PP94)

    @staticmethod
    def _matches(patterns, text):
        return [p for p in patterns if re.search(p, text)]

    def test_both_lanes_are_valid_and_fly_the_fixture_on_the_install_with_the_mod(self):
        registry = load_toml(os.path.join(_HARNESS, "coverage", "registry.toml"))
        for spec in (self.pp93, self.pp94):
            with self.subTest(lane=spec["id"]):
                self.assertEqual((), tuple(hlib.validate_spec(spec, registry).errors))
                self.assertEqual("modded-procedural", spec["instanceProfile"])
                self.assertEqual("operator", spec["tier"])
                self.assertEqual("fixtures/saves/" + self.builder.FIXTURE_NAME,
                                 spec["fixture"]["saveTemplate"])
                total = sum(int(s.get("budget", 0) or 0) for s in spec["driver"]["steps"])
                self.assertGreaterEqual(spec["runtime"]["budgetSeconds"], min(total, 2400))
                failed = ("[Parsek][WARN][GhostVisual] ProceduralShape failed part='Decoupler.2' "
                          "pid=1 kind=DecouplerShroud: MissingMethodException: x")
                self.assertTrue(self._matches(spec["expectations"]["logContracts"]["forbidden"], failed))

    def test_pp93_sweeps_its_two_labels_against_the_read_list(self):
        self.assertEqual(["pp93", "pp93s"], partparity.sweep_labels(self.pp93))
        self.assertTrue(partparity.gating_armed(self.pp93["expectations"]))
        runs = [s for s in self.pp93["driver"]["steps"]
                if s["cmd"] == hlib.PARTPARITY_VERB and s["args"]["op"] == "run"]
        self.assertEqual(["default", "shaped", "shaped"], [s["args"]["skins"] for s in runs])
        self.assertEqual(runs[1], runs[2])
        # On an install with ReStock the stock decouplers' models, and so their source, are ReStock's.
        self.assertIn("ReStock", runs[1]["args"]["source"].split(","))
        for step in runs:
            self.assertEqual(int(step["args"]["maxSeconds"]) + 60, step["budget"])

    def test_pp93_reads_the_lines_the_game_writes(self):
        required = self.pp93["expectations"]["logContracts"]["required"]
        event = ("[Parsek][VERBOSE][Recorder] Part event: ShroudJettisoned 'Decoupler.2' "
                 "pid=%d midx=0 value=0 (ModuleDecouplerShroud)" % self.builder.DECOUPLER_PID)
        self.assertEqual(1, len(self._matches(required, event)))
        # A ghost of a bare decoupler does not count.
        built = ("[Parsek][VERBOSE][GhostVisual] ProceduralShape built part='Separator.2' pid=3 "
                 "kind=DecouplerShroud shroud=yes copy=#4 ms=12.5 kept=4")
        self.assertEqual(1, len(self._matches(required, built)))
        self.assertEqual([], self._matches(required, built.replace("shroud=yes ", "")))

    def test_pp93_wants_a_stock_decoupler_among_its_cases(self):
        required = self.pp93["expectations"]["logContracts"]["required"]
        case = ("[Parsek][VERBOSE][PartParity] case decoupler-1--shape-shroud-shells--613a7371: status=ok "
                "part=Decoupler.1 skin=shroud-shells/shroud-shells snapshotSkin=shroud-shells "
                "ghostSkin=shroud-shells skinModule=ModuleDecouplerShroud alongTrack=60m views=4 ")
        self.assertEqual(1, len(self._matches(required, case)))
        self.assertEqual([], self._matches(required, case.replace("Decoupler.1", "ShroudedDecoupler")))
        self.assertEqual([], self._matches(required, case.replace("status=ok", "status=skin-not-applied")))

    def test_pp94_wants_a_ghost_with_the_shroud_and_its_staging(self):
        required = self.pp94["expectations"]["logContracts"]["required"]
        pid = self.builder.DECOUPLER_PID
        start = "MISSIONMARK label=pp94-replay ut=423.1\n"
        built = ("ProceduralShape built part='Decoupler.2' pid=%d kind=DecouplerShroud "
                 "shroud=yes copy=#1 ms=9.1 kept=4\n" % pid)
        gone = ("[GhostPartEvents] apply family=Decoupled surface=visibility rec=0 pid=%d "
                "applied=25 skipped=0 reason=none\n" % pid)
        end = "MISSIONMARK label=pp94-replay-done ut=460.0\n"
        commit = "committree committed=true\n"
        self.assertEqual(2, len(self._matches(required, commit + start + built + gone + end)))
        self.assertEqual(1, len(self._matches(required, commit + start + gone + end)))
        self.assertEqual(1, len(self._matches(required, commit + start + built + end)))
        # A shape built before the commit is no ghost of this flight, nor is a staging after the replay.
        self.assertEqual([], self._matches(required, built + commit + start + end + gone))

    def test_pp94_stages_between_its_pictures(self):
        order = []
        for step in self.pp94["driver"]["steps"]:
            if step["cmd"] == "WarpToUT":
                order.append(float(step["args"]["ut"]))
            elif step["cmd"] in ("PartAction", "CaptureScreenshot", "InvokeRewindToLaunch"):
                order.append(step["args"].get("button") or step["args"].get("label") or "rewind")
        self.assertEqual([424.0, 440.0, "pp94-real-before", 450.0, "decouple", 454.0,
                          "pp94-real-after", 470.0, "rewind", 428.0, 440.0, "pp94-replay-before",
                          453.0, "pp94-replay-after", 460.0, "pp94-replay-apart"], order)


if __name__ == "__main__":
    unittest.main()
