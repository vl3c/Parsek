#!/usr/bin/env python3
"""Spike S9: turn the harvested rows into the tables of the report.

Spike branch only (mp/spike-s9, never merged). Run sheet: spikes/r0/S9-RUN.md.

  summarize_s9.py <dir> [--out FILE]   <dir> holds one folder per flown lane, each with the
                                       game's parsek-spike/S9 files (run_s9.py makes them)
  summarize_s9.py --selftest

Prints, as Markdown: the verdict of each question, the class of every debug tool, the milestones
each way completes, and the control. A lane flown twice counts once: the newest folder wins.
Holds tool names, counts, milestone ids and dates only. Exit code 0 whatever the answers are;
2 when a lane is missing or a question was not measured. Stdlib only; writes only --out.
"""

import argparse
import collections
import csv
import io
import os
import re
import sys
import tempfile
import unittest

LANES = ["SPIKE-S9-KSC", "SPIKE-S9-FLIGHT", "SPIKE-S9-MS-RIGHT", "SPIKE-S9-MS-LEFT", "SPIKE-S9-MS-CONSOLE",
         "SPIKE-S9-CONTROL-A", "SPIKE-S9-CONTROL-B"]
WAYS = ["max-progress-right", "max-progress-left", "console-b4d455"]
# From the decompile; nothing in a lane can measure these.
NOT_PRESSED = [
    ("a thrown object", "not observable by an entry point", "thrown from Update on the middle mouse button; its arming switch is seen"),
    ("physics: Save", "entry point, not pressed", "it would write the copy's physics file; hooked"),
    ("console: /targetv", "entry point, not pressed", "it only aims at a vessel; hooked"),
    ("a teleport by another mod that moves the vessel itself", "out of reach", "only stock's own three teleport methods pass PostOrbitSet"),
    ("fill resources", "does not exist", "no stock debug page does it"),
]


def read(path):
    if not os.path.isfile(path):
        return []
    with io.open(path, encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f))


def newest_lanes(root):
    """lane id -> its newest folder ('<lane>-<HHMMSS>')."""
    out = {}
    for name in sorted(os.listdir(root)):
        m = re.match(r"^(SPIKE-S9-.+)-(\d{6})$", name)
        if m and m.group(1) in LANES:
            out[m.group(1)] = os.path.join(root, name)
    return out


def load(root, table):
    rows = []
    for lane, folder in newest_lanes(root).items():
        for r in read(os.path.join(folder, "parsek-spike", "S9", table + ".csv")):
            r["lane"] = lane
            rows.append(r)
    return rows


def verdict(rows):
    """Worst of the rows: FAIL over NOT-MEASURED over PASS; no judged row is NOT-MEASURED."""
    got = {r["verdict"] for r in rows if r["verdict"] != "INFO"}
    for v in ("FAIL", "NOT-MEASURED", "PASS"):
        if v in got:
            return v
    return "NOT-MEASURED"


def md(text):
    return (text or "").replace("|", "/")


