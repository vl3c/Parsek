"""Fixture + spec gates for `eva2-lko-contract-done` and `L15-resolved-contract-deadline-passes`.

The fixture is FW-22's host plus one ledger sidecar whose contract deadline must sit
inside the crossing window FW-22 measured after its Rewind-to-Launch reload, and the
spec must keep flying FW-22's numbers or that window no longer holds. Both facts are
invisible from the bytes, so each is a cell here.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import re
import unittest

from _fixture_corpus import load_toml

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
_REPO = os.path.dirname(_HARNESS)

FIXTURE_DIR = os.path.join(_HARNESS, "fixtures", "saves", "eva2-lko-contract-done")
FIXTURE_SFS = os.path.join(FIXTURE_DIR, "persistent.sfs")
FIXTURE_LEDGER = os.path.join(FIXTURE_DIR, "Parsek", "GameState", "ledger.pgld")
FIXTURE_META = os.path.join(FIXTURE_DIR, "persistent.loadmeta")
DONOR_DIR = os.path.join(_HARNESS, "fixtures", "saves", "eva2-lko-crewed")
DONOR_SFS = os.path.join(DONOR_DIR, "persistent.sfs")
DONOR_META = os.path.join(DONOR_DIR, "persistent.loadmeta")
SPEC_PATH = os.path.join(_HARNESS, "scenarios", "L15-resolved-contract-deadline-passes.toml")
FW22_PATH = os.path.join(_HARNESS, "scenarios", "FW-22-watch-coasts-to-later-recording.toml")
RECALC_CS = os.path.join(_REPO, "Source", "Parsek", "GameActions",
                         "LedgerOrchestrator.Recalculate.cs")
CONTRACTS_CS = os.path.join(_REPO, "Source", "Parsek", "GameActions", "ContractsModule.cs")


def _load_builder():
    path = os.path.join(_HARNESS, "tools", "build_eva2_lko_contract_done.py")
    spec = importlib.util.spec_from_file_location("build_eva2_lko_contract_done", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _read_bytes(path):
    with open(path, "rb") as fh:
        return fh.read()


def _spec(path):
    return load_toml(path)


class Eva2LkoContractDoneFixtureDriftTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()

    def test_the_committed_fixture_satisfies_every_post_condition(self):
        b = self.builder
        self.assertEqual([], b.verify(b.read_lines(FIXTURE_SFS), b.read_lines(DONOR_SFS),
                                      b.read_lines(FIXTURE_LEDGER)))

    def test_the_save_is_a_byte_identical_rebuild_of_the_current_donor(self):
        b = self.builder
        rebuilt = b.NEWLINE.join(b.build(b.read_lines(DONOR_SFS), b.TITLE)).encode("utf-8")
        self.assertEqual(_read_bytes(FIXTURE_SFS), rebuilt,
                         "eva2-lko-contract-done has drifted from what "
                         "build_eva2_lko_contract_done.py produces from the current "
                         "eva2-lko-crewed; re-run the builder and commit")

    def test_the_ledger_is_byte_identical_to_the_recipe(self):
        b = self.builder
        self.assertEqual(_read_bytes(FIXTURE_LEDGER),
                         b.NEWLINE.join(b.LEDGER_LINES).encode("utf-8"))

    def test_the_loadmeta_is_the_donors(self):
        self.assertEqual(_read_bytes(DONOR_META), _read_bytes(FIXTURE_META))


class L15SpecFixtureSyncTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.spec = _spec(SPEC_PATH)
        cls.fw22 = _spec(FW22_PATH)
        cls.required = cls.spec["expectations"]["logContracts"]["required"]
        cls.forbidden = cls.spec["expectations"]["logContracts"]["forbidden"]

    def test_the_spec_flies_this_fixture(self):
        self.assertEqual("fixtures/saves/eva2-lko-contract-done",
                         self.spec["fixture"]["saveTemplate"])

    def test_the_flight_is_fw22s_prefix_up_to_the_first_crossing(self):
        # The window the deadline is sized against was measured on FW-22's numbers:
        # the WarpToUT targets and rates of the shared prefix must stay FW-22's.
        def warps(steps):
            return [(s["args"]["ut"], s["args"]["maxRate"])
                    for s in steps if s["cmd"] == "WarpToUT"]
        mine = warps(self.spec["driver"]["steps"])
        theirs = warps(self.fw22["driver"]["steps"])
        # One difference: FW-22 waits to 428 at 5x. L15 waits at 1x, because leaving a warp
        # runs the crossing walk and the required window would start after the crew rows.
        self.assertEqual([("428", "5") if w == ("428", "1") else w for w in mine],
                         theirs[:len(mine)])
        self.assertIn(("428", "1"), mine)
        self.assertEqual("1150", mine[-1][0])

    def test_the_deadline_is_inside_the_crossing_the_spec_requires(self):
        b = self.builder
        deadline = float(b.DEADLINE_UT)
        last_target = float([s for s in self.spec["driver"]["steps"]
                             if s["cmd"] == "WarpToUT"][-1]["args"]["ut"])
        self.assertLess(deadline, last_target)
        self.assertLess(float(b.COMPLETE_UT), deadline)
        self.assertLess(deadline, 1199.0, "B's crew rows (about 1199.9) must stay ahead")

    def test_the_contract_guid_in_the_patterns_is_the_fixtures(self):
        guid = self.builder.CONTRACT_GUID
        self.assertTrue(any(guid in r for r in self.required))
        for r in self.required + self.forbidden:
            for found in re.findall(r"contractId='([0-9a-f-]{36})'", r):
                self.assertEqual(guid, found, r)

    def _sample(self, path, start, *pieces):
        with open(path, encoding="utf-8") as fh:
            src = fh.read()
        self.assertIn(start, src, "literal moved in %s" % os.path.basename(path))
        for piece in pieces:
            self.assertIn(piece, src)

    def test_the_crossing_pattern_matches_a_line_built_from_the_csharp_literal(self):
        lit_pass = "passed, crew assignments only"
        lit_note = " (deadlines of contracts resolved before the stretch read as nothing due: "
        self._sample(RECALC_CS, "\"Flight clock crossing: window=(\"", lit_pass, lit_note,
                     "\"recalculates for: \"")
        line = ("[LOG 1] [Parsek][VERBOSE][LedgerOrchestrator] Flight clock crossing: "
                "window=(408.91341644277952, 1147.5174154662016] " + lit_pass + lit_note + "1)")
        text = ("MISSIONMARK label=l15-crossing-start ut=428\n" + line +
                "\nMISSIONMARK label=l15-crossing-done ut=1150\n")
        claim = [r for r in self.required if "nothing due" in r]
        self.assertEqual(1, len(claim))
        self.assertRegex(text, claim[0])
        self.assertNotRegex(text.replace("due: 1)", "due: 2)"), claim[0])
        deadline = [r for r in self.forbidden if "recalculates for: contract deadline" in r]
        self.assertEqual(1, len(deadline))
        self.assertRegex("Flight clock crossing: window=(408.9, 1147.5] recalculates for: "
                         "contract deadline", deadline[0])
        self.assertNotRegex(line, deadline[0])

    def test_the_contract_patterns_match_lines_built_from_the_csharp_literals(self):
        self._sample(CONTRACTS_CS, "private const string Tag = \"Contracts\";",
                     "$\"Accept: contractId='{id}' type='{action.ContractType}' \"",
                     "$\"Complete: contractId='{id}' effective=true, \"",
                     "$\"fundsReward={action.FundsReward} repReward={action.RepReward} \"",
                     "$\"scienceReward={action.ScienceReward}\"",
                     "PrePass: injected synthetic ContractFail for contractId='",
                     "DeadlineExpired: contractId='",
                     "Implausible contract deadline IGNORED")
        guid = self.builder.CONTRACT_GUID
        text = ("[Parsek][VERBOSE][Contracts] Accept: contractId='%s' type='PartTest' title='t' "
                "advance=0 activeSlots=1/2\n"
                "[Parsek][VERBOSE][Contracts] Complete: contractId='%s' effective=true, "
                "fundsReward=0 repReward=0 scienceReward=0\n" % (guid, guid))
        for r in self.required:
            if "Contracts" in r:
                self.assertRegex(text, r)
        for r in self.forbidden:
            self.assertNotRegex(text, r)


if __name__ == "__main__":
    unittest.main()
