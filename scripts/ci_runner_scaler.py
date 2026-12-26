#!/usr/bin/env python3
"""Follow the PC's free memory with the number of CI runners that take jobs.

Runs as root every 30 s in the WSL distro that hosts the `parsek-pc` runners
(scripts/ci-runner-heartbeat.timer / .service, before the heartbeat). A runner
takes jobs only while GitHub lists it with the label `parsek-pc`, so this
script adds and removes that label and never stops or kills anything: a runner
that loses the label finishes the job it has and gets no other. A runner whose
service is down is started when there is room for it, and it gets the label
one reading later (idle, it holds about 130 MB). The
heartbeat then counts the labelled runners, and scripts/ci_pick_runner.py
sends to GitHub what the PC has no room for.

The rule (`decide`):

    room    = free Windows memory
            + what WSL holds and does not need outside the CI jobs
            - what the KSP copies in use still have to grow
            - a margin
    runners = the most for which one job at the build's peak and the others at
              the tests' level fit in the room (`need`)

It is worked out twice, for physical memory and for the commit limit (Windows
refuses an allocation at the second one even with memory free), and once for
the size of the WSL virtual machine; the smallest answer wins. A running job
is inside "what WSL holds", so it counts in full from its first second. Only one
runner builds at a time (PARSEK_BUILD_LOCK, scripts/cloud-test.sh); on a branch
without that lock two builds can meet, and the margin is for that. A leased KSP copy with no game running (between two lanes) counts at
its full size, because the next lane starts it again within a minute.

Going down is immediate, going up needs two readings in a row with
UP_SLACK_MB to spare, so the count does not flap at a boundary.

CI_LOCAL_RUNNER=off, or a file `.ci-runner-hold` in the umbrella's automation
folder, takes the label from every runner: no new CI job starts on the PC (a
measurement lane wants that).

`--reroute` is the second half, run after the heartbeat: a job that was
already queued for the PC when the last runner lost its label would wait until
memory frees up, so its run is cancelled and, on a later pass, run again in
full, which sends it to GitHub. Only the newest run of a branch is touched,
only after REROUTE_AFTER_SECONDS in the queue and only while no runner has the
label. The cancelled runs that still have to be run again are kept in
REROUTE_FILE until they are; one whose pull request got a newer run meanwhile is
dropped, because running it again would cancel the newer one.

Any reading that fails ends the script with an error before it changes
anything; systemd then skips the heartbeat, which goes stale, and CI uses
GitHub. `--dry-run` prints the decision and changes nothing.
"""

import argparse
import base64
import glob
import json
import os
import re
import subprocess
import sys
import time
from datetime import datetime, timezone

REPO = os.environ.get("PARSEK_REPO", "vl3c/Parsek")
LABEL = os.environ.get("PARSEK_RUNNER_LABEL", "parsek-pc")
UMBRELLA = os.environ.get("PARSEK_UMBRELLA", "/mnt/c/Users/vlad3/Documents/Code/Parsek")
STATE_FILE = os.environ.get("PARSEK_SCALER_STATE", "/run/parsek-ci-scaler.json")
REROUTE_FILE = os.environ.get("PARSEK_REROUTE_STATE", "/var/lib/parsek-ci-scaler/reroute.json")
TOKEN_FILE = os.environ.get("PARSEK_HEARTBEAT_TOKEN_FILE", "/etc/parsek-ci-heartbeat/token")
POWERSHELL = "/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe"
UNIT = "actions.runner.vl3c-Parsek.%s.service"
CGROUP = "/sys/fs/cgroup/system.slice/" + UNIT
WORKFLOW = "tests.yml"

