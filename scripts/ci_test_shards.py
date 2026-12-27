#!/usr/bin/env python3
"""Check and merge the per-shard results of a sharded xUnit run.

scripts/cloud-test.sh with CLOUD_TEST_SHARDS=N runs N xunit.console processes,
process i with PARSEK_TEST_SHARD=i/N. Each one runs the test classes
Source/Parsek.Tests/TestShardFramework.cs assigns to shard i, writes its
discovery report (PARSEK_TEST_SHARD_REPORT) and its own xUnit XML. This script
then proves no test was dropped and joins the XML files.

Usage:
    python3 scripts/ci_test_shards.py check --reports R1 .. RN --xml X1 .. XN [--filtered]
        [--first I --of M]
    python3 scripts/ci_test_shards.py merge OUT X1 .. XN

`check` (reports and XML files in shard order) fails, exit 1, when:
  - a report is missing or malformed, or names another shard than its place;
  - the shards disagree on how many test cases the assembly has (each shard
    discovers the whole assembly and counts every case, its own or not);
  - the selected cases of all shards do not add up to that count, or one
    class is selected by two shards;
  - a shard's XML is missing or unreadable, or (unless --filtered, for a run
    the caller narrowed with -class / -method / -trait / -namespace) its
    results do not cover exactly the classes its report selected, or a class
    has fewer results than the cases the report selected for it.
With --first I --of M the files are shards I, I+1, .. of M, the ones one machine
ran (cloud-test.sh CLOUD_TEST_PART): the case counts of all shards cannot be
added up there, so that one check is left to scripts/ci_test_parts.py, which
sees every machine's reports.
It prints one line per shard: tests run, failed, skipped, test time. The run's
own pass / fail is the processes' exit codes; this check is about coverage.

`merge` writes one `<assemblies>` document holding every shard's `<assembly>`
element, the shape xunit.console writes, so a reader of one results file
(scripts/ci_test_timings.py) reads the whole run.
"""

import argparse
import sys
import xml.etree.ElementTree as ET


class ShardError(Exception):
    """A report or results file the check cannot use."""


def parse_report(text):
    """A discovery report (format: TestShardTally.Render) as a dict:
    index, count, discovered, selected, classes {name: cases}."""
    values = {}
    classes = {}
    for line in text.splitlines():
        if not line.strip():
            continue
        if line.startswith("class\t"):
            parts = line.split("\t")
            if len(parts) != 3:
                raise ShardError("bad class line %r" % line)
            classes[parts[1]] = int(parts[2])
            continue
        key, sep, value = line.partition("=")
        if not sep:
            raise ShardError("bad line %r" % line)
        values[key] = value
    try:
        index_text, count_text = values["shard"].split("/")
        report = {
            "index": int(index_text),
            "count": int(count_text),
            "discovered": int(values["discovered"]),
            "selected": int(values["selected"]),
            "classes": classes,
        }
    except (KeyError, ValueError) as error:
        raise ShardError("incomplete report (%s)" % error)
    if int(values.get("classes", len(classes))) != len(classes):
        raise ShardError("classes=%s but %d class lines" % (values.get("classes"), len(classes)))
    if sum(classes.values()) != report["selected"]:
        raise ShardError("selected=%d but the class lines add up to %d" % (report["selected"], sum(classes.values())))
    return report


def summarize_xml(root):
    """Counts of one xunit.console results document: total, failed, skipped,
    time (seconds), the set of test classes that produced a result and the
    number of results per class (class_counts)."""
    total = failed = skipped = 0
    seconds = 0.0
    classes = set()
    class_counts = {}
    for assembly in root.iter("assembly"):
        total += int(assembly.get("total", "0") or 0)
        failed += int(assembly.get("failed", "0") or 0) + int(assembly.get("errors", "0") or 0)
        skipped += int(assembly.get("skipped", "0") or 0)
        try:
            seconds += float(assembly.get("time", "0") or 0)
        except ValueError:
            pass
    for test in root.iter("test"):
        cls = test.get("type")
        if not cls:
            head = test.get("name", "").split("(", 1)[0]
            cls = head.rsplit(".", 1)[0]
        classes.add(cls)
        class_counts[cls] = class_counts.get(cls, 0) + 1
    return {"total": total, "failed": failed, "skipped": skipped, "time": seconds,
            "classes": classes, "class_counts": class_counts}


