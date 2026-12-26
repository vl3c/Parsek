#!/usr/bin/env python3
"""Report where the time of an xUnit run goes, and gate the slowest tests.

Usage:
    python3 scripts/ci_test_timings.py RESULTS [RESULTS ...] [--top N] [--csv DIR]
        [--summary FILE] [--budget SECONDS [--allowlist FILE] [--recheck SCRIPT]]
        [--shard-weights FILE [--shard-weights-min SECONDS]] [--growth-from FILE]

RESULTS is either the xUnit v2 console XML (`xunit.console.exe ... -xml FILE`,
root element `assemblies`) or a VSTest `.trx` file (`dotnet test --logger trx`,
root element `TestRun`); the format is read from the root element, not the
file name. Several files (one per shard of a sharded run,
scripts/cloud-test.sh CLOUD_TEST_SHARDS=N) are read as one run.

The report gives the test count and summed test time, how many tests ran
longer than 10 s, 1 s and 0.1 s and how much time they took, the N slowest
tests and the N slowest classes. `--csv DIR` also writes class-timings.csv and
slowest-tests.csv (every class and every test, slowest first) into DIR.
`--summary FILE` appends the report as GitHub-flavoured markdown, for
$GITHUB_STEP_SUMMARY.

`--shard-weights FILE` writes the class weights the sharded run balances its
shards by (scripts/test-shard-weights.txt, read by
Source/Parsek.Tests/TestShardFramework.cs): every class whose tests took at
least --shard-weights-min seconds (default 0.5) with its seconds, and a
`default` line, the mean time of the classes it leaves out. Refresh it from a
serial run's results when the shards drift apart; it changes only how even
they are, never which tests run.

Without --budget it is a report only: a missing or unreadable results file
prints one line and exits 0, because a run that wrote no results already
failed in the step that ran it.

With `--budget SECONDS` it is also a gate (owner decision: a single test over
10 s fails the run unless it is pinned). Every test whose time is over the
budget and is not on the allowlist (`--allowlist FILE`, normally
scripts/slow-tests-allowlist.txt) is printed with its time and the run exits
1; so does a missing or unreadable results file, since then nothing was
checked. The allowlist is one test per line, `<display name><TAB><seconds>`,
`#` comments and blank lines ignored. A test is keyed by its full display
name as the results file gives it, so each case of a Theory (its name carries
its arguments) is pinned on its own, and a renamed test or a changed argument
is a new key. The seconds are what the test measured when it was pinned:
informational, not a ceiling. Three report-only lines keep the list honest: a
pinned test that ran over 1.5 times its pin, a pinned test now within the
budget (drop it), and a pinned test absent from the results (renamed or
deleted, or filtered out of this run; drop it if it is gone). Keep the budget
for the slowest runner CI uses: a test pinned at 8 s on a fast box can take
over 10 s on a busy one.

`--recheck SCRIPT` (with --budget) gives a test that ran over the budget a
second measurement before it fails the run. The times are wall time, and the
PC runs up to three test jobs at once, so a loaded box reds tests that take a
second on a quiet one (four pull requests that touched no test were red that
way on 2026-12-21, each on different names). The script (scripts/cloud-test.sh,
started with CLOUD_TEST_NO_BUILD=1 and CLOUD_TEST_SHARDS=1) runs just the
tests over the budget, one after another in one process (of a Theory only the
cases over it, by PARSEK_TEST_ONLY_CASES, Source/Parsek.Tests/TestShardFramework.cs),
and a test fails the gate only when it is over the budget again. A test that did not
pass or did not run in the second measurement still fails: nothing was shown
for it. A test that is slow by itself is over both times.

The second measurement also learns how fast the machine is, so that the same
test does not pass on one runner and fail on the next: GitHub's hosted machines
differ by almost half. It runs REFERENCE_TEST, a fixed amount of work, in the same
process, and on a machine that needs longer for it than REFERENCE_SECONDS the
budget of the second measurement grows by the same factor, at most
MAX_MACHINE_FACTOR, so a test that is really slow fails on every machine. A
fast machine does not lower the budget, and without a reference time the
budget stays as it is.

`--growth-from FILE` compares the time of the whole run with a weights file
(scripts/test-shard-weights.txt, the class times of the run it was made from)
and warns, never fails, when the suite takes over GROWTH_WARNING more: many
new tests that are each within the budget slow a run as much as one slow test.
The machine's speed is taken out first: it is the median, over the classes
both runs hold, of the time now over the time in the file, so a slow runner
does not warn and most classes would have to grow together to hide a growth.
The warning names the classes that grew most, and on GitHub Actions it is an
annotation on the run. A class only the file holds (deleted, or on another
branch) counts on neither side. Growth that is wanted is taken over by
refreshing the file with --shard-weights.

The work is split into pure functions (parse -> aggregate -> render, and
parse_allowlist -> evaluate_budget -> apply_recheck -> render_budget) so each
part is tested on its own.
"""

