"""Unit tests for scripts/ci_test_timings.py (the slowest-tests report and gate).

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import contextlib
import csv
import io
import os
import shutil
import sys
import tempfile
import unittest
from contextlib import redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_test_timings as timings  # noqa: E402

XUNIT = """\ufeff<?xml version="1.0" encoding="utf-8"?>
<assemblies timestamp="12/16/2026 21:03:16">
  <assembly name="Parsek.Tests.dll" total="6" passed="5" failed="0" skipped="1" time="13.6">
    <errors />
    <collection total="3" name="Test collection for Parsek.Tests.SlowTests" time="12.5">
      <test name="Parsek.Tests.SlowTests.Sweep" type="Parsek.Tests.SlowTests" method="Sweep" time="12.0" result="Pass" />
      <test name="Parsek.Tests.SlowTests.Pins(version: 1, name: &quot;a.b, c&quot;)" type="Parsek.Tests.SlowTests" method="Pins" time="0.4" result="Pass" />
      <test name="Parsek.Tests.SlowTests.Ignored" type="Parsek.Tests.SlowTests" method="Ignored" time="0" result="Skip"><reason><![CDATA[not here]]></reason></test>
    </collection>
    <collection total="3" name="Test collection for Parsek.Tests.Outer+Inner" time="1.1">
      <test name="Parsek.Tests.Outer+Inner.One" type="Parsek.Tests.Outer+Inner" method="One" time="1.05" result="Pass" />
      <test name="Parsek.Tests.Outer+Inner.Two" type="Parsek.Tests.Outer+Inner" method="Two" time="0.05" result="Pass" />
      <test name="Parsek.Tests.Loose.NoType(x: 1.5)" method="NoType" time="0.1" result="Fail" />
    </collection>
  </assembly>
</assemblies>
"""

TRX = """<?xml version="1.0" encoding="UTF-8"?>
<TestRun id="1" name="run" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>
    <UnitTestResult testId="t1" testName="Parsek.Tests.SlowTests.Sweep" duration="00:00:12.0000000" outcome="Passed" />
    <UnitTestResult testId="t2" testName="Parsek.Tests.SlowTests.Pins(version: 1, name: &quot;a, b&quot;)" duration="00:01:00.5000000" outcome="Passed" />
    <UnitTestResult testId="t3" testName="Parsek.Tests.Other.Skipped" outcome="NotExecuted" />
  </Results>
  <TestDefinitions>
    <UnitTest id="t1" name="Sweep"><TestMethod className="Parsek.Tests.SlowTests" name="Sweep" /></UnitTest>
    <UnitTest id="t2" name="Pins"><TestMethod className="Parsek.Tests.SlowTests, Parsek.Tests, Version=1.0.0.0" name="Pins" /></UnitTest>
    <UnitTest id="t3" name="Skipped"><TestMethod className="Parsek.Tests.Other" name="Skipped" /></UnitTest>
  </TestDefinitions>
