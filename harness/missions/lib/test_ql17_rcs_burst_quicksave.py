"""Unit cells for the QL-17 lane (mission `ql17_rcs_burst_quicksave`).

Guards the machine's ways of being silently wrong:
  1. releasing the translation before the quicksave (the save would hold a closed
     burst and the lane would prove nothing);
  2. advancing on another command's seam answer, or on none;
  3. treating a vessel loss as anything but a failure;
  4. a schema / params / shell drift (every param the machine reads must be a key
     the schema declares, derived by an AST walk, not a hand-copied list).

NO krpc, NO KSP, NO network.
"""

import ast
import os
import sys
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)
if _MISSIONS not in sys.path:
    sys.path.insert(0, _MISSIONS)
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import mlib  # noqa: E402

SCHEMA = os.path.join(_MISSIONS, "ql17_rcs_burst_quicksave.schema.toml")


def params(**kw):
    base = {"startSettleSeconds": 2, "burstSeconds": 2, "releaseSeconds": 1,
            "seamTimeoutSeconds": 30}
    base.update(kw)
    return mlib.rcsq_params_from_dict(base)


def snap(ut, **kw):
    return mlib.TelemetrySnapshot(ut=ut, **kw)


def kinds(actions):
    return [a.kind for a in actions]


def run_to_save(st, t0=100.0):
    st, acts = mlib.rcsq_decide(st, snap(t0))
    assert acts == []
    st, acts = mlib.rcsq_decide(st, snap(t0 + 2.0))
    assert st.phase == mlib.RCSQ_BURN, st.phase
    st, acts = mlib.rcsq_decide(st, snap(t0 + 4.0))
    assert st.phase == mlib.RCSQ_SAVE, st.phase
    return st, acts


class BurstTests(unittest.TestCase):
    def test_settle_then_rcs_on_and_translation_held(self):
        st = mlib.rcsq_initial_state(params())
        st, acts = mlib.rcsq_decide(st, snap(100.0))
        self.assertEqual([], acts)
        st, acts = mlib.rcsq_decide(st, snap(101.0))
        self.assertEqual([], acts)
        st, acts = mlib.rcsq_decide(st, snap(102.0))
        self.assertEqual([mlib.ACTION_SET_RCS, mlib.ACTION_SET_TRANSLATION], kinds(acts))
        self.assertEqual(1.0, acts[0].value)
        self.assertEqual((1.0, 0.0, 0.0), acts[1].translation)
        self.assertEqual(102.0, st.burn_ut)

    def test_save_is_issued_mid_burst_without_releasing(self):
        st, acts = run_to_save(mlib.rcsq_initial_state(params()))
        self.assertEqual([mlib.ACTION_PARSEK_SEAM_COMMAND], kinds(acts))
        self.assertEqual("SaveGame", acts[0].seam_verb)
        self.assertEqual((("name", "quicksave"),), acts[0].seam_args)
        self.assertEqual(mlib.RCSQ_TAG_SAVE, acts[0].seam_tag)
        # Nothing touched the translation on the save frame.
        self.assertNotIn(mlib.ACTION_SET_TRANSLATION, kinds(acts))

    def test_burst_not_cut_short(self):
        st = mlib.rcsq_initial_state(params(burstSeconds=3))
        st, _ = mlib.rcsq_decide(st, snap(100.0))
        st, _ = mlib.rcsq_decide(st, snap(102.0))
        st, acts = mlib.rcsq_decide(st, snap(104.9))
        self.assertEqual(mlib.RCSQ_BURN, st.phase)
        self.assertEqual([], acts)

    def test_ok_releases_then_done(self):
        st, _ = run_to_save(mlib.rcsq_initial_state(params()))
        st, acts = mlib.rcsq_decide(st, snap(104.5, seam_command_tag=mlib.RCSQ_TAG_SAVE,
                                              seam_command_result="OK"))
        self.assertEqual(mlib.RCSQ_RELEASE, st.phase)
        self.assertEqual([mlib.ACTION_SET_TRANSLATION], kinds(acts))
        self.assertEqual(mlib.ZERO_TRANSLATION, acts[0].translation)
        st, acts = mlib.rcsq_decide(st, snap(105.6))
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict)
        out = {a.name: a.met for a in mlib.evaluate_rcsq_assertions([], st.params, st)}
        self.assertEqual({"savedMidBurst": True, "released": True}, out)

    def test_done_is_idempotent(self):
        st, _ = run_to_save(mlib.rcsq_initial_state(params()))
        st, _ = mlib.rcsq_decide(st, snap(104.5, seam_command_tag=mlib.RCSQ_TAG_SAVE,
                                           seam_command_result="OK"))
        st, _ = mlib.rcsq_decide(st, snap(106.0))
        st2, acts = mlib.rcsq_decide(st, snap(107.0))
        self.assertIs(st, st2)
        self.assertEqual([], acts)


