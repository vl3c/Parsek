"""``campaign_runner.py --lease``: its decisions, run.py's ``--stage-from`` under a lease,
and the real runner end to end over the real ``run.py --lease`` flying the fake KSP
(``_fake_lease_child.py``): the handover down the chain, a stage that fails, a resume, and
every way the lease can end between two lanes.
"""

import contextlib
import json
import os
import time
import unittest

import test_campaign as tc  # puts lib/, tools/ and provision/ on sys.path
import campaign as C
import campaign_runner as cr
import hlib
import leaseio
import leases
import parallel
import parallel_runner as pr
import run
import slotrun
import slots
from test_run_smoke import _write_manifest

SLOT = "stock-tree-2"
LEASE_CHILD = os.path.join(tc.HERE, "_fake_lease_child.py")

FLYABLE_SPEC = '''schema = 1
id = "%s"
tier = "daily"
instanceProfile = "stock-tree"
%s
[fixture]
saveTemplate = "fixtures/saves/%s"
injectedRecordings = "none"
craft = []
[driver]
kind = "seam"
steps = [
  { cmd = "LoadGame", args = { save = "${runSave}", name = "persistent" }, expect = "OK", budget = 30 },
  { cmd = "RunTests", args = { category = "RecordingInvariants" }, expect = "OK", budget = 30 },
  { cmd = "FlushAndQuit", expect = "OK" },
]
[expectations]
allowedAnomalies = []
[expectations.recordings]
count = { min = 1, max = 3 }
[expectations.logContracts]
required = ["BATCH_COMPLETE v1 total=[0-9]+ passed=[1-9][0-9]* failed=0 "]
forbidden = []
[runtime]
budgetSeconds = 600
%s
[retry]
policy = "once"
[expectedFail]
bugId = ""
'''


class LeaseRefusalTests(unittest.TestCase):

    def refusal(self, specs=None, profile="stock-tree", slots_requested=1):
        specs = specs or tc.SPECS
        ladder = C.parse_ladder(tc._ladder(("main", [{"id": "A"}, {"id": "B"}])), specs)
        return C.lease_refusal(ladder.stages(), specs, "%s-2" % profile, profile,
                               slots_requested, parallel.exclusive_reason)

    def test_lanes_of_the_leased_profile_fly(self):
        self.assertIsNone(self.refusal())

    def test_each_refusal_is_one_line_naming_the_cause(self):
        exclusive = dict(tc.SPECS, B=dict(tc.SPECS["B"],
                                          runtime={parallel.EXCLUSIVE_SPEC_KEY: True}))
        focus = dict(tc.SPECS, B=dict(tc.SPECS["B"], driver={"kind": "seam", "steps": [
            {"cmd": "MissionMark", "args": {parallel.FOCUS_STEP_ARG: "true"}}]}))
        paired = dict(tc.SPECS, B=dict(tc.SPECS["B"], pair={"group": "g", "role": "a"}))
        for kw, frags in (
                ({"slots_requested": 2}, ("--slots 2 needs the whole machine",)),
                ({"profile": "stock-minimal"}, ("lane A flies on stock-tree",
                                                "stock-minimal-2 is stock-minimal")),
                ({"specs": exclusive}, ("lane B needs the whole machine", "without --lease")),
                ({"specs": focus}, ("lane B needs the whole machine", "takes the foreground")),
                ({"specs": paired}, ("lane B is half of a pair", "whole machine"))):
            with self.subTest(frags=frags):
                text = self.refusal(**kw) or ""
                for frag in frags:
                    self.assertIn(frag, text)
                self.assertNotIn("\n", text)

    def test_copy_refused_reads_only_a_refused_copy(self):
        def report(verdict, subkind, lane="A"):
            return {"lanes": [{"id": lane, "verdict": verdict, "subkind": subkind}]}
        for subkind in (hlib.LEASE_INVALID_SUBKIND, hlib.SLOT_LOCKED_SUBKIND):
            self.assertEqual(subkind, C.copy_refused(report("INVALID", subkind), "A"))
        for obj in (report("INVALID", "boot-crash"), report("PASS", ""),
                    report("INVALID", hlib.LEASE_INVALID_SUBKIND, lane="B"), {}, None):
            self.assertEqual("", C.copy_refused(obj, "A"))

    def test_renew_due_past_half_the_time_to_live(self):
        lease = leases.build_lease(SLOT, "t", "o", "/w", 1000.0, "iso", 600)
        self.assertFalse(leases.renew_due(lease, 1299.0))
        self.assertTrue(leases.renew_due(lease, 1301.0))
        self.assertTrue(leases.renew_due(None, 0.0))

    def test_the_child_command_line(self):
        argv = parallel.leased_child_argv("py", "run.py", "a.ids", "r.json", "desktop",
                                          ["--stage-from", "in"])
        self.assertEqual(["py", "run.py", "--lease", "--ids-file", "a.ids",
                          "--keep-stop-request", "--report-json", "r.json", "--window",
                          "desktop", "--stage-from", "in"], argv)


