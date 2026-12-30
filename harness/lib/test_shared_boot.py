"""Shared boot (run.py --shared-boot): the pure rules of sharedboot.py, then whole
selections over the fake KSP. The property under test: a lane that shared a KSP counts only
as a clean PASS; everything else is decided by a flight alone."""

import json
import os
import shutil
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import _fake_ksp  # noqa: E402
import hlib  # noqa: E402
import run  # noqa: E402
import runindex  # noqa: E402
import sharedboot  # noqa: E402
import test_run_smoke as smoke  # noqa: E402


def lane(sid, template="fixtures/saves/fresh-career", labels=(), required=(), forbidden=(),
         **changes):
    spec = smoke._make_spec(template, 30, 600)
    spec["id"] = sid
    spec["driver"]["steps"] = (
        [{"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
          "expect": "OK", "budget": 30}]
        + [{"cmd": "MissionMark", "args": {"label": label}, "expect": "OK"} for label in labels]
        + [{"cmd": "FlushAndQuit", "expect": "OK"}])
    spec["expectations"]["logContracts"] = {"required": list(required),
                                            "forbidden": list(forbidden)}
    spec.update(changes)
    return spec


class EligibilityTests(unittest.TestCase):
    def reason(self, change):
        spec = lane("X", labels=["m"])
        change(spec)
        return sharedboot.ineligible_reason(spec)

    def test_a_plain_seam_lane_may_share(self):
        self.assertEqual("", self.reason(lambda s: None))

    def test_every_exclusion_names_itself(self):
        steps = lambda s: s["driver"]["steps"]  # noqa: E731
        cases = {
            "mission": lambda s: s["driver"].update(kind="autopilot"),
            "autorun": lambda s: s["driver"].update(autorun={"tests": "A"}),
            "first-step-not-loadgame": lambda s: steps(s).pop(0),
            "flush-and-quit-not-last": lambda s: steps(s).append({"cmd": "SaveGame"}),
            "two-boot-lane": lambda s: steps(s)[1].update(relaunchAfter="kill"),
            "verb:RunTests": lambda s: steps(s).insert(1, {"cmd": "RunTests"}),
            "verb-undecided:Brandnew": lambda s: steps(s).insert(1, {"cmd": "Brandnew"}),
            "ghost-samples": lambda s: s["runtime"].update(ghostSamples="all"),
            "cursor-or-focus": lambda s: s["runtime"].update(exclusive=True),
            "injected-recordings":
                lambda s: s["fixture"].update(injectedRecordings="all-synthetic"),
            "paired-lane": lambda s: s.update(pair={"group": "g", "role": "a"}),
            "race-shared-folder": lambda s: s["fixture"].update(race={"sharedFolder": "empty"}),
            "harness-step": lambda s: steps(s).insert(1, {"harness": "raceFolder", "args": {}}),
            "expectation:soak": lambda s: s["expectations"].update(soak={"x": 1}),
            "expected-fail": lambda s: s.update(expectedFail={"bugId": "B"}),
            "quit-line-contract": lambda s: s["expectations"]["logContracts"].update(
                required=["flushandquit: Application\\.Quit"]),
        }
        for want, change in cases.items():
            with self.subTest(want):
                self.assertEqual(want, self.reason(change))

    def test_every_implemented_verb_is_decided_once(self):
        both = set(sharedboot.SOLO_VERBS) & sharedboot.SHARED_VERBS
        self.assertEqual(set(), both)
        unknown = (set(sharedboot.SOLO_VERBS) | sharedboot.SHARED_VERBS) - set(
            hlib.IMPLEMENTED_SEAM_VERBS)
        self.assertEqual(set(), unknown)

    def test_no_committed_lane_waits_for_a_verb_decision(self):
        import tools.shared_boot_plan as plan_tool
        plan = plan_tool.build_plan(plan_tool.load_specs(
            os.path.join(run.HARNESS_ROOT, "scenarios")), 8)
        self.assertEqual([], [r for r in plan["reasons"] if r.startswith("verb-undecided")])
        self.assertEqual(plan["lanes"], plan["eligible"] + sum(plan["reasons"].values()))
        self.assertGreater(plan["bootsSaved"], 0)

    def test_an_unmet_or_missing_reply_is_not_a_completed_drive(self):
        drive = run.DriveResult()
        self.assertFalse(run._drive_all_met(drive))
        drive.steps_with_ids = [{"id": "0001", "cmd": "SaveGame", "expect": "OK"}]
        self.assertFalse(run._drive_all_met(drive))
        drive.response_lines = ["id=0001 cmd=SaveGame verdict=REJECTED seq=1"]
        self.assertFalse(run._drive_all_met(drive))
        drive.response_lines = ["id=0001 cmd=SaveGame verdict=OK seq=1"]
        self.assertTrue(run._drive_all_met(drive))
        drive.killed_pids = [1]
        self.assertFalse(run._drive_all_met(drive))

    def test_no_spec_may_carry_the_stay_argument(self):
        spec = lane("X")
        spec["driver"]["steps"][-1]["args"] = {"stay": "flush"}
        errors = hlib.validate_spec(spec, {}, []).errors
        self.assertTrue(any("stay=" in e for e in errors), errors)
        self.assertFalse(any("stay=" in e for e in hlib.validate_spec(lane("X"), {}, []).errors))

    def test_boot_key_separates_what_a_boot_fixes(self):
        base = sharedboot.boot_key(lane("X"))
        self.assertEqual(base, sharedboot.boot_key(lane("Y")))
        for change in ({"instanceProfile": "stock-tree"},
                       {"runtime": {"budgetSeconds": 600, "screenResolution": "1920x1080"}},
                       {"runtime": {"budgetSeconds": 600,
                                    "kspSettings": {"DECLUTTER_KSC": False}}}):
            with self.subTest(change):
                self.assertNotEqual(base, sharedboot.boot_key(lane("Z", **change)))

    def test_order_groups_by_boot_and_keeps_every_lane(self):
        solo = lane("S", expectedFail={"bugId": "B"})
        tree = lambda sid: lane(sid, instanceProfile="stock-tree")  # noqa: E731
        got = [s["id"] for s in sharedboot.order_selection(
            [lane("A"), solo, tree("T1"), lane("B"), tree("T2")])]
        self.assertEqual(["A", "B", "T1", "T2", "S"], got)

    def test_boots_needed(self):
        self.assertEqual(4, sharedboot.boots_needed([9, 8, 1, 0], 8))