class SeamGateTests(unittest.TestCase):
    def test_another_commands_ok_does_not_advance(self):
        st, _ = run_to_save(mlib.rcsq_initial_state(params()))
        st, acts = mlib.rcsq_decide(st, snap(104.5, seam_command_tag="other",
                                              seam_command_result="OK"))
        self.assertEqual(mlib.RCSQ_SAVE, st.phase)
        self.assertEqual([], acts)

    def test_error_answer_flakes_and_releases(self):
        st, _ = run_to_save(mlib.rcsq_initial_state(params()))
        st, acts = mlib.rcsq_decide(st, snap(104.5, seam_command_tag=mlib.RCSQ_TAG_SAVE,
                                              seam_command_result="ERROR"))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertEqual(mlib.RCSQ_SAVE, st.flake_phase)
        self.assertIn("SaveGame quicksave answered ERROR", st.flake_reason)
        self.assertEqual([mlib.ACTION_SET_TRANSLATION], kinds(acts))
        out = {a.name: a.met for a in mlib.evaluate_rcsq_assertions([], st.params, st)}
        self.assertFalse(out["savedMidBurst"])

    def test_no_answer_flakes_by_name_after_the_timeout(self):
        st, _ = run_to_save(mlib.rcsq_initial_state(params(seamTimeoutSeconds=10)))
        st, _ = mlib.rcsq_decide(st, snap(110.0))
        self.assertFalse(st.done)
        st, acts = mlib.rcsq_decide(st, snap(114.5))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn("never answered", st.flake_reason)
        self.assertEqual([mlib.ACTION_SET_TRANSLATION], kinds(acts))

    def test_vessel_loss_is_an_assert_fail(self):
        st, _ = run_to_save(mlib.rcsq_initial_state(params()))
        st, acts = mlib.rcsq_decide(st, snap(104.5, vessel_lost=True))
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn("vessel-lost in phase SAVE", st.loss_reason)
        self.assertEqual([mlib.ACTION_SET_TRANSLATION], kinds(acts))

    def test_unfinished_machine_fails_both_rows(self):
        st = mlib.rcsq_initial_state(params())
        out = {a.name: a.met for a in mlib.evaluate_rcsq_assertions([], st.params, st)}
        self.assertEqual({"savedMidBurst": False, "released": False}, out)


class ParamsTests(unittest.TestCase):
    def test_defaults(self):
        p = mlib.rcsq_params_from_dict({})
        self.assertEqual("quicksave", p.save_name)
        self.assertEqual((1.0, 0.0, 0.0), p.translation)

    def test_translation_is_clamped_and_a_bad_one_falls_back(self):
        self.assertEqual((1.0, -1.0, 0.5),
                         mlib.rcsq_params_from_dict({"translation": [3, -2, 0.5]}).translation)
        self.assertEqual((1.0, 0.0, 0.0),
                         mlib.rcsq_params_from_dict({"translation": [1, 2]}).translation)
        self.assertEqual((1.0, 0.0, 0.0),
                         mlib.rcsq_params_from_dict({"translation": ["x", 0, 0]}).translation)


class SchemaSyncTests(unittest.TestCase):
    def test_every_param_the_machine_reads_is_declared(self):
        with open(SCHEMA, "rb") as fh:
            declared = set(tomllib.load(fh)["params"])
        with open(os.path.join(_HERE, "mlib.py"), encoding="utf-8") as fh:
            tree = ast.parse(fh.read())
        fn = next(n for n in ast.walk(tree)
                  if isinstance(n, ast.FunctionDef) and n.name == "rcsq_params_from_dict")
        read = set()
        for node in ast.walk(fn):
            if (isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute)
                    and node.func.attr == "get" and node.args
                    and isinstance(node.args[0], ast.Constant)):
                read.add(node.args[0].value)
        self.assertTrue(read)
        self.assertEqual(set(), read - declared)
        self.assertEqual(set(), declared - read)


if __name__ == "__main__":
    unittest.main()