class LeasedStageFromTests(tc.RunStageFromTests):
    """run.py's ``--stage-from`` cells again in a leased run, whose runner holds
    ``results/campaign/.lease-runner.lock`` instead of the machine lock."""

    def setUp(self):
        super().setUp()
        self.lock = os.path.join(run.RESULTS_DIR, "campaign", C.LEASE_RUNNER_LOCK_FILE)
        self.write_lock("tok")
        run._CTX = run.SelectionContext(lease_requested=True, lease={"slot": SLOT})

    def write_lock(self, token):
        with open(self.lock, "w") as fh:
            json.dump({"pid": os.getpid(), "token": token}, fh)

    def refusal(self, ids=("B",), token="tok", path=None, decide=run._stage_from_refusal):
        env = {slotrun.RUNNER_PID_ENV: str(os.getpid())}
        if token:
            env[slotrun.RUNNER_TOKEN_ENV] = token
        return decide(path or self.in_dir, list(ids), run.Runtime(), env)

    def test_refused_without_the_runner_token_or_for_another_lane(self):
        self.assertIn("token", self.refusal(token="other")[0])
        self.assertIn("RUNNER_TOKEN", self.refusal(token=None)[0])
        self.assertIn("not the selected lane", self.refusal(ids=("C",))[0])
        run._CTX = run.SelectionContext()
        self.assertIn("--lease child", self.refusal()[0])

    def test_refused_without_a_live_leased_runner(self):
        os.remove(self.lock)
        self.assertIn("no live campaign_runner.py --lease behind it", self.refusal()[0])
        self.write_lock("other")
        self.assertIn("does not match", self.refusal()[0])


