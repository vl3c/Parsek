"""Unit tests for scripts/ci_test_parts.py (the machines of a split xUnit run together).

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import io
import os
import re
import shutil
import sys
import tempfile
import unittest
from contextlib import redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_test_parts as parts  # noqa: E402
from test_ci_test_shards import report  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))


class PartsTests(unittest.TestCase):
    """Two machines, two shards each, ten cases."""

    CLASSES = {1: {"A": 3}, 2: {"B": 2}, 3: {"C": 4}, 4: {"D": 1}}

    def setUp(self):
        self.dir = tempfile.mkdtemp(prefix="ci-parts-")
        self.addCleanup(shutil.rmtree, self.dir, True)
        for index, classes in self.CLASSES.items():
            self.put(index, report(index, 4, 10, classes))
        for part in (1, 2):
            with open(os.path.join(self.dir, "xunit-part-%d" % part, "class-timings.csv"), "w", encoding="utf-8") as handle:
                handle.write("class,tests,seconds\n" + "".join("P%d.C%02dTests,2,20.000\n" % (part, i) for i in range(12)))

    def path(self, index):
        return os.path.join(self.dir, "xunit-part-%d" % ((index + 1) // 2), "r.xml.shard%d.report.txt" % index)

    def put(self, index, text):
        os.makedirs(os.path.dirname(self.path(index)), exist_ok=True)
        with open(self.path(index), "w", encoding="utf-8") as handle:
            handle.write(text)

    def run_main(self, *extra):
        out = io.StringIO()
        with redirect_stdout(out):
            code = parts.main([self.dir, "--parts", "2", "--shards", "2"] + list(extra))
        return code, out.getvalue()

    def test_a_whole_run_passes(self):
        code, out = self.run_main()
        self.assertEqual(0, code, out)
        self.assertIn("each of the 10 discovered cases was in exactly one of 4 shards on 2 machines", out)

    def test_a_missing_report_or_machine_fails(self):
        os.remove(self.path(3))
        code, out = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("shard 3/4: no usable discovery report", out)
        shutil.rmtree(os.path.dirname(self.path(3)))
        self.assertEqual(1, self.run_main()[0])
        shutil.rmtree(self.dir)
        self.assertEqual(1, self.run_main()[0])

    def test_a_case_no_machine_ran_fails(self):
        for index, classes in self.CLASSES.items():
            self.put(index, report(index, 4, 11, classes))
        code, out = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("selected 10 cases in all, the assembly has 11", out)

    def test_a_class_on_two_machines_fails(self):
        self.put(4, report(4, 4, 10, {"A": 1}))
        code, out = self.run_main()
        self.assertEqual(1, code)
        self.assertIn("class A is in shard 1 and shard 4", out)

    def test_a_machine_that_split_the_suite_another_way_fails(self):
        self.put(4, report(4, 6, 10, {"D": 1}))
        self.assertEqual(1, self.run_main()[0])

    def test_the_growth_of_all_machines_together_warns_and_does_not_fail(self):
        weights = os.path.join(self.dir, "w.txt")
        with open(weights, "w", encoding="utf-8") as handle:
            handle.write("default\t0.1\n" + "".join("P1.C%02dTests\t20\nP2.C%02dTests\t%d\n" % (i, i, 20 if i < 6 else 2)
                                                    for i in range(12)))
        code, out = self.run_main("--growth-from", weights)
        self.assertEqual(0, code)
        self.assertIn("WARNING: the whole suite takes 29% longer", out)
        self.assertIn("480 s of test time, was 372 s", out)
        self.assertIn("20.0 s, was 2.0 s  P2.C06Tests", out)

    def test_missing_class_times_do_not_fail_the_check(self):
        os.remove(os.path.join(self.dir, "xunit-part-2", "class-timings.csv"))
        code, out = self.run_main("--growth-from", os.path.join(HERE, "test-shard-weights.txt"))
        self.assertEqual(0, code)
        self.assertIn("not compared", out)


class WorkflowTests(unittest.TestCase):
    """The parts of .github/workflows/tests.yml that would let a split run
    pass without the check over all machines."""

    def setUp(self):
        with open(os.path.join(HERE, "..", ".github", "workflows", "tests.yml"), encoding="utf-8") as handle:
            self.text = "\n".join(line for line in handle.read().splitlines() if not line.lstrip().startswith("#"))

    def job(self, name):
        return re.search(r"^  %s:\n(.*?)(?=^  \w+:\n|\Z)" % name, self.text, re.M | re.S).group(1)

    def test_the_gate_checks_all_machines_whenever_there_is_more_than_one(self):
        gate = self.job("gate")
        self.assertIn("scripts/ci_test_parts.py \"$RUNNER_TEMP/xunit-parts\"", gate)
        conditions = re.findall(r"^        if: (.*)$", gate, re.M)
        self.assertEqual(["needs.xunit.result == 'success' && needs.route.outputs.xunit_machines != '1'"] * 3, conditions)
        self.assertNotIn("continue-on-error", gate)

    def test_the_required_check_keeps_its_name(self):
        self.assertIn("    name: tests\n", self.job("gate"))
        self.assertIn("needs: [route, tests, xunit, harness, arch]", self.job("gate"))

    def test_every_machine_runs_its_own_part(self):
        xunit = self.job("xunit")
        self.assertIn("CLOUD_TEST_PART: ${{ matrix.part }}/${{ strategy.job-total }}", xunit)
        self.assertIn("part: ${{ fromJSON(needs.route.outputs.xunit_parts) }}", xunit)

    def test_no_job_hands_on_the_reference_dlls(self):
        # The repository is public, so are its artifacts, and ksp-refs is not.
        uploads = []
        for step in self.text.split("actions/upload-artifact@v4")[1:]:
            uploads += re.findall(r"\$\{\{ runner\.temp \}\}/(\S+)", re.split(r"\n\s*- ", step)[0])
        self.assertEqual(["metrics-row/row.json", "xunit-results.xml.shard*.report.txt", "class-timings.csv"], uploads)


if __name__ == "__main__":
    unittest.main()