</TestRun>
"""


class TempDirTestCase(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp(prefix="ci-timings-")
        self.addCleanup(shutil.rmtree, self.dir, True)

    def write(self, name, text):
        path = os.path.join(self.dir, name)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(text)
        return path


class ParseTests(TempDirTestCase):
    def test_xunit_reads_every_test_with_its_class_time_and_result(self):
        tests = timings.parse_results(self.write("r.xml", XUNIT))
        self.assertEqual(len(tests), 6)
        by_name = {t.name: t for t in tests}
        self.assertEqual(by_name["Parsek.Tests.SlowTests.Sweep"].seconds, 12.0)
        theory = by_name['Parsek.Tests.SlowTests.Pins(version: 1, name: "a.b, c")']
        self.assertEqual(theory.cls, "Parsek.Tests.SlowTests")
        self.assertEqual(by_name["Parsek.Tests.SlowTests.Ignored"].result, "Skip")
        self.assertEqual(by_name["Parsek.Tests.SlowTests.Ignored"].seconds, 0.0)
        self.assertEqual(by_name["Parsek.Tests.Outer+Inner.One"].cls, "Parsek.Tests.Outer+Inner")

    def test_xunit_without_a_type_takes_the_class_from_the_name(self):
        tests = timings.parse_results(self.write("r.xml", XUNIT))
        loose = [t for t in tests if t.name.startswith("Parsek.Tests.Loose")][0]
        self.assertEqual(loose.cls, "Parsek.Tests.Loose")

    def test_trx_reads_durations_and_classes_from_the_definitions(self):
        tests = timings.parse_results(self.write("r.trx", TRX))
        self.assertEqual([t.seconds for t in tests], [12.0, 60.5, 0.0])
        self.assertEqual([t.cls for t in tests],
                         ["Parsek.Tests.SlowTests", "Parsek.Tests.SlowTests", "Parsek.Tests.Other"])
        self.assertEqual(tests[2].result, "NotExecuted")

    def test_the_format_comes_from_the_root_not_the_extension(self):
        self.assertEqual(len(timings.parse_results(self.write("results.txt", TRX))), 3)

    def test_class_from_name_ignores_dots_inside_the_arguments(self):
        self.assertEqual(timings.class_from_name("A.B.C.M(x: 1.5, y: \"p.q\")"), "A.B.C")
        self.assertEqual(timings.class_from_name("NoDots"), "NoDots")

    def test_trx_duration(self):
        self.assertEqual(timings.parse_trx_duration("01:02:03.5000000"), 3723.5)
        self.assertEqual(timings.parse_trx_duration(None), 0.0)
        self.assertEqual(timings.parse_trx_duration("garbage"), 0.0)

    def test_missing_unparsable_and_foreign_files_raise_the_report_error(self):
        with self.assertRaises(timings.ResultsError):
            timings.parse_results(os.path.join(self.dir, "absent.xml"))
        with self.assertRaises(timings.ResultsError):
            timings.parse_results(self.write("bad.xml", "<assemblies><assembly>"))
        with self.assertRaises(timings.ResultsError):
            timings.parse_results(self.write("other.xml", "<testsuites />"))


class AggregateTests(unittest.TestCase):
    def sample(self):
        T = timings.TestTiming
        return [T("A.x", "A", 12.0, "Pass"), T("A.y", "A", 0.5, "Pass"), T("B.z", "B", 2.0, "Pass"),
                T("B.w", "B", 0.05, "Pass"), T("C.v", "C", 0.0, "Skip")]

    def test_totals_and_threshold_bands(self):
        agg = timings.aggregate(self.sample())
        self.assertEqual(agg["count"], 5)
        self.assertAlmostEqual(agg["total"], 14.55)
        self.assertEqual([(t, c) for t, c, _s in agg["bands"]], [(10.0, 1), (1.0, 2), (0.1, 3)])
        self.assertAlmostEqual(agg["bands"][1][2], 14.0)

    def test_a_threshold_is_strictly_over(self):
        agg = timings.aggregate([timings.TestTiming("A.x", "A", 10.0, "Pass")])
        self.assertEqual(agg["bands"][0][1], 0)
        self.assertEqual(agg["bands"][1][1], 1)

    def test_tests_and_classes_are_slowest_first(self):
        agg = timings.aggregate(self.sample())
        self.assertEqual([t.name for t in agg["tests"]][:3], ["A.x", "B.z", "A.y"])
        self.assertEqual([c for c, _n, _s in agg["classes"]], ["A", "B", "C"])
        self.assertEqual(agg["classes"][0][1], 2)
        self.assertAlmostEqual(agg["classes"][0][2], 12.5)

    def test_an_empty_run_renders_without_dividing_by_zero(self):
        agg = timings.aggregate([])
        self.assertIn("0 tests", timings.render_text(agg, 5))
        self.assertIn("0 tests", timings.render_markdown(agg, 5))


class RenderTests(unittest.TestCase):
    def test_text_and_markdown_name_the_slowest_and_cut_at_top(self):
        agg = timings.aggregate(AggregateTests().sample())
        text = timings.render_text(agg, 2)
        self.assertIn("5 tests", text)
        self.assertIn("A.x", text)
        self.assertNotIn("A.y", text)
        md = timings.render_markdown(agg, 2)
        self.assertIn("## Slowest tests", md)
        self.assertIn("| 12.00 | `A.x` |", md)
        self.assertIn("`A` |", md)

    def test_markdown_escapes_pipes_in_names(self):
        agg = timings.aggregate([timings.TestTiming("A.x(s: \"a|b\")", "A", 1.0, "Pass")])
        self.assertIn("a\\|b", timings.render_markdown(agg, 5))


class ShardWeightsTests(unittest.TestCase):
    def test_lists_classes_at_or_over_the_minimum_and_the_mean_of_the_rest(self):
        T = timings.TestTiming
        agg = timings.aggregate([T("A.x", "A", 3.0, "Pass"), T("B.x", "B", 0.5, "Pass"),
                                 T("C.x", "C", 0.2, "Pass"), T("D.x", "D", 0.1, "Pass")])
        lines = [l for l in timings.render_shard_weights(agg, 0.5).splitlines() if not l.startswith("#")]
        self.assertEqual(lines, ["default\t0.150", "A\t3.000", "B\t0.500"])

    def test_no_class_left_out_gives_a_zero_default(self):
        agg = timings.aggregate([timings.TestTiming("A.x", "A", 3.0, "Pass")])
        self.assertIn("default\t0.000", timings.render_shard_weights(agg, 0.5))


class AllowlistTests(unittest.TestCase):
    def test_reads_names_with_tabs_and_seconds_and_skips_comments(self):
        pins = timings.parse_allowlist(
            "# slow on purpose\n\n"
            "Parsek.Tests.SlowTests.Sweep\t12.0\n"
            '  # indented comment\n'
            'Parsek.Tests.SlowTests.Pins(version: 1, name: "a.b, c")\t10.5\r\n')
        self.assertEqual(pins, {"Parsek.Tests.SlowTests.Sweep": 12.0,
                                'Parsek.Tests.SlowTests.Pins(version: 1, name: "a.b, c")': 10.5})

    def test_a_name_may_hold_a_tab_the_seconds_are_after_the_last_one(self):
        pins = timings.parse_allowlist("A.x(s: \"p\tq\")\t11\n")
        self.assertEqual(pins, {"A.x(s: \"p\tq\")": 11.0})

    def test_bad_lines_and_duplicates_raise(self):
        for text in ("A.x 12\n", "A.x\tslow\n", "\t12\n", "A.x\t12\nA.x\t13\n"):
            with self.assertRaises(timings.AllowlistError):
                timings.parse_allowlist(text)

    def test_no_file_is_an_empty_list_and_a_missing_file_raises(self):
        self.assertEqual(timings.read_allowlist(None), {})
        with self.assertRaises(timings.AllowlistError):
            timings.read_allowlist(os.path.join(tempfile.gettempdir(), "no-such-allowlist-file.txt"))


class BudgetTests(unittest.TestCase):
    def tests(self):
        T = timings.TestTiming
        return [T("A.slow", "A", 14.0, "Pass"), T("A.pinned", "A", 11.0, "Pass"),
                T("A.grew", "A", 25.0, "Pass"), T("A.fast_now", "A", 3.0, "Pass"),
                T("A.edge", "A", 10.0, "Pass"), T("B.quick", "B", 0.2, "Pass")]

    def test_only_unpinned_tests_over_the_budget_offend(self):
        pins = {"A.pinned": 12.0, "A.grew": 12.0, "A.fast_now": 11.0, "A.gone": 20.0}
        result = timings.evaluate_budget(self.tests(), 10.0, pins)
        self.assertEqual(result["offenders"], [("A.slow", 14.0)])
        self.assertEqual(result["grown"], [("A.grew", 25.0, 12.0)])
        self.assertEqual(result["under"], [("A.fast_now", 3.0, 11.0)])
        self.assertEqual(result["absent"], [("A.gone", 20.0)])

    def test_exactly_the_budget_passes(self):
        result = timings.evaluate_budget(self.tests(), 10.0, {"A.slow": 14, "A.pinned": 11, "A.grew": 25})
        self.assertEqual(result["offenders"], [])

    def test_a_theory_pin_matches_escaped_and_plain_quotes(self):
        T = timings.TestTiming
        pins = timings.parse_allowlist('C.Case(fixture: \\"X\\")\t30\n')
        for name in ('C.Case(fixture: \\"X\\")', 'C.Case(fixture: "X")'):
            result = timings.evaluate_budget([T(name, "C", 31.0, "Pass")], 10.0, pins)
            self.assertEqual((result["offenders"], result["absent"]), ([], []), name)
        result = timings.evaluate_budget([T('C.Case(fixture: "X")', "C", 6.0, "Pass")], 10.0, pins)
        self.assertEqual(result["under"], [('C.Case(fixture: "X")', 6.0, 30.0)])

    def test_growth_is_strictly_over_the_factor(self):
        T = timings.TestTiming
        result = timings.evaluate_budget([T("A.x", "A", 15.0, "Pass")], 10.0, {"A.x": 10.0})
        self.assertEqual(result["grown"], [])
        result = timings.evaluate_budget([T("A.x", "A", 15.1, "Pass")], 10.0, {"A.x": 10.0})
        self.assertEqual(result["grown"], [("A.x", 15.1, 10.0)])

    def test_a_name_seen_twice_counts_with_its_longest_time(self):
        T = timings.TestTiming
        result = timings.evaluate_budget([T("A.x", "A", 2.0, "Pass"), T("A.x", "A", 12.0, "Pass")], 10.0, {})
        self.assertEqual(result["offenders"], [("A.x", 12.0)])

    def test_a_theory_case_is_keyed_by_its_full_display_name(self):
        T = timings.TestTiming
        tests = [T("A.t(n: 1)", "A", 12.0, "Pass"), T("A.t(n: 2)", "A", 13.0, "Pass")]
        result = timings.evaluate_budget(tests, 10.0, {"A.t(n: 1)": 12.0})
        self.assertEqual(result["offenders"], [("A.t(n: 2)", 13.0)])

    def test_render_names_offenders_and_how_to_pin_and_every_report(self):
        pins = {"A.pinned": 12.0, "A.grew": 12.0, "A.fast_now": 11.0, "A.gone": 20.0}
        text = timings.render_budget(timings.evaluate_budget(self.tests(), 10.0, pins), "allow.txt")
        self.assertIn("FAIL: 1 tests ran over the 10 s budget and are not on allow.txt", text)
        self.assertIn("14.00 s  A.slow", text)
        self.assertIn("add `<display name><TAB><seconds>` to allow.txt", text)
        self.assertIn("ran over 1.5 times their pin", text)
        self.assertIn("within 10 s now; drop them", text)
        self.assertIn("not in the results", text)
        self.assertIn("A.gone", text)

    def test_render_of_a_clean_run_is_one_line(self):
        T = timings.TestTiming
        text = timings.render_budget(timings.evaluate_budget([T("A.x", "A", 1.0, "Pass")], 10.0, {}), None)
        self.assertEqual(text, "Budget: no unpinned test over 10 s.\n")


class MainTests(TempDirTestCase):
    def run_main(self, argv):
        out = io.StringIO()
        with redirect_stdout(out):
            code = timings.main(argv)
        return code, out.getvalue()

    def test_a_missing_file_prints_one_line_and_exits_zero(self):
        summary = os.path.join(self.dir, "summary.md")
        code, out = self.run_main([os.path.join(self.dir, "absent.xml"), "--summary", summary])
        self.assertEqual(code, 0)
        self.assertEqual(len(out.strip().splitlines()), 1)
        self.assertIn("no results file", out)
        self.assertFalse(os.path.exists(summary))

    def test_an_unparsable_file_exits_zero(self):
        code, out = self.run_main([self.write("bad.xml", "not xml")])
        self.assertEqual(code, 0)
        self.assertIn("cannot read", out)

    def test_csv_and_summary_are_written(self):
        results = self.write("r.xml", XUNIT)
        summary = self.write("summary.md", "earlier step\n")
        out_dir = os.path.join(self.dir, "csv")
        code, out = self.run_main([results, "--top", "3", "--csv", out_dir, "--summary", summary])
        self.assertEqual(code, 0)
        self.assertIn("6 tests", out)
        with open(summary, encoding="utf-8") as handle:
            text = handle.read()
        self.assertTrue(text.startswith("earlier step\n"))
        self.assertIn("## Slowest tests", text)
        with open(os.path.join(out_dir, "class-timings.csv"), encoding="utf-8") as handle:
            rows = list(csv.reader(handle))
        self.assertEqual(rows[0], ["class", "tests", "seconds"])
        self.assertEqual(rows[1][0], "Parsek.Tests.SlowTests")
        with open(os.path.join(out_dir, "slowest-tests.csv"), encoding="utf-8") as handle:
            rows = list(csv.reader(handle))
        self.assertEqual(len(rows), 7)
        self.assertEqual(rows[1][1], "Parsek.Tests.SlowTests.Sweep")


    def test_several_files_are_read_as_one_run(self):
        first = self.write("a.xml", XUNIT)
        second = self.write("b.trx", TRX)
        code, out = self.run_main([first, second, "--top", "1"])
        self.assertEqual(code, 0)
        self.assertIn("9 tests", out)

    def test_report_mode_reports_the_files_it_can_read(self):
        code, out = self.run_main([os.path.join(self.dir, "absent.xml"), self.write("a.xml", XUNIT)])
        self.assertEqual(code, 0)
        self.assertIn("no results file", out)
        self.assertIn("6 tests", out)

    def test_budget_fails_on_an_unpinned_slow_test(self):
        code, out = self.run_main([self.write("r.xml", XUNIT), "--budget", "10"])
        self.assertEqual(code, 1)
        self.assertIn("12.00 s  Parsek.Tests.SlowTests.Sweep", out)
        self.assertIn("cannot be split is pinned", out)

    def test_budget_passes_when_the_slow_test_is_pinned_and_writes_the_summary(self):
        allow = self.write("allow.txt", "# pinned\nParsek.Tests.SlowTests.Sweep\t11.8\nParsek.Tests.Gone.Test\t15\n")
        summary = os.path.join(self.dir, "summary.md")
        code, out = self.run_main([self.write("r.xml", XUNIT), "--budget", "10", "--allowlist", allow,
                                   "--summary", summary])
        self.assertEqual(code, 0)
        self.assertIn("no unpinned test over 10 s", out)
        self.assertIn("Parsek.Tests.Gone.Test", out)
        with open(summary, encoding="utf-8") as handle:
            text = handle.read()
        self.assertIn("## Slowest tests", text)
        self.assertIn("## Test time budget", text)

    def test_budget_fails_when_a_results_file_is_missing(self):
        code, out = self.run_main([os.path.join(self.dir, "absent.xml"), "--budget", "10"])
        self.assertEqual(code, 1)
        self.assertIn("budget was not checked", out)
        code, out = self.run_main([self.write("r.xml", XUNIT), os.path.join(self.dir, "absent.xml"),
                                   "--budget", "100"])
        self.assertEqual(code, 1)

    def test_budget_with_a_bad_or_missing_allowlist_exits_two(self):
        results = self.write("r.xml", XUNIT)
        code, out = self.run_main([results, "--budget", "10", "--allowlist", os.path.join(self.dir, "none.txt")])
        self.assertEqual(code, 2)
        self.assertIn("cannot read", out)
        code, out = self.run_main([results, "--budget", "10", "--allowlist", self.write("bad.txt", "no tab here\n")])
        self.assertEqual(code, 2)

    def test_shard_weights_are_written(self):
        path = os.path.join(self.dir, "weights.txt")
        code, _ = self.run_main([self.write("r.xml", XUNIT), "--shard-weights", path, "--shard-weights-min", "1"])
        self.assertEqual(code, 0)
        with open(path, encoding="utf-8") as handle:
            text = handle.read()
        self.assertIn("Parsek.Tests.SlowTests\t12.400", text)
        self.assertIn("Parsek.Tests.Outer+Inner\t1.100", text)

    def recheck_script(self, body):
        path = os.path.join(self.dir, "recheck.sh")
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write("#!/bin/bash\n" + body)
        os.chmod(path, 0o755)
        return path

    def test_recheck_clears_a_test_that_is_fast_on_its_own(self):
        slow = '<assemblies><assembly><collection><test name="A.B.slow(n: 1)" type="A.B" time="%s" result="%s"/>' \
               '</collection></assembly></assemblies>'
        first = self.write("first.xml", slow % ("61.0", "Pass"))
        for time, result, expected in (("1.2", "Pass", 0), ("10.0", "Pass", 0), ("12.5", "Pass", 1), ("0.1", "Fail", 1)):
            second = self.write("second.xml", slow % (time, result))
            args = os.path.join(self.dir, "args.txt")
            script = self.recheck_script(
                'echo "$CLOUD_TEST_NO_BUILD $CLOUD_TEST_SHARDS $1 $2 $3 $4 $5" > "%s"\n'
                'cat "$PARSEK_TEST_ONLY_CASES" >> "%s"\ncp "%s" "$6"\n' % (args, args, second))
            code, out = self.run_main([first, "--budget", "10", "--recheck", script])
            self.assertEqual(expected, code, (time, result, out))
            with open(args, encoding="utf-8") as handle:
                self.assertEqual(["1 1 -method A.B.slow -method %s -xml" % timings.REFERENCE_TEST,
                                  "A.B.slow(n: 1)", timings.REFERENCE_TEST], handle.read().splitlines())
            self.assertIn("within the budget of this machine on their own" if expected == 0 else "FAIL: 1 tests", out)

    def recheck(self, seconds, reference):
        """The gate's exit code and output for a test at `seconds` in the second run."""
        row = '<test name="%s" type="A.B" time="%s" result="%s"/>'
        rows = [row % ("A.B.slow", seconds, "Pass")]
        if reference is not None:
            rows.append(row % ((timings.REFERENCE_TEST,) + reference))
        results = '<assemblies><assembly><collection>%s</collection></assembly></assemblies>'
        first = self.write("first.xml", results % (row % ("A.B.slow", "61.0", "Pass")))
        second = self.write("second.xml", results % "".join(rows))
        return self.run_main([first, "--budget", "10", "--recheck", self.recheck_script('cp "%s" "$6"\n' % second)])

    def test_the_second_budget_grows_with_the_time_of_the_reference_test(self):
        usual = timings.REFERENCE_SECONDS
        top = 10 * timings.MAX_MACHINE_FACTOR
        for seconds, reference, expected in (
                (10.2, (usual, "Pass"), 1), (10.2, (usual * 1.2, "Pass"), 0), (12.1, (usual * 1.2, "Pass"), 1),
                (9.9, (usual / 4, "Pass"), 0),
                (top - 0.1, (usual * 50, "Pass"), 0), (top + 0.1, (usual * 50, "Pass"), 1),
                (10.2, (usual * 1.2, "Fail"), 1), (10.2, None, 1)):
            code, out = self.recheck(seconds, reference)
            self.assertEqual(expected, code, (seconds, reference, out))
        self.assertIn("the reference test gave no time", out)

    def test_the_reference_test_is_in_the_suite(self):
        cls, method = timings.REFERENCE_TEST.rsplit(".", 1)
        path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Source", "Parsek.Tests",
                            cls.rsplit(".", 1)[1] + ".cs")
        with open(path, encoding="utf-8") as handle:
            self.assertRegex(handle.read(), r"\[Fact\]\s+public void %s\(\)" % method)

    def test_recheck_without_results_leaves_the_test_over_the_budget(self):
        first = self.write("r.xml", XUNIT)
        code, out = self.run_main([first, "--budget", "10", "--recheck", self.recheck_script("exit 2\n")])
        self.assertEqual(1, code)
        self.assertIn("gave no results", out)
        self.assertIn("did not run or did not pass", out)

    def test_recheck_is_not_run_when_nothing_is_over_the_budget(self):
        marker = os.path.join(self.dir, "ran")
        code, _out = self.run_main([self.write("r.xml", XUNIT), "--budget", "1000",
                                    "--recheck", self.recheck_script('touch "%s"\n' % marker)])
        self.assertEqual(0, code)
        self.assertFalse(os.path.exists(marker))

    def test_allowlist_without_budget_is_a_usage_error(self):
        with self.assertRaises(SystemExit):
            with redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                timings.main([self.write("r.xml", XUNIT), "--allowlist", self.write("a.txt", "")])

    def test_the_committed_allowlist_parses(self):
        path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "slow-tests-allowlist.txt")
        pins = timings.read_allowlist(path)
        for name, seconds in pins.items():
            self.assertGreater(seconds, 0, name)
            self.assertLessEqual(seconds, timings.MAX_PIN_SECONDS, name + ": split it or make it faster")


