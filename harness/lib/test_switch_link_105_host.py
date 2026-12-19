"""Fixture gate for `fw24-switch-link-105`, the host of `SWL-2-saved-by-105-crewed-ship-link-left`.

WHAT THIS FILE GUARDS. The harness fixture is the produced save of FW-24's red run
`2026-12-16_2332` (a 1.0.5-shaped build), harvested `--keep-parsek`. The xUnit fixture
`Source/Parsek.Tests/Fixtures/SwitchLink105/fw24` is the same save cut to its
ParsekScenario node and recording sidecars, and the C# tests of the switch link repair
(`SplitRuleV4JudgmentTests.SwitchLinkLoad`) pin what the load does with it. SWL-2's log
contract names that save's ids and expects the same answer in game, so the two copies
must stay one save: the ParsekScenario node equal except the one `rewindSave` hint the
harvest clears (its payload, `Parsek/Saves`, is never committed), and the six sidecars
byte-identical. A re-cut of either side reds here instead of flying a lane against a
save the xUnit tests no longer describe.

It reads OUTSIDE `harness/` (the xUnit fixture), like `test_career_earned_pad.py`.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import os
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
_REPO = os.path.dirname(_HARNESS)

HOST_DIR = os.path.join(_HARNESS, "fixtures", "saves", "fw24-switch-link-105")
XUNIT_DIR = os.path.join(_REPO, "Source", "Parsek.Tests", "Fixtures", "SwitchLink105", "fw24")

FIRST = "0e4b065b576947f0925ddeb79f447bd7"
SECOND = "5e01fa79-3ba5-46b4-9535-4a47359e479c"
SIDECARS = tuple(rec + suffix for rec in (FIRST, SECOND)
                 for suffix in (".prec", "_vessel.craft", "_ghost.craft"))


def _lines(path):
    with open(path, "r", encoding="utf-8", newline="") as fh:
        return [l.rstrip("\r") for l in fh.read().split("\n")]


def parsek_scenario_node(lines):
    """The `SCENARIO { name = ParsekScenario ... }` node's lines, brace-walked; None when absent."""
    for i, line in enumerate(lines):
        if line.strip() != "SCENARIO" or i + 2 >= len(lines):
            continue
        if lines[i + 2].strip() != "name = ParsekScenario":
            continue
        depth = 0
        for j in range(i + 1, len(lines)):
            s = lines[j].strip()
            if s == "{":
                depth += 1
            elif s == "}":
                depth -= 1
                if depth == 0:
                    return lines[i:j + 1]
        return None
    return None


class SwitchLink105HostSyncTests(unittest.TestCase):

    def test_the_parsek_node_is_the_xunit_save_but_the_cleared_rewind_hint(self):
        host = parsek_scenario_node(_lines(os.path.join(HOST_DIR, "persistent.sfs")))
        cut = parsek_scenario_node(_lines(os.path.join(XUNIT_DIR, "persistent.sfs")))
        self.assertIsNotNone(host, "the host lost its ParsekScenario node")
        self.assertIsNotNone(cut, "the xUnit fixture lost its ParsekScenario node")
        self.assertEqual(len(cut), len(host), "the two ParsekScenario nodes differ in length")
        diffs = [(i, c.strip(), h.strip()) for i, (c, h) in enumerate(zip(cut, host)) if c != h]
        self.assertEqual(1, len(diffs), "expected exactly the cleared rewind hint: %r" % diffs[:5])
        _, cut_line, host_line = diffs[0]
        self.assertTrue(cut_line.startswith("rewindSave = parsek_rw_"), cut_line)
        self.assertEqual("rewindSave =", host_line)

    def test_the_sidecars_are_byte_identical(self):
        for name in SIDECARS:
            with self.subTest(sidecar=name):
                with open(os.path.join(HOST_DIR, "Parsek", "Recordings", name), "rb") as fh:
                    host = fh.read()
                with open(os.path.join(XUNIT_DIR, "Parsek", "Recordings", name), "rb") as fh:
                    cut = fh.read()
                self.assertEqual(cut, host)

    def test_the_first_recording_still_has_no_switch_link(self):
        # The 1.0.5 shape SWL-2 exists for: A carries no childBranchPointId, and the switch
        # continuation names A as its only parent and B as its child.
        node = parsek_scenario_node(_lines(os.path.join(HOST_DIR, "persistent.sfs")))
        text = "\n".join(node)
        rec_a = text.split("recordingId = " + FIRST, 1)[1].split("recordingId = ", 1)[0]
        self.assertNotIn("childBranchPointId", rec_a)
        self.assertIn("parsekWrittenBy = 1.0.5.0", text)
        bp = text.split("BRANCH_POINT", 1)[1]
        self.assertIn("type = 8", bp)
        self.assertIn("parentId = " + FIRST, bp)
        self.assertIn("childId = " + SECOND, bp)


if __name__ == "__main__":
    unittest.main()