def summarize(root):
    lanes = newest_lanes(root)
    checks, tools, stones = load(root, "checks"), load(root, "tools"), load(root, "milestones")
    missing = [l for l in LANES if l not in lanes or not any(c["lane"] == l for c in checks)]
    by = lambda prefix, lane=None: [c for c in checks if c["check"].startswith(prefix) and (lane is None or c["lane"] == lane)]
    questions = [
        ("All hooks were applied", by("s9.hooks")),
        ("Every debug tool leaves the expected lines, once per press", by("s9.press.")),
        ("Ordinary play leaves no debug line", by("s9.control-observed")),
        ("The control contained every step", by("s9.control-steps")),
        ("Each way completes the expected milestones, once", by("s9.milestones.count")),
        ("A mod sees each of those milestones", by("s9.milestones.observed")),
    ]
    out = ["# Spike S9: answers", ""]
    if missing:
        out += ["Lanes with no result: " + ", ".join(missing), ""]
    out += ["| question | answer | rows that are not PASS |", "|---|---|---|"]
    bad = bool(missing)
    for title, rows in questions:
        v = verdict(rows)
        bad = bad or v == "NOT-MEASURED"
        why = sorted({"%s (%s)" % (r["check"], r["lane"]) for r in rows if r["verdict"] not in ("PASS", "INFO")})
        out.append("| %s | %s | %s |" % (title, v, ", ".join(why) or "none"))

    classes = collections.Counter(t["class"] for t in tools)
    out += ["", "## Every tool", "", ", ".join("%s: %d" % kv for kv in sorted(classes.items())) or "none", "",
            "| group | tool | class | count | what each press left | note |", "|---|---|---|---|---|---|"]
    for t in tools:
        out.append("| %s | %s | %s | %s | %s | %s |" % tuple(md(t[k]) for k in ("group", "tool", "class", "verdict", "measured", "note")))
    for c in by("s9.press.legacy.") + by("s9.press.teleport-by-method"):
        out.append("| %s | %s | entry point | %s | %s | %s |" % (c["label"], c["check"][9:], c["verdict"], md(c["measured"]), md(c["note"])))
    for name, cls, note in NOT_PRESSED:
        out.append("| - | %s | %s | - | - | %s |" % (name, cls, note))
    for c in by("s9.legacy-window"):
        out.append("| - | the old cheat window (%s) | %s | INFO | %s | %s |" % (
            c["label"], "absent" if c["measured"].endswith("active=0") else "present", md(c["measured"]), md(c["note"])))

    out += ["", "## Milestones completed outside a flight", "", "| way | milestones | with an entry line | events fired | checks |", "|---|---:|---:|---|---|"]
    for way in WAYS:
        rows = [s for s in stones if s["way"] == way]
        events = ", ".join("%s x%d" % kv for kv in sorted(collections.Counter(s["events"] for s in rows).items()))
        out.append("| %s | %d | %d | %s | %s |" % (way, len(rows), sum(1 for s in rows if s["has_entry_line"] == "true"),
                                                   events or "-", verdict([c for c in by("s9.milestones.") if c["label"] == way])))
    real = [c["measured"] for c in by("s9.control-progress-events") if c["measured"]]
    out += ["", "Reached in a real flight, for comparison: " + ("; ".join(md(r) for r in real) or "not measured"), ""]
    for way in WAYS:
        names = [s["milestone"] for s in stones if s["way"] == way]
        if names:
            out += ["%s: %s" % (way, " ".join(names)), ""]
    out += ["## Control", ""]
    out += ["- %s %s %s: %s %s" % (c["lane"], c["check"], c["verdict"], md(c["measured"]), md(c["note"])) for c in by("s9.control")]
    return "\n".join(out) + "\n", 2 if bad else 0


