"""Drift and shape gates for the `docked-pair-one-key-lko` fixture (DKN-9's host), derived from
`bdock-second-dock-recorded` by `harness/tools/build_docked_pair_one_key_lko.py`."""
import os
import re
import sys
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS = os.path.join(HARNESS_ROOT, "tools")
if TOOLS not in sys.path:
    sys.path.insert(0, TOOLS)

import build_docked_pair_one_key_lko as b  # noqa: E402


class DockedPairOneKeyTests(unittest.TestCase):

    def setUp(self):
        self.text = b.sat._text(b.LEAF)
        s, e = b.docked_span(self.text)
        self.vessel = self.text[s:e]
        self.parts = b.sat.parts_of(self.vessel)

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], b.check())

    def test_the_key_holds_the_decoupler_then_the_undock_and_nothing_else(self):
        bound = [(i, a) for i, p in enumerate(self.parts)
                 for a in re.findall(r"\n\t{6}(\w+)\n\t{6}\{\n\t{7}actionGroup = [^\n]*Custom01", p)]
        self.assertEqual([(2, "DecoupleAction"), (28, "UndockAction")], bound)
        self.assertNotIn("Custom01 = True", self.vessel)

    def test_the_two_cuts_leave_a_pod_a_dead_stage_and_a_whole_ship(self):
        def below(index):
            out = {index}
            for i, p in enumerate(self.parts):
                if i and int(b.sat.field(p, "parent")) in out:
                    out.add(i)
            return out
        stage, ship = below(2), below(28)
        self.assertFalse(stage & ship)
        self.assertFalse(any("name = ModuleCommand" in self.parts[i] for i in stage))
        self.assertIn("name = ModuleCommand", self.parts[29])
        self.assertIn(29, ship)
        self.assertNotIn(0, stage | ship)

    def test_the_docked_pair_is_the_active_ship_and_the_save_holds_no_recording(self):
        flight = self.text[self.text.index("\n\tFLIGHTSTATE\n"):]
        active = int(re.search(r"\n\t\tactiveVessel = (\d+)\n", flight).group(1))
        pids = re.findall(r"\n\t\tVESSEL\n\t\t\{\n\t\t\tpid = [^\n]*\n\t\t\tpersistentId = (\d+)", flight)
        self.assertEqual(str(b.DOCKED_PID), pids[active])
        self.assertNotIn("RECORDING_TREE", self.text)
        self.assertEqual(1, self.text.count("vesselName = " + b.LEAVING_NAME))


if __name__ == "__main__":
    unittest.main()
