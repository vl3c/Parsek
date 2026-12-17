#!/usr/bin/env python3
"""Report where the time of an xUnit run goes: the slowest tests and classes.

Usage:
    python3 scripts/ci_test_timings.py RESULTS [--top N] [--csv DIR] [--summary FILE]

RESULTS is either the xUnit v2 console XML (`xunit.console.exe ... -xml FILE`,
root element `assemblies`) or a VSTest `.trx` file (`dotnet test --logger trx`,
root element `TestRun`); the format is read from the root element, not the
file name.

The report gives the test count and summed test time, how many tests ran
longer than 10 s, 1 s and 0.1 s and how much time they took, the N slowest
tests and the N slowest classes. `--csv DIR` also writes class-timings.csv and
slowest-tests.csv (every class and every test, slowest first) into DIR.
`--summary FILE` appends the report as GitHub-flavoured markdown, for
$GITHUB_STEP_SUMMARY.

It is a report only: a missing or unreadable results file prints one line and
exits 0, because a run that wrote no results already failed in the step that
ran it. The work is split into pure functions (parse -> aggregate -> render) so
a later gate can read the same aggregate.
"""

import argparse
import csv
import os
import sys
import xml.etree.ElementTree as ET

THRESHOLDS = (10.0, 1.0, 0.1)
DEFAULT_TOP = 25
TRX_NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


class TestTiming:
    """One test case: its display name, its class and its time in seconds."""

    __slots__ = ("name", "cls", "seconds", "result")

    def __init__(self, name, cls, seconds, result):
        self.name = name
        self.cls = cls
        self.seconds = seconds
        self.result = result

    def __repr__(self):
        return "TestTiming(%r, %r, %r, %r)" % (self.name, self.cls, self.seconds, self.result)


class ResultsError(Exception):
    """The results file is missing or is not a format this script reads."""


def local_name(tag):
    return tag.rsplit("}", 1)[-1]


def class_from_name(name):
    """The class part of `Namespace.Class.Method(args)`: everything before the
    last dot that precedes the argument list (an argument may hold dots)."""
    head = name.split("(", 1)[0]
    return head.rsplit(".", 1)[0] if "." in head else head


def parse_float(text):
    try:
        return float(text)
    except (TypeError, ValueError):
        return 0.0


def parse_trx_duration(text):
    """Seconds of a TRX `duration` (hh:mm:ss.fffffff); 0 when absent or bad."""
    if not text:
        return 0.0
    try:
        hours, minutes, seconds = text.split(":")
        return int(hours) * 3600 + int(minutes) * 60 + float(seconds)
    except ValueError:
        return 0.0


def parse_xunit(root):
    tests = []
    for element in root.iter("test"):
        name = element.get("name", "")
        cls = element.get("type") or class_from_name(name)
        tests.append(TestTiming(name, cls, parse_float(element.get("time")), element.get("result", "")))
    return tests


def parse_trx(root):
    classes = {}
    for unit_test in root.iter(TRX_NS + "UnitTest"):
        method = unit_test.find(TRX_NS + "TestMethod")
        if method is not None and method.get("className"):
            # Older TRX writers give an assembly-qualified name.
            classes[unit_test.get("id")] = method.get("className").split(",", 1)[0].strip()
    tests = []
    for result in root.iter(TRX_NS + "UnitTestResult"):
        name = result.get("testName", "")
        cls = classes.get(result.get("testId")) or class_from_name(name)
        tests.append(TestTiming(name, cls, parse_trx_duration(result.get("duration")), result.get("outcome", "")))
    return tests


def parse_results(path):
    """Every test in the results file at `path`, in file order."""
    if not os.path.isfile(path):
        raise ResultsError("no results file at %s" % path)
    try:
        root = ET.parse(path).getroot()
    except (ET.ParseError, OSError) as error:
        raise ResultsError("cannot read %s: %s" % (path, error))
    kind = local_name(root.tag)
    if kind == "assemblies" or kind == "assembly":
        return parse_xunit(root)
    if kind == "TestRun":
        return parse_trx(root)
    raise ResultsError("%s is neither xUnit XML nor TRX (root element <%s>)" % (path, kind))