def _tc(text):
    return b"[LOG 01:00:00.000] [Parsek][INFO][TestCommands] " + text + b"\n"


class SliceTests(unittest.TestCase):
    BOOT = b"[LOG] boot\n[Parsek] SessionStart\n"
    ONE = (_tc(b"recv id=0001 cmd=LoadGame args=2") + b"one\n"
           + _tc(b"flushandquit: saved=true game-loaded=true; staying (shared boot)"))
    PAUSE = b"paused\n"
    LEAVE = _tc(b"recv id=shared-boot-menu cmd=FlushAndQuit args=1")
    TAIL = b"unload\n" + _tc(b"flushandquit stay=menu: main menu settled elapsed=1.0s")
    TWO = (b"idle\n" + _tc(b"recv id=0001 cmd=LoadGame args=2") + b"two\n"
           + _tc(b"flushandquit: saved=true game-loaded=true; quitting") + b"bye\n")

    def setUp(self):
        self.log = self.BOOT + self.ONE + self.PAUSE + self.LEAVE + self.TAIL + self.TWO

    def test_each_lane_reads_the_boot_and_its_own_part(self):
        prefix = sharedboot.boot_prefix(self.log)
        self.assertEqual(self.BOOT, prefix)
        one = sharedboot.slice_log(self.log, prefix, len(prefix), 1, "b", last=False)
        self.assertEqual(self.BOOT + one.marker + self.ONE + self.TAIL, one.data)
        self.assertEqual(self.BOOT + one.marker + self.ONE, one.before_teardown)
        start = sharedboot.settled_end(self.log, len(prefix))
        two = sharedboot.slice_log(self.log, prefix, start, 2, "b", last=True)
        self.assertEqual(self.BOOT + two.marker + self.TWO, two.data)
        self.assertTrue(two.before_teardown.endswith(b"quitting\n"))
        self.assertNotIn(b"[Parsek]", one.marker)
        self.assertEqual(1, two.data.count(b"SessionStart"))

    def test_a_missing_line_refuses_the_cut(self):
        for gone in (self.ONE[-90:], self.LEAVE, self.TAIL):
            with self.subTest(gone):
                log = self.log.replace(gone, b"\n", 1)
                self.assertIsNone(sharedboot.slice_log(
                    log[:-len(self.TWO)], self.BOOT, len(self.BOOT), 1, "b", last=False))


