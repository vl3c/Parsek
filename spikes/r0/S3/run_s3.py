#!/usr/bin/env python3
"""Fly the two S3 lanes unattended in this worktree's leased stock-tree copy, then summarize.

Spike branch only (mp/spike-s3, never merged). Run sheet: spikes/r0/S3/PC-RUN.md.

  run_s3.py              both lanes, in order
  run_s3.py --textures   only SPIKE-S3-TEXTURES: the suit textures as PNG files
  run_s3.py --tint       only SPIKE-S3-TINT: the blue suit candidates side by side
  run_s3.py --restore    only put the copy back as it was (safe to run at any time)
  run_s3.py --selftest

What it changes in the LEASED copy, and always puts back:
  - GameData/ParsekSpikeS3 (two test suit sets) is copied in, and moved out to the results.
  - For SPIKE-S3-NODLC the GameData/SquadExpansion JUNCTION is renamed out of GameData and
    back. Renaming moves the link itself; the files it points at (the dev install's) are
    never opened, and nothing is ever deleted.
Results: <umbrella>/logs/spikes/S3/<date>-<time>/. Stdlib only.
"""

import argparse
import datetime
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
WORKTREE = os.path.normpath(os.path.join(HERE, "..", "..", ".."))
HARNESS = os.path.join(WORKTREE, "harness")
SETS = "ParsekSpikeS3"
DLC = "SquadExpansion"
DLC_OFF = "SquadExpansion-s3-off"
LOCAL_SAVE = os.path.join(HARNESS, "fixtures", "local-saves", "s3-dressed")
SAVED_RE = re.compile(r"\[Spike\.S3\] saved: name=s3-phase1 folder=(\S+)")


def is_link(path):
    """True for a symlink or a Windows junction, never for a real folder."""
    if os.path.islink(path):
        return True
    isjunction = getattr(os.path, "isjunction", None)
    if isjunction is not None:
        return isjunction(path)
    try:
        return bool(getattr(os.lstat(path), "st_reparse_tag", 0))
    except OSError:
        return False


def paths(instance):
    gd = os.path.join(instance, "GameData")
    return os.path.join(gd, DLC), os.path.join(instance, DLC_OFF), os.path.join(gd, SETS)


def dlc_out(instance):
    on, off, _ = paths(instance)
    if os.path.lexists(off):
        raise RuntimeError("%s already exists" % off)
    if not is_link(on):
        raise RuntimeError("%s is not a junction; not touching it" % on)
    os.rename(on, off)


def dlc_back(instance):
    on, off, _ = paths(instance)
    if not os.path.lexists(off):
        return False
    if os.path.lexists(on):
        raise RuntimeError("both %s and %s exist" % (on, off))
    os.rename(off, on)
    return True


def sets_in(instance):
    dst = paths(instance)[2]
    if not os.path.lexists(dst):
        shutil.copytree(os.path.join(HERE, "gamedata", SETS), dst)


def sets_out(instance, dest):
    src = paths(instance)[2]
    if not os.path.lexists(src) or is_link(src):
        return False
    os.makedirs(dest, exist_ok=True)
    shutil.move(src, os.path.join(dest, "removed-" + SETS + "-" + datetime.datetime.now().strftime("%H%M%S")))
    return True


def stage_dressed(instance, log_text):
    """The s3-phase1 save as the persistent.sfs of a gitignored local fixture."""
    hits = SAVED_RE.findall(log_text)
    if not hits:
        return "no saved: line for s3-phase1 in KSP.log"
    folder = os.path.join(instance, "saves", hits[-1])
    src = os.path.join(folder, "s3-phase1.sfs")
    if not os.path.isfile(src):
        return "%s is missing" % src
    if os.path.isdir(LOCAL_SAVE):
        os.rename(LOCAL_SAVE, LOCAL_SAVE + "-old-" + datetime.datetime.now().strftime("%H%M%S"))
    os.makedirs(LOCAL_SAVE)
    shutil.copy2(src, os.path.join(LOCAL_SAVE, "persistent.sfs"))
    ships = os.path.join(folder, "Ships")
    if os.path.isdir(ships):
        shutil.copytree(ships, os.path.join(LOCAL_SAVE, "Ships"))
    return None


