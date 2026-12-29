"""The read list gate of the part ghost parity tool (``partparityread``, design Appendix I), the
``read`` command that writes it, and the committed ``harness/partparity/read-*.json``."""

import json
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import partparity as pp  # noqa: E402
import partparityread as ppr  # noqa: E402
import test_partparity as tp  # noqa: E402  (the effects case builder)
import test_partparity_gate as tg  # noqa: E402  (the case builders; its classes stay there)
from _fixture_corpus import load_toml  # noqa: E402

LINE = pp.COLOR_BLOB_FAIL_PX
A, B, C = "a--x--1", "b--x--2", "c--x--3"


def _colour(cid, lines, **kw):
    return tg._case(cid, [tg._view(color=int(LINE * lines))], **kw)


def _hole(cid, key="model/arm/lamp"):
    return tg._case(cid, structure={"missingOnGhost": [{"key": key, "mesh": "x", "rendered": True}]})


def _section(*runs, why=None):
    section, silent = ppr.build_read_section(
        [("r%d" % i, tg._manifest(sorted(r), "pp99"), r) for i, r in enumerate(runs)],
        {"*": "known"} if why is None else why, "2026-12-29T00:00:00Z")
    return section, silent


def _gate(sidecars, section, planned=None):
    manifest = tg._manifest(planned if planned is not None else sorted(sidecars), "pp99")
    verdicts = [pp.judge_case(s) for _c, s in sorted(sidecars.items())]
    return ppr.gate_read("pp99", "stock-minimal", manifest, sidecars, verdicts, section)


