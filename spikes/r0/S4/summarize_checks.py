#!/usr/bin/env python3
"""Spikes S4a, S4b, S5: turn the harvested check rows into the answer table.

Spike branch only (mp/spike-s4-s5, never merged). Run sheet: spikes/r0/S4-S5-RUN.md.

  summarize_checks.py <dir> [--out FILE]   <dir> holds one folder per flown lane, each with the
                                           game's parsek-spike/ tree (run_s4_s5.py makes them)
  summarize_checks.py --selftest

Prints, as Markdown: what each question decides, every check, and the comparison of the ground
heights between processes. Exit code 0 whatever the answers are; 2 when nothing was measured.
Stdlib only; reads files, writes only --out.
"""

import argparse
import collections
import csv
import io
import os
import sys
import tempfile
import unittest

RANK = {"PASS": 0, "INFO": 0, "FAIL": 2, "NOT-MEASURED": 1}

# question -> (check name prefixes, what a yes decides, what a no decides)
QUESTIONS = [
    ("S4a: the KSC is steered by the fields the move writes", ["s4a.move-preconditions"],
     "S4b may run", "stop: read the note, the move must be rewritten first"),
    ("S4a: the entered game is current at the scene request", ["s4a.game-at-request"],
     "R1-04 and R2-04 decide and apply at onGameSceneLoadRequested", "they need the later event named in the way table"),
    ("S4a: a save can be turned back at the main menu", ["s4a.turn-back-stays", "s4a.turn-back-file", "s4a.resume-works"],
     "R2-02 refuses a race save before any scene loads", "R2-02 takes its fallback"),
    ("S4b: the KSC moves at the scene request", ["s4b.applied", "s4b.apply-time", "s4b.city-", "s4b.ground-shape", "s4b.spawn-point"],
     "R2-04 uses that hook, no terrain rebuild", "try the SPIKE-S4B-LIVE result, then the fallbacks"),
    ("S4b: launches work there", ["s4b.launch-position", "s4b.launch-intact", "s4b.launch-no-exceptions"],
     "the working KSC can be a player's home", "owner question: a new launch site with the stock KSC"),
    ("S4b: recovery pays as at the stock KSC", ["s4b.recovery-factor", "s4b.recovery-funds", "s4b.recovery-origin", "s4b.recovery-1km"],
     "R2-11 keeps stock's formula", "R2-11 must correct the distance"),
    ("S4b: the Space Center works there", ["s4b.camera", "s4b.buildings", "s4b.click", "s4b.no-exceptions", "s4b.terrain-loops"],
     "no extra work beyond the camera height", "R2-04 fixes what the failed row names"),
    ("S4b: the career save is untouched", ["s4b.save-ids", "s4b.facility-levels", "s4b.launch-sites"],
     "R2 needs no save change", "R2 must remap ids"),
    ("S4b: the stock KSC comes back exactly", ["s4b.restore-", "s4b.far-ground-untouched"],
     "race and single player can share one process", "leaving a race must restart the game"),
    ("S5: three copies are cheap enough", ["s5.clone-time", "s5.clone-memory", "s5.frame-"],
     "R2-06 builds full copies", "simpler meshes, or a copy built only within 50 km"),
    ("S5: copies are solid and inert", ["s5.copy-", "s5.landed-at", "s5.crash", "s5.stock-registries"],
     "R2-06 and R2-07 use the same component list", "the failed row names what survived"),
    ("S5: copies leave the other ground alone", ["s5.stock-ksc-ground-untouched", "s5.far-ground-untouched", "s5.remove-restores-ground", "s5.ground-level", "s5.terrain-mesh"],
     "R2-03 clones the stock ground patch", "R2-03 ships its own height data"),
]


def read_rows(path):
    with io.open(path, encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f))


def find(root, name):
    out = []
    for base, _dirs, files in sorted(os.walk(root)):
        if name in files:
            out.append(os.path.join(base, name))
    return out


def lane_of(root, path):
    return os.path.relpath(path, root).replace("\\", "/").split("/")[0]


def load_checks(root):
    rows = []
    for path in find(root, "checks.csv"):
        for r in read_rows(path):
            r["lane"] = lane_of(root, path)
            rows.append(r)
    return rows


def answer(rows, prefixes):
    """YES / NO / NOT MEASURED plus the rows that decided it."""
    hits = [r for r in rows if r["verdict"] != "INFO" and any(r["check"].startswith(p) for p in prefixes)]
    if not hits:
        return "NOT MEASURED", []
    bad = [r for r in hits if r["verdict"] == "FAIL"]
    if bad:
        return "NO", bad
    missing = [r for r in hits if r["verdict"] == "NOT-MEASURED"]
    if missing:
        return "NOT MEASURED", missing
    return "YES", hits


def compare_heights(root, spike):
    """Height rows by (label, point): one line per pair of processes. S5 holds the gate."""
    by_process = collections.OrderedDict()
    for path in find(root, "heights.csv"):
        if ("/" + spike + "/") not in path.replace("\\", "/"):
            continue
        for r in read_rows(path):
            key = lane_of(root, path) + " " + r["session"]
            by_process.setdefault(key, {})[(r["label"], r["point"], r["lat"], r["lon"])] = r["bits"]
    names = list(by_process)
    if not names:
        return []
    lines = []
    first = by_process[names[0]]
    for other in names[1:]:
        o = by_process[other]
        shared = [k for k in first if k in o]
        differ = [k for k in shared if first[k] != o[k]]
        complete = len(shared) == len(first) == len(o)
        verdict = "PASS" if shared and complete and not differ else "FAIL"
        lines.append((verdict, names[0], other, len(shared), len(differ), complete))
    return lines or [("NOT-MEASURED", names[0], "(no second process)", len(first), 0, False)]


