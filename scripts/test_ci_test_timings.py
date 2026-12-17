"""Unit tests for scripts/ci_test_timings.py (the slowest-tests report).

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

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


if __name__ == "__main__":
    unittest.main()