# What one xUnit job takes from Windows, measured 2026-12-26 on parsek-pc-1 with
# three KSP copies flying: free memory fell by 5.0 GB for some seconds of the
# build and by 3.3 to 3.9 GB during the tests.
JOB_BUILD_MB = 5200
JOB_TESTS_MB = 4000
# Left free on Windows whatever runs: physical memory, and the commit limit.
MARGIN_MB = 1200
COMMIT_MARGIN_MB = 3000
# Left free inside the WSL virtual machine.
VM_MARGIN_MB = 500
# A harness KSP copy once it has loaded: working set and commit.
KSP_MB = 3800
KSP_COMMIT_MB = 9400
# A KSP from any other folder is the game Vlad plays, with more mods.
PLAYER_KSP_MB = 7000
# While scripts/release.py runs on Windows (both builds, then the whole suite in
# a Debug and a Release test host side by side): at most this many runners, so
# its timing-sensitive tests keep their CPU, and this much memory per host, an
# estimate from the suite's size under mono.
RELEASE_RUNNERS = 1
RELEASE_HOSTS = 2
RELEASE_HOST_MB = 5000
# Room to spare before one more runner is let in, for UP_READINGS in a row.
UP_SLACK_MB = 300
UP_READINGS = 2

# harness/provision/leaseio.py and harness/lib/leases.py own these files.
LEASE_GLOB = ".ksp-lease-*.json"
SLOT_LOCK_GLOB = ".ksp-slot-*.lock"
SLOT_LOCK_SECONDS = 8 * 3600
HOLD_FILE = ".ci-runner-hold"

REROUTE_AFTER_SECONDS = 180

WINDOWS_PROBE = r"""
$ErrorActionPreference = 'Stop'
$o = Get-CimInstance Win32_OperatingSystem
"mem|$([int64]$o.FreePhysicalMemory)|$([int64]$o.FreeVirtualMemory)"
Get-Process vmmemWSL -ErrorAction SilentlyContinue | ForEach-Object { "vm|$($_.WS)|$($_.PM)" }
Get-Process KSP_x64 -ErrorAction SilentlyContinue | ForEach-Object { "ksp|$($_.WS)|$($_.Path)" }
Get-Process testhost* -ErrorAction SilentlyContinue | ForEach-Object { "testhost|$($_.WS)" }
if (Get-CimInstance Win32_Process -Filter "Name LIKE 'py%'" | Where-Object { $_.CommandLine -match '(^|[\\/\s"''])release\.py' }) { "release" }
"end"
"""


# ---- pure ----------------------------------------------------------------

