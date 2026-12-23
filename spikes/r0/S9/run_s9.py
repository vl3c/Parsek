#!/usr/bin/env python3
"""Fly the S9 lanes in order, unattended, in this worktree's leased stock-tree copy.

Spike branch only (mp/spike-s9, never merged). Run sheet: spikes/r0/S9-RUN.md.

  run_s9.py                 all seven lanes
  run_s9.py --lanes A,B     these lanes only
  run_s9.py --plan          print what would run
  run_s9.py --selftest

Before each lane it moves an old parsek-spike folder out of the copy; after it, it moves the
lane's parsek-spike folder and copies KSP.log to <umbrella>/logs/spikes/S9/<date>/<lane>-<time>/.
run.py's own output goes to <umbrella>/logs/console/<date>/. It never claims, provisions or
releases a copy. It stops after the first lane when a hook is missing: every count would be
wrong. It ends by writing ANSWERS.md. Stdlib only.
"""

import argparse
import datetime
import io
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
WORKTREE = os.path.normpath(os.path.join(HERE, "..", "..", ".."))
HARNESS = os.path.join(WORKTREE, "harness")
sys.path.insert(0, HERE)
import summarize_s9  # noqa: E402

LANES = summarize_s9.LANES
PROFILE = "stock-tree"


def is_right_copy(slot):
    head, _, tail = slot.rpartition("-")
    return slot == PROFILE or (head == PROFILE and tail.isdigit())


def hooks_ok(rows):
    hits = [r for r in rows if r["check"] == "s9.hooks"]
    return bool(hits) and all(r["verdict"] == "PASS" for r in hits)


def move_aside(instance, dest):
    src = os.path.join(instance, "parsek-spike")
    if not os.path.isdir(src):
        return False
    os.makedirs(dest, exist_ok=True)
    shutil.move(src, os.path.join(dest, "parsek-spike"))
    return True


def fly(lane, instance, umbrella, day):
    stamp = datetime.datetime.now().strftime("%H%M%S")
    dest = os.path.join(umbrella, "logs", "spikes", "S9", day, "%s-%s" % (lane, stamp))
    console_dir = os.path.join(umbrella, "logs", "console", day)
    os.makedirs(console_dir, exist_ok=True)
    move_aside(instance, os.path.join(umbrella, "logs", "spikes", "S9", "left-over-%s-%s" % (day, stamp)))
    env = {k: v for k, v in os.environ.items() if not k.startswith("PARSEK_SPIKE")}
    env["PARSEK_SPIKE"] = "S9"
    console = os.path.join(console_dir, "%s-%s.log" % (lane, stamp))
    print("== %s  console: %s" % (lane, console), flush=True)
    with io.open(console, "w", encoding="utf-8") as out:
        code = subprocess.call([sys.executable, "run.py", "--lease", "--id", lane],
                               cwd=HARNESS, env=env, stdout=out, stderr=subprocess.STDOUT)
    move_aside(instance, dest)
    log = os.path.join(instance, "KSP.log")
    if os.path.isfile(log):
        os.makedirs(dest, exist_ok=True)
        shutil.copy2(log, os.path.join(dest, "KSP.log"))
    rows = summarize_s9.read(os.path.join(dest, "parsek-spike", "S9", "checks.csv"))
    count = lambda v: sum(1 for r in rows if r["verdict"] == v)
    print("   run.py exit %d; checks PASS %d, FAIL %d, NOT-MEASURED %d; %s" % (
        code, count("PASS"), count("FAIL"), count("NOT-MEASURED"), dest), flush=True)
    for r in rows:
        if r["verdict"] in ("FAIL", "NOT-MEASURED"):
            print("   %s %s measured=[%s] limit=[%s] %s" % (r["verdict"], r["check"], r["measured"], r["limit"], r["note"]), flush=True)
    return code, rows


class SelfTest(unittest.TestCase):
    def test_right_copy(self):
        self.assertTrue(is_right_copy("stock-tree") and is_right_copy("stock-tree-2"))
        self.assertFalse(is_right_copy("stock-minimal") or is_right_copy("stock-minimal-2"))

    def test_every_lane_has_its_spec(self):
        import tomllib
        found = sorted(f[:-5] for f in os.listdir(os.path.join(HARNESS, "scenarios")) if f.startswith("SPIKE-S9-"))
        self.assertEqual(sorted(LANES), found)
        for lane in LANES:
            with open(os.path.join(HARNESS, "scenarios", lane + ".toml"), "rb") as f:
                spec = tomllib.load(f)
            self.assertEqual((spec["id"], spec["instanceProfile"]), (lane, PROFILE))

    def test_hooks_gate(self):
        row = lambda v: {"check": "s9.hooks", "verdict": v}
        self.assertFalse(hooks_ok([]) or hooks_ok([row("PASS"), row("FAIL")]))
        self.assertTrue(hooks_ok([row("PASS")]))

    def test_move_aside(self):
        with tempfile.TemporaryDirectory() as t:
            self.assertFalse(move_aside(t, os.path.join(t, "out")))
            os.makedirs(os.path.join(t, "parsek-spike", "S9"))
            self.assertTrue(move_aside(t, os.path.join(t, "out")))
            self.assertTrue(os.path.isdir(os.path.join(t, "out", "parsek-spike", "S9")))


def main(argv):
    if argv == ["--selftest"]:
        return 0 if unittest.TextTestRunner().run(unittest.defaultTestLoader.loadTestsFromTestCase(SelfTest)).wasSuccessful() else 1
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--lanes", default="", help="comma list; default all")
    ap.add_argument("--plan", action="store_true")
    ap.add_argument("--umbrella-root", default=os.path.dirname(WORKTREE))
    a = ap.parse_args(argv)
    wanted = [w.strip() for w in a.lanes.split(",") if w.strip()] or LANES
    unknown = [w for w in wanted if w not in LANES]
    if unknown:
        print("unknown lanes: %s" % ", ".join(unknown))
        return 2
    if a.plan:
        for lane in wanted:
            print("PARSEK_SPIKE=S9 python run.py --lease --id %s" % lane)
        return 0
    try:
        with io.open(os.path.join(HARNESS, ".ksp-lease.json"), encoding="utf-8") as f:
            slot = json.load(f)["slot"]
    except (OSError, ValueError, KeyError):
        print("no copy lease in this worktree: run ksp_lease.py claim first (run sheet, step 2)")
        return 2
    if not is_right_copy(slot):
        print("the leased copy is %s; the S9 lanes need %s" % (slot, PROFILE))
        return 2
    instance = os.path.join(a.umbrella_root, "automation", slot)
    day = datetime.date.today().isoformat()
    worst = 0
    for i, lane in enumerate(wanted):
        code, rows = fly(lane, instance, a.umbrella_root, day)
        worst = max(worst, code)
        if i == 0 and not hooks_ok(rows):
            print("STOP: the hooks were not all applied (or nothing was measured). The other lanes were not flown.")
            worst = max(worst, 3)
            break
    out_dir = os.path.join(a.umbrella_root, "logs", "spikes", "S9", day)
    if os.path.isdir(out_dir):
        text, _code = summarize_s9.summarize(out_dir)
        with io.open(os.path.join(out_dir, "ANSWERS.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        print("answers: %s" % os.path.join(out_dir, "ANSWERS.md"))
    return worst


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