class LeasedRunnerSmokeTests(tc.CampaignBox):

    CHILD = LEASE_CHILD

    def setUp(self):
        super().setUp()
        for sid, leaf in tc.LEAVES.items():
            self.write_spec(sid, leaf)
        self.worktree = os.path.dirname(self.harness)
        self.instance = os.path.join(self.umbrella, "automation", SLOT)
        _write_manifest(self.instance, "stock-tree")
        os.makedirs(os.path.join(self.instance, "GameData", "kRPC", "PluginData"))
        with open(os.path.join(self.instance, "settings.cfg"), "w", encoding="utf-8") as fh:
            fh.write("SCREEN_RESOLUTION_WIDTH = 1280\nSCREEN_RESOLUTION_HEIGHT = 720\n"
                     "FULLSCREEN = False\n")
        # Another session's lease is live: the exclusive route could not start.
        self.lease("stock-tree", "their-tok", os.path.join(self.umbrella, "other"))
        self.claim()

    def write_spec(self, sid, leaf, top="", runtime=""):
        with open(os.path.join(self.harness, "scenarios", sid + ".toml"), "w") as fh:
            fh.write(FLYABLE_SPEC % (sid, top, leaf, runtime))

    def lease(self, slot, token, worktree, renewed_ago=60, ttl=3600):
        sha = pr.sha256_file(os.path.join(self.umbrella, "automation", slot,
                                          *pr.PARSEK_DLL_RELPATH))
        lease = leases.build_lease(slot, token, "t", worktree, time.time() - renewed_ago, "iso",
                                   ttl, sha)
        leaseio.write_lease(self.umbrella, lease)
        return lease

    def claim(self, token="my-tok", **kw):
        leaseio.write_worktree_ref(self.worktree, self.lease(SLOT, token, self.worktree, **kw))

    def fly(self, name, *extra):
        return self.main("run", "--lease", "--ladder", "line", "--name", name, *extra)

    def text(self):
        """The runner's console, then every child's log (a red cell's evidence)."""
        logs = []
        for root, _dirs, files in os.walk(os.path.join(self.harness, "results", "campaign")):
            for name in sorted(f for f in files if f.endswith(".log") and f != "runner.log"):
                with open(os.path.join(root, name), encoding="utf-8", errors="replace") as fh:
                    logs += ["--- %s" % name, fh.read()]
        return "\n".join(self.console + logs)

    def assertRefused(self, code, *frags, name="r1", extra=()):
        self.assertEqual(code, self.fly(name, *extra), self.text())
        errors = [l for l in self.console if "[Error]" in l]
        self.assertEqual(1, len(errors), errors)
        for frag in frags:
            self.assertIn(frag, errors[0])
        self.assertEqual([], self.records())
        self.assertFalse(os.path.exists(self.run_dir(name)), "a refused name stays free")

    def test_a_campaign_flies_the_leased_copy_and_hands_its_saves_down(self):
        self.assertEqual(0, self.fly("c1"), self.text())
        (a,), (b,), (c,) = self.flown("S-A"), self.flown("S-B"), self.flown("S-C")
        for r in (a, b, c):
            self.assertEqual(SLOT, r["slot"])
            self.assertFalse(r["machineLock"], "a leased campaign never owns the machine")
        self.assertNotIn("--stage-from", a["argv"])
        self.assertIn("FIXTURE = cs-career-mc1", a["staged"])
        self.assertIn("STAGE = S-A", b["staged"])
        self.assertNotIn("FIXTURE = cs-career-orbit", b["staged"])
        self.assertEqual(["Carry Craft.craft", "Jumping Flea.craft"], b["stagedVab"])
        self.assertIn("STAGE = S-A\n", c["staged"])
        self.assertIn("STAGE = S-B\n", c["staged"])
        self.assertIn("outcome=GREEN exit=0", self.verdict("c1"))
        # Renewed at every lane; both leases outlive the campaign, both locks do not.
        self.assertLess(a["renewedAt"], b["renewedAt"])
        mine = leaseio.read_lease(self.umbrella, SLOT)
        self.assertEqual("my-tok", mine["token"])
        self.assertGreaterEqual(mine["renewedAt"], c["renewedAt"])
        self.assertEqual("their-tok", leaseio.read_lease(self.umbrella, "stock-tree")["token"])
        for path in (slots.slot_lock_path(self.umbrella, SLOT),
                     cr.lease_runner_lock_path(self.ctx())):
            self.assertFalse(os.path.exists(path), path)
        self.console.clear()
        self.assertEqual(0, self.main("status", "--name", "c1"))
        self.assertIn("finished", self.text())

    def test_a_failed_lane_stops_the_chain_and_a_resume_flies_from_it(self):
        # A batch that ran no test: a real PARSEK-FAIL from the verifier chain.
        os.environ["FAKE_LEASE_MODES"] = json.dumps({"S-B": "scene-route-wrong"})
        self.assertEqual(1, self.fly("c2"), self.text())
        self.assertEqual([], self.flown("S-C"))
        self.assertIn("chain main BROKEN at S-B: PARSEK-FAIL", self.verdict("c2"))
        os.environ["FAKE_LEASE_MODES"] = "{}"
        # Resumed with no flag: the campaign stays under the lease.
        before = len(self.flown("S-B"))
        self.assertEqual(0, self.main("resume", "--name", "c2"), self.text())
        self.assertEqual(1, len(self.flown("S-A")))
        self.assertEqual(before + 1, len(self.flown("S-B")))
        (c,) = self.flown("S-C")
        self.assertEqual(1, c["staged"].count("STAGE = S-B"))

    def test_a_lease_lost_in_flight_stops_cleanly_and_resumes_under_a_new_claim(self):
        os.environ["FAKE_LEASE_AT_LAUNCH"] = json.dumps({"S-A": "release"})
        self.assertEqual(3, self.fly("c3"), self.text())
        self.assertEqual([], self.flown("S-B"))
        text = self.verdict("c3")
        self.assertIn("outcome=STOPPED exit=3", text)
        self.assertIn("stage main S-A PASS", text)
        self.assertIn("stopped: the copy lease of %s is no longer this worktree's" % SLOT, text)
        os.environ["FAKE_LEASE_AT_LAUNCH"] = "{}"
        self.console.clear()
        self.assertEqual(2, self.main("resume", "--name", "c3"))
        self.assertIn("no live copy lease (lease-missing)", self.text())
        self.claim(token="new-tok")
        self.assertEqual(0, self.main("resume", "--name", "c3"), self.text())
        self.assertEqual([1, 1, 1], [len(self.flown(s)) for s in ("S-A", "S-B", "S-C")])
        self.assertIn("STAGE = S-A", self.flown("S-B")[0]["staged"])

    def test_a_copy_run_py_refuses_leaves_its_lane_unflown(self):
        for action, name, why in (
                ("lock", "c9", "run.py stopped at the leased copy %s on lane S-B (slot-locked)"),
                ("release", "c10", "the copy lease of %s is no longer this worktree's")):
            with self.subTest(action=action):
                before = len(self.records())
                os.environ["FAKE_LEASE_BEFORE_RUN"] = json.dumps({"S-B": action})
                self.assertEqual(3, self.fly(name), self.text())
                text = self.verdict(name)
                self.assertIn("stage main S-B NOT-FLOWN", text)
                self.assertIn("stopped: " + why % SLOT, text)
                os.environ["FAKE_LEASE_BEFORE_RUN"] = "{}"
                with contextlib.suppress(OSError):
                    os.remove(slots.slot_lock_path(self.umbrella, SLOT))
                self.claim()
                self.assertEqual(0, self.main("resume", "--name", name), self.text())
                self.assertEqual(before + 3, len(self.records()))

    def test_a_copy_provisioned_mid_campaign_stops_it(self):
        os.environ["FAKE_LEASE_AT_LAUNCH"] = json.dumps({"S-A": "repin"})
        self.assertEqual(3, self.fly("c4"), self.text())
        self.assertEqual([], self.flown("S-B"))
        self.assertIn("re-provisioned mid-campaign", self.verdict("c4"))

    def test_an_attempt_longer_than_the_lease_keeps_it(self):
        # The copy's slot lock is held by the flying run.py, so the watching runner renews
        # the expired lease instead of losing it.
        os.environ["FAKE_LEASE_AT_LAUNCH"] = json.dumps({"S-A": "expire"})
        self.assertEqual(0, self.fly("c5"), self.text())
        self.assertEqual(1, len(self.flown("S-C")))

    def test_a_campaign_started_on_the_whole_machine_continues_under_a_lease(self):
        # The exclusive route refuses beside a live lease and says what flies instead.
        self.assertEqual(3, self.main("run", "--ladder", "line", "--name", "c6", "--slots", "1"))
        self.assertIn("campaign_runner.py --lease", self.text())
        self.assertEqual(0, self.main("resume", "--lease", "--name", "c6"), self.text())
        self.assertEqual({SLOT}, {r["slot"] for r in self.records()})

    def test_a_second_leased_campaign_of_the_worktree_is_refused(self):
        path = cr.lease_runner_lock_path(self.ctx())
        os.makedirs(os.path.dirname(path))
        # A live process that is not this one.
        with open(path, "w") as fh:
            json.dump({"pid": os.getppid(), "timestamp": time.time(), "runName": "c0",
                       "selection": "campaign-runner --lease run=c0"}, fh)
        self.assertEqual(3, self.fly("c7"))
        self.assertIn("another leased campaign of this worktree is running", self.text())
        self.assertEqual([], self.records())

    def test_a_stop_between_lanes_leaves_the_rest_for_the_resume(self):
        ctx = self.ctx()
        console = self.console.append

        def stop_at_first_finish(line):
            console(line)
            if "[Finish]" in line:
                with open(ctx.stop_request_path, "w") as fh:
                    fh.write("stop\n")
        ctx.console = stop_at_first_finish
        self.assertEqual(3, cr.main(["run", "--lease", "--ladder", "line", "--name", "c8"],
                                    ctx=ctx), self.text())
        self.assertEqual(1, len(self.records()))
        self.assertEqual(0, self.main("resume", "--name", "c8"), self.text())
        self.assertEqual(3, len(self.records()))

    def test_refused_with_no_lease(self):
        leaseio.remove_worktree_ref(self.worktree)
        self.assertRefused(2, "no live copy lease (no-worktree-lease)", "ksp_lease.py claim")

    def test_refused_with_an_expired_lease(self):
        self.claim(renewed_ago=7200)
        self.assertRefused(2, "no live copy lease (lease-expired)")

    def test_refused_for_two_slots_even_on_a_dry_run(self):
        self.assertRefused(2, "--slots 2 needs the whole machine",
                           extra=("--slots", "2", "--dry-run"))

    def test_refused_for_an_exclusive_lane(self):
        self.write_spec("S-C", tc.LEAVES["S-C"], runtime="%s = true" % parallel.EXCLUSIVE_SPEC_KEY)
        self.assertRefused(2, "lane S-C needs the whole machine")

    def test_refused_for_a_dll_that_is_not_the_pin(self):
        with open(os.path.join(self.instance, *pr.PARSEK_DLL_RELPATH), "wb") as fh:
            fh.write(b"someone-elses-build")
        self.assertRefused(2, "does not carry its lease's Parsek.dll", "provision.py --profile "
                           "stock-tree --lease")

    def test_refused_while_a_run_flies_in_the_copy(self):
        with open(slots.slot_lock_path(self.umbrella, SLOT), "w") as fh:
            json.dump({"pid": os.getppid(), "timestamp": time.time(), "worktree": "w"}, fh)
        self.assertRefused(3, "a run is already flying in the leased copy")


if __name__ == "__main__":
    unittest.main()