class GrowthTests(TempDirTestCase):
    """--growth-from: the whole suite against the class times of an older run."""

    FILE = dict(("Parsek.Tests.C%02dTests" % i, 10.0) for i in range(25))

    def growth(self, times, default=0.1):
        tests = [timings.TestTiming(cls + ".T", cls, seconds, "Pass") for cls, seconds in times.items()]
        return timings.evaluate_growth(timings.aggregate(tests), self.FILE, default)

    def test_a_slow_machine_is_not_growth(self):
        growth = self.growth({cls: seconds * 1.8 for cls, seconds in self.FILE.items()})
        self.assertAlmostEqual(1.8, growth["speed"])
        self.assertAlmostEqual(0.0, growth["growth"])
        self.assertEqual("", timings.growth_annotation(growth, "w.txt"))
        self.assertIn("(+0%, machine speed taken out)", timings.render_growth(growth, "w.txt"))

    def test_a_grown_and_a_new_class_warn_on_a_slow_machine_and_are_named_most_first(self):
        times = {cls: seconds * 2.0 for cls, seconds in self.FILE.items()}
        times["Parsek.Tests.C03Tests"] = 60.0
        times["Parsek.Tests.NewTests"] = 100.0
        growth = self.growth(times)
        self.assertEqual([("Parsek.Tests.NewTests", None, 50.0), ("Parsek.Tests.C03Tests", 10.0, 30.0)],
                         growth["classes"])
        text = timings.render_growth(growth, "w.txt")
        self.assertIn("WARNING: the whole suite takes 28% longer", text)
        self.assertIn("50.0 s, not in the file  Parsek.Tests.NewTests", text)
        self.assertIn("30.0 s, was 10.0 s  Parsek.Tests.C03Tests", text)
        note = timings.growth_annotation(growth, "w.txt")
        self.assertTrue(note.startswith("::warning title="))
        self.assertIn("28%25 longer", note)
        self.assertEqual(1, note.count("\n"))

    def test_a_class_only_the_file_holds_hides_no_growth(self):
        times = {cls: 10.0 for cls in list(self.FILE)[:22]}
        times["Parsek.Tests.NewTests"] = 50.0
        self.assertGreater(self.growth(times)["growth"], timings.GROWTH_WARNING)

    def test_a_filtered_run_is_not_compared(self):
        growth = self.growth({cls: 90.0 for cls in list(self.FILE)[:5]})
        self.assertIsNone(growth)
        self.assertIn("not compared", timings.render_growth(growth, "w.txt"))
        self.assertEqual("", timings.growth_annotation(growth, "w.txt"))

    def test_a_grown_suite_warns_and_does_not_fail(self):
        tests = "".join('<test name="%s.T" type="%s" time="%s" result="Pass" />' % (cls, cls, seconds)
                        for cls, seconds in list(self.FILE.items()) + [("Parsek.Tests.NewTests", 90.0)])
        results = self.write("r.xml", "<assemblies><assembly>%s</assembly></assemblies>" % tests)
        weights = self.write("w.txt", "# made by hand\ndefault\t0.1\n"
                             + "".join("%s\t%s\n" % row for row in self.FILE.items()))
        summary = os.path.join(self.dir, "summary.md")
        before = os.environ.get("GITHUB_ACTIONS")
        self.addCleanup(lambda: os.environ.pop("GITHUB_ACTIONS", None) if before is None
                        else os.environ.__setitem__("GITHUB_ACTIONS", before))
        os.environ["GITHUB_ACTIONS"] = "true"
        out = io.StringIO()
        with redirect_stdout(out):
            code = timings.main([results, "--growth-from", weights, "--summary", summary, "--budget", "1000"])
        self.assertEqual(0, code)
        self.assertIn("\n::warning title=", out.getvalue())
        with open(summary, encoding="utf-8") as handle:
            self.assertIn("Parsek.Tests.NewTests", handle.read().split("## Time of the whole suite", 1)[1])

    def test_an_unreadable_weights_file_does_not_fail_the_run(self):
        out = io.StringIO()
        with redirect_stdout(out):
            code = timings.main([self.write("r.xml", XUNIT), "--growth-from", os.path.join(self.dir, "none.txt")])
        self.assertEqual(0, code)
        self.assertIn("not compared, cannot read", out.getvalue())

    def test_the_written_weights_file_reads_back(self):
        agg = timings.aggregate([timings.TestTiming("A.T", "A", 2.0, "Pass"), timings.TestTiming("B.T", "B", 0.1, "Pass")])
        self.assertEqual(({"A": 2.0}, 0.1), timings.parse_shard_weights(timings.render_shard_weights(agg)))


if __name__ == "__main__":
    unittest.main()
