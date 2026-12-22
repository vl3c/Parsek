#!/usr/bin/env python3
"""Spike S6: turn the harvested check rows into the answer table.

Spike branch only (mp/spike-s6, never merged). Run sheet: spikes/r0/S6-RUN.md.

  summarize_s6.py <dir> [--out FILE]   <dir> holds one folder per flown lane, each with the
                                       game's parsek-spike/ tree (run_s6.py makes them)
  summarize_s6.py --selftest

Exit code 0 whatever the answers are; 2 when nothing was measured. Stdlib only.
"""

import argparse
import collections
import csv
import io
import os
import shutil
import sys
import tempfile
import unittest

# question, checks as "name" or "name@label prefix", what a yes decides, what a no decides
QUESTIONS = [
    ("Our window opens in place of stock's", ["s6.opens-first", "s6.lock", "s6.kept-is-stock"],
     "R1-14 swaps newGameBtn.onTap", "R1-14 patches MainMenu.NewGame instead"),
    ("It is made of stock's own sprites and fonts", ["s6.look-from-stock", "s6.width-as-stock"],
     "R1-14 to R1-17 build pages this way", "the note names what stock's window does not use"),
    ("Singleplayer is stock's window, unchanged", ["s6.stock-unchanged", "s6.one-lock"],
     "nothing to do", "R1-14 must not ship like this"),
    ("Arrow keys and Enter work", ["s6.arrows-reach-all", "s6.menu-highlight", "s6.enter-"],
     "MenuNavigation is enough", "s6.enter-on-cancel: compare it with stock's own row; the others: R1-14 adds its own order"),
    ("The menu behind sleeps, and wakes on every way out", ["s6.menu-asleep", "s6.nothing-behind", "s6.exit-", "s6.back-to-first"],
     "one lock, released by every button and by OnDismiss", "the label names the way out that leaks"),
    ("A pasted 200 character path works and is kept", ["s6.paste-200", "s6.typed-kept", "s6.next-waits-for-path"],
     "R1-15 and R1-17 use stock's text field", "a paste button beside the field"),
    ("The difficulty panel hands its values back", ["s6.alone", "s6.page-back", "s6.values", "s6.edits-survive-cancel", "s6.defaults-kept", "s6.preset-comes-back"],
     "R1-15 opens stock's panel", "R1-15 offers the four presets"),
    ("Escape on the panel leaves the page up", ["s6.page-survives@panel-escape"],
     "R1-15 opens the page inside the callback", "R1-15 opens it a frame later (see s6.page-survives-deferred)"),
    ("Windows follow the UI scale and stay on the screen", ["s6.follows-scale", "s6.fits-screen"],
     "no work", "the label names the page that needs a smaller layout"),
    ("The bodies are readable at the main menu", ["s6.bodies"], "R2-02 checks Kerbin there", "R2-02 checks at the Space Center"),
    ("A race is made and refused as it should be", ["s6.refused-in-place", "s6.race-active", "s6.lock-gone"],
     "R1-15 calls ParsekRaceSetup.Create", "see the note"),
    ("The five edits reach the running game and the save", ["s6.difficulty-in-game", "s6.difficulty-in-save"],
     "R1-10 records what is played", "presets replace the panel"),
    ("Continue leads back into the race", ["s6.listed", "s6.same-race"],
     "R1-26 calls stock's Resume Saved code", "R1-26 loads by itself"),
    ("The skin copy is cheap", ["s6.skin-time", "s6.skin-memory"], "R4-09 copies at first use", "R4-09 copies fewer styles"),
    ("The menu's tech tree is the R&D building's", ["s6.tree-menu-is-rnd"],
     "R1-20 checks at the main menu", "R1-20 checks at the first Space Center entry"),
]


def load_checks(root):
    rows = []
    for base, _dirs, files in sorted(os.walk(root)):
        if "checks.csv" in files:
            path = os.path.join(base, "checks.csv")
            with io.open(path, encoding="utf-8", newline="") as f:
                for r in csv.DictReader(f):
                    r["lane"] = os.path.relpath(path, root).replace("\\", "/").split("/")[0]
                    rows.append(r)
    return rows


def matches(row, want):
    name, _, label = want.partition("@")
    exact = not name.endswith("-")
    hit = row["check"] == name if exact else row["check"].startswith(name)
    return hit and row["label"].startswith(label)