def aggregate(tests, thresholds=THRESHOLDS):
    """The numbers the report shows, as a plain dict:
    count, total, bands [(threshold, count, seconds)], tests (slowest first),
    classes [(class, count, seconds)] (slowest first)."""
    total = sum(t.seconds for t in tests)
    bands = []
    for threshold in thresholds:
        over = [t.seconds for t in tests if t.seconds > threshold]
        bands.append((threshold, len(over), sum(over)))
    per_class = {}
    for test in tests:
        count, seconds = per_class.get(test.cls, (0, 0.0))
        per_class[test.cls] = (count + 1, seconds + test.seconds)
    classes = sorted(((cls, c, s) for cls, (c, s) in per_class.items()), key=lambda row: (-row[2], row[0]))
    ordered = sorted(tests, key=lambda t: (-t.seconds, t.name))
    return {"count": len(tests), "total": total, "bands": bands, "tests": ordered, "classes": classes}


def share(seconds, total):
    return 100.0 * seconds / total if total > 0 else 0.0


def format_threshold(threshold):
    return ("%g" % threshold) + " s"


def render_text(agg, top):
    lines = ["%d tests, %.1f s summed test time (%.1f min)" % (agg["count"], agg["total"], agg["total"] / 60.0)]
    for threshold, count, seconds in agg["bands"]:
        lines.append("  over %-6s %6d tests, %9.1f s (%5.1f%%)"
                     % (format_threshold(threshold), count, seconds, share(seconds, agg["total"])))
    lines.append("")
    lines.append("Slowest %d tests:" % min(top, len(agg["tests"])))
    for test in agg["tests"][:top]:
        lines.append("  %9.2f s  %s" % (test.seconds, test.name))
    lines.append("")
    lines.append("Slowest %d classes (tests, seconds, share):" % min(top, len(agg["classes"])))
    for cls, count, seconds in agg["classes"][:top]:
        lines.append("  %9.2f s  %5.1f%%  %5d  %s" % (seconds, share(seconds, agg["total"]), count, cls))
    return "\n".join(lines) + "\n"


def md_cell(text):
    return text.replace("|", "\\|")


def render_markdown(agg, top):
    lines = ["## Slowest tests", ""]
    lines.append("%d tests, %.1f s summed test time (%.1f min)." % (agg["count"], agg["total"], agg["total"] / 60.0))
    lines.append("")
    lines.append("| Tests over | Count | Seconds | Share |")
    lines.append("|---|---:|---:|---:|")
    for threshold, count, seconds in agg["bands"]:
        lines.append("| %s | %d | %.1f | %.1f%% |"
                     % (format_threshold(threshold), count, seconds, share(seconds, agg["total"])))
    lines.append("")
    lines.append("| Seconds | Test |")
    lines.append("|---:|---|")
    for test in agg["tests"][:top]:
        lines.append("| %.2f | `%s` |" % (test.seconds, md_cell(test.name)))
    lines.append("")
    lines.append("| Seconds | Share | Tests | Class |")
    lines.append("|---:|---:|---:|---|")
    for cls, count, seconds in agg["classes"][:top]:
        lines.append("| %.2f | %.1f%% | %d | `%s` |" % (seconds, share(seconds, agg["total"]), count, md_cell(cls)))
    return "\n".join(lines) + "\n\n"


def write_csv(agg, directory):
    os.makedirs(directory, exist_ok=True)
    with open(os.path.join(directory, "class-timings.csv"), "w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["class", "tests", "seconds"])
        for cls, count, seconds in agg["classes"]:
            writer.writerow([cls, count, "%.3f" % seconds])
    with open(os.path.join(directory, "slowest-tests.csv"), "w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["seconds", "test", "class", "result"])
        for test in agg["tests"]:
            writer.writerow(["%.3f" % test.seconds, test.name, test.cls, test.result])


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("results", help="xUnit v2 console XML or VSTest .trx file")
    parser.add_argument("--top", type=int, default=DEFAULT_TOP, help="rows in each list (default %d)" % DEFAULT_TOP)
    parser.add_argument("--csv", metavar="DIR", help="also write class-timings.csv and slowest-tests.csv here")
    parser.add_argument("--summary", metavar="FILE", help="append the report as markdown (e.g. $GITHUB_STEP_SUMMARY)")
    args = parser.parse_args(argv)
    top = max(args.top, 0)

    try:
        tests = parse_results(args.results)
    except ResultsError as error:
        print("ci_test_timings: %s; no timing report." % error)
        return 0
    agg = aggregate(tests)
    sys.stdout.write(render_text(agg, top))
    if args.csv:
        write_csv(agg, args.csv)
    if args.summary:
        with open(args.summary, "a", encoding="utf-8") as handle:
            handle.write(render_markdown(agg, top))
    return 0


if __name__ == "__main__":
    sys.exit(main())