def summarize(root):
    rows = load_checks(root)
    out = ["# Spikes S4 and S5: answers", "", "| question | answer | decides | rows |", "|---|---|---|---|"]
    for title, prefixes, yes, no in QUESTIONS:
        verdict, why = answer(rows, prefixes)
        cell = yes if verdict == "YES" else no if verdict == "NO" else "fly the lane again"
        shown = "" if verdict == "YES" else "; ".join(sorted({"%s (%s)" % (r["check"], r["label"]) for r in why})[:6])
        out.append("| %s | %s | %s | %s |" % (title, verdict, cell, shown or "%d checks" % len(why)))
    heights = compare_heights(root, "S5")
    gate = "NOT MEASURED" if not heights or heights[0][0] == "NOT-MEASURED" else "YES" if all(h[0] == "PASS" for h in heights) else "NO"
    out.append("| S5: a copy's ground is the same in every process | %s | %s | %d comparisons |" % (
        gate, "R2-03 clones the stock ground patch" if gate == "YES" else "R2-03 ships its own height data" if gate == "NO" else "fly SPIKE-S5-HEIGHTS",
        len([h for h in heights if h[0] != "NOT-MEASURED"])))
    out += ["", "## Heights between processes (S5, 150 points)", "", "| verdict | process | other | shared points | different | complete |", "|---|---|---|---:|---:|---|"]
    out += ["| %s | %s | %s | %d | %d | %s |" % h for h in heights]
    out += ["", "## Every check", "", "| lane | label | check | verdict | measured | limit | note |", "|---|---|---|---|---|---|---|"]
    for r in rows:
        out.append("| " + " | ".join(r[k].replace("|", "/") for k in ("lane", "label", "check", "verdict", "measured", "limit", "note")) + " |")
    totals = collections.Counter(r["verdict"] for r in rows)
    out += ["", "Totals: " + (", ".join("%s %d" % kv for kv in sorted(totals.items())) or "no rows")]
    return "\n".join(out) + "\n", len(rows)


class SelfTest(unittest.TestCase):
    HEAD = "session,seq,spike,label,scene,check,verdict,measured,limit,note\n"
    HEIGHTS = "session,label,point,lat,lon,height_m,bits\n"

    def tree(self, files):
        root = tempfile.mkdtemp()
        self.addCleanup(lambda: __import__("shutil").rmtree(root))
        for rel, text in files.items():
            path = os.path.join(root, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with io.open(path, "w", encoding="utf-8", newline="") as f:
                f.write(text)
        return root

    def test_one_fail_answers_no_and_is_named(self):
        root = self.tree({"L1/parsek-spike/S4b/checks.csv": self.HEAD
                          + "s,1,S4b,site1,SPACECENTER,s4b.restore-heights,PASS,0,0,\n"
                          + "s,2,S4b,site1,SPACECENTER,s4b.far-ground-untouched,FAIL,1 of 4,0,\n"})
        text, n = summarize(root)
        self.assertEqual(n, 2)
        self.assertIn("comes back exactly | NO | leaving a race must restart the game | s4b.far-ground-untouched (site1)", text)
        self.assertIn("launches work there | NOT MEASURED", text)

    def test_info_rows_never_answer(self):
        self.assertEqual(answer([{"check": "s5.clone-time", "verdict": "INFO"}], ["s5.clone"])[0], "NOT MEASURED")

    def test_not_measured_beats_pass(self):
        rows = [{"check": "a.b", "verdict": "PASS"}, {"check": "a.c", "verdict": "NOT-MEASURED"}]
        self.assertEqual(answer(rows, ["a."])[0], "NOT MEASURED")

    def test_heights_two_processes(self):
        a = self.HEIGHTS + "p1,site1,0,1,2,3.5,AA\np1,site1,1,1,3,3.5,AB\n"
        same = self.HEIGHTS + "p2,site1,0,1,2,3.5,AA\np2,site1,1,1,3,3.5,AB\n"
        diff = same.replace("AB", "AC")
        short = self.HEIGHTS + "p2,site1,0,1,2,3.5,AA\n"
        for other, want in ((same, "PASS"), (diff, "FAIL"), (short, "FAIL")):
            root = self.tree({"L1/parsek-spike/S5/heights.csv": a, "L2/parsek-spike/S5/heights.csv": other,
                              "L2/parsek-spike/S4b/heights.csv": diff})
            self.assertEqual([h[0] for h in compare_heights(root, "S5")], [want])

    def test_one_process_is_no_answer(self):
        root = self.tree({"L1/parsek-spike/S5/heights.csv": self.HEIGHTS + "p1,site1,0,1,2,3.5,AA\n"})
        self.assertEqual(compare_heights(root, "S5")[0][0], "NOT-MEASURED")
        self.assertIn("same in every process | NOT MEASURED", summarize(root)[0])


def main(argv):
    if argv == ["--selftest"]:
        return 0 if unittest.TextTestRunner().run(unittest.defaultTestLoader.loadTestsFromTestCase(SelfTest)).wasSuccessful() else 1
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("dir")
    ap.add_argument("--out")
    a = ap.parse_args(argv)
    text, n = summarize(a.dir)
    if a.out:
        with io.open(a.out, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
    sys.stdout.write(text)
    return 0 if n else 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