class SeamLiteralTests(unittest.TestCase):
    """The slicer and the harness's own commands stand on these C# literals."""

    def source(self, name):
        path = os.path.join(run.WORKTREE_ROOT, "Source", "Parsek", "TestCommands", name)
        with open(path, encoding="utf-8-sig") as fh:
            return fh.read()

    def test_the_cut_lines_and_the_argument_are_the_seams(self):
        pure = self.source("TestCommandFlushAndQuit.cs")
        self.assertIn('StayArgKey = "%s"' % sharedboot.STAY_ARG, pure)
        self.assertIn('case "%s": mode = FlushStayMode.Flush' % sharedboot.STAY_FLUSH, pure)
        self.assertIn('case "%s": mode = FlushStayMode.Menu' % sharedboot.STAY_MENU, pure)
        self.assertIn("BoundaryBudgetSeconds = 120.0", pure)
        self.assertGreater(sharedboot.BOUNDARY_WAIT_SECONDS, 120.0)
        settled = self.source("ParsekTestCommandAddon.SharedBoot.cs")
        line = settled.index('Info(Tag, $"flushandquit stay=menu: main menu settled ')
        # stock buffers KSP.log, and nothing after this line would push it to disk
        self.assertIn("GameSettings.LOG_INSTANT_FLUSH = true;", settled[:line])
        self.assertIn("GameSettings.LOG_INSTANT_FLUSH = instantFlush;", settled[line:])
        self.assertEqual(2, self.source("ParsekTestCommandAddon.cs").count(
            'Info(Tag, $"flushandquit: saved='))
        self.assertIn('Info(Tag, $"recv id={id} cmd=', self.source("TestCommandDiagnostics.cs"))
        self.assertIn('Tag = "TestCommands"', self.source("TestCommandDiagnostics.cs"))


class ProvisionalRuleTests(unittest.TestCase):
    def test_only_a_clean_pass_stands(self):
        self.assertEqual("", sharedboot.provisional_reason("PASS", "", "", [], []))
        for verdict in hlib.VERDICTS:
            if verdict != "PASS":
                self.assertIn(verdict, sharedboot.provisional_reason(verdict, "x", "", [], []))
        for args in (("late", [], []), ("", ["p"], []), ("", [], ["p"])):
            self.assertTrue(sharedboot.provisional_reason("PASS", "", *args))

    def test_no_counter_reads_a_provisional_record(self):
        rec = {hlib.RESULT_MODE_KEY: hlib.RESULT_MODE_SHARED_PROVISIONAL, "verdict": "INVALID"}
        self.assertTrue(hlib.is_uncounted_result(rec))
        self.assertTrue(hlib.is_uncounted_result({"mode": "hold"}))
        self.assertFalse(hlib.is_uncounted_result({"verdict": "PASS"}))
        self.assertIsNone(runindex.build_row("r", rec, None, None)[0])


class _Runtime(smoke._SelectionRuntime):
    """Launches like KSP: a boot truncates KSP.log."""

    def launch(self, exe, args, env, cwd):
        open(os.path.join(cwd, "KSP.log"), "w").close()
        env = dict(env)
        env[_fake_ksp.SHARED_ENV] = "1"
        proc = super().launch(exe, args, env, cwd)
        self.procs = getattr(self, "procs", []) + [proc]
        return proc


