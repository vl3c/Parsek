#!/usr/bin/env python3
"""Fly the S0 and S6 lanes in order, unattended, in this worktree's leased KSP copy.

Spike branch only (mp/spike-s6, never merged). Run sheet: spikes/r0/S6-RUN.md.

  run_s6.py                    every lane of the leased copy's profile, in order
  run_s6.py --lanes A,B        these lanes only
  run_s6.py --restock-from <GameData>
                               also fly the content lane with ReStock, then with ReStock and
                               ReStock+, copied from that GameData folder
  run_s6.py --plan             print what would run
  run_s6.py --selftest

Before each lane it moves an old parsek-spike folder out of the copy; after it, it moves the
lane's parsek-spike folder and copies KSP.log to <umbrella>/logs/spikes/S6/<date>/<lane>-<time>/.
The later content runs get two patch files, or the ReStock folders, in the copy's GameData. They
are removed again whatever happens; a folder that was there before is never touched.
run.py's own output goes to <umbrella>/logs/console/<date>/. It never claims, provisions or
releases a copy. Stdlib only.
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
import summarize_s6  # noqa: E402

PATCHES = ("S6-engine-thrust.cfg", "S6-tech-cost.cfg")
SHOWN = ["--window", "normal"]  # a hidden window may not be drawn, and the pictures are the answer
# lane, profile, PARSEK_SPIKE, extra environment, extra run.py arguments, what is added to GameData
LANES = [
    ("SPIKE-S0-UNARMED", "stock-minimal", None, {}, [], ()),
    ("SPIKE-S6-WINDOW", "stock-minimal", "S6", {}, SHOWN, ()),
    ("SPIKE-S6-WINDOW-1080", "stock-minimal", "S6", {}, SHOWN, ()),
    ("SPIKE-S6-CREATE", "stock-minimal", "S6", {}, SHOWN, ()),
    ("SPIKE-S6-CONTENT", "stock-tree", "S6", {"PARSEK_SPIKE_S6_LABEL": "clean"}, SHOWN, ()),
    ("SPIKE-S6-CONTENT", "stock-tree", "S6", {"PARSEK_SPIKE_S6_LABEL": "patched"}, SHOWN, PATCHES),
]
RESTOCK_LANES = [
    ("SPIKE-S6-CONTENT", "stock-tree", "S6", {"PARSEK_SPIKE_S6_LABEL": "restock"}, SHOWN, ("ReStock",)),
    ("SPIKE-S6-CONTENT", "stock-tree", "S6", {"PARSEK_SPIKE_S6_LABEL": "restockplus"}, SHOWN, ("ReStock", "ReStockPlus")),
]


def profile_of(slot):
    """'stock-tree-2' -> 'stock-tree'; the slot name of copy 1 is the profile name."""
    head, _, tail = slot.rpartition("-")
    return head if head and tail.isdigit() else slot


def choose(slot, wanted, restock=False):
    profile = profile_of(slot)
    lanes = [l for l in LANES + (RESTOCK_LANES if restock else []) if l[1] == profile and (not wanted or l[0] in wanted)]
    unknown = [w for w in wanted if w not in [l[0] for l in LANES]]
    other = [w for w in wanted if w not in unknown and w not in [l[0] for l in lanes]]
    return lanes, unknown, other


def move_aside(instance, dest):
    src = os.path.join(instance, "parsek-spike")
    if not os.path.isdir(src):
        return False
    os.makedirs(dest, exist_ok=True)
    shutil.move(src, os.path.join(dest, "parsek-spike"))
    return True


def add_to_gamedata(instance, names, restock_from):
    """Puts the named patch files and mod folders in; returns what it made, for take_out."""
    made = []
    try:
        for name in names:
            is_patch = name.endswith(".cfg")
            src = os.path.join(HERE, "patches", name) if is_patch else os.path.join(restock_from, name)
            dest = os.path.join(instance, "GameData", "ParsekSpike-" + name if is_patch else name)
            if not os.path.exists(src):
                raise SystemExit("not found: " + src)
            if os.path.lexists(dest) and not is_patch:
                raise SystemExit("the copy already has " + dest + ": provision it again first")
            made.append(dest)
            if is_patch:
                shutil.copy2(src, dest)
            else:
                shutil.copytree(src, dest)
    except BaseException:
        take_out(made)
        raise
    return made


def take_out(made):
    for path in made:
        if os.path.isdir(path):
            shutil.rmtree(path)
        elif os.path.exists(path):
            os.remove(path)


def fly(lane, instance, umbrella, day, restock_from):
    lane_id, _profile, spike, env_extra, args, added = lane
    stamp = datetime.datetime.now().strftime("%H%M%S")
    dest = os.path.join(umbrella, "logs", "spikes", "S6", day, "%s-%s" % (lane_id, stamp))
    console_dir = os.path.join(umbrella, "logs", "console", day)
    os.makedirs(console_dir, exist_ok=True)
    move_aside(instance, os.path.join(umbrella, "logs", "spikes", "S6", "left-over-%s-%s" % (day, stamp)))
    env = dict(os.environ)
    for key in [k for k in env if k.startswith("PARSEK_SPIKE")]:
        del env[key]
    if spike:
        env["PARSEK_SPIKE"] = spike
    env.update(env_extra)
    console = os.path.join(console_dir, "%s-%s.log" % (lane_id, stamp))
    print("== %s  PARSEK_SPIKE=%s  console: %s" % (lane_id, spike, console), flush=True)
    made = add_to_gamedata(instance, added, restock_from)
    try:
        with io.open(console, "w", encoding="utf-8") as out:
            code = subprocess.call([sys.executable, "run.py", "--lease", "--id", lane_id] + args,
                                   cwd=HARNESS, env=env, stdout=out, stderr=subprocess.STDOUT)
    finally:
        take_out(made)
    got = move_aside(instance, dest)
    log = os.path.join(instance, "KSP.log")
    if os.path.isfile(log):
        os.makedirs(dest, exist_ok=True)
        shutil.copy2(log, os.path.join(dest, "KSP.log"))
    rows = summarize_s6.load_checks(dest) if got else []
    count = lambda v: sum(1 for r in rows if r["verdict"] == v)
    print("   run.py exit %d; checks PASS %d, FAIL %d, NOT-MEASURED %d; %s" % (
        code, count("PASS"), count("FAIL"), count("NOT-MEASURED"), dest), flush=True)
    for r in rows:
        if r["verdict"] in ("FAIL", "NOT-MEASURED"):
            print("   %s %s %s measured=[%s] limit=[%s] %s" % (r["verdict"], r["label"], r["check"], r["measured"], r["limit"], r["note"]), flush=True)
    return code, rows


class SelfTest(unittest.TestCase):
    def test_choose(self):
        self.assertEqual(profile_of("stock-tree-2"), "stock-tree")
        self.assertEqual([l[3]["PARSEK_SPIKE_S6_LABEL"] for l in choose("stock-tree-3", [])[0]], ["clean", "patched"])
        lanes, unknown, other = choose("stock-minimal", ["SPIKE-S6-CONTENT", "nope", "SPIKE-S6-CREATE"])
        self.assertEqual(([l[0] for l in lanes], unknown, other), (["SPIKE-S6-CREATE"], ["nope"], ["SPIKE-S6-CONTENT"]))

    def test_every_lane_has_its_spec_on_its_profile(self):
        import tomllib
        for lane_id, profile, spike, _env, _args, _added in LANES + RESTOCK_LANES:
            with open(os.path.join(HARNESS, "scenarios", lane_id + ".toml"), "rb") as f:
                spec = tomllib.load(f)
            self.assertEqual((spec["id"], spec["instanceProfile"]), (lane_id, profile))
            armed = "armed" in spec["expectations"]["logContracts"]["required"][0]
            self.assertEqual(armed, spike is not None, lane_id)

    def test_restock_lanes_only_when_asked(self):
        labels = [l[3]["PARSEK_SPIKE_S6_LABEL"] for l in choose("stock-tree", [], restock=True)[0]]
        self.assertEqual(labels, ["clean", "patched", "restock", "restockplus"])

    def test_additions_come_and_go(self):
        with tempfile.TemporaryDirectory() as t:
            data, mods = os.path.join(t, "GameData"), os.path.join(t, "mods")
            os.makedirs(os.path.join(data, "Squad"))
            for name in ("ReStock", "ReStockPlus"):
                os.makedirs(os.path.join(mods, name, "Parts"))
            for names in (PATCHES, ("ReStock", "ReStockPlus")):
                made = add_to_gamedata(t, names, mods)
                self.assertEqual(len(os.listdir(data)), 3)
                take_out(made)
                self.assertEqual(os.listdir(data), ["Squad"])

    def test_a_folder_that_was_there_is_kept(self):
        with tempfile.TemporaryDirectory() as t:
            for d in ("GameData/ReStockPlus", "mods/ReStock", "mods/ReStockPlus"):
                os.makedirs(os.path.join(t, *d.split("/")))
            with self.assertRaises(SystemExit):
                add_to_gamedata(t, ("ReStock", "ReStockPlus"), os.path.join(t, "mods"))
            self.assertEqual(os.listdir(os.path.join(t, "GameData")), ["ReStockPlus"])

    def test_move_aside(self):
        with tempfile.TemporaryDirectory() as t:
            self.assertFalse(move_aside(t, os.path.join(t, "out")))
            os.makedirs(os.path.join(t, "parsek-spike", "S6"))
            self.assertTrue(move_aside(t, os.path.join(t, "out")))
            self.assertTrue(os.path.isdir(os.path.join(t, "out", "parsek-spike", "S6")))


def main(argv):
    if argv == ["--selftest"]:
        return 0 if unittest.TextTestRunner().run(unittest.defaultTestLoader.loadTestsFromTestCase(SelfTest)).wasSuccessful() else 1
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--lanes", default="", help="comma list; default every lane of the leased profile")
    ap.add_argument("--plan", action="store_true")
    ap.add_argument("--restock-from", default="", help="a GameData folder that holds ReStock and ReStockPlus")
    ap.add_argument("--umbrella-root", default=os.path.dirname(WORKTREE))
    a = ap.parse_args(argv)
    wanted = [w.strip() for w in a.lanes.split(",") if w.strip()]
    if a.plan:
        for lane_id, profile, spike, env, args, added in LANES + (RESTOCK_LANES if a.restock_from else []):
            if not wanted or lane_id in wanted:
                print("%-14s PARSEK_SPIKE=%s %s python run.py --lease --id %s %s%s" % (
                    profile, spike or "", " ".join("%s=%s" % kv for kv in env.items()), lane_id, " ".join(args),
                    "  (GameData + %s)" % ", ".join(added) if added else ""))
        return 0
    try:
        with io.open(os.path.join(HARNESS, ".ksp-lease.json"), encoding="utf-8") as f:
            slot = json.load(f)["slot"]
    except (OSError, ValueError, KeyError):
        print("no copy lease in this worktree: run ksp_lease.py claim first (run sheet, step 2)")
        return 2
    lanes, unknown, other = choose(slot, wanted, bool(a.restock_from))
    if unknown or not lanes:
        print("nothing to fly: leased copy %s, unknown lanes %s, lanes of another profile %s" % (slot, unknown, other))
        return 2
    if other:
        print("left out, they need another profile's copy: %s" % ", ".join(other))
    instance = os.path.join(a.umbrella_root, "automation", slot)
    day = datetime.date.today().isoformat()
    worst = 0
    for lane in lanes:
        code, _rows = fly(lane, instance, a.umbrella_root, day, a.restock_from)
        worst = max(worst, code)
    out_dir = os.path.join(a.umbrella_root, "logs", "spikes", "S6", day)
    if os.path.isdir(out_dir):
        text, _n = summarize_s6.summarize(out_dir)
        with io.open(os.path.join(out_dir, "ANSWERS.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        print("answers: %s" % os.path.join(out_dir, "ANSWERS.md"))
    return worst


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
