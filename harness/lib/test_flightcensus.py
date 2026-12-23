"""flightcensus.py: the [GhostCensus] parser, the [expectations.flightCensus] surface, its
wiring into hlib, and the producer literals the parser keys on."""

import copy
import os
import re
import sys
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import _fixture_corpus as corpus  # noqa: E402
import flightcensus as fc  # noqa: E402
import hlib  # noqa: E402

REPO = os.path.dirname(os.path.dirname(_HERE))
SCENARIOS_DIR = os.path.join(REPO, "harness", "scenarios")
GHOST_DIR = os.path.join(REPO, "Source", "Parsek", "Ghost")

HEAD = "[LOG 01:02:03.456] [Parsek][INFO][GhostCensus] "


def name(idx, rec, vessel, debris=False):
    return HEAD + "name idx=%d rec=%s recId=%s debris=%s vessel=%s" % (
        idx, rec[:8], rec, "T" if debris else "F", vessel)


def line(rows, ut="100.0", why="change"):
    counts = {s: sum(1 for r in rows if r.split(":")[2] == s) for s in fc.STATES}
    expected = sum(n for s, n in counts.items() if s != "extra")
    return HEAD + ("ut=%s warp=1 why=%s expected=%d drawn=%d hidden=%d skipped=%d pending=%d "
                   "missing=%d extra=%d rows=%s" % (
                       ut, why, expected, counts["drawn"], counts["hidden"], counts["skipped"],
                       counts["pending"], counts["missing"], counts["extra"],
                       ";".join(rows) or "-"))


def facets(*lines):
    snap = fc.parse_flight_census("\n".join(lines))
    return fc.observed_flight_census_facets(snap)[fc.FLIGHT_CENSUS_BLOCK]


def judge(block, *lines):
    return fc.evaluate_flight_census(
        {fc.FLIGHT_CENSUS_BLOCK: block}, fc.parse_flight_census("\n".join(lines)))


NAMES = (name(0, "coreaaaa0001", "Kerbal X: the 2nd; new"),
         name(1, "boosterb0002", "Kerbal X Debris", True),
         name(2, "boosterc0003", "Kerbal X Debris", True))
HEALTHY = NAMES + (
    line(["0:coreaaaa:drawn:30/30/32", "1:boosterb:pending:-", "2:boosterc:hidden:-:distance"]),
    line(["0:coreaaaa:drawn:28/28/32", "1:boosterb:drawn:4/4/4x2", "2:boosterc:extra:4/4/4"], "101.0"),
    line(["0:coreaaaa:drawn:28/28/32", "1:boosterb:drawn:4/4/4x2", "2:boosterc:extra:4/4/4"], "111.0",
         "heartbeat"),
    line([], "150.0"))


class ParserTests(unittest.TestCase):
    def test_a_healthy_log(self):
        f = facets(*HEALTHY)
        self.assertEqual((4, 3, 0, 3), (f["lines"], f["changes"], f["malformed"], f["peakExpected"]))
        self.assertEqual((0, 0, []), (f["missing"], f["partsShort"], f["neverDrawn"]))
        self.assertEqual({"hidden:distance": {"Kerbal X Debris": 1}}, f["reasons"])
        self.assertEqual({"expected": 2, "drawn": 2, "peakDrawn": 2}, f["vessels"]["Kerbal X Debris"])
        self.assertIn("Kerbal X: the 2nd; new", f["vessels"])

    def test_row_fields(self):
        snap = fc.parse_flight_census("\n".join(HEALTHY))
        row = snap.lines[1].rows[1]
        self.assertEqual(("boosterb0002", True, 4, 4, 4, 2),
                         (row.rec_id, row.debris, row.visible, row.attached, row.snapshot, row.copies))
        self.assertEqual((None, 0, "distance"),
                         (snap.lines[0].rows[2].visible, snap.lines[0].rows[2].copies,
                          snap.lines[0].rows[2].reason))

    def test_an_index_that_moved_takes_its_newest_name(self):
        f = facets(name(1, "aaaaaaaa1", "Old"), line(["1:aaaaaaaa:drawn:1/1/1"]),
                   name(1, "bbbbbbbb2", "New"), line(["1:bbbbbbbb:drawn:1/1/1"]))
        self.assertEqual(["New", "Old"], sorted(f["vessels"]))

    def test_a_row_whose_name_line_is_another_recordings_is_unnamed(self):
        f = facets(name(1, "aaaaaaaa1", "Old"), line(["1:bbbbbbbb:drawn:1/1/1"]))
        self.assertEqual(["?"], list(f["vessels"]))

    def test_a_ghost_that_was_expected_and_never_up(self):
        f = facets(*NAMES, line(["1:boosterb:skipped:-:historical-not-replayed"]))
        self.assertEqual([{"recId": "boosterb0002", "vessel": "Kerbal X Debris", "state": "skipped",
                           "reason": "historical-not-replayed"}], f["neverDrawn"])

    def test_drifted_lines_are_counted_never_fatal(self):
        good = line(["0:coreaaaa:drawn:1/1/1"])
        f = facets(good, good.replace("drawn=1", "drawn=2"), good.replace(":drawn:", ":shown:"),
                   HEAD + "something else", "another mod quotes [GhostCensus] ut=1")
        self.assertEqual((1, 3), (f["lines"], f["malformed"]))

    def test_an_unread_log(self):
        self.assertEqual({}, fc.observed_flight_census_facets(fc.parse_flight_census(None)))