class ReadGateTests(unittest.TestCase):

    def setUp(self):
        self.section, _ = _section({A: _colour(A, 5), B: tg._case(B)})

    def _kinds(self, sidecars, section=None, planned=None):
        g = _gate(sidecars, section or self.section, planned)
        return tg._kinds(g.reds), tg._kinds(g.notes), tg._kinds(g.unmeasured)

    def test_the_flight_that_was_read_passes_with_its_fail_named(self):
        g = _gate({A: _colour(A, 5), B: tg._case(B)}, self.section)
        self.assertTrue(g.ok)
        self.assertEqual([ppr.NOTE_READ_FAIL], tg._kinds(g.notes))
        self.assertIn("known", g.notes[0].text())

    def test_a_fail_that_is_not_on_the_list_reds(self):
        reds, _notes, _lost = self._kinds({A: _colour(A, 5), B: _colour(B, ppr.NEW_LINES + 0.5)})
        self.assertEqual([ppr.GATE_NEW_FAIL], reds)
        # A missing mesh has no size: always a red, on a listed case too.
        for sidecars in ({A: _colour(A, 5), B: _hole(B)},
                         {A: dict(_hole(A), views=_colour(A, 5)["views"]), B: tg._case(B)}):
            self.assertEqual([ppr.GATE_NEW_FAIL], self._kinds(sidecars)[0])

    def test_a_new_fail_just_over_its_line_is_a_note(self):
        reds, notes, _lost = self._kinds({A: _colour(A, 5), B: _colour(B, 1.5)})
        self.assertEqual(([], [ppr.NOTE_JUST_OVER, ppr.NOTE_READ_FAIL]), (reds, notes))

    def test_a_listed_fail_may_move_but_not_grow_past_its_limit(self):
        self.assertEqual([], self._kinds({A: _colour(A, 14), B: tg._case(B)})[0])
        self.assertEqual([ppr.GATE_GREW], self._kinds({A: _colour(A, 16), B: tg._case(B)})[0])
        self.assertEqual((4.0, 15.0), (ppr.grow_limit(1.0), ppr.grow_limit(5.0)))

    def test_a_listed_fail_that_went_away_is_a_note(self):
        reds, notes, _lost = self._kinds({A: tg._case(A), B: tg._case(B)})
        self.assertEqual(([], [ppr.NOTE_READ_FAIL_GONE]), (reds, notes))

    def test_a_mesh_is_known_by_its_name_and_not_by_its_case(self):
        section, _ = _section({A: _hole(A, "model/arm/lamp")})
        self.assertEqual([], self._kinds({A: _hole(A, "model/arm/lamp")}, section)[0])
        self.assertEqual([ppr.GATE_NEW_FAIL], self._kinds({A: _hole(A, "model/arm/dish")}, section)[0])

    def test_a_case_that_left_the_plan_reds(self):
        self.assertEqual([pp.GATE_GONE, pp.GATE_GONE], self._kinds({B: tg._case(B)})[0])
        # Off the plan and not on the list: only the count tells.
        self.assertEqual([pp.GATE_GONE], self._kinds({A: _colour(A, 5)})[0])
        self.assertEqual([], self._kinds({A: _colour(A, 5), B: tg._case(B), C: tg._case(C)})[0])

    def test_a_case_that_could_not_be_measured_is_lost_unless_it_was_so_when_read(self):
        broken = {A: _colour(A, 5), B: tg._case(B, status="setup-fault")}
        self.assertEqual(([], [pp.GATE_UNMEASURED]), self._kinds(broken)[::2])
        self.assertEqual(([], [pp.GATE_UNMEASURED]),
                         self._kinds({A: _colour(A, 5)}, planned=[A, B])[::2])
        section, _ = _section(broken)
        self.assertEqual([B], section["notRun"])
        self.assertTrue(_gate(broken, section).ok)

    def test_a_case_an_older_flight_measured_is_not_excused(self):
        fine, broken = {B: tg._case(B)}, {B: tg._case(B, status="died-settling")}
        self.assertEqual([], _section(fine, broken)[0]["notRun"])
        self.assertEqual([B], _section(broken, broken)[0]["notRun"])
        self.assertEqual([], _section(broken, fine)[0]["notRun"])

    def test_a_crash_in_the_ghost_builder_reds(self):
        self.assertEqual([ppr.GATE_NEW_FAIL], self._kinds(
            {A: _colour(A, 5), B: tg._case(B, status=pp.SETUP_CRASHED)})[0])

    def test_a_crash_reds_on_a_case_that_could_not_be_set_up_when_read(self):
        section, _ = _section({A: _colour(A, 5), B: tg._case(B, status="setup-fault")})
        self.assertEqual([ppr.GATE_NEW_FAIL], self._kinds(
            {A: _colour(A, 5), B: tg._case(B, status=pp.SETUP_CRASHED)}, section)[0])
        # And a list cannot be written over one without saying why.
        _section_, silent = _section({A: tg._case(A), B: tg._case(B, status=pp.SETUP_CRASHED)}, why={})
        self.assertEqual([B], silent)

    def test_a_flame_that_goes_dark_on_both_sides_is_lost(self):
        def case(**kw):
            return dict(tp._fx_case(**kw)[0], caseId=A)
        lit = case()
        section, _ = _section({A: lit})
        self.assertEqual(["event:flame", "event:smoke", "start:flame", "start:smoke"],
                         section["judged"][A])
        self.assertTrue(_gate({A: lit}, section).ok)
        no_smoke = dict(tp.REAL_FX, smoke=tp.FX_DARK)
        for real, gone in ((tp.NO_FX, "event:flame, event:smoke, start:flame, start:smoke"),
                           (no_smoke, "event:smoke, start:smoke")):
            g = _gate({A: case(real=real)}, section)
            self.assertEqual(([], [pp.GATE_UNMEASURED]), (g.reds, tg._kinds(g.unmeasured)))
            self.assertIn(gone, g.unmeasured[0].text())
        # A layer that was dark when it was read owes nothing.
        self.assertTrue(_gate({A: case(real=no_smoke)}, _section({A: case(real=no_smoke)})[0]).ok)

    def test_a_wisp_in_one_view_that_an_older_flight_lacks_is_not_asked_for(self):
        def case(**kw):
            return dict(tp._fx_case(**kw)[0], caseId=A)
        lit, dark = case(), case(real=dict(tp.REAL_FX, smoke=tp.FX_DARK))
        flames = ["event:flame", "start:flame"]
        # Smoke in every view now and none before is a change (a fault that was fixed): kept.
        self.assertEqual(ppr.judged_layers(pp.judge_case(lit)), _section({A: dark}, {A: lit})[0]["judged"][A])
        wisp = dict(lit, fx=dict(lit["fx"], views=[
            on if on["layer"] == "flame" or on["view"] == "fx-far" else off
            for on, off in zip(lit["fx"]["views"], dark["fx"]["views"])]))
        self.assertEqual(ppr.judged_layers(pp.judge_case(lit)), _section({A: wisp})[0]["judged"][A])
        self.assertEqual(flames, _section({A: dark}, {A: wisp})[0]["judged"][A])
        self.assertEqual(ppr.judged_layers(pp.judge_case(lit)), _section({A: wisp}, {A: wisp})[0]["judged"][A])

    def test_an_effect_that_did_not_settle_is_lost_only_far_past_its_line(self):
        def gate(lines, listed=None):
            finding = pp.FxFinding("length", pp.VERDICT_WARN, "length", "length+", True, "lengthRatio", lines)
            real = ppr.unsettled
            ppr.unsettled = lambda _cv: {"fx:length": finding.severity}
            try:
                section, _ = _section({A: tg._case(A)})
                if listed:
                    section["fails"][A] = {"fx:length": listed}
                return tg._kinds(_gate({A: tg._case(A)}, section).unmeasured)
            finally:
                ppr.unsettled = real
        self.assertEqual([], gate(ppr.UNSETTLED_LINES))
        self.assertEqual([pp.GATE_UNMEASURED], gate(ppr.UNSETTLED_LINES + 0.1))
        self.assertEqual([], gate(8.0, listed=3.0))

    def test_a_broken_list_does_not_validate(self):
        def errors(**kw):
            doc = {"schema": ppr.READ_SCHEMA, "profile": "p", "labels": {"pp99": dict(self.section, **kw)}}
            return ppr.validate_read(doc, "p")
        self.assertEqual([], errors())
        for kw in ({"runs": 5}, {"runs": []}, {"notRun": [[B]]}, {"judged": None}, {"judged": {A: "x"}},
                   {"fails": {A: {pp.GROUP_COLOR: None}}}, {"fails": {A: {}}}, {"cases": 0}):
            self.assertTrue(errors(**kw), kw)

    def test_a_listed_fail_without_a_size_does_not_cover_one_with_a_size(self):
        section = dict(self.section, fails={A: {pp.GROUP_COLOR: None}})
        self.assertEqual([ppr.GATE_NEW_FAIL], self._kinds({A: _colour(A, 5), B: tg._case(B)}, section)[0])

    def test_the_newest_flight_says_what_fails_and_an_older_one_only_how_far(self):
        section, _ = _section({A: _colour(A, 7), B: _colour(B, 9)}, {A: _colour(A, 5), B: tg._case(B)})
        self.assertEqual([A], sorted(section["fails"]))
        self.assertEqual([7.0], list(section["fails"][A].values()))

    def test_a_fail_without_a_reason_is_named_and_does_not_validate(self):
        section, silent = _section({A: _colour(A, 5)}, why={"b--*": "other"})
        self.assertEqual([A], silent)
        doc = {"schema": ppr.READ_SCHEMA, "profile": "p", "labels": {"pp99": section}}
        self.assertTrue(any("no reason" in e for e in ppr.validate_read(doc, "p")))
        self.assertEqual([], ppr.validate_read(dict(doc, labels={"pp99": self.section}), "p"))
        self.assertTrue(ppr.validate_read(doc, "q"))
        self.assertTrue(ppr.validate_read(dict(doc, schema="x"), "p"))
        self.assertTrue(ppr.validate_read([]))

    def test_the_longest_matching_pattern_gives_the_reason(self):
        why = {"a--*": "wide", "a--x--*": "narrow"}
        self.assertEqual("narrow", ppr._reason(why, A))
        self.assertEqual("own", ppr._reason(dict(why, **{A: "own"}), A))


