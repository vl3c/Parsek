#!/usr/bin/env python3
"""What a KSP without Parsek does with a multiplayer save (design-competitive-multiplayer.md 8, case 22).

No lane can fly this: every lane is driven through Parsek. In the leased copy, provisioned with
``provision.py --lease --without-parsek``, a test-only plugin (provision/probes/SaveLockProbe) clicks stock's own
Resume Saved, the Load of the Space Center and quickload, writes what they did, and quits. This tool stages copies of
the save, starts the game, and compares every file of the copies before and after.

    python tools/ksp_lease.py claim --owner <task> --profile stock-tree
    python provision/provision.py --profile stock-tree --lease --without-parsek
    python tools/save_without_parsek.py --save <folder of a multiplayer save> --out ../../logs/flights/<label>
    python provision/provision.py --profile stock-tree --lease        # Parsek back
    python tools/ksp_lease.py release

Exit 0: refused everywhere and no save file changed. 1: something opened or changed. 2: the check did not run.
"""

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time
from typing import Dict, List, Tuple

HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HARNESS)
import run as harness_run  # noqa: E402
import leaseio  # noqa: E402  (run.py puts lib/ and provision/ on the path)
import provision  # noqa: E402
import slotrun  # noqa: E402
import slots  # noqa: E402

PROBE = os.path.join(HARNESS, "provision", "probes", "SaveLockProbe")
CONTROL = os.path.join(HARNESS, "fixtures", "saves", "b1-pad-craft")
LOCK_VERSION = "0.0.0.Parsek"
BUDGET_SECONDS = 900


def tree(root: str) -> Dict[str, str]:
    """relative path -> sha256, folders as ``dir``."""
    out = {}
    for folder, dirs, names in os.walk(root):
        for name in dirs:
            out[os.path.relpath(os.path.join(folder, name), root).replace(os.sep, "/")] = "dir"
        for name in names:
            path = os.path.join(folder, name)
            with open(path, "rb") as fh:
                out[os.path.relpath(path, root).replace(os.sep, "/")] = hashlib.sha256(fh.read()).hexdigest()
    return out


def changes(before: Dict[str, str], after: Dict[str, str]) -> List[str]:
    return sorted(["added " + p for p in after if p not in before]
                  + ["gone " + p for p in before if p not in after]
                  + ["changed " + p for p in before if p in after and before[p] != after[p]])


# What a refusal leaves in the probe's lines, for each way in. A scene that stays proves nothing by itself: a window
# that never came leaves it too, and a load can end in the scene it began in.
THREW = "error=Exception: FormatException"
WINDOW_STEPS = (("menu1", "MAINMENU"), ("menu2", "MAINMENU"), ("spaceCenterLoad", "SPACECENTER"))


def tried(step: str, lines: List[str]) -> List[str]:
    """What is missing of the click through stock's window: the row, the button, the question and Ok."""
    of = "\n".join(ln for ln in lines if ln.startswith(step + " "))
    return [w for w in ("compatible=False", "picked=True loadButton=True", "afterLoad popup=Confirmation Needed",
                        "confirmed=True") if w not in of]


def judge(lines: List[str], changed: Dict[str, List[str]], retimed: str) -> Tuple[int, List[str]]:
    """(exit code, what is wrong). ``retimed`` is the copy whose dates are new: stock may rewrite its list file, the
    .loadmeta, and nothing else."""
    said = "\n".join(lines)
    if "done" not in lines or "parsekLoaded=False" not in said:
        return 2, ["the check did not run to its end in a KSP without Parsek"]
    if "spaceCenter scene=SPACECENTER" not in said or "flight scene=FLIGHT" not in said:
        return 2, ["the plain save did not open, so a refusal says nothing"]
    wrong = []
    if "loadGame game=null" not in said:
        wrong.append("LoadGame opened the save")
    for step, scene in WINDOW_STEPS + (("flightF9", "FLIGHT"),):
        states = [ln for ln in lines if ln.startswith(step + " ") and " scene=" in ln]
        missing = [] if step == "flightF9" else tried(step, lines)
        if not states or missing:
            return 2, ["%s was not tried%s" % (step, "".join(": no '%s'" % m for m in missing))]
        wrong += ["%s left its scene: %s" % (step, s) for s in states if " scene=%s " % scene not in s]
        at = step if step == "flightF9" else step + " afterConfirm"
        if not any(ln.startswith("%s %s" % (at, THREW)) for ln in lines):
            wrong.append("%s: stock did not refuse the file" % step)
    for save, what in changed.items():
        allowed = {"changed persistent.loadmeta"} if save == retimed else set()
        wrong += ["%s: %s" % (save, w) for w in what if w not in allowed]
    return (1 if wrong else 0), wrong


def stage(source: str, target: str, keep_times: bool) -> None:
    shutil.copytree(source, target, copy_function=shutil.copy2 if keep_times else shutil.copyfile)