import argparse
import csv
import os
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

THRESHOLDS = (10.0, 1.0, 0.1)
DEFAULT_TOP = 25
GROWTH_FACTOR = 1.5
SHARD_WEIGHT_MIN = 0.5
# Source/Parsek.Tests/TestSpeedReferenceTests.cs, and what it takes on a usual GitHub-hosted runner.
REFERENCE_TEST = "Parsek.Tests.TestSpeedReferenceTests.AFixedAmountOfWork"
REFERENCE_SECONDS = 1.6
MAX_MACHINE_FACTOR = 1.5
# The longest a pinned test may take: one that cannot be split (owner, 2026-12-24).
MAX_PIN_SECONDS = 20.0
# --growth-from: the growth of the whole suite that warns, the least seconds a class takes in the
# weights file to measure the machine by, how many such classes that needs, and the classes named.
GROWTH_WARNING = 0.15
GROWTH_CLASS_MIN = 1.0
GROWTH_CLASSES_NEEDED = 20
GROWTH_TOP = 10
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


class AllowlistError(Exception):
    """The allowlist file is missing or has a line this script cannot read."""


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


def render_shard_weights(agg, min_seconds=SHARD_WEIGHT_MIN):
    """The shard weights file: classes at or over `min_seconds`, slowest first,
    and the mean of the rest as `default`."""
    listed = [(cls, seconds) for cls, _count, seconds in agg["classes"] if seconds >= min_seconds]
    rest = [seconds for _cls, _count, seconds in agg["classes"] if seconds < min_seconds]
    default = sum(rest) / len(rest) if rest else 0.0
    lines = ["# Measured seconds per test class, for balancing the shards of a sharded",
             "# xUnit run (scripts/cloud-test.sh CLOUD_TEST_SHARDS=N). Written by",
             "#   python3 scripts/ci_test_timings.py RESULTS --shard-weights scripts/test-shard-weights.txt",
             "# from a whole-suite run. Classes under %g s are left out and weigh `default`," % min_seconds,
             "# the mean of the classes left out. Weights move only how even the shards are.",
             "default\t%.3f" % default]
    lines += ["%s\t%.3f" % (cls, seconds) for cls, seconds in listed]
    return "\n".join(lines) + "\n"


def parse_shard_weights(text):
    """A weights file as ({class: seconds}, default seconds)."""
    weights = {}
    default = 0.0
    for line in text.splitlines():
        if not line.strip() or line.startswith("#"):
            continue
        name, _sep, seconds = line.rpartition("\t")
        if name == "default":
            default = float(seconds)
        else:
            weights[name] = float(seconds)
    return weights, default