def parse_windows(text):
    """The probe's lines as {free, commit_free, vm_resident, vm_commit, ksp:
    [(MB, path)]}, in MB. The WSL machine is `vmmemWSL`; a plain `vmmem` is
    some other virtual machine, whose memory no CI job can use."""
    out = {"free": None, "commit_free": None, "vm_resident": 0, "vm_commit": 0, "ksp": [],
           "release": False, "testhosts": 0}
    ended = False
    for line in (text or "").splitlines():
        parts = line.strip().split("|")
        if parts[0] == "mem" and len(parts) == 3:
            out["free"], out["commit_free"] = int(parts[1]) // 1024, int(parts[2]) // 1024
        elif parts[0] == "vm" and len(parts) == 3:
            out["vm_resident"], out["vm_commit"] = int(parts[1]) // (1 << 20), int(parts[2]) // (1 << 20)
        elif parts[0] == "ksp" and len(parts) == 3:
            out["ksp"].append((int(parts[1]) // (1 << 20), parts[2]))
        elif parts[0] == "testhost" and len(parts) == 2:
            out["testhosts"] += int(parts[1]) // (1 << 20)
        elif parts[0] == "release":
            out["release"] = True
        elif parts[0] == "end":
            ended = True
    if out["free"] is None or not ended:
        raise ValueError("unreadable Windows probe: %r" % (text or "")[:300])
    return out


def ksp_slot(path):
    """`stock-minimal-2` for ...\\automation\\stock-minimal-2\\KSP_x64.exe, else None."""
    parts = re.split(r"[\\/]+", path or "")
    lowered = [p.lower() for p in parts]
    if "automation" in lowered:
        i = lowered.index("automation")
        if i + 2 < len(parts):
            return parts[i + 1].lower()
    return None


def slots_in_use(leases, locks, now):
    """Slots a live lease or a live slot lock names. leases / locks: {slot: dict}."""
    used = set()
    for slot, lease in leases.items():
        if lease.get("renewedAt", 0) + lease.get("ttlSeconds", 0) > now:
            used.add(slot.lower())
    for slot, lock in locks.items():
        if lock.get("timestamp", 0) + SLOT_LOCK_SECONDS > now:
            used.add(slot.lower())
    return used


def ksp_growth(ksp, used):
    """(MB, commit MB) the games in use still have to grow to their full size."""
    grow = commit = 0.0
    seen = set()
    for mb, path in ksp:
        slot = ksp_slot(path)
        full = PLAYER_KSP_MB if slot is None else KSP_MB
        if slot is not None:
            seen.add(slot)
        missing = max(0.0, 1.0 - mb / float(full))
        grow += full * missing
        commit += KSP_COMMIT_MB * missing
    absent = len(used - seen)
    return int(grow) + absent * KSP_MB, int(commit) + absent * KSP_COMMIT_MB


def capacity(win, wsl, used):
    """({limit name: room in MB}, the smallest): what CI jobs may use in all."""
    # WSL's memory outside the runners' jobs stays; everything else it holds
    # (a running job, page cache, memory not yet given back) serves a job.
    other = max(0, wsl["used"] - wsl["jobs"])
    grow, commit_grow = ksp_growth(win["ksp"], used)
    if win["release"]:
        build = max(0, RELEASE_HOSTS * RELEASE_HOST_MB - win["testhosts"])
        grow, commit_grow = grow + build, commit_grow + build
    rooms = {
        "memory": win["free"] + max(0, win["vm_resident"] - other) - grow - MARGIN_MB,
        "commit": win["commit_free"] + max(0, win["vm_commit"] - other) - commit_grow - COMMIT_MARGIN_MB,
        "wsl": wsl["total"] - other - VM_MARGIN_MB,
    }
    return rooms, min(rooms.values())


def need(count):
    """MB for `count` runners with a job each, one of them building."""
    return 0 if count < 1 else JOB_BUILD_MB + (count - 1) * JOB_TESTS_MB


def fitting(room, installed):
    return max([n for n in range(installed + 1) if n == 0 or need(n) <= room])


def decide(room, installed, current, streak):
    """(target, streak): how many runners take jobs. `current` have the label
    now; `streak` readings in a row had room for more."""
    fits = fitting(room, installed)
    if fits <= current:
        return fits, 0
    roomy = fitting(room - UP_SLACK_MB, installed)
    if roomy <= current:
        return current, 0
    if streak + 1 < UP_READINGS:
        return current, streak + 1
    return roomy, 0


def plan_labels(runners, target):
    """(names to label, names to unlabel, services to start). Busy runners keep
    the label first, then those that have it, then the lowest number. A runner
    that is offline never keeps the label: it would come back taking jobs."""
    online = [r for r in runners if r["online"]]
    order = sorted(online, key=lambda r: (not r["busy"], not r["labelled"], r["name"]))
    keep = {r["name"] for r in order[:target]}
    return ([r["name"] for r in order if r["name"] in keep and not r["labelled"]],
            [r["name"] for r in runners if r["labelled"] and r["name"] not in keep],
            [r["name"] for r in runners if not r["online"]][:max(0, target - len(online))])


def stranded_runs(runs, jobs_of, now):
    """Run ids to send to GitHub: the newest run of its branch, with a job
    queued for the PC for REROUTE_AFTER_SECONDS. runs: newest first."""
    out, seen = [], set()
    for run in runs:
        # A pending run has no jobs yet: on main it waits behind the run
        # that may be the stranded one.
        if run["status"] == "pending":
            continue
        key = (run["event"], run["head_branch"])
        if key in seen:
            continue
        seen.add(key)
        if run["status"] == "completed":
            continue
        for job in jobs_of(run["id"]):
            if job["status"] == "queued" and LABEL in job["labels"] \
                    and now - job["created"] >= REROUTE_AFTER_SECONDS:
                out.append(run["id"])
                break
    return out


# ---- I/O -----------------------------------------------------------------

def run(cmd, timeout=30):
    done = subprocess.run(cmd, stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=timeout)
    if done.returncode != 0:
        raise RuntimeError("%s failed (%d): %s" % (cmd[0], done.returncode, done.stderr.strip()[:300]))
    return done.stdout


def gh_api(path, *args):
    text = run(["gh", "api", "repos/%s/%s" % (REPO, path)] + list(args))
    return json.loads(text) if text.strip() else None


def read_windows():
    encoded = base64.b64encode(WINDOWS_PROBE.encode("utf-16-le")).decode("ascii")
    return parse_windows(run([POWERSHELL, "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded]))


def read_wsl(names):
    """MB: the VM's size, what is used in it (cache not counted), and the
    runner units' share of that."""
    info = {}
    with open("/proc/meminfo") as f:
        for line in f:
            key, value = line.split(":", 1)
            info[key] = int(value.split()[0]) // 1024
    jobs = 0
    for name in names:
        try:
            with open(os.path.join(CGROUP % name, "memory.stat")) as f:
                stat = dict(line.split() for line in f)
        except OSError:
            continue
        jobs += sum(int(stat.get(k, 0)) for k in ("anon", "shmem", "kernel")) // (1 << 20)
    return {"total": info["MemTotal"], "used": info["MemTotal"] - info["MemAvailable"], "jobs": jobs}


def read_json_files(pattern, prefix, suffix):
    out = {}
    for path in glob.glob(os.path.join(UMBRELLA, "automation", pattern)):
        slot = os.path.basename(path)[len(prefix):-len(suffix)]
        try:
            with open(path, encoding="utf-8") as f:
                out[slot] = json.load(f)
        except FileNotFoundError:
            continue
        except ValueError:
            # Being written right now: the copy is in use.
            out[slot] = {"timestamp": time.time(), "renewedAt": time.time(), "ttlSeconds": 60}
    return out


def read_runners():
    """Every runner of the repository named parsek-pc-*, labelled or not."""
    listed = gh_api("actions/runners?per_page=100")["runners"]
    return [{"id": r["id"], "name": r["name"], "online": r["status"] == "online", "busy": r["busy"],
             "labelled": any(x["name"] == LABEL for x in r["labels"])}
            for r in sorted(listed, key=lambda r: r["name"]) if r["name"].startswith(LABEL + "-")]


def local_mode():
    for v in gh_api("actions/variables?per_page=30")["variables"]:
        if v["name"] == "CI_LOCAL_RUNNER":
            return v["value"].strip().lower()
    return ""


def held(mode):
    if mode == "off":
        return "CI_LOCAL_RUNNER=off"
    if os.path.exists(os.path.join(UMBRELLA, "automation", HOLD_FILE)):
        return "%s is there" % HOLD_FILE
    return ""


def read_streak():
    try:
        with open(STATE_FILE) as f:
            return int(json.load(f)["streak"])
    except (OSError, ValueError, KeyError, TypeError):
        return 0


def scale(dry_run):
    runners = read_runners()
    names = [r["name"] for r in runners]
    current = sum(1 for r in runners if r["labelled"] and r["online"])
    win, wsl = read_windows(), read_wsl(names)
    now = time.time()
    used = slots_in_use(read_json_files(LEASE_GLOB, ".ksp-lease-", ".json"),
                        read_json_files(SLOT_LOCK_GLOB, ".ksp-slot-", ".lock"), now)
    rooms, room = capacity(win, wsl, used)
    why = held(local_mode())
    most = min(len(runners), RELEASE_RUNNERS) if win["release"] else len(runners)
    target, streak = (0, 0) if why else decide(room, most, current, read_streak())
    add, remove, start = plan_labels(runners, target)
    print("runners taking jobs: %d -> %d of %d (%d busy)%s | room MB: %s | Windows free %d, commit free %d, "
          "WSL holds %d, used %d (jobs %d) | KSP running %d, copies in use %d%s%s" % (
              current, target, len(runners), sum(1 for r in runners if r["busy"]), " [%s]" % why if why else "",
              " ".join("%s=%d" % kv for kv in sorted(rooms.items())), win["free"], win["commit_free"],
              win["vm_resident"], wsl["used"], wsl["jobs"], len(win["ksp"]), len(used),
              " | release.py runs (at most %d, test hosts %d)" % (most, win["testhosts"]) if win["release"] else "",
              "".join([" | +" + n for n in add] + [" | -" + n for n in remove]
                      + [" | start " + n for n in start])))
    if dry_run:
        return
    ids = {r["name"]: r["id"] for r in runners}
    for name in remove:
        gh_api("actions/runners/%d/labels/%s" % (ids[name], LABEL), "-X", "DELETE")
    for name in add:
        gh_api("actions/runners/%d/labels" % ids[name], "-X", "POST", "-f", "labels[]=" + LABEL)
    for name in start:
        run(["systemctl", "start", UNIT % name])
    with open(STATE_FILE + ".tmp", "w") as f:
        json.dump({"streak": streak, "target": target, "at": int(now)}, f)
    os.replace(STATE_FILE + ".tmp", STATE_FILE)


def queued_jobs(run_id):
    jobs = gh_api("actions/runs/%d/jobs?per_page=50" % run_id)["jobs"]
    return [{"status": j["status"], "labels": j["labels"],
             "created": datetime.strptime(j["created_at"], "%Y-%m-%dT%H:%M:%SZ")
             .replace(tzinfo=timezone.utc).timestamp()} for j in jobs]


def rerun_decision(run, runs):
    """`wait`, `rerun` or `drop` for a run this script cancelled. runs: the
    newest runs of the workflow."""
    if run["status"] != "completed":
        return "wait"
    if run["conclusion"] != "cancelled":
        return "drop"
    newer = any(r["id"] > run["id"] and r["event"] == run["event"] and r["head_branch"] == run["head_branch"]
                for r in runs)
    return "drop" if newer and run["event"] == "pull_request" else "rerun"


def read_cancelled():
    try:
        with open(REROUTE_FILE) as f:
            return [int(i) for i in json.load(f)]
    except FileNotFoundError:
        return []


def write_cancelled(ids):
    os.makedirs(os.path.dirname(REROUTE_FILE), exist_ok=True)
    with open(REROUTE_FILE + ".tmp", "w") as f:
        json.dump(ids, f)
    os.replace(REROUTE_FILE + ".tmp", REROUTE_FILE)


def reroute(dry_run):
    cancelled = read_cancelled()
    no_room = not any(r["labelled"] and r["online"] for r in read_runners())
    if no_room and local_mode() == "force":
        print("no runner takes jobs, but CI_LOCAL_RUNNER=force: a new run would queue here again")
        no_room = False
    if not cancelled and not no_room:
        return
    runs = gh_api("actions/workflows/%s/runs?per_page=60" % WORKFLOW)["workflow_runs"]
    for run_id in list(cancelled):
        decision = rerun_decision(gh_api("actions/runs/%d" % run_id), runs)
        print("run %d, cancelled here: %s" % (run_id, decision))
        if dry_run or decision == "wait":
            continue
        if decision == "rerun":
            gh_api("actions/runs/%d/rerun" % run_id, "-X", "POST")
        cancelled.remove(run_id)
        write_cancelled(cancelled)
    if not no_room:
        return
    for run_id in stranded_runs(runs, queued_jobs, time.time()):
        if run_id in cancelled:
            continue
        print("run %d waits for a PC runner that takes no jobs: cancel it, then run it again" % run_id)
        if dry_run:
            continue
        # Written first: a run cancelled and forgotten would stay red.
        cancelled.append(run_id)
        write_cancelled(cancelled)
        gh_api("actions/runs/%d/cancel" % run_id, "-X", "POST")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--reroute", action="store_true")
    args = parser.parse_args(argv)
    if os.access(TOKEN_FILE, os.R_OK):
        with open(TOKEN_FILE) as f:
            os.environ["GH_TOKEN"] = f.read().strip()
    (reroute if args.reroute else scale)(args.dry_run)
    return 0


if __name__ == "__main__":
    sys.exit(main())