def fly(lane, instance, dest, day, umbrella):
    console_dir = os.path.join(umbrella, "logs", "console", day)
    os.makedirs(console_dir, exist_ok=True)
    console = os.path.join(console_dir, "%s-%s.log" % (lane, datetime.datetime.now().strftime("%H%M%S")))
    env = dict((k, v) for k, v in os.environ.items() if not k.startswith("PARSEK_SPIKE"))
    env["PARSEK_SPIKE"] = "S3"
    print("== %s  console: %s" % (lane, console), flush=True)
    with io.open(console, "w", encoding="utf-8") as out:
        code = subprocess.call([sys.executable, "run.py", "--lease", "--id", lane],
                               cwd=HARNESS, env=env, stdout=out, stderr=subprocess.STDOUT)
    lane_dir = os.path.join(dest, lane)
    os.makedirs(lane_dir, exist_ok=True)
    log = os.path.join(instance, "KSP.log")
    text = ""
    if os.path.isfile(log):
        shutil.copy2(log, os.path.join(lane_dir, "KSP.log"))
        with io.open(log, encoding="utf-8", errors="replace") as f:
            text = f.read()
    spike = os.path.join(instance, "parsek-spike", "S3")
    if os.path.isdir(spike):
        shutil.move(spike, os.path.join(lane_dir, "parsek-spike-S3"))
    shots = os.path.join(instance, "Screenshots")
    if os.path.isdir(shots):
        for name in os.listdir(shots):
            if "s3-" in name and name.lower().endswith(".png"):
                shutil.copy2(os.path.join(shots, name), os.path.join(lane_dir, name))
    print("   run.py exit %d; %s" % (code, lane_dir), flush=True)
    return code, text


class SelfTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.inst = os.path.join(self.tmp.name, "copy")
        self.target = os.path.join(self.tmp.name, "dev", DLC)
        os.makedirs(os.path.join(self.inst, "GameData"))
        os.makedirs(self.target)
        with open(os.path.join(self.target, "x.cfg"), "w") as f:
            f.write("x")

    def tearDown(self):
        self.tmp.cleanup()

    def link(self):
        on = paths(self.inst)[0]
        if os.name == "nt":
            subprocess.check_call(["cmd", "/c", "mklink", "/J", on, self.target], stdout=subprocess.DEVNULL)
        else:
            os.symlink(self.target, on)

    def test_the_link_moves_out_and_back_and_its_target_is_untouched(self):
        self.link()
        on, off, _ = paths(self.inst)
        dlc_out(self.inst)
        self.assertFalse(os.path.lexists(on))
        self.assertTrue(is_link(off))
        self.assertTrue(dlc_back(self.inst))
        self.assertFalse(dlc_back(self.inst))
        self.assertTrue(is_link(on))
        self.assertEqual(os.listdir(self.target), ["x.cfg"])
        self.assertTrue(os.path.isfile(os.path.join(on, "x.cfg")))

    def test_a_real_folder_is_refused(self):
        os.makedirs(paths(self.inst)[0])
        self.assertRaises(RuntimeError, dlc_out, self.inst)
        self.assertTrue(os.path.isdir(paths(self.inst)[0]))

    def test_sets_go_in_and_out(self):
        sets_in(self.inst)
        sets_in(self.inst)
        self.assertTrue(os.path.isfile(os.path.join(paths(self.inst)[2], "VintageLike.cfg")))
        self.assertTrue(sets_out(self.inst, os.path.join(self.tmp.name, "out")))
        self.assertFalse(os.path.lexists(paths(self.inst)[2]))
        self.assertFalse(sets_out(self.inst, os.path.join(self.tmp.name, "out")))

    def test_saved_line(self):
        line = "[Parsek][INFO][Spike.S3] saved: name=s3-phase1 folder=SPIKE-S3-LOOKS result=s3-phase1"
        self.assertEqual(SAVED_RE.findall(line), ["SPIKE-S3-LOOKS"])