def answer(rows, wants):
    hits = [r for r in rows if r["verdict"] != "INFO" and any(matches(r, w) for w in wants)]
    # A question is answered only when each of its checks was asked.
    unasked = [w for w in wants if not any(matches(r, w) for r in hits)]
    bad = [r for r in hits if r["verdict"] == "FAIL"]
    if bad:
        return "NO", ["%s (%s, %s)" % (r["check"], r["label"], r["lane"]) for r in bad]
    if unasked:
        return "NOT MEASURED", unasked
    return "YES", ["%d checks" % len(hits)]


def summarize(root):
    rows = load_checks(root)
    out = ["# Spike S6: answers", "", "| question | answer | decides | rows |", "|---|---|---|---|"]
    for title, wants, yes, no in QUESTIONS:
        verdict, why = answer(rows, wants)
        cell = yes if verdict == "YES" else no if verdict == "NO" else "fly the lane again"
        out.append("| %s | %s | %s | %s |" % (title, verdict, cell, "; ".join(why[:6])))
    lost = [r for r in rows if r["verdict"] == "NOT-MEASURED"]
    if lost:
        out += ["", "Sections that stopped: " + "; ".join("%s (%s): %s" % (r["label"], r["lane"], r["note"]) for r in lost)]
    out += ["", "## Every check", "", "| lane | label | check | verdict | measured | limit | note |", "|---|---|---|---|---|---|---|"]
    for r in rows:
        out.append("| " + " | ".join(r[k].replace("|", "/") for k in ("lane", "label", "check", "verdict", "measured", "limit", "note")) + " |")
    totals = collections.Counter(r["verdict"] for r in rows)
    out += ["", "Totals: " + (", ".join("%s %d" % kv for kv in sorted(totals.items())) or "no rows")]
    return "\n".join(out) + "\n", len(rows)


class SelfTest(unittest.TestCase):
    @staticmethod
    def row(check, verdict, label="x"):
        return {"check": check, "verdict": verdict, "label": label, "lane": "L"}

    def test_one_fail_answers_no(self):
        rows = [self.row("s6.bodies", "PASS"), self.row("s6.bodies", "FAIL", "menu")]
        self.assertEqual(answer(rows, ["s6.bodies"]), ("NO", ["s6.bodies (menu, L)"]))

    def test_an_unasked_check_is_no_yes(self):
        rows = [self.row("s6.opens-first", "PASS"), self.row("s6.lock-gone", "PASS")]
        self.assertEqual(answer(rows, ["s6.opens-first", "s6.lock"]), ("NOT MEASURED", ["s6.lock"]))
        self.assertEqual(answer([self.row("s6.lock", "INFO")], ["s6.lock"])[0], "NOT MEASURED")

    def test_label_and_family(self):
        rows = [self.row("s6.page-survives", "PASS", "panel-escape"), self.row("s6.exit-clean", "PASS")]
        self.assertEqual(answer(rows, ["s6.page-survives@panel-escape"])[0], "YES")
        self.assertEqual(answer(rows, ["s6.page-survives@other"])[0], "NOT MEASURED")
        self.assertEqual(answer(rows, ["s6.exit-"])[0], "YES")

    def test_every_check_name_is_in_the_code(self):
        here = os.path.dirname(os.path.abspath(__file__))
        with io.open(os.path.join(here, "..", "..", "..", "Source", "Parsek", "InGameTests", "Spikes", "S6", "SpikeS6Tests.cs"), encoding="utf-8") as f:
            code = f.read()
        for _title, wants, _yes, _no in QUESTIONS:
            for want in wants:
                name = want.partition("@")[0][3:]
                self.assertTrue('"%s' % name in code or '"s6.%s' % name in code, name)

    def test_reads_the_games_file(self):
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root)
        d = os.path.join(root, "LANE-1", "parsek-spike", "S6")
        os.makedirs(d)
        with io.open(os.path.join(d, "checks.csv"), "w", encoding="utf-8", newline="") as f:
            f.write("session,seq,spike,label,scene,check,verdict,measured,limit,note\n"
                    "s,1,S6,menu,MAINMENU,s6.bodies,PASS,\"17 bodies, home radius 600000\",17,\n")
        text, n = summarize(root)
        self.assertEqual(n, 1)
        self.assertIn("The bodies are readable at the main menu | YES | R2-02 checks Kerbin there", text)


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
    print(text)
    return 0 if n else 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