class ReadSweepTests(tg.EvaluateSweepGateTests):
    """``evaluate_sweep`` with a read list in place of a baseline section."""

    def _read_of(self, sweep):
        section, _ = ppr.build_read_section([("r", sweep.manifest, sweep.sidecars)], {"*": "known"}, "")
        return section

    def test_armed_the_read_list_stands_in_for_a_missing_baseline(self):
        clean = self._sweep(parts=2)
        listed = self._read_of(clean)
        res = self._eval(clean, True, pp.GateInput("p", None, read=listed))
        self.assertEqual(pp.STATUS_PASS, res.status)
        self.assertIn("readList=", pp.format_summary(pp.combine([res], True)))
        ids = sorted(c for c in clean.sidecars if c not in pp.ALL_CONTROL_IDS)
        clean.sidecars[ids[0]]["structure"]["missingOnGhost"] = [{"key": "m", "mesh": "x", "rendered": True}]
        self.assertEqual(pp.STATUS_FAIL, self._eval(clean, True, pp.GateInput("p", None, read=listed)).status)
        self.assertEqual(pp.STATUS_PASS, self._eval(
            clean, True, pp.GateInput("p", None, read=self._read_of(clean))).status)

    def test_armed_with_neither_file_reds(self):
        res = self._eval(self._sweep(parts=2), True, pp.GateInput("p", None))
        self.assertEqual(pp.STATUS_FAIL, res.status)


