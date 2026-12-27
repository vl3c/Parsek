#!/usr/bin/env python3
"""Pick where the C# CI jobs run: Vlad's PC runners or GitHub's cloud.

Run by the `route` job of .github/workflows/tests.yml. The PC publishes a
heartbeat (scripts/ci-runner-heartbeat.sh, a systemd timer in the WSL distro
that hosts the runners): every 30 s it writes the repository variable
PC_RUNNER_HEARTBEAT = "<unix time> <online runners> <busy runners>", counting
the runners that take jobs, which follows the PC's free memory
(scripts/ci_runner_scaler.py). A fresh heartbeat with a free runner sends the
xUnit job to the PC; a missing, stale or unreadable one sends it to
ubuntu-latest, so a PC that is off, asleep or offline costs nothing. So does
a heartbeat with no runner or with every runner busy: a job sent to the PC
then waits in its queue, and with many pull requests open that wait passed an
hour. A push to a long-lived branch other than main (`multiplayer`) always goes
to the cloud: nobody waits for that run, so it leaves the PC to the pull
requests.

The IL graph job always goes to the cloud (`force` aside): it takes 4 to 8
minutes there, less than the xUnit job takes anywhere, and on the PC it would
hold a runner that the next pull request's xUnit job needs.

Inputs (environment): CI_LOCAL_RUNNER (`off` = always cloud, `force` = always
the PC, anything else or unset = automatic), PC_RUNNER_HEARTBEAT, IS_FORK
(`true` for a pull request from another repository: always cloud, it gets no
secrets and the PC refuses it anyway), IS_BRANCH_PUSH (`true` for a push to a
branch other than main: cloud unless CI_LOCAL_RUNNER is `force`), NOW (unix
time; defaults to the clock).

On GitHub's runners the xUnit suite is split over XUNIT_MACHINES machines (one
of them needs 25 minutes for it); the PC runs it on one runner.

Output: `runs_on=<json>` (xUnit), `runs_on_il=<json>` (IL graph),
`xunit_parts=<json>` ([1], or [1, 2, .. XUNIT_MACHINES]), `xunit_machines=<n>` and
`reason=<text>` lines appended to $GITHUB_OUTPUT
(printed when it is unset), for `runs-on: ${{ fromJSON(...) }}`.
"""

import json
import os
import sys
import time

PC_LABELS = ["self-hosted", "parsek-pc"]
CLOUD = "ubuntu-latest"
XUNIT_MACHINES = 3
FORCED = "CI_LOCAL_RUNNER=force"
# The PC beats every 30 s; three minutes without one read as gone.
MAX_AGE_SECONDS = 180
# A heartbeat this far in the future means a broken clock, not a live PC.
MAX_FUTURE_SECONDS = 60


def parse_heartbeat(text):
    """(unix time, online, busy) from the variable's value, or None."""
    parts = (text or "").split()
    if not parts:
        return None
    try:
        numbers = [int(p) for p in parts[:3]]
    except ValueError:
        return None
    while len(numbers) < 3:
        numbers.append(1 if len(numbers) == 1 else 0)
    return tuple(numbers)


def decide(mode, heartbeat, is_fork, now, is_branch_push=False):
    """(runs_on, reason): runs_on is the label list or the cloud image name."""
    mode = (mode or "").strip().lower()
    if is_fork:
        return CLOUD, "fork pull request"
    if mode == "off":
        return CLOUD, "CI_LOCAL_RUNNER=off"
    if mode == "force":
        return PC_LABELS, FORCED
    if is_branch_push:
        return CLOUD, "push to a branch other than main: the PC is left to pull requests"
    beat = parse_heartbeat(heartbeat)
    if beat is None:
        return CLOUD, "no readable PC heartbeat (%r)" % (heartbeat or "")
    stamp, online, busy = beat
    age = now - stamp
    if age > MAX_AGE_SECONDS:
        return CLOUD, "PC heartbeat is %d s old" % age
    if age < -MAX_FUTURE_SECONDS:
        return CLOUD, "PC heartbeat is %d s in the future" % -age
    if online < 1:
        return CLOUD, "PC heartbeat reports no runner online"
    if busy >= online:
        return CLOUD, "all %d PC runner(s) busy (heartbeat %d s old)" % (online, max(age, 0))
    return PC_LABELS, "PC heartbeat %d s old, %d runner(s) online, %d busy" % (max(age, 0), online, busy)


def main():
    try:
        now = int(os.environ.get("NOW") or time.time())
    except ValueError:
        now = int(time.time())
    runs_on, reason = decide(
        os.environ.get("CI_LOCAL_RUNNER"),
        os.environ.get("PC_RUNNER_HEARTBEAT"),
        os.environ.get("IS_FORK", "").strip().lower() == "true",
        now,
        os.environ.get("IS_BRANCH_PUSH", "").strip().lower() == "true")
    runs_on_il = runs_on if reason == FORCED else CLOUD
    machines = XUNIT_MACHINES if runs_on == CLOUD else 1
    lines = "runs_on=%s\nruns_on_il=%s\nxunit_parts=%s\nxunit_machines=%d\nreason=%s\n" % (
        json.dumps(runs_on), json.dumps(runs_on_il), json.dumps(list(range(1, machines + 1))), machines, reason)
    target = os.environ.get("GITHUB_OUTPUT")
    if target:
        with open(target, "a") as f:
            f.write(lines)
    sys.stdout.write(lines)
    return 0


if __name__ == "__main__":
    sys.exit(main())