def main() -> int:
    p = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    p.add_argument("--save", required=True, help="folder of a multiplayer save; only read")
    p.add_argument("--out", required=True, help="new folder for what the check saw")
    args = p.parse_args()
    runtime, umbrella = harness_run.Runtime(), harness_run.DEFAULT_UMBRELLA_ROOT
    out = os.path.abspath(args.out)
    os.makedirs(out)
    logger = harness_run.HarnessLogger(os.path.join(out, "check.log"))
    decision, lease = leaseio.resolve(harness_run.WORKTREE_ROOT, umbrella, runtime.now())
    if not decision.ok:
        print("no usable copy lease: %s" % decision.detail)
        return 2
    instance = slots.instance_dir(umbrella, decision.slot)
    if provision.parsek_dlls(instance):
        print("Parsek is in %s; provision it with --lease --without-parsek first" % instance)
        return 2
    with open(os.path.join(args.save, "persistent.sfs"), encoding="utf-8") as fh:
        if "version = " + LOCK_VERSION not in fh.read(4000):
            print("%s is not a locked multiplayer save" % args.save)
            return 2
    harness_run._CTX = harness_run.SelectionContext(umbrella_root=umbrella, lease_requested=True, lease=lease,
                                                    lease_decision=decision)
    if not harness_run.renew_lease(umbrella, runtime, logger) \
            or not harness_run.ensure_instance_slot_lock(instance, umbrella, runtime, logger, "save-without-parsek"):
        return 2
    plugin = os.path.join(instance, "GameData", "SaveLockProbe")
    proc, staged = None, []
    try:
        dev = os.path.join(umbrella, "Kerbal Space Program")
        subprocess.run(["dotnet", "build", PROBE, "-c", "Release", "-p:KSPDir=" + dev, "--nologo", "-v", "minimal"],
                       check=True)
        os.makedirs(plugin, exist_ok=True)
        shutil.copyfile(os.path.join(PROBE, "bin", "Release", "net472", "SaveLockProbe.dll"),
                        os.path.join(plugin, "SaveLockProbe.dll"))
        saves, stamp = os.path.join(instance, "saves"), time.strftime("%H%M%S")
        as_saved, retimed, control = ("lock%s-%s" % (stamp, n) for n in ("as-saved", "copied", "plain"))
        staged += [os.path.join(saves, s) for s in (as_saved, retimed, control)]
        stage(args.save, os.path.join(saves, as_saved), True)
        stage(args.save, os.path.join(saves, retimed), False)
        stage(CONTROL, os.path.join(saves, control), True)
        for ext in (".sfs", ".loadmeta"):
            shutil.copy2(os.path.join(args.save, "persistent" + ext), os.path.join(saves, control, "quicksave" + ext))
        locked = [as_saved, retimed]
        before = {s: tree(os.path.join(saves, s)) for s in locked + [control]}
        env = dict(os.environ, PARSEK_SAVE_LOCK_OUT=out, PARSEK_SAVE_LOCK_SAVES=";".join(locked),
                   PARSEK_SAVE_LOCK_CONTROL=control)
        launch = slotrun.ksp_launch_args(slotrun.instance_player_log(instance),
                                         harness_run.read_ksp_screen_values(instance))
        proc = harness_run.spaced_launch(umbrella, runtime, logger, lambda: runtime.launch(
            runtime.resolve_exe(instance), launch, env, instance))
        runtime.keep_muted(proc, logger)
        end = time.time() + BUDGET_SECONDS
        while runtime.poll_exit(proc) is None and time.time() < end:
            time.sleep(2)
        if runtime.poll_exit(proc) is None:
            print("still running after %d s; stopped" % BUDGET_SECONDS)
            runtime.kill_tree(proc)
            time.sleep(5)
        # Read before the saves are moved to the result folder.
        after = {s: tree(os.path.join(saves, s)) for s in before}
        changed = {s: changes(before[s], after[s]) for s in locked}
        changed["quicksave in " + control] = [c for c in changes(before[control], after[control])
                                              if c.split(" ", 1)[1].startswith("quicksave.")]
        shutil.copyfile(os.path.join(instance, "KSP.log"), os.path.join(out, "KSP.log"))
        lines = []
        if os.path.isfile(os.path.join(out, "probe.txt")):
            with open(os.path.join(out, "probe.txt"), encoding="utf-8") as fh:
                lines = fh.read().splitlines()
        code, wrong = judge(lines, changed, retimed)
        with open(os.path.join(out, "result.json"), "w", encoding="utf-8") as fh:
            json.dump({"exit": code, "wrong": wrong, "changed": changed, "files": {s: len(b) for s, b in before.items()},
                       "before": before, "after": after}, fh, indent=1)
        print("\n".join(lines))
        print("changed: %s" % json.dumps(changed, indent=1))
        print({0: "REFUSED, UNCHANGED", 1: "WRONG", 2: "DID NOT RUN"}[code], *wrong, sep="\n  ")
        return code
    finally:
        if proc is not None and proc.poll() is None:
            runtime.kill_tree(proc)
            time.sleep(5)
        # The test plugin and the saves do not stay in the copy.
        for save in staged:
            if os.path.isdir(save):
                shutil.move(save, os.path.join(out, "saves", os.path.basename(save)))
        if os.path.isdir(plugin):
            kept = os.path.join(instance, provision.WITHOUT_PARSEK_DIR, "SaveLockProbe-%d" % int(time.time()))
            os.makedirs(os.path.dirname(kept), exist_ok=True)
            os.replace(plugin, kept)
        harness_run.release_slot_locks(logger)
        logger.close()


if __name__ == "__main__":
    sys.exit(main())
