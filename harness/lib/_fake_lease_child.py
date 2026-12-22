"""The leased campaign smoke's child (test_campaign_lease): the REAL ``run.py --lease``
over the fake KSP (``_fake_ksp.py``), pointed at the temp harness.

Everything between the campaign runner's command line and the result files is run.py's
own: argument parsing, the lease lookup and renewal, the slot lock, admission against the
DLL pin, ``--stage-from``, staging, the fake game, the verifier chain, the produced-save
snapshot and ``--report-json``. Only the paths and the runtime (test_run_smoke's
``FakeRuntime``) are swapped. As the "game" boots, a line naming the lane and a recording
are added to the staged save, and what was staged goes to ``$FAKE_CHILD_STATE/stage-<lane>-<pid>.json``.

Environment: ``FAKE_CHILD_STATE``, ``FAKE_CHILD_UMBRELLA``, ``FAKE_CHILD_HARNESS`` (as for
``_fake_campaign_child``), ``FAKE_LEASE_MODES`` (lane -> _fake_ksp mode, default pass),
``FAKE_LEASE_AT_LAUNCH`` (lane -> ``release`` | ``expire`` | ``repin``: what happens to the
lease while that lane flies) and ``FAKE_LEASE_BEFORE_RUN`` (lane -> ``release`` | ``lock``:
what happens to the copy just before that lane's run.py starts).
"""

import json
import os
import sys
import time
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS = os.path.dirname(HERE)
for _p in (HERE, HARNESS):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import run  # noqa: E402  (puts provision/ on sys.path)
import leaseio  # noqa: E402
import slots  # noqa: E402
from test_run_smoke import FakeRuntime  # noqa: E402

STATE = os.environ["FAKE_CHILD_STATE"]
UMBRELLA = os.environ["FAKE_CHILD_UMBRELLA"]
TEMP_HARNESS = os.environ["FAKE_CHILD_HARNESS"]


class LaneRuntime(FakeRuntime):

    def build_tests(self, timeout):
        return run.ToolResult(0, False)

    def tests_assembly_present(self):
        return True

    def virtual_desktops(self):
        return [], None

    def launch(self, exe, args, env, cwd):
        saves = os.path.join(cwd, "saves")
        spec = next(s for s in run.load_all_specs()
                    if s["id"] == os.environ["FAKE_LEASE_LANE"])
        save = os.path.join(saves, spec["fixture"]["saveTemplate"].split("/")[-1])
        with open(os.path.join(save, "persistent.sfs"), "r+", encoding="utf-8") as fh:
            staged = fh.read()
            rec_id = uuid.uuid4().hex
            fh.write("STAGE = %s\nrecordingId = %s\n" % (spec["id"], rec_id))
        recordings = os.path.join(save, "Parsek", "Recordings")
        os.makedirs(recordings, exist_ok=True)
        with open(os.path.join(recordings, rec_id + ".prec"), "wb") as fh:
            fh.write(b"PSK0")
        record = {"lane": spec["id"], "argv": sys.argv[1:], "slot": os.path.basename(cwd),
                  "staged": staged,
                  "stagedVab": sorted(os.listdir(os.path.join(save, "Ships", "VAB"))),
                  "machineLock": os.path.exists(run.run_lock_path(UMBRELLA)),
                  "renewedAt": run._CTX.lease["renewedAt"]}
        with open(os.path.join(STATE, "stage-%s-%d.json" % (spec["id"], os.getpid())), "w",
                  encoding="utf-8") as fh:
            json.dump(record, fh)
        action = json.loads(os.environ.get("FAKE_LEASE_AT_LAUNCH") or "{}").get(spec["id"])
        slot = run._CTX.lease_slot
        lease = leaseio.read_lease(UMBRELLA, slot)
        if action == "release":
            leaseio.remove_lease(UMBRELLA, slot)
        elif action == "expire":
            leaseio.write_lease(UMBRELLA, dict(lease, renewedAt=1.0))
            time.sleep(1.0)  # several of the watching runner's beats
        elif action == "repin":
            leaseio.write_lease(UMBRELLA, dict(lease, dllSha256="ab" * 32))
        # KSP truncates its log at boot; the fake game appends.
        open(os.path.join(cwd, "KSP.log"), "w").close()
        self.mode = json.loads(os.environ.get("FAKE_LEASE_MODES") or "{}").get(
            spec["id"], "pass")
        return super().launch(exe, args, env, cwd)


def _before_run(lane: str) -> None:
    """What happened to the copy after the runner's last look and before this child."""
    action = json.loads(os.environ.get("FAKE_LEASE_BEFORE_RUN") or "{}").get(lane)
    slot = leaseio.read_worktree_ref(run.WORKTREE_ROOT)["slot"]
    if action == "release":
        leaseio.remove_lease(UMBRELLA, slot)
    elif action == "lock":
        with open(slots.slot_lock_path(UMBRELLA, slot), "w", encoding="utf-8") as fh:
            json.dump({"pid": os.getppid(), "timestamp": time.time(), "worktree": "w"}, fh)


def main() -> int:
    with open(sys.argv[sys.argv.index("--ids-file") + 1], encoding="utf-8") as fh:
        os.environ["FAKE_LEASE_LANE"] = [l.strip() for l in fh
                                         if l.strip() and not l.startswith("#")][0]
    run.HARNESS_ROOT = TEMP_HARNESS
    run.WORKTREE_ROOT = os.path.dirname(TEMP_HARNESS)
    run.DEFAULT_UMBRELLA_ROOT = UMBRELLA
    run.SCENARIOS_DIR = os.path.join(TEMP_HARNESS, "scenarios")
    run.RESULTS_DIR = os.path.join(TEMP_HARNESS, "results")
    run.COVERAGE_DIR = os.path.join(TEMP_HARNESS, "coverage")
    _before_run(os.environ["FAKE_LEASE_LANE"])
    return run.run(sys.argv[1:], runtime=LaneRuntime("pass"))


if __name__ == "__main__":
    sys.exit(main())
