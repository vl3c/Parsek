"""Unit tests for scripts/ci_test_shards.py (the sharded xUnit run's coverage check and merge).

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import io
import os
import shutil
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from contextlib import redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_test_shards as shards  # noqa: E402
import ci_test_timings as timings  # noqa: E402


def report(index, count, discovered, classes):
    lines = ["shard=%d/%d" % (index, count), "discovered=%d" % discovered,
             "selected=%d" % sum(classes.values()), "classes=%d" % len(classes)]
    lines += ["class\t%s\t%d" % (name, cases) for name, cases in sorted(classes.items())]
    return "\n".join(lines) + "\n"


def results(tests, total=None, failed=0, skipped=0, time="1.5"):
    body = "".join('<test name="%s.M%d" type="%s" method="M%d" time="0.5" result="Pass" />' % (cls, i, cls, i)
                   for i, cls in enumerate(tests))
    return ('<?xml version="1.0" encoding="utf-8"?><assemblies timestamp="t">'
            '<assembly name="Parsek.Tests.dll" total="%d" passed="%d" failed="%d" skipped="%d" time="%s" errors="0">'
            '<collection name="c">%s</collection></assembly></assemblies>'
            % (len(tests) if total is None else total, len(tests), failed, skipped, time, body))


class ParseReportTests(unittest.TestCase):
    def test_reads_every_field(self):
        parsed = shards.parse_report(report(2, 3, 10, {"A": 2, "B": 3}))
        self.assertEqual(parsed, {"index": 2, "count": 3, "discovered": 10, "selected": 5,
                                  "classes": {"A": 2, "B": 3}})

    def test_inconsistent_or_incomplete_reports_raise(self):
        for text in ("shard=1/2\n",
                     "shard=1/2\ndiscovered=3\nselected=4\nclasses=1\nclass\tA\t3\n",
                     "shard=1/2\ndiscovered=3\nselected=3\nclasses=2\nclass\tA\t3\n",
                     "shard=x\ndiscovered=3\nselected=0\nclasses=0\n",
                     "garbage\n",
                     "shard=1/2\ndiscovered=3\nselected=3\nclasses=1\nclass\tA\n"):
            with self.assertRaises(shards.ShardError):
                shards.parse_report(text)


class CheckTests(unittest.TestCase):
    def good(self):
        reports = [shards.parse_report(report(1, 2, 5, {"A": 2})),
                   shards.parse_report(report(2, 2, 5, {"B": 1, "C": 2}))]
        summaries = [shards.summarize_xml(ET.fromstring(results(["A", "A"]))),
                     shards.summarize_xml(ET.fromstring(results(["B", "C", "C", "C"])))]
        return reports, summaries

    def test_a_partition_with_matching_results_has_no_problem(self):
        reports, summaries = self.good()
        self.assertEqual(shards.check(reports, summaries), [])

    def test_shards_of_a_larger_run_are_checked_at_their_own_place(self):
        reports = [shards.parse_report(report(3, 4, 9, {"A": 2})), shards.parse_report(report(4, 4, 9, {"B": 1}))]
        summaries = [shards.summarize_xml(ET.fromstring(results(["A", "A"]))),
                     shards.summarize_xml(ET.fromstring(results(["B"])))]
        self.assertEqual(shards.check(reports, summaries, first=3, of=4), [])
        self.assertIn("shard 3/4: 2 tests", shards.render_summary(reports, summaries, 3, 4))
        self.assertTrue(any("report is for shard 3/4" in p for p in shards.check(reports, summaries, first=1, of=4)))
        summaries[1] = shards.summarize_xml(ET.fromstring(results(["C"])))
        self.assertTrue(any("shard 4/4: 1 selected classes have no result, e.g. B" in p
                            for p in shards.check(reports, summaries, first=3, of=4)))

    def test_disagreeing_totals_are_a_problem(self):
        reports, summaries = self.good()
        reports[1]["discovered"] = 6
        self.assertTrue(any("different case counts" in p for p in shards.check(reports, summaries)))

    def test_a_dropped_case_is_a_problem(self):
        reports, summaries = self.good()
        reports[1]["discovered"] = reports[0]["discovered"] = 6
        self.assertTrue(any("selected 5 cases in all, the assembly has 6" in p
                            for p in shards.check(reports, summaries)))

    def test_a_class_in_two_shards_is_a_problem(self):
        reports, summaries = self.good()
        reports[1]["classes"]["A"] = 1
        self.assertTrue(any("class A is in shard 1 and shard 2" in p for p in shards.check(reports, summaries)))

    def test_a_report_for_another_shard_is_a_problem(self):
        reports, summaries = self.good()
        reports.reverse()
        self.assertTrue(any("report is for shard 2/2" in p for p in shards.check(reports, summaries)))

    def test_missing_files_are_problems(self):
        reports, summaries = self.good()
        reports[0] = shards.ShardError("gone")
        summaries[1] = shards.ShardError("gone too")
        problems = shards.check(reports, summaries)
        self.assertTrue(any("shard 1/2: no usable discovery report" in p for p in problems))
        self.assertTrue(any("shard 2/2: no usable results" in p for p in problems))

    def test_results_must_cover_exactly_the_selected_classes_unless_filtered(self):
        reports, summaries = self.good()
        summaries[1] = shards.summarize_xml(ET.fromstring(results(["B", "D"])))
        problems = shards.check(reports, summaries)
        self.assertTrue(any("selected classes have no result, e.g. C" in p for p in problems))
        self.assertTrue(any("did not select, e.g. D" in p for p in problems))
        self.assertEqual(shards.check(reports, summaries, filtered=True), [])

    def test_a_class_with_fewer_results_than_cases_is_a_problem_unless_filtered(self):
        reports, summaries = self.good()
        summaries[0] = shards.summarize_xml(ET.fromstring(results(["A"])))
        problems = shards.check(reports, summaries)
        self.assertTrue(any("fewer results than selected cases, e.g. A (1 of 2)" in p for p in problems))
        self.assertEqual(shards.check(reports, summaries, filtered=True), [])

    def test_more_results_than_cases_is_not_a_problem(self):
        reports, summaries = self.good()
        summaries[0] = shards.summarize_xml(ET.fromstring(results(["A", "A", "A"])))
        self.assertEqual(shards.check(reports, summaries), [])

    def test_summary_counts_and_classes_from_the_xml(self):
        summary = shards.summarize_xml(ET.fromstring(results(["A", "B"], total=3, failed=1, skipped=1)))
        self.assertEqual((summary["total"], summary["failed"], summary["skipped"]), (3, 1, 1))
        self.assertEqual(summary["classes"], {"A", "B"})
        self.assertEqual(summary["class_counts"], {"A": 1, "B": 1})
        self.assertEqual(summary["time"], 1.5)


class MainTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp(prefix="ci-shards-")
        self.addCleanup(shutil.rmtree, self.dir, True)

    def write(self, name, text):
        path = os.path.join(self.dir, name)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(text)
        return path

    def run_main(self, argv):
        out = io.StringIO()
        with redirect_stdout(out):
            code = shards.main(argv)
        return code, out.getvalue()

    def test_check_passes_and_prints_per_shard_lines(self):
        r1 = self.write("r1", report(1, 2, 3, {"A": 1}))
        r2 = self.write("r2", report(2, 2, 3, {"B": 2}))
        x1 = self.write("x1.xml", results(["A"]))
        x2 = self.write("x2.xml", results(["B", "B"]))
        code, out = self.run_main(["check", "--reports", r1, r2, "--xml", x1, x2])
        self.assertEqual(code, 0, out)
        self.assertIn("shard 1/2: 1 tests", out)
        self.assertIn("all shards: 3 tests", out)
        self.assertIn("exactly one shard", out)

    def test_check_fails_on_a_missing_report_and_on_mismatched_lists(self):
        x1 = self.write("x1.xml", results(["A"]))
        code, out = self.run_main(["check", "--reports", os.path.join(self.dir, "none"), "--xml", x1])
        self.assertEqual(code, 1)
        self.assertIn("COVERAGE", out)
        code, out = self.run_main(["check", "--reports", x1, x1, "--xml", x1])
        self.assertEqual(code, 2)

    def test_merge_joins_the_assemblies_and_the_timings_report_reads_it(self):
        x1 = self.write("x1.xml", results(["A"]))
        x2 = self.write("x2.xml", results(["B", "C"]))
        out_path = os.path.join(self.dir, "merged.xml")
        code, _ = self.run_main(["merge", out_path, x1, x2])
        self.assertEqual(code, 0)
        root = ET.parse(out_path).getroot()
        self.assertEqual(root.tag, "assemblies")
        self.assertEqual(len(root.findall("assembly")), 2)
        self.assertEqual(len(timings.parse_results(out_path)), 3)

    def test_merge_fails_on_an_unreadable_input(self):
        code, out = self.run_main(["merge", os.path.join(self.dir, "m.xml"), self.write("bad.xml", "<a>")])
        self.assertEqual(code, 1)


if __name__ == "__main__":
    unittest.main()