def check(reports, summaries, filtered=False, first=1, of=None):
    """Coverage problems of a sharded run as a list of strings (empty = good).
    `reports` and `summaries` are in shard order; an entry may be a ShardError
    instance for a file that could not be read. `summaries` is None when only
    the reports are looked at. `first` and `of` place the reports in a run
    with more shards than these; its case counts are then not added up."""
    problems = []
    count = of or len(reports)
    good = []
    for position, report in enumerate(reports, first):
        if isinstance(report, ShardError):
            problems.append("shard %d/%d: no usable discovery report: %s" % (position, count, report))
            continue
        if report["index"] != position or report["count"] != count:
            problems.append("shard %d/%d: report is for shard %d/%d"
                            % (position, count, report["index"], report["count"]))
        good.append((position, report))
    if good:
        totals = sorted({report["discovered"] for _, report in good})
        if len(totals) > 1:
            problems.append("the shards discovered different case counts: %s"
                            % ", ".join("shard %d %d" % (p, r["discovered"]) for p, r in good))
        selected = sum(report["selected"] for _, report in good)
        if len(good) == count and len(totals) == 1 and selected != totals[0]:
            problems.append("the shards selected %d cases in all, the assembly has %d" % (selected, totals[0]))
        owner = {}
        for position, report in good:
            for cls in report["classes"]:
                if cls in owner:
                    problems.append("class %s is in shard %d and shard %d" % (cls, owner[cls], position))
                owner[cls] = position
    for position, summary in enumerate(summaries or [], first):
        report = reports[position - first] if position - first < len(reports) else None
        if isinstance(summary, ShardError):
            problems.append("shard %d/%d: no usable results: %s" % (position, count, summary))
            continue
        if filtered or report is None or isinstance(report, ShardError):
            continue
        expected = set(report["classes"])
        ran = summary["classes"]
        missing = sorted(expected - ran)
        extra = sorted(ran - expected)
        if missing:
            problems.append("shard %d/%d: %d selected classes have no result, e.g. %s"
                            % (position, count, len(missing), ", ".join(missing[:5])))
        if extra:
            problems.append("shard %d/%d: %d classes ran that it did not select, e.g. %s"
                            % (position, count, len(extra), ", ".join(extra[:5])))
        # A class may report more results than discovered cases (a Theory whose
        # data cannot be serialized is one discovered case and one result per
        # row), never fewer: fewer means a selected test produced no result.
        counts = summary.get("class_counts", {})
        short = sorted(cls for cls in expected & ran
                       if counts.get(cls, 0) < report["classes"][cls])
        if short:
            problems.append("shard %d/%d: %d classes have fewer results than selected cases, e.g. %s"
                            % (position, count, len(short), ", ".join(
                                "%s (%d of %d)" % (cls, counts.get(cls, 0), report["classes"][cls])
                                for cls in short[:5])))
    return problems


def render_summary(reports, summaries, first=1, of=None):
    count = of or len(summaries)
    lines = []
    total = failed = skipped = 0
    for position, summary in enumerate(summaries, first):
        report = reports[position - first] if position - first < len(reports) else None
        cases = "" if report is None or isinstance(report, ShardError) else \
            " (%d cases in %d classes discovered)" % (report["selected"], len(report["classes"]))
        if isinstance(summary, ShardError):
            lines.append("shard %d/%d: no results%s" % (position, count, cases))
            continue
        total += summary["total"]
        failed += summary["failed"]
        skipped += summary["skipped"]
        lines.append("shard %d/%d: %d tests, %d failed, %d skipped, %.1f s test time%s"
                     % (position, count, summary["total"], summary["failed"],
                        summary["skipped"], summary["time"], cases))
    discovered = [r["discovered"] for r in reports if not isinstance(r, ShardError)]
    lines.append(("all shards" if count == len(summaries) else "these shards")
                 + ": %d tests, %d failed, %d skipped%s"
                 % (total, failed, skipped,
                    "; assembly has %d discovered cases" % discovered[0] if discovered else ""))
    return "\n".join(lines) + "\n"


def read_report(path):
    try:
        with open(path, encoding="utf-8") as handle:
            return parse_report(handle.read())
    except OSError as error:
        return ShardError("cannot read %s: %s" % (path, error))
    except ShardError as error:
        return ShardError("%s: %s" % (path, error))


def read_xml(path):
    try:
        return ET.parse(path).getroot()
    except (ET.ParseError, OSError) as error:
        raise ShardError("cannot read %s: %s" % (path, error))


def merge(roots):
    """One `<assemblies>` element holding every `<assembly>` of `roots`."""
    merged = ET.Element("assemblies")
    for root in roots:
        if root.get("timestamp") and merged.get("timestamp") is None:
            merged.set("timestamp", root.get("timestamp"))
        assemblies = [root] if root.tag == "assembly" else list(root.iter("assembly"))
        for assembly in assemblies:
            merged.append(assembly)
    return merged


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)
    check_parser = sub.add_parser("check", help="prove the shards covered the whole assembly")
    check_parser.add_argument("--reports", nargs="+", required=True)
    check_parser.add_argument("--xml", nargs="+", required=True)
    check_parser.add_argument("--filtered", action="store_true",
                              help="the run was narrowed by a filter: skip the per-class results check")
    check_parser.add_argument("--first", type=int, default=1, metavar="I", help="the first file is shard I (default 1)")
    check_parser.add_argument("--of", type=int, metavar="M", help="of M shards (default: as many as files)")
    merge_parser = sub.add_parser("merge", help="join the shards' xUnit XML files")
    merge_parser.add_argument("out")
    merge_parser.add_argument("xml", nargs="+")
    args = parser.parse_args(argv)

    if args.command == "merge":
        roots = []
        for path in args.xml:
            try:
                roots.append(read_xml(path))
            except ShardError as error:
                print("ci_test_shards: %s" % error)
                return 1
        ET.ElementTree(merge(roots)).write(args.out, encoding="utf-8", xml_declaration=True)
        return 0

    if len(args.reports) != len(args.xml):
        print("ci_test_shards: %d reports but %d results files" % (len(args.reports), len(args.xml)))
        return 2
    reports = [read_report(path) for path in args.reports]
    summaries = []
    for path in args.xml:
        try:
            summaries.append(summarize_xml(read_xml(path)))
        except ShardError as error:
            summaries.append(error)
    of = args.of or len(reports)
    if args.first < 1 or args.first + len(reports) - 1 > of:
        print("ci_test_shards: %d shards from %d on do not fit in %d" % (len(reports), args.first, of))
        return 2
    sys.stdout.write(render_summary(reports, summaries, args.first, of))
    problems = check(reports, summaries, args.filtered, args.first, of)
    for problem in problems:
        print("COVERAGE: %s" % problem)
    if problems:
        print("ci_test_shards: the shards did not cover the suite exactly once (%d problems)" % len(problems))
        return 1
    if of > len(reports):
        print("ci_test_shards: these %d of %d shards ran what they selected" % (len(reports), of))
    else:
        print("ci_test_shards: every discovered case was in exactly one shard")
    return 0


if __name__ == "__main__":
    sys.exit(main())
