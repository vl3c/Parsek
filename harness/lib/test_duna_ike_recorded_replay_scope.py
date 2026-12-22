"""Drift gates for `duna-ike-recorded-replay-scope` (the DUP-1 host).

DERIVED from `duna-ike-recorded` by `harness/tools/build_duna_ike_recorded_replay_scope.py`
(read its docstring for why): the source plus one `PLAYBACK_REPLAY_SCOPE` node latching the
DD1 chain head into replay scope, so its completion fires past the chain end on a Cold load.
These cells keep the derivation mechanical and re-check, from the committed bytes, the facts
DUP-1 relies on: the latch names exactly the head, the head is chain index 0 of a two-piece
chain and still carries its vessel snapshot, and DUP-1 names this fixture and that recording.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_duna_ike_recorded_replay_scope.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
DUP1 = os.path.join(HARNESS_ROOT, "scenarios", "DUP-1-chain-head-no-spawn-after-f9.toml")
HEAD_ID = "311d98e32547491e8dd37aec2526d25d"
TIP_ID = "0efa81dfa23641869f760671ee9bf152"


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_duna_ike_recorded_replay_scope", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _text(leaf):
    with open(os.path.join(SAVES, leaf, "persistent.sfs"), encoding="utf-8") as fh:
        return fh.read()


def _recording_block(text, rec_id):
    for m in re.finditer(r"\n(\t+)RECORDING\n\1\{\n(.*?)\n\1\}", text, re.S):
        if re.search(r"\n\t+recordingId = " + re.escape(rec_id) + r"\n", "\n" + m.group(2) + "\n"):
            return m.group(2)
    raise AssertionError("recording %s not found" % rec_id)


def _value(block, key):
    m = re.search(r"(?:^|\n)\t+" + re.escape(key) + r" = ([^\n]*)", block)
    return m.group(1) if m else None


class DunaIkeReplayScopeFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.derived = _text(cls.builder.TARGET)
        cls.source = _text(cls.builder.SOURCE)

    def test_the_committed_fixture_matches_a_fresh_derivation(self):
        self.assertEqual([], self.builder.check())

    def test_the_latch_names_exactly_the_chain_head(self):
        nodes = re.findall(r"PLAYBACK_REPLAY_SCOPE\n\t*\{\n(.*?)\n\t*\}", self.derived, re.S)
        self.assertEqual(1, len(nodes))
        values = re.findall(r"inScope = (\S+)", nodes[0])
        self.assertEqual([HEAD_ID], values)
        self.assertNotIn("PLAYBACK_REPLAY_SCOPE", self.source)

    def test_only_the_latch_differs_from_the_source(self):
        latch = self.builder.LATCH_NODE
        self.assertEqual(self.source, self.derived.replace(latch, "", 1))

    def test_the_head_is_index_zero_of_the_tips_chain(self):
        head = _recording_block(self.derived, HEAD_ID)
        tip = _recording_block(self.derived, TIP_ID)
        self.assertEqual("0", _value(head, "chainIndex"))
        self.assertEqual("1", _value(tip, "chainIndex"))
        self.assertIsNotNone(_value(head, "chainId"))
        self.assertEqual(_value(head, "chainId"), _value(tip, "chainId"))

    def test_the_head_still_carries_its_vessel_snapshot(self):
        path = os.path.join(SAVES, self.builder.TARGET, "Parsek", "Recordings",
                            HEAD_ID + "_vessel.craft")
        self.assertTrue(os.path.isfile(path), path)

    def test_dup1_names_this_fixture_and_the_head(self):
        with open(DUP1, "rb") as fh:
            spec = tomllib.load(fh)
        self.assertEqual("fixtures/saves/" + self.builder.TARGET, spec["fixture"]["saveTemplate"])
        required = spec["expectations"]["logContracts"]["required"]
        self.assertTrue(any(HEAD_ID in r for r in required), required)


if __name__ == "__main__":
    unittest.main()
