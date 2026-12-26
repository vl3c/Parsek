#!/usr/bin/env python3
"""Check that the machines of a split xUnit run together ran the whole suite.

Usage:
    python3 scripts/ci_test_parts.py DIR --parts M --shards N [--growth-from FILE]

On GitHub's runners .github/workflows/tests.yml runs the suite on M machines,
N shards each (scripts/cloud-test.sh CLOUD_TEST_PART=P/M). Each machine checks
its own shards; whether a test was in no machine's shards only shows with all
of them, so the gate job runs this over what the machines uploaded:

    DIR/xunit-part-<P>/*.shard<I>.report.txt   the discovery report of shard I
    DIR/xunit-part-<P>/class-timings.csv       the time of each test class

It fails, exit 1, unless DIR holds a report of every shard 1 to M*N, all of
them counted the same number of test cases in the assembly, the cases they
selected add up to that number and no class is in two shards.

--growth-from FILE also compares the time of the whole suite with the weights
file (scripts/ci_test_timings.py --growth-from), which one machine's share
cannot show. That part only warns.
"""

import argparse
import csv
import glob
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_test_shards as shards  # noqa: E402
import ci_test_timings as timings  # noqa: E402


def find_reports(directory, parts, per_part):
    """The reports of shards 1 to parts * per_part, in order; a ShardError for
    each one that is missing, doubled or unreadable."""
    reports = []
    for index in range(1, parts * per_part + 1):
        part = (index - 1) // per_part + 1
        found = glob.glob(os.path.join(glob.escape(directory), "xunit-part-%d" % part, "*.shard%d.report.txt" % index))
        if len(found) != 1:
            reports.append(shards.ShardError("%d reports from machine %d" % (len(found), part)))
        else:
            reports.append(shards.read_report(found[0]))
    return reports


def read_classes(directory, parts):
    """The time of every class over all machines, as the part of
    ci_test_timings.aggregate that evaluate_growth reads."""
    classes = {}
    for part in range(1, parts + 1):
        with open(os.path.join(directory, "xunit-part-%d" % part, "class-timings.csv"), encoding="utf-8", newline="") as handle:
            for row in csv.DictReader(handle):
                count, seconds = classes.get(row["class"], (0, 0.0))
                classes[row["class"]] = (count + int(row["tests"]), seconds + float(row["seconds"]))
    return {"classes": [(cls, count, seconds) for cls, (count, seconds) in classes.items()]}


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("directory")
    parser.add_argument("--parts", type=int, required=True, metavar="M")
    parser.add_argument("--shards", type=int, required=True, metavar="N")
    parser.add_argument("--growth-from", metavar="FILE")
    args = parser.parse_args(argv)
    if args.parts < 1 or args.shards < 1:
        parser.error("--parts and --shards must be at least 1")

    reports = find_reports(args.directory, args.parts, args.shards)
    problems = shards.check(reports, None)
    for problem in problems:
        print("COVERAGE: %s" % problem)
    if problems:
        print("ci_test_parts: the machines did not cover the suite exactly once (%d problems)" % len(problems))
        return 1
    print("ci_test_parts: each of the %d discovered cases was in exactly one of %d shards on %d machines"
          % (reports[0]["discovered"], len(reports), args.parts))

    if args.growth_from:
        try:
            agg = read_classes(args.directory, args.parts)
        except (OSError, KeyError, ValueError, TypeError) as error:
            print("Whole suite: not compared, cannot read the class times: %s" % error)
        else:
            timings.report_growth(agg, args.growth_from, os.environ.get("GITHUB_STEP_SUMMARY"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