def evaluate_growth(agg, weights, default):
    """How much longer the run took than the weights file says, on the machine
    the file was made on: speed (this machine's time over that one's), before
    and after (seconds, both on that machine), growth (0.15 = 15% more) and
    classes [(class, before, after)], the ones that grew, most first; before
    is None for a class the file does not name. None when the run holds too
    few of the file's classes to tell the machine's speed."""
    ratios = sorted(seconds / weights[cls] for cls, _count, seconds in agg["classes"]
                    if weights.get(cls, 0.0) >= GROWTH_CLASS_MIN)
    if len(ratios) < GROWTH_CLASSES_NEEDED or ratios[len(ratios) // 2] <= 0:
        return None
    speed = ratios[len(ratios) // 2]
    before = after = 0.0
    grown = []
    for cls, _count, seconds in agg["classes"]:
        was, now = weights.get(cls), seconds / speed
        before += default if was is None else was
        after += now
        if now > (default if was is None else was):
            grown.append((cls, was, now))
    grown.sort(key=lambda row: (-(row[2] - (default if row[1] is None else row[1])), row[0]))
    return {"speed": speed, "before": before, "after": after,
            "growth": after / before - 1.0 if before > 0 else 0.0, "classes": grown}


def render_growth(growth, path):
    if growth is None:
        return "Whole suite: not compared, the run holds too few of the classes in %s.\n" % path
    percent = 100.0 * growth["growth"]
    if growth["growth"] <= GROWTH_WARNING:
        return ("Whole suite: %.0f s of test time against %.0f s in %s (%+.0f%%, machine speed taken out).\n"
                % (growth["after"], growth["before"], path, percent))
    lines = ["WARNING: the whole suite takes %.0f%% longer than when %s was made: %.0f s of test time, was %.0f s "
             "(machine speed taken out). Classes that grew most:"
             % (percent, path, growth["after"], growth["before"])]
    for cls, was, now in growth["classes"][:GROWTH_TOP]:
        lines.append("  %8.1f s, %s  %s" % (now, "not in the file" if was is None else "was %.1f s" % was, cls))
    lines.append("  Make them faster, or refresh the file with --shard-weights and say so in the pull request.")
    return "\n".join(lines) + "\n"


def growth_annotation(growth, path):
    """The warning as a GitHub Actions annotation, empty when there is none."""
    if growth is None or growth["growth"] <= GROWTH_WARNING:
        return ""
    text = render_growth(growth, path).strip().replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")
    return "::warning title=The unit tests got slower::%s\n" % text


def report_growth(agg, path, summary=None):
    """Compares `agg` with the weights file at `path`, prints the result (with
    the annotation on GitHub Actions) and appends it to the `summary` file."""
    try:
        with open(path, encoding="utf-8") as handle:
            growth = evaluate_growth(agg, *parse_shard_weights(handle.read()))
    except (OSError, ValueError) as error:
        text = "Whole suite: not compared, cannot read %s: %s\n" % (path, error)
    else:
        text = render_growth(growth, path)
        if os.environ.get("GITHUB_ACTIONS") == "true":
            sys.stdout.write(growth_annotation(growth, path))
    sys.stdout.write(text)
    if summary:
        with open(summary, "a", encoding="utf-8") as handle:
            handle.write("## Time of the whole suite\n\n```\n" + text + "```\n\n")


def budget_key(name):
    """The name a test is pinned and matched by. xunit.console's XML writes a
    Theory argument's quotes escaped (`fixture: \\"C1Career\\"`), a VSTest .trx
    writes them plain (`fixture: "C1Career"`); both read as the plain form, so
    one allowlist line matches the same case in either results format."""
    return name.replace('\\"', '"')


def parse_allowlist(text):
    """The allowlist as {display name: pinned seconds}. Raises AllowlistError
    on a line without a TAB and a number, or on a name listed twice."""
    pins = {}
    for number, raw in enumerate(text.splitlines(), 1):
        line = raw.rstrip("\r")
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        name, sep, seconds_text = line.rpartition("\t")
        name = budget_key(name.strip())
        if not sep or not name:
            raise AllowlistError("line %d: expected <test display name><TAB><seconds>: %r" % (number, line))
        try:
            seconds = float(seconds_text)
        except ValueError:
            raise AllowlistError("line %d: %r is not a number of seconds" % (number, seconds_text))
        if name in pins:
            raise AllowlistError("line %d: %s is listed twice" % (number, name))
        pins[name] = seconds
    return pins


def read_allowlist(path):
    if path is None:
        return {}
    try:
        with open(path, encoding="utf-8") as handle:
            return parse_allowlist(handle.read())
    except OSError as error:
        raise AllowlistError("cannot read %s: %s" % (path, error))


def evaluate_budget(tests, budget, pins, growth=GROWTH_FACTOR):
    """The gate's findings as a dict of lists, each slowest first:
    offenders [(name, seconds)]: over the budget and not pinned (these fail);
    grown [(name, seconds, pin)]: pinned and over `growth` times the pin;
    under [(name, seconds, pin)]: pinned but within the budget now;
    absent [(name, pin)]: pinned but not in the results.
    A name that occurs more than once (the same case in two files) counts
    with its longest time."""
    longest = {}
    for test in tests:
        key = budget_key(test.name)
        if test.seconds > longest.get(key, -1.0):
            longest[key] = test.seconds
    offenders, grown, under, absent = [], [], [], []
    for name, seconds in longest.items():
        pin = pins.get(name)
        if pin is None:
            if seconds > budget:
                offenders.append((name, seconds))
            continue
        if seconds <= budget:
            under.append((name, seconds, pin))
        elif seconds > growth * pin:
            grown.append((name, seconds, pin))
    for name, pin in pins.items():
        if name not in longest:
            absent.append((name, pin))
    by_time = lambda row: (-row[1], row[0])
    return {"budget": budget, "growth": growth,
            "offenders": sorted(offenders, key=by_time), "grown": sorted(grown, key=by_time),
            "under": sorted(under, key=by_time), "absent": sorted(absent, key=by_time)}


def method_filters(offenders):
    """The `-method` arguments that select the offenders' test methods.
    xunit.console has no filter by argument: PARSEK_TEST_ONLY_CASES narrows a
    Theory to its slow cases."""
    methods = sorted({name.split("(", 1)[0] for name, _seconds in offenders})
    args = []
    for method in methods:
        args += ["-method", method]
    return args


def reference_seconds(tests):
    """The longest time of the passed reference test in `tests`, None without one."""
    times = [t.seconds for t in tests
             if budget_key(t.name) == REFERENCE_TEST and t.result.lower() in ("pass", "passed") and t.seconds > 0]
    return max(times) if times else None


def machine_factor(reference):
    """How much slower than a usual runner the machine is, from 1 to
    MAX_MACHINE_FACTOR; 1 without a reference time."""
    if reference is None:
        return 1.0
    return min(MAX_MACHINE_FACTOR, max(1.0, reference / REFERENCE_SECONDS))


def apply_recheck(result, rechecked):
    """`result` with every offender that passed within the budget of this
    machine (the budget times machine_factor) in the second measurement moved to `cleared` [(name, first seconds, second seconds)]. An
    offender that is over the budget again, did not pass, or is not in
    `rechecked` stays one; `again` holds its second time, None when it has
    none."""
    reference = reference_seconds(rechecked)
    limit = result["budget"] * machine_factor(reference)
    second = {}
    for test in rechecked:
        key = budget_key(test.name)
        passed = test.result.lower() in ("pass", "passed")
        seconds, was_passed = second.get(key, (-1.0, True))
        second[key] = (max(seconds, test.seconds), was_passed and passed)
    offenders, cleared, again = [], [], {}
    for name, seconds in result["offenders"]:
        time, passed = second.get(name, (None, False))
        if passed and time <= limit:
            cleared.append((name, seconds, time))
        else:
            offenders.append((name, seconds))
            again[name] = time if passed else None
    return dict(result, offenders=offenders, cleared=cleared, again=again,
                reference=reference, limit=limit)


def run_recheck(script, offenders):
    """The offenders' second measurement as a list of TestTiming, empty when
    the run wrote no results (every offender then stays one)."""
    with tempfile.TemporaryDirectory() as folder:
        out = os.path.join(folder, "recheck.xml")
        names = [name for name, _seconds in offenders] + [REFERENCE_TEST]
        only = os.path.join(folder, "only.txt")
        with open(only, "w", encoding="utf-8", newline="\n") as handle:
            handle.write("\n".join(names) + "\n")
        env = dict(os.environ, CLOUD_TEST_NO_BUILD="1", CLOUD_TEST_SHARDS="1", CLOUD_TEST_PART="",
                   PARSEK_TEST_ONLY_CASES=only)
        print("Re-running %d tests over the budget on their own." % len(offenders), flush=True)
        try:
            # The exit code is not read: a test that fails here shows in the results.
            subprocess.run([script] + method_filters(offenders + [(REFERENCE_TEST, 0.0)]) + ["-xml", out], env=env)
            return parse_results(out)
        except (OSError, ResultsError) as error:
            print("ci_test_timings: the second measurement gave no results: %s" % error)
            return []


def render_budget(result, allowlist_path):
    budget = format_threshold(result["budget"])
    listed = allowlist_path or "the allowlist"
    lines = []
    if "limit" in result:
        if result["reference"] is None:
            lines.append("Second run: the reference test gave no time, so the budget stays %s." % budget)
        else:
            lines.append("Second run: the reference test took %.2f s here and %.2f s on a usual runner, "
                         "so the budget on this machine is %.1f s."
                         % (result["reference"], REFERENCE_SECONDS, result["limit"]))
    if result["offenders"]:
        lines.append("FAIL: %d tests ran over the %s budget and are not on %s:"
                     % (len(result["offenders"]), budget, listed))
        again = result.get("again", {})
        for name, seconds in result["offenders"]:
            note = ""
            if name in again:
                note = ("   (second run: did not run or did not pass)" if again[name] is None
                        else "   (second run: %.2f s)" % again[name])
            lines.append("  %9.2f s  %s%s" % (seconds, name, note))
        lines.append("  Split the test or make it faster. One that cannot be split is pinned: add `<display name><TAB><seconds>` to %s." % listed)
    else:
        lines.append("Budget: no unpinned test over %s." % budget)
    if result.get("cleared"):
        lines.append("Report: %d tests ran over %s in the suite and within the budget of this machine on their own:"
                     % (len(result["cleared"]), budget))
        for name, seconds, second in result["cleared"]:
            lines.append("  %9.2f s, then %.2f s  %s" % (seconds, second, name))
    if result["grown"]:
        lines.append("Report: %d pinned tests ran over %g times their pin:" % (len(result["grown"]), result["growth"]))
        for name, seconds, pin in result["grown"]:
            lines.append("  %9.2f s (pinned %.2f s)  %s" % (seconds, pin, name))
    if result["under"]:
        lines.append("Report: %d pinned tests are within %s now; drop them from %s:"
                     % (len(result["under"]), budget, listed))
        for name, seconds, pin in result["under"]:
            lines.append("  %9.2f s (pinned %.2f s)  %s" % (seconds, pin, name))
    if result["absent"]:
        lines.append("Report: %d pinned tests are not in the results (renamed, deleted or filtered out); "
                     "drop them from %s if they are gone:" % (len(result["absent"]), listed))
        for name, pin in result["absent"]:
            lines.append("  (pinned %.2f s)  %s" % (pin, name))
    return "\n".join(lines) + "\n"


def render_budget_markdown(result, allowlist_path):
    return "## Test time budget\n\n```\n" + render_budget(result, allowlist_path) + "```\n\n"


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("results", nargs="+", help="xUnit v2 console XML or VSTest .trx files, read as one run")
    parser.add_argument("--top", type=int, default=DEFAULT_TOP, help="rows in each list (default %d)" % DEFAULT_TOP)
    parser.add_argument("--csv", metavar="DIR", help="also write class-timings.csv and slowest-tests.csv here")
    parser.add_argument("--summary", metavar="FILE", help="append the report as markdown (e.g. $GITHUB_STEP_SUMMARY)")
    parser.add_argument("--budget", type=float, metavar="SECONDS",
                        help="fail when a test not on the allowlist ran longer than this")
    parser.add_argument("--allowlist", metavar="FILE", help="tests pinned over the budget (with --budget)")
    parser.add_argument("--recheck", metavar="SCRIPT",
                        help="measure a test over the budget again on its own with this script (with --budget)")
    parser.add_argument("--shard-weights", metavar="FILE", help="write the class weights the sharded run balances by")
    parser.add_argument("--shard-weights-min", type=float, default=SHARD_WEIGHT_MIN, metavar="SECONDS",
                        help="leave out classes under this (default %g)" % SHARD_WEIGHT_MIN)
    parser.add_argument("--growth-from", metavar="FILE",
                        help="warn when the whole run takes much longer than this weights file says")
    args = parser.parse_args(argv)
    top = max(args.top, 0)
    gating = args.budget is not None
    if args.allowlist and not gating:
        parser.error("--allowlist needs --budget")
    if args.recheck and not gating:
        parser.error("--recheck needs --budget")

    pins = {}
    if gating:
        try:
            pins = read_allowlist(args.allowlist)
        except AllowlistError as error:
            print("ci_test_timings: %s" % error)
            return 2

    tests = []
    unread = 0
    for path in args.results:
        try:
            tests.extend(parse_results(path))
        except ResultsError as error:
            unread += 1
            print("ci_test_timings: %s; %s." % (error, "nothing to check" if gating else "no timing report"))
    if unread == len(args.results) and not gating:
        return 0
    if unread and gating:
        print("ci_test_timings: FAIL: %d of %d results files could not be read, so the budget was not checked."
              % (unread, len(args.results)))
        return 1

    agg = aggregate(tests)
    sys.stdout.write(render_text(agg, top))
    if args.growth_from:
        sys.stdout.write("\n")
        report_growth(agg, args.growth_from, args.summary)
    if args.csv:
        write_csv(agg, args.csv)
    if args.shard_weights:
        with open(args.shard_weights, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(render_shard_weights(agg, args.shard_weights_min))
    result = evaluate_budget(tests, args.budget, pins) if gating else None
    if result is not None and result["offenders"] and args.recheck:
        sys.stdout.flush()
        result = apply_recheck(result, run_recheck(args.recheck, result["offenders"]))
    if result is not None:
        sys.stdout.write("\n" + render_budget(result, args.allowlist))
    if args.summary:
        with open(args.summary, "a", encoding="utf-8") as handle:
            handle.write(render_markdown(agg, top))
            if result is not None:
                handle.write(render_budget_markdown(result, args.allowlist))
    return 1 if result is not None and result["offenders"] else 0


if __name__ == "__main__":
    sys.exit(main())