def main(argv):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--restore", action="store_true")
    ap.add_argument("--selftest", action="store_true")
    ap.add_argument("--textures", action="store_true")
    ap.add_argument("--tint", action="store_true")
    ap.add_argument("--umbrella-root", default=os.path.dirname(WORKTREE))
    a = ap.parse_args(argv)
    if a.selftest:
        suite = unittest.defaultTestLoader.loadTestsFromTestCase(SelfTest)
        return 0 if unittest.TextTestRunner().run(suite).wasSuccessful() else 1
    try:
        with io.open(os.path.join(HARNESS, ".ksp-lease.json"), encoding="utf-8") as f:
            slot = json.load(f)["slot"]
    except (OSError, ValueError, KeyError):
        print("no copy lease in this worktree: run ksp_lease.py claim first (run sheet)")
        return 2
    if not re.match(r"stock-tree(-\d+)?$", slot):
        print("the leased copy is %s; this spike flies stock-tree" % slot)
        return 2
    instance = os.path.join(a.umbrella_root, "automation", slot)
    now = datetime.datetime.now()
    day = now.strftime("%Y-%m-%d")
    dest = os.path.join(a.umbrella_root, "logs", "spikes", "S3", now.strftime("%Y-%m-%d-%H%M%S"))
    if dlc_back(instance):
        print("an earlier run left the expansions out; put back")
    if a.restore:
        print("sets removed: %s" % sets_out(instance, dest))
        return 0
    os.makedirs(dest)
    if a.textures:
        code, _ = fly("SPIKE-S3-TEXTURES", instance, dest, day, a.umbrella_root)
        print("results: %s" % dest)
        return code
    if a.tint:
        try:
            sets_in(instance)
            code, _ = fly("SPIKE-S3-TINT", instance, dest, day, a.umbrella_root)
        finally:
            sets_out(instance, dest)
        print("results: %s" % dest)
        return code
    codes = []
    try:
        sets_in(instance)
        code, text = fly("SPIKE-S3-LOOKS", instance, dest, day, a.umbrella_root)
        codes.append(code)
        problem = stage_dressed(instance, text)
        if problem:
            print("SPIKE-S3-NODLC not flown: " + problem)
            codes.append(2)
        else:
            dlc_out(instance)
            try:
                code, text = fly("SPIKE-S3-NODLC", instance, dest, day, a.umbrella_root)
                codes.append(code)
            finally:
                dlc_back(instance)
            saves = os.path.join(instance, "saves")
            for name in os.listdir(saves):
                sfs = os.path.join(saves, name, "persistent.sfs")
                if name in ("s3-dressed", "SPIKE-S3-NODLC") and os.path.isfile(sfs):
                    shutil.copy2(sfs, os.path.join(dest, "SPIKE-S3-NODLC", "persistent.sfs"))
    finally:
        sets_out(instance, dest)
    looks, nodlc = os.path.join(dest, "SPIKE-S3-LOOKS"), os.path.join(dest, "SPIKE-S3-NODLC")
    cmd = [sys.executable, os.path.join(HERE, "summarize_s3.py"), "summarize",
           "--log", os.path.join(looks, "KSP.log"), "--out", os.path.join(dest, "summary-s3.md")]
    for flag, path in (("--nodlc-log", os.path.join(nodlc, "KSP.log")),
                       ("--nodlc-save", os.path.join(nodlc, "persistent.sfs"))):
        if os.path.isfile(path):
            cmd += [flag, path]
    maps = [n for n in (os.listdir(looks) if os.path.isdir(looks) else []) if "s3-map" in n]
    if maps:
        cmd += ["--map-png", os.path.join(looks, maps[0])]
    subprocess.call(cmd)
    print("results: %s" % dest)
    return max(codes)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
