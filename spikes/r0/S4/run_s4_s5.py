#!/usr/bin/env python3
"""Fly the S4a, S4b and S5 lanes in order, unattended, in this worktree's leased KSP copy.

Spike branch only (mp/spike-s4-s5, never merged). Run sheet: spikes/r0/S4-S5-RUN.md.

  run_s4_s5.py                    every lane of the leased copy's profile, in order
  run_s4_s5.py --lanes A,B        these lanes only
  run_s4_s5.py --plan             print what would run
  run_s4_s5.py --selftest

Before each lane it moves an old parsek-spike folder out of the copy; after it, it moves the
lane's parsek-spike folder and copies KSP.log to <umbrella>/logs/spikes/S4-S5/<date>/<lane>-<time>/.
run.py's own output goes to <umbrella>/logs/console/<date>/. It never claims, provisions or
releases a copy. It stops after SPIKE-S4A-WAYS when the KSC is not steered by the fields the
move writes, because S4b and S5 would then measure nothing. Stdlib only.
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
import summarize_checks  # noqa: E402

S4A = "SPIKE-S4A-WAYS"
# lane, profile, PARSEK_SPIKE, extra environment, extra run.py arguments
LANES = [
    (S4A, "stock-tree", "S4a", {"PARSEK_SPIKE_S4A_TURNBACK": "1"}, []),
    ("SPIKE-S4B-SITE1", "stock-tree", "S4b", {}, []),
    ("SPIKE-S4B-SITES23", "stock-tree", "S4b", {}, []),
    ("SPIKE-S4B-LIVE", "stock-tree", "S4b", {}, []),
    # The frame time test needs its window on the desktop: a hidden window may not be drawn.
    ("SPIKE-S5-COPIES", "stock-tree", "S5", {}, ["--window", "normal"]),
    ("SPIKE-S5-HEIGHTS", "stock-tree", "S5", {}, []),
    ("SPIKE-S5-HEIGHTS-MINIMAL", "stock-minimal", "S5", {}, []),
]


def profile_of(slot):
    """'stock-tree-2' -> 'stock-tree'; the slot name of copy 1 is the profile name."""
    head, _, tail = slot.rpartition("-")
    return head if head and tail.isdigit() else slot


def choose(slot, wanted):
    profile = profile_of(slot)
    lanes = [l for l in LANES if l[1] == profile and (not wanted or l[0] in wanted)]
    unknown = [w for w in wanted if w not in [l[0] for l in LANES]]
    other = [w for w in wanted if w not in unknown and w not in [l[0] for l in lanes]]
    return lanes, unknown, other


def gate_open(rows):
    """True when S4a measured that the move writes the fields that steer the KSC."""
    hits = [r for r in rows if r["check"] == "s4a.move-preconditions"]
    return bool(hits) and all(r["verdict"] == "PASS" for r in hits)


def move_aside(instance, dest):
    src = os.path.join(instance, "parsek-spike")
    if not os.path.isdir(src):
        return False
    os.makedirs(dest, exist_ok=True)
    shutil.move(src, os.path.join(dest, "parsek-spike"))
    return True


def fly(lane, instance, umbrella, day):
    lane_id, _profile, spike, env_extra, args = lane
    stamp = datetime.datetime.now().strftime("%H%M%S")
    dest = os.path.join(umbrella, "logs", "spikes", "S4-S5", day, "%s-%s" % (lane_id, stamp))
    console_dir = os.path.join(umbrella, "logs", "console", day)
    os.makedirs(console_dir, exist_ok=True)
    move_aside(instance, os.path.join(umbrella, "logs", "spikes", "S4-S5", "left-over-%s-%s" % (day, stamp)))
    env = dict(os.environ)
    for key in [k for k in env if k.startswith("PARSEK_SPIKE") and k != "PARSEK_SPIKE_SITES"]:
        del env[key]
    env["PARSEK_SPIKE"] = spike
    env.update(env_extra)
    console = os.path.join(console_dir, "%s-%s.log" % (lane_id, stamp))
    print("== %s  PARSEK_SPIKE=%s  console: %s" % (lane_id, spike, console), flush=True)
    with io.open(console, "w", encoding="utf-8") as out:
        code = subprocess.call([sys.executable, "run.py", "--lease", "--id", lane_id] + args,
                               cwd=HARNESS, env=env, stdout=out, stderr=subprocess.STDOUT)
    got = move_aside(instance, dest)
    log = os.path.join(instance, "KSP.log")
    if os.path.isfile(log):
        os.makedirs(dest, exist_ok=True)
        shutil.copy2(log, os.path.join(dest, "KSP.log"))
    rows = summarize_checks.load_checks(dest) if got else []
    count = lambda v: sum(1 for r in rows if r["verdict"] == v)
    print("   run.py exit %d; checks PASS %d, FAIL %d, NOT-MEASURED %d; %s" % (
        code, count("PASS"), count("FAIL"), count("NOT-MEASURED"), dest), flush=True)
    for r in rows:
        if r["verdict"] in ("FAIL", "NOT-MEASURED"):
            print("   %s %s %s measured=[%s] limit=[%s] %s" % (r["verdict"], r["label"], r["check"], r["measured"], r["limit"], r["note"]), flush=True)
    return code, rows


class SelfTest(unittest.TestCase):
    def test_profile_of(self):
        self.assertEqual(profile_of("stock-tree"), "stock-tree")
        self.assertEqual(profile_of("stock-tree-2"), "stock-tree")

    def test_order_and_profile(self):
        self.assertEqual(choose("stock-tree-3", [])[0][0][0], S4A)
        self.assertEqual([l[0] for l in choose("stock-minimal", [])[0]], ["SPIKE-S5-HEIGHTS-MINIMAL"])
        lanes, unknown, other = choose("stock-tree", ["SPIKE-S5-HEIGHTS-MINIMAL", "nope", "SPIKE-S4B-LIVE"])
        self.assertEqual(([l[0] for l in lanes], unknown, other), (["SPIKE-S4B-LIVE"], ["nope"], ["SPIKE-S5-HEIGHTS-MINIMAL"]))

    def test_every_lane_has_its_spec_on_its_profile(self):
        import tomllib
        for lane_id, profile, spike, _env, _args in LANES:
            with open(os.path.join(HARNESS, "scenarios", lane_id + ".toml"), "rb") as f:
                spec = tomllib.load(f)
            self.assertEqual((spec["id"], spec["instanceProfile"]), (lane_id, profile))
            self.assertIn(spike, spec["expectations"]["logContracts"]["required"][0])

    def test_gate(self):
        row = lambda v: {"check": "s4a.move-preconditions", "verdict": v}
        self.assertFalse(gate_open([]))
        self.assertFalse(gate_open([row("PASS"), row("FAIL")]))
        self.assertTrue(gate_open([row("PASS")]))

    def test_move_aside(self):
        with tempfile.TemporaryDirectory() as t:
            self.assertFalse(move_aside(t, os.path.join(t, "out")))
            os.makedirs(os.path.join(t, "parsek-spike", "S5"))
            self.assertTrue(move_aside(t, os.path.join(t, "out")))
            self.assertTrue(os.path.isdir(os.path.join(t, "out", "parsek-spike", "S5")))
            self.assertFalse(os.path.exists(os.path.join(t, "parsek-spike")))


def main(argv):
    if argv == ["--selftest"]:
        return 0 if unittest.TextTestRunner().run(unittest.defaultTestLoader.loadTestsFromTestCase(SelfTest)).wasSuccessful() else 1
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--lanes", default="", help="comma list; default every lane of the leased profile")
    ap.add_argument("--plan", action="store_true")
    ap.add_argument("--ignore-gate", action="store_true", help="go on after a failed S4a precondition")
    ap.add_argument("--umbrella-root", default=os.path.dirname(WORKTREE))
    a = ap.parse_args(argv)
    wanted = [w.strip() for w in a.lanes.split(",") if w.strip()]
    if a.plan:
        for lane_id, profile, spike, env, args in LANES:
            if not wanted or lane_id in wanted:
                print("%-26s %-14s PARSEK_SPIKE=%s %s python run.py --lease --id %s %s" % (
                    lane_id, profile, spike, " ".join("%s=%s" % kv for kv in env.items()), lane_id, " ".join(args)))
        return 0
    try:
        with io.open(os.path.join(HARNESS, ".ksp-lease.json"), encoding="utf-8") as f:
            slot = json.load(f)["slot"]
    except (OSError, ValueError, KeyError):
        print("no copy lease in this worktree: run ksp_lease.py claim first (run sheet, step 2)")
        return 2
    lanes, unknown, other = choose(slot, wanted)
    if unknown or not lanes:
        print("nothing to fly: leased copy %s, unknown lanes %s, lanes of another profile %s" % (slot, unknown, other))
        return 2
    if other:
        print("left out, they need another profile's copy: %s" % ", ".join(other))
    instance = os.path.join(a.umbrella_root, "automation", slot)
    day = datetime.date.today().isoformat()
    worst = 0
    for lane in lanes:
        code, rows = fly(lane, instance, a.umbrella_root, day)
        worst = max(worst, code)
        if lane[0] == S4A and not gate_open(rows) and not a.ignore_gate:
            print("STOP: s4a.move-preconditions did not pass. S4b and S5 were not flown.")
            worst = max(worst, 3)
            break
    out_dir = os.path.join(a.umbrella_root, "logs", "spikes", "S4-S5", day)
    if os.path.isdir(out_dir):
        text, _n = summarize_checks.summarize(out_dir)
        with io.open(os.path.join(out_dir, "ANSWERS.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        print("answers: %s" % os.path.join(out_dir, "ANSWERS.md"))
    return worst


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