class ReadToolTests(tg.BaselineToolTests):

    def test_read_wants_a_reason_for_each_fail_then_writes_and_checks(self):
        d = self._sweep_dir("r1", {A: _colour(A, 5), B: tg._case(B)}, label="pp99")
        path = os.path.join(self.base_dir, "read-stock-minimal.json")
        rc, out, _err = self._run("read", "--label", "pp99", d)
        self.assertEqual(tg.ppb.EXIT_UNACCEPTED, rc)
        self.assertIn(A, out)
        self.assertFalse(os.path.exists(path))
        rc, _out, err = self._run("read", "--label", "pp99", "--why", "a--*=a seam", d)
        self.assertEqual(0, rc, err)
        with open(path, encoding="utf-8") as fh:
            text = fh.read()
        doc = json.loads(text)
        self.assertEqual([], ppr.validate_read(doc, "stock-minimal"))
        self.assertEqual(tg.ppb.render_read(doc), text)
        self.assertEqual({"a--*": "a seam"}, doc["labels"]["pp99"]["why"])
        self.assertEqual(0, self._run("check", d)[0])
        worse = self._sweep_dir("r2", {A: _colour(A, 5), B: _hole(B)}, label="pp99")
        rc, out, _err = self._run("check", worse)
        self.assertEqual(tg.ppb.EXIT_RED, rc)
        self.assertIn("RED  new-fail b--x--2", out)
        # The next pin keeps the reasons the section already has, and other labels.
        other = self._sweep_dir("o1", {C: tg._case(C)}, label="pp98")
        self.assertEqual(0, self._run("read", "--label", "pp98", other)[0])
        self.assertEqual(0, self._run("read", "--label", "pp99", "--why", "b--*=no lamp", worse)[0])
        with open(path, encoding="utf-8") as fh:
            doc = json.load(fh)
        self.assertEqual(["pp98", "pp99"], sorted(doc["labels"]))
        self.assertEqual({"a--*": "a seam", "b--*": "no lamp"}, doc["labels"]["pp99"]["why"])

    def test_read_refuses_what_write_refuses(self):
        d = self._sweep_dir("r1", {A: tg._case(A)}, label="pp99", complete=False)
        self.assertEqual(tg.ppb.EXIT_USAGE, self._run("read", "--label", "pp99", d)[0])
        self.assertEqual(tg.ppb.EXIT_USAGE, self._run("read", "--label", "pp98", d)[0])
        self.assertEqual(tg.ppb.EXIT_USAGE, self._run("read", "--label", "pp99", "--why", "a--*", d)[0])


# Only the shared set-up of the two parent classes is wanted here, not their cells again.
for _cls, _base in ((ReadSweepTests, tg.EvaluateSweepGateTests), (ReadToolTests, tg.BaselineToolTests)):
    for _name in [n for n in vars(_base) if n.startswith("test_")]:
        setattr(_cls, _name, None)


class CommittedReadListTests(unittest.TestCase):

    def _docs(self):
        out = {}
        for name in sorted(os.listdir(tg.COMMITTED_DIR)):
            if name.startswith("read-") and name.endswith(".json"):
                with open(os.path.join(tg.COMMITTED_DIR, name), encoding="utf-8") as fh:
                    out[name] = fh.read()
        return out

    def test_every_read_list_validates_and_is_rendered_canonically(self):
        docs = self._docs()
        self.assertTrue(docs)
        for name, text in docs.items():
            with self.subTest(name):
                doc = json.loads(text)
                self.assertEqual([], ppr.validate_read(doc, name[len("read-"):-len(".json")]))
                self.assertEqual(tg.ppb.render_read(doc), text)

    def test_every_listed_label_is_swept_on_its_profile_and_has_no_bands(self):
        swept = set()
        for name in sorted(os.listdir(tg.SCENARIOS)):
            if name.startswith("PP-"):
                spec = load_toml(os.path.join(tg.SCENARIOS, name))
                swept.update((spec.get("instanceProfile"), label) for label in pp.sweep_labels(spec))
        for name, text in self._docs().items():
            doc = json.loads(text)
            base = tg.ppb.load_baseline(tg.COMMITTED_DIR, doc["profile"])
            for label in doc["labels"]:
                self.assertIn((doc["profile"], label), swept)
                self.assertNotIn(label, (base or {}).get("labels") or {})


if __name__ == "__main__":
    unittest.main()