class EvaluatorTests(unittest.TestCase):
    def test_a_healthy_run_passes_every_key(self):
        res = judge({"gating": True, "missing": 0, "partsWhole": True,
                     "allowedSkipReasons": ["distance"],
                     "vessels": {"Kerbal X Debris": {"drawn": {"min": 2}, "peakDrawn": 2}}}, *HEALTHY)
        self.assertEqual((fc.STATUS_PASS, ()), (res.status, res.mismatches))

    def test_missing_defaults_to_none_and_names_the_ghost(self):
        res = judge({"gating": True}, *NAMES, line(["1:boosterb:missing:-:visual-load-failed"], "77.0"))
        self.assertEqual(fc.STATUS_FAIL, res.status)
        self.assertTrue(any("'Kerbal X Debris' first at ut=77.0 reason=visual-load-failed" in m
                            for m in res.mismatches), res.mismatches)

    def test_report_only_records_and_does_not_fail(self):
        res = judge({}, line(["1:boosterb:missing:-"]))
        self.assertEqual((fc.STATUS_REPORT, False), (res.status, res.gating))
        self.assertTrue(res.mismatches)

    def test_parts_whole(self):
        for parts, short in (("4/4/9", False), ("3/4/4", True), ("5/4/4", True), ("2/0/0", True)):
            res = judge({"gating": True, "partsWhole": True}, line(["1:boosterb:drawn:" + parts]))
            self.assertEqual(short, res.status == fc.STATUS_FAIL, parts)

    def test_a_reason_outside_the_list(self):
        res = judge({"gating": True, "allowedSkipReasons": ["distance"]}, *NAMES,
                    line(["1:boosterb:skipped:-:historical-not-replayed"]))
        self.assertIn("skipped:historical-not-replayed is not in the list, seen on "
                      "['Kerbal X Debris']", res.mismatches[0])

    def test_a_vessel_floor_no_row_reaches(self):
        res = judge({"gating": True, "vessels": {"Gone": {"drawn": {"min": 1}}}}, *HEALTHY)
        self.assertEqual(("flightCensus.vessels.Gone.drawn 0 < min 1",), res.mismatches)

    def test_no_census_line_and_no_log_are_mismatches(self):
        self.assertIn("no census lines", judge({"gating": True}, "nothing").mismatches[0])
        res = fc.evaluate_flight_census({"flightCensus": {"gating": True}}, fc.parse_flight_census(None))
        self.assertEqual(fc.STATUS_FAIL, res.status)

    def test_without_a_block_nothing_is_judged(self):
        res = fc.evaluate_flight_census({}, fc.parse_flight_census(""))
        self.assertEqual((fc.STATUS_REPORT, (), None), (res.status, res.mismatches, res.declared))


class SpecSurfaceTests(unittest.TestCase):
    def test_shapes(self):
        ok = {"gating": False, "missing": {"max": 0}, "partsWhole": True,
              "allowedSkipReasons": ["warp-hidden"], "vessels": {"A b": {"drawn": 3}}}
        self.assertEqual([], fc.validate_flight_census_expectations(ok))
        for bad in ("x", {"gating": 1}, {"missing": {}}, {"missing": -1}, {"partsWhole": "yes"},
                    {"allowedSkipReasons": "distance"}, {"allowedSkipReasons": ["Warp Hidden"]},
                    {"vessels": {}}, {"vessels": {"A": {}}}, {"vessels": {"A": {"spawned": 1}}},
                    {"vessels": {"A": {"drawn": {"min": 2, "max": 1}}}}, {"extra": 1}):
            self.assertTrue(fc.validate_flight_census_expectations(bad), bad)

    def _spec(self, block, tracer=True):
        spec = copy.deepcopy(corpus.load_toml(os.path.join(SCENARIOS_DIR, "B1-pad-hop.toml")))
        spec["expectations"][fc.FLIGHT_CENSUS_BLOCK] = block
        if tracer:
            spec["driver"]["steps"].insert(1, {
                "cmd": "SetSetting", "args": {"name": "ghostRenderTracing", "value": "true"},
                "expect": "OK"})
        registry = corpus.load_toml(os.path.join(REPO, "harness", "coverage", "registry.toml"))
        return hlib.validate_spec(spec, registry)

    def test_validate_spec_routes_here(self):
        self.assertTrue(self._spec({"partsWhole": True}).ok)
        self.assertTrue(any("flightCensus" in e for e in self._spec({"nope": 1}).errors))
        self.assertTrue(any("flightCensus" in w for w in self._spec({}, tracer=False).warnings))
        self.assertFalse(any("flightCensus" in w for w in self._spec({}).warnings))