class SelfTest(unittest.TestCase):
    CHECK = ["session", "seq", "spike", "label", "scene", "check", "verdict", "measured", "limit", "note"]
    TOOL = ["session", "tool", "group", "class", "verdict", "measured", "limit", "note"]
    STONE = ["session", "way", "press", "milestone", "ut", "entry_ut", "events", "completed", "has_entry_line"]

    def write(self, root, lane, stamp, table, header, rows):
        folder = os.path.join(root, "%s-%s" % (lane, stamp), "parsek-spike", "S9")
        os.makedirs(folder, exist_ok=True)
        with io.open(os.path.join(folder, table + ".csv"), "w", encoding="utf-8", newline="") as f:
            w = csv.writer(f)
            w.writerow(header)
            w.writerows(rows)

    def check(self, name, v, label="", measured="m", note=""):
        return ["s", 1, "S9", label, "X", name, v, measured, "", note]

    def full(self, root, stamp="120000", press="PASS", control="PASS"):
        hooks = self.check("s9.hooks", "PASS")
        self.write(root, "SPIKE-S9-KSC", stamp, "checks", self.CHECK, [hooks, self.check("s9.press.max-tech", press),
                   self.check("s9.legacy-window", "INFO", "SPACECENTER", "objects=0 active=0")])
        self.write(root, "SPIKE-S9-KSC", stamp, "tools", self.TOOL, [["s", "max-tech", "max", "entry point", press, "presses=3", "", "a|b"]])
        self.write(root, "SPIKE-S9-FLIGHT", stamp, "checks", self.CHECK, [hooks, self.check("s9.press.teleport-by-method", "PASS")])
        for lane, way in zip(LANES[2:5], WAYS):
            self.write(root, lane, stamp, "checks", self.CHECK, [hooks, self.check("s9.milestones.count", "PASS", way), self.check("s9.milestones.observed", "PASS", way)])
            self.write(root, lane, stamp, "milestones", self.STONE, [["s", way, 1, "Kerbin/Orbit", 1, 1, "Reached+Complete", "true", "true"]])
        for lane in LANES[5:]:
            self.write(root, lane, stamp, "checks", self.CHECK, [hooks, self.check("s9.control-observed", control), self.check("s9.control-steps", "PASS"),
                       self.check("s9.control-progress-events", "INFO", "control", "Reached+Achieved+Complete")])

    def test_a_full_run(self):
        with tempfile.TemporaryDirectory() as t:
            self.full(t)
            text, code = summarize(t)
            self.assertEqual(code, 0)
            self.assertIn("| Ordinary play leaves no debug line | PASS | none |", text)
            self.assertIn("| max | max-tech | entry point | PASS | presses=3 | a/b |", text)
            self.assertIn("| max-progress-left | 1 | 1 | Reached+Complete x1 | PASS |", text)
            self.assertIn("the old cheat window (SPACECENTER) | absent", text)

    def test_an_answer_no_is_not_an_error_and_is_named(self):
        with tempfile.TemporaryDirectory() as t:
            self.full(t, control="FAIL")
            text, code = summarize(t)
            self.assertEqual(code, 0)
            self.assertIn("| Ordinary play leaves no debug line | FAIL | s9.control-observed (SPIKE-S9-CONTROL-A), s9.control-observed (SPIKE-S9-CONTROL-B) |", text)

    def test_a_missing_lane_and_an_unmeasured_tool(self):
        with tempfile.TemporaryDirectory() as t:
            self.full(t, press="NOT-MEASURED")
            self.assertEqual(summarize(t)[1], 2)
        with tempfile.TemporaryDirectory() as t:
            self.full(t)
            os.rename(os.path.join(t, "SPIKE-S9-FLIGHT-120000"), os.path.join(t, "other"))
            text, code = summarize(t)
            self.assertEqual(code, 2)
            self.assertIn("Lanes with no result: SPIKE-S9-FLIGHT", text)

    def test_the_newest_flight_of_a_lane_wins(self):
        with tempfile.TemporaryDirectory() as t:
            self.full(t, press="FAIL")
            self.full(t, stamp="130000")
            self.assertIn("once per press | PASS |", summarize(t)[0])

    def test_headers_match_the_csharp(self):
        src = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "Source", "Parsek", "InGameTests", "Spikes")
        text = "".join(io.open(os.path.join(src, *p), encoding="utf-8").read() for p in
                       (("SpikeCheck.cs",), ("S9", "SpikeS9Driver.cs"), ("S9", "SpikeS9Tests.cs")))
        for header in (self.CHECK, self.TOOL, self.STONE):
            self.assertIn(", ".join('"%s"' % h for h in header), text)


def main(argv):
    if argv == ["--selftest"]:
        return 0 if unittest.TextTestRunner().run(unittest.defaultTestLoader.loadTestsFromTestCase(SelfTest)).wasSuccessful() else 1
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("dir")
    ap.add_argument("--out")
    a = ap.parse_args(argv)
    text, code = summarize(a.dir)
    if a.out:
        with io.open(a.out, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
    else:
        sys.stdout.write(text)
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