class SharedSelectionSmokeTests(unittest.TestCase):
    def setUp(self):
        self.box = tempfile.mkdtemp(prefix="parsek-shared-")
        self.addCleanup(shutil.rmtree, self.box, ignore_errors=True)
        self.instance = os.path.join(self.box, "instance")
        os.makedirs(self.instance)
        smoke._write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.box, "fresh-career")
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        p = mock.patch.object(run, "RESULTS_DIR", os.path.join(self.box, "results"))
        p.start()
        self.addCleanup(p.stop)

    def lane(self, sid, **kw):
        return lane(sid, self.template, **kw)

    def fly(self, specs, per_boot=8, expect_code=0, stage=None, heartbeat=None,
            stop_after=None):
        rt = self.rt = _Runtime({}, os.path.join(self.box, "Player.log"))
        orig_stage = run.stage_fixture

        def staging(spec, instance_dir, runtime, logger):
            rt.current_scenario = spec.get("id")
            if stage is not None:
                out = stage(spec, rt)
                if out is not None:
                    return out
            return orig_stage(spec, instance_dir, runtime, logger)

        polls = {"n": 0}

        def stopping(logger):
            polls["n"] += 1
            return stop_after is not None and polls["n"] > stop_after

        env = {k: v for k, v in os.environ.items()
               if k not in (hlib.SERIAL_VERIFY_ENV, hlib.RESULTS_ARCHIVE_OPT_OUT_ENV)}
        args = mock.Mock(instance_dir=self.instance, no_coverage=True, serial_verify=False,
                         shared_boot=per_boot)
        logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "shared_harness.log"))
        patches = [mock.patch.dict(os.environ, env, clear=True),
                   mock.patch.object(hlib, "validate_spec", lambda *a, **k: smoke._Valid()),
                   mock.patch.object(run, "resolve_mission_schemas",
                                     lambda s, lg=None: (None, [])),
                   mock.patch.object(run, "consume_stop_request", stopping),
                   mock.patch.object(run, "stage_fixture", staging)]
        if heartbeat is not None:
            patches.append(mock.patch.object(run, "heartbeat_run_lock", heartbeat))
        try:
            for p in patches:
                p.start()
            self.code = run._run_selection(specs, specs, {}, self.box, args, rt, logger, None,
                                           "id=*")
        finally:
            for p in reversed(patches):
                p.stop()
            logger.close()
        with open(logger.log_path, encoding="utf-8") as fh:
            self.log = fh.read()
        self.results = {}
        for name in sorted(os.listdir(run.RESULTS_DIR)):
            if name.endswith(".json") and not name.endswith("_status.json"):
                with open(os.path.join(run.RESULTS_DIR, name), encoding="utf-8") as fh:
                    obj = json.load(fh)
                self.results.setdefault(obj["scenarioId"], []).append(obj)
        for proc in getattr(rt, "procs", []):
            self.assertIsNotNone(proc.poll(), "a KSP outlived the selection")
        self.assertEqual(expect_code, self.code, self.log)

    def counted(self, sid):
        rows = [r for r in self.results.get(sid, []) if not hlib.is_uncounted_result(r)]
        self.assertEqual(1, len(rows), "%s: %s" % (sid, self.results.get(sid)))
        return rows[0]

    def provisional(self, sid):
        rows = [r for r in self.results.get(sid, []) if hlib.is_uncounted_result(r)]
        return rows[0] if rows else None

    def lane_log(self, result):
        shots = os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"])
        with open(os.path.join(shots, "KSP.log"), encoding="utf-8") as fh:
            return fh.read()

    # ---- the plain path ---------------------------------------------------

    def test_three_lanes_one_boot_each_with_its_own_log(self):
        self.fly([self.lane("L%d" % i, labels=["mark-%d" % i], required=["mark-%d\\b" % i],
                            forbidden=["mark-%d\\b" % ((i + 1) % 3)] if i != 2 else [])
                  for i in range(3)])
        self.assertEqual(["L0#1"], self.rt.launch_order)
        for i in range(3):
            row = self.counted("L%d" % i)
            self.assertEqual("PASS", row["verdict"], row)
            self.assertEqual(i + 1, row["sharedBoot"]["index"])
            self.assertEqual(["L%d" % k for k in range(i)], row["sharedBoot"]["after"])
            text = self.lane_log(row)
            self.assertEqual(["mark-%d" % i],
                             [m for m in ("mark-0", "mark-1", "mark-2") if m in text])
            self.assertEqual(1, text.count("SessionStart runUtc="))
        self.assertIn("quitting", self.lane_log(self.counted("L2")))

    def test_the_cap_starts_a_new_boot(self):
        self.fly([self.lane("L%d" % i) for i in range(5)], per_boot=2)
        self.assertEqual(["L0#1", "L2#1", "L4#1"], self.rt.launch_order)
        self.assertNotIn("sharedBoot", self.counted("L4"))

    def test_an_ineligible_lane_flies_alone_and_last(self):
        solo = self.lane("S", expectedFail={"bugId": "B"})
        self.fly([solo, self.lane("A"), self.lane("B")], expect_code=1)  # XPASS counts red
        self.assertEqual(["A#1", "S#1"], self.rt.launch_order)
        self.assertNotIn("sharedBoot", self.counted("S"))

    def test_without_the_flag_nothing_changes(self):
        specs = [self.lane("B"), self.lane("A")]
        self.fly(specs, per_boot=None)
        self.assertEqual(["B#1", "A#1"], self.rt.launch_order)
        self.assertNotIn("sharedBoot", self.counted("A"))
        self.assertNotIn("SharedBoot", self.log)
        with open(os.path.join(self.instance, "parsek-test-commands.txt")) as fh:
            self.assertNotIn("stay=", fh.read())

    # ---- a leak neither invents nor hides a verdict -------------------------

    def test_a_leaked_red_flies_alone_and_the_flight_alone_counts(self):
        self.fly([self.lane("A"), self.lane("B", labels=["fake-leak"],
                                            forbidden=["\\[Parsek\\]\\[WARN\\]"]),
                  self.lane("C")])
        self.assertEqual(["A#1", "B#1"], self.rt.launch_order)
        first = self.provisional("B")
        self.assertEqual(("INVALID", sharedboot.PROVISIONAL_SUBKIND),
                         (first["verdict"], first["subkind"]))
        self.assertEqual("PARSEK-FAIL", first["sharedBoot"]["verdict"])
        self.assertEqual("PASS", self.counted("B")["verdict"])
        self.assertIn("LEAK SUSPECT", self.log)
        self.assertEqual("PASS", self.counted("C")["verdict"])
        with open(os.path.join(run.RESULTS_DIR, "summary.txt"), encoding="utf-8") as fh:
            marked = [ln.split()[1:3] for ln in fh
                      if ln.rstrip("\n").endswith(sharedboot.SUMMARY_REFLY_MARK)]
        self.assertEqual([["INVALID", "B"]], marked)

    def test_a_real_red_stays_red_alone(self):
        self.fly([self.lane("A"), self.lane("B", required=["never printed"]), self.lane("C")],
                 expect_code=1)
        self.assertEqual("PARSEK-FAIL", self.counted("B")["verdict"])
        self.assertIsNotNone(self.provisional("B"))
        self.assertIn("same verdict alone", self.log)

    def test_a_once_per_process_warning_cannot_hide_a_red(self):
        # A prints the only copy; B, which forbids it, would pass on its own part.
        self.fly([self.lane("A", labels=["fake-once"]),
                  self.lane("B", labels=["fake-once"], forbidden=["fake once per process"])],
                 expect_code=1)
        self.assertEqual("PASS", self.provisional("B")["sharedBoot"]["verdict"])
        self.assertEqual("PARSEK-FAIL", self.counted("B")["verdict"])

    def test_a_line_only_the_unload_writes_does_not_satisfy_a_requirement(self):
        self.fly([self.lane("A", labels=["fake-tail"], required=["fake unload line"]),
                  self.lane("B")])
        self.assertIn("only in the unload", self.provisional("A")["sharedBoot"]["reason"])
        self.assertEqual("PASS", self.counted("A")["verdict"])

    # ---- faults of the shared process itself ---------------------------------

    def test_a_crash_ends_the_boot_and_the_lane_flies_alone(self):
        self.fly([self.lane("A"), self.lane("B", labels=["fake-crash"]), self.lane("C"),
                  self.lane("D")])
        self.assertEqual(["A#1", "C#1", "B#1"], self.rt.launch_order)
        for sid in "ABCD":
            self.assertEqual("PASS", self.counted(sid)["verdict"])

    def test_an_unmet_step_ends_the_boot(self):
        self.fly([self.lane("A"), self.lane("B", labels=["fake-refuse"]), self.lane("C")])
        self.assertEqual(["A#1", "C#1", "B#1"], self.rt.launch_order)
        self.assertEqual("PASS", self.counted("B")["verdict"])

    def test_a_failed_return_to_the_menu_makes_the_lane_provisional(self):
        for label in ("fake-menuerror", "fake-menucrash"):
            with self.subTest(label):
                shutil.rmtree(run.RESULTS_DIR, ignore_errors=True)
                self.fly([self.lane("A", labels=[label]), self.lane("B"), self.lane("C")])
                self.assertEqual(["A#1", "B#1", "A#2"], self.rt.launch_order)
                self.assertEqual("PASS", self.counted("A")["verdict"])
                self.assertIsNotNone(self.provisional("A"))

    def test_a_game_that_dies_at_the_menu_costs_no_lane(self):
        beats = []

        def heartbeat(*a, **k):
            if beats:
                self.rt.procs[-1].wait(10)  # B starts only once the idle game is gone
            beats.append(1)
            return True
        self.fly([self.lane("A", labels=["fake-idledeath"]), self.lane("B")],
                 heartbeat=heartbeat)
        self.assertEqual(["A#1", "B#1"], self.rt.launch_order)
        self.assertEqual("PASS", self.counted("A")["verdict"])
        self.assertEqual("PASS", self.counted("B")["verdict"])
        self.assertIsNone(self.provisional("B"))

    def test_staging_beside_the_live_game_that_fails_is_staged_again_alone(self):
        def stage(spec, rt):
            if spec["id"] == "B" and not getattr(rt, "failed_once", False):
                rt.failed_once = True
                raise PermissionError("held open")
            return None
        self.fly([self.lane("A"), self.lane("B"), self.lane("C")], stage=stage)
        self.assertEqual("PASS", self.counted("B")["verdict"])
        self.assertIsNotNone(self.provisional("B"))

    # ---- stopping --------------------------------------------------------------

    def test_a_stop_before_the_flight_alone_leaves_no_verdict_and_says_so(self):
        # Polls: A, B, then B's flight alone.
        self.fly([self.lane("A"), self.lane("B", required=["never printed"])],
                 stop_after=2, expect_code=1)
        self.assertTrue(all(hlib.is_uncounted_result(r) for r in self.results["B"]))
        self.assertIn("NO verdict: B", self.log)

    def test_a_lost_lock_closes_the_game_and_writes_the_owed_lane_off(self):
        beats = {"n": 0}

        def heartbeat(*a, **k):
            beats["n"] += 1
            return beats["n"] <= 1
        self.fly([self.lane("A"), self.lane("B"), self.lane("C")], heartbeat=heartbeat,
                 expect_code=1)
        self.assertEqual("PASS", self.counted("A")["verdict"])
        self.assertEqual("instance-locked", self.counted("B")["subkind"])


class CommandLineTests(unittest.TestCase):
    def test_modes_without_the_pipelined_loop_are_refused(self):
        for argv in (["--shared-boot", "1"], ["--shared-boot", "--serial-verify"],
                     ["--shared-boot", "4", "--hold"]):
            with self.subTest(argv), mock.patch("sys.stderr"):
                with self.assertRaises(SystemExit) as ctx:
                    run.run(["--id", "X"] + argv, runtime=mock.Mock())
                self.assertEqual(2, ctx.exception.code)


if __name__ == "__main__":
    unittest.main()