class WiringTests(unittest.TestCase):
    #: Specs that arm ``gating = true``: only after a report-only reading run whose facets
    #: match, with the run id cited here.
    FLIGHTCENSUS_ARMED_SPECS = frozenset({
        # Authored for the census: its red run is the bug it was written for.
        "SLE-1-standalone-loop-shows-every-pass.toml",  # red 2026-12-23_0006, green _0009
        "GS-8-kerbalx-zone-round-trip.toml",     # 2026-12-22_2329
        "GS-9-kerbalx-repeat-rewind.toml",       # 2026-12-22_2346
        "GS-12-kerbalx-loop-cycles.toml",        # 2026-12-22_2339
        "GS-13-mun-v3-chain-loop-replay.toml",   # 2026-12-22_2357
        "LDL-1-looped-debris-no-rewind.toml"})   # 2026-12-22_2323

    #: Specs that declare the block (plan section 4).
    FLIGHTCENSUS_DECLARER_SPECS = frozenset({
        "GS-8-kerbalx-zone-round-trip.toml", "GS-9-kerbalx-repeat-rewind.toml",
        "GS-12-kerbalx-loop-cycles.toml", "GS-13-mun-v3-chain-loop-replay.toml",
        "LDL-1-looped-debris-no-rewind.toml",
        "SLE-1-standalone-loop-shows-every-pass.toml"})

    def test_rosters(self):
        armed, declared = set(), set()
        for spec_name in corpus.scenario_names():
            spec = corpus.load_toml(os.path.join(SCENARIOS_DIR, spec_name))
            exp = spec.get("expectations") or {}
            if fc.declared_flight_census_block(exp) is None:
                continue
            declared.add(spec_name)
            if fc.gating_armed(exp):
                armed.add(spec_name)
            self.assertEqual([], fc.flight_census_expectation_warnings(
                exp, (spec.get("driver") or {}).get("steps")), spec_name)
        self.assertEqual(self.FLIGHTCENSUS_DECLARER_SPECS, declared)
        self.assertEqual(self.FLIGHTCENSUS_ARMED_SPECS, armed)

    def test_the_flag_has_its_own_verdict(self):
        import test_hlib
        for flag, want in ((True, ("PARSEK-FAIL", "flight-census")), (False, ("PASS", ""))):
            d, v = test_hlib._clean_pass_facts()
            v["flight_census_mismatch"] = flag
            verdict = hlib.classify_verdict(d, v, {"bugId": ""}, 1, "once")
            self.assertEqual(want, (verdict.verdict, verdict.subkind or ""))
        self.assertIn("flight-census", hlib.PARSEK_FAIL_SUBKINDS)


class ProducerPinTests(unittest.TestCase):
    """The literals the parser keys on, read off the C# producer: a reworded line reds here
    before it costs a flight."""

    @classmethod
    def setUpClass(cls):
        with open(os.path.join(GHOST_DIR, "FlightGhostCensus.cs"), encoding="utf-8") as fh:
            cls.src = fh.read()

    def test_tag_and_fields(self):
        self.assertIn('LogTag = "%s"' % fc.CENSUS_SUBSYSTEM_TAG.strip("[]"), self.src)
        line_body = self.src[self.src.index("string FormatLine("):self.src.index("string FormatNameLine(")]
        self.assertEqual(
            ["ut", "warp", "why", "expected", "drawn", "hidden", "skipped", "pending", "missing",
             "extra", "rows"], re.findall(r'" ?([a-z]+)="', line_body))
        name_body = self.src[self.src.index("string FormatNameLine("):]
        self.assertEqual(["idx", "rec", "recId", "debris", "vessel"],
                         re.findall(r'"(?:name )? ?([a-zA-Z]+)="', name_body)[:5])

    def test_states(self):
        body = self.src[self.src.index("string StateToken("):self.src.index("string FormatRows(")]
        self.assertEqual(set(fc.STATES) | {"none"}, set(re.findall(r'return "([a-z]+)"', body)))

    def test_the_docstring_lists_every_designed_reason(self):
        for token in re.findall(r'const string Reason\w+ = "([a-z-]+)"', self.src):
            if token != "no-visible-parts":
                self.assertIn("``%s``" % token, fc.__doc__)


if __name__ == "__main__":
    unittest.main()
