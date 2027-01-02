"""Fake-KSP smoke test for the M-A5 run.py I/O shell.

Per the design Test Plan (and MEMORY: an agent cannot pilot KSP), the thin
run.py shell -- subprocess launch, channel-file tail, process-tree kill, verifier
dispatch -- is exercised by a FAKE KSP: a real child process (``_fake_ksp.py``)
that reads the command file and writes scripted responses / journal /
BATCH_COMPLETE-bearing KSP.log lines. This drives run.py's full per-attempt loop
(admit -> lock -> preflight -> stage -> launch -> drive -> budget -> verify ->
classify -> result) with NO real game.

Two required end-to-end runs (design Fake-KSP happy path + hang -> KILLED), plus
a boot-crash retry case for coverage:
  - PASS:   the stub responds OK to every step and emits a clean batch; run.py
            drives it to a PASS result with every verifier PASS/SKIPPED.
  - KILLED: the stub wedges on RunTests; the run-budget watchdog kills the process
            tree within budget and classifies KILLED with the killed-run
            log-validation mode selected. Fails if the harness hangs (no budget
            enforcement) or reds a killed run on marker-pairing.
  - INVALID(boot-crash): the stub exits during boot-wait with no response;
            classified INVALID(boot-crash), retryable.

The verifier SUBPROCESSES (analyzer / log-validate / collect-logs / inject) are
stubbed by the FakeRuntime so CI needs neither dotnet nor pwsh; the file-reading +
hlib-parsing half of the chain stays REAL (the stub writes real report files that
run.py reads and hlib parses).

Runnable with the stdlib runner only::

    python -m unittest discover -s harness/lib
"""

import ast
import copy
import hashlib
import inspect
import functools
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import textwrap
import time
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HARNESS_ROOT, HERE):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import ghostlife  # noqa: E402
import hlib  # noqa: E402
import raceboard  # noqa: E402
import raceparse  # noqa: E402
import oracle  # noqa: E402
import rendercompose  # noqa: E402
import run  # noqa: E402
import _fixture_corpus as corpus  # noqa: E402
import savepatch  # noqa: E402
import status  # noqa: E402
import test_racefolder  # noqa: E402


def setUpModule():
    corpus.share_toml(run)


FAKE_KSP = os.path.join(HERE, "_fake_ksp.py")
FAKE_MISSION = os.path.join(HERE, "_fake_mission.py")


class FakeRuntime(run.Runtime):
    """Injectable runtime that launches the fake-KSP stub instead of KSP_x64.exe
    and stubs the external verifier subprocesses. Process launch / poll / kill and
    the wall clock stay REAL, so the tail / budget / kill plumbing is exercised.

    M-B1: also fakes the mission subprocess (``_fake_mission.py``) and the venv
    stamp / requirements reads, so the autopilot handoff drives end to end with no
    real venv and no kRPC. ``mission_mode`` scripts the fake mission's verdict;
    ``venv_ok`` toggles the pre-launch venv admission; ``launch_count`` proves a
    venv refusal boots ZERO KSPs."""

    def __init__(self, mode, mission_mode="ok", venv_ok=True, seed_mode="ok",
                 career_funds=25000.0, career_science=0.0, career_rep=0.0,
                 analyzer_fail_calls=0, produced_parsed=True, inject_noop=False,
                 render_manifest_text=None, ghost_lifecycle_log_text=None,
                 analyzer_red=False, launch_files=None, part_parity_source=None,
                 produced_save_files=None, ghost_samples_text=None):
        self.mode = mode
        # Files the "game" writes at launch, {instance-relative path: text}: the race
        # shared-folder cells use it to stand for the game writing into ${raceShared}.
        self.launch_files = dict(launch_files or {})
        # Named saves (file name -> .sfs text) the fake KSP "writes" into the produced
        # save folder at launch, the way a lane's `SaveGame name=` steps would; read
        # by the careerCompare row.
        self.produced_save_files = produced_save_files or {}
        # The synthetic sweep directory the fake KSP copies into its label dir on a
        # PartParitySweep `op=run` (_fake_ksp.PARTPARITY_SOURCE_ENV).
        self.part_parity_source = part_parity_source
        # The GhostRenderTrace mesh-lifecycle lines the fake KSP "writes" into its
        # KSP.log, APPENDED at launch for the render-manifest reason below (after
        # staging, which is where a real run's lines land). Append, never write:
        # the fake KSP appends its own session markers to the same file, and
        # clobbering them would break every other row that reads the log.
        self.ghost_lifecycle_log_text = ghost_lifecycle_log_text
        # M-A7: the text the fake KSP "writes" as its render manifest, dropped at
        # LAUNCH time - i.e. AFTER staging, which is where the real recorder's
        # scene-exit / teardown flush lands. Writing it before run_attempt would
        # place it ahead of the stage rotation and would test nothing about the
        # artifact this attempt produced.
        self.ghost_samples_text = ghost_samples_text
        self.render_manifest_text = render_manifest_text
        # HARNESS-INJECT-FAILS-OPEN seam: when True, run_inject exits 0 having
        # written NOTHING - the measured `--no-build`-against-a-never-built-assembly
        # shape (and the KSP.log lock-probe refusal, which exits the same way).
        self.inject_noop = inject_noop
        self.inject_call_count = 0
        # Item 10: when False the PRODUCED-save careerSave block is {parsed:false}, so an
        # active ledger-oracle slot 8 must classify tooling INVALID (the analyzer could
        # not parse the produced save), never PARSEK-FAIL missing-facet.
        self.produced_parsed = produced_parsed
        self.mission_mode = mission_mode
        self.venv_ok = venv_ok
        # M-A5.1 subprocess-scoped retry seam: the FIRST `analyzer_fail_calls`
        # run_analyzer invocations simulate a WEDGED analyzer (timed_out tooling fault,
        # no report written); subsequent calls produce the clean RED=0 report. Counts
        # across BOTH the in-attempt subprocess retry and any whole-attempt retry.
        self.analyzer_fail_calls = analyzer_fail_calls
        self.analyzer_call_count = 0
        # GUI-census seam: when True the produced-save report carries RED=1 with one
        # real non-baselined FAIL, i.e. the shape a HOST with pre-existing findings
        # produces. It is the input the `[expectations.analyzer] gating = false` legs
        # need, and the only way to prove report-only differs from gating over the
        # SAME analyzer output.
        self.analyzer_red = analyzer_red
        # M-B2 seed baseline seam. seed_mode scripts the pre-launch analyzer over the
        # STAGED template: "ok" (parsed career pools), "sandbox" (parsed, no pools ->
        # fixture-authoring INVALID), "unparsed" (parsed:false -> tooling INVALID),
        # "toolfail" (analyzer subprocess nonzero -> tooling INVALID). The produced-save
        # careerSave block (leg B) uses the same career_* pools.
        self.seed_mode = seed_mode
        self.career_funds = career_funds
        self.career_science = career_science
        self.career_rep = career_rep
        self.seed_analyzer_count = 0
        self.launch_count = 0
        self.mission_spawn_count = 0
        # M-A7: the env dict run.py handed the launch, so a test can assert the
        # CONDITIONAL PARSEK_RENDER_MANIFEST arming rather than only the log line.
        self.last_launch_env = {}

    def _career_block_json(self, produced=False):
        # produced=True is the PRODUCED-save block (run_analyzer). Only it honors
        # produced_parsed; the SEED block (run_seed_analyzer, produced=False) always
        # parses so seed_mode alone scripts the seed lane.
        if produced and not self.produced_parsed:
            return {"parsed": False}
        return {"parsed": True,
                "hasFunds": True, "funds": self.career_funds,
                "hasScience": True, "sciencePool": self.career_science,
                "hasRep": True, "reputation": self.career_rep,
                "subjectScience": {}, "facilityLevelFrac": {},
                "activeContractGuids": [], "completedMilestoneIds": [], "vessels": []}

    def sleep(self, seconds):
        # Keep real time advancing (so budgets elapse) but spin fast.
        time.sleep(min(seconds, 0.05))

    # Slot-mode launch spacing would really wait between two fake launches.
    launch_spacing_seconds = 0.0
    # kRPC ports a test marks as already listening (the port-busy refusal).
    busy_ports = ()

    def ksp_running(self, instance_dir):
        return None  # no zombie in the fake environment

    # The fake environment never reads the real disk: None passes the floor.
    disk_free = None

    def disk_free_bytes(self, path):
        return self.disk_free

    def port_accepts(self, host, port):
        return port in self.busy_ports

    def unity_prefs_begin(self, umbrella_root, logger):
        self.prefs_calls = getattr(self, "prefs_calls", []) + ["begin"]
        return "fake"

    def unity_prefs_end(self, umbrella_root, logger):
        self.prefs_calls = getattr(self, "prefs_calls", []) + ["end"]
        return "fake"

    def keep_muted(self, proc, logger):
        self.muted_pids = getattr(self, "muted_pids", []) + [proc.pid]

    def resolve_exe(self, instance_dir):
        return sys.executable

    def launch(self, exe, args, env, cwd):
        import subprocess
        self.launch_count += 1
        self.last_launch_env = dict(env)
        self.last_launch_args = list(args)
        for rel, text in self.launch_files.items():
            path = os.path.join(cwd, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
        if self.render_manifest_text is not None:
            with open(os.path.join(cwd, run.RENDER_MANIFEST_FILENAME),
                      "w", encoding="utf-8") as fh:
                fh.write(self.render_manifest_text)
        if self.ghost_samples_text is not None:
            with open(os.path.join(cwd, hlib.GHOST_SAMPLES_FILENAME),
                      "a", encoding="utf-8") as fh:
                fh.write(self.ghost_samples_text)
        if self.ghost_lifecycle_log_text is not None:
            with open(os.path.join(cwd, "KSP.log"), "a", encoding="utf-8") as fh:
                fh.write(self.ghost_lifecycle_log_text)
        for rel, text in self.produced_save_files.items():
            with open(os.path.join(cwd, "saves", "fresh-career", rel), "w",
                      encoding="utf-8") as fh:
                fh.write(text)
        if self.part_parity_source is not None:
            env = dict(env)
            env["FAKE_KSP_PARTPARITY_SRC"] = self.part_parity_source
        return subprocess.Popen(
            [exe, FAKE_KSP, "--root", cwd, "--mode", self.mode],
            env=env, cwd=cwd,
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    # ---- M-B1 mission subprocess + venv I/O ------------------------------

    def read_venv_stamp(self, stamp_path):
        # venv_ok -> a stamp whose pins MATCH the requirements below (admit);
        # otherwise None (missing stamp -> venv_admission refuses tooling-venv).
        return {"pins": {"krpc": "0.5.4"}} if self.venv_ok else None

    def read_requirements_text(self, requirements_path):
        return "# committed pins\nkrpc==0.5.4\n"

    def spawn_mission(self, venv_python, mission_py, args, cwd, stdout_path):
        import subprocess
        self.mission_spawn_count += 1
        # Extract the --result path run.py chose and drive the fake mission with the
        # test-injected mode. The venv python / mission_py are ignored (no real venv).
        result_path = list(args)[list(args).index("--result") + 1]
        # Route-1 seam bridge: forward run.py's OWN channel path + reserved id so the
        # `midcommit` mode writes exactly where a real mission would, and the
        # mid-mission-write reader is exercised against the id run.py actually chose
        # (not one the test picked).
        argv = list(args)
        seam = []
        # --params is forwarded for the same reason the seam flags are: the R10
        # missionParams substitution happens INSIDE run.py, so the only honest way to
        # observe what it produced is to let the stub receive the real bytes run.py
        # chose (the `echoparams` mode writes them into its result JSON).
        for flag in ("--seam-commands", "--seam-commit-id", "--params"):
            if flag in argv:
                seam += [flag, argv[argv.index(flag) + 1]]
        out = open(stdout_path, "w", encoding="utf-8")
        try:
            return subprocess.Popen(
                [sys.executable, FAKE_MISSION, "--result", result_path,
                 "--mode", self.mission_mode] + seam,
                cwd=cwd, stdout=out, stderr=subprocess.STDOUT)
        finally:
            out.close()

    # ---- stubbed verifier subprocesses -----------------------------------

    def run_inject(self, instance_dir, save_name, timeout, preset="all-synthetic"):
        self.inject_call_count += 1
        if self.inject_noop:
            return run.ToolResult(0, False)  # exit 0, fixture never written
        rec = os.path.join(instance_dir, "saves", save_name, "Parsek", "Recordings")
        os.makedirs(rec, exist_ok=True)
        for i in range(8):
            open(os.path.join(rec, "rec%02d.prec" % i), "w").close()
        if preset == "rewind-b9":
            rp_dir = os.path.join(instance_dir, "saves", save_name, "Parsek", "RewindPoints")
            os.makedirs(rp_dir, exist_ok=True)
            open(os.path.join(rp_dir, "rp_b9_root.sfs"), "w").close()
        return run.ToolResult(0, False)

    def run_analyzer(self, save_dir, fresh_gate, timeout):
        self.analyzer_call_count += 1
        if self.analyzer_call_count <= self.analyzer_fail_calls:
            # Wedged analyzer: a per-subprocess timeout tooling fault, no report written.
            return run.ToolResult(-1, True)
        analysis = os.path.join(save_dir, "analysis")
        os.makedirs(analysis, exist_ok=True)
        leaf = os.path.basename(save_dir.rstrip("/\\"))
        red = 1 if self.analyzer_red else 0
        fails = 1 if self.analyzer_red else 0
        findings = ([{"ruleId": "INV2-NO-DOUBLE-COVER", "level": "FAIL",
                      "target": "rec00", "baselined": False}]
                    if self.analyzer_red else [])
        with open(os.path.join(analysis, "%s.analysis.txt" % leaf), "w", encoding="utf-8") as fh:
            fh.write("[Analyzer] save=%s findings=%d FAIL=%d STALE=0 RED=%d\n"
                     % (leaf, fails, fails, red))
        with open(os.path.join(analysis, "%s.analysis.json" % leaf), "w", encoding="utf-8") as fh:
            # Additive careerSave block (leg B) so an active ledger-oracle slot 8 has a
            # produced-save careerSave to read; inert for non-ledger scenarios.
            json.dump({"counts": {"failNonBaselined": fails, "staleNonBaselined": 0},
                       "findings": findings,
                       "careerSave": self._career_block_json(produced=True)}, fh)
        return run.ToolResult(0, False)

    def run_seed_analyzer(self, save_dir, out_dir, timeout):
        # M-B2 pre-launch seed baseline over the STAGED template. Writes the redirected
        # <leaf>.analysis.json that _capture_seed_baseline reads, scripted by seed_mode.
        self.seed_analyzer_count += 1
        if self.seed_mode == "toolfail":
            return run.ToolResult(1, False)
        os.makedirs(out_dir, exist_ok=True)
        leaf = os.path.basename(save_dir.rstrip("/\\"))
        if self.seed_mode == "unparsed":
            block = {"parsed": False}
        elif self.seed_mode == "sandbox":
            block = {"parsed": True, "hasFunds": False, "hasScience": False, "hasRep": False}
        else:  # "ok"
            block = self._career_block_json()
        with open(os.path.join(out_dir, "%s.analysis.json" % leaf), "w", encoding="utf-8") as fh:
            fh.write(json.dumps({"careerSave": block}))
        return run.ToolResult(0, False)

    def run_log_validate(self, log_path, killed, no_recording, timeout, background_end=False):
        # Record the profile the harness selected so the test can assert on it.
        self.last_log_validate = {"killed": killed, "no_recording": no_recording,
                                  "background_end": background_end}
        return run.ToolResult(0, False)

    def run_collect_logs(self, label, save_name, instance_dir, timeout, player_log=None):
        self.last_collect_player_log = player_log
        return run.ToolResult(0, False, stdout="../logs/2026-07-12_0000_%s\n" % label)


def _write_manifest(instance_dir, profile):
    parsek_gd = os.path.join(instance_dir, "GameData", "Parsek")
    os.makedirs(parsek_gd, exist_ok=True)
    manifest = {
        "schema": 1,
        "profile": profile,
        "kspVersion": "1.12.5",
        "components": {"parsek": {"kind": "dll"}},
        "settingsDeltasApplied": {},
        "devSourcedMods": {},
    }
    with open(os.path.join(parsek_gd, "provision-manifest.json"), "w", encoding="utf-8") as fh:
        fh.write(json.dumps(manifest))


def _make_spec(save_template, run_tests_budget, run_budget):
    return {
        "schema": 1,
        "id": "SMOKE-fake",
        "tier": "daily",
        "instanceProfile": "stock-minimal",
        "fixture": {"saveTemplate": save_template, "injectedRecordings": "none", "craft": []},
        "driver": {"kind": "seam", "steps": [
            {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
             "expect": "OK", "budget": 30},
            {"cmd": "SetSetting", "args": {"name": "autoRecordOnLaunch", "value": "false"},
             "expect": "OK"},
            {"cmd": "RunTests", "args": {"category": "RecordingInvariants"},
             "expect": "OK", "budget": run_tests_budget},
            {"cmd": "FlushAndQuit", "expect": "OK"},
        ]},
        "expectations": {
            "recordings": {"count": {"min": 0, "max": 0}},
            "logContracts": {"required": ["BATCH_COMPLETE v1 .* failed=0\\b"],
                             "forbidden": ["\\[Parsek\\]\\[ERROR\\]"]},
            "allowedAnomalies": [],
        },
        "runtime": {"budgetSeconds": run_budget},
        "retry": {"policy": "once"},
        "expectedFail": {"bugId": ""},
    }


def _make_ledger_spec(save_template, run_tests_budget=30, run_budget=600, manifest=None):
    """A B10-shape seam scenario that ACTIVATES the M-B2 ledger oracle (slot 8) via a
    real [expectations.ledger] block, so run.py's seed-baseline capture + slot-8
    dispatch are exercised end to end over the fake Runtime seam."""
    spec = _make_spec(save_template, run_tests_budget, run_budget)
    spec["id"] = "SMOKE-ledger"
    spec["expectations"]["ledger"] = {
        "seedFrom": "template", "tolerances": "default",
        "manifest": manifest or [],
    }
    return spec


# A minimal but PRODUCTION-SHAPED render manifest (M-A7). Authored here as a
# literal rather than imported from test_rendercompose so this file's smoke legs
# stay a statement about run.py's ROW WIRING and never about the parser's rule
# coverage - and so a rule-fixture edit next door cannot red the harness smoke
# suite. It deliberately carries NO CONSTANTS node: the RC-CONST findings that
# omission raises are exactly what a REPORT-only row must record and carry into
# results/<runId>.json without moving the verdict, which is the wiring claim.
_RENDER_MANIFEST_TEXT = """RENDER_MANIFEST
{
\tschemaVersion = 1
\texportUT = 1000
\texportReason = verb
\tscene = FLIGHT
\tsaveName = smoke
\tenvArmed = True
\tforceArmed = False
\tmapRenderTracingOn = False
\tOBSERVED
\t{
\t\tDWELL
\t\t{
\t\t\tpid = 100
\t\t\trecId = smoke-rec-a
\t\t\tcommittedIndex = 0
\t\t\tchainSignature = sig-a
\t\t\tsegmentIndex = 0
\t\t\tphaseKind = ascent
\t\t\ttreatment = TracedPath
\t\t\tvisible = True
\t\t\tcoverage = InSegment
\t\t\tframeBody = Kerbin
\t\t\topenUT = 1000
\t\t\tcloseUT = 1010
\t\t\tframes = 100
\t\t\twarp1x = 100
\t\t\tminHeadUT = 1000
\t\t\tmaxHeadUT = 1010
\t\t\tmaxUtStep = 0.2
\t\t}
\t\tOWNERSHIP_CHANGE
\t\t{
\t\t\trecId = smoke-rec-a
\t\t\tut = 1000
\t\t\tevent = appear
\t\t}
\t\tOWNERSHIP_CHANGE
\t\t{
\t\t\trecId = smoke-rec-a
\t\t\tut = 1010
\t\t\tevent = disappear
\t\t}
\t}
}
"""


def _make_render_compose_spec(save_template, block=None, run_tests_budget=30,
                              run_budget=600):
    """A seam scenario declaring [expectations.renderComposition] - the surface
    that arms PARSEK_RENDER_MANIFEST at launch and activates row 7c. ``block``
    defaults to the bare reading-run declaration (declared, unarmed)."""
    spec = _make_spec(save_template, run_tests_budget, run_budget)
    spec["id"] = "SMOKE-rendercompose"
    spec["expectations"][rendercompose.RENDER_COMPOSITION_BLOCK] = (
        {} if block is None else copy.deepcopy(block))
    return spec


def _make_autopilot_spec(save_template, mission_budget=30, run_budget=600):
    """A flown (kind=autopilot) scenario: LoadGame -> pin auto-record -> mission
    handoff -> CommitTree -> FlushAndQuit, expecting exactly one recording + the
    REC log lines a flown scenario produces (design B1 spec shape)."""
    return {
        "schema": 1,
        "id": "SMOKE-autopilot",
        "tier": "daily",
        "instanceProfile": "stock-minimal",
        "fixture": {"saveTemplate": save_template, "injectedRecordings": "none", "craft": []},
        "driver": {
            "kind": "autopilot",
            "mission": "fake_mission",
            "missionParams": {"throttle": 1.0,
                              "apoapsisWindowMeters": {"min": 6000, "max": 30000}},
            "steps": [
                {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
                 "expect": "OK", "budget": 30},
                {"cmd": "SetSetting", "args": {"name": "autoRecordOnLaunch", "value": "true"},
                 "expect": "OK"},
                {"phase": "mission", "expect": "MISSION-OK", "budget": mission_budget},
                {"cmd": "CommitTree", "expect": "OK"},
                {"cmd": "FlushAndQuit", "expect": "OK"},
            ],
        },
        "expectations": {
            "recordings": {"count": {"min": 1, "max": 1}},
            "logContracts": {"required": ["Recording started", "Recording stopped"],
                             "forbidden": ["\\[Parsek\\]\\[ERROR\\]"]},
            "allowedAnomalies": [],
        },
        "runtime": {"budgetSeconds": run_budget},
        "retry": {"policy": "once"},
        "expectedFail": {"bugId": ""},
    }


class FakeKspSmokeTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-smoke-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        # Fixture template (absolute path -> os.path.join in stage keeps it whole).
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        # Redirect the durable result store into the temp dir.
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        # S6: a per-invocation harness log file alongside stdout.
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "smoke_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, mode, run_tests_budget=30, run_budget=600):
        spec = _make_spec(self.template, run_tests_budget, run_budget)
        rt = FakeRuntime(mode)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_a_press_for_the_ship_watched_already_drives_to_pass_where_the_step_says_so(self):
        """The stub refuses the press as the seam does. The key has to reach both the drive and the
        evaluation after it, or the lane flies to its end and still reads INVALID."""
        for told, verdict in ((True, hlib.VERDICT_PASS), (False, hlib.VERDICT_INVALID)):
            spec = _make_spec(self.template, 30, 600)
            press = {"cmd": "FarWatch", "args": {"op": "start", "rec": "a", "via": "recordings"}, "expect": "OK"}
            if told:
                press[hlib.OK_WHEN_WATCHED_KEY] = True
            spec["driver"]["steps"].insert(1, press)
            result = run.run_attempt(spec, self.instance, self.tmp, FakeRuntime("pass"), attempt=1,
                                     prior_boot_crashed=False, logger=self.logger)
            row = next(r for r in result["driver"]["steps"] if r.get("cmd") == "FarWatch")
            self.assertEqual(("REJECTED", told), (row["verdict"], row["met"]))
            self.assertEqual((verdict, told), (result["verdict"], result["driver"]["allExpectedMet"]), result.get("subkind"))

    def test_happy_path_drives_to_pass(self):
        """PASS: the stub responds OK to every step + emits a clean batch; run.py's
        tail/dedupe/verify wiring must terminate PASS. Fails if a well-formed run
        is misclassified or a verifier reds a clean save."""
        result, rt = self._run("pass")

        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"], result.get("subkind")))
        self.assertTrue(result["driver"]["allExpectedMet"])
        self.assertEqual(1, len(rt.muted_pids))  # the started KSP was handed to the mute
        self.assertEqual(4, len(result["driver"]["steps"]))
        self.assertTrue(all(s["met"] for s in result["driver"]["steps"]))
        # Every run-verifier PASS/SKIPPED; the batch was found with failed=0.
        v = result["verifiers"]
        self.assertEqual("PASS", v["driverValidity"]["status"])
        self.assertEqual("PASS", v["batchComplete"]["status"])
        self.assertEqual(0, v["batchComplete"]["failed"])
        self.assertEqual("PASS", v["analyzer"]["status"])
        self.assertEqual(0, v["analyzer"]["red"])
        self.assertEqual("PASS", v["logValidate"]["status"])
        self.assertEqual("PASS", v["expectations"]["status"])
        self.assertEqual(0, result["kspExit"]["code"])
        self.assertFalse(result["kspExit"]["killed"])
        # A PASS does not snapshot heavy diagnostics.
        self.assertFalse(result["collectLogs"]["ran"])
        # The durable result landed.
        result_path = os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"])
        self.assertTrue(os.path.isfile(result_path))
        # ... and it carries the MEASURED recordings count, not just the verdict.
        # This is the ONLY place a green run's count survives: a PASS runs no
        # collect-logs and the produced save is transient, so without this the
        # number needed to pin a provisional count window is gone forever.
        with open(result_path, "r", encoding="utf-8") as fh:
            persisted = json.load(fh)
        self.assertEqual({"recordings": {"count": 0}},
                         persisted["verifiers"]["expectations"]["observed"],
                         "the measured count must round-trip into results/<runId>.json")
        # S6: the per-invocation harness log file exists and carries the verdict line.
        self.assertTrue(os.path.isfile(self.logger.log_path))
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            log_body = fh.read()
        self.assertIn("verdict=%s" % hlib.VERDICT_PASS, log_body,
                      "the harness log file must carry the Classify verdict line")

    def test_report_only_rows_land_on_a_clean_pass(self):
        """The two REPORT-ONLY channels must be MEASURED on a green run, not only on
        a red one - that is the whole point of a non-gating row.

        `anomalySweep.hitCounts` and the `unityExceptions` row are the calibration
        data an operator needs before arming either ceiling, and a PASS runs no
        collect-logs, so if the numbers are not in results/<runId>.json on a green run
        they do not exist anywhere. This cell also pins that neither row moves a clean
        verdict."""
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        v = result["verifiers"]

        sweep = v["anomalySweep"]
        self.assertEqual("PASS", sweep["status"])
        self.assertEqual({}, sweep["hitCounts"], "a clean log raises no gated anomaly")

        ue = v["unityExceptions"]
        self.assertEqual(hlib.UNITY_EXCEPTIONS_STATUS_REPORT, ue["status"],
                         "the scan must be REPORT-ONLY with no [expectations."
                         "unityExceptions] block declared")
        self.assertFalse(ue["gating"])
        self.assertEqual(0, ue["total"])
        self.assertIsNone(ue["maxTotal"])
        # The Parsek-frame split rides every result (todo UNITY-PARSEK-FRAME-CALLER-SHAPE).
        self.assertEqual((0, 0, 0, {}, None),
                         (ue["parsekFrames"], ue["parsekThrowSite"], ue["parsekCaller"],
                          ue["parsekThrowSiteSites"], ue["maxParsekThrowSite"]))
        # Every pattern reports a number, so "we looked and saw none" is on the record.
        self.assertEqual(sorted(n for n, _ in hlib.UNITY_EXCEPTION_PATTERNS),
                         sorted(ue["counts"]))
        # ... and both rows round-trip into the durable result.
        with open(os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            persisted = json.load(fh)
        self.assertEqual(0, persisted["verifiers"]["unityExceptions"]["total"])
        self.assertIn("hitCounts", persisted["verifiers"]["anomalySweep"])

    def test_save_parse_row_reports_on_a_clean_pass(self):
        """M-C2/R9: the saveParse verifier row must land REPORT-ONLY on a green
        run with no M-C2 block declared, carrying the measured structural
        facets, and must not move the verdict. The staged smoke fixture is a
        minimal `GAME { }` save (no ParsekScenario node), so every count is a
        genuine zero - parsed=True, scenario absent."""
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        sp = result["verifiers"]["saveParse"]
        self.assertEqual("REPORT", sp["status"])
        self.assertFalse(sp["gating"])
        self.assertEqual([], sp["blocks"])
        self.assertEqual([], sp["armedBlocks"])
        self.assertEqual([], sp["mismatches"])
        self.assertTrue(sp["parsed"])
        # The smoke template is `GAME { }` - Parsek absent. With no block
        # declared that is a REPORT row, and the state is READABLE on the row.
        self.assertIs(False, sp["scenarioFound"])
        self.assertEqual({"supersedeRows": 0, "tombstones": 0, "rewindPoints": 0,
                          "rewindRetirements": 0},
                         sp["observed"]["rewind"])
        self.assertEqual(0, sp["observed"]["recordings"]["structure"]["trees"])
        # ... and the row round-trips into the durable result (a PASS runs no
        # collect-logs, so results/<runId>.json is the only place the measured
        # facets survive - the promotion path reads them there).
        with open(os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            persisted = json.load(fh)
        self.assertEqual(sp, persisted["verifiers"]["saveParse"])

    def _run_with_b9_template(self, extra_expectations):
        """Drive a full fake-KSP run over a Parsek-BEARING staged save (the
        production-shaped merged-B9 text from test_saveparse), with the given
        M-C2 expectation blocks merged into the spec."""
        import test_saveparse as ts
        template = os.path.join(self.tmp, "b9-template")
        os.makedirs(template, exist_ok=True)
        with open(os.path.join(template, "persistent.sfs"), "w", encoding="utf-8") as fh:
            fh.write(ts.B9_MERGED_SFS)
        spec = _make_spec(template, 30, 600)
        spec["expectations"].update(copy.deepcopy(extra_expectations))
        rt = FakeRuntime("pass")
        return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def test_declared_rewind_block_reports_mismatches_without_gating(self):
        """The S4.1 shape end-to-end (adversarial-review finding 6): a DECLARED
        [expectations.rewind] whose windows mismatch the produced save must
        land status=REPORT with the mismatches recorded and the verdict
        untouched - the exact verdict-neutrality contract this verifier
        shipped around."""
        result = self._run_with_b9_template(
            {"rewind": {"supersedeRows": {"max": 0}, "tombstones": {"max": 0}}})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "a report-only mismatch must not move the verdict")
        sp = result["verifiers"]["saveParse"]
        self.assertEqual("REPORT", sp["status"])
        self.assertEqual(["rewind"], sp["blocks"])
        self.assertEqual([], sp["armedBlocks"])
        self.assertEqual(2, len(sp["mismatches"]))
        self.assertIs(True, sp["scenarioFound"])
        self.assertEqual(1, sp["observed"]["rewind"]["supersedeRows"])

    def test_armed_block_mismatch_reds_save_structure(self):
        """gating = true + a mismatching window -> PARSEK-FAIL(save-structure),
        across the real run.py -> hlib boundary (the flag name is exercised
        end-to-end, not injected)."""
        result = self._run_with_b9_template(
            {"rewind": {"gating": True, "supersedeRows": {"max": 0}}})
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("save-structure", result["subkind"])
        sp = result["verifiers"]["saveParse"]
        self.assertEqual("FAIL", sp["status"])
        self.assertEqual(["rewind"], sp["armedBlocks"])

    def test_armed_block_match_stays_pass(self):
        result = self._run_with_b9_template(
            {"rewind": {"gating": True, "supersedeRows": 1,
                        "tombstones": {"min": 1, "max": 1}}})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual("PASS", result["verifiers"]["saveParse"]["status"])

    # ---- M-A7 renderCompose (row 7c) ------------------------------------

    def _drop_render_manifest(self, text=None):
        """Place a parsek-render-manifest.txt in the fake KSP root RIGHT NOW.

        Used only to simulate a STALE artifact left behind by a previous run -
        the instance is reused, so this is what run B finds when it stages. A
        manifest this attempt is supposed to have PRODUCED goes through
        ``FakeRuntime.render_manifest_text`` instead, which drops it at launch,
        after staging."""
        path = os.path.join(self.instance, run.RENDER_MANIFEST_FILENAME)
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(_RENDER_MANIFEST_TEXT if text is None else text)
        return path

    def _run_render_compose(self, block=None, drop_manifest=True, manifest_text=None):
        spec = _make_render_compose_spec(self.template, block)
        produced = None
        if drop_manifest:
            produced = _RENDER_MANIFEST_TEXT if manifest_text is None else manifest_text
        rt = FakeRuntime("pass", render_manifest_text=produced)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_render_compose_row_reports_on_a_clean_pass_with_no_block(self):
        """The default state of every committed spec today: no block declared, so
        the recorder is never armed, no manifest exists, and the row lands
        REPORT-ONLY with the absence NAMED in parseError rather than silently read
        as zero records. It must not move the verdict."""
        result, rt = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        rc = result["verifiers"]["renderCompose"]
        self.assertEqual("REPORT", rc["status"])
        self.assertFalse(rc["gating"])
        self.assertEqual([], rc["blocks"])
        self.assertEqual([], rc["armedBlocks"])
        # No block declared => an absent manifest is NOT a mismatch (the saveparse
        # degrade rule: the fault stays visible in parsed/parseError instead).
        self.assertEqual([], rc["mismatches"])
        self.assertIsNone(rc["parsed"])
        self.assertIn("missing parsek-render-manifest.txt", rc["parseError"])
        self.assertEqual({}, rc["observed"])
        self.assertEqual([], rc["findings"])
        self.assertEqual({}, rc["unevaluable"])
        # ... and the env var is NOT set: arming is by DECLARATION.
        self.assertNotIn("PARSEK_RENDER_MANIFEST", rt.last_launch_env)

    def test_declared_block_arms_the_env_var_and_reports_the_facets(self):
        """Leg (a): a DECLARED block arms PARSEK_RENDER_MANIFEST=1 at launch, and
        a produced manifest lands as a REPORT row carrying the measured facets +
        the structured findings, with the verdict untouched. This is the reading
        run the arming workflow mandates, end to end."""
        result, rt = self._run_render_compose()
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual("1", rt.last_launch_env.get("PARSEK_RENDER_MANIFEST"),
                         "a declared block must arm the recorder at launch")
        rc = result["verifiers"]["renderCompose"]
        self.assertEqual("REPORT", rc["status"])
        self.assertFalse(rc["gating"])
        self.assertEqual(["renderComposition"], rc["blocks"])
        self.assertEqual([], rc["armedBlocks"])
        self.assertIs(True, rc["parsed"])
        self.assertEqual("", rc["parseError"])
        facets = rc["observed"]["renderComposition"]
        self.assertEqual(1, facets["dwells"])
        self.assertEqual(1, facets["schemaVersion"])
        self.assertEqual("verb", facets["exportReason"])
        self.assertEqual(100, facets["warpBuckets"]["warp1x"])
        self.assertEqual({"TracedPath": 1}, facets["treatments"])
        # The structured M-A1-model findings ride the row, every one citing a
        # contract (the discipline the rule module enforces at construction).
        self.assertTrue(rc["findings"], "the fixture omits CONSTANTS; RC-CONST must raise")
        self.assertTrue(all(f["citedContract"] for f in rc["findings"]))
        self.assertIn("RC-CONST", {f["ruleId"] for f in rc["findings"]})
        # FAIL-level findings become mismatches - RECORDED, not gating.
        self.assertTrue(rc["mismatches"])
        # ... and the whole row round-trips into results/<runId>.json, which is the
        # ONLY durable home of a green run's composition numbers.
        with open(os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            persisted = json.load(fh)
        self.assertEqual(rc, persisted["verifiers"]["renderCompose"])

    def test_the_row_records_which_block_it_evaluated(self):
        """The run JSON must say WHAT was asserted, not only that something was.

        Provenance: run `2026-08-25_1811` armed a negative control by substring-
        replacing the V24W spec's `warpBuckets` line; the spec quotes that literal
        in two rationale COMMENTS ahead of the real key, the replace hit a
        comment, and the flight evaluated the UNINVERTED block. The PASS was
        correct - but the run's own artifacts recorded only the block's NAME, so
        "the control was refuted" and "the control never loaded" looked
        identical on disk, and settling it took an offline replay across every
        committed version of the rule module. A control whose result cannot say
        what it asserted is not a control."""
        block = {"gating": True, "warpBuckets": ["warpHigh"], "dwells": {"min": 1}}
        result, _rt = self._run_render_compose(block=block)
        rc = result["verifiers"]["renderCompose"]
        self.assertEqual(block, rc["declared"])
        self.assertEqual(["renderComposition"], rc["armedBlocks"])
        # It rides into results/<runId>.json - the durable home - and is
        # JSON-round-trip stable (no tuples, no NaN).
        with open(os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            persisted = json.load(fh)
        self.assertEqual(block, persisted["verifiers"]["renderCompose"]["declared"])
        # A spec declaring nothing records None, never {}: absent is not "declared
        # nothing", the same rule the facets follow.
        plain, _rt = self._run("pass")
        self.assertIsNone(plain["verifiers"]["renderCompose"]["declared"])

    def test_declared_block_with_no_manifest_is_a_defined_mismatch_not_a_pass(self):
        """Leg (b): the absent-artifact-is-a-defined-mismatch rule. A spec that
        DECLARED the block booted with the recorder armed, so no manifest means the
        recorder never armed, never flushed, or the export never ran - never a
        silent pass. Still REPORT (unarmed), so the verdict is untouched."""
        result, rt = self._run_render_compose(drop_manifest=False)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "a report-only mismatch must not move the verdict")
        self.assertEqual("1", rt.last_launch_env.get("PARSEK_RENDER_MANIFEST"))
        rc = result["verifiers"]["renderCompose"]
        self.assertEqual("REPORT", rc["status"])
        self.assertEqual(["renderComposition"], rc["blocks"])
        self.assertEqual(1, len(rc["mismatches"]))
        self.assertIn("manifest absent", rc["mismatches"][0])
        self.assertIsNone(rc["parsed"])
        self.assertEqual({}, rc["observed"])

    def test_a_stale_manifest_from_a_previous_run_is_rotated_at_stage(self):
        """The instance is REUSED across runs, so run A's manifest is sitting in
        the KSP root when run B stages. Staging rotates it exactly as it rotates
        parsek-test-results.txt: without that, a run B that produced NO manifest
        reads run A's file and reports a composition belonging to a different
        flight - the absent-manifest mismatch silently replaced by a green
        reading of stale evidence."""
        stale = self._drop_render_manifest()
        self.assertTrue(os.path.isfile(stale))
        # Run B declares the block (so the recorder arms) but produces nothing.
        result, rt = self._run_render_compose(drop_manifest=False)
        self.assertEqual("1", rt.last_launch_env.get("PARSEK_RENDER_MANIFEST"))
        rc = result["verifiers"]["renderCompose"]
        self.assertIsNone(rc["parsed"], "run A's manifest was still readable")
        self.assertEqual(1, len(rc["mismatches"]))
        self.assertIn("manifest absent", rc["mismatches"][0])
        self.assertEqual({}, rc["observed"])
        self.assertFalse(os.path.isfile(stale))

    def test_torn_manifest_is_a_defined_mismatch_never_zero_records(self):
        """The other structural fault: a zero-byte manifest is trivially
        brace-balanced and WOULD read as a clean all-zero composition. It must fail
        loud with parsed=False instead."""
        result, _ = self._run_render_compose(manifest_text="")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        rc = result["verifiers"]["renderCompose"]
        self.assertIs(False, rc["parsed"])
        self.assertIn("RENDER_MANIFEST", rc["parseError"])
        self.assertEqual(1, len(rc["mismatches"]))
        self.assertIn("unreadable", rc["mismatches"][0])
        self.assertEqual({}, rc["observed"], "an unparsed manifest measures NOTHING")

    def test_armed_block_mismatch_reds_render_composition(self):
        """gating = true + an unsatisfiable floor -> PARSEK-FAIL(render-composition)
        across the real run.py -> hlib boundary (the flag name is exercised end to
        end, not injected). No committed spec does this; the shape must work before
        the first lane is promoted."""
        result, _ = self._run_render_compose(
            {"gating": True, "dwells": {"min": 5}})
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("render-composition", result["subkind"])
        rc = result["verifiers"]["renderCompose"]
        self.assertEqual("FAIL", rc["status"])
        self.assertTrue(rc["gating"])
        self.assertEqual(["renderComposition"], rc["armedBlocks"])
        self.assertTrue(any("dwells" in m for m in rc["mismatches"]))

    # ---- ghostLifecycle (row 7d) ----------------------------------------

    #: Production-shaped GhostRenderTrace mesh-lifecycle lines, appended to the
    #: fake KSP.log at launch. One balanced recording plus one that spawns and
    #: never destroys, so a single corpus exercises both the count facet and the
    #: balance ledger. The vessel name and the destroy reason both carry SPACES -
    #: the property a whitespace-split parser would silently truncate.
    GHOST_LIFECYCLE_LOG = "".join(
        "[LOG] [Parsek][INFO][GhostRenderTrace] phase=%s rec=%s recId=%s "
        "ghostIndex=%d frame=%d currentUT=100.000 playbackUT=50.000 "
        "vessel=%s reason=%s\n" % row
        for row in (
            ("MeshSpawned", "smoke001", "smoke001aaaa", 0, 10,
             "Kerbal X Mk2", "ghost-created"),
            ("MeshSpawned", "smoke002", "smoke002bbbb", 1, 11,
             "Munar Lander", "ghost-created"),
            ("MeshDestroyed", "smoke001", "smoke001aaaa", 0, 90,
             "Kerbal X Mk2", "playback completed"),
        ))

    def _run_ghost_lifecycle(self, block=None, drop_lines=True):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-ghostlifecycle"
        if block is not None:
            spec["expectations"][ghostlife.GHOST_LIFECYCLE_BLOCK] = copy.deepcopy(block)
        rt = FakeRuntime("pass", ghost_lifecycle_log_text=(
            self.GHOST_LIFECYCLE_LOG if drop_lines else None))
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_ghost_lifecycle_row_reports_facets_with_no_block(self):
        """The default state of every committed spec today: no block declared, so
        the row lands REPORT-ONLY carrying the measured facets and moving no
        verdict. The facets are recorded UNCONDITIONALLY - that is how a lane
        earns its first honest window off a green report-only run."""
        result, _ = self._run_ghost_lifecycle()
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        gl = result["verifiers"]["ghostLifecycle"]
        self.assertEqual("REPORT", gl["status"])
        self.assertFalse(gl["gating"])
        self.assertEqual([], gl["blocks"])
        self.assertEqual([], gl["armedBlocks"])
        self.assertEqual([], gl["mismatches"])
        self.assertIsNone(gl["declared"])
        facets = gl["observed"][ghostlife.GHOST_LIFECYCLE_BLOCK]
        self.assertEqual(2, facets["spawned"])
        self.assertEqual(1, facets["destroyLines"])
        self.assertEqual({"playback completed": 1}, facets["destroyedReasons"])
        # The spaces survived the whole pipeline - log write, harness read, parse.
        self.assertEqual(["Kerbal X Mk2", "Munar Lander"], facets["vessels"])
        self.assertEqual([{"recId": "smoke002bbbb", "rec": "smoke002",
                           "vessel": "Munar Lander"}], facets["unbalanced"])

    def test_declared_block_reports_mismatches_without_moving_the_verdict(self):
        """The reading run the arming workflow mandates: mismatches RECORDED,
        verdict untouched. `requireBalanced` defaults ON, so the leaked recording
        is reported even though the block declares nothing but a window."""
        result, _ = self._run_ghost_lifecycle({"spawned": {"min": 1, "max": 8}})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        gl = result["verifiers"]["ghostLifecycle"]
        self.assertEqual("REPORT", gl["status"])
        self.assertEqual(["ghostLifecycle"], gl["blocks"])
        self.assertEqual([], gl["armedBlocks"])
        self.assertEqual({"spawned": {"min": 1, "max": 8}}, gl["declared"])
        self.assertTrue(any("requireBalanced" in m for m in gl["mismatches"]),
                        gl["mismatches"])

    def test_an_armed_block_moves_the_verdict(self):
        """The whole point of arming, and the only path that can red a run:
        PARSEK-FAIL(ghost-lifecycle). Unreachable for every committed spec today
        (none arms the block) and pinned so it works the day the first lane is
        promoted."""
        result, _ = self._run_ghost_lifecycle(
            {"gating": True, "spawned": {"min": 1, "max": 8}})
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("ghost-lifecycle", result["subkind"])
        gl = result["verifiers"]["ghostLifecycle"]
        self.assertEqual("FAIL", gl["status"])
        self.assertTrue(gl["gating"])
        self.assertEqual(["ghostLifecycle"], gl["armedBlocks"])

    def test_an_armed_block_passes_on_a_healthy_run(self):
        result, _ = self._run_ghost_lifecycle(
            {"gating": True, "spawned": {"min": 1, "max": 8},
             "requireBalanced": False})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        gl = result["verifiers"]["ghostLifecycle"]
        self.assertEqual("PASS", gl["status"])
        self.assertEqual([], gl["mismatches"])

    def test_the_vacuity_floor_reds_a_run_that_rendered_nothing(self):
        """THE ROW'S REASON TO EXIST: a declared block over a log with no
        MeshSpawned lines - the tracer never armed, or the playback never spawned
        a mesh - must MISMATCH, not pass vacuously. The window here is one the
        zero measurement would otherwise SATISFY, so only the floor can red it."""
        result, _ = self._run_ghost_lifecycle(
            {"gating": True, "spawned": {"min": 0, "max": 4}}, drop_lines=False)
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("ghost-lifecycle", result["subkind"])
        gl = result["verifiers"]["ghostLifecycle"]
        self.assertTrue(any("no MeshSpawned lines" in m for m in gl["mismatches"]),
                        gl["mismatches"])

    # ---- flightCensus (row 7d2) -----------------------------------------

    def _run_flight_census(self, block, state):
        head = "[LOG] [Parsek][INFO][GhostCensus] "
        text = (head + "name idx=0 rec=smoke001 recId=smoke001aaaa debris=F vessel=Kerbal X Mk2\n"
                + head + "ut=100.0 warp=1 why=change expected=1 drawn=%d hidden=0 skipped=0 "
                "pending=0 missing=%d extra=0 rows=0:smoke001:%s\n"
                % (state == "drawn", state == "missing",
                   "drawn:3/3/3" if state == "drawn" else "missing:-"))
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-flightcensus"
        spec["expectations"]["flightCensus"] = block
        return run.run_attempt(
            spec, self.instance, self.tmp, FakeRuntime("pass", ghost_lifecycle_log_text=text),
            attempt=1, prior_boot_crashed=False, logger=self.logger)

    def test_flight_census_reports_and_gates(self):
        for block, state, verdict, status in (
                # The fake KSP.log grows over the three runs, so the healthy one is first.
                ({"gating": True, "partsWhole": True}, "drawn", hlib.VERDICT_PASS, "PASS"),
                ({}, "missing", hlib.VERDICT_PASS, "REPORT"),
                ({"gating": True}, "missing", hlib.VERDICT_PARSEK_FAIL, "FAIL")):
            result = self._run_flight_census(block, state)
            row = result["verifiers"]["flightCensus"]
            self.assertEqual((verdict, status), (result["verdict"], row["status"]), row)
            self.assertEqual(state == "missing", bool(row["mismatches"]))
            self.assertEqual(["Kerbal X Mk2"],
                             list(row["observed"]["flightCensus"]["vessels"]))

    def test_no_block_over_an_empty_log_is_silent(self):
        result, _ = self._run_ghost_lifecycle(drop_lines=False)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        gl = result["verifiers"]["ghostLifecycle"]
        self.assertEqual("REPORT", gl["status"])
        self.assertEqual([], gl["mismatches"])
        self.assertEqual(0, gl["observed"][ghostlife.GHOST_LIFECYCLE_BLOCK]["spawned"])

    # ---- careerCompare (row 7f) ------------------------------------------

    CAREER_REF = "".join(line + chr(10) for line in (
        "GAME", "{", "SCENARIO", "{", "name = Funding", "funds = 1000", "}",
        "SCENARIO", "{", "name = ProgressTracking", "Progress", "{",
        "Kerbin", "{", "reached = 10", "}", "}", "}", "}"))

    def _run_career_compare(self, block, files):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-careercompare"
        if block is not None:
            spec["expectations"]["careerCompare"] = copy.deepcopy(block)
        rt = FakeRuntime("pass", produced_save_files=files)
        return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def test_career_compare_no_block_is_skipped(self):
        result = self._run_career_compare(None, {})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        cc = result["verifiers"]["careerCompare"]
        self.assertEqual(("SKIPPED", "no-block-declared"), (cc["status"], cc["reason"]))

    def test_career_compare_armed_clean_pair_passes(self):
        block = {"gating": True, "pairs": [{"reference": "ref", "candidate": "cand"}],
                 "minCompared": {"milestones": 1}}
        result = self._run_career_compare(
            block, {"ref.sfs": self.CAREER_REF, "cand.sfs": self.CAREER_REF})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        cc = result["verifiers"]["careerCompare"]
        self.assertEqual("PASS", cc["status"])
        self.assertEqual(1, cc["comparedMin"]["milestones"])
        self.assertEqual("COMPARED", cc["pairs"][0]["status"])

    def test_career_compare_armed_lost_body_node_reds(self):
        block = {"gating": True, "pairs": [{"reference": "ref", "candidate": "cand"}]}
        cand = self.CAREER_REF.replace("Kerbin", "Mun")
        result = self._run_career_compare(
            block, {"ref.sfs": self.CAREER_REF, "cand.sfs": cand})
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("career-compare", result["subkind"])
        cc = result["verifiers"]["careerCompare"]
        self.assertTrue(any("milestones Kerbin: ref=present cand=missing" in m
                            for m in cc["mismatches"]), cc["mismatches"])

    def test_career_compare_missing_file_reds_armed_and_reports_unarmed(self):
        block = {"gating": True, "pairs": [{"reference": "ref", "candidate": "cand"}]}
        result = self._run_career_compare(block, {"ref.sfs": self.CAREER_REF})
        self.assertEqual("career-compare", result["subkind"])
        self.assertTrue(any("missing save file cand.sfs" in m
                            for m in result["verifiers"]["careerCompare"]["mismatches"]))
        block["gating"] = False
        result = self._run_career_compare(block, {"ref.sfs": self.CAREER_REF})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual("REPORT", result["verifiers"]["careerCompare"]["status"])

    # ---- soak (row 7g) -----------------------------------------------------

    def _run_soak(self, block, probes=10, growth=0):
        from unittest import mock
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-soak"
        steps = spec["driver"]["steps"]
        for n in range(1, probes + 1):
            steps.insert(len(steps) - 1, {"cmd": "MemoryProbe",
                                          "args": {"label": "soak-c%d" % n}, "expect": "OK"})
        if block is not None:
            spec["expectations"]["soak"] = copy.deepcopy(block)
        with mock.patch.dict(os.environ, {"PARSEK_FAKE_MEMPROBE_GROWTH": str(growth)}):
            rt = FakeRuntime("pass")
            return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                   prior_boot_crashed=False, logger=self.logger)

    # ---- FrameProbe (the map icons cost check) ------------------------------

    def test_frame_probe_lines_meet_label_and_frames_contracts(self):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-frameprobe"
        steps = spec["driver"]["steps"]
        for label in ("all-on", "all-off"):
            steps.insert(len(steps) - 1, {"cmd": "FrameProbe",
                                          "args": {"label": label, "frames": "600"},
                                          "expect": "OK"})
        spec["expectations"]["logContracts"]["required"] += [
            "\\[Parsek\\]\\[INFO\\]\\[TestCommands\\] frameprobe label=all-on frames=600 ",
            "\\[Parsek\\]\\[INFO\\]\\[TestCommands\\] frameprobe label=all-off frames=600 ",
        ]
        result = run.run_attempt(spec, self.instance, self.tmp, FakeRuntime("pass"), attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("reason"))

    SOAK_BLOCK = {"gating": True, "probes": "soak-c", "warmup": 2, "minProbes": 8,
                  "counts": ["recordings", "vessels"],
                  "growth": {"gcBytes": 8000000, "saveBytesNet": 65536}}

    def test_soak_no_block_is_skipped(self):
        result = self._run_soak(None, probes=1)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        sk = result["verifiers"]["soak"]
        self.assertEqual(("SKIPPED", "no-block-declared"), (sk["status"], sk["reason"]))

    def test_soak_armed_flat_series_passes(self):
        result = self._run_soak(self.SOAK_BLOCK)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("reason"))
        sk = result["verifiers"]["soak"]
        self.assertEqual("PASS", sk["status"], sk["problems"])
        self.assertEqual(list(range(1, 11)), [p["cycle"] for p in sk["probes"]])
        self.assertEqual(list(range(3, 11)), sk["judged"])
        self.assertEqual(0.0, sk["metrics"]["gcBytes"]["slope"])

    def test_soak_armed_memory_leak_reds_soak_growth(self):
        result = self._run_soak(self.SOAK_BLOCK, growth=20000000)
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("soak-growth", result["subkind"])
        sk = result["verifiers"]["soak"]
        self.assertTrue(any(p.startswith("growth gcBytes:") for p in sk["problems"]),
                        sk["problems"])

    def test_soak_unarmed_leak_reports_and_passes(self):
        block = dict(self.SOAK_BLOCK, gating=False)
        result = self._run_soak(block, growth=20000000)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual("REPORT", result["verifiers"]["soak"]["status"])

    # catches: FW-16 (2026-11-28_2038), `recordingEndsInBackground` not reaching the
    # validator (REC-003 reds a correct background end), or a spec without it losing REC-003.
    def test_a_background_recording_end_suppresses_only_the_stop_rule(self):
        for declared in (True, False):
            with self.subTest(declared=declared):
                spec = _make_spec(self.template, 30, 600)
                spec["driver"]["steps"].insert(
                    2, {"cmd": "StartRecording", "expect": "OK"})
                if declared:
                    spec["expectations"][hlib.RECORDING_ENDS_IN_BACKGROUND_KEY] = True
                rt = FakeRuntime("pass")
                result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                         prior_boot_crashed=False, logger=self.logger)
                lv = result["verifiers"]["logValidate"]
                self.assertEqual("PASS", lv["status"], result.get("subkind"))
                self.assertFalse(rt.last_log_validate["no_recording"])
                self.assertEqual(declared, rt.last_log_validate["background_end"])
                self.assertEqual(declared, lv["recStopSuppressed"])
                self.assertFalse(lv["recRulesSuppressed"])

    def test_the_stacks_are_taken_before_a_budget_kill_and_only_then(self):
        """Runtime.capture_hang runs while the game still lives, once, with the reason of the
        kill, and the record names the folder; a run that ends by itself never asks."""
        class Watching(FakeRuntime):
            def __init__(self, mode):
                super().__init__(mode)
                self.captured, self.live, self.proc = [], None, None

            def launch(self, *args, **kwargs):
                self.proc = super().launch(*args, **kwargs)
                return self.proc

            def capture_hang(self, pid, instance_dir, umbrella_root, label, reason, logger):
                self.live = self.proc.poll() is None and self.proc.pid == pid
                self.captured.append((instance_dir, label, reason))
                return "EVIDENCE"

        for mode, step_budget, run_budget, reason in (("hang", 1, 2, "run"), ("pass", 30, 600, None)):
            spec = _make_spec(self.template, step_budget, run_budget)
            rt = Watching(mode)
            result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                     prior_boot_crashed=False, logger=self.logger)
            if reason is None:
                self.assertEqual([], rt.captured)
                self.assertNotIn("hangEvidence", result["driver"])
                continue
            self.assertEqual([(self.instance, result["runId"], reason)], rt.captured)
            self.assertTrue(rt.live)
            self.assertEqual("EVIDENCE", result["driver"]["hangEvidence"])
            self.assertEqual(hlib.VERDICT_KILLED, result["verdict"])

    def test_hang_is_killed_within_budget(self):
        """KILLED: the stub wedges on RunTests; the run-budget watchdog must kill
        the process tree within budget and classify KILLED with the killed-run
        log-validation mode selected. Fails if the harness hangs (no budget
        enforcement) or reds a killed run on marker-pairing."""
        start = time.time()
        result, rt = self._run("hang", run_tests_budget=1, run_budget=2)
        elapsed = time.time() - start

        self.assertEqual(hlib.VERDICT_KILLED, result["verdict"],
                         "expected KILLED, got %s" % result["verdict"])
        self.assertTrue(result["kspExit"]["killed"])
        self.assertLess(elapsed, 60, "watchdog did not kill within a bounded window")
        # Killed-run log validation was selected (marker-pairing suppressed); the
        # recording-free scenario (count.max==0) also carries the no-recording flag.
        self.assertTrue(rt.last_log_validate["killed"])
        self.assertTrue(rt.last_log_validate["no_recording"])
        self.assertTrue(result["verifiers"]["logValidate"]["killedRunMode"])
        # Save-reading verifiers are skipped on a torn (killed) save.
        self.assertEqual("SKIPPED", result["verifiers"]["analyzer"]["status"])
        self.assertEqual("SKIPPED", result["verifiers"]["expectations"]["status"])
        # A KILLED run deliberately does not read the torn save at all
        # (recordingCount is None), so it carries no measured facets. The
        # SKIPPED-with-observed contract belongs to the non-killed
        # short-circuit / driver-INVALID branch -- see
        # test_loadgame_error_skips_mission_spawn.
        self.assertNotIn("observed", result["verifiers"]["expectations"])
        # The raw-Unity-exception scan STILL reports on a killed attempt: the kill
        # tears the SAVE, not the log, and an exception storm is a leading suspect for
        # whatever hung the process. Never gating on this path.
        ue = result["verifiers"]["unityExceptions"]
        self.assertEqual(hlib.UNITY_EXCEPTIONS_STATUS_REPORT, ue["status"])
        self.assertFalse(ue["gating"])
        self.assertEqual("killed-triage-only", ue["reason"])
        self.assertIn("parsekThrowSite", ue)
        self.assertIn("parsekCaller", ue)
        self.assertIsNone(ue["maxParsekThrowSite"])
        # M-C2: the save-parse row is SKIPPED on a torn (killed) save too - a
        # half-written persistent.sfs must never be read for structural counts.
        # Full key set on every branch so consumers never KeyError on shape.
        sp = result["verifiers"]["saveParse"]
        self.assertEqual("SKIPPED", sp["status"])
        self.assertEqual("killed", sp["reason"])
        self.assertFalse(sp["gating"])
        self.assertIsNone(sp["parsed"])
        self.assertEqual({}, sp["observed"])
        # M-A7: the render-composition row is SKIPPED on a torn (killed) run for
        # the same reason - the export flushes at scene exit / teardown, so a
        # watchdog-killed process leaves no manifest or a half-written one. FULL
        # KEY SET on this branch too, so a consumer never KeyErrors on the shape.
        rc = result["verifiers"]["renderCompose"]
        self.assertEqual({"status", "reason", "gating", "blocks", "armedBlocks",
                          "mismatches", "observed", "parsed", "parseError",
                          "findings", "unevaluable"}, set(rc))
        self.assertEqual("SKIPPED", rc["status"])
        self.assertEqual("killed", rc["reason"])
        self.assertFalse(rc["gating"])
        self.assertIsNone(rc["parsed"])
        self.assertEqual({}, rc["observed"])
        self.assertEqual([], rc["findings"])
        self.assertEqual({}, rc["unevaluable"])
        # The ghost-lifecycle row goes the OTHER way on a killed attempt, and the
        # divergence is about the SOURCE: the two rows above read the produced
        # save and the teardown-flushed manifest, which a kill tears; this one
        # reads the KSP.log, which the kill does not. So it REPORTS triage-only
        # (the unityExceptions precedent) instead of skipping. Never gating.
        gl = result["verifiers"]["ghostLifecycle"]
        self.assertEqual(ghostlife.STATUS_REPORT, gl["status"])
        self.assertEqual("killed-triage-only", gl["reason"])
        self.assertFalse(gl["gating"])
        self.assertEqual([], gl["mismatches"])
        self.assertIs(True, gl["parsed"])
        # Non-PASS snapshots diagnostics.
        self.assertTrue(result["collectLogs"]["ran"])

    def test_a_failed_collect_logs_says_why_in_the_harness_log(self):
        spec = _make_spec(self.template, 1, 2)
        rt = FakeRuntime("hang")
        rt.run_collect_logs = lambda *a, **k: run.ToolResult(
            1, False, stderr="first line\nERROR: Save directory not found: X\n\n")
        path = os.path.join(self.tmp, "collect-failed.log")
        logger = run.HarnessLogger(path)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=logger)
        logger.close()
        with open(path, encoding="utf-8") as fh:
            lines = fh.read().splitlines()
        self.assertFalse(result["collectLogs"]["ran"])
        self.assertTrue(any("collect-logs failed: exit=1" in ln
                            and "ERROR: Save directory not found: X" in ln for ln in lines),
                        lines)

    def test_boot_crash_is_invalid_and_retryable(self):
        """INVALID(boot-crash): the stub exits during boot-wait with no response;
        run.py must classify INVALID(boot-crash), which should_retry marks
        retryable. Fails if a boot crash wedges the run or is not retried."""
        result, _ = self._run("bootcrash")

        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("boot-crash", result["subkind"])
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertTrue(hlib.should_retry(v, attempt=1, retry_policy="once"))


class AnalyzerReportOnlySmokeTests(unittest.TestCase):
    """`[expectations.analyzer] gating = false` driven END TO END through
    run.run_attempt over the fake Runtime seam, against the SAME RED=1 analyzer
    output in both directions.

    This is the leg the pure cells cannot supply. The defect the mode replaces was
    not in the classification - it was in the CHAIN: a non-PASS analyzer sets
    `short_circuited`, and every verifier after it records SKIPPED. So the property
    that matters is not "the verdict changed" but "logValidate / testResults /
    anomaly / expectations ALL RAN", which only a real run.py pass can show."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-analyzer-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "analyzer_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, gating):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-analyzer-%s" % ("gating" if gating else "report")
        if not gating:
            spec["expectations"]["analyzer"] = {"gating": False}
        rt = FakeRuntime("pass", analyzer_red=True)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_gating_is_unchanged_and_short_circuits_the_chain(self):
        # The CONTROL, and it is what makes the leg below a measurement rather than
        # an assertion: the identical RED=1 output still reds, and still costs every
        # later row.
        result, _ = self._run(gating=True)
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("analyzer", result["subkind"])
        v = result["verifiers"]
        self.assertEqual("PARSEK-FAIL", v["analyzer"]["status"])
        self.assertTrue(v["analyzer"]["gating"])
        self.assertEqual(1, v["analyzer"]["red"])
        for row in ("logValidate", "testResults", "anomalySweep", "expectations"):
            with self.subTest(row=row):
                self.assertEqual("SKIPPED", v[row]["status"],
                                 "%s should be skipped behind a gating analyzer" % row)

    def test_report_only_records_the_same_red_and_lets_the_chain_run(self):
        result, _ = self._run(gating=False)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        v = result["verifiers"]
        # RECORDED: the row still carries the analyzer's own reading, so a reader of
        # results/<runId>.json sees WHAT it found - only `status` says it was not
        # judged on, and `verdictStatus` preserves the classification.
        self.assertEqual(hlib.ANALYZER_STATUS_REPORT, v["analyzer"]["status"])
        self.assertFalse(v["analyzer"]["gating"])
        self.assertEqual("PARSEK-FAIL", v["analyzer"]["verdictStatus"])
        self.assertEqual(1, v["analyzer"]["red"])
        self.assertEqual(1, v["analyzer"]["failNonBaselined"])
        self.assertEqual("INV2-NO-DOUBLE-COVER", v["analyzer"]["topRule"])
        # THE HEADLINE: every later row EVALUATED. Before this change they were all
        # SKIPPED behind the quarantine, so a lane's logContracts asserted nothing.
        for row in ("logValidate", "testResults", "anomalySweep", "expectations"):
            with self.subTest(row=row):
                self.assertEqual("PASS", v[row]["status"])

    def test_report_only_still_reds_on_a_wedged_analyzer(self):
        # The carve-out END TO END: `gating = false` demotes FINDINGS, not an analyzer
        # that never ran. The first call AND the subprocess retry inside
        # _run_analyzer_retrying are both wedged (analyzer_fail_calls=2), so the row
        # classifies INVALID(tooling) - and it still ACTS, so the run reads INVALID and
        # the chain short-circuits exactly as it would under gating. Before the fix
        # this leg read PASS, with every later row PASSing over a save the analyzer
        # never opened.
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-analyzer-report-wedged"
        spec["expectations"]["analyzer"] = {"gating": False}
        rt = FakeRuntime("pass", analyzer_fail_calls=2)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("tooling", result["subkind"])
        v = result["verifiers"]
        self.assertEqual("INVALID", v["analyzer"]["status"])
        # Not relabelled to REPORT: the row acted, so run.py's REPORT relabel (which
        # keys off row.gating) must not have fired and hidden the INVALID behind it.
        self.assertTrue(v["analyzer"]["gating"])
        self.assertNotIn("verdictStatus", v["analyzer"])
        for row in ("logValidate", "testResults", "anomalySweep", "expectations"):
            with self.subTest(row=row):
                self.assertEqual("SKIPPED", v[row]["status"])

    def test_report_only_does_not_disarm_the_other_gates(self):
        # The mirror direction: turning the analyzer row off must not turn anything
        # ELSE off. A run whose log contract fails still reds - on the log contract,
        # which is exactly the gate the mode exists to make reachable.
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-analyzer-report-contract"
        spec["expectations"]["analyzer"] = {"gating": False}
        spec["expectations"]["logContracts"]["required"] = [
            "a-token-the-fake-ksp-never-writes-4f2a"]
        rt = FakeRuntime("pass", analyzer_red=True)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("expectation", result["subkind"])
        self.assertEqual(hlib.ANALYZER_STATUS_REPORT,
                         result["verifiers"]["analyzer"]["status"])


class ExpectedFailMismatchSignatureSmokeTests(unittest.TestCase):
    """`[expectedFail] mismatches = [...]` driven END TO END through run.run_attempt
    over the fake Runtime seam. The pure cells prove the comparison; this leg proves
    run.py hands the comparison the EXPECTATIONS row's own mismatch list (the
    strings evaluate_expectations built), not some other list or none at all -
    a wiring slip there would fail closed on every run and the quarantine would
    never demote, or fail open if it read an empty list."""

    DEFECT = "a-token-the-defect-never-writes-7c1e"
    OTHER = "an-unrelated-token-also-missing-9b3d"

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-efsig-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "efsig_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, missing_tokens, signature):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-efsig"
        spec["expectations"]["logContracts"]["required"] = (
            list(spec["expectations"]["logContracts"]["required"]) + list(missing_tokens))
        spec["expectedFail"] = {"bugId": "EF-SIG-1", "subkind": "expectation"}
        if signature is not None:
            spec["expectedFail"]["mismatches"] = list(signature)
        rt = FakeRuntime("pass")
        return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def _sig(self, *tokens):
        return [hlib.EXPECTATION_REQUIRED_MISS_PREFIX + t for t in tokens]

    def test_exact_signature_demotes(self):
        result = self._run([self.DEFECT], self._sig(self.DEFECT))
        self.assertEqual(hlib.VERDICT_EXPECTED_FAIL, result["verdict"])
        self.assertTrue(result["expectedFail"]["matched"])

    def test_an_extra_red_stays_parsek_fail(self):
        result = self._run([self.DEFECT, self.OTHER], self._sig(self.DEFECT))
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("expectation", result["subkind"])
        self.assertFalse(result["expectedFail"]["matched"])

    def test_the_control_without_the_key_absorbs_the_extra_red(self):
        # The defect this closes, measured on the same two misses: subkind-only
        # matching demotes the unrelated red too.
        result = self._run([self.DEFECT, self.OTHER], None)
        self.assertEqual(hlib.VERDICT_EXPECTED_FAIL, result["verdict"])


class LedgerSeedBaselineSmokeTests(unittest.TestCase):
    """Review SF8: the M-B2 run.py PLUMBING driven through run.run_attempt over the
    fake Runtime seam (no KSP). Covers _capture_seed_baseline's 4-way branch (skipped
    / ok / invalid-fixture / invalid-tooling), the run_seed_analyzer seam, the produced
    -save _read_career_save_block, and the run_verifiers slot-8 dispatch (active PASS /
    driver-invalid skip / killed skip). The edge-15 pre-launch terminal INVALIDs are
    asserted to boot ZERO KSPs, mirroring test_venv_refusal_is_terminal_and_boots_no_ksp."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-ledger-seed-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "ledger_seed_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run_ledger(self, mode="pass", seed_mode="ok", run_tests_budget=30, run_budget=600,
                    produced_parsed=True):
        spec = _make_ledger_spec(self.template, run_tests_budget, run_budget)
        rt = FakeRuntime(mode, seed_mode=seed_mode, produced_parsed=produced_parsed)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def _run_nonledger(self):
        spec = _make_spec(self.template, 30, 600)   # no [expectations.ledger]
        rt = FakeRuntime("pass")
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_non_ledger_scenario_skips_seed_capture(self):
        # Branch 1 (skipped): a scenario with no [expectations.ledger] never runs the
        # seed analyzer, and slot 8 records the reserved no-ledger-block-declared SKIP.
        result, rt = self._run_nonledger()
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual(0, rt.seed_analyzer_count, "no ledger block -> no seed analyzer pass")
        self.assertEqual("SKIPPED", result["verifiers"]["ledgerOracle"]["status"])
        self.assertEqual("no-ledger-block-declared", result["verifiers"]["ledgerOracle"]["reason"])

    def test_ok_seed_and_clean_save_active_oracle_passes(self):
        # Branch 2 (ok) + active slot 8: the seed parses (funds/science/rep), the
        # produced save's careerSave equals the seed, the manifest is empty -> the
        # ledger oracle is ACTIVE and PASSes. Proves run_seed_analyzer,
        # _read_career_save_block, and the active dispatch are wired.
        result, rt = self._run_ledger(seed_mode="ok")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"], result.get("subkind")))
        self.assertEqual(1, rt.seed_analyzer_count)
        self.assertEqual(1, rt.launch_count)
        self.assertEqual("PASS", result["verifiers"]["ledgerOracle"]["status"])
        self.assertEqual(0, result["verifiers"]["ledgerOracle"]["hardDivergences"])
        # The accumulated manifest artifact landed with the careerSave-shape seed key.
        mpath = os.path.join(run.RESULTS_DIR, "%s.manifest.json" % result["runId"])
        self.assertTrue(os.path.isfile(mpath))
        with open(mpath, "r", encoding="utf-8") as fh:
            manifest = json.load(fh)
        self.assertIn("sciencePool", manifest["seed"])
        self.assertEqual(25000.0, manifest["seed"]["funds"])

    def test_produced_careersave_parsed_false_is_tooling_invalid(self):
        # Item 10: the SEED parses (ok) + KSP boots, but the PRODUCED-save careerSave is
        # {parsed:false} (the analyzer could not parse the produced save). An active
        # ledger verifier must classify tooling INVALID (a parse fault), never
        # PARSEK-FAIL missing-facet off the all-absent diff.
        result, rt = self._run_ledger(seed_mode="ok", produced_parsed=False)
        self.assertEqual(1, rt.launch_count, "the seed parsed, so KSP still booted")
        self.assertEqual("INVALID", result["verifiers"]["ledgerOracle"]["status"])
        self.assertEqual("tooling", result["verifiers"]["ledgerOracle"]["subkind"])
        self.assertIn("parsed=false", result["verifiers"]["ledgerOracle"]["reason"])
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])

    def test_sandbox_template_with_declared_entries_is_terminal_fixture_invalid_zero_boot(self):
        # Branch 3 (invalid-fixture): a template that parses but carries NO career
        # pools while the declared manifest expects a DELTA is a fixture-authoring
        # defect (an expected delta needs a pool to land in) -> terminal
        # INVALID(fixture-authoring), booting ZERO KSPs (edge 15).
        spec = _make_ledger_spec(self.template, 30, 600, manifest=[{
            "action": "research-node", "facet": "science", "amount": -5.0,
            "amountKind": "delta", "utWindow": "any",
        }])
        rt = FakeRuntime("pass", seed_mode="sandbox")
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("fixture-authoring", result["subkind"])
        self.assertEqual(1, rt.seed_analyzer_count)
        self.assertEqual(0, rt.launch_count, "edge-15 fixture INVALID must boot ZERO KSPs")
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertFalse(hlib.should_retry(v, attempt=1, retry_policy="once"),
                         "fixture-authoring is TERMINAL, never retried")

    def test_sandbox_template_with_empty_manifest_boots_and_passes(self):
        # SANDBOX carve-out (career-fixtures review resolution (a), 2026-07-23):
        # a pool-less template with an EMPTY declared manifest is the
        # L1-passive-sandbox contract -- the seed is accepted as all-None,
        # compute_expected yields all-None, the diff facet-skips, and the run
        # BOOTS and PASSes with the ledger oracle ACTIVE (proving the
        # facet-skip path + the trusted empty-manifest cross-check over a
        # pool-less save, which dropping [expectations.ledger] would discard).
        result, rt = self._run_ledger(seed_mode="sandbox")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual(1, rt.seed_analyzer_count)
        self.assertEqual(1, rt.launch_count, "the carve-out must BOOT the run")
        self.assertEqual("PASS", result["verifiers"]["ledgerOracle"]["status"])

    def test_unparsable_template_is_terminal_tooling_invalid_zero_boot(self):
        # Branch 4 (invalid-tooling): the seed analyzer could not parse the template
        # (parsed:false) -> terminal INVALID(tooling), booting ZERO KSPs (edge 15).
        result, rt = self._run_ledger(seed_mode="unparsed")
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("tooling", result["subkind"])
        self.assertEqual(0, rt.launch_count, "edge-15 tooling INVALID must boot ZERO KSPs")

    def test_seed_analyzer_subprocess_failure_is_tooling_invalid_zero_boot(self):
        # Branch 4 variant: the seed analyzer SUBPROCESS failed (nonzero exit) -> the
        # block never reads -> terminal INVALID(tooling), ZERO boots.
        result, rt = self._run_ledger(seed_mode="toolfail")
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("tooling", result["subkind"])
        self.assertEqual(0, rt.launch_count)

    def test_killed_run_skips_ledger_slot(self):
        # Slot-8 dispatch on a KILLED attempt: a torn save is never ground truth, so the
        # ledger oracle is SKIPPED(killed) even though the block was declared (edge 11).
        result, rt = self._run_ledger(mode="hang", seed_mode="ok",
                                      run_tests_budget=1, run_budget=2)
        self.assertEqual(hlib.VERDICT_KILLED, result["verdict"])
        self.assertEqual("SKIPPED", result["verifiers"]["ledgerOracle"]["status"])
        self.assertEqual("killed", result["verifiers"]["ledgerOracle"]["reason"])

    def test_driver_invalid_skips_ledger_slot(self):
        # Slot-8 dispatch on a driver-INVALID (boot crash): a save from an invalid
        # driver run is not ground truth -> ledger oracle SKIPPED(driver-invalid).
        result, rt = self._run_ledger(mode="bootcrash", seed_mode="ok")
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("boot-crash", result["subkind"])
        self.assertEqual("SKIPPED", result["verifiers"]["ledgerOracle"]["status"])
        self.assertEqual("driver-invalid", result["verifiers"]["ledgerOracle"]["reason"])


class StageFixtureContainmentTests(unittest.TestCase):
    """S1: stage_fixture must refuse a runSaveName that resolves outside saves/
    BEFORE any destructive rmtree/copytree, aborting INVALID(spec-invalid). A bug
    here is a saves/.. rmtree that wipes the whole instance."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-contain-")
        self.instance = os.path.join(self.tmp, "instance")
        self.saves = os.path.join(self.instance, "saves")
        os.makedirs(self.saves, exist_ok=True)
        # A sibling directory INSIDE the instance that a saves/.. escape would reach.
        self.sentinel = os.path.join(self.instance, "GameData")
        os.makedirs(self.sentinel, exist_ok=True)
        open(os.path.join(self.sentinel, "keep.txt"), "w").close()
        self.logger = run.HarnessLogger()

    def tearDown(self):
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def test_escape_leaf_aborts_spec_invalid_without_touching_disk(self):
        # saveTemplate leaf ".." -> target = saves/.. == the instance dir (escape).
        spec = {"fixture": {"saveTemplate": "fixtures/saves/..",
                            "injectedRecordings": "none", "craft": []}}
        ok, name, subkind = run.stage_fixture(spec, self.instance, run.Runtime(), self.logger)
        self.assertFalse(ok)
        self.assertEqual("spec-invalid", subkind)
        # Nothing was removed: the sibling sentinel (and its file) survive.
        self.assertTrue(os.path.isfile(os.path.join(self.sentinel, "keep.txt")),
                        "containment guard must abort BEFORE any rmtree")

    def test_strictly_inside_predicate(self):
        # A well-formed leaf is strictly inside; the saves dir itself and its
        # parent are not (equal / escape).
        self.assertTrue(run._is_strictly_inside(os.path.join(self.saves, "fresh-career"), self.saves))
        self.assertFalse(run._is_strictly_inside(self.saves, self.saves))
        self.assertFalse(run._is_strictly_inside(self.instance, self.saves))


class InjectPostconditionTests(unittest.TestCase):
    """HARNESS-INJECT-FAILS-OPEN, fail-closed half (found by S1.5 attempt 1; cost
    two more full V1-map-dwell flights before this fix). A fixture injection that
    exits 0 having written NOTHING must fail the STAGE, pre-boot, with the
    terminal INVALID(stage-inject-noop) classification - never report staging
    success and let the miss surface minutes later as an unrelated seam rejection
    (`invokerewind refused: unknown-rp`) classified against a correct spec."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-inject-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "gloops-airshow")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "inject_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _injected_spec(self, preset):
        spec = _make_spec(self.template, 30, 600)
        spec["fixture"]["injectedRecordings"] = preset
        return spec

    def test_noop_injection_is_terminal_invalid_pre_boot(self):
        # The full-run shape of the S1.5 / V1-map-dwell burn, driven through the
        # fake-KSP harness: the injector runs, exits 0, writes nothing. The run must
        # terminate INVALID(stage-inject-noop) WITHOUT booting KSP - the whole point
        # is that the miss costs seconds at stage time, not a 21-minute flight plus a
        # misdirecting `driver-arg` classification.
        spec = self._injected_spec("all-synthetic")
        rt = FakeRuntime("pass", inject_noop=True)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("stage-inject-noop", result["subkind"])
        self.assertEqual(1, rt.inject_call_count, "the injector WAS invoked")
        self.assertEqual(0, rt.launch_count,
                         "a failed postcondition must never boot KSP")
        # Deterministic miss (same worktree -> same result): NOT retryable, so the
        # `once` budget is preserved for genuine flakes instead of burning a second
        # identical attempt (the V1-map-dwell double-flight shape).
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertFalse(hlib.should_retry(v, attempt=1, retry_policy="once"))
        # The harness log names the fail-closed classification at stage time.
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            log_body = fh.read()
        self.assertIn("stage-inject-noop", log_body)
        self.assertIn("inject postcondition failed", log_body)

    def test_successful_all_synthetic_injection_stages(self):
        spec = self._injected_spec("all-synthetic")
        ok, name, subkind = run.stage_fixture(spec, self.instance, FakeRuntime("pass"),
                                              self.logger)
        self.assertTrue(ok)
        self.assertEqual("", subkind)

    def test_successful_rewind_b9_injection_stages(self):
        spec = self._injected_spec("rewind-b9")
        ok, name, subkind = run.stage_fixture(spec, self.instance, FakeRuntime("pass"),
                                              self.logger)
        self.assertTrue(ok)
        self.assertEqual("", subkind)
        self.assertTrue(os.path.isfile(os.path.join(
            self.instance, "saves", name, "Parsek", "RewindPoints", "rp_b9_root.sfs")))

    def test_rewind_b9_without_its_rp_fails_closed(self):
        # The second silent trigger from the V1-map-dwell attempt 2 (KSP.log lock
        # probe refusing mid-way): recordings landed but the preset's RP did not. The
        # rewind-b9 postcondition requires BOTH, because the consumer's
        # `InvokeRewind rp=rp_b9_root` needs the RP specifically.
        class RpLessRuntime(FakeRuntime):
            def run_inject(self, instance_dir, save_name, timeout, preset="all-synthetic"):
                rec = os.path.join(instance_dir, "saves", save_name,
                                   "Parsek", "Recordings")
                os.makedirs(rec, exist_ok=True)
                open(os.path.join(rec, "b9-root.prec"), "w").close()
                return run.ToolResult(0, False)

        spec = self._injected_spec("rewind-b9")
        ok, _name, subkind = run.stage_fixture(spec, self.instance,
                                               RpLessRuntime("pass"), self.logger)
        self.assertFalse(ok)
        self.assertEqual("stage-inject-noop", subkind)

    def test_postcondition_predicate_shapes(self):
        # The predicate itself, so a refactor cannot silently invert a branch.
        save = os.path.join(self.tmp, "postcond-save")
        os.makedirs(save, exist_ok=True)
        self.assertEqual(["non-empty Parsek/Recordings/"],
                         run._inject_postcondition_missing(save, "all-synthetic"))
        self.assertEqual(["non-empty Parsek/Recordings/",
                          "Parsek/RewindPoints/rp_b9_root.sfs"],
                         run._inject_postcondition_missing(save, "rewind-b9"))
        # An EMPTY Recordings dir is still a miss (the dir alone proves nothing).
        rec = os.path.join(save, "Parsek", "Recordings")
        os.makedirs(rec, exist_ok=True)
        self.assertEqual(["non-empty Parsek/Recordings/"],
                         run._inject_postcondition_missing(save, "all-synthetic"))
        open(os.path.join(rec, "a.prec"), "w").close()
        self.assertEqual([], run._inject_postcondition_missing(save, "all-synthetic"))
        self.assertEqual(["Parsek/RewindPoints/rp_b9_root.sfs"],
                         run._inject_postcondition_missing(save, "rewind-b9"))
        rp_dir = os.path.join(save, "Parsek", "RewindPoints")
        os.makedirs(rp_dir, exist_ok=True)
        open(os.path.join(rp_dir, "rp_b9_root.sfs"), "w").close()
        self.assertEqual([], run._inject_postcondition_missing(save, "rewind-b9"))

    def test_postcondition_accepts_a_compressed_point_quicksave(self):
        # design-recorder-format-step.md 8.6.3: a point quicksave is stored plain
        # (<rpId>.sfs) or compressed (<rpId>.sfs.gz); either satisfies the preset.
        save = os.path.join(self.tmp, "postcond-compressed")
        rec = os.path.join(save, "Parsek", "Recordings")
        os.makedirs(rec, exist_ok=True)
        open(os.path.join(rec, "a.prec"), "w").close()
        rp_dir = os.path.join(save, "Parsek", "RewindPoints")
        os.makedirs(rp_dir, exist_ok=True)
        open(os.path.join(rp_dir, "rp_b9_root.sfs.gz.tmp"), "w").close()
        self.assertEqual(["Parsek/RewindPoints/rp_b9_root.sfs"],
                         run._inject_postcondition_missing(save, "rewind-b9"))
        open(os.path.join(rp_dir, "rp_b9_root.sfs.gz"), "w").close()
        self.assertEqual([], run._inject_postcondition_missing(save, "rewind-b9"))

    def test_metadata_only_preset_is_proven_by_its_tree_id_not_by_sidecars(self):
        save = os.path.join(self.tmp, "postcond-metadata-only")
        os.makedirs(save, exist_ok=True)
        # A non-empty Recordings dir does NOT satisfy it: the proof is the tree itself.
        rec = os.path.join(save, "Parsek", "Recordings")
        os.makedirs(rec, exist_ok=True)
        open(os.path.join(rec, "other.prec"), "w").close()
        self.assertEqual(["persistent.sfs carrying tree-drill-harvest-m2"],
                         run._inject_postcondition_missing(save, "drill-harvest-route"))
        with open(os.path.join(save, "persistent.sfs"), "w") as fh:
            fh.write("GAME\n{\n}\n")
        self.assertEqual(["persistent.sfs carrying tree-drill-harvest-m2"],
                         run._inject_postcondition_missing(save, "drill-harvest-route"))
        with open(os.path.join(save, "persistent.sfs"), "w") as fh:
            fh.write("RECORDING_TREE\n{\n id = tree-drill-harvest-m2\n}\n")
        self.assertEqual([], run._inject_postcondition_missing(save, "drill-harvest-route"))
        # Every metadata-only preset is a real preset.
        for preset in run.SAVE_TOKEN_BY_METADATA_ONLY_PRESET:
            self.assertIn(preset, run.RP_SIDECAR_BY_PRESET)

    def test_appended_preset_is_proven_by_its_own_sidecar_not_by_the_hosts(self):
        save = os.path.join(self.tmp, "postcond-appended")
        rec = os.path.join(save, "Parsek", "Recordings")
        os.makedirs(rec, exist_ok=True)
        # The recorded host's own sidecars fill the directory: not the preset's proof.
        open(os.path.join(rec, "host.prec"), "w").close()
        self.assertEqual(["Parsek/Recordings/rs1-substitute-rec.prec"],
                         run._inject_postcondition_missing(save, "rescan-substitute"))
        open(os.path.join(rec, "rs1-substitute-rec.prec"), "w").close()
        self.assertEqual([], run._inject_postcondition_missing(save, "rescan-substitute"))
        for preset in run.SIDECAR_BY_APPENDED_PRESET:
            self.assertIn(preset, run.RP_SIDECAR_BY_PRESET)


class AutopilotHandoffSmokeTests(unittest.TestCase):
    """M-B1 (design Test Plan "run.py handoff over a fake mission subprocess"): the
    autopilot handoff -- pre-launch venv admit, mission-kind step spawn, bounded
    wait, result read + verdict mapping -- driven end to end over a FAKE mission
    subprocess and a FAKE auto-recording KSP, with no real venv / kRPC / game."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-autopilot-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "b1-pad-craft")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "autopilot_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, mission_mode="ok", venv_ok=True, mission_budget=30, run_budget=600):
        spec = _make_autopilot_spec(self.template, mission_budget, run_budget)
        rt = FakeRuntime("autopilot", mission_mode=mission_mode, venv_ok=venv_ok)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_mission_ok_drives_full_chain_to_pass(self):
        """(a) The mission writes MISSION-OK; the full chain LoadGame OK -> mission
        MET -> CommitTree -> FlushAndQuit -> verifiers -> PASS. Fails if the handoff
        mis-maps a MISSION-OK verdict, runs the mission before FLIGHT, or a flown
        recording is not counted."""
        result, rt = self._run("ok")

        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"], result.get("subkind")))
        # The KSP booted exactly once (no venv refusal).
        self.assertEqual(1, rt.launch_count)
        # The mission step appears inline as a driver.steps row with its verdict.
        steps = result["driver"]["steps"]
        mission_rows = [s for s in steps if s.get("phase") == "mission"]
        self.assertEqual(1, len(mission_rows))
        self.assertEqual("MISSION-OK", mission_rows[0]["missionVerdict"])
        self.assertTrue(mission_rows[0]["met"])
        self.assertIsNone(mission_rows[0]["subkind"])
        self.assertTrue(result["driver"]["allExpectedMet"])
        # The mission-validity gate passed AND the verifier chain judged Parsek's
        # recording (orthogonal): one recording, analyzer green, expectations PASS.
        v = result["verifiers"]
        self.assertEqual("PASS", v["driverValidity"]["status"])
        self.assertEqual("PASS", v["mission"]["status"])
        self.assertEqual("PASS", v["analyzer"]["status"])
        self.assertEqual("PASS", v["expectations"]["status"])
        # The FLOWN shape records its measured count too (the mission dropped one
        # .prec), so an orbit-lane operator can pin a provisional window off a
        # green autopilot run without re-flying to catch the save.
        self.assertEqual({"recordings": {"count": 1}}, v["expectations"]["observed"])
        # The per-attempt mission-result JSON landed under results/.
        mission_json = os.path.join(run.RESULTS_DIR, "%s_mission.json" % result["runId"])
        self.assertTrue(os.path.isfile(mission_json))
        # G6: the mission's own wall span rides the harness result, so the
        # harness-vs-mission residue (KSP boot + verifier chain) is a plain
        # subtraction rather than an investigation. The fake mission reports 1.
        self.assertEqual(1, result["missionWallSeconds"])
        self.assertIsNotNone(result["wallSeconds"])

    def test_mission_assert_fail_is_invalid_mission_retryable(self):
        """(b) The mission writes MISSION-ASSERT-FAIL -> INVALID(mission),
        retry-once. Fails if an autopilot assertion miss poisons the Parsek-defect
        bucket (misread as PARSEK-FAIL) or is made non-retryable."""
        result, _ = self._run("assertfail")

        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("mission", result["subkind"])
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertTrue(hlib.should_retry(v, attempt=1, retry_policy="once"),
                        "INVALID(mission) must be retry-once")
        mission_rows = [s for s in result["driver"]["steps"] if s.get("phase") == "mission"]
        self.assertEqual("MISSION-ASSERT-FAIL", mission_rows[0]["missionVerdict"])
        self.assertEqual("mission", mission_rows[0]["subkind"])

    def test_venv_refusal_is_terminal_and_boots_no_ksp(self):
        """(c) A venv admission refusal at pre-launch ADMIT -> terminal
        INVALID(tooling-venv) with ZERO KSP boots and no retry. Fails if a
        missing/drifted venv boots KSP anyway or is wrongly made retryable."""
        result, rt = self._run(venv_ok=False)

        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("tooling-venv", result["subkind"])
        self.assertEqual(0, rt.launch_count, "venv refusal must boot ZERO KSPs")
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertFalse(hlib.should_retry(v, attempt=1, retry_policy="once"),
                         "tooling-venv is TERMINAL, never retried")

    def test_missing_result_file_is_tooling_mission(self):
        """(d) The mission exits nonzero without writing a result -> run.py fails
        closed to INVALID(tooling-mission) (edge 12). Fails if a missing result is
        read as a silent met or hangs the handoff."""
        result, _ = self._run("noresult")

        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("tooling-mission", result["subkind"])
        mission_rows = [s for s in result["driver"]["steps"] if s.get("phase") == "mission"]
        self.assertIsNone(mission_rows[0]["missionVerdict"])
        self.assertEqual("tooling-mission", mission_rows[0]["subkind"])

    def test_loadgame_error_skips_mission_spawn(self):
        """SHOULD-FIX 3 (design handoff step 1): a boot whose LoadGame returns ERROR
        must NOT hand off to the mission -- run.py skips the mission spawn (no
        subprocess) so a dead boot never burns the 600-780s mission budget, and the
        run classifies INVALID with the load-failure attribution. Fails if a failed
        boot still spawns the mission (budget burned) or the mission step is misread
        as met."""
        # KSP mode "autopilot-loadfail" makes the boot LoadGame return ERROR.
        spec = _make_autopilot_spec(self.template, mission_budget=30, run_budget=600)
        rt = FakeRuntime("autopilot-loadfail", mission_mode="ok", venv_ok=True)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)

        # NO mission subprocess was spawned (the whole point: budget preserved).
        self.assertEqual(0, rt.mission_spawn_count,
                         "a failed LoadGame must NOT spawn the mission subprocess")
        # The run is a driver-INVALID attributed to the failed load, not a Parsek
        # defect and not a mission verdict.
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("load-failed", result["subkind"])
        # The failed LoadGame stops the drive (SEAM-DRIVER-KEEPS-DRIVING-AFTER-A-
        # REFUSED-STEP), so the mission step is never reached: it is a skipped row
        # naming the stop, not a driven step.
        self.assertFalse([s for s in result["driver"]["steps"] if s.get("phase") == "mission"])
        mission_rows = [s for s in result["driver"]["skippedTailSteps"]
                        if s.get("phase") == "mission"]
        self.assertEqual(1, len(mission_rows))
        self.assertEqual(hlib.TAIL_SKIP_REASON_STEP_UNMET, mission_rows[0]["reason"])
        self.assertEqual("LoadGame", result["verifiers"]["unmetStepTail"]["stoppedAt"]["cmd"])
        # The expectations verifier is SKIPPED on a driver-INVALID save -- but
        # it still records the MEASURED facets. `observed` exists so a run's
        # numbers survive into results/<runId>.json instead of dying with the
        # transient save, and a run that came back INVALID is exactly the run
        # whose recording count an operator needs (did the save get ANY
        # recordings before the driver failed?). recording_count is already
        # computed for the comparison; it used to be dropped on this branch.
        exp = result["verifiers"]["expectations"]
        self.assertEqual("SKIPPED", exp["status"])
        self.assertEqual({"recordings": {"count": 0}}, exp["observed"],
                         "the measured count must survive a SKIPPED expectations verifier")


class PostMissionOutcomeSmokeTests(unittest.TestCase):
    """EVA-4-atmo-chute flight 3 (2026-07-25) driven end to end over the fake KSP:
    the mission returns MISSION-OK and the post-mission EvaChuteDeploy answers
    ERROR msg=eva-chute-kerbal-lost.

    The defect these cells guard is the FAIL-OPEN, not the death. On the real run
    driverValidity reported PASS beside `allExpectedMet: false` and the only thing
    that red'd the run was the scenario author's own `\\[Parsek\\]\\[ERROR\\]`
    forbidden pattern. `test_a_blind_spec_still_reds` is the load-bearing cell: it
    strips every expectation that could notice, so the ONLY thing left that can red
    the run is the outcome step's own verdict."""

    TAIL = [
        {"cmd": "EvaExit", "args": {"release": "true"}, "expect": "OK", "budget": 120},
        {"cmd": "EvaChuteDeploy", "args": {"awaitDown": "true"}, "expect": "OK", "budget": 420},
        {"cmd": "StopRecording", "expect": "OK"},
        {"cmd": "CommitTree", "expect": "OK"},
        {"cmd": "FlushAndQuit", "expect": "OK"},
    ]

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-outcome-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "b1-pad-craft")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "outcome_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, ksp_mode, blind=False):
        spec = _make_autopilot_spec(self.template)
        spec["driver"]["steps"] = spec["driver"]["steps"][:3] + [dict(s) for s in self.TAIL]
        if blind:
            # Every expectation that could independently notice a dead kerbal,
            # removed: no forbidden ERROR pattern, no completion-token requirement.
            spec["expectations"]["logContracts"] = {"required": [], "forbidden": []}
        rt = FakeRuntime(ksp_mode, mission_mode="ok", venv_ok=True)
        return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def test_a_blind_spec_still_reds(self):
        """THE fail-open cell. With the expectations verifier deliberately blinded,
        a run whose kerbal died still reds - on the outcome step's own verdict."""
        result = self._run("autopilot-kerballost", blind=True)
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("mission-outcome", result["subkind"])
        # Prove the blinding worked, i.e. the red did NOT come from expectations.
        self.assertEqual("PASS", result["verifiers"]["expectations"]["status"])
        # ... and never retried into a green.
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertFalse(hlib.should_retry(v, attempt=1, retry_policy="once"))

    def test_the_real_spec_reds_naming_the_cause_not_the_symptom(self):
        result = self._run("autopilot-kerballost")
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        # The expectations verifier DOES also catch it (the forbidden [Parsek][ERROR]),
        # exactly as it did on 2026-07-25 - but the subkind reported is the cause.
        self.assertEqual("FAIL", result["verifiers"]["expectations"]["status"])
        self.assertEqual("mission-outcome", result["subkind"])

    def test_the_result_record_names_the_step_and_its_terminal(self):
        result = self._run("autopilot-kerballost")
        row = result["verifiers"]["missionOutcome"]
        self.assertEqual("FAIL", row["status"])
        self.assertEqual(["EvaExit", "EvaChuteDeploy"], row["gatingVerbs"])
        self.assertEqual("EvaChuteDeploy", row["firstUnmet"]["cmd"])
        self.assertEqual("ERROR", row["firstUnmet"]["verdict"])
        self.assertEqual("eva-chute-kerbal-lost", row["firstUnmet"]["msg"])
        # The mission itself is still reported MET - it flew the craft into the
        # envelope and handed off, which is all it ever claimed to do.
        self.assertEqual("PASS", result["verifiers"]["mission"]["status"])
        self.assertEqual("MISSION-OK", result["verifiers"]["mission"]["missionVerdict"])

    def test_a_healthy_run_with_the_same_tail_still_passes(self):
        """Non-regression: the SAME EVA tail, every step OK, is untouched."""
        result = self._run("autopilot")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        row = result["verifiers"]["missionOutcome"]
        self.assertEqual("PASS", row["status"])
        self.assertIsNone(row["firstUnmet"])

    def test_a_refusal_is_a_retryable_driver_fault_not_a_parsek_defect(self):
        """A post-mission SPEC fault (here a typo'd kerbal name -> EvaExit answers
        REJECTED msg=kerbal-not-aboard) must classify exactly as the same refusal
        would pre-mission: retryable driver-stage INVALID, never PARSEK-FAIL filed
        against the mod. Fails if the gate collapses every outcome-verb terminal into
        one cause."""
        result = self._run("autopilot-evarefused")
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertNotEqual("mission-outcome", result["subkind"])
        self.assertIn(result["subkind"], hlib.RETRYABLE_INVALID_SUBKINDS)
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertTrue(hlib.should_retry(v, attempt=1, retry_policy="once"))
        # The row still NAMES it, with the classification it took.
        row = result["verifiers"]["missionOutcome"]
        self.assertEqual("EvaExit", row["firstUnmet"]["cmd"])
        self.assertFalse(row["firstUnmet"]["flightOutcome"])
        self.assertTrue(row["firstUnmet"]["driverSubkind"])

    def test_the_refused_step_row_carries_the_reply_msg(self):
        """The durable step row records the seam reply's msg= reason (the retry
        veto reads it); a reply with no msg keeps its row byte-identical."""
        result = self._run("autopilot-evarefused")
        rows = {r.get("cmd"): r for r in result["driver"]["steps"] if r.get("cmd")}
        self.assertEqual("kerbal-not-aboard", rows["EvaExit"].get("msg"))
        self.assertNotIn("msg", rows["LoadGame"])
        # kerbal-not-aboard is not in the closed set, so the retry still fires.
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertEqual((True, None), hlib.decide_retry(v, 1, "once", result))


class UnmetMissionTailSmokeTests(unittest.TestCase):
    """The unmet-mission tail, driven end to end over the fake KSP + fake mission
    (design "The unmet-mission tail"). The regression it guards is the EVA-4-atmo-
    chute flight-1 incident (2026-07-24): the mission ASSERT-FAILed with
    eva-window-missed and the harness drove the tail anyway, writing an EvaExit at
    terminal velocity to the channel. These cells assert on the CHANNEL FILE -- the
    only place that proves a command was never sent."""

    #  The REAL EVA-4 tail shape, verb for verb: the two irreversible in-world actions
    #  flight 1 fired at terminal velocity, then teardown, the commit, the quit.
    TAIL = [
        {"cmd": "EvaExit", "args": {"release": "true"}, "expect": "OK", "budget": 120},
        {"cmd": "EvaChuteDeploy", "args": {"awaitDown": "true"}, "expect": "OK", "budget": 420},
        {"cmd": "StopRecording", "expect": "OK"},
        {"cmd": "CommitTree", "expect": "OK"},
        {"cmd": "FlushAndQuit", "expect": "OK"},
    ]

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-unmettail-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "b1-pad-craft")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "unmettail_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, mission_mode, skip_tail=None):
        spec = _make_autopilot_spec(self.template)
        # Replace the stock CommitTree/FlushAndQuit tail with the EVA-shaped one.
        spec["driver"]["steps"] = spec["driver"]["steps"][:3] + [dict(s) for s in self.TAIL]
        if skip_tail is not None:
            spec["driver"]["skipTailOnUnmetMission"] = skip_tail
        rt = FakeRuntime("autopilot", mission_mode=mission_mode, venv_ok=True)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, self._commands()

    def _commands(self):
        path = os.path.join(self.instance, "parsek-test-commands.txt")
        if not os.path.isfile(path):
            return []
        with open(path, "r", encoding="utf-8") as fh:
            return [l.strip() for l in fh if l.strip()]

    def _verbs(self, lines):
        out = []
        for line in lines:
            for tok in line.split():
                if tok.startswith("cmd="):
                    out.append(tok[4:])
        return out

    def test_unmet_mission_never_writes_the_in_world_verb_to_the_channel(self):
        """The incident cell: MISSION-ASSERT-FAIL -> EvaExit and CommitTree are never
        written to the command channel, while StopRecording and FlushAndQuit still
        are. Fails the moment the harness goes back to driving a world-mutating tail
        over a mission that never reached its envelope."""
        result, lines = self._run("assertfail")
        verbs = self._verbs(lines)

        self.assertNotIn("EvaExit", verbs, "an UNMET mission must not EVA a kerbal")
        self.assertNotIn("EvaChuteDeploy", verbs,
                         "an UNMET mission must not deploy a kerbal chute at terminal velocity")
        self.assertNotIn("CommitTree", verbs, "an UNMET mission must not commit a junk tree")
        self.assertIn("StopRecording", verbs, "the recorder teardown must still run")
        self.assertIn("FlushAndQuit", verbs, "KSP must still be brought down cleanly")

        # The verdict is unchanged by the skip: the mission subkind still drives it,
        # and it is still retryable-once.
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("mission", result["subkind"])
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertTrue(hlib.should_retry(v, attempt=1, retry_policy="once"))

        # The skip is AUDITABLE in the durable record, outside driver.steps (a step
        # never sent is not an unmet step).
        skipped = result["driver"]["skippedTailSteps"]
        self.assertEqual(["EvaExit", "EvaChuteDeploy", "CommitTree"],
                         [r["cmd"] for r in skipped])
        self.assertEqual(["world-mutating"] * 3, [r["role"] for r in skipped])
        self.assertEqual(["mission-unmet"], sorted({r["reason"] for r in skipped}))
        self.assertNotIn("EvaExit", [s.get("cmd") for s in result["driver"]["steps"]])

        # ... and in the verifiers block, explaining why the produced save is thin.
        self.assertEqual("SKIPPED", result["verifiers"]["unmetMissionTail"]["status"])
        self.assertEqual("mission-unmet", result["verifiers"]["unmetMissionTail"]["reason"])

    def test_met_mission_still_drives_the_whole_tail(self):
        """The non-regression cell for the MISSION-OK path every autopilot scenario
        takes (B1/B2/B4/B5/B6/B7, BDOCK-1, EVA-4, the three FORGE specs): a met mission
        drives the FULL tail exactly as before, and the result record carries no skip
        rows at all."""
        result, lines = self._run("ok")
        verbs = self._verbs(lines)

        for verb in ("EvaExit", "EvaChuteDeploy", "StopRecording", "CommitTree",
                     "FlushAndQuit"):
            self.assertIn(verb, verbs, verb)
        self.assertNotIn("skippedTailSteps", result["driver"])
        self.assertNotIn("unmetMissionTail", result["verifiers"])

    def test_spec_opt_out_restores_the_legacy_full_tail(self):
        """skipTailOnUnmetMission=false drives everything, unmet mission or not --
        the escape hatch a scenario can take deliberately."""
        result, lines = self._run("assertfail", skip_tail=False)
        verbs = self._verbs(lines)

        self.assertIn("EvaExit", verbs)
        self.assertIn("CommitTree", verbs)
        self.assertNotIn("skippedTailSteps", result["driver"])
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("mission", result["subkind"])
        # The opt-out is VISIBLE in the durable record. Without this the JSON of an
        # opted-out unmet run is indistinguishable from one where the policy never
        # applied (both carry an empty skip list) and the opt-out would live only in
        # the harness log.
        self.assertFalse(result["driver"]["skipTailOnUnmetMission"])

    def test_default_policy_run_does_not_carry_the_opt_out_marker(self):
        """The mirror of the cell above: the marker is emitted ONLY when the opt-out was
        actually in force, so a default-policy record is unchanged."""
        result, _ = self._run("assertfail")
        self.assertNotIn("skipTailOnUnmetMission", result["driver"])
        ok_result, _ = self._run("ok")
        self.assertNotIn("skipTailOnUnmetMission", ok_result["driver"])

    def test_tooling_mission_no_result_also_skips_the_tail(self):
        """Every UNMET path skips, not just ASSERT-FAIL: a mission that wrote no
        readable result (edge 12, tooling-mission) is equally no evidence that the
        flight reached the state the tail assumes."""
        result, lines = self._run("noresult")
        verbs = self._verbs(lines)

        self.assertNotIn("EvaExit", verbs)
        self.assertNotIn("EvaChuteDeploy", verbs)
        # A POSITIVE assertion too: _commands() returns [] for a missing file, so a
        # negative-only cell would pass vacuously if the channel path ever drifted.
        self.assertIn("FlushAndQuit", verbs)
        self.assertEqual("tooling-mission", result["subkind"])
        self.assertEqual(["EvaExit", "EvaChuteDeploy", "CommitTree"],
                         [r["cmd"] for r in result["driver"]["skippedTailSteps"]])

    def test_load_failure_before_the_mission_also_skips_the_tail(self):
        """The UNMET paths that never spawn a mission at all (here: the boot LoadGame
        returned ERROR, so run.py skips the handoff) take the same skip. Pins that the
        skip keys off `met`, not off "a mission subprocess ran"."""
        spec = _make_autopilot_spec(self.template)
        spec["driver"]["steps"] = spec["driver"]["steps"][:3] + [dict(s) for s in self.TAIL]
        rt = FakeRuntime("autopilot-loadfail", mission_mode="ok", venv_ok=True)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)

        self.assertEqual(0, rt.mission_spawn_count, "a failed boot must not spawn a mission")
        self.assertEqual("load-failed", result["subkind"])
        verbs = self._verbs(self._commands())
        self.assertNotIn("SetSetting", verbs)
        self.assertNotIn("EvaExit", verbs)
        self.assertNotIn("EvaChuteDeploy", verbs)
        self.assertIn("StopRecording", verbs)
        self.assertIn("FlushAndQuit", verbs)
        # The failed LoadGame stops the drive itself (reason step-unmet), so the
        # pre-mission SetSetting and the mission step are skipped along with the tail.
        skipped = result["driver"]["skippedTailSteps"]
        self.assertEqual(["SetSetting", "", "EvaExit", "EvaChuteDeploy", "CommitTree"],
                         [r["cmd"] for r in skipped])
        self.assertEqual("mission", skipped[1]["phase"])
        self.assertEqual([hlib.TAIL_SKIP_REASON_STEP_UNMET],
                         sorted({r["reason"] for r in skipped}))
        self.assertEqual("0001", result["verifiers"]["unmetStepTail"]["stoppedAt"]["id"])
        self.assertNotIn("unmetMissionTail", result["verifiers"])

    # ---- HARNESS-MIDMISSION-COMMIT-BYPASS, end to end ------------------------
    # The gap the tail gate above does NOT close, driven over the fake KSP + fake
    # mission: a route-1 mid-mission CommitTree that lands BEFORE the verdict
    # exists. REPORT-ONLY, so these assert on the RECORD, never on the verdict.

    def test_mid_mission_commit_before_unmet_is_recorded_but_moves_no_verdict(self):
        result, lines = self._run("midcommit")

        # (1) The bypass is real: the mission's CommitTree IS in the channel, while the
        #     DRIVER's own tail CommitTree was correctly skipped by the tail gate. Both
        #     facts at once are the whole point of the entry.
        # id 0003 = the mission step's own index-derived id, which run.py donates to
        # the mission as its reserved id (the mission step writes nothing itself).
        self.assertIn("id=0003 cmd=CommitTree", lines)
        self.assertIn("CommitTree", [r["cmd"] for r in result["driver"]["skippedTailSteps"]])

        # (2) It is now VISIBLE in the durable record, which is what was missing.
        mm = result["driver"]["midMissionSeamWrites"]
        self.assertEqual(1, mm["total"])
        self.assertEqual(1, mm["worldMutating"])
        self.assertEqual(["CommitTree"], mm["verbs"])
        self.assertTrue(mm["exposedAfterUnmetMission"])

        # (3) REPORT-ONLY: the verdict is the same INVALID(mission) the unmet mission
        #     already earned. If this ever changes, the instrument has become a gate.
        self.assertEqual("INVALID", result["verdict"])
        self.assertEqual("mission", result["subkind"])

    def test_a_mission_that_writes_nothing_leaves_the_record_unchanged(self):
        """Every committed non-B-DOCK mission ignores the seam args entirely. Their
        result record must be byte-identical to what it was before this instrument."""
        result, _ = self._run("assertfail")
        self.assertNotIn("midMissionSeamWrites", result["driver"])
        self.assertEqual("INVALID", result["verdict"])
        self.assertEqual("mission", result["subkind"])

    def test_an_unreadable_channel_records_a_GAP_not_a_silent_zero(self):
        """Failure-isolated must not mean SILENT.

        The read was `except OSError: pass`, which left a run whose channel could not be
        read byte-identical to one where the mission wrote nothing - reproducing exactly
        the invisibility this instrument exists to end, intermittently and with no trace
        (a Windows PermissionError while the KSP addon holds the file is the live route).
        It must say so, record a GAP rather than a zero, and still move no verdict."""
        import builtins
        real_open = builtins.open
        target = os.path.abspath(
            os.path.join(self.instance, "parsek-test-commands.txt"))
        fired = []

        def exploding_open(path, mode="r", *a, **kw):
            # ONE-SHOT, and only for a READ of the command channel: run.py's own append of
            # driver commands must still work, and so must this class's `_commands()`
            # helper, which reads the very same file once the run has returned.
            if ("r" in mode and not fired
                    and os.path.abspath(str(path)) == target):
                fired.append(True)
                raise PermissionError("channel held by another process")
            return real_open(path, mode, *a, **kw)

        builtins.open = exploding_open
        try:
            result, _ = self._run("midcommit")
        finally:
            builtins.open = real_open
        self.assertTrue(fired, "the instrument never read the channel; gate is vacuous")

        mm = result["driver"]["midMissionSeamWrites"]
        self.assertIn("PermissionError", mm["readError"])
        # A GAP is not a zero: the count keys are ABSENT rather than reading 0, so nobody
        # can mistake "we could not look" for "we looked and saw none".
        self.assertNotIn("total", mm)
        self.assertNotIn("exposedAfterUnmetMission", mm)
        # Still report-only: the verdict is the one the unmet mission already earned.
        self.assertEqual("INVALID", result["verdict"])
        self.assertEqual("mission", result["subkind"])



def _make_science_bench_spec(save_template, run_budget=900):
    """A flown scenario naming the REAL committed `science_bench_recover` mission,
    with the params its REAL committed schema declares. Shaped for the wave-2
    career forge: fly the career-pad craft, collect + transmit science, recover it,
    commit, and let the analyzer read the produced save.

    Deliberately NOT committed under harness/scenarios: this wave ships the
    CAPABILITY, and a spec is only honest once its fixture is pinned and its
    windows are measured off a reading run. What this in-memory spec proves is the
    plumbing - that run.py resolves the mission on disk, the pure validator admits
    these params against the committed schema, and the whole attempt drives to PASS
    with no game."""
    return {
        "schema": 1,
        "id": "SMOKE-science-bench-recover",
        "tier": "daily",
        "instanceProfile": "stock-minimal",
        "fixture": {"saveTemplate": save_template, "injectedRecordings": "none", "craft": []},
        "driver": {
            "kind": "autopilot",
            "mission": "science_bench_recover",
            "missionParams": {
                "throttle": 1.0,
                "apoapsisWindowMeters": {"min": 6000, "max": 30000},
                "chuteArmMaxRateMps": 30,
                "chuteFullDeployAltMeters": 2500,
                "landedSituations": ["LANDED", "SPLASHED"],
                "ascentTimeoutSeconds": 90,
                "coastTimeoutSeconds": 180,
                "descentTimeoutSeconds": 360,
                "collectMinExperiments": 1,
                "collectTimeoutSeconds": 120,
                "transmitMinScienceGain": 0.5,
                "transmitTimeoutSeconds": 120,
                # A SMALL POSITIVE FLOOR, deliberately, even though the schema
                # legally allows 0.0. Section 4d tells wave 2 to promote this
                # spec VERBATIM, so it has to start strong: at 0.0 the recovery
                # terminal certifies "the funds pool was READABLE across the
                # recovery" and nothing about the pool having MOVED, which is
                # weaker than a career forge wants from the row it exists to
                # produce. 1.0 is defense in depth on top of the structural
                # guards (craft observed gone, credit measured across the event),
                # not a prediction: any real recovery refunds orders of magnitude
                # more, so it cannot false-fail a good flight, and it does catch
                # a recovery that credited literally nothing.
                "recoverMinFundsGain": 1.0,
                "recoverTimeoutSeconds": 180,
            },
            "steps": [
                {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
                 "expect": "OK", "budget": 30},
                {"cmd": "SetSetting", "args": {"name": "autoRecordOnLaunch", "value": "true"},
                 "expect": "OK"},
                {"phase": "mission", "expect": "MISSION-OK", "budget": 300},
                {"cmd": "CommitTree", "expect": "OK"},
                {"cmd": "FlushAndQuit", "expect": "OK"},
            ],
        },
        "expectations": {
            "recordings": {"count": {"min": 1, "max": 1}},
            "logContracts": {"required": ["Recording started", "Recording stopped"],
                             "forbidden": ["\\[Parsek\\]\\[ERROR\\]"]},
            "allowedAnomalies": [],
        },
        "runtime": {"budgetSeconds": run_budget},
        "retry": {"policy": "once"},
        "expectedFail": {"bugId": ""},
    }


class ScienceBenchRecoverAdmissionTests(unittest.TestCase):
    """The career-earning capability, admitted and driven with NO real game.

    Two halves, and both are needed. The mission-machine half (does the pad hop
    hand over to collect / transmit / recover, do the three verbs fire in order,
    does a recovered craft certify) is proven against a scripted telemetry seam in
    `harness/missions/lib/test_science_bench_recover.py`. THIS half is the other
    end of the same rope: run.py resolving the mission on disk, the PURE validator
    admitting its params against the COMMITTED schema, and the whole attempt
    driving LoadGame -> mission -> CommitTree -> FlushAndQuit -> verifiers to PASS
    over the fake KSP.

    Unlike the sibling autopilot smoke tests this one names the REAL mission
    rather than `fake_mission`, so it reads the committed schema file: a schema
    that stops admitting the params a spec would carry reds HERE, before a spec is
    ever written against it."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-sbr-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "career-pad-craft")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "sbr_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    # The VALIDATION cells declare a relative fixture path (validate_spec rejects
    # an absolute one by design); the DRIVEN cells use the temp template, which
    # the stage step joins whole. Two shapes because the two halves are checked by
    # two different rules, not because either is a workaround.
    def _validating_spec(self):
        spec = _make_science_bench_spec("fixtures/saves/career-pad-craft")
        return spec

    def test_the_committed_mission_resolves_on_disk(self):
        """Both files exist under the REAL harness/missions and parse: a mission
        with a schema and no shell (or the reverse) is a spec-invalid INVALID that
        never boots KSP, and it is cheaper to catch here than at admission."""
        spec = _make_science_bench_spec(self.template)
        registry, errors = run.resolve_mission_schemas(spec)
        self.assertEqual([], errors)
        self.assertIn("science_bench_recover", registry)
        self.assertIn("collectMinExperiments", registry["science_bench_recover"]["params"])

    def test_the_pure_validator_admits_a_spec_built_on_it(self):
        spec = self._validating_spec()
        registry, _errors = run.resolve_mission_schemas(spec)
        validation = hlib.validate_spec(spec, {}, [], registry)
        self.assertTrue(validation.ok, validation.errors)

    def test_a_career_param_outside_its_declared_range_is_rejected(self):
        """The negative control for the arming that matters most: a
        transmitMinScienceGain of 0.0 makes the credit gate satisfiable by any two
        finite readings, so a transmit that credited NOTHING would report
        MISSION-OK. The schema's exclusive floor is what forbids it, and this is
        the cell that proves the floor is doing work."""
        spec = self._validating_spec()
        spec["driver"]["missionParams"]["transmitMinScienceGain"] = 0.0
        registry, _errors = run.resolve_mission_schemas(spec)
        validation = hlib.validate_spec(spec, {}, [], registry)
        self.assertFalse(validation.ok)
        self.assertTrue(any("transmitMinScienceGain" in e for e in validation.errors),
                        validation.errors)

    def test_a_missing_career_param_is_rejected(self):
        spec = self._validating_spec()
        del spec["driver"]["missionParams"]["collectMinExperiments"]
        registry, _errors = run.resolve_mission_schemas(spec)
        validation = hlib.validate_spec(spec, {}, [], registry)
        self.assertFalse(validation.ok)
        self.assertTrue(any("collectMinExperiments" in e for e in validation.errors),
                        validation.errors)

    def test_the_full_attempt_drives_to_pass_with_no_game(self):
        """End to end over the fake KSP + a fake mission subprocess: the flown
        chain, the mission-validity gate, and the verifier chain over the produced
        save. Fails if adding this mission perturbs the autopilot handoff."""
        spec = _make_science_bench_spec(self.template)
        rt = FakeRuntime("autopilot", mission_mode="ok")
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "%s (%s)" % (result["verdict"], result.get("subkind")))
        mission_rows = [s for s in result["driver"]["steps"] if s.get("phase") == "mission"]
        self.assertEqual(1, len(mission_rows))
        self.assertEqual("MISSION-OK", mission_rows[0]["missionVerdict"])
        self.assertEqual("PASS", result["verifiers"]["mission"]["status"])
        self.assertEqual("PASS", result["verifiers"]["expectations"]["status"])

    def test_a_mission_that_did_not_fly_is_driver_invalid_never_parsek_fail(self):
        """THE ORTHOGONALITY RULE on this lane, end to end. Every one of the
        mission's named non-success terminals - a craft with no science part, an
        uncredited transmit, an unrecoverable vessel - reports MISSION-ASSERT-FAIL,
        and the harness must classify that as a retryable driver-INVALID rather
        than as a defect in the mod. A forge that failed to forge is not a Parsek
        bug."""
        spec = _make_science_bench_spec(self.template)
        rt = FakeRuntime("autopilot", mission_mode="assertfail")
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("mission", result["subkind"])
        self.assertNotEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])


class MissionSpecAdmissionTests(unittest.TestCase):
    """M-B1 deliverable 1 (run.py spec admission): resolve_mission_schemas reads the
    mission's declared schema toml + confirms the mission .py resolves on disk, and
    a missing schema / missing .py is a spec-invalid INVALID (no KSP boot)."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-missionadmit-")
        self._orig_missions = run.MISSIONS_DIR
        run.MISSIONS_DIR = os.path.join(self.tmp, "missions")
        os.makedirs(run.MISSIONS_DIR, exist_ok=True)

    def tearDown(self):
        run.MISSIONS_DIR = self._orig_missions
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _write_mission(self, name, schema_body):
        with open(os.path.join(run.MISSIONS_DIR, "%s.py" % name), "w", encoding="utf-8") as fh:
            fh.write("# fake mission shell\n")
        with open(os.path.join(run.MISSIONS_DIR, "%s.schema.toml" % name), "w", encoding="utf-8") as fh:
            fh.write(schema_body)

    def _autopilot_spec(self, mission):
        return {"driver": {"kind": "autopilot", "mission": mission,
                           "missionParams": {}, "steps": []}}

    def test_resolved_mission_yields_registry_no_errors(self):
        self._write_mission("b1_pad_hop", "[params]\n")
        registry, errors = run.resolve_mission_schemas(self._autopilot_spec("b1_pad_hop"))
        self.assertEqual([], errors)
        self.assertIn("b1_pad_hop", registry)

    def test_missing_py_is_spec_invalid_error(self):
        # schema present but no <mission>.py -> shell error (spec-invalid).
        with open(os.path.join(run.MISSIONS_DIR, "b1_pad_hop.schema.toml"), "w", encoding="utf-8") as fh:
            fh.write("[params]\n")
        registry, errors = run.resolve_mission_schemas(self._autopilot_spec("b1_pad_hop"))
        self.assertTrue(any("no mission script" in e for e in errors))

    def test_missing_schema_makes_pure_validator_reject_unknown(self):
        # .py present but no schema -> mission absent from registry; the pure
        # validator then rejects it as an unknown mission (no declared schema).
        with open(os.path.join(run.MISSIONS_DIR, "b1_pad_hop.py"), "w", encoding="utf-8") as fh:
            fh.write("# shell\n")
        registry, errors = run.resolve_mission_schemas(self._autopilot_spec("b1_pad_hop"))
        self.assertEqual([], errors)
        self.assertNotIn("b1_pad_hop", registry)
        spec = {"schema": 1, "id": "B1", "tier": "daily", "instanceProfile": "stock-minimal",
                "fixture": {"saveTemplate": "fixtures/saves/b1", "injectedRecordings": "none",
                            "craft": []},
                "driver": {"kind": "autopilot", "mission": "b1_pad_hop", "missionParams": {},
                           "steps": [
                               {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
                                "expect": "OK"},
                               {"phase": "mission", "expect": "MISSION-OK", "budget": 30},
                               {"cmd": "FlushAndQuit", "expect": "OK"}]},
                "runtime": {"budgetSeconds": 900}, "retry": {"policy": "once"},
                "expectedFail": {"bugId": ""}}
        validation = hlib.validate_spec(spec, {}, [], registry)
        self.assertFalse(validation.ok)
        self.assertTrue(any("unknown mission" in e for e in validation.errors))

    def test_non_autopilot_spec_is_noop(self):
        registry, errors = run.resolve_mission_schemas({"driver": {"kind": "seam"}})
        self.assertIsNone(registry)
        self.assertEqual([], errors)


class ReadMissionVerdictSchemaGateTests(unittest.TestCase):
    """SHOULD-FIX 6: _read_mission_verdict gates on the top-level `schema` -- a
    result whose schema != the one run.py understands is treated as UNREADABLE
    (None), so a future/legacy mission-result shape fails closed to
    tooling-mission instead of being mis-parsed. run.py does NOT import mlib; the
    schema constant is an inline mirror."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-verdict-")

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _write(self, obj):
        p = os.path.join(self.tmp, "m.json")
        with open(p, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(obj))
        return p

    def test_correct_schema_returns_verdict(self):
        p = self._write({"schema": run.MISSION_RESULT_SCHEMA, "verdict": "MISSION-OK"})
        self.assertEqual("MISSION-OK", run._read_mission_verdict(p))

    def test_wrong_schema_is_unreadable(self):
        p = self._write({"schema": 2, "verdict": "MISSION-OK"})
        self.assertIsNone(run._read_mission_verdict(p),
                          "a result carrying the wrong schema must read as unreadable")

    def test_missing_schema_is_unreadable(self):
        p = self._write({"verdict": "MISSION-OK"})
        self.assertIsNone(run._read_mission_verdict(p))

    def test_absent_file_is_none(self):
        self.assertIsNone(run._read_mission_verdict(os.path.join(self.tmp, "nope.json")))

    def test_no_verdict_is_none(self):
        p = self._write({"schema": run.MISSION_RESULT_SCHEMA})
        self.assertIsNone(run._read_mission_verdict(p))

    def test_mission_wall_seconds_shares_the_schema_gate(self):
        """G6: the wall read goes through the SAME schema gate as the verdict
        read, so a future/legacy result cannot leak a mis-scaled duration."""
        ok = self._write({"schema": run.MISSION_RESULT_SCHEMA,
                          "verdict": "MISSION-OK", "wallSeconds": 580.826})
        self.assertAlmostEqual(580.826, run._read_mission_wall_seconds(ok))
        bad = self._write({"schema": 2, "wallSeconds": 580.826})
        self.assertIsNone(run._read_mission_wall_seconds(bad))
        nowall = self._write({"schema": run.MISSION_RESULT_SCHEMA})
        self.assertIsNone(run._read_mission_wall_seconds(nowall))
        self.assertIsNone(run._read_mission_wall_seconds(
            os.path.join(self.tmp, "nope.json")))


class ScenarioCostAccountingTests(unittest.TestCase):
    """G6: each attempt wrote its own result and NOTHING summed them, so
    B7-duna burning 794 + 776 = 1,570 wall seconds across two INVALID attempts
    and producing nothing was traceable only as two unrelated summary lines."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-cost-")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        self.lines = []
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "cost_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _drive(self, verdicts, walls):
        """Run _run_scenario_with_retry over a stubbed run_attempt."""
        calls = {"n": 0}
        orig = run.run_attempt

        def fake_attempt(spec, instance_dir, umbrella_root, runtime, attempt,
                         prior_boot_crashed, logger, run_ordinal=1):
            i = calls["n"]
            calls["n"] += 1
            return {"schema": hlib.SCHEMA_VERSION,
                    # Built the way production does, so the stub keeps mirroring
                    # run_attempt's id (ordinal before the terminal attempt suffix).
                    "runId": hlib.format_run_id("2026-07-25_0100", "S1", attempt,
                                                run_ordinal),
                    "scenarioId": "S1", "endedUtc": "2026-07-25T01:00:00Z",
                    "verdict": verdicts[i],
                    # A RETRYABLE subkind so attempt 1 actually retries (the
                    # B7-duna case was INVALID(mission)).
                    "subkind": "mission" if verdicts[i] == "INVALID" else "",
                    "note": "",
                    "wallSeconds": walls[i], "attempt": attempt,
                    "expectedFail": {"bugId": "", "matched": False}}

        run.run_attempt = fake_attempt
        try:
            return run._run_scenario_with_retry(
                {"id": "S1", "retry": {"policy": "once"}}, self.tmp, self.tmp,
                None, self.logger), calls["n"]
        finally:
            run.run_attempt = orig

    def _summary_lines(self):
        path = os.path.join(run.RESULTS_DIR, "summary.txt")
        if not os.path.isfile(path):
            return []
        with open(path, "r", encoding="utf-8") as fh:
            return [l for l in fh.read().splitlines() if l.strip()]

    def test_two_invalid_attempts_sum_into_one_number(self):
        # The measured B7-duna case: 794 + 776 = 1,570 s for nothing.
        result, attempts = self._drive(["INVALID", "INVALID"], [794, 776])
        self.assertEqual(2, attempts)
        self.assertEqual(1570, result["attemptsWallSeconds"])

    def test_single_attempt_records_its_own_cost(self):
        result, attempts = self._drive(["PASS", "PASS"], [627, 627])
        self.assertEqual(1, attempts)
        self.assertEqual(627, result["attemptsWallSeconds"])

    def test_plain_path_does_not_double_the_rolling_summary(self):
        """The enrichment re-write must not append a second summary.txt line
        for every run (write_result(append_summary=False))."""
        self._drive(["PASS", "PASS"], [627, 627])
        self.assertEqual(0, len(self._summary_lines()),
                         "the stubbed run_attempt writes no summary; the cost "
                         "re-write must not add one either")

    def _drive_rows(self, rows):
        """Run _run_scenario_with_retry over a stubbed run_attempt returning one
        pre-shaped result per attempt (verdict / subkind / driver / wall)."""
        calls = {"n": 0}
        orig = run.run_attempt

        def fake_attempt(spec, instance_dir, umbrella_root, runtime, attempt,
                         prior_boot_crashed, logger, run_ordinal=1):
            i = calls["n"]
            calls["n"] += 1
            res = {"schema": hlib.SCHEMA_VERSION,
                   "runId": hlib.format_run_id("2026-10-06_0100", "S1", attempt,
                                               run_ordinal),
                   "scenarioId": "S1", "endedUtc": "2026-10-06T01:00:00Z",
                   "note": "", "attempt": attempt, "wallSeconds": 100,
                   "expectedFail": {"bugId": "", "matched": False}}
            res.update(copy.deepcopy(rows[i]))
            return res

        run.run_attempt = fake_attempt
        try:
            return run._run_scenario_with_retry(
                {"id": "S1", "retry": {"policy": "once"}}, self.tmp, self.tmp,
                None, self.logger), calls["n"]
        finally:
            run.run_attempt = orig

    @staticmethod
    def _seam_fail(verdict, msg):
        return {"verdict": "INVALID", "subkind": "driver-verdict-mismatch",
                "driver": {"steps": [
                    {"cmd": "LoadGame", "id": "0001", "expect": "OK",
                     "verdict": "OK", "met": True},
                    {"cmd": "EvaGroundScience", "id": "0009", "expect": "OK",
                     "verdict": verdict, "met": False, "msg": msg}],
                    "allExpectedMet": False},
                "verifiers": {}}

    def _log_text(self):
        self.logger.close()
        with open(os.path.join(run.RESULTS_DIR, "cost_harness.log"),
                  encoding="utf-8") as fh:
            return fh.read()

    def test_a_deterministic_seam_error_is_not_retried_and_is_recorded(self):
        result, attempts = self._drive_rows(
            [self._seam_fail("ERROR", "active-vessel-lost"), {"verdict": "PASS"}])
        self.assertEqual(1, attempts)
        # Verdict and subkind are untouched; only the retry decision changed.
        self.assertEqual(("INVALID", "driver-verdict-mismatch"),
                         (result["verdict"], result["subkind"]))
        expected = {"rule": "deterministic-seam-error", "reason": "active-vessel-lost",
                    "stepId": "0009", "verb": "EvaGroundScience",
                    "seamVerdict": "ERROR"}
        self.assertEqual(expected, result["retrySkipped"])
        with open(os.path.join(run.RESULTS_DIR, result["runId"] + ".json"),
                  encoding="utf-8") as fh:
            self.assertEqual(expected, json.load(fh)["retrySkipped"])
        log = self._log_text()
        self.assertIn("retry skipped scenario=S1", log)
        self.assertIn("stepId=0009 verb=EvaGroundScience", log)
        self.assertIn("reason=active-vessel-lost", log)

    def test_a_timing_seam_error_still_retries_and_records_nothing(self):
        result, attempts = self._drive_rows(
            [self._seam_fail("ERROR", "step-timeout"), {"verdict": "PASS"}])
        self.assertEqual(2, attempts)
        self.assertEqual("flakedThenPassed", result["note"])
        self.assertNotIn("retrySkipped", result)
        self.assertNotIn("retry skipped", self._log_text())

    def test_flaked_then_passed_still_records_its_note_line(self):
        result, attempts = self._drive(["INVALID", "PASS"], [300, 620])
        self.assertEqual(2, attempts)
        self.assertEqual("flakedThenPassed", result["note"])
        self.assertEqual(920, result["attemptsWallSeconds"])
        summary = self._summary_lines()
        self.assertEqual(1, len(summary), summary)
        self.assertIn("note=flakedThenPassed", summary[0])


class RequirementsCanonicalizationTests(unittest.TestCase):
    """NIT 10: run.py._parse_requirements canonicalizes the distribution name the
    same way bootstrap_venv does, so a NON-canonical committed pin round-trips
    bootstrap -> admission instead of drifting to a false tooling-venv refusal."""

    def test_non_canonical_pin_matches_canonical_stamp(self):
        # A non-canonically spelled committed pin (mixed case + underscore).
        reqs = run._parse_requirements("KRPC==0.5.4\nProto_Buf==4.21.0\n")
        # run.py must canonicalize to the same keys the stamp carries.
        self.assertEqual({"krpc": "0.5.4", "proto-buf": "4.21.0"}, reqs)
        # A stamp written with canonical pins admits the venv (no false drift).
        stamp = {"pins": {"krpc": "0.5.4", "proto-buf": "4.21.0"}}
        ok, subkind = hlib.venv_admission(stamp, reqs)
        self.assertTrue(ok, "canonical stamp must admit a non-canonical committed pin (subkind=%s)" % subkind)

    def test_matches_bootstrap_parse(self):
        # Both sides agree on the canonical key set for the same requirements body.
        import importlib.util
        boot_path = os.path.join(HARNESS_ROOT, "missions", "bootstrap_venv.py")
        spec = importlib.util.spec_from_file_location("bootstrap_venv", boot_path)
        boot = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(boot)
        body = "kRPC==0.5.4\n# comment\nprotobuf==4.21.0\n"
        self.assertEqual(boot.parse_requirements(body), run._parse_requirements(body))


class _MiniMissionRuntime(run.Runtime):
    """A minimal runtime that drives _drive_mission_step's mission-budget-expiry
    path deterministically: the spawned mission NEVER exits (poll_exit -> None) so
    the mission-step budget expires; ``write_result`` controls whether a real
    MISSION-OK result is present at expiry (NIT 7). now() advances a virtual clock
    so the budget elapses in a fixed number of polls without real waiting."""

    def disk_free_bytes(self, path):
        return None  # never read the real disk in a test

    def __init__(self, write_result_verdict=None):
        self._t = 0.0
        self._write_verdict = write_result_verdict
        self._result_path = None

    def now(self):
        self._t += 0.5
        return self._t

    def sleep(self, seconds):
        pass

    def read_venv_stamp(self, stamp_path):
        return {"pins": {"krpc": "0.5.4"}}

    def spawn_mission(self, venv_python, mission_py, args, cwd, stdout_path):
        self._result_path = list(args)[list(args).index("--result") + 1]
        if self._write_verdict is not None:
            with open(self._result_path, "w", encoding="utf-8") as fh:
                json.dump({"schema": run.MISSION_RESULT_SCHEMA,
                           "verdict": self._write_verdict}, fh)
        return object()  # a dummy proc; poll_exit never reports it exits

    def poll_exit(self, proc):
        return None

    def kill_tree(self, proc):
        return []


class MissionBudgetExpiryFinalReadTests(unittest.TestCase):
    """NIT 7: on a mission-step-budget expiry run.py attempts ONE final result read
    (the mission may have finished writing a real verdict inside the last poll
    interval); a valid result is used, else the fabricated FLAKE row is tagged
    distinguishably so it never reads as the mission itself reporting FLAKE."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-nit7-")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        self.logger = run.HarnessLogger()

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _drive(self, rt):
        result = run.DriveResult()
        ctx = run.MissionContext("m", "vpy", "m.py", {}, self.tmp,
                                 "stamp.json", {"krpc": "0.5.4"})
        step = {"phase": "mission", "expect": "MISSION-OK", "budget": 1}
        proc = type("P", (), {"pid": 12345})()
        killed = run._drive_mission_step(result, step, "0003", 2, proc, rt, self.logger,
                                         run_budget=10_000, run_start=0.0,
                                         mission_ctx=ctx, run_id="testrun",
                                         preceding_load_ok=True)
        return result, killed

    def test_result_written_before_expiry_is_used(self):
        # The mission wrote MISSION-OK just before the budget expiry kill; use it.
        rt = _MiniMissionRuntime(write_result_verdict="MISSION-OK")
        result, killed = self._drive(rt)
        self.assertFalse(killed)
        self.assertEqual("MISSION-OK", result.mission_step["missionVerdict"])
        self.assertTrue(result.mission_step["met"])
        self.assertNotIn("reason", result.mission_step)  # not the fabricated row

    def _drive_run_budget_kill(self, rt):
        """Drive the RUN-budget branch (not the mission-budget one) with a
        world-mutating mid-mission write already in the channel."""
        with open(os.path.join(self.tmp, "parsek-test-commands.txt"),
                  "w", encoding="utf-8") as fh:
            fh.write("id=0003 cmd=CommitTree\n")
        result = run.DriveResult()
        ctx = run.MissionContext("m", "vpy", "m.py", {}, self.tmp,
                                 "stamp.json", {"krpc": "0.5.4"})
        step = {"phase": "mission", "expect": "MISSION-OK", "budget": 10_000}
        proc = type("P", (), {"pid": 12345})()
        killed = run._drive_mission_step(result, step, "0003", 2, proc, rt, self.logger,
                                         run_budget=1.0, run_start=0.0,
                                         mission_ctx=ctx, run_id="testrun",
                                         preceding_load_ok=True)
        return result, killed

    def test_run_budget_kill_reads_the_channel_and_judges_the_REAL_verdict(self):
        """The run-budget kill must record mid-mission seam writes, and must judge them
        against the verdict actually on disk - NOT against a hardcoded "killed means
        unmet".

        NOT HYPOTHETICAL: `poll_exit` is checked BEFORE the budget, so the live window is
        "result already written, process not yet reaped" - the ordinary shape for a long
        mission near its wall, and the same window the NIT 7 cells above exist for. A
        first version of this fix hardcoded `mission_met=False`; over a mission that had
        written MISSION-OK it recorded `exposedAfterUnmetMission: true` and logged
        "returned UNMET", and since this path never sets `result.mission_step`, nothing
        in the record contradicted it.

        Replaces a source-grep gate that only asserted a call EXISTED - it could not see
        wrong arguments, which is exactly why it missed that defect."""
        result, killed = self._drive_run_budget_kill(
            _MiniMissionRuntime(write_result_verdict="MISSION-OK"))

        self.assertTrue(killed, "expected the RUN-budget branch, not the mission-budget one")
        self.assertEqual("run", result.kill_scope)
        # (a) it read the channel at all - the regression the fix was for
        mm = result.mid_mission_seam_writes
        self.assertIsNotNone(mm)
        self.assertEqual(1, mm.total)
        self.assertEqual(1, mm.world_mutating)
        # (b) and judged it against the REAL verdict: the mission MET, so this is not the
        #     exposed shape and the summary must not claim it returned UNMET
        self.assertFalse(mm.exposed)
        self.assertNotIn("UNMET", mm.summary)
        self.assertIn("; mission met", mm.summary)

    def test_run_budget_kill_with_no_verdict_IS_the_exposed_shape(self):
        """The other half: killed with nothing written is genuinely unmet, and a
        world-mutating write there is precisely what this instrument exists to surface.
        Without this cell, reading the real verdict could regress to always-met."""
        result, _ = self._drive_run_budget_kill(
            _MiniMissionRuntime(write_result_verdict=None))

        mm = result.mid_mission_seam_writes
        self.assertIsNotNone(mm)
        self.assertTrue(mm.exposed)
        self.assertIn("UNMET", mm.summary)

    def test_no_result_at_expiry_is_distinguishable_flake(self):
        # No result was written; the fabricated FLAKE row is tagged so it never
        # reads as the mission itself reporting FLAKE.
        rt = _MiniMissionRuntime(write_result_verdict=None)
        result, killed = self._drive(rt)
        self.assertFalse(killed)
        self.assertEqual(hlib.MISSION_VERDICT_FLAKE, result.mission_step["missionVerdict"])
        self.assertEqual("autopilot-flake", result.mission_step["subkind"])
        self.assertIn("no result", result.mission_step.get("reason", ""))

    def test_in_flight_venv_backstop_is_unmet_and_spawns_nothing(self):
        """The THIRD never-spawned UNMET path (after load-failed and no-result): the
        in-flight venv backstop, reachable only by a venv mutated AFTER pre-launch
        ADMIT. It must record an unmet mission step - which is what makes the tail skip
        fire - with NO subprocess spawned. Pins that the skip keys off `met`, not off
        "a mission subprocess ran"; the pre-launch refusal is a different path that
        never launches KSP at all."""
        class _StampGoodThenGone(_MiniMissionRuntime):
            """Admits at ADMIT, then the stamp vanishes before the backstop re-reads.
            Counts spawns locally rather than touching the shared fake."""
            def __init__(self):
                super().__init__(write_result_verdict=None)
                self.reads = 0
                self.spawns = 0

            def read_venv_stamp(self, stamp_path):
                self.reads += 1
                return {"pins": {"krpc": "0.5.4"}} if self.reads == 1 else None

            def spawn_mission(self, venv_python, mission_py, args, cwd, stdout_path):
                self.spawns += 1
                return super().spawn_mission(venv_python, mission_py, args, cwd, stdout_path)

        rt = _StampGoodThenGone()
        rt.reads = 1  # pretend ADMIT already consumed its read
        result = run.DriveResult()
        ctx = run.MissionContext("m", "vpy", "m.py", {}, self.tmp,
                                 "stamp.json", {"krpc": "0.5.4"})
        step = {"phase": "mission", "expect": "MISSION-OK", "budget": 60}
        proc = type("P", (), {"pid": 12345})()
        killed = run._drive_mission_step(result, step, "0003", 2, proc, rt, self.logger,
                                         run_budget=10_000, run_start=0.0,
                                         mission_ctx=ctx, run_id="testrun-venv",
                                         preceding_load_ok=True)

        self.assertFalse(killed)
        self.assertEqual(0, rt.spawns, "the backstop must spawn no subprocess")
        self.assertFalse(result.mission_step["met"], "an unmet step is what triggers the skip")
        self.assertEqual("tooling-venv", result.mission_step["subkind"])

    def test_run_budget_kill_drives_no_tail_at_all_not_even_cleanup(self):
        """The RUN-budget expiry is NOT an unmet-tail case and must not be documented as
        one: it kills the mission subprocess AND the KSP tree, so `drive_seam` returns
        immediately and NOTHING is driven, cleanup included. There is no process left to
        send a command to. Pins the distinction from a MISSION-STEP-budget expiry, which
        IS `met=False` and does take the cleanup-only tail."""
        rt = _MiniMissionRuntime(write_result_verdict=None)
        result = run.DriveResult()
        ctx = run.MissionContext("m", "vpy", "m.py", {}, self.tmp,
                                 "stamp.json", {"krpc": "0.5.4"})
        step = {"phase": "mission", "expect": "MISSION-OK", "budget": 10_000}
        proc = type("P", (), {"pid": 12345})()
        # run_budget already exhausted at entry -> the run-budget branch, not the
        # mission-step branch.
        killed = run._drive_mission_step(result, step, "0003", 2, proc, rt, self.logger,
                                         run_budget=0.0, run_start=0.0,
                                         mission_ctx=ctx, run_id="testrun-killed",
                                         preceding_load_ok=True)

        self.assertTrue(killed, "a run-budget expiry must report killed")
        self.assertTrue(result.killed)
        self.assertEqual("run", result.kill_scope)
        # No mission row, so drive_seam's unmet check cannot fire; and it returns before
        # any tail step, so nothing is skipped OR driven.
        self.assertIsNone(result.mission_step)
        self.assertEqual([], result.skipped_tail_steps)
        self.assertFalse(result.tail_skip_opted_out)


class LedgerOracleEndToEndTests(unittest.TestCase):
    """M-B2 end-to-end (design Test Plan "End-to-end (fake save JSON, no KSP)" ~830):
    the REAL ledger-oracle verifier path (run._run_ledger_oracle -> oracle
    compute/diff/build) driven over a FABRICATED careerSave block + manifest, with
    NO KSP. Covers the zero-drift PASS, the hard-facet drift -> PARSEK-FAIL(ledger),
    the report-only drift (logged not red), the absent-block tooling failure, and
    the empty-manifest cross-check catching an unenumerated award."""

    SEED = {"funds": 25000.0, "science": 0.0, "reputation": 0.0}

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-ledger-e2e-")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        self.logger = run.HarnessLogger()

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _seed_capture(self, **overrides):
        vals = dict(self.SEED)
        vals.update(overrides)
        seed = oracle.SeedBaseline(funds=vals["funds"], science=vals["science"],
                                   reputation=vals["reputation"])
        block = {"parsed": True, "hasFunds": True, "hasScience": True, "hasRep": True}
        block.update({"funds": vals["funds"], "sciencePool": vals["science"],
                      "reputation": vals["reputation"]})
        return run.SeedCapture(seed, "ok", block)

    def _career_block(self, funds=25000.0, science=0.0, reputation=0.0,
                      subject_science=None, vessels=None):
        return {"parsed": True,
                "hasFunds": True, "funds": funds,
                "hasScience": True, "sciencePool": science,
                "hasRep": True, "reputation": reputation,
                "subjectScience": subject_science or {},
                "activeContractGuids": [],
                "vessels": vessels or []}

    def _ledger_block(self, manifest=None, capture_cross_check=None):
        block = {"seedFrom": "template", "tolerances": "default",
                 "manifest": manifest or []}
        if capture_cross_check is not None:
            block[hlib.LEDGER_CAPTURE_CROSS_CHECK_KEY] = capture_cross_check
        return block

    # A MEASURED stock award line (CL-1 flight 2, logs/2026-07-28_1913_CL-1-pod-impact
    # /KSP.log:10361) - the shape STOCK_AWARD_PATTERNS actually matches. Two earlier
    # generations of this fixture were INVENTED (`ContractSystem ... funds=1000`, then
    # `Added 1000 funds: 'RecordsSpeed'`), and both let these cells pass green while
    # the capture was a structural no-op in the field. REPUTATION IS THE ONLY FACET
    # KSP LOGS: `Funding.AddFunds` and `ResearchAndDevelopment.AddScience` carry no
    # Debug.Log at all, so a funds- or science-shaped fixture line here is by
    # definition a fiction. Keep this constant pinned to a line lifted verbatim from a
    # collected log.
    STOCK_REP_LINE = "[LOG] Added 0.9999995 (1) reputation: 'Progression'."

    def _run(self, ledger_block, career_block, log_text="", world_block=None, seed_capture=None):
        return run._run_ledger_oracle(
            ledger_block, world_block, career_block,
            seed_capture if seed_capture is not None else self._seed_capture(),
            log_text, "e2e-run", self.logger)

    def test_zero_drift_empty_manifest_passes(self):
        # Empty manifest + a careerSave block equal to the seed -> PASS, no hard drift.
        result, drift, tooling = self._run(self._ledger_block(), self._career_block())
        self.assertEqual("PASS", result["status"])
        self.assertEqual(0, result["hardDivergences"])
        self.assertFalse(drift)
        self.assertFalse(tooling)
        # The accumulated manifest artifact landed (deterministic, empty entries).
        mpath = os.path.join(run.RESULTS_DIR, "e2e-run.manifest.json")
        self.assertTrue(os.path.isfile(mpath))
        with open(mpath, "r", encoding="utf-8") as fh:
            manifest = json.load(fh)
        self.assertEqual([], manifest["entries"])
        self.assertEqual([], manifest["capturedRaw"])
        self.assertEqual(25000.0, manifest["seed"]["funds"])

    def test_hard_funds_drift_reds_ledger(self):
        # The cold-load wipe (BUG-F) / economy drift (BUG-A): the produced save's
        # funds moved beyond tolerance -> hard drift -> PARSEK-FAIL(ledger). This is
        # the most dangerous silent pass this module exists to prevent.
        result, drift, tooling = self._run(self._ledger_block(), self._career_block(funds=0.0))
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)
        self.assertFalse(tooling)
        self.assertGreaterEqual(result["hardDivergences"], 1)
        # classify_verdict maps ledger_drift -> PARSEK-FAIL(ledger).
        d, v = _clean_ledger_facts()
        v["ledger_drift"] = True
        verdict = hlib.classify_verdict(d, v, {"bugId": ""}, 1, "once")
        self.assertEqual(("PARSEK-FAIL", "ledger"), (verdict.verdict, verdict.subkind))

    def test_unexpected_award_reds_with_named_ut_window_when_armed(self):
        # Empty manifest but a stock award line fired at ut=500 -> unexpected award
        # (economy-drift signal) -> hard drift with the UT window NAMED (edge 4). The
        # save itself is clean; the capture cross-check is what reds.
        # ARMED explicitly (`captureCrossCheck = "gate"`): since the 2026-07-29 pattern
        # rewrite made the capture actually fire, the HARD path is opt-in so a live
        # capture cannot flip a committed scenario's verdict before calibration.
        log = ("[LOG] [Parsek][INFO][Recorder] tick ut=500.0\n"
               + self.STOCK_REP_LINE + "\n")
        result, drift, tooling = self._run(
            self._ledger_block(capture_cross_check=hlib.LEDGER_CAPTURE_CROSS_CHECK_GATE),
            self._career_block(), log_text=log)
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)
        self.assertEqual([500.0, 500.0], result["utWindow"])
        # capturedRaw records the fired award for audit.
        with open(os.path.join(run.RESULTS_DIR, "e2e-run.manifest.json"), "r", encoding="utf-8") as fh:
            manifest = json.load(fh)
        self.assertEqual(1, len(manifest["capturedRaw"]))
        self.assertEqual("Progression", manifest["capturedRaw"][0]["stockReason"])

    def test_unexpected_award_is_report_only_by_default(self):
        # THE FAIL-OPEN-SAFETY CELL for the pattern rewrite. The SAME log that reds
        # when armed must NOT red a scenario that declares no mode: the capture is
        # live now, and the L1 career scenarios trip stock milestone awards their seam
        # manifests never declared, so a default-on gate would red live-proven
        # nightlies on the strength of a regex. The award is still RECORDED
        # (report-only divergence + capturedRaw), so the calibration data an operator
        # needs to arm the gate is produced by the very runs that stay green.
        log = ("[LOG] [Parsek][INFO][Recorder] tick ut=500.0\n"
               + self.STOCK_REP_LINE + "\n")
        result, drift, tooling = self._run(self._ledger_block(), self._career_block(),
                                           log_text=log)
        self.assertEqual("PASS", result["status"])
        self.assertFalse(drift)
        self.assertFalse(tooling)
        self.assertGreaterEqual(result["reportOnly"], 1)
        with open(os.path.join(run.RESULTS_DIR, "e2e-run.manifest.json"), "r", encoding="utf-8") as fh:
            manifest = json.load(fh)
        self.assertEqual(1, len(manifest["capturedRaw"]))

    def test_report_only_drift_logged_not_red(self):
        # A per-subject science difference is REPORT-ONLY (the false positive
        # LedgerGroundTruthDiff avoids): logged, counted, never red. The hard pools
        # match the seed.
        career = self._career_block(subject_science={"crewReport@KerbinSrfLandedLaunchPad": 5.0})
        result, drift, tooling = self._run(self._ledger_block(), career)
        self.assertEqual("PASS", result["status"])   # no HARD drift
        self.assertFalse(drift)
        self.assertGreaterEqual(result["reportOnly"], 1)

    def test_malformed_seam_entry_reds_ledger(self):
        # Review SF6a / design edge 18: a seam entry with an unknown kind is a DROPPED
        # expected effect. It must RED PARSEK-FAIL(ledger), not be warn-logged and
        # dropped (a dropped expected effect can false-PASS). The save itself is clean.
        ledger = self._ledger_block(manifest=[{"kind": "not-a-real-kind", "funds": 5.0}])
        result, drift, tooling = self._run(ledger, self._career_block())
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)
        self.assertFalse(tooling)
        self.assertGreaterEqual(result["hardDivergences"], 1)

    def test_unfillable_funds_seam_entry_reds_ledger(self):
        # Review SF6a: a funds fill-from-capture seam entry with NO matching captured
        # award is un-fillable -> ambiguous rejection -> hard drift (never silently
        # dropped). Empty log = nothing to fill from.
        ledger = self._ledger_block(manifest=[
            {"ut": 500.0, "kind": "contract-complete", "funds": None, "contractGuid": "g"}])
        result, drift, tooling = self._run(ledger, self._career_block(), log_text="")
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)

    def test_funds_fill_from_capture_is_unreachable_in_the_field(self):
        # Review SF6b wired the deduped capture pool into the seam parse so a funds
        # fill-from-capture entry could resolve from a matching stock award. That
        # mechanism is now provably UNREACHABLE against a real KSP.log, and this cell
        # pins the consequence rather than manufacturing an input to hide it.
        #
        # Two facts compose: (a) fill-from-capture is legal ONLY on the funds facet
        # (science and reputation fills are rejected outright - filling a
        # state-dependent facet from the capture would destroy M-B2 leg independence,
        # see oracle.parse_manifest_entries), and (b) KSP writes no funds award line
        # at all, so the funds capture pool is always empty. A funds `null` amount
        # therefore ALWAYS fails ambiguous -> hard drift, which is the correct
        # fail-closed outcome: an un-fillable expected effect must never be silently
        # dropped. Here a genuine rep award IS captured, and it still cannot fill the
        # funds entry.
        #
        # The fill mechanism is retained, not deleted - but BE HONEST ABOUT WHAT STILL
        # GUARDS IT. The pure mechanism keeps its coverage in test_oracle.py
        # (`test_fill_from_capture_state_independent_single_match` and siblings, which
        # feed synthetic captured entries directly). What this cell no longer guards is
        # the SF6b WIRING at run.py's `captured=captured_entries`: the FAIL asserted
        # here is satisfied identically by the pre-SF6b regression (captured never
        # passed -> the same ambiguous FAIL), so dropping that kwarg would go unnoticed
        # by the whole suite. That is accepted rather than fixed, because the only way
        # to restore an end-to-end positive is to feed a funds award line KSP does not
        # emit - the exact fiction this retirement removed.
        log = ("[LOG] [Parsek][INFO][Recorder] tick ut=500.0\n"
               + self.STOCK_REP_LINE + "\n")
        ledger = self._ledger_block(manifest=[
            {"ut": 500.0, "kind": "stock-funds-award", "funds": None}])
        result, drift, tooling = self._run(ledger, self._career_block(funds=26000.0), log_text=log)
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)
        self.assertFalse(tooling)
        # The rep award was captured and recorded for audit - the failure is the
        # un-fillable funds entry, NOT an empty capture.
        with open(os.path.join(run.RESULTS_DIR, "e2e-run.manifest.json"), "r", encoding="utf-8") as fh:
            manifest = json.load(fh)
        self.assertEqual(1, len(manifest["capturedRaw"]))
        self.assertEqual("Progression", manifest["capturedRaw"][0]["stockReason"])

    def test_absent_career_block_is_tooling_invalid(self):
        # An ACTIVE ledger verifier with an ABSENT careerSave block (old/broken
        # analyzer) is INVALID(tooling), NEVER a silent pass (edge 13).
        result, drift, tooling = self._run(self._ledger_block(), None)
        self.assertEqual("INVALID", result["status"])
        self.assertEqual("tooling", result["subkind"])
        self.assertTrue(tooling)
        self.assertFalse(drift)

    def test_world_only_vessel_resource_drift_reds(self):
        # A world-only activation (no ledger block, no seed): a guid-correlated vessel
        # resource outside tolerance is a hard world mismatch -> PARSEK-FAIL(ledger).
        career = self._career_block(vessels=[
            {"pid": "v-guid-1", "persistentId": 100000, "name": "X", "type": "Ship",
             "resourceTotals": {"LiquidFuel": 40.0}}])
        world = {"vessels": {"entry": [
            {"guid": "v-guid-1", "resources": {"LiquidFuel": {"expected": 90.0, "tol": 0.1}}}]}}
        result, drift, tooling = run._run_ledger_oracle(
            None, world, career, None, "", "e2e-world", self.logger)
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)
        self.assertFalse(tooling)

    def test_world_only_vessel_resource_within_tolerance_passes(self):
        career = self._career_block(vessels=[
            {"pid": "v-guid-1", "persistentId": 100000, "name": "X", "type": "Ship",
             "resourceTotals": {"LiquidFuel": 90.05}}])
        world = {"vessels": {"entry": [
            {"guid": "v-guid-1", "resources": {"LiquidFuel": {"expected": 90.0, "tol": 0.1}}}]}}
        result, drift, tooling = run._run_ledger_oracle(
            None, world, career, None, "", "e2e-world-ok", self.logger)
        self.assertEqual("PASS", result["status"])
        self.assertFalse(drift)

    # ---- world ROSTER sub-facet (the L1 dismiss claim), through the REAL verifier ----

    @staticmethod
    def _kerbal(name, state="Available"):
        return {"name": name, "gender": "Male", "type": "Crew",
                "trait": "Pilot", "state": state}

    def _career_with_roster(self, roster, has_roster=True):
        block = self._career_block()
        block["hasRoster"] = has_roster
        block["roster"] = list(roster)
        return block

    def test_world_roster_dismissed_kerbal_still_present_reds(self):
        # The L1 shape: the spec declares the dismissed kerbal absent, the produced
        # save still carries him -> hard drift -> PARSEK-FAIL(ledger).
        career = self._career_with_roster([
            self._kerbal("Jebediah Kerman"), self._kerbal("Bill Kerman")])
        world = {"roster": {"absent": ["Bill Kerman"],
                            "present": ["Jebediah Kerman"]}}
        result, drift, tooling = run._run_ledger_oracle(
            None, world, career, None, "", "e2e-roster-red", self.logger)
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)
        self.assertFalse(tooling)

    def test_world_roster_dismissal_applied_passes(self):
        career = self._career_with_roster([
            self._kerbal("Jebediah Kerman"), self._kerbal("Bob Kerman"),
            self._kerbal("Valentina Kerman")])
        world = {"roster": {"absent": ["Bill Kerman"],
                            "present": ["Jebediah Kerman", "Bob Kerman",
                                        "Valentina Kerman"]}}
        result, drift, tooling = run._run_ledger_oracle(
            None, world, career, None, "", "e2e-roster-ok", self.logger)
        self.assertEqual("PASS", result["status"])
        self.assertFalse(drift)

    def test_world_roster_unexported_roster_reds_rather_than_greens(self):
        # An analyzer that never exported the roster (hasRoster false) must not let a
        # declared roster claim pass unverified. The run still reds - fail-closed is the
        # property under test - but it reds as INVALID(tooling), because a missing
        # analyzer export is a tooling fault, not a Parsek ledger defect.
        career = self._career_with_roster([], has_roster=False)
        world = {"roster": {"absent": ["Bill Kerman"]}}
        result, drift, tooling = run._run_ledger_oracle(
            None, world, career, None, "", "e2e-roster-unexported", self.logger)
        self.assertEqual("INVALID", result["status"])
        self.assertEqual("tooling", result["subkind"])
        self.assertNotEqual("PASS", result["status"], "must never green on a missing input")
        self.assertFalse(drift, "a missing analyzer export is not ledger drift")
        self.assertTrue(tooling)

    def test_world_roster_declared_against_empty_but_exported_roster_still_diffs(self):
        # hasRoster TRUE with an empty roster is a REAL state (a wiped roster), not a
        # tooling fault: the tooling route must not swallow it. `present` claims red.
        career = self._career_with_roster([], has_roster=True)
        world = {"roster": {"present": ["Jebediah Kerman"]}}
        result, drift, tooling = run._run_ledger_oracle(
            None, world, career, None, "", "e2e-roster-empty-exported", self.logger)
        self.assertEqual("FAIL", result["status"])
        self.assertTrue(drift)
        self.assertFalse(tooling)

    def test_world_block_without_a_roster_declaration_is_unaffected(self):
        # Every existing world declarer must be byte-unaffected by the new sub-facet.
        career = self._career_with_roster([self._kerbal("Bill Kerman")])
        world = {"vessels": {"entry": []}}
        result, drift, tooling = run._run_ledger_oracle(
            None, world, career, None, "", "e2e-roster-undeclared", self.logger)
        self.assertEqual("PASS", result["status"])
        self.assertEqual(0, result["hardDivergences"])
        self.assertEqual(0, result["reportOnly"])
        self.assertFalse(drift)


class SubprocessScopedRetrySmokeTests(unittest.TestCase):
    """M-A5.1 item 1 over the REAL run loop (fake runtime): a wedged analyzer
    subprocess is re-run once over the SAME produced save before the whole-attempt
    retry. Fails-once -> PASS in ONE boot with a logged subprocess-retry; fails-twice
    -> the whole-attempt path (a SECOND boot). Regressions guarded: a subprocess flake
    burning a fresh ~10-min boot when a cheap re-run would recover; a subprocess retry
    masking nondeterminism (both attempts' outcomes must be logged)."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-subproc-retry-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "subproc_retry_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _log_body(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_analyzer_flake_once_then_recovers_in_one_boot(self):
        spec = _make_spec(self.template, 30, 600)
        rt = FakeRuntime("pass", analyzer_fail_calls=1)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        # Recovered on the SAME attempt: PASS, ONE KSP boot, analyzer invoked TWICE.
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"], result.get("subkind")))
        self.assertEqual(1, rt.launch_count, "a subprocess flake must NOT burn a fresh boot")
        self.assertEqual(2, rt.analyzer_call_count, "the analyzer subprocess re-ran once")
        self.assertEqual("PASS", result["verifiers"]["analyzer"]["status"])
        # BOTH attempts' outcomes logged; the recovery is called out (no masked flake).
        body = self._log_body()
        self.assertIn("analyzer subprocess-retry: attempt 1 tooling fault", body)
        self.assertIn("subprocess-retry outcomes: attempt1=INVALID/tooling attempt2=PASS", body)
        self.assertIn("RECOVERED on attempt 2", body)

    def test_analyzer_flake_twice_falls_back_to_whole_attempt(self):
        # The subprocess re-run ALSO faults -> the unchanged whole-attempt retry fires a
        # SECOND boot; attempt 2's analyzer (3rd call) is clean -> PASS(flakedThenPassed).
        spec = _make_spec(self.template, 30, 600)
        rt = FakeRuntime("pass", analyzer_fail_calls=2)
        terminal = run._run_scenario_with_retry(spec, self.instance, self.tmp, rt, self.logger)
        self.assertEqual(hlib.VERDICT_PASS, terminal["verdict"])
        self.assertEqual("flakedThenPassed", terminal.get("note"))
        self.assertEqual(2, rt.launch_count, "two subprocess faults must fall back to a whole-attempt boot")
        self.assertEqual(3, rt.analyzer_call_count,
                         "2 in-attempt analyzer calls (attempt1) + 1 (attempt2)")
        body = self._log_body()
        self.assertIn("attempt 2 ALSO tooling", body)
        self.assertIn("retry scenario=SMOKE-fake attempt=2", body)

    def test_recovered_flake_is_auditable_and_accrues_in_the_flake_ledger(self):
        """SF1: a subprocess-recovered flake writes ONE PASS result JSON. That JSON must
        (a) carry the self-contained verifiers.subprocessRetry detail so the recovery is
        durably auditable (NIT 1), and (b) accrue toward the scenario's flake numerator
        so a chronically-wedging tool reaches quarantine -- exactly like a whole-attempt
        flakedThenPassed. Fails if the recovery is silently dropped from either."""
        spec = _make_spec(self.template, 30, 600)
        rt = FakeRuntime("pass", analyzer_fail_calls=1)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        # (a) Durably auditable: the subprocessRetry detail is in the result JSON.
        retries = result["verifiers"]["subprocessRetry"]
        self.assertEqual(1, len(retries))
        self.assertEqual("analyzer", retries[0]["stage"])
        self.assertTrue(retries[0]["retried"])
        self.assertTrue(retries[0]["recovered"])
        self.assertEqual("INVALID/tooling", retries[0]["attempt1"])
        self.assertEqual("PASS", retries[0]["attempt2"])
        # (b) The flake ledger accrues it: refresh over the produced result JSON gives
        # the scenario a nonzero numerator (PASS + synthetic INVALID).
        # Through the injected coverage seam, so the COMMITTED
        # coverage/duration.json this refresh also writes is never touched.
        cov = os.path.join(self.tmp, "coverage")
        run.refresh_coverage_and_flake([spec], {"schema": 1}, self.logger,
                                       coverage_dir=cov)
        with open(os.path.join(cov, "flake.json"), "r", encoding="utf-8") as fh:
            flake = json.load(fh)
        sc = flake["scenarios"]["SMOKE-fake"]
        self.assertEqual(2, sc["total"], "PASS + synthetic INVALID from the recovered flake")
        self.assertEqual(1, sc["numerator"], "the recovered subprocess flake accrued")

    def test_triage_only_analyzer_does_not_subprocess_retry(self):
        """NIT 3: on a driver-INVALID run the analyzer runs ONCE triage-only (non-verdict).
        A wedged analyzer there must NOT trigger a subprocess re-run -- re-running over an
        already-INVALID save is pure waste. autopilot-loadfail forces the driver-INVALID;
        analyzer_fail_calls=1 would flake. Fails if the triage analyzer re-runs (call
        count > 1) or a subprocessRetry entry is recorded for a non-verdict run."""
        spec = _make_autopilot_spec(self.template, mission_budget=30, run_budget=600)
        rt = FakeRuntime("autopilot-loadfail", mission_mode="ok", venv_ok=True,
                         analyzer_fail_calls=1)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("load-failed", result["subkind"])
        # The triage analyzer ran EXACTLY ONCE (no subprocess retry burned).
        self.assertEqual(1, rt.analyzer_call_count,
                         "a triage-only analyzer over an INVALID save must not re-run")
        # No subprocessRetry entry recorded (the triage path never enters the retry seam).
        self.assertEqual([], result["verifiers"].get("subprocessRetry", []))


class DurationLedgerIoTests(unittest.TestCase):
    """The COMMITTED duration ledger's I/O contract (2026-07-26 review,
    BLOCKER-1 / MAJOR-2 / MAJOR-4).

    ``coverage/duration.json`` is the ONLY committed artifact this refresh
    writes, and ``results/`` is gitignored and per-checkout -- so a recompute
    over the local results dir replaces the whole-suite record with whatever
    this worktree happened to fly. Two things must hold on every run: the merge
    preserves scenarios this checkout never measured, and an unreadable ledger
    is never REPLACED by a partial one."""

    SCENARIO = "SMOKE-fake"

    # The COMMITTED ledger, read once as bytes. Every cell below drives the real
    # read/merge/write path over a COPY of it in a temp dir through the
    # coverage_dir / results_dir seams -- never over the tracked file
    # (HARNESS-SUITE-REWRITES-TRACKED-DURATION-JSON: a suite run that leaves it
    # modified smuggles a rewritten ledger into an unrelated commit).
    COMMITTED_LEDGER = os.path.join(run.HARNESS_ROOT, "coverage", "duration.json")

    @classmethod
    def setUpClass(cls):
        """Pin the committed ledger's bytes for the tearDownClass guard below."""
        cls._committed_digest_at_start = cls._digest_committed()

    @classmethod
    def tearDownClass(cls):
        """The hygiene guarantee, asserted mechanically: this class exercises
        the committed ledger's contract and must leave the tracked file
        byte-identical. Before the seams landed the cells wrote through
        run.COVERAGE_DIR and every suite run left it MODIFIED in git status."""
        after = cls._digest_committed()
        if after != cls._committed_digest_at_start:
            raise AssertionError(
                "DurationLedgerIoTests modified the COMMITTED %s "
                "(digest %s -> %s); the cells must drive refresh_coverage_and_flake "
                "through its coverage_dir / results_dir seams, never the module "
                "globals" % (cls.COMMITTED_LEDGER,
                             cls._committed_digest_at_start, after))

    @classmethod
    def _digest_committed(cls):
        try:
            with open(cls.COMMITTED_LEDGER, "rb") as fh:
                return hashlib.sha256(fh.read()).hexdigest()
        except OSError:
            # An absent ledger is a legitimate state (a clone that never flew);
            # the guard then pins "still absent".
            return "absent"

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-duration-")
        self.results_dir = os.path.join(self.tmp, "results")
        self.coverage_dir = os.path.join(self.tmp, "coverage")
        os.makedirs(self.results_dir, exist_ok=True)
        os.makedirs(self.coverage_dir, exist_ok=True)
        self.logger = run.HarnessLogger(
            os.path.join(self.results_dir, "duration_harness.log"))
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        self.spec = _make_spec(self.template, 30, 600)

    def tearDown(self):
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _refresh(self):
        """The one call under test, through the injected seams. No global is
        patched, so a cell that raises cannot leave a later cell pointed at a
        temp dir."""
        run.refresh_coverage_and_flake([self.spec], {"schema": 1}, self.logger,
                                       coverage_dir=self.coverage_dir,
                                       results_dir=self.results_dir)

    def _copy_committed_ledger(self):
        """Seed the temp ledger with the REAL committed bytes, so the merge runs
        against a production-shaped multi-scenario record rather than a
        hand-written stub. Returns its parsed scenario map."""
        shutil.copyfile(self.COMMITTED_LEDGER, self._path)
        return self._read_ledger()["scenarios"]

    @property
    def _path(self):
        return os.path.join(self.coverage_dir, "duration.json")

    def _write_ledger(self, text):
        with open(self._path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(text)

    def _seed_pass_result(self, wall, ended, run_id):
        result = {"schema": hlib.SCHEMA_VERSION, "runId": run_id,
                  "scenarioId": self.SCENARIO, "verdict": hlib.VERDICT_PASS,
                  "attempt": 1, "wallSeconds": wall, "startedUtc": ended,
                  "endedUtc": ended, "note": ""}
        with open(os.path.join(self.results_dir, "%s.json" % run_id), "w",
                  encoding="utf-8", newline="\n") as fh:
            fh.write(hlib.serialize_result(result))

    def _read_ledger(self):
        with open(self._path, "r", encoding="utf-8") as fh:
            return json.load(fh)

    def _log_body(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_one_scenario_checkout_does_not_wipe_the_committed_record(self):
        """BLOCKER-1, the observed live failure: a fresh worktree that flew ONE
        scenario overwrote the 24-entry committed ledger with 1 entry."""
        self._write_ledger(json.dumps({
            "schema": hlib.SCHEMA_VERSION,
            "scenarios": {
                "B11-mun-orbit": {"n": 5, "p50": 1317.0, "p95": 1319.0,
                                  "last": 1318.0, "lastVsP50": 1.001},
                "B12-minmus-orbit": {"n": 4, "p50": 627.0, "p95": 627.0,
                                     "last": 626.0, "lastVsP50": 0.998},
            }}, sort_keys=True, indent=2) + "\n")
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        scenarios = self._read_ledger()["scenarios"]
        self.assertEqual(sorted(scenarios),
                         ["B11-mun-orbit", "B12-minmus-orbit", self.SCENARIO])
        self.assertEqual(scenarios["B11-mun-orbit"]["n"], 5)
        self.assertEqual(scenarios["B12-minmus-orbit"]["p50"], 627.0)
        self.assertEqual(scenarios[self.SCENARIO]["n"], 1)

    def test_the_real_committed_ledger_merges_instead_of_being_replaced(self):
        """The same claim as the cell above, but over the REAL committed bytes
        rather than a hand-written two-entry stub: a checkout that flew ONE
        scenario must leave every measured scenario in the production ledger
        with its sample count intact. Copied into the temp coverage dir, so the
        tracked file is only ever READ."""
        before = self._copy_committed_ledger()
        if not before:
            self.skipTest("committed duration.json holds no scenarios in this clone")
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        after = self._read_ledger()["scenarios"]
        for sid, entry in before.items():
            self.assertIn(sid, after, "committed scenario %s was dropped" % sid)
            self.assertGreaterEqual(after[sid]["n"], entry["n"],
                                    "committed scenario %s lost samples" % sid)
        self.assertIn(self.SCENARIO, after, "this run's PASS did not accrue")

    def test_a_refresh_through_the_seams_leaves_the_committed_ledger_untouched(self):
        """HARNESS-SUITE-REWRITES-TRACKED-DURATION-JSON, stated directly and
        order-independently: one full refresh through the injected seams, and
        the tracked harness/coverage/duration.json is byte-identical."""
        before = self._digest_committed()
        self._copy_committed_ledger()
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        self.assertEqual(before, self._digest_committed())
        # And the temp copy DID move, so the refresh really ran.
        self.assertIn(self.SCENARIO, self._read_ledger()["scenarios"])

    def test_a_measured_scenario_accrues_instead_of_being_replaced(self):
        """MAJOR-2: the summary-only committed entry keeps its n instead of
        being recomputed down to this checkout's 1, so the regression warn
        stays armed. Then the NEXT run accrues on top of it."""
        self._write_ledger(json.dumps({
            "schema": hlib.SCHEMA_VERSION,
            "scenarios": {self.SCENARIO: {"n": 5, "p50": 1317.0, "p95": 1319.0,
                                          "last": 1318.0, "lastVsP50": 1.001}},
        }, sort_keys=True, indent=2) + "\n")
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        entry = self._read_ledger()["scenarios"][self.SCENARIO]
        self.assertEqual(entry["n"], 5)
        self.assertGreaterEqual(entry["n"], hlib.DURATION_MIN_SAMPLES)
        self.assertEqual(entry["last"], 1400.0)
        # A second run over the SAME accumulated results dir plus one new PASS.
        self._seed_pass_result(1290, "2026-07-27T10:00:00Z", "2026-07-27_1000_x")
        self._refresh()
        entry = self._read_ledger()["scenarios"][self.SCENARIO]
        self.assertEqual(entry["n"], 6)
        self.assertEqual(sorted(entry["samples"].values()), [1290.0, 1400.0])

    def test_an_unparseable_ledger_is_never_replaced_and_reds_loudly(self):
        """MAJOR-4: the recovery path must not reopen the bug it closes. A
        partial file (truncate-then-die) must leave the file UNTOUCHED and log
        an Error, not silently replace 24 scenarios with this run's one."""
        partial = '{\n  "schema": 1,\n  "scenarios": {\n    "B11-mun-orb'
        self._write_ledger(partial)
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        with open(self._path, "r", encoding="utf-8") as fh:
            self.assertEqual(fh.read(), partial)
        body = self._log_body()
        self.assertIn("[Error][Duration]", body)
        self.assertIn("SKIPPING the duration write", body)

    def test_a_future_schema_ledger_is_refused_not_overwritten(self):
        self._write_ledger(json.dumps(
            {"schema": hlib.SCHEMA_VERSION + 1, "scenarios": {}}) + "\n")
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        self.assertEqual(self._read_ledger()["schema"], hlib.SCHEMA_VERSION + 1)
        self.assertIn("failed the schema gate", self._log_body())

    def test_a_missing_ledger_is_a_legitimate_first_write(self):
        self.assertFalse(os.path.exists(self._path))
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        self.assertEqual(self._read_ledger()["scenarios"][self.SCENARIO]["n"], 1)
        self.assertNotIn("[Error][Duration]", self._log_body())

    def test_the_write_leaves_no_tmp_behind(self):
        """The write is tmp + os.replace (MAJOR-4a); a leftover .tmp would mean
        the rename never happened."""
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        self.assertFalse(os.path.exists(self._path + ".tmp"))
        self.assertTrue(os.path.isfile(self._path))

    def test_a_malformed_entry_cannot_crash_the_end_of_a_flown_suite(self):
        """MINOR-8: the ledger is committed and hand-editable, and the warn line
        formats last/p50/p95. Before the fix this raised KeyError out of
        refresh_coverage_and_flake AFTER the whole suite had flown, so
        logger.close() never ran."""
        self._write_ledger(json.dumps({
            "schema": hlib.SCHEMA_VERSION,
            "scenarios": {"X": {"n": 5, "lastVsP50": 2.0}}},
            sort_keys=True, indent=2) + "\n")
        self._seed_pass_result(1400, "2026-07-26T10:00:00Z", "2026-07-26_1000_x")
        self._refresh()
        self.assertNotIn("X", self._read_ledger()["scenarios"])


class MultiCategoryBatchSmokeTests(unittest.TestCase):
    """M-A5.1 item 2 over the REAL run loop (fake runtime): a multi-category RunTests
    emits per-category BATCH_COMPLETE lines + a category=multi:<count> aggregate. With
    the aggregate -> PASS (failed=0 means ALL categories passed); without it (per-category
    lines only) -> PARSEK-FAIL(batch-crashed), never a silent pass off a per-category
    line."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-multibatch-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "multibatch_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _multi_spec(self):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-multi"
        # Drive TWO categories: the fake KSP emits a per-category line for each + aggregate.
        for step in spec["driver"]["steps"]:
            if step.get("cmd") == "RunTests":
                step["args"]["category"] = "A,B"
        return spec

    def test_multi_category_with_aggregate_passes(self):
        rt = FakeRuntime("multipass")
        result = run.run_attempt(self._multi_spec(), self.instance, self.tmp, rt,
                                 attempt=1, prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"], result.get("subkind")))
        bc = result["verifiers"]["batchComplete"]
        self.assertEqual("PASS", bc["status"])
        self.assertTrue(bc["multi"])
        self.assertFalse(bc["aggregateMissing"])
        self.assertEqual(0, bc["failed"])
        self.assertEqual(2, bc["perCategoryCount"])

    def test_multi_category_missing_aggregate_reds_batch_crashed(self):
        rt = FakeRuntime("multinoagg")
        result = run.run_attempt(self._multi_spec(), self.instance, self.tmp, rt,
                                 attempt=1, prior_boot_crashed=False, logger=self.logger)
        # A defined fault, not a silent pass off a per-category line.
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("batch-crashed", result["subkind"])
        bc = result["verifiers"]["batchComplete"]
        self.assertEqual("FAIL", bc["status"])
        self.assertTrue(bc["aggregateMissing"])
        self.assertEqual(2, bc["perCategoryCount"])

    def test_multi_category_count_mismatch_reds_batch_crashed(self):
        # SF2: the aggregate declares multi:3 but only 2 per-category lines are present
        # (a category batch cut off). Same treatment as a missing aggregate: reds
        # batch-incomplete, never a silent pass off the mis-counted aggregate.
        rt = FakeRuntime("multimismatch")
        result = run.run_attempt(self._multi_spec(), self.instance, self.tmp, rt,
                                 attempt=1, prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("batch-crashed", result["subkind"])
        bc = result["verifiers"]["batchComplete"]
        self.assertEqual("FAIL", bc["status"])
        self.assertTrue(bc["categoryCountMismatch"])
        self.assertFalse(bc["aggregateMissing"])
        self.assertEqual(3, bc["expectedCategoryCount"])
        self.assertEqual(2, bc["perCategoryCount"])


class RepeatedBatchSmokeTests(unittest.TestCase):
    """HARNESS-GATES-ON-THE-FIRST-OF-TWO-SAME-CATEGORY-BATCHES over the REAL run loop:
    a spec driving one category twice (L13's shape) gates on BOTH batch lines. A
    failing second batch reaches the batch row's `failed`, and a second batch cut off
    before its BATCH_COMPLETE reds batch-incomplete instead of passing off the first
    line. The spec here pins only `failed=0\\b`, which the passing first line satisfies,
    so the batch row is the only gate that can see either fault."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-repeatbatch-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "repeatbatch_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _repeat_spec(self):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-repeat"
        steps = spec["driver"]["steps"]
        idx = next(i for i, s in enumerate(steps) if s.get("cmd") == "RunTests")
        steps.insert(idx + 1, copy.deepcopy(steps[idx]))
        return spec

    def _run(self, mode):
        return run.run_attempt(self._repeat_spec(), self.instance, self.tmp,
                               FakeRuntime(mode), attempt=1, prior_boot_crashed=False,
                               logger=self.logger)

    def test_two_passing_batches_pass(self):
        result = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"], result.get("subkind")))
        bc = result["verifiers"]["batchComplete"]
        self.assertEqual((2, 2, False), (bc["matchedRuns"], bc["expectedRuns"], bc["runsShort"]))

    def test_a_failing_second_batch_reaches_the_batch_row(self):
        result = self._run("repeatfail")
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("results", result["subkind"])
        self.assertEqual(1, result["verifiers"]["batchComplete"]["failed"])
        self.assertEqual(1, result["verifiers"]["testResults"]["batchFailed"])

    def test_a_cut_off_second_batch_reds_batch_incomplete(self):
        result = self._run("repeatcut")
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("batch-crashed", result["subkind"])
        bc = result["verifiers"]["batchComplete"]
        self.assertEqual("FAIL", bc["status"])
        self.assertTrue(bc["runsShort"])
        self.assertEqual((1, 2), (bc["matchedRuns"], bc["expectedRuns"]))


class SceneRoutedBootSmokeTests(unittest.TestCase):
    """R12 over the REAL run loop (fake runtime). Two things are proven here.

    THE HAPPY PATH: a spec may now drive `LoadGame scene=trackstation`,
    `SimulateStockSwitchClick` and `ExitToSpaceCenter` end to end - which before this
    wave was impossible twice over (the switch verb failed validation as RESERVED, and
    no verb could leave FLIGHT at all).

    THE NEGATIVE CONTROL, which is the load-bearing half. `scene-route-wrong` answers
    the boot OK but lands at SPACECENTER anyway, so the batch scene-skips every member:
    `total=5 passed=0 failed=0 skipped=5 ... scene=SPACECENTER`. That is B10 verbatim -
    the run that shipped at daily tier reading GREEN while executing ZERO tests. Note
    what still passes on that run: exit 0, a clean analyzer, log-validate, and the
    batchComplete verifier itself (`failed=0` is TRUE of an all-skipped batch). The ONLY
    thing standing between a silently-wrong-scene boot and a green run is the
    anti-vacuity WHOLE-tally pin naming the scene. The A/B is the same spec against two
    fake modes, so a PASS under `pass` and a PARSEK-FAIL under `scene-route-wrong` prove
    the pin is what did it, not some unrelated redness."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-sceneroute-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "sceneroute_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _ts_spec(self):
        """A TRACKSTATION-routed batch spec pinned the anti-vacuity way: the WHOLE
        tally, scene token included."""
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-scene-ts"
        for step in spec["driver"]["steps"]:
            if step.get("cmd") == "LoadGame":
                step["args"]["scene"] = "trackstation"
            elif step.get("cmd") == "RunTests":
                step["args"]["category"] = "TrackingStation"
        spec["expectations"]["logContracts"]["required"] = [
            "BATCH_COMPLETE v1 total=5 passed=5 failed=0 skipped=0 "
            "category=TrackingStation scene=TRACKSTATION"]
        return spec

    def _switch_and_exit_spec(self):
        """Both R12 verbs as ordinary steps, no batch: record, drive a stock-click
        switch, then exit to the Space Center (the v1 CL-1 shape)."""
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-switch-exit"
        spec["driver"]["steps"] = [
            {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
             "expect": "OK", "budget": 30},
            {"cmd": "SetSetting", "args": {"name": "autoMerge", "value": "true"},
             "expect": "OK"},
            {"cmd": "StartRecording", "expect": "OK"},
            # NOTE the RAW vessel name. run.py's encode_value percent-encodes every arg
            # on the way out, so a spec that pre-encodes gets DOUBLE-encoded
            # (`Test%2520Craft`) and the seam resolves a vessel literally named
            # "Test%20Craft", which does not exist -> target-not-found. The M-A2 doc's
            # "(percent-encoded)" describes the WIRE token, not the TOML value.
            {"cmd": "SimulateStockSwitchClick",
             "args": {"site": "map", "vessel": "Test Craft"}, "expect": "OK"},
            {"cmd": "ExitToSpaceCenter", "expect": "OK", "budget": 120},
            {"cmd": "FlushAndQuit", "expect": "OK"},
        ]
        # No RunTests step, so the required pin must not name BATCH_COMPLETE (the
        # batch-owner rule rejects a spec that demands one with nobody to own it).
        spec["expectations"]["logContracts"]["required"] = ["armed session=fake"]
        return spec

    def _run(self, spec, mode):
        rt = FakeRuntime(mode)
        return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def _commands_written(self):
        path = os.path.join(self.instance, "parsek-test-commands.txt")
        with open(path, "r", encoding="utf-8") as fh:
            return [l.strip() for l in fh if l.strip()]

    # ---- happy paths -----------------------------------------------------

    def test_scene_routed_boot_passes_when_the_route_takes(self):
        result = self._run(self._ts_spec(), "pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"],
                                                         result.get("subkind")))
        self.assertEqual("PASS", result["verifiers"]["expectations"]["status"])
        # The arg actually reached the wire in the seam's lowercase spelling. A
        # `scene=Trackstation` would be a typed REJECTED, and validate_spec now refuses
        # it pre-launch, but this pins that run.py forwards the arg at all.
        load = next(l for l in self._commands_written() if "cmd=LoadGame" in l)
        self.assertIn("scene=trackstation", load)

    def test_both_new_verbs_drive_end_to_end(self):
        result = self._run(self._switch_and_exit_spec(), "pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"],
                                                         result.get("subkind")))
        self.assertTrue(result["driver"]["allExpectedMet"])
        self.assertEqual(["LoadGame", "SetSetting", "StartRecording",
                          "SimulateStockSwitchClick", "ExitToSpaceCenter", "FlushAndQuit"],
                         [s["cmd"] for s in result["driver"]["steps"]])
        self.assertTrue(all(s["met"] for s in result["driver"]["steps"]))
        lines = self._commands_written()
        click = next(l for l in lines if "cmd=SimulateStockSwitchClick" in l)
        self.assertIn("site=map", click)
        # THE SPEC-AUTHORING TRAP, pinned. `vessel=` is the arg that exists because live
        # pids are not spec-addressable, so it is the one R12 arg a TOML routinely gives
        # a value with a SPACE in it. run.py encodes on the way out, so the raw name
        # above becomes exactly one whitespace-delimited wire token - and a spec that
        # pre-encodes would ship `Test%2520Craft` and be refused target-not-found for a
        # vessel it named correctly.
        self.assertIn("vessel=Test%20Craft", click)
        self.assertNotIn("%25", click)
        self.assertTrue(any("cmd=ExitToSpaceCenter" in l for l in lines))

    # ---- the negative control -------------------------------------------

    def test_wrong_scene_boot_reds_instead_of_reading_green(self):
        result = self._run(self._ts_spec(), "scene-route-wrong")
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"],
                         "a silently-wrong-scene boot must RED; got %s (%s)"
                         % (result["verdict"], result.get("subkind")))
        self.assertEqual("expectation", result["subkind"])
        self.assertEqual("FAIL", result["verifiers"]["expectations"]["status"])

    def test_the_wrong_scene_run_is_green_on_every_channel_but_the_tally_pin(self):
        """Why the WHOLE-tally pin is not optional ceremony. On the same run above,
        every cheap signal reads clean: the driver met every step (the seam answered OK
        - it BELIEVES it booted), batchComplete PASSes because `failed=0` is true of a
        batch that ran nothing, the analyzer is RED=0, log-validate passes and KSP
        exited 0. Delete the scene token from the pin and this run reports PASS."""
        result = self._run(self._ts_spec(), "scene-route-wrong")
        v = result["verifiers"]
        self.assertTrue(result["driver"]["allExpectedMet"])
        self.assertEqual("PASS", v["driverValidity"]["status"])
        self.assertEqual("PASS", v["batchComplete"]["status"])
        self.assertEqual(0, v["batchComplete"]["failed"])
        self.assertEqual("PASS", v["analyzer"]["status"])
        self.assertEqual("PASS", v["logValidate"]["status"])
        self.assertEqual(0, result["kspExit"]["code"])
        # ... and the one that did the work.
        self.assertEqual("FAIL", v["expectations"]["status"])

    def test_a_failed_zero_only_pin_would_have_passed_the_wrong_scene_boot(self):
        """The B10 regression itself, reproduced. The contract this design doc's own
        example once recommended - `BATCH_COMPLETE v1 .* failed=0\\b` - matches
        `total=5 passed=0 failed=0 skipped=5` exactly as well as five passes. Kept as an
        executable statement of WHY the anti-vacuity rule exists: this cell asserts the
        weak pin reads GREEN on a run that executed zero tests."""
        spec = self._ts_spec()
        spec["id"] = "SMOKE-scene-ts-weakpin"
        spec["expectations"]["logContracts"]["required"] = [
            "BATCH_COMPLETE v1 .* failed=0\\b"]
        result = self._run(spec, "scene-route-wrong")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "the weak pin is expected to MISS this fault -- if it now "
                         "catches it, the anti-vacuity rationale has changed and this "
                         "cell should be rewritten, not deleted")


def _clean_ledger_facts():
    """A clean driver-valid facts pair (mirrors test_hlib's _clean_pass_facts) with
    every verifier PASS, so a single toggled verifier flag drives the verdict."""
    driver = {"spec_valid": True, "admission_ok": True, "instance_lock_ok": True,
              "instance_busy": False, "boot_crashed": False, "boot_crash_repeated": False,
              "batch_crashed": False, "valid": True, "stage_subkind": ""}
    verifiers = {"killed": False, "batch_expected": False, "batch_present": True,
                 "analyzer": hlib.AnalyzerVerdict("PASS", "", None),
                 "log_validate_failed": False, "results_failed": False,
                 "results_mismatch": False, "anomaly_hit": False,
                 "expectation_mismatch": False, "ledger_drift": False}
    return driver, verifiers


class SettingsSidecarResetSmokeTests(unittest.TestCase):
    """The tracer-leak fix (shell half), driven through the REAL run.run_attempt
    over the fake-KSP seam.

    THE INCIDENT. `SetSetting mapRenderTracing=true` does not only touch the live
    per-save GameParameters: it is one of the eight settings Parsek ALSO persists
    to the instance-wide GameData/Parsek/PluginData/settings.cfg, and Parsek
    applies that sidecar OVER every save it loads. So after S1.4 ran once, the
    automation instance's sidecar held `mapRenderTracing = True` and EVERY later
    run - including two 2,000+ second landing flights - paid the per-frame
    map/TS render tracer cost and was gated by an anomaly sweep it never
    declared. These cells assert on the FILE, the only place that proves the
    instance was left clean.
    """

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-sidecar-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "gloops-airshow")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "sidecar_harness.log"))
        self.sidecar = run.settings_sidecar_path(self.instance)

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _contaminate(self, body="mapRenderTracing = True\n"):
        os.makedirs(os.path.dirname(self.sidecar), exist_ok=True)
        with open(self.sidecar, "w", encoding="utf-8") as fh:
            fh.write(body)

    def _read(self):
        if not os.path.isfile(self.sidecar):
            return None
        with open(self.sidecar, "r", encoding="utf-8") as fh:
            return fh.read()

    def _run(self, mode="pass", run_tests_budget=30, run_budget=600):
        spec = _make_spec(self.template, run_tests_budget, run_budget)
        rt = FakeRuntime(mode)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_stage_clears_a_leaked_tracer_before_the_game_boots(self):
        """The exact live shape: the instance carries S1.4's leaked
        `mapRenderTracing = True`. Staging must overwrite it with the baseline
        BEFORE launch, so this run does not silently inherit another scenario's
        tracer."""
        self._contaminate()
        ok, _, subkind = run.stage_fixture(
            _make_spec(self.template, 30, 600), self.instance, run.Runtime(), self.logger)
        self.assertTrue(ok, subkind)
        self.assertEqual([], hlib.settings_sidecar_tracers_on(self._read()))
        self.assertEqual(hlib.render_settings_sidecar_baseline(), self._read())

    def test_a_spec_that_asks_for_ledger_tracing_gets_it_staged_and_reverted(self):
        spec = _make_spec(self.template, 30, 600)
        spec["runtime"]["ledgerTracing"] = True
        ok, _, subkind = run.stage_fixture(spec, self.instance, run.Runtime(), self.logger)
        self.assertTrue(ok, subkind)
        self.assertEqual(["ledgerTracing"], hlib.settings_sidecar_tracers_on(self._read()))
        run.reset_settings_sidecar(self.instance, self.logger, "teardown")
        self.assertEqual(hlib.render_settings_sidecar_baseline(), self._read())

    def test_pass_run_leaves_the_instance_at_the_baseline(self):
        self._contaminate()
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual(hlib.render_settings_sidecar_baseline(), self._read())

    def test_killed_run_still_leaves_the_instance_at_the_baseline(self):
        """The robustness claim: a scenario whose KSP is process-tree-killed by the
        budget watchdog must not leave the instance contaminated. The teardown
        write lives in run_attempt's finally, which the kill path still runs."""
        self._contaminate()
        result, _ = self._run("hang", run_tests_budget=1, run_budget=2)
        self.assertEqual(hlib.VERDICT_KILLED, result["verdict"])
        self.assertEqual([], hlib.settings_sidecar_tracers_on(self._read()))

    def test_a_mid_run_setsetting_does_not_survive_the_attempt(self):
        """Simulates what the seam does during a tracer-on scenario: the sidecar is
        rewritten to True while KSP is alive. Teardown must put it back, so the
        NEXT scenario starts from the declared baseline rather than this one's."""
        spec = _make_spec(self.template, 30, 600)
        rt = FakeRuntime("pass")
        real_launch = rt.launch

        def launch_then_contaminate(exe, args, env, cwd):
            proc = real_launch(exe, args, env, cwd)
            self._contaminate("mapRenderTracing = True\nledgerTracing = True\n")
            return proc

        rt.launch = launch_then_contaminate
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual([], hlib.settings_sidecar_tracers_on(self._read()),
                         "a scenario's own SetSetting must not outlive its attempt")

    def test_the_clearing_is_named_in_the_harness_log(self):
        """A silent clobber would hide the leak instead of surfacing it; the stage
        line must name which tracer it found switched on."""
        self._contaminate()
        self._run("pass")
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("settings-sidecar baseline written phase=stage", body)
        self.assertIn("cleared leaked: mapRenderTracing", body)
        self.assertIn("settings-sidecar baseline written phase=teardown", body)

    def test_baseline_leaves_the_other_tracked_settings_unset(self):
        """Only the four tracer flags (OFF) and the readable-mirror flag (ON) are
        pinned. Writing any other sidecar-tracked setting would override the
        fixture's own GameParameters for every save on the instance - the same bug
        in a different key."""
        self._run("pass")
        values = hlib.parse_settings_sidecar(self._read())
        self.assertEqual(
            sorted(hlib.TRACER_SETTING_KEYS + hlib.PINNED_ON_SETTING_KEYS), sorted(values))


class AlwaysCollectAndContactSheetSmokeTests(unittest.TestCase):
    """V3 (design-testing-unified section 6): the light UNCONDITIONAL artifact
    step + the contact sheet, driven through run.run_attempt over the fake KSP.

    The whole point of V3 is that a GREEN run leaves something a human can look
    at, so the load-bearing cells here run mode="pass": before this change a
    PASS ran no collect-logs and its KSP.log died with the next boot."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-v3-smoke-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "smoke_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, mode="pass", run_tests_budget=30, run_budget=600,
             render_manifest_text=None):
        spec = _make_spec(self.template, run_tests_budget, run_budget)
        rt = FakeRuntime(mode, render_manifest_text=render_manifest_text)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def test_pass_run_collects_artifacts_and_writes_the_sheet(self):
        """A PASS must leave: results/<runId>_shots/KSP.log, the per-run contact
        HTML, and results/index.html - while collect-logs stays non-PASS-only."""
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        # collect-logs untouched: still not run on a PASS.
        self.assertFalse(result["collectLogs"]["ran"])
        # the always-collect step ran and copied the log.
        art = result["artifacts"]
        self.assertTrue(art["ran"])
        self.assertTrue(art["kspLog"])
        self.assertFalse(art["kspLogTruncated"])
        shots = os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"])
        self.assertTrue(os.path.isfile(os.path.join(shots, "KSP.log")))
        # the contact sheet + index landed.
        sheet = os.path.join(run.RESULTS_DIR, "%s_contact.html" % result["runId"])
        self.assertTrue(os.path.isfile(sheet))
        self.assertTrue(os.path.isfile(os.path.join(run.RESULTS_DIR, "index.html")))
        with open(sheet, "r", encoding="utf-8") as fh:
            page = fh.read()
        # numbers next to pictures: the batch tally + the verifier rows are ON the page.
        self.assertIn("BATCH_COMPLETE v1 total=5", page)
        self.assertIn("analyzer", page)
        # ... and the artifacts block round-trips into the durable result JSON
        # (additive key; schema unchanged).
        with open(os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            persisted = json.load(fh)
        self.assertTrue(persisted["artifacts"]["kspLog"])
        self.assertEqual(hlib.SCHEMA_VERSION, persisted["schema"])

    def test_pass_run_copies_the_render_manifest_into_the_shots_dir(self):
        """M-A7: a PASS runs no collect-logs and the next boot overwrites the KSP
        root, so without this leg a green run's manifest - the ONE artifact a
        report-only composition row exists to produce - dies with that boot. The
        key is ADDITIVE and False when no manifest was produced."""
        # Baseline: no manifest produced -> the flag reads False, not absent.
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertFalse(result["artifacts"]["renderManifest"])

        # With one produced, it rides into results/<runId>_shots/ verbatim. It is
        # dropped at LAUNCH, after the stage rotation, because that is where a
        # real export lands - a pre-stage drop would be rotated away.
        result, _ = self._run("pass", render_manifest_text=_RENDER_MANIFEST_TEXT)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertTrue(result["artifacts"]["renderManifest"])
        copied = os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"],
                              run.RENDER_MANIFEST_FILENAME)
        self.assertTrue(os.path.isfile(copied))
        with open(copied, "r", encoding="utf-8") as fh:
            self.assertEqual(_RENDER_MANIFEST_TEXT, fh.read())
        # No tmp file left behind by the tmp+rename write.
        self.assertFalse(os.path.isfile(copied + ".harness-tmp"))
        # ... and the flag round-trips into the durable result JSON.
        with open(os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            self.assertTrue(json.load(fh)["artifacts"]["renderManifest"])

    def test_the_spec_key_arms_the_ghost_samples_and_their_file_is_kept(self):
        result, rt = self._run("pass")
        self.assertNotIn(hlib.GHOST_SAMPLES_ENV, rt.last_launch_env)
        self.assertFalse(result["artifacts"]["ghostSamples"])
        # What an older run left must not be the start of this one's: the sampler appends.
        old = os.path.join(self.instance, hlib.GHOST_SAMPLES_FILENAME)
        with open(old, "w", encoding="utf-8") as fh:
            fh.write("old\n")
        spec = _make_spec(self.template, 30, 600)
        spec["runtime"]["ghostSamples"] = "all"
        rt = FakeRuntime("pass", ghost_samples_text='{"k":"meta"}\n')
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual("all", rt.last_launch_env.get(hlib.GHOST_SAMPLES_ENV))
        self.assertTrue(result["artifacts"]["ghostSamples"])
        with open(os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"],
                               hlib.GHOST_SAMPLES_FILENAME), encoding="utf-8") as fh:
            self.assertEqual('{"k":"meta"}\n', fh.read())

    def test_render_manifest_copy_is_bounded(self):
        """The copy is byte-bounded like the KSP.log leg: an oversize export keeps
        a HEAD slice with an explicit marker rather than busting the cap."""
        orig = run.ARTIFACT_RENDER_MANIFEST_CAP_BYTES
        run.ARTIFACT_RENDER_MANIFEST_CAP_BYTES = 128
        try:
            result, _ = self._run("pass",
                                  render_manifest_text=_RENDER_MANIFEST_TEXT)
            copied = os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"],
                                  run.RENDER_MANIFEST_FILENAME)
            with open(copied, "r", encoding="utf-8") as fh:
                body = fh.read()
        finally:
            run.ARTIFACT_RENDER_MANIFEST_CAP_BYTES = orig
        self.assertIn("TRUNCATED at the 128-byte cap", body)
        self.assertTrue(body.startswith("RENDER_MANIFEST"))
        self.assertLess(len(body), len(_RENDER_MANIFEST_TEXT) + 200)

    def test_killed_run_still_collects_artifacts(self):
        """The unconditional step is unconditional: a budget-killed run's shots
        dir must still hold the KSP.log (the heavy collect-logs also ran, as
        before)."""
        result, _ = self._run("hang", run_tests_budget=1, run_budget=2)
        self.assertEqual(hlib.VERDICT_KILLED, result["verdict"])
        self.assertTrue(result["collectLogs"]["ran"])
        self.assertTrue(result["artifacts"]["kspLog"])
        shots = os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"])
        self.assertTrue(os.path.isfile(os.path.join(shots, "KSP.log")))
        self.assertTrue(os.path.isfile(
            os.path.join(run.RESULTS_DIR, "%s_contact.html" % result["runId"])))

    def test_run_window_screenshot_is_copied_and_prior_run_one_is_not(self):
        """The Screenshots dir accumulates across runs; only files stamped inside
        this run's wall-clock window ride into the shots dir."""
        shots_src = os.path.join(self.instance, "Screenshots")
        os.makedirs(shots_src, exist_ok=True)
        now = time.time()
        fresh = os.path.join(shots_src, "fresh.png")
        stale = os.path.join(shots_src, "stale.png")
        for p in (fresh, stale):
            with open(p, "wb") as fh:
                fh.write(b"\x89PNG fake")
        # fresh: mtime in the future (inside the run window); stale: an hour ago.
        os.utime(fresh, (now + 3600, now + 3600))
        os.utime(stale, (now - 3600, now - 3600))

        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual(1, result["artifacts"]["screenshots"])
        shots_dst = os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"])
        self.assertTrue(os.path.isfile(os.path.join(shots_dst, "fresh.png")))
        self.assertFalse(os.path.isfile(os.path.join(shots_dst, "stale.png")))
        # the copied capture is referenced from the sheet's image grid.
        with open(os.path.join(run.RESULTS_DIR, "%s_contact.html" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            self.assertIn("fresh.png", fh.read())

    def test_verdict_is_durable_before_the_artifact_copy_and_summary_not_doubled(self):
        """Review MINOR 4: the result JSON is written (with a placeholder
        artifacts block) BEFORE the possibly-slow artifact copy, then enriched
        and re-written with append_summary=False -- so a kill inside the copy
        cannot cost the verdict, and the rolling summary gets exactly ONE line."""
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        with open(os.path.join(run.RESULTS_DIR, "summary.txt"), "r", encoding="utf-8") as fh:
            lines = [l for l in fh.read().splitlines() if "SMOKE-fake" in l]
        self.assertEqual(1, len(lines), "the enrichment re-write must not double the summary")

    def test_truncated_log_copy_is_bounded_and_marked(self):
        """Review MINOR 3 + 5 (CONFIRMED by the reviewer's repro): the streaming
        head+tail copy itself, driven with call-time-rebound caps. The tail leg
        must be BYTE-BOUNDED (the source can grow between the size snapshot and
        the copy) and the marker must sit between the exact head and tail."""
        body = bytes(range(256)) * 4  # 1024 distinct-ish bytes
        with open(os.path.join(self.instance, "KSP.log"), "wb") as fh:
            fh.write(body)
        orig = (hlib.ARTIFACT_LOG_CAP_BYTES, hlib.ARTIFACT_LOG_HEAD_BYTES,
                hlib.ARTIFACT_LOG_TAIL_BYTES)
        try:
            hlib.ARTIFACT_LOG_CAP_BYTES = 200
            hlib.ARTIFACT_LOG_HEAD_BYTES = 50
            hlib.ARTIFACT_LOG_TAIL_BYTES = 150
            art = run._collect_run_artifacts("trunc-run", self.instance,
                                             time.time(), self.logger)
        finally:
            (hlib.ARTIFACT_LOG_CAP_BYTES, hlib.ARTIFACT_LOG_HEAD_BYTES,
             hlib.ARTIFACT_LOG_TAIL_BYTES) = orig
        self.assertTrue(art["kspLog"])
        self.assertTrue(art["kspLogTruncated"])
        dst = os.path.join(run.RESULTS_DIR, "trunc-run_shots", "KSP.log")
        with open(dst, "rb") as fh:
            data = fh.read()
        marker_at = data.find(b"[harness-artifact] KSP.log TRUNCATED")
        self.assertGreater(marker_at, 0)
        self.assertTrue(data.startswith(body[:50]), "head must be the first 50 source bytes")
        self.assertTrue(data.endswith(body[-150:]), "tail must be the last 150 source bytes")
        # bounded: head + tail + one marker line, nothing more.
        self.assertLess(len(data), 200 + 200, "payload must stay ~cap + marker")

    def test_tail_copy_stays_bounded_when_the_log_grows_mid_copy(self):
        """The reviewer's growth repro: getsize snapshots 500, the file is
        really 4000 (a not-fully-reaped KSP child kept appending). The tail leg
        must copy plan.tail_bytes and STOP, not stream to EOF."""
        with open(os.path.join(self.instance, "KSP.log"), "wb") as fh:
            fh.write(b"x" * 4000)
        orig = (hlib.ARTIFACT_LOG_CAP_BYTES, hlib.ARTIFACT_LOG_HEAD_BYTES,
                hlib.ARTIFACT_LOG_TAIL_BYTES)
        orig_getsize = os.path.getsize
        try:
            hlib.ARTIFACT_LOG_CAP_BYTES = 200
            hlib.ARTIFACT_LOG_HEAD_BYTES = 50
            hlib.ARTIFACT_LOG_TAIL_BYTES = 150
            os.path.getsize = lambda p, _o=orig_getsize: (
                500 if os.path.basename(str(p)) == "KSP.log" else _o(p))
            art = run._collect_run_artifacts("grow-run", self.instance,
                                             time.time(), self.logger)
        finally:
            os.path.getsize = orig_getsize
            (hlib.ARTIFACT_LOG_CAP_BYTES, hlib.ARTIFACT_LOG_HEAD_BYTES,
             hlib.ARTIFACT_LOG_TAIL_BYTES) = orig
        self.assertTrue(art["kspLogTruncated"])
        dst = os.path.join(run.RESULTS_DIR, "grow-run_shots", "KSP.log")
        self.assertLess(os.path.getsize(dst), 200 + 400,
                        "a mid-copy grown source must not bust the cap")
        # Review NEW-2: the kept tail slice was computed from the STALE size
        # snapshot, so it is NOT the real end of the log -- the artifact must
        # say so instead of letting a reader trust mid-log spam as the
        # teardown/BATCH_COMPLETE tail.
        with open(dst, "rb") as fh:
            self.assertIn(b"[harness-artifact] KSP.log GREW during the copy", fh.read())

    def test_artifact_failure_never_changes_the_verdict(self):
        """The OTHER half of the verdict-neutrality contract (review MINOR 5):
        a crash inside _collect_run_artifacts is a Warn, never a verdict
        change."""
        orig = hlib.plan_artifact_log_copy
        hlib.plan_artifact_log_copy = _raise_artifact_boom
        try:
            result, _ = self._run("pass")
        finally:
            hlib.plan_artifact_log_copy = orig
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertFalse(result["artifacts"]["kspLog"])
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("artifact collection FAILED", body)
        self.assertIn("verdict unaffected", body)

    def test_retention_prunes_old_shots_dirs_but_never_the_current_run(self):
        """Review MAJOR 1: results/ is gitignored and nothing else prunes it;
        the retention pass must bound *_shots growth, oldest first, protecting
        the run that just collected."""
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        now = time.time()
        for i, name in enumerate(["old1_shots", "old2_shots", "old3_shots"]):
            d = os.path.join(run.RESULTS_DIR, name)
            os.makedirs(d, exist_ok=True)
            with open(os.path.join(d, "KSP.log"), "w") as fh:
                fh.write("x" * 10)
            os.utime(d, (now - 3600 + i, now - 3600 + i))
        orig_keep = hlib.ARTIFACT_SHOTS_KEEP_DIRS
        try:
            hlib.ARTIFACT_SHOTS_KEEP_DIRS = 2
            result, _ = self._run("pass")
        finally:
            hlib.ARTIFACT_SHOTS_KEEP_DIRS = orig_keep
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        current = os.path.join(run.RESULTS_DIR, "%s_shots" % result["runId"])
        self.assertTrue(os.path.isdir(current), "the current run's dir must survive")
        survivors = sorted(n for n in os.listdir(run.RESULTS_DIR) if n.endswith("_shots"))
        self.assertEqual(2, len(survivors), "keep=2: current + the newest old dir")
        self.assertNotIn("old1_shots", survivors)
        self.assertNotIn("old2_shots", survivors)
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            self.assertIn("retention pruned", fh.read())

    def test_retention_still_runs_when_the_artifact_copy_fails(self):
        """Review NEW-5: a full disk FAILS the copy, and that is exactly when
        pruning matters most -- the retention pass lives in its own try so a
        copy exception cannot skip it."""
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        now = time.time()
        for i, name in enumerate(["stale1_shots", "stale2_shots", "stale3_shots"]):
            d = os.path.join(run.RESULTS_DIR, name)
            os.makedirs(d, exist_ok=True)
            with open(os.path.join(d, "KSP.log"), "w") as fh:
                fh.write("x" * 10)
            os.utime(d, (now - 3600 + i, now - 3600 + i))
        with open(os.path.join(self.instance, "KSP.log"), "w") as fh:
            fh.write("boot\n")
        orig_plan = hlib.plan_artifact_log_copy
        orig_keep = hlib.ARTIFACT_SHOTS_KEEP_DIRS
        hlib.plan_artifact_log_copy = _raise_artifact_boom
        try:
            hlib.ARTIFACT_SHOTS_KEEP_DIRS = 2
            art = run._collect_run_artifacts("diskfull-run", self.instance,
                                             time.time(), self.logger)
        finally:
            hlib.plan_artifact_log_copy = orig_plan
            hlib.ARTIFACT_SHOTS_KEEP_DIRS = orig_keep
        self.assertFalse(art["kspLog"], "the copy did fail")
        survivors = sorted(n for n in os.listdir(run.RESULTS_DIR) if n.endswith("_shots"))
        self.assertEqual(["diskfull-run_shots", "stale3_shots"], survivors,
                         "retention must prune despite the failed copy, protecting the current run")

    def test_contact_sheet_module_loads_by_path_without_syspath(self):
        """Review NIT 11: the tool loads by file path, no sys.path mutation, and
        an already-imported module (what the monkeypatch cells rely on) is
        reused so the patch and run.py see the SAME object."""
        saved_module = sys.modules.pop("contact_sheet", None)
        saved_cache = run._contact_sheet_module
        run._contact_sheet_module = None
        path_before = list(sys.path)
        try:
            mod = run._load_contact_sheet_module()
            self.assertTrue(callable(mod.generate_run_sheet))
            self.assertEqual(path_before, sys.path, "loading must not touch sys.path")
            self.assertIs(mod, run._load_contact_sheet_module(), "cached on repeat")
        finally:
            run._contact_sheet_module = saved_cache
            if saved_module is not None:
                sys.modules["contact_sheet"] = saved_module
            else:
                sys.modules.pop("contact_sheet", None)

    def test_sheet_failure_never_changes_the_verdict(self):
        """The V3 verdict-neutrality contract: a contact-sheet crash is a Warn in
        the harness log and NOTHING else - the attempt's verdict, result JSON,
        and collect behavior are untouched."""
        tools_dir = os.path.join(HARNESS_ROOT, "tools")
        if tools_dir not in sys.path:
            sys.path.insert(0, tools_dir)
        import contact_sheet
        orig = contact_sheet.generate_run_sheet
        contact_sheet.generate_run_sheet = _raise_sheet_boom
        try:
            result, _ = self._run("pass")
        finally:
            contact_sheet.generate_run_sheet = orig
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertTrue(os.path.isfile(
            os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"])))
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("contact-sheet generation FAILED", body)
        self.assertIn("verdict unaffected", body)


def _raise_sheet_boom(results_dir, run_id):
    raise RuntimeError("boom (injected sheet failure)")


def _raise_artifact_boom(*args, **kwargs):
    raise RuntimeError("boom (injected artifact failure)")


def _copytree_boom_into_results(dst_prefix, real_copytree):
    """A copytree that fails ONLY for a destination under results/, so the
    injected fault hits the save snapshot and leaves fixture staging alone.

    It lands ONE FILE in the destination before raising, which is the whole
    point: the real shutil.copytree fails PART WAY through too, and a fault that
    raised before any byte moved would leave nothing behind whether the code
    copied into a tmp name or straight into results/<runId>_save/. With a
    half-written destination, the cell that asserts no <runId>_save dir survives
    a failed copy can only pass under tmp+rename -- mutation-checked by pointing
    _snapshot_produced_save's copytree at the final dir and watching it red."""
    def _copytree(src, dst, *args, **kwargs):
        if os.path.abspath(dst).startswith(os.path.abspath(dst_prefix)):
            os.makedirs(dst, exist_ok=True)
            with open(os.path.join(dst, "persistent.sfs"), "w",
                      encoding="utf-8") as fh:
                fh.write("half-written by the injected fault\n")
            raise OSError("boom (injected save-snapshot copy failure)")
        return real_copytree(src, dst, *args, **kwargs)
    return _copytree


class ProducedSaveSnapshotSmokeTests(unittest.TestCase):
    """HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN, driven over the fake KSP.

    The produced save lives at <instance>/saves/<saveTemplate leaf> and staging
    rmtree's it, so a sibling run sharing the leaf destroys a finished run's
    output seconds after the machine lock is released. run.py now copies it into
    results/<runId>_save/ inside the lock. These cells assert the copy happened
    with the staged save's files in it, that the result JSON carries the block,
    that a copy failure leaves the verdict alone, that retention removes only
    *_save dirs of the SAME scenario, and that the stale-tmp sweep reaps a
    mid-copy orphan while sparing the current run's own tmp dir."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-savesnap-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(os.path.join(self.template, "Parsek", "Recordings"), exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        # A sidecar under Parsek/, so the cells prove the WHOLE save directory
        # is copied and not just persistent.sfs -- the Parsek/ tree IS the
        # harvest payload. Deliberately NOT a .prec: the smoke spec pins
        # recordings.count to 0, and this cell is about the copy, not the count.
        with open(os.path.join(self.template, "Parsek", "Recordings",
                               "seed.txt"), "w") as fh:
            fh.write("sidecar\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "savesnap_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, mode="pass", spec=None):
        spec = spec if spec is not None else _make_spec(self.template, 30, 600)
        rt = FakeRuntime(mode)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def _snap_dir(self, result):
        return os.path.join(run.RESULTS_DIR,
                            "%s%s" % (result["runId"], run.SAVE_SNAPSHOT_DIR_SUFFIX))

    def _log_body(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_pass_run_owns_a_copy_of_its_produced_save(self):
        """The fix itself: after the run, results/<runId>_save/ holds the staged
        save's files -- persistent.sfs AND the Parsek/ sidecar tree -- so a
        sibling's staging rmtree can no longer take the harvest source away."""
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        snap = result["snapshot"]
        self.assertTrue(snap["ran"], "reason=%s" % snap["reason"])
        self.assertTrue(snap["reason"].startswith("every-verdict-default"))
        d = self._snap_dir(result)
        self.assertEqual(os.path.basename(d), snap["path"])
        self.assertTrue(os.path.isfile(os.path.join(d, "persistent.sfs")))
        self.assertTrue(os.path.isfile(os.path.join(d, "Parsek", "Recordings",
                                                    "seed.txt")))
        self.assertGreater(snap["files"], 1)
        self.assertGreater(snap["bytes"], 0)
        # The snapshot is a COPY: the instance save is still there for anything
        # that resolves it by leaf (and is still the thing a sibling clobbers).
        self.assertTrue(os.path.isfile(
            os.path.join(self.instance, "saves", "fresh-career", "persistent.sfs")))
        self.assertIn("result=copied", self._log_body())
        # ... and the block round-trips into the durable result JSON.
        with open(os.path.join(run.RESULTS_DIR, "%s.json" % result["runId"]),
                  "r", encoding="utf-8") as fh:
            persisted = json.load(fh)
        self.assertEqual(snap, persisted["snapshot"])

    def test_a_parsek_fail_run_is_snapshotted_too(self):
        """A failing save is forensic evidence -- it is the only copy of the
        state that produced the failure. Nothing about the policy reads the
        verdict to decide, and this pins that."""
        spec = _make_spec(self.template, 30, 600)
        spec["expectations"]["logContracts"]["required"].append(
            "a line this run will never write")
        result, _ = self._run("pass", spec=spec)
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertTrue(result["snapshot"]["ran"],
                        "reason=%s" % result["snapshot"]["reason"])
        self.assertTrue(os.path.isdir(self._snap_dir(result)))

    def test_a_spec_opt_out_skips_the_copy_and_says_so(self):
        spec = _make_spec(self.template, 30, 600)
        spec[hlib.SAVE_SNAPSHOT_SPEC_SECTION] = {hlib.SAVE_SNAPSHOT_SPEC_KEY: False}
        result, _ = self._run("pass", spec=spec)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertFalse(result["snapshot"]["ran"])
        self.assertTrue(result["snapshot"]["reason"].startswith("spec-opt-out"))
        self.assertFalse(os.path.isdir(self._snap_dir(result)))
        self.assertIn("result=skipped", self._log_body())

    def test_a_copy_failure_never_changes_the_verdict(self):
        """Verdict-neutrality, the same contract the artifact step carries: an
        injected copytree failure degrades to a Warn with ran=False, and the
        attempt still reads PASS with no half-copied directory left behind.

        The injected fault writes a FILE into its destination and then raises
        (like the real copytree, which fails part way through), so the
        "no <runId>_save dir" assertion below is a real discriminator: a
        straight copy into the final name would leave that half-written
        directory standing and red this cell. tmp+rename is what makes it
        pass."""
        orig = shutil.copytree
        shutil.copytree = _copytree_boom_into_results(run.RESULTS_DIR, orig)
        try:
            result, _ = self._run("pass")
        finally:
            shutil.copytree = orig
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertFalse(result["snapshot"]["ran"])
        self.assertTrue(result["snapshot"]["reason"].startswith("copy-failed"))
        self.assertIsNone(result["snapshot"]["path"])
        self.assertFalse(os.path.isdir(self._snap_dir(result)),
                         "the half-written destination must not survive as the "
                         "final <runId>_save dir")
        self.assertFalse(
            os.path.isdir(self._snap_dir(result) + run.SAVE_SNAPSHOT_TMP_SUFFIX),
            "a failed copy must leave no partial directory")
        self.assertIn("[Warn][Snapshot]", self._log_body())

    def test_retention_prunes_only_same_scenario_save_dirs(self):
        """The keep window is PER SCENARIO (a global one would let a busy
        scenario evict another's only copy), it touches nothing but *_save dirs,
        and the current run's own dir is always protected."""
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        keep = hlib.SAVE_SNAPSHOT_KEEP_PER_SCENARIO
        # Older snapshots: enough of THIS scenario to overflow the window, one of
        # a DIFFERENT scenario, plus a shots dir and a result JSON as bystanders.
        mine = ["old%d_SMOKE-fake_save" % i for i in range(keep + 2)]
        for i, name in enumerate(mine + ["old0_OTHER-scenario_save"]):
            d = os.path.join(run.RESULTS_DIR, name)
            os.makedirs(d, exist_ok=True)
            with open(os.path.join(d, "persistent.sfs"), "w") as fh:
                fh.write("x")
            sid = "OTHER-scenario" if name.endswith("OTHER-scenario_save") else "SMOKE-fake"
            with open(os.path.join(run.RESULTS_DIR,
                                   "%s.json" % name[:-len(run.SAVE_SNAPSHOT_DIR_SUFFIX)]),
                      "w", encoding="utf-8") as fh:
                fh.write(json.dumps({"schema": hlib.SCHEMA_VERSION, "scenarioId": sid}))
            os.utime(d, (1000 + i, 1000 + i))
        bystander = os.path.join(run.RESULTS_DIR, "old0_SMOKE-fake_shots")
        os.makedirs(bystander, exist_ok=True)

        result, _ = self._run("pass")
        self.assertTrue(result["snapshot"]["ran"])
        survivors = sorted(n for n in os.listdir(run.RESULTS_DIR)
                           if n.endswith(run.SAVE_SNAPSHOT_DIR_SUFFIX))
        # The other scenario's single snapshot is untouched.
        self.assertIn("old0_OTHER-scenario_save", survivors)
        # This scenario keeps exactly the window, and the current run is in it.
        mine_left = [n for n in survivors if "SMOKE-fake" in n]
        self.assertEqual(keep, len(mine_left), mine_left)
        self.assertIn(os.path.basename(self._snap_dir(result)), mine_left)
        self.assertNotIn("old0_SMOKE-fake_save", mine_left, "oldest pruned first")
        # Nothing outside *_save was touched.
        self.assertTrue(os.path.isdir(bystander))
        self.assertTrue(os.path.isfile(
            os.path.join(run.RESULTS_DIR, "old0_SMOKE-fake.json")))

    def test_a_stale_tmp_dir_from_another_run_is_swept(self):
        """A run KILLED mid-copy leaves <runId>_save.harness-tmp behind: the
        per-scenario retention never sees it (it does not end in _save) and only
        a rerun of the SAME runId would overwrite it. The next run's prune pass
        sweeps it, and touches nothing else in results/."""
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        stale = os.path.join(run.RESULTS_DIR,
                             "old9_SMOKE-fake%s%s" % (run.SAVE_SNAPSHOT_DIR_SUFFIX,
                                                      run.SAVE_SNAPSHOT_TMP_SUFFIX))
        os.makedirs(stale, exist_ok=True)
        with open(os.path.join(stale, "persistent.sfs"), "w", encoding="utf-8") as fh:
            fh.write("half-written by a killed run\n")
        # Bystanders the NAME gate must never select.
        shots = os.path.join(run.RESULTS_DIR, "old9_SMOKE-fake_shots")
        os.makedirs(shots, exist_ok=True)
        shots_tmp = os.path.join(run.RESULTS_DIR,
                                 "old9_SMOKE-fake_shots%s" % run.SAVE_SNAPSHOT_TMP_SUFFIX)
        os.makedirs(shots_tmp, exist_ok=True)
        json_path = os.path.join(run.RESULTS_DIR, "old9_SMOKE-fake.json")
        with open(json_path, "w", encoding="utf-8") as fh:
            fh.write(json.dumps({"schema": hlib.SCHEMA_VERSION, "scenarioId": "SMOKE-fake"}))

        result, _ = self._run("pass")
        self.assertTrue(result["snapshot"]["ran"], result["snapshot"]["reason"])
        self.assertFalse(os.path.isdir(stale), "the orphaned tmp dir must be swept")
        self.assertIn("retention swept", self._log_body())
        self.assertIn(os.path.basename(stale), self._log_body())
        self.assertTrue(os.path.isdir(shots))
        self.assertTrue(os.path.isdir(shots_tmp),
                        "only *_save.harness-tmp is in scope")
        self.assertTrue(os.path.isfile(json_path))
        self.assertTrue(os.path.isdir(self._snap_dir(result)))

    def test_the_current_runs_own_tmp_dir_is_never_swept(self):
        """The pass can run while THIS run's copy is still being written (the
        failure branch reaches it), so the current run's tmp name is protected
        unconditionally. Driven against the prune pass directly, which is the
        only way to hold a mid-copy tmp dir still."""
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        protect = "now_SMOKE-fake%s" % run.SAVE_SNAPSHOT_DIR_SUFFIX
        mine_tmp = os.path.join(run.RESULTS_DIR,
                                protect + run.SAVE_SNAPSHOT_TMP_SUFFIX)
        other_tmp = os.path.join(run.RESULTS_DIR,
                                 "old9_SMOKE-fake%s%s" % (run.SAVE_SNAPSHOT_DIR_SUFFIX,
                                                          run.SAVE_SNAPSHOT_TMP_SUFFIX))
        for d in (mine_tmp, other_tmp):
            os.makedirs(d, exist_ok=True)
        run._prune_save_snapshot_dirs(protect, self.logger)
        self.assertTrue(os.path.isdir(mine_tmp),
                        "a copy in progress must never be swept out from under itself")
        self.assertFalse(os.path.isdir(other_tmp))

    def test_an_early_refusal_run_records_no_produced_save(self):
        """An admission-drift run never staged a save, so there is nothing of its
        own to preserve -- and the record says exactly that instead of ran=False
        with no reason."""
        os.remove(os.path.join(self.instance, "GameData", "Parsek",
                               "provision-manifest.json"))
        result, _ = self._run("pass")
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertFalse(result["snapshot"]["ran"])
        self.assertEqual("no-produced-save", result["snapshot"]["reason"])


class DryRunPlanVerifierEnumerationTests(unittest.TestCase):
    """--dry-run's [VERIFY] line must name the verifiers that can move the verdict.

    It was a hand-maintained string literal and it went stale: the M-C2 `saveParse`
    row shipped without being added, so on 2026-07-31 - the day S4.1 ARMED
    `gating = true` - the plan for the one gating scenario advertised a chain that
    did not include the gate. A plan that under-reports is worse than no plan: an
    operator reads it as "report-only" and mis-attributes the resulting red.

    `print_dry_run_plan` renders THREE states - armed, declared-but-report-only,
    and no-block-declared. Only two of them are reachable from the committed
    corpus: S4.1 is the sole declarer and it is now ARMED, so the middle state
    has no committed spec to pin it against. It is pinned here with a SYNTHETIC
    spec instead, and that is not a formality - declared-but-unarmed is the state
    EVERY future declarer passes through on the mandated read-report-only-then-arm
    workflow, so shipping it broken would be found by an operator rather than by
    the suite. Pinning it also makes `armed` and `declared` distinguishable: with
    committed specs alone, `if sp_armed:` and `if sp_declared:` are the same
    predicate over the corpus, and a regression advertising a merely-declared
    block as an armed gate passes every cell."""

    _SPECS = None

    @classmethod
    def _all_specs(cls):
        # Cached: this class renders a plan per committed spec, and reloading all
        # 61 TOMLs per call made the sweep parse ~3,800 files for no reason.
        if cls._SPECS is None:
            cls._SPECS = run.load_all_specs()
        return cls._SPECS

    def _render(self, spec):
        import io
        import contextlib
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            run.print_dry_run_plan([spec], lambda _p: "C:/instance",
                                   run.HarnessLogger(None))
        return next(l for l in buf.getvalue().splitlines() if "[VERIFY " in l)

    def _plan(self, scenario_id):
        spec = next((s for s in self._all_specs() if s.get("id") == scenario_id), None)
        self.assertIsNotNone(spec, "no committed spec with id %r" % scenario_id)
        return self._render(spec)

    def test_an_armed_spec_names_the_gate_and_its_failure_subkind(self):
        line = self._plan("S4.1-rewind-merge")
        self.assertIn("saveParse(armed: rewind", line)
        self.assertIn("PARSEK-FAIL(save-structure)", line)

    def test_a_declared_but_unarmed_block_renders_report_only(self):
        """SYNTHETIC. No committed spec can reach this branch (see class docstring),
        so a real-spec fixture would silently stop covering it."""
        line = self._render({"id": "SYNTH-declared-unarmed", "driver": {"steps": []},
                             "expectations": {"rewind": {"supersedeRows": {"max": 0}}}})
        self.assertIn("saveParse(report-only: rewind)", line)
        # The whole point: a declared-but-unarmed block must NOT advertise a gate.
        self.assertNotIn("armed", line)
        self.assertNotIn("save-structure", line)

    def test_an_armed_block_is_rendered_differently_from_a_declared_one(self):
        """Pins that `armed` and `declared` are distinct predicates. Over the
        committed corpus alone they are indistinguishable, so this comparison is
        the only thing standing between us and `if sp_declared:` at run.py:2882."""
        declared_only = {"id": "SYNTH-a", "driver": {"steps": []},
                         "expectations": {"rewind": {"supersedeRows": {"max": 0}}}}
        armed = {"id": "SYNTH-b", "driver": {"steps": []},
                 "expectations": {"rewind": {"gating": True,
                                             "supersedeRows": {"max": 0}}}}
        self.assertNotEqual(self._render(declared_only), self._render(armed))
        self.assertIn("saveParse(armed: rewind", self._render(armed))

    def test_a_spec_declaring_no_block_says_facets_only(self):
        # B1-pad-hop is used deliberately rather than CL-2: CL-2 is the spec this
        # work names as the NEXT declarer (stage B), so pinning the
        # no-block-declared rendering to it would red for a reason unrelated to
        # what this cell guards the moment stage B is authored.
        line = self._plan("B1-pad-hop")
        self.assertIn("saveParse(facets only, no block declared)", line)
        self.assertNotIn("save-structure", line)

    def test_every_scenario_plan_names_saveparse(self):
        """The row runs on every driver-valid run, so no spec's plan may omit it."""
        missing = [s["id"] for s in self._all_specs()
                   if "saveParse(" not in self._plan(s["id"])]
        self.assertEqual([], missing, "dry-run plan omitted the saveParse row")

    # -- renderCompose (row 7c, M-A7): the SAME three states and the SAME staleness
    # class as the saveParse block above, pinned from the day the row landed rather
    # than on the day the first lane armed.
    #
    # THE SYNTHETIC/COMMITTED SPLIT MOVED ON 2026-08-25, the same way saveParse's
    # did. The ARMED state now has committed subjects - V14M and V8 were armed off
    # their own report-only reading runs - so that cell is stated against a REAL
    # spec, which is the strictly stronger fixture: it also proves a committed block
    # actually reaches the armed branch of the renderer. The DECLARED-BUT-UNARMED
    # state has NO committed subject any more (every declarer is armed), so it stays
    # SYNTHETIC for saveParse's stated reason - a real-spec fixture there would have
    # silently stopped covering the branch on the day the lane armed.

    def test_an_armed_render_composition_spec_names_the_gate_and_subkind(self):
        """COMMITTED subject (V14M, armed 2026-08-25)."""
        line = self._plan("V14M-ike-player-loop")
        self.assertIn("renderCompose(armed: renderComposition", line)
        self.assertIn("PARSEK-FAIL(render-composition)", line)

    def test_a_declared_but_unarmed_render_composition_block_renders_report_only(self):
        """SYNTHETIC, and must stay so.

        Its original note read "every committed declarer is now ARMED", which was true
        of the four-declarer corpus it was written against and stopped being true on
        2026-08-26, when Phase 3C/Wave B took the declarer roster to 24 against 6 armed
        lanes. Committed declared-but-unarmed subjects are therefore the NORM now, not
        the exception - but which lane is bare moves with every arming decision, and a
        cell that named one would be re-pointed by unrelated work. The synthetic input
        states the property unconditionally and does not participate in that churn.

        (Corrected 2026-08-28 while the watch-entry change briefly de-armed V14M. The
        de-arm was reverted in the same change; this note is not about it.)"""
        line = self._render({"id": "SYNTH-rc-declared", "driver": {"steps": []},
                             "expectations": {"renderComposition": {"dwells": {"min": 1}}}})
        self.assertIn("renderCompose(report-only: renderComposition", line)
        self.assertNotIn("render-composition", line)

    def test_the_plan_prints_the_declared_assertions_not_just_the_block_name(self):
        # The pre-flight read that settles "is my negative control actually
        # loaded?" BEFORE the machine lock. Run `2026-08-25_1811` armed a control
        # by substring-replacing the spec's `warpBuckets` line, hit a rationale
        # COMMENT quoting the same literal ahead of the real key, and flew the
        # UNINVERTED block for 48 minutes; the block's NAME reads identically
        # either way, so only the key/values can tell the two apart.
        armed = self._render(
            {"id": "SYNTH-rc-values", "driver": {"steps": []},
             "expectations": {"renderComposition": {
                 "gating": True, "warpBuckets": ["warpHigh"]}}})
        self.assertIn("declared:", armed)
        self.assertIn("warpHigh", armed)
        # The inversion is VISIBLE: two armed blocks naming the same block render
        # differently, which is the whole point of printing the values.
        uninverted = self._render(
            {"id": "SYNTH-rc-values", "driver": {"steps": []},
             "expectations": {"renderComposition": {
                 "gating": True, "warpBuckets": ["warp100", "warp1000"]}}})
        self.assertNotEqual(armed, uninverted)
        self.assertNotIn("warpHigh", uninverted)
        # Report-only blocks print theirs too; an undeclared spec prints none.
        self.assertIn("declared:", self._render(
            {"id": "SYNTH-rc-values2", "driver": {"steps": []},
             "expectations": {"renderComposition": {"dwells": {"min": 1}}}}))
        self.assertNotIn("declared:", self._plan("B1-pad-hop"))

    def test_an_armed_render_composition_block_renders_differently_from_declared(self):
        declared_only = {"id": "SYNTH-rc-a", "driver": {"steps": []},
                         "expectations": {"renderComposition": {"dwells": {"min": 1}}}}
        armed = {"id": "SYNTH-rc-b", "driver": {"steps": []},
                 "expectations": {"renderComposition": {"gating": True,
                                                        "dwells": {"min": 1}}}}
        self.assertNotEqual(self._render(declared_only), self._render(armed))

    def test_a_spec_declaring_no_render_composition_block_says_facets_only(self):
        line = self._plan("B1-pad-hop")
        self.assertIn("renderCompose(facets only, no block declared)", line)
        self.assertNotIn("render-composition", line)

    def test_every_scenario_plan_names_rendercompose(self):
        """The row runs on every driver-valid run, so no spec's plan may omit it."""
        missing = [s["id"] for s in self._all_specs()
                   if "renderCompose(" not in self._plan(s["id"])]
        self.assertEqual([], missing, "dry-run plan omitted the renderCompose row")

    def test_the_launch_line_names_the_render_manifest_env_var_only_when_declared(self):
        """The LAUNCH line, not the VERIFY line: the recorder is armed by the
        DECLARATION, and a lane whose manifest never gets written reads as a
        product defect unless the plan says the env var was never set."""
        def _launch(spec):
            import io
            import contextlib
            buf = io.StringIO()
            with contextlib.redirect_stdout(buf):
                run.print_dry_run_plan([spec], lambda _p: "C:/instance",
                                       run.HarnessLogger(None))
            return next(l for l in buf.getvalue().splitlines() if "[LAUNCH " in l)

        declared = _launch({"id": "SYNTH-rc-launch", "driver": {"steps": []},
                            "expectations": {"renderComposition": {}}})
        self.assertIn("PARSEK_RENDER_MANIFEST=1", declared)
        bare = _launch({"id": "SYNTH-no-rc", "driver": {"steps": []},
                        "expectations": {}})
        self.assertNotIn("PARSEK_RENDER_MANIFEST", bare)

    # -- unityExceptions (row 6b): the SAME staleness class as the saveParse row
    # above, found the day it mattered. The [VERIFY] line hard-coded
    # "unityExceptions(report-only)" as part of its hand-maintained literal, so on
    # 2026-08-04 - the day 14 specs armed maxTotal - the plan advertised every one
    # of them as unarmed. Same fix, same pinning.

    def test_an_armed_unity_budget_names_the_gate_and_its_subkind(self):
        line = self._plan("H23-tracking-station")
        self.assertIn("unityExceptions(armed: maxTotal=6", line)
        self.assertIn("PARSEK-FAIL(unity-exception)", line)

    def test_an_unarmed_spec_renders_unity_report_only(self):
        # B1-pad-hop declares no unityExceptions block (it is in the noisy
        # warp-family remainder the calibration sweep deliberately left unarmed).
        line = self._plan("B1-pad-hop")
        self.assertIn("unityExceptions(report-only)", line)
        self.assertNotIn("PARSEK-FAIL(unity-exception)", line)

    def test_every_scenario_plan_names_unity_exceptions(self):
        """The scan runs on every driver-valid run, so no spec's plan may omit it."""
        missing = [s["id"] for s in self._all_specs()
                   if "unityExceptions(" not in self._plan(s["id"])]
        self.assertEqual([], missing, "dry-run plan omitted the unityExceptions row")


class _LockRuntime(run.Runtime):
    """Clock + liveness under test control. Nothing else is stubbed: the lockfile
    I/O under test is the REAL os.open/os.remove path."""

    def disk_free_bytes(self, path):
        return None  # never read the real disk in a test

    def __init__(self, now=1000.0, alive=True):
        self._now = now
        self._alive = alive
        self.alive_queries = []

    def now(self):
        return self._now

    def pid_alive(self, pid):
        self.alive_queries.append(pid)
        return self._alive(pid) if callable(self._alive) else self._alive


class MachineLockWiringTests(unittest.TestCase):
    """The lock WIRING (as opposed to provlib's pure decision) had ZERO test
    coverage before this: no cell ever wrote a lockfile and drove run.py against
    it, which is how the per-attempt scope, the non-atomic acquire, and the
    unowned release all survived. These drive the real file operations."""

    def setUp(self):
        self.umbrella = tempfile.mkdtemp(prefix="parsek-lock-")
        self.addCleanup(shutil.rmtree, self.umbrella, ignore_errors=True)
        self.logger = run.HarnessLogger(os.path.join(self.umbrella, "harness.log"))
        self.addCleanup(self.logger.close)

    def _lock(self):
        return run.run_lock_path(self.umbrella)

    def _seed(self, payload):
        path = self._lock()
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(payload))
        return path

    def _read(self):
        with open(self._lock(), "r", encoding="utf-8") as fh:
            return json.load(fh)

    # ---- acquire ---------------------------------------------------------

    def test_acquire_on_clean_machine_writes_our_identity(self):
        rt = _LockRuntime()
        path = run.acquire_run_lock(self.umbrella, rt, self.logger, selection="tier=daily")
        self.assertEqual(path, self._lock())
        body = self._read()
        self.assertEqual(body["pid"], os.getpid())
        # Rich identity: a refusal must be able to name WHO holds the lock.
        self.assertEqual(body["selection"], "tier=daily")
        self.assertIn("worktree", body)
        self.assertIn("startedIso", body)

    def test_acquire_creates_the_parent_directory(self):
        # A machine that has never provisioned has no automation/ dir yet.
        self.assertFalse(os.path.isdir(os.path.dirname(self._lock())))
        self.assertIsNotNone(run.acquire_run_lock(self.umbrella, _LockRuntime(), self.logger))

    def test_live_sibling_refuses_and_leaves_their_lock_intact(self):
        self._seed({"pid": os.getpid() + 1, "timestamp": 1000.0,
                    "worktree": "C:/other", "selection": "tier=nightly"})
        rt = _LockRuntime(now=1000.0, alive=True)
        self.assertIsNone(run.acquire_run_lock(self.umbrella, rt, self.logger))
        self.assertEqual(self._read()["pid"], os.getpid() + 1,
                         "a refused acquire must not touch the holder's lock")

    def test_dead_holder_is_reclaimed(self):
        self._seed({"pid": os.getpid() + 1, "timestamp": 1000.0})
        rt = _LockRuntime(now=1000.0, alive=False)
        self.assertIsNotNone(run.acquire_run_lock(self.umbrella, rt, self.logger))
        self.assertEqual(self._read()["pid"], os.getpid())

    def test_expired_lease_is_reclaimed_even_though_the_pid_looks_alive(self):
        """The pid-reuse wedge (L4): without expiry this instance is refused
        forever once a recycled pid occupies the lockfile."""
        self._seed({"pid": os.getpid() + 1, "timestamp": 0.0})
        rt = _LockRuntime(now=provlib_lease() + 1.0, alive=True)
        self.assertIsNotNone(run.acquire_run_lock(self.umbrella, rt, self.logger))
        self.assertEqual(self._read()["pid"], os.getpid())

    def test_torn_lockfile_does_not_crash_the_acquire(self):
        path = self._lock()
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as fh:
            fh.write("{not json")
        self.assertIsNotNone(run.acquire_run_lock(self.umbrella, _LockRuntime(), self.logger))

    def test_acquire_is_atomic_not_read_decide_write(self):
        """Two racers must not both win. The old read-decide-write left a window
        (both shell out to `tasklist` between the read and the write) in which
        both reclaimed the same stale lock and both launched.

        Proven behaviorally: with the lockfile ALREADY present and its holder
        live, an acquire must refuse without ever overwriting it -- the failure
        mode of a read-decide-write is that it writes anyway."""
        holder = {"pid": os.getpid() + 1, "timestamp": 1000.0, "selection": "theirs"}
        self._seed(holder)
        for _ in range(20):
            self.assertIsNone(run.acquire_run_lock(
                self.umbrella, _LockRuntime(now=1000.0, alive=True), self.logger))
            self.assertEqual(self._read(), holder)

    def test_a_racer_never_deletes_the_winners_fresh_lock(self):
        """THE reclaim race (found in review, reproduced with a PoC before the
        fix). Two processes both read the same STALE lock and both decide to
        reclaim. The first removes it and creates its own. Under a bare
        `os.remove` the second then deleted the WINNER's fresh lock and created
        its own -- both believed they held it, and both would launch KSP.

        The fix quarantines by atomic rename and then VERIFIES the moved bytes
        are the stale lock it judged. Here the file mutates to a fresh live
        holder between our read and our reclaim, exactly as the loser sees it."""
        stale = {"pid": os.getpid() + 1, "timestamp": 0.0, "selection": "stale"}
        self._seed(stale)
        winner = {"pid": os.getpid() + 2, "timestamp": 5000.0, "selection": "winner"}
        swapped = []

        class Loser(_LockRuntime):
            def pid_alive(inner, pid):
                # We judged the stale lock dead; the winner reclaims and creates
                # its own lock in the window before our reclaim lands.
                if not swapped:
                    swapped.append(True)
                    self._seed(winner)
                    return False
                return True

        self.assertIsNone(run.acquire_run_lock(
            self.umbrella, Loser(now=5000.0), self.logger))
        self.assertEqual(self._read(), winner,
                         "the winner's live lock must be restored untouched")

    @unittest.skipUnless(os.name == "nt",
                         "Windows-only by construction: the driver is an open handle blocking the rename, which POSIX does not do - see the todo entry TWO-MACHINE-LOCK-CELLS-ARE-UNPASSABLE-ON-THE-LINUX-CLOUD-PATH; the reclaim-refusal contract is verified on Windows runs only")
    def test_a_reclaim_that_cannot_complete_refuses_instead_of_looping(self):
        """The reclaim path is bounded to ONE retry and then refuses. Two racers
        that both loop on reclaim livelock instead of serializing.

        Driven by making the reclaim genuinely fail: an open handle blocks the
        rename on Windows, so acquire takes the reclaim branch, cannot move the
        stale lock aside, exhausts its bounded retries, and must then refuse
        rather than spin."""
        path = self._seed({"pid": os.getpid() + 1, "timestamp": 1000.0})
        blocker = open(path, "r", encoding="utf-8")
        self.addCleanup(blocker.close)
        rt = _LockRuntime(now=1000.0, alive=False)   # holder looks dead -> reclaim
        self.assertIsNone(run.acquire_run_lock(self.umbrella, rt, self.logger))
        self.assertTrue(os.path.isfile(path), "the undeletable lock must survive")

    # ---- release ---------------------------------------------------------

    def test_release_removes_our_own_lock(self):
        run.acquire_run_lock(self.umbrella, _LockRuntime(), self.logger)
        run.release_run_lock(self._lock(), self.logger)
        self.assertFalse(os.path.isfile(self._lock()))

    def test_release_refuses_to_delete_a_lock_that_is_no_longer_ours(self):
        """Leak L2. If we were reclaimed as stale mid-run, the lock now belongs to
        a LIVE sibling; deleting it would turn one refusal into two concurrent KSPs."""
        run.acquire_run_lock(self.umbrella, _LockRuntime(), self.logger)
        self._seed({"pid": os.getpid() + 1, "timestamp": 1000.0})   # sibling took over
        run.release_run_lock(self._lock(), self.logger)
        self.assertTrue(os.path.isfile(self._lock()))
        self.assertEqual(self._read()["pid"], os.getpid() + 1)

    def test_release_of_absent_lock_is_a_noop(self):
        run.release_run_lock(self._lock(), self.logger)      # never acquired
        run.release_run_lock(None, self.logger)
        self.assertFalse(os.path.exists(self._lock()))

    # ---- heartbeat -------------------------------------------------------

    def test_heartbeat_refreshes_our_timestamp_so_a_long_run_never_expires(self):
        rt = _LockRuntime(now=1000.0)
        run.acquire_run_lock(self.umbrella, rt, self.logger, selection="tier=nightly")
        rt._now = 1000.0 + 9999
        self.assertTrue(
            run.heartbeat_run_lock(self._lock(), rt, self.logger, selection="tier=nightly"))
        self.assertEqual(self._read()["timestamp"], 1000.0 + 9999)
        self.assertEqual(self._read()["pid"], os.getpid())

    def test_heartbeat_preserves_when_the_hold_began(self):
        """The refusal message promises 'since=' is when the holder ACQUIRED. A
        heartbeat that restamped startedIso made it mean 'last refreshed', so a
        blocked operator could not tell a 10-second hold from an 8-hour one."""
        rt = _LockRuntime(now=1000.0)
        run.acquire_run_lock(self.umbrella, rt, self.logger, selection="tier=nightly")
        began = self._read()["startedIso"]
        rt._now = 1000.0 + 9999
        run.heartbeat_run_lock(self._lock(), rt, self.logger, selection="tier=nightly")
        self.assertEqual(self._read()["startedIso"], began)

    def test_heartbeat_reports_loss_so_the_caller_can_stop(self):
        """Losing the lock mid-selection must be FATAL to the caller: a sibling
        reclaimed us and is flying the same instance."""
        self._seed({"pid": os.getpid() + 1, "timestamp": 1000.0})
        self.assertFalse(run.heartbeat_run_lock(self._lock(), _LockRuntime(), self.logger))
        self.assertEqual(self._read()["pid"], os.getpid() + 1,
                         "must not resurrect a lock we lost")

    def test_heartbeat_on_absent_lock_is_a_noop(self):
        self.assertTrue(run.heartbeat_run_lock(None, _LockRuntime(), self.logger))
        run.heartbeat_run_lock(self._lock(), _LockRuntime(), self.logger)
        self.assertFalse(os.path.isfile(self._lock()))


def _calls(fn):
    """The set of function names CALLED by fn, via AST rather than substring
    search: matching raw source text also matches the rationale comments that
    name these very functions."""
    tree = ast.parse(textwrap.dedent(inspect.getsource(fn)))
    names = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.Call):
            f = node.func
            if isinstance(f, ast.Name):
                names.add(f.id)
            elif isinstance(f, ast.Attribute):
                names.add(f.attr)
    return names


class MachineLockScopeTests(unittest.TestCase):
    """The lock is taken ONCE per invocation, around the whole selection. Taking
    it per ATTEMPT left it free in the gaps between a selection's scenarios,
    which is how a sibling could shred a nightly scenario by scenario."""

    def test_run_attempt_no_longer_acquires_or_releases(self):
        called = _calls(run.run_attempt)
        self.assertNotIn("acquire_run_lock", called)
        self.assertNotIn("release_run_lock", called)

    def test_selection_loop_heartbeats_each_scenario_boundary(self):
        self.assertIn("heartbeat_run_lock", _calls(run._run_selection))

    # run() parses the arguments and owns the logger and the --report-json write;
    # the serial invocation body it calls holds the lock.
    def test_run_acquires_once_and_releases_it(self):
        self.assertIn("_run_invocation", _calls(run.run))
        called = _calls(run._run_invocation)
        self.assertIn("acquire_run_lock", called)
        self.assertIn("release_run_lock", called)

    def test_release_is_in_a_finally_so_a_failing_selection_frees_the_machine(self):
        tree = ast.parse(textwrap.dedent(inspect.getsource(run._run_invocation)))
        released_in_finally = any(
            "release_run_lock" in {
                n.func.id for n in ast.walk(handler)
                if isinstance(n, ast.Call) and isinstance(n.func, ast.Name)}
            for node in ast.walk(tree) if isinstance(node, ast.Try)
            for handler in [ast.Module(body=node.finalbody, type_ignores=[])])
        self.assertTrue(released_in_finally,
                        "release_run_lock must run in a finally, or a crashing "
                        "selection leaves the machine locked until the lease expires")

    def test_admit_runs_under_the_lock(self):
        """D8: the DLL-hash ADMIT check used to run BEFORE the lock was taken, so
        a concurrent provision could rewrite both the DLL and the manifest it is
        compared against in the window between the check and the launch. With the
        lock held by run() for the whole invocation, ADMIT is inside it."""
        called = _calls(run.run_attempt)
        self.assertIn("admit_instance_dir", called)
        self.assertNotIn("acquire_run_lock", called)
        # The shared ADMIT step (also behind --admit-only) is the decision itself.
        helper = _calls(run.admit_instance_dir)
        self.assertIn("admit_instance", helper)
        self.assertNotIn("acquire_run_lock", helper)


class LeaseCoversWorstCaseScenarioTests(unittest.TestCase):
    """The lease must exceed ONE scenario's worst-case wall time, since the
    heartbeat refreshes at each scenario boundary. If a spec ever declares a
    budget that outgrows the lease, a sibling can LEGITIMATELY reclaim the lock
    mid-flight and put two KSPs on one kRPC port -- so this reds here rather
    than in a night flight."""

    def test_lease_exceeds_the_worst_committed_spec_including_retries(self):
        import provlib
        specs = run.load_all_specs()
        # load_all_specs() returns [] when SCENARIOS_DIR is missing, which would
        # make this invariant pass having proven nothing.
        self.assertTrue(specs, "no committed specs loaded; the invariant is vacuous")
        worst_id, worst_wall = None, 0.0
        for spec in specs:
            budget = float((spec.get("runtime", {}) or {}).get("budgetSeconds", 600))
            policy = (spec.get("retry", {}) or {}).get("policy", "once")
            attempts = 2 if policy == "once" else 1
            wall = budget * attempts
            if wall > worst_wall:
                worst_id, worst_wall = spec.get("id"), wall
        # Per-attempt overhead the budget does NOT cover: staging + boot +
        # verifier chain + collect-logs, generously bounded.
        overhead = 900.0 * 2
        needed = worst_wall + overhead
        self.assertGreater(
            provlib.DEFAULT_LEASE_SECONDS, needed,
            "lease %.0fs must exceed the worst scenario's %.0fs (%s: %.0fs budget"
            " x retries + %.0fs overhead). Raise DEFAULT_LEASE_SECONDS or lower"
            " the budget." % (provlib.DEFAULT_LEASE_SECONDS, needed, worst_id,
                              worst_wall, overhead))


class MachineLockLossStopsTheSelectionTests(unittest.TestCase):
    """Losing the lock mid-selection must STOP the run, not warn and continue."""

    def test_selection_loop_returns_on_a_failed_heartbeat(self):
        source = textwrap.dedent(inspect.getsource(run._run_selection))
        tree = ast.parse(source)
        # Find `if not heartbeat_run_lock(...)` and prove its body returns.
        guarded = []
        for node in ast.walk(tree):
            if not isinstance(node, ast.If) or not isinstance(node.test, ast.UnaryOp):
                continue
            called = {n.func.id for n in ast.walk(node.test)
                      if isinstance(n, ast.Call) and isinstance(n.func, ast.Name)}
            if "heartbeat_run_lock" in called:
                guarded.append(any(isinstance(n, ast.Return) for n in ast.walk(node)))
        self.assertTrue(guarded, "no `if not heartbeat_run_lock(...)` guard found")
        self.assertTrue(all(guarded),
                        "a failed heartbeat must return, never fall through and "
                        "keep flying without the lock")


class MachineLockSharedProtocolTests(unittest.TestCase):
    """Both shells must take the SAME acquire protocol. The first cut had two
    implementations and the provisioner's weaker one could clobber a live
    holder's lock; sharing the module is the structural fix."""

    def test_both_shells_call_the_shared_acquire(self):
        # Both go through leaseio.acquire_machine (the shared machinelock.acquire,
        # then the copy-lease check), never a protocol of their own.
        import leaseio
        import provision
        self.assertIn("acquire_machine", _calls(run.acquire_run_lock))
        self.assertIn("acquire_machine", _calls(provision.phase_preflight))
        self.assertIn("acquire", _calls(leaseio.acquire_machine))

    def test_neither_shell_reimplements_an_unguarded_replace_of_the_lock(self):
        import provision
        for fn in (run.acquire_run_lock, provision.phase_preflight):
            src = textwrap.dedent(inspect.getsource(fn))
            self.assertNotIn("os.replace(tmp, lock_path)", src)

    def test_the_shared_acquire_verifies_before_it_reclaims(self):
        import machinelock
        src = inspect.getsource(machinelock.acquire)
        # The reclaim must compare what it moved against what it judged.
        self.assertIn("moved != raw", src)
        self.assertNotIn("os.remove(path)", src)


class MachineLockPathAgreementTests(unittest.TestCase):
    """Both shells must resolve the SAME file or the exclusivity is fictional."""

    def test_run_py_resolves_the_shared_relpath(self):
        import provlib
        umbrella = os.path.join("C:", os.sep, "umb")
        self.assertEqual(run.run_lock_path(umbrella),
                         os.path.join(umbrella, *provlib.MACHINE_LOCK_RELPATH))

    def test_the_lock_is_not_keyed_on_an_instance_directory(self):
        # Two different profiles must map to ONE lock: the resources actually
        # monopolised (kRPC 50000/50001, the single GPU) are machine-global.
        umbrella = os.path.join("C:", os.sep, "umb")
        self.assertEqual(run.run_lock_path(umbrella), run.run_lock_path(umbrella))
        self.assertNotIn("stock-minimal", run.run_lock_path(umbrella))


def provlib_lease():
    import provlib
    return provlib.DEFAULT_LEASE_SECONDS
class RunIdCollisionSmokeTests(unittest.TestCase):
    """Two SEPARATE runs of one scenario started inside the SAME minute must both
    keep their evidence, driven end to end over the fake KSP.

    The run id stamps only the minute, and results/<runId>.json,
    <runId>_shots/ (the collected KSP.log) and <runId>_contact.html are keyed by
    it alone -- so the second run used to write straight over the first's, with
    nothing warning. Observed live on 2026-08-01: two H23-tracking-station
    flights 52 seconds apart left TWO per-invocation harness logs but ONE result
    JSON and ONE _shots dir; the first flight's clean verdict was gone.

    The minute stamp is PINNED here rather than raced. The collision path is the
    subject; an unpinned pair of runs would exercise it only when they happened
    not to straddle a minute boundary.
    """

    STAMP = "2026-08-01_1628"
    SCENARIO = "H23-tracking-station"
    BASE = "2026-08-01_1628_H23-tracking-station"

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-runid-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "runid_harness.log"))
        # Both runs land in ONE minute, deterministically.
        self._orig_stamp = run._run_id_stamp
        run._run_id_stamp = lambda: self.STAMP

    def tearDown(self):
        run._run_id_stamp = self._orig_stamp
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = self.SCENARIO
        return spec

    def _fly(self, mode="pass"):
        return run.run_attempt(self._spec(), self.instance, self.tmp,
                               FakeRuntime(mode), attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def _results_path(self, *parts):
        return os.path.join(run.RESULTS_DIR, *parts)

    def test_two_runs_in_one_minute_both_keep_their_results(self):
        first = self._fly()
        self.assertEqual(self.BASE, first["runId"],
                         "the FIRST run must keep the plain, unsuffixed id")
        first_shots = self._results_path(self.BASE + "_shots")
        self.assertTrue(os.path.isfile(self._results_path(self.BASE + ".json")))
        self.assertTrue(os.path.isfile(os.path.join(first_shots, "KSP.log")),
                        "the collected KSP.log is the evidence at stake")
        # A sentinel INSIDE the first run's artifact dir: if the second run reuses
        # the dir this is what silently disappears.
        sentinel = os.path.join(first_shots, "first-run-evidence.txt")
        with open(sentinel, "w", encoding="utf-8") as fh:
            fh.write("19:28:02\n")

        second = self._fly()
        self.assertEqual(self.BASE + "_run2", second["runId"],
                         "the second run must take a fresh id, not the first's")

        # Both runs' evidence survives, in full.
        self.assertTrue(os.path.isfile(sentinel),
                        "the first run's _shots dir was clobbered by the second")
        self.assertTrue(os.path.isdir(self._results_path(self.BASE + "_run2_shots")))
        for run_id in (first["runId"], second["runId"]):
            with open(self._results_path("%s.json" % run_id), "r", encoding="utf-8") as fh:
                persisted = json.load(fh)
            self.assertEqual(run_id, persisted["runId"])
            self.assertEqual(hlib.VERDICT_PASS, persisted["verdict"])
            self.assertTrue(os.path.isfile(self._results_path("%s_contact.html" % run_id)),
                            "%s lost its contact sheet" % run_id)

    def test_two_resolutions_before_either_writes_do_not_share_an_id(self):
        """The TOCTOU half. An id is resolved at the TOP of run_attempt, long
        before anything is written under it, so two concurrent run.py invocations
        of one scenario both see an empty results/ and would both take the base
        id. The per-instance run lock does not serialize them: the refused one
        writes its INVALID(instance-locked) record straight away, while the
        winner is still flying and has written nothing.

        Scan-only resolution cannot see that - only the exclusive-create stake
        can. Two resolutions with no run in between is exactly that shape."""
        first = run._make_run_id(self.SCENARIO, 1, logger=self.logger)
        second = run._make_run_id(self.SCENARIO, 1, logger=self.logger)
        self.assertEqual(self.BASE, first)
        self.assertEqual(self.BASE + "_run2", second,
                         "an unstaked id lets a concurrent invocation reuse it")
        for run_id in (first, second):
            self.assertTrue(os.path.isfile(self._results_path(run_id + ".claim")),
                            "%s was issued without being staked" % run_id)

    def test_a_stake_that_cannot_be_written_never_blocks_the_run(self):
        """Design edge 10: never lose a verdict. A results dir that refuses the
        stake degrades to scan-only resolution -- still better than the unguarded
        id -- rather than failing the run."""
        orig = run.RESULTS_DIR
        try:
            # An existing FILE where the results dir should be stands in for any
            # unwritable results dir. This shape is also the one that caught the
            # first cut: makedirs over a file raises FileExistsError, which a
            # single combined handler read as "already staked" -- and the caller
            # re-resolved forever, hanging the whole suite.
            blocker = os.path.join(self.tmp, "not-a-dir")
            with open(blocker, "w", encoding="utf-8") as fh:
                fh.write("x")
            run.RESULTS_DIR = blocker
            self.assertTrue(run._try_claim_run_id(self.BASE),
                            "an unstakeable dir must degrade open, not report "
                            "the id taken (that spins the re-resolve loop)")
            self.assertEqual(self.BASE, run._make_run_id(self.SCENARIO, 1,
                                                         logger=self.logger))
        finally:
            run.RESULTS_DIR = orig

    def test_the_collision_is_announced_not_swallowed(self):
        """A silently-renamed run is only half the fix: nothing in results/ told a
        reader two runs had happened, so the Warn is the other half."""
        self._fly()
        self._fly()
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("[Harness][Warn][Result] runId collision", body)
        self.assertIn(self.BASE + "_run2", body)

    def test_the_run_index_lists_both_runs(self):
        """The reader-facing half: results/index.html is where an operator sees
        what ran. Two flights used to produce ONE row."""
        self._fly()
        self._fly()
        with open(self._results_path("index.html"), "r", encoding="utf-8") as fh:
            index = fh.read()
        for run_id in (self.BASE, self.BASE + "_run2"):
            self.assertIn('"%s_contact.html"' % run_id, index,
                          "%s is missing from the run index" % run_id)

    def test_a_retried_second_run_keeps_its_attempts_on_one_stem(self):
        """The `[retry] policy = "once"` path through the production entry point.
        Attempt 2 belongs to ONE run and is distinguished by `_a2`; the SECOND
        run's two attempts must both carry its `_run2` stem rather than one of
        them drifting back onto a first-run id."""
        first = run._run_scenario_with_retry(self._spec(), self.instance, self.tmp,
                                             FakeRuntime("bootcrash"), self.logger)
        second = run._run_scenario_with_retry(self._spec(), self.instance, self.tmp,
                                              FakeRuntime("bootcrash"), self.logger)
        # Both runs retried (boot-crash is retryable), so four attempt records exist.
        self.assertEqual(self.BASE + "_a2", first["runId"])
        self.assertEqual(self.BASE + "_run2_a2", second["runId"])
        for run_id in (self.BASE, self.BASE + "_a2",
                       self.BASE + "_run2", self.BASE + "_run2_a2"):
            self.assertTrue(os.path.isfile(self._results_path("%s.json" % run_id)),
                            "attempt record %s.json is missing" % run_id)
        # ... and the attempt suffix stays terminal, so status.py still reads it.
        self.assertEqual(2, status.split_run_id(second["runId"])["attempt"])
        self.assertEqual(2, status.split_run_id(second["runId"])["run"])
        self.assertEqual(self.SCENARIO, status.split_run_id(second["runId"])["scenario"])

    def test_only_the_second_run_retrying_still_keeps_it_off_run_1s_stem(self):
        """The shape that DISCRIMINATES the ordinal threading, and the reason the
        cell above is not enough on its own: when both runs retry, run 1 leaves
        `..._a2` on disk and the plain results/ scan produces the same four ids
        whether or not `_run_scenario_with_retry` threads its ordinal.

        Here run 1 flies clean and never retries, so `..._a2` is FREE. Without
        the threading, run 2's attempt 2 resolves straight back onto run 1's stem
        and its record is filed - and rendered in the status panel and the run
        index - as run 1's attempt 2. Nothing is overwritten (that id really was
        free), so only an attribution assertion catches it."""
        first = run._run_scenario_with_retry(self._spec(), self.instance, self.tmp,
                                             FakeRuntime("pass"), self.logger)
        self.assertEqual(self.BASE, first["runId"], "run 1 must not have retried")

        second = run._run_scenario_with_retry(self._spec(), self.instance, self.tmp,
                                              FakeRuntime("bootcrash"), self.logger)
        self.assertEqual(self.BASE + "_run2_a2", second["runId"])
        parts = status.split_run_id(second["runId"])
        self.assertEqual(2, parts["run"], "run 2's retry must read as run 2")
        self.assertEqual(2, parts["attempt"])
        # The negative is the load-bearing half: these are the paths run 2's
        # attempt 2 lands on when the ordinal is NOT carried forward.
        for stray in (self.BASE + "_a2.json", self.BASE + "_a2_shots",
                      self.BASE + "_a2.claim"):
            self.assertFalse(os.path.exists(self._results_path(stray)),
                             "run 2's retry was filed on run 1's stem as %s" % stray)


if __name__ == "__main__":
    unittest.main()


class SharedShipOverlayStagingTests(unittest.TestCase):
    """The shell half of the fixture dedup: stage_fixture must lay the shared craft
    into the staged save, and must fail CLOSED, pre-boot, when it cannot.

    A save fixture no longer commits its own copy of a craft that several fixtures
    share; the copy arrives here instead. If it silently did not, the save would
    boot and the mission's `launch_vessel` would fail to resolve
    `<save>/Ships/VAB/<name>.craft` minutes later - classified driver-INVALID
    against a perfectly good spec, which is the exact misdirection the injection
    postcondition above exists to avoid."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-ships-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        # A template named for a save the real manifest does NOT list, so the test
        # controls the whole overlay decision through its own manifest below.
        self.template = os.path.join(self.tmp, "ships-fixture")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self.ships = os.path.join(self.tmp, "ships")
        os.makedirs(self.ships, exist_ok=True)
        self._write_ship("Kerbal X", "ship = KerbalX\n")
        self.manifest_path = os.path.join(self.tmp, "shared-ships.toml")
        self._write_shared_manifest('"ships-fixture" = ["Kerbal X"]')
        self._orig = (run.SHIPS_DIR, run.SHARED_SHIPS_PATH, run.RESULTS_DIR)
        run.SHIPS_DIR = self.ships
        run.SHARED_SHIPS_PATH = self.manifest_path
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "ships_harness.log"))

    def tearDown(self):
        run.SHIPS_DIR, run.SHARED_SHIPS_PATH, run.RESULTS_DIR = self._orig
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _write_ship(self, name, body):
        with open(os.path.join(self.ships, name + ".craft"), "w", encoding="utf-8") as fh:
            fh.write(body)

    def _write_shared_manifest(self, rows):
        with open(self.manifest_path, "w", encoding="utf-8") as fh:
            fh.write("[ships]\n%s\n" % rows)

    def _stage(self):
        return run.stage_fixture(_make_spec(self.template, 30, 600), self.instance,
                                 FakeRuntime("pass"), self.logger)

    def test_a_declared_shared_craft_lands_in_the_staged_saves_vab(self):
        ok, name, subkind = self._stage()
        self.assertTrue(ok)
        self.assertEqual("", subkind)
        staged = os.path.join(self.instance, "saves", name, "Ships", "VAB", "Kerbal X.craft")
        self.assertTrue(os.path.isfile(staged), "the shared craft must be staged")
        with open(staged, encoding="utf-8") as fh:
            self.assertEqual("ship = KerbalX\n", fh.read())

    def test_the_vab_directory_is_created_when_the_template_has_none(self):
        # Post-dedup this is the COMMON shape: every fixture whose only craft were
        # shared now commits no Ships/ directory at all (git stores no empty dirs).
        self.assertFalse(os.path.isdir(os.path.join(self.template, "Ships")))
        ok, name, _ = self._stage()
        self.assertTrue(ok)
        self.assertTrue(os.path.isdir(os.path.join(self.instance, "saves", name, "Ships", "VAB")))

    def test_a_missing_library_craft_fails_closed_before_boot(self):
        self._write_shared_manifest('"ships-fixture" = ["Kerbal X", "Duna Rocket"]')
        ok, name, subkind = self._stage()
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        with open(self.logger.log_path, encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("Duna Rocket", body)
        self.assertIn("not in the ship library", body)

    def test_a_craft_both_shared_and_committed_fails_closed(self):
        # The dedup-regressed shape. Overlaying silently would overwrite a committed
        # copy that may have diverged from the library - hiding the exact drift the
        # shared library exists to prevent.
        vab = os.path.join(self.template, "Ships", "VAB")
        os.makedirs(vab, exist_ok=True)
        with open(os.path.join(vab, "Kerbal X.craft"), "w", encoding="utf-8") as fh:
            fh.write("ship = DivergedCopy\n")
        ok, _name, subkind = self._stage()
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        with open(self.logger.log_path, encoding="utf-8") as fh:
            self.assertIn("declared shared AND committed", fh.read())

    def test_an_unlisted_save_stages_verbatim_with_no_overlay(self):
        self._write_shared_manifest('"some-other-save" = ["Kerbal X"]')
        ok, name, subkind = self._stage()
        self.assertTrue(ok)
        self.assertEqual("", subkind)
        # A verbatim copytree plus the two EMPTY craft folders stock creates for every
        # save (new game / Main Menu resume) - no craft is overlaid.
        ships = os.path.join(self.instance, "saves", name, "Ships")
        self.assertEqual(["SPH", "VAB"], sorted(os.listdir(ships)))
        for sub in ("SPH", "VAB"):
            self.assertEqual([], os.listdir(os.path.join(ships, sub)),
                             "an unlisted save must receive no overlaid craft")

    def test_a_second_save_is_staged_beside_the_run_save(self):
        # A two-career lane (SWS-2). A previous run's copy is replaced, not merged into.
        second = os.path.join(self.tmp, "other-career")
        os.makedirs(second)
        with open(os.path.join(second, "persistent.sfs"), "w") as fh:
            fh.write("GAME { B }\n")
        stale = os.path.join(self.instance, "saves", "ships-fixture-b")
        os.makedirs(stale)
        with open(os.path.join(stale, "stale.sfs"), "w") as fh:
            fh.write("x")
        spec = _make_spec(self.template, 30, 600)
        spec["fixture"][run.hlib.SECOND_SAVE_KEY] = second
        ok, name, subkind = run.stage_fixture(spec, self.instance, FakeRuntime("pass"), self.logger)
        self.assertEqual((True, "ships-fixture", ""), (ok, name, subkind))
        self.assertEqual(["Ships", "persistent.sfs"], sorted(os.listdir(stale)))
        with open(os.path.join(stale, "persistent.sfs")) as fh:
            self.assertEqual("GAME { B }\n", fh.read())
        with open(os.path.join(self.instance, "saves", name, "persistent.sfs")) as fh:
            self.assertEqual("GAME { }\n", fh.read())

    def test_a_missing_second_save_fails_closed_before_boot(self):
        spec = _make_spec(self.template, 30, 600)
        spec["fixture"][run.hlib.SECOND_SAVE_KEY] = os.path.join(self.tmp, "no-such-career")
        ok, _name, subkind = run.stage_fixture(spec, self.instance, FakeRuntime("pass"), self.logger)
        self.assertEqual((False, "staging"), (ok, subkind))

    def test_a_missing_manifest_fails_closed(self):
        # This used to assert the opposite - that a missing manifest "degrades to
        # the pre-library behavior". That reasoning died with the dedup: before it,
        # a verbatim copytree CARRIED the craft; now it carries nothing, so a
        # missing manifest silently stages twelve fixtures craftless and reports
        # success. It also left the two failure modes inconsistent - a missing
        # fixtures/ships/ failed closed pre-boot while a missing manifest booted.
        os.remove(self.manifest_path)
        ok, _name, subkind = self._stage()
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        with open(self.logger.log_path, encoding="utf-8") as fh:
            self.assertIn("shared-ships manifest missing", fh.read())

    def test_an_unreadable_manifest_fails_closed_without_a_traceback(self):
        # _run_selection has no per-scenario except, so raising out of the parse
        # would take down the remaining scenarios of the whole selection.
        with open(self.manifest_path, "w", encoding="utf-8") as fh:
            fh.write("[ships\nthis is not toml = = =\n")
        ok, _name, subkind = self._stage()
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        with open(self.logger.log_path, encoding="utf-8") as fh:
            self.assertIn("shared-ships manifest unreadable", fh.read())

    def test_the_overlay_precedes_injection_so_an_injected_save_sees_the_craft(self):
        # Asserting the craft exists AFTER staging cannot see the ordering - it is
        # true whichever side of the injector the overlay runs on (verified: moving
        # the overlay below the inject block leaves such a cell green). The only
        # way to test the claim is to have the injector LOOK, so this runtime
        # records what Ships/VAB held at the moment it was called.
        observed = {}

        class ObservingRuntime(FakeRuntime):
            def run_inject(self, instance_dir, save_name, timeout, preset="all-synthetic"):
                vab = os.path.join(instance_dir, "saves", save_name, "Ships", "VAB")
                observed["at_inject"] = sorted(os.listdir(vab)) if os.path.isdir(vab) else []
                return super().run_inject(instance_dir, save_name, timeout, preset=preset)

        spec = _make_spec(self.template, 30, 600)
        spec["fixture"]["injectedRecordings"] = "all-synthetic"
        ok, name, subkind = run.stage_fixture(spec, self.instance, ObservingRuntime("pass"),
                                              self.logger)
        self.assertTrue(ok, subkind)
        self.assertEqual(["Kerbal X.craft"], observed.get("at_inject"),
                         "the injector must see the overlaid craft; the overlay has "
                         "to run BEFORE injection so an injected fixture gets the "
                         "same Ships/VAB a verbatim template copy would have had")

    def test_a_save_with_no_manifest_row_is_logged_rather_than_silent(self):
        # The craftless case is legitimate but must leave a fingerprint: without one
        # the harness log cannot distinguish "overlay ran" from "no row", which is
        # exactly the state a dedup slip leaves behind.
        self._write_shared_manifest('"some-other-save" = ["Kerbal X"]')
        ok, _name, _subkind = self._stage()
        self.assertTrue(ok)
        with open(self.logger.log_path, encoding="utf-8") as fh:
            self.assertIn("shared-ship overlay: no rows for save=ships-fixture", fh.read())


# ---------------------------------------------------------------------------
# Cross-language filename pin.
# ---------------------------------------------------------------------------


class RenderManifestFilenamePinTests(unittest.TestCase):
    """The manifest filename is a CONTRACT spelled in three languages.

    The C# recorder WRITES it, run.py READS and ROTATES it, and collect-logs.py
    COPIES it. Nothing links the three: a rename on the C# side leaves the two
    Python readers looking for a file nobody writes, and the harness's only
    symptom is "manifest absent" - the same reading a genuinely unarmed recorder
    produces. So the drift is caught here instead, the
    `test_the_c_sharp_writer_still_emits_pointcount` precedent (hlib cells that
    read OUTSIDE harness/ to keep a cross-language pin honest).
    """

    def setUp(self):
        lib_dir = os.path.dirname(os.path.abspath(__file__))
        self.repo_root = os.path.dirname(os.path.dirname(lib_dir))

    def _read(self, *parts):
        path = os.path.join(self.repo_root, *parts)
        self.assertTrue(os.path.isfile(path), "missing %s" % path)
        with open(path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_the_csharp_recorder_declares_the_filename_run_py_reads(self):
        source = self._read("Source", "Parsek", "MapRender",
                            "RenderCompositionRecorder.cs")
        declared = re.findall(
            r'ManifestFileName\s*=\s*"([^"]+)"\s*;', source)
        self.assertEqual(1, len(declared),
                         "expected exactly one ManifestFileName declaration, "
                         "found %r" % (declared,))
        self.assertEqual(run.RENDER_MANIFEST_FILENAME, declared[0])

    def test_collect_logs_copies_the_same_filename(self):
        source = self._read("scripts", "collect-logs.py")
        self.assertIn('"%s"' % run.RENDER_MANIFEST_FILENAME, source,
                      "collect-logs.py no longer names the manifest run.py reads")


class CollectLogsReadsTheRunCopyTests(unittest.TestCase):
    """collect-logs.py, run as the harness runs it: on a private copy of the run,
    which is no KSP install, while KSPDIR names a real one holding a save of the
    same name. The bundle must hold the copy's files."""

    SCRIPT = os.path.join(HARNESS_ROOT, "..", "scripts", "collect-logs.py")

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="collect-run-copy-")
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.copy = self._game("copy", "RUN COPY")
        self.install = self._game("install", "OTHER INSTALL")
        managed = os.path.join(self.install, "KSP_x64_Data", "Managed")
        os.makedirs(managed)
        open(os.path.join(managed, "Assembly-CSharp.dll"), "wb").close()

    def _game(self, name, text):
        root = os.path.join(self.tmp, name)
        save = os.path.join(root, "saves", "lane-save")
        os.makedirs(save)
        for path in (os.path.join(root, "KSP.log"), os.path.join(save, "persistent.sfs")):
            with open(path, "w", encoding="utf-8") as fh:
                fh.write(text)
        return root

    def _collect(self, ksp_dir):
        out = os.path.join(self.tmp, "out")
        env = dict(os.environ, KSPDIR=self.install)
        res = subprocess.run(
            [sys.executable, self.SCRIPT, "lane", "--save", "lane-save", "--ksp-dir", ksp_dir,
             "--output-dir", out, "--skip-validation",
             "--player-log", os.path.join(self.tmp, "none.log")],
            capture_output=True, text=True, env=env, timeout=120)
        return res, (os.listdir(out) if os.path.isdir(out) else [])

    def test_the_bundle_holds_the_copy_not_the_install(self):
        res, bundles = self._collect(self.copy)
        self.assertEqual(0, res.returncode, res.stderr)
        self.assertEqual(1, len(bundles))
        bundle = os.path.join(self.tmp, "out", bundles[0])
        for rel in ("KSP.log", os.path.join("saves", "lane-save", "persistent.sfs")):
            with self.subTest(rel=rel), open(os.path.join(bundle, rel), encoding="utf-8") as fh:
                self.assertEqual("RUN COPY", fh.read())

    def test_an_absent_ksp_dir_is_an_error_not_another_install(self):
        missing = os.path.join(self.tmp, "gone")
        res, bundles = self._collect(missing)
        self.assertEqual(1, res.returncode)
        self.assertIn(missing, res.stderr)
        self.assertEqual([], bundles)


class TrackingStationIntroStageTests(unittest.TestCase):
    """The shell half of `[fixture] trackingStationIntroDone`: `stage_fixture` must set
    `tsComplete = True` in the STAGED COPY only, log it, and leave a spec that does
    not declare the key byte-identical."""

    SAVE = "\n".join([
        "GAME",
        "{",
        "\tSCENARIO",
        "\t{",
        "\t\tname = ScenarioNewGameIntro",
        "\t\tkscComplete = True",
        "\t\teditorComplete = True",
        "\t\ttsComplete = False",
        "\t}",
        "}",
        "",
    ])

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-tsintro-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "tsintro-template")
        os.makedirs(self.template, exist_ok=True)
        self.template_sfs = os.path.join(self.template, "persistent.sfs")
        with open(self.template_sfs, "wb") as fh:
            fh.write(self.SAVE.encode("utf-8"))
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "tsintro_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _stage(self, declared):
        spec = _make_spec(self.template, 30, 600)
        if declared:
            spec["fixture"]["trackingStationIntroDone"] = True
        ok, name, subkind = run.stage_fixture(spec, self.instance, FakeRuntime("pass"),
                                              self.logger)
        with open(os.path.join(self.instance, "saves", name, "persistent.sfs"),
                  "rb") as fh:
            staged = fh.read().decode("utf-8")
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            log = fh.read()
        return ok, subkind, staged, log

    def test_the_declared_key_reaches_the_staged_save_only(self):
        before = open(self.template_sfs, "rb").read()
        ok, subkind, staged, log = self._stage(True)
        self.assertTrue(ok)
        self.assertEqual("", subkind)
        # Both other intros are done in this save, so the node goes (stock's own
        # end state once all three are complete).
        self.assertEqual("GAME\n{\n}\n", staged)
        self.assertIn("trackingStationIntroDone patched tsComplete False->True; "
                      "ScenarioNewGameIntro removed", log)
        self.assertEqual(before, open(self.template_sfs, "rb").read())

    def test_undeclared_stages_byte_identical(self):
        ok, _subkind, staged, log = self._stage(False)
        self.assertTrue(ok)
        self.assertEqual(self.SAVE, staged)
        self.assertNotIn("trackingStationIntroDone", log)


class LiveStateStageTests(unittest.TestCase):
    """The shell half of `[[fixture.liveState]]`: `stage_fixture` must patch the
    STAGED COPY (never the committed template), log one line per entry, and FAIL
    CLOSED pre-boot on any declaration these bytes cannot satisfy.

    The failure this class exists to rule out is the expensive one: a patch that
    silently did nothing, a lane that then measures the UNPATCHED fixture, and a
    green run that proves the opposite of what its header claims. Every cell
    below is therefore about the OBSERVABLE effect on disk, not about the pure
    function (which `test_savepatch.py` covers on its own)."""

    SAVE = "\n".join([
        "GAME",
        "{",
        "\tFLIGHTSTATE",
        "\t{",
        "\t\tactiveVessel = 0",
        "\t\tVESSEL",
        "\t\t{",
        "\t\t\tname = Depot",
        "\t\t\tpersistentId = 4242",
        "\t\t\tPART",
        "\t\t\t{",
        "\t\t\t\tname = tank",
        "\t\t\t\tRESOURCE",
        "\t\t\t\t{",
        "\t\t\t\t\tname = LiquidFuel",
        "\t\t\t\t\tamount = 200",
        "\t\t\t\t\tmaxAmount = 400",
        "\t\t\t\t}",
        "\t\t\t}",
        "\t\t}",
        "\t}",
        "}",
        "",
    ])

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-livestate-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "livestate-template")
        os.makedirs(self.template, exist_ok=True)
        self.template_sfs = os.path.join(self.template, "persistent.sfs")
        with open(self.template_sfs, "wb") as fh:
            fh.write(self.SAVE.encode("utf-8"))
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "livestate_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self, live_state):
        spec = _make_spec(self.template, 30, 600)
        if live_state is not None:
            spec["fixture"]["liveState"] = live_state
        return spec

    def _staged_sfs(self, name):
        with open(os.path.join(self.instance, "saves", name, "persistent.sfs"),
                  "rb") as fh:
            return fh.read().decode("utf-8")

    def _log(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_declared_entry_reaches_the_staged_save(self):
        ok, name, subkind = run.stage_fixture(
            self._spec([{"pid": 4242, "resources": {"LiquidFuel": 0}}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertTrue(ok)
        self.assertEqual("", subkind)
        self.assertIn("\t\t\t\t\tamount = 0", self._staged_sfs(name))
        self.assertIn("liveState patched pid=4242 name=Depot "
                      "resources=[LiquidFuel 200->0] inventory=keep", self._log())

    def test_the_committed_template_is_never_written(self):
        before = open(self.template_sfs, "rb").read()
        run.stage_fixture(self._spec([{"pid": 4242, "resources": {"LiquidFuel": 0}}]),
                          self.instance, FakeRuntime("pass"), self.logger)
        self.assertEqual(before, open(self.template_sfs, "rb").read(),
                         "the patch must land on the STAGED COPY only")

    def test_no_block_leaves_the_save_byte_identical(self):
        ok, name, _ = run.stage_fixture(self._spec(None), self.instance,
                                        FakeRuntime("pass"), self.logger)
        self.assertTrue(ok)
        self.assertEqual(self.SAVE, self._staged_sfs(name),
                         "a spec declaring nothing must stage exactly as before "
                         "this mechanism existed")
        self.assertNotIn("liveState", self._log())

    def test_an_unsatisfiable_entry_fails_closed_at_stage_time(self):
        # 401 over a 400 maxAmount. The abort must name the cause and the run
        # must classify INVALID(staging) with KSP never launched.
        ok, _name, subkind = run.stage_fixture(
            self._spec([{"pid": 4242, "resources": {"LiquidFuel": 401}}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        self.assertIn("exceeds maxAmount", self._log())

    def test_an_unknown_pid_fails_closed(self):
        ok, _name, subkind = run.stage_fixture(
            self._spec([{"pid": 999999, "resources": {"LiquidFuel": 0}}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)

    def test_a_full_attempt_terminates_invalid_without_booting(self):
        rt = FakeRuntime("pass")
        result = run.run_attempt(
            self._spec([{"pid": 4242, "resources": {"LiquidFuel": 401}}]),
            self.instance, self.tmp, rt, attempt=1, prior_boot_crashed=False,
            logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("staging", result["subkind"])
        self.assertEqual(0, rt.launch_count,
                         "an unsatisfiable liveState declaration must never boot KSP")

    def test_restaging_is_idempotent(self):
        # stage_fixture rmtree's + re-copies, so the patch is applied to a FRESH
        # copy every attempt. A retry must produce the same bytes, not a
        # doubly-patched save.
        spec = self._spec([{"pid": 4242, "resources": {"LiquidFuel": 100}}])
        ok, name, _ = run.stage_fixture(spec, self.instance, FakeRuntime("pass"),
                                        self.logger)
        first = self._staged_sfs(name)
        ok2, name2, _ = run.stage_fixture(spec, self.instance, FakeRuntime("pass"),
                                          self.logger)
        self.assertTrue(ok and ok2)
        self.assertEqual(first, self._staged_sfs(name2))


class RemovalAndCareerStageTests(unittest.TestCase):
    """The shell half of the 2026-09-03 `remove = true` staging mode (its sibling
    `[fixture.career] funds` was retired with supply-route money, todo
    LOGISTICS-WITHOUT-MONEY).

    Same standard as `LiveStateStageTests`: every cell is about the OBSERVABLE
    effect on the STAGED COPY and about failing closed pre-boot, because the
    expensive failure mode is a declaration that quietly did nothing and a lane
    that then measured the unpatched fixture."""

    SAVE = "\n".join([
        "GAME",
        "{",
        "\tSCENARIO",
        "\t{",
        "\t\tname = Funding",
        "\t\tfunds = 11000",
        "\t}",
        "\tFLIGHTSTATE",
        "\t{",
        "\t\tactiveVessel = 0",
        "\t\tVESSEL",
        "\t\t{",
        "\t\t\tname = Focus",
        "\t\t\tpersistentId = 4242",
        "\t\t}",
        "\t\tVESSEL",
        "\t\t{",
        "\t\t\tname = Endpoint",
        "\t\t\tpersistentId = 777",
        "\t\t}",
        "\t}",
        "}",
        "",
    ])

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-removecareer-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "removecareer-template")
        os.makedirs(self.template, exist_ok=True)
        self.template_sfs = os.path.join(self.template, "persistent.sfs")
        with open(self.template_sfs, "wb") as fh:
            fh.write(self.SAVE.encode("utf-8"))
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "removecareer_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self, live_state=None):
        spec = _make_spec(self.template, 30, 600)
        if live_state is not None:
            spec["fixture"]["liveState"] = live_state
        return spec

    def _staged_sfs(self, name):
        with open(os.path.join(self.instance, "saves", name, "persistent.sfs"),
                  "rb") as fh:
            return fh.read().decode("utf-8")

    def _log(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_removal_reaches_the_staged_save(self):
        ok, name, subkind = run.stage_fixture(
            self._spec(live_state=[{"pid": 777, "remove": True}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertTrue(ok)
        self.assertEqual("", subkind)
        staged = self._staged_sfs(name)
        self.assertNotIn("persistentId = 777", staged)
        self.assertIn("persistentId = 4242", staged)
        self.assertIn("liveState patched pid=777 name=Endpoint removed=1", self._log())

    def test_removing_the_focused_vessel_fails_closed(self):
        ok, _name, subkind = run.stage_fixture(
            self._spec(live_state=[{"pid": 4242, "remove": True}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        self.assertIn("focused vessel (activeVessel = 0)", self._log())

    def test_removing_an_unknown_pid_terminates_invalid_without_booting(self):
        """The whole-attempt shape of the refusal: a `remove` naming a pid the
        save does not carry is INVALID(staging) with KSP never launched, the same
        contract `LiveStateStageTests` pins for an unsatisfiable `resources`."""
        rt = FakeRuntime("pass")
        result = run.run_attempt(
            self._spec(live_state=[{"pid": 999999, "remove": True}]),
            self.instance, self.tmp, rt, attempt=1, prior_boot_crashed=False,
            logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("staging", result["subkind"])
        self.assertEqual(0, rt.launch_count,
                         "a removal of a vessel the save does not carry must never boot KSP")
        self.assertIn("found 0", self._log())

    def test_the_committed_template_is_never_written(self):
        before = open(self.template_sfs, "rb").read()
        run.stage_fixture(self._spec(live_state=[{"pid": 777, "remove": True}]),
                          self.instance, FakeRuntime("pass"), self.logger)
        self.assertEqual(before, open(self.template_sfs, "rb").read())

    def test_no_declaration_leaves_the_save_byte_identical(self):
        ok, name, _ = run.stage_fixture(self._spec(), self.instance,
                                        FakeRuntime("pass"), self.logger)
        self.assertTrue(ok)
        self.assertEqual(self.SAVE, self._staged_sfs(name))


class FillStageTests(unittest.TestCase):
    """The shell half of the `fill` staging key (the 2026-09-06 addition).

    Same standard as `LiveStateStageTests` and `RemovalAndCareerStageTests`:
    every cell is about the OBSERVABLE effect on the STAGED COPY and about
    failing closed pre-boot. What makes this key worth its own class is that it
    is the first one that ADDS lines to the save rather than rewriting one, so
    "the patch reached the staged file" and "the committed template is untouched"
    are two different sizes of claim here.

    The synthetic save carries ONE container with slot 0 occupied and a declared
    capacity of 3, so a fill must place exactly two clones - at slots 1 and 2 -
    and the third `evaChute` in the resulting `inventory` CSV is what says the
    key ran at all."""

    SAVE = "\n".join([
        "GAME",
        "{",
        "\tFLIGHTSTATE",
        "\t{",
        "\t\tactiveVessel = 0",
        "\t\tVESSEL",
        "\t\t{",
        "\t\t\tname = Depot",
        "\t\t\tpersistentId = 4242",
        "\t\t\tPART",
        "\t\t\t{",
        "\t\t\t\tname = box",
        "\t\t\t\tMODULE",
        "\t\t\t\t{",
        "\t\t\t\t\tname = ModuleInventoryPart",
        "\t\t\t\t\tstagingEnabled = True",
        "\t\t\t\t\tinventory = evaChute",
        "\t\t\t\t\tSTOREDPARTS",
        "\t\t\t\t\t{",
        "\t\t\t\t\t\tSTOREDPART",
        "\t\t\t\t\t\t{",
        "\t\t\t\t\t\t\tslotIndex = 0",
        "\t\t\t\t\t\t\tpartName = evaChute",
        "\t\t\t\t\t\t\tPART",
        "\t\t\t\t\t\t\t{",
        "\t\t\t\t\t\t\t\tname = evaChute",
        "\t\t\t\t\t\t\t\tpersistentId = 3481622660",
        "\t\t\t\t\t\t\t}",
        "\t\t\t\t\t\t}",
        "\t\t\t\t\t}",
        "\t\t\t\t}",
        "\t\t\t}",
        "\t\t}",
        "\t}",
        "}",
        "",
    ])

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-fill-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fill-template")
        os.makedirs(self.template, exist_ok=True)
        self.template_sfs = os.path.join(self.template, "persistent.sfs")
        with open(self.template_sfs, "wb") as fh:
            fh.write(self.SAVE.encode("utf-8"))
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(
            os.path.join(run.RESULTS_DIR, "fill_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self, live_state):
        spec = _make_spec(self.template, 30, 600)
        spec["fixture"]["liveState"] = live_state
        return spec

    def _staged_sfs(self, name):
        with open(os.path.join(self.instance, "saves", name, "persistent.sfs"),
                  "rb") as fh:
            return fh.read().decode("utf-8")

    def _log(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_declared_fill_reaches_the_staged_save(self):
        ok, name, subkind = run.stage_fixture(
            self._spec([{"pid": 4242,
                         "fill": {"part": "evaChute", "slots": 3}}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertTrue(ok)
        self.assertEqual("", subkind)
        staged = self._staged_sfs(name)
        self.assertIn("\t\t\t\t\tinventory = evaChute,evaChute,evaChute", staged)
        self.assertIn("\t\t\t\t\t\t\tslotIndex = 1", staged)
        self.assertIn("\t\t\t\t\t\t\tslotIndex = 2", staged)
        self.assertEqual(3, staged.count("partName = evaChute"))
        # The two clones carry fresh ids; the committed one keeps its own.
        self.assertIn("persistentId = 3481622660", staged)
        self.assertIn("persistentId = %d"
                      % savepatch.FILL_CLONE_PERSISTENT_ID_BASE, staged)
        self.assertIn("liveState patched pid=4242 name=Depot resources=[-] "
                      "inventory=keep fill=evaChute x2 slots=3 [c0s1,c0s2] "
                      "from this vessel's own container (slot 0)", self._log())

    def test_the_committed_template_is_never_written(self):
        before = open(self.template_sfs, "rb").read()
        run.stage_fixture(
            self._spec([{"pid": 4242,
                         "fill": {"part": "evaChute", "slots": 3}}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertEqual(before, open(self.template_sfs, "rb").read(),
                         "the fill must land on the STAGED COPY only")

    def test_restaging_is_idempotent(self):
        """`stage_fixture` rmtree's and re-copies, so the fill applies to a FRESH
        copy every attempt. A retry must produce the same bytes - not a save with
        four `evaChute`s and a clone id that walked."""
        spec = self._spec([{"pid": 4242,
                            "fill": {"part": "evaChute", "slots": 3}}])
        ok, name, _ = run.stage_fixture(spec, self.instance,
                                        FakeRuntime("pass"), self.logger)
        first = self._staged_sfs(name)
        ok2, name2, _ = run.stage_fixture(spec, self.instance,
                                          FakeRuntime("pass"), self.logger)
        self.assertTrue(ok and ok2)
        self.assertEqual(first, self._staged_sfs(name2))

    def test_a_fill_with_no_free_slot_terminates_invalid_without_booting(self):
        """The no-op refusal, in its whole-attempt form. `slots = 1` leaves the
        single occupied slot with nothing free, and a declaration that reads as
        "fill it" while patching nothing is exactly what this mechanism fails
        closed on."""
        rt = FakeRuntime("pass")
        result = run.run_attempt(
            self._spec([{"pid": 4242,
                         "fill": {"part": "evaChute", "slots": 1}}]),
            self.instance, self.tmp, rt, attempt=1, prior_boot_crashed=False,
            logger=self.logger)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("staging", result["subkind"])
        self.assertEqual(0, rt.launch_count,
                         "a fill that would place nothing must never boot KSP")
        self.assertIn("would place nothing", self._log())

    def test_a_fill_naming_an_absent_part_fails_closed(self):
        ok, _name, subkind = run.stage_fixture(
            self._spec([{"pid": 4242,
                         "fill": {"part": "evaScienceKit", "slots": 3}}]),
            self.instance, FakeRuntime("pass"), self.logger)
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        self.assertIn("has no template in this save", self._log())


class WarpToUTSmokeTests(unittest.TestCase):
    """WarpToUT over the REAL run loop (fake runtime): the RF-12 phase-4 verb.

    THE POINT OF THE VERB, restated here because a reader of this file will
    otherwise see a second TimeJump: TimeJump is an EPOCH SHIFT (the clock moves,
    the vessel stays put), which is precisely why RF-12's reading run could not
    crash a re-fly and filed RF12-NO-SEAM-PATH-CONCLUDES-A-REFLY-IN-FLIGHT.
    WarpToUT drives the stock rails ladder so the world SIMULATES forward.

    Three legs. The happy path proves the target reaches the wire and the run
    passes with the `warptout complete` line the lanes pin. The maxRate leg proves
    the optional cap rides the same wire. The refusal leg proves the verb is
    FAIL-CLOSED on its target - a step with no `ut` is REJECTED, and a spec that
    expects OK there classifies driver-INVALID rather than sliding through."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-warp-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "warp_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self, args=None, expect="OK"):
        spec = _make_spec(self.template, 30, 2400)
        spec["id"] = "SMOKE-warptout"
        spec["driver"]["steps"] = [
            {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
             "expect": "OK", "budget": 300},
            {"cmd": "WarpToUT", "args": args if args is not None else {"ut": "1200"},
             "expect": expect, "budget": 300},
            {"cmd": "FlushAndQuit", "expect": "OK"},
        ]
        # No RunTests step, so the required pin must not name BATCH_COMPLETE (the
        # batch-owner rule refuses a spec that demands one with nobody to own it).
        spec["expectations"]["logContracts"]["required"] = (
            ["warptout complete reachedUT=1200"] if expect == "OK" else [])
        return spec

    def _run(self, spec, mode="pass", **kwargs):
        rt = FakeRuntime(mode, **kwargs)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def _commands_written(self):
        path = os.path.join(self.instance, "parsek-test-commands.txt")
        if not os.path.isfile(path):
            return []
        with open(path, "r", encoding="utf-8") as fh:
            return [l.strip() for l in fh if l.strip()]

    def test_the_target_reaches_the_wire_and_the_run_passes(self):
        result, _ = self._run(self._spec())
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"],
                                                         result.get("subkind")))
        self.assertTrue(result["driver"]["allExpectedMet"])
        line = next(l for l in self._commands_written() if "cmd=WarpToUT" in l)
        self.assertIn("ut=1200", line)
        # The terminal payload distinguishes a real warp from a clamped wait.
        responses = os.path.join(self.instance, "parsek-test-responses.txt")
        with open(responses, "r", encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("cmd=WarpToUT verdict=OK", body)
        self.assertIn("maxRate=1", body)

    def test_the_optional_rate_cap_rides_the_same_wire(self):
        result, _ = self._run(self._spec(args={"ut": "1200", "maxRate": "100"}))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        line = next(l for l in self._commands_written() if "cmd=WarpToUT" in l)
        self.assertIn("maxRate=100", line)

    def test_a_targetless_step_is_refused_and_reds_the_driver(self):
        # FAIL-CLOSED: the seam refuses rather than warping somewhere arbitrary, and
        # a spec that expected OK is a driver-INVALID, never a quiet pass.
        result, _ = self._run(self._spec(args={}))
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        row = next(s for s in result["driver"]["steps"] if s.get("cmd") == "WarpToUT")
        self.assertEqual("REJECTED", row["verdict"])
        self.assertFalse(row["met"])


class RuntimeHandleSmokeTests(unittest.TestCase):
    """R10 over the REAL run loop (fake runtime): the runtime -> spec data path.

    Three things are proven, and the second and third are the load-bearing ones.

    THE HAPPY PATH: a spec lists a handle family it could not know in advance
    (`ListHandles kind=rewindpoints`, labelled) and a LATER step names one member
    of that payload (`InvokeRewind rp=${handles.rp0}`). The proof is MECHANICAL
    rather than "the run went green": the command file must carry the LISTED id
    literally, and the stub echoes that same id back on the InvokeRewind response,
    so the id the run acted on and the id it listed sit side by side.

    THE RUNTIME-MISS NEGATIVE CONTROL: a reference to a field the verb does not
    emit must NOT put a literal `${...}` on the wire. The step line is never
    written, no later step runs, and the attempt classifies
    INVALID(driver-unresolved-handle) - deliberately NOT the KILLED a watchdog
    kill would otherwise produce, because KILLED outranks the driver subkind in
    classify_verdict and would mask the reference that failed.

    THE STATIC NEGATIVE CONTROL: a reference to a label that does not exist is
    caught by validate_spec, so it costs ZERO KSP boots."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-handles-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "handles_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    # The id the fake seam's rewindpoints family enumerates. Named once so the
    # assertions below compare against the STUB's payload, not a retyped literal.
    LISTED_RP = "rp_fake0000000000000000000000000001"

    def _handle_spec(self, ref="${handles.rp0}"):
        """LoadGame -> ListHandles(label=handles) -> InvokeRewind(ref) -> FlushAndQuit.
        No RunTests step, so the required pin must not name BATCH_COMPLETE (the
        batch-owner rule rejects a spec that demands one with nobody to own it)."""
        spec = _make_spec(self.template, 30, 2400)
        spec["id"] = "SMOKE-handles"
        spec["driver"]["steps"] = [
            {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
             "expect": "OK", "budget": 300},
            {"cmd": "ListHandles", "args": {"kind": "rewindpoints"},
             "label": "handles", "expect": "OK"},
            {"cmd": "InvokeRewind", "args": {"rp": ref, "slot": "0"},
             "expect": "OK", "budget": 300},
            {"cmd": "FlushAndQuit", "expect": "OK"},
        ]
        spec["expectations"]["logContracts"]["required"] = [
            "listhandles kind=rewindpoints count=1 truncated=false"]
        return spec

    def _refused_producer_spec(self):
        """The same shape with the producer's REQUIRED `kind=` arg dropped, so the
        fake seam answers `REJECTED kind-arg-missing` exactly as the real one does.

        Built by hand because a kind-less ListHandles is a STATIC fault validate_spec
        refuses: run_attempt does not validate (the admission tier above it does), so
        driving it here is the only way to reach the runtime shape a REFUSED producer
        makes -- every reference validate_spec admits names a step that expects OK, so
        no admissible spec can produce it.

        The log pin goes with the arg: the fake writes the `listhandles` line only on
        the OK path, and this leg is about the SUBKIND, not a contract row (which is
        SKIPPED on an invalid driver anyway)."""
        spec = self._handle_spec()
        spec["id"] = "SMOKE-handles-refused"
        spec["driver"]["steps"][1]["args"] = {}
        spec["expectations"]["logContracts"]["required"] = []
        return spec

    def _mission_handle_spec(self):
        """The harness -> mission bridge: a pre-mission ListHandles feeds a
        missionParams value, substituted immediately before spawn_mission."""
        spec = _make_autopilot_spec(self.template, 30, 2400)
        spec["id"] = "SMOKE-handles-mission"
        spec["driver"]["missionParams"]["rewindPointId"] = "${handles.rp0}"
        spec["driver"]["steps"].insert(
            2, {"cmd": "ListHandles", "args": {"kind": "rewindpoints"},
                "label": "handles", "expect": "OK"})
        return spec

    def _run(self, spec, mode="pass", **kwargs):
        rt = FakeRuntime(mode, **kwargs)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def _commands_written(self):
        path = os.path.join(self.instance, "parsek-test-commands.txt")
        if not os.path.isfile(path):
            return []
        with open(path, "r", encoding="utf-8") as fh:
            return [l.strip() for l in fh if l.strip()]

    def _step_row(self, result, cmd):
        return next(s for s in result["driver"]["steps"] if s.get("cmd") == cmd)

    # ---- the happy path --------------------------------------------------

    def test_a_listed_handle_reaches_the_wire_and_the_run_passes(self):
        result, _ = self._run(self._handle_spec())
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"],
                                                         result.get("subkind")))
        self.assertTrue(result["driver"]["allExpectedMet"])

        # THE PROOF: the command file carries the LISTED id literally, not the token.
        lines = self._commands_written()
        rewind = next(l for l in lines if "cmd=InvokeRewind" in l)
        self.assertIn("rp=%s" % self.LISTED_RP, rewind)
        self.assertNotIn("${", rewind)
        # ... and the same id came back on the stub's echo, so the acted-on id and
        # the listed id are the same object in the collected channel.
        responses = os.path.join(self.instance, "parsek-test-responses.txt")
        with open(responses, "r", encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("cmd=InvokeRewind verdict=OK", body)
        self.assertIn("rp=%s" % self.LISTED_RP, body)

    def test_the_result_record_carries_the_capture_and_the_substitution(self):
        result, _ = self._run(self._handle_spec())
        listed = self._step_row(result, "ListHandles")
        self.assertEqual(self.LISTED_RP, listed["captured"]["rp0"])
        self.assertEqual("rewindpoints", listed["captured"]["kind"])
        # The four envelope keys never land in a capture.
        for envelope in ("id", "cmd", "verdict", "seq"):
            self.assertNotIn(envelope, listed["captured"])
        rewind = self._step_row(result, "InvokeRewind")
        self.assertEqual([{"arg": "rp", "ref": "${handles.rp0}",
                           "value": self.LISTED_RP}],
                         rewind["substitutions"])

    def test_a_step_that_captures_and_substitutes_nothing_keeps_its_old_row(self):
        # THE BYTE-IDENTICAL GUARANTEE: a step with no payload and no reference must
        # carry exactly the five pre-R10 keys, or every existing result record moved.
        result, _ = self._run(self._handle_spec())
        quit_row = self._step_row(result, "FlushAndQuit")
        self.assertEqual({"cmd", "id", "expect", "verdict", "met"}, set(quit_row))

    def test_the_harness_log_names_the_capture_and_the_substitution(self):
        self._run(self._handle_spec())
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            body = fh.read()
        self.assertIn("captured id=0002 label=handles fields=", body)
        self.assertIn("substituted id=0003 arg=rp ref=${handles.rp0} value=%s"
                      % self.LISTED_RP, body)

    # ---- the runtime-miss negative control -------------------------------

    def test_an_unknown_field_reds_driver_unresolved_handle_and_writes_no_line(self):
        result, _ = self._run(self._handle_spec(ref="${handles.nosuchfield}"))
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual(hlib.DRIVER_UNRESOLVED_HANDLE_SUBKIND, result["subkind"])
        # NOT a KILLED: the process tree came down, but the attempt is recorded under
        # the driver stage so the subkind survives classify_verdict's precedence.
        self.assertFalse(result["kspExit"]["killed"])
        # The reference never reached the wire, and neither did anything after it.
        lines = self._commands_written()
        self.assertFalse(any("cmd=InvokeRewind" in l for l in lines),
                         "the unresolved step's line must NOT be written: %s" % lines)
        self.assertFalse(any("cmd=FlushAndQuit" in l for l in lines),
                         "no later step may run after an unresolved handle: %s" % lines)
        self.assertFalse(any("${" in l for l in lines),
                         "a literal ${} must never reach the channel: %s" % lines)
        # The failing reference is named in the record, on the step and once at the
        # verifier level, so a reader does not have to reconstruct it from the log.
        rewind = self._step_row(result, "InvokeRewind")
        self.assertEqual("${handles.nosuchfield}", rewind["unresolvedHandle"]["ref"])
        self.assertEqual("${handles.nosuchfield}",
                         result["verifiers"]["unresolvedHandle"]["ref"])
        self.assertEqual("0003", result["verifiers"]["unresolvedHandle"]["id"])

    def test_the_unresolved_verdict_is_not_retried(self):
        result, _ = self._run(self._handle_spec(ref="${handles.nosuchfield}"))
        verdict = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        self.assertFalse(hlib.should_retry(verdict, 1, "once"),
                         "a second boot cannot grow a field the verb does not emit")

    def test_the_unresolved_row_names_the_no_such_field_cause(self):
        # The kind is what run_verifiers branches on, so it must be in the durable
        # record on BOTH surfaces a reader has: the step row and the verifier row.
        result, _ = self._run(self._handle_spec(ref="${handles.nosuchfield}"))
        self.assertEqual(hlib.UNRESOLVED_HANDLE_NO_SUCH_FIELD,
                         self._step_row(result, "InvokeRewind")["unresolvedHandle"]["kind"])
        self.assertEqual(hlib.UNRESOLVED_HANDLE_NO_SUCH_FIELD,
                         result["verifiers"]["unresolvedHandle"]["kind"])

    # ---- the REFUSED-producer control (the swallowed-refusal regression) --

    def test_a_refused_producer_keeps_its_own_retryable_subkind(self):
        """THE M1 REGRESSION, as the drive now reaches it. When the producer REFUSES,
        the record must blame the refusal, never the consumer that would have been
        unresolvable as a consequence (driver-unresolved-handle is deliberately
        non-retryable, so blaming the consumer would lose the retry a refusal earns).

        Since SEAM-DRIVER-KEEPS-DRIVING-AFTER-A-REFUSED-STEP the drive stops AT the
        refused producer: the consumer is skipped (reason step-unmet) instead of being
        reached and found unresolvable, and FlushAndQuit still brings KSP down. The
        run_verifiers no-payload rule stays for the one shape that still reaches it, a
        NON-gating post-mission producer on a MISSION-OK run.

        `kind-arg-missing` is deliberately absent from _SEAM_REFUSAL_SUBKINDS, so the
        mapping falls back to the coarse driver-verdict-mismatch -- retryable."""
        result, _ = self._run(self._refused_producer_spec())
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("driver-verdict-mismatch", result["subkind"],
                         "the PRODUCER's refusal owns the stage, not the consumer")
        self.assertNotEqual(hlib.DRIVER_UNRESOLVED_HANDLE_SUBKIND, result["subkind"])
        # Retryable, both ways it is asked: should_retry over the recorded subkind,
        # and classify_verdict's own flag for the same driver stage.
        self.assertTrue(hlib.should_retry(
            hlib.Verdict(result["verdict"], result["subkind"], True, ""), 1, "once"))
        classified = hlib.classify_verdict(
            {"valid": False, "stage_subkind": result["subkind"]}, {}, {}, 1, "once")
        self.assertEqual(result["subkind"], classified.subkind)
        self.assertTrue(classified.retryable)
        # NOT a KILLED: the cleanup quit ran, so the driver stage is what is blamed.
        self.assertFalse(result["kspExit"]["killed"])
        lines = self._commands_written()
        self.assertFalse(any("${" in l for l in lines),
                         "a literal ${} must never reach the channel: %s" % lines)
        self.assertFalse(any("cmd=InvokeRewind" in l for l in lines),
                         "nothing after the refused producer may be driven: %s" % lines)
        self.assertTrue(any("cmd=FlushAndQuit" in l for l in lines),
                        "the cleanup quit must still run: %s" % lines)
        # The consumer was never reached, so it is a skipped row, not an unresolved one.
        self.assertNotIn("unresolvedHandle", result["verifiers"])
        self.assertEqual([("0003", "InvokeRewind", hlib.TAIL_SKIP_REASON_STEP_UNMET)],
                         [(r["id"], r["cmd"], r["reason"])
                          for r in result["driver"]["skippedTailSteps"]])
        # The producer's own row shows WHY the drive stopped.
        self.assertEqual("REJECTED", self._step_row(result, "ListHandles")["verdict"])
        self.assertEqual("0002", result["verifiers"]["unmetStepTail"]["stoppedAt"]["id"])

    # ---- the static negative control -------------------------------------

    def test_an_unknown_label_is_spec_invalid_with_zero_boots(self):
        spec = self._handle_spec(ref="${nosuchlabel.rp0}")
        validation = hlib.validate_spec(spec, {})
        self.assertFalse(validation.ok)
        self.assertTrue(any("names no step label" in e for e in validation.errors),
                        list(validation.errors))
        rt = FakeRuntime("pass")
        run._write_invalid_spec_result(spec, list(validation.errors), rt, self.logger)
        jsons = [f for f in os.listdir(run.RESULTS_DIR) if f.endswith(".json")]
        self.assertEqual(1, len(jsons), jsons)
        with open(os.path.join(run.RESULTS_DIR, jsons[0]), "r", encoding="utf-8") as fh:
            record = json.load(fh)
        self.assertEqual(hlib.VERDICT_INVALID, record["verdict"])
        self.assertEqual("spec-invalid", record["subkind"])
        # ZERO BOOTS: no exit code because no process was ever launched.
        self.assertIsNone(record["kspExit"]["code"])
        self.assertEqual(0, rt.launch_count)
        self.assertEqual([], self._commands_written())

    # ---- the stub's own honesty ------------------------------------------

    def test_the_fake_seam_answers_all_three_families_and_refuses_the_rest(self):
        """The stub is the ONLY ListHandles any headless test can drive, so its
        payload grammar has to stay the one the design specifies - a stub that
        quietly answered OK to every kind would make the capture legs vacuous."""
        import _fake_ksp
        for kind in ("rewindpoints", "committed", "active", "chains"):
            with self.subTest(kind=kind):
                payload = _fake_ksp._list_handles_payload(kind)
                self.assertIsNotNone(payload)
                self.assertIn("truncated=false", payload)
        # Fail-closed and CASE-SENSITIVE, mirroring the seam's own ParseKind.
        for bad in ("RewindPoints", "rewind-points", "", "trees"):
            with self.subTest(bad=bad):
                self.assertIsNone(_fake_ksp._list_handles_payload(bad))

    # ---- the harness -> mission bridge -----------------------------------

    def test_a_mission_param_is_substituted_before_the_spawn(self):
        result, rt = self._run(self._mission_handle_spec(), mode="autopilot",
                               mission_mode="echoparams")
        self.assertEqual(1, rt.mission_spawn_count)
        # What run.py actually PASSED, read back out of the stub's own artifact.
        mission_result = os.path.join(run.RESULTS_DIR,
                                      "%s_mission.json" % result["runId"])
        with open(mission_result, "r", encoding="utf-8") as fh:
            received = json.load(fh)["receivedParams"]
        self.assertEqual(self.LISTED_RP, received["rewindPointId"])
        # ... and the mission row records the substitution that produced it.
        mrow = next(s for s in result["driver"]["steps"] if s.get("phase") == "mission")
        self.assertEqual([{"arg": "rewindPointId", "ref": "${handles.rp0}",
                           "value": self.LISTED_RP}],
                         mrow["paramSubstitutions"])

    def test_an_unresolvable_mission_param_spawns_nothing(self):
        spec = self._mission_handle_spec()
        spec["driver"]["missionParams"]["rewindPointId"] = "${handles.nosuchfield}"
        result, rt = self._run(spec, mode="autopilot", mission_mode="echoparams")
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual(hlib.DRIVER_UNRESOLVED_HANDLE_SUBKIND, result["subkind"])
        self.assertEqual(0, rt.mission_spawn_count,
                         "an unresolved param must stop the spawn, not fly a mission "
                         "with a literal ${} in its params")
        self.assertFalse(result["kspExit"]["killed"])


class UnmetStepStopSmokeTests(unittest.TestCase):
    """The step-unmet drive stop over the real run loop (todo
    SEAM-DRIVER-KEEPS-DRIVING-AFTER-A-REFUSED-STEP). The incident: IR-2's
    LaunchFromEditor came back REJECTED and run.py drove the remaining 20 steps from
    the editor anyway, each scene-gated verb deferring to its own timeout, about 711 s
    per attempt. These cells assert on the COMMAND CHANNEL FILE, the only artifact
    that proves a command was never sent."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-stepstop-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "stepstop_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self, refuse):
        """LoadGame -> ListHandles (REJECTED kind-arg-missing when `refuse`) ->
        MissionMark -> TimeJump -> StopRecording -> FlushAndQuit."""
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-stepstop"
        spec["driver"]["steps"] = [
            {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
             "expect": "OK", "budget": 30},
            {"cmd": "ListHandles", "args": {} if refuse else {"kind": "rewindpoints"},
             "expect": "OK"},
            {"cmd": "MissionMark", "args": {"label": "after"}, "expect": "OK"},
            {"cmd": "TimeJump", "args": {"ut": "1600"}, "expect": "OK"},
            {"cmd": "StopRecording", "expect": "OK"},
            {"cmd": "FlushAndQuit", "expect": "OK"},
        ]
        spec["expectations"]["logContracts"]["required"] = []
        return spec

    def _run(self, refuse):
        rt = FakeRuntime("pass")
        result = run.run_attempt(self._spec(refuse), self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        path = os.path.join(self.instance, "parsek-test-commands.txt")
        with open(path, "r", encoding="utf-8") as fh:
            verbs = [tok[4:] for l in fh for tok in l.split() if tok.startswith("cmd=")]
        return result, verbs

    def test_a_refused_step_stops_the_drive_but_still_quits_cleanly(self):
        result, verbs = self._run(refuse=True)
        self.assertEqual(["LoadGame", "ListHandles", "StopRecording", "FlushAndQuit"], verbs)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("driver-verdict-mismatch", result["subkind"])
        self.assertFalse(result["kspExit"]["killed"])
        skipped = result["driver"]["skippedTailSteps"]
        self.assertEqual([("0003", "MissionMark", "inert"),
                          ("0004", "TimeJump", "world-mutating")],
                         [(r["id"], r["cmd"], r["role"]) for r in skipped])
        self.assertEqual({hlib.TAIL_SKIP_REASON_STEP_UNMET}, {r["reason"] for r in skipped})
        # The skipped steps are not seam verdict misses.
        self.assertEqual(["LoadGame", "ListHandles", "StopRecording", "FlushAndQuit"],
                         [r["cmd"] for r in result["driver"]["steps"]])
        row = result["verifiers"]["unmetStepTail"]
        self.assertEqual("SKIPPED", row["status"])
        self.assertEqual(hlib.TAIL_SKIP_REASON_STEP_UNMET, row["reason"])
        self.assertEqual({"id": "0002", "cmd": "ListHandles", "verdict": "REJECTED",
                          "msg": "kind-arg-missing", "subkind": "driver-verdict-mismatch"},
                         row["stoppedAt"])
        self.assertNotIn("unmetMissionTail", result["verifiers"])

    def test_a_clean_run_drives_every_step_and_carries_no_skip_rows(self):
        result, verbs = self._run(refuse=False)
        self.assertEqual(["LoadGame", "ListHandles", "MissionMark", "TimeJump",
                          "StopRecording", "FlushAndQuit"], verbs)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"], result.get("subkind")))
        self.assertNotIn("skippedTailSteps", result["driver"])
        self.assertNotIn("unmetStepTail", result["verifiers"])


class KspGameplaySettingsStagingSmokeTests(unittest.TestCase):
    """`[runtime] kspSettings` end to end through run_attempt: the declaring lane
    boots KSP with the budget / declutter values in settings.cfg, the file is
    byte-identical afterwards, a lane that declares nothing never sees them, a
    leaked marker is healed by the next stage, and an apply the shell cannot make
    refuses the run pre-boot instead of flying it at the profile's values."""

    CFG = (b"VERSION = 1.12.5\r\n"
           b"MAX_VESSELS_BUDGET = 250\r\n"
           b"DECLUTTER_KSC = True\r\n"
           b"UI_SCALE = 1\r\n")

    class _Runtime(FakeRuntime):
        def __init__(self, mode):
            super().__init__(mode)
            self.settings_at_launch = None
            self.launched = False

        def launch(self, exe, args, env, cwd):
            self.launched = True
            path = os.path.join(cwd, "settings.cfg")
            if os.path.isfile(path):
                with open(path, "rb") as fh:
                    self.settings_at_launch = fh.read()
            return super().launch(exe, args, env, cwd)

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-gameplay-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self.settings = os.path.join(self.instance, "settings.cfg")
        self.marker = os.path.join(self.instance, hlib.KSP_GAMEPLAY_RESTORE_MARKER)
        with open(self.settings, "wb") as fh:
            fh.write(self.CFG)
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "gameplay_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, ksp_settings=None):
        spec = _make_spec(self.template, 30, 600)
        if ksp_settings:
            spec["runtime"]["kspSettings"] = ksp_settings
        rt = self._Runtime("pass")
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def _settings_bytes(self):
        with open(self.settings, "rb") as fh:
            return fh.read()

    def _log(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_declaring_run_boots_at_the_delta_and_leaves_the_file_byte_identical(self):
        result, rt = self._run({"MAX_VESSELS_BUDGET": 7, "DECLUTTER_KSC": False})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertIn(b"MAX_VESSELS_BUDGET = 7\r\n", rt.settings_at_launch)
        self.assertIn(b"DECLUTTER_KSC = False\r\n", rt.settings_at_launch)
        self.assertIn(b"UI_SCALE = 1\r\n", rt.settings_at_launch)
        self.assertEqual(self.CFG, self._settings_bytes())
        self.assertFalse(os.path.exists(self.marker))
        log = self._log()
        self.assertIn("gameplay-settings applied MAX_VESSELS_BUDGET=7 DECLUTTER_KSC=False", log)
        self.assertIn("gameplay-settings restored phase=teardown", log)

    def test_a_run_that_declares_nothing_never_touches_the_file(self):
        result, rt = self._run()
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertEqual(self.CFG, rt.settings_at_launch)
        self.assertEqual(self.CFG, self._settings_bytes())
        self.assertNotIn("gameplay-settings", self._log())

    def test_a_marker_left_by_a_killed_run_is_healed_by_the_next_stage(self):
        with open(self.settings, "wb") as fh:
            fh.write(self.CFG.replace(b"= 250", b"= 3"))
        with open(self.marker, "w", encoding="utf-8") as fh:
            fh.write(hlib.render_gameplay_restore_marker(
                hlib.read_ksp_settings_values(self.CFG.decode("ascii"),
                                              hlib.KSP_GAMEPLAY_SETTING_KEYS)))
        result, rt = self._run()
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertEqual(self.CFG, rt.settings_at_launch,
                         "a lane that declares nothing must not fly at a leaked budget")
        self.assertFalse(os.path.exists(self.marker))
        self.assertIn("gameplay-settings restored phase=stage", self._log())

    def test_a_failed_heal_refuses_even_a_lane_that_declares_nothing(self):
        """The leaked state a killed kspSettings run leaves, then a lane that declares
        NOTHING whose stage heal cannot write settings.cfg: it must be refused pre-boot,
        never boot on the leaked budget, and the marker must survive for the next heal."""
        leaked = self.CFG.replace(b"= 250", b"= 10")
        with open(self.settings, "wb") as fh:
            fh.write(leaked)
        with open(self.marker, "w", encoding="utf-8") as fh:
            fh.write(hlib.render_gameplay_restore_marker(
                hlib.read_ksp_settings_values(self.CFG.decode("ascii"),
                                              hlib.KSP_GAMEPLAY_SETTING_KEYS)))
        real_write = run._write_text_atomic
        settings = self.settings
        failures = []

        def failing_write(path, text):
            if path == settings:
                failures.append(path)
                raise OSError("forced settings.cfg write failure")
            return real_write(path, text)

        run._write_text_atomic = failing_write
        try:
            result, rt = self._run()
        finally:
            run._write_text_atomic = real_write
        self.assertTrue(failures, "the forced failure did not fire")
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("staging", result["subkind"])
        self.assertFalse(rt.launched, "KSP must not boot on the leaked MAX_VESSELS_BUDGET = 10")
        self.assertEqual(leaked, self._settings_bytes())
        self.assertTrue(os.path.exists(self.marker), "the marker is the only record of 250")
        self.assertIn("stage restore of a leftover marker failed", self._log())

    def test_a_declared_key_the_file_lacks_refuses_the_run(self):
        with open(self.settings, "wb") as fh:
            fh.write(self.CFG.replace(b"DECLUTTER_KSC = True\r\n", b""))
        before = self._settings_bytes()
        result, rt = self._run({"MAX_VESSELS_BUDGET": 7, "DECLUTTER_KSC": False})
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("staging", result["subkind"])
        self.assertFalse(rt.launched)
        self.assertEqual(before, self._settings_bytes())
        self.assertFalse(os.path.exists(self.marker))
        self.assertIn("carries no DECLUTTER_KSC line", self._log())

    def test_an_apply_that_cannot_be_made_refuses_the_run_pre_boot(self):
        real_write = run._write_text_atomic
        marker = self.marker

        def failing_write(path, text):
            if path == marker:
                raise OSError("forced marker write failure")
            return real_write(path, text)

        run._write_text_atomic = failing_write
        try:
            result, rt = self._run({"MAX_VESSELS_BUDGET": 7})
        finally:
            run._write_text_atomic = real_write
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("staging", result["subkind"])
        self.assertFalse(rt.launched, "KSP must not boot at the profile's budget")
        self.assertEqual(self.CFG, self._settings_bytes())


class ScreenResolutionStagingSmokeTests(unittest.TestCase):
    """`[runtime] screenResolution` end to end through run_attempt: the lane that
    declares it boots KSP with the size in settings.cfg, the file is byte-identical
    afterwards, a lane that declares nothing never sees it, and a restore marker a
    killed run left behind is healed by whichever run stages next."""

    CFG = (b"VERSION = 1.12.5\r\n"
           b"SCREEN_RESOLUTION_WIDTH = 1280\r\n"
           b"SCREEN_RESOLUTION_HEIGHT = 720\r\n"
           b"FULLSCREEN = False\r\n"
           b"UI_SCALE = 1\r\n")

    class _Runtime(FakeRuntime):
        """Records what settings.cfg held at the moment KSP was launched, and
        answers the desktop probe with a fixed value instead of the real desktop."""

        def __init__(self, mode, work=None):
            super().__init__(mode)
            self.work = work
            self.settings_at_launch = None
            self.marker_at_launch = None

        def desktop_work_area(self):
            return self.work

        def launch(self, exe, args, env, cwd):
            path = os.path.join(cwd, "settings.cfg")
            if os.path.isfile(path):
                with open(path, "rb") as fh:
                    self.settings_at_launch = fh.read()
            self.marker_at_launch = os.path.isfile(
                os.path.join(cwd, hlib.KSP_SCREEN_RESTORE_MARKER))
            return super().launch(exe, args, env, cwd)

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-screen-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self.settings = os.path.join(self.instance, "settings.cfg")
        self.marker = os.path.join(self.instance, hlib.KSP_SCREEN_RESTORE_MARKER)
        with open(self.settings, "wb") as fh:
            fh.write(self.CFG)
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "screen_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, screen=None, work=None):
        spec = _make_spec(self.template, 30, 600)
        if screen:
            spec["runtime"]["screenResolution"] = screen
        rt = self._Runtime("pass", work=work)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        return result, rt

    def _settings_bytes(self):
        with open(self.settings, "rb") as fh:
            return fh.read()

    def _log(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_declaring_run_boots_at_1080_and_leaves_the_file_byte_identical(self):
        result, rt = self._run("1920x1080", work=((2560, 1392), (16, 39)))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertIn(b"SCREEN_RESOLUTION_WIDTH = 1920\r\n", rt.settings_at_launch)
        self.assertIn(b"SCREEN_RESOLUTION_HEIGHT = 1080\r\n", rt.settings_at_launch)
        self.assertIn(b"FULLSCREEN = False\r\n", rt.settings_at_launch)
        self.assertTrue(rt.marker_at_launch, "the marker must exist while KSP runs")
        self.assertEqual(self.CFG, self._settings_bytes())
        self.assertFalse(os.path.exists(self.marker))
        self.assertIn("screen-resolution applied 1920x1080 windowed", self._log())

    def test_a_run_that_declares_nothing_never_touches_the_file(self):
        result, rt = self._run()
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertEqual(self.CFG, rt.settings_at_launch)
        self.assertFalse(rt.marker_at_launch)
        self.assertEqual(self.CFG, self._settings_bytes())
        self.assertNotIn("screen-resolution", self._log())

    def test_a_marker_left_by_a_killed_run_is_healed_by_the_next_stage(self):
        # The state a harness process killed mid-flight leaves: patched file plus
        # the marker holding the original values.
        with open(self.settings, "wb") as fh:
            fh.write(self.CFG.replace(b"1280", b"1920").replace(b"720", b"1080"))
        with open(self.marker, "w", encoding="utf-8") as fh:
            fh.write(hlib.render_screen_restore_marker(
                hlib.read_ksp_settings_values(self.CFG.decode("ascii"))))
        result, rt = self._run()  # a lane that declares nothing
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertEqual(self.CFG, rt.settings_at_launch,
                         "a non-census lane must not fly at the leaked census size")
        self.assertEqual(self.CFG, self._settings_bytes())
        self.assertFalse(os.path.exists(self.marker))
        self.assertIn("screen-resolution restored phase=stage", self._log())

    def test_a_small_desktop_clamps_and_warns(self):
        result, rt = self._run("1920x1080", work=((1920, 1040), (16, 39)))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertIn(b"SCREEN_RESOLUTION_WIDTH = 1904\r\n", rt.settings_at_launch)
        self.assertIn(b"SCREEN_RESOLUTION_HEIGHT = 1001\r\n", rt.settings_at_launch)
        self.assertIn("does not fit the desktop work area", self._log())
        self.assertEqual(self.CFG, self._settings_bytes())

    def _leave_killed_run_state(self):
        # Patched file plus the marker holding the original values: what a run
        # killed before teardown leaves.
        with open(self.settings, "wb") as fh:
            fh.write(self.CFG.replace(b"1280", b"1920").replace(b"720", b"1080"))
        with open(self.marker, "w", encoding="utf-8") as fh:
            fh.write(hlib.render_screen_restore_marker(
                hlib.read_ksp_settings_values(self.CFG.decode("ascii"))))

    def test_a_failed_stage_restore_never_loses_the_original_values(self):
        """The forced-failure sequence: a killed run's marker, then a CENSUS run
        whose stage restore cannot write settings.cfg. The apply must not read the
        still-patched file as "original" and overwrite the marker - that would make
        teardown restore the census size and delete the only record of the real
        one, leaving the shared instance at 1080p for every later lane."""
        self._leave_killed_run_state()
        real_write = run._write_text_atomic
        failures = []

        def flaky_write(path, text):
            if path == self.settings and not failures:
                failures.append(path)
                raise OSError("forced write failure")
            return real_write(path, text)

        run._write_text_atomic = flaky_write
        try:
            result, rt = self._run("1920x1080", work=((2560, 1392), (16, 39)))
        finally:
            run._write_text_atomic = real_write
        self.assertEqual([self.settings], failures, "the forced failure did not fire")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertTrue(rt.marker_at_launch, "the marker must survive the failed restore")
        log = self._log()
        self.assertIn("screen-resolution restore FAILED phase=stage", log)
        self.assertIn("screen-resolution apply SKIPPED", log)
        # Teardown restored the REAL original, not the census size.
        self.assertEqual(self.CFG, self._settings_bytes())
        self.assertFalse(os.path.exists(self.marker))

    def test_apply_refuses_to_overwrite_an_existing_marker(self):
        self._leave_killed_run_state()
        with open(self.marker, "rb") as fh:
            marker_before = fh.read()
        patched = self._settings_bytes()
        spec = {"runtime": {"budgetSeconds": 60, "screenResolution": "1920x1080"}}
        size = run.apply_ksp_screen_settings(spec, self.instance,
                                             self._Runtime("pass"), self.logger)
        self.assertIsNone(size)
        with open(self.marker, "rb") as fh:
            self.assertEqual(marker_before, fh.read())
        self.assertEqual(patched, self._settings_bytes())
        self.assertIn("apply SKIPPED: a restore marker is still present", self._log())

    def test_a_missing_settings_file_degrades_to_a_warning(self):
        os.remove(self.settings)
        result, rt = self._run("1920x1080")
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertIsNone(rt.settings_at_launch)
        self.assertFalse(os.path.exists(self.settings), "the harness must not invent one")
        self.assertFalse(os.path.exists(self.marker))
        self.assertIn("screen-resolution apply FAILED", self._log())


class _EventLogger(run.HarnessLogger):
    """A HarnessLogger that also records (monotonic time, message) into a shared
    event list, so a cell can read the ORDER of log lines against runtime sleeps."""

    def __init__(self, log_path, events):
        super().__init__(log_path)
        self._events = events

    def log(self, level, step, message):
        self._events.append(("log", time.monotonic(), message))
        super().log(level, step, message)


class HarnessOverheadSmokeTests(unittest.TestCase):
    """HARNESS-OVERHEAD, driven end to end through run.run_attempt over the fake KSP.

    (1) The seam poll schedule: a step answered within a frame or two is read on the
        fast cadence, not after a flat 0.25 s sleep.
    (2) The verifier overlap: with the test assembly prebuilt (-NoBuild), the log
        validation runs BESIDE the analyzer, and the record, the verdict and the log
        order are the sequential chain's - including when the analyzer short-circuits
        the chain and the speculative run is discarded."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-overhead-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.events = []
        self.logger = _EventLogger(os.path.join(run.RESULTS_DIR, "overhead_harness.log"),
                                   self.events)

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _log_text(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_step_completes_without_a_quarter_second_floor(self):
        events = self.events

        class ExactSleepRuntime(FakeRuntime):
            # FakeRuntime clamps every sleep to 0.05 s, which would hide the schedule;
            # this one sleeps exactly what run.py asks for and records the request.
            def sleep(self, seconds):
                events.append(("sleep", time.monotonic(), seconds))
                time.sleep(seconds)

        spec = _make_spec(self.template, 30, 600)
        rt = ExactSleepRuntime("pass")
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))

        # Split the event stream into per-step windows: "drive step=" (the command
        # line was written) up to that step's "drive resp".
        windows = []
        current = None
        for kind, t, payload in events:
            if kind == "log" and payload.startswith("drive step="):
                current = {"start": t, "sleeps": []}
            elif kind == "log" and payload.startswith("drive resp ") and current is not None:
                current["end"] = t
                windows.append(current)
                current = None
            elif kind == "sleep" and current is not None:
                current["sleeps"].append(payload)
        self.assertEqual(4, len(windows), "one window per seam step")
        for i, w in enumerate(windows):
            with self.subTest(step=i):
                if w["end"] - w["start"] < hlib.SEAM_FAST_POLL_WINDOW_SECONDS:
                    # Answered inside the fast window: every wait was the fast one.
                    self.assertTrue(all(s == hlib.SEAM_FAST_POLL_SECONDS
                                        for s in w["sleeps"]), w["sleeps"])
        # The fake KSP answers a synchronous verb within its own 0.05 s pump, so at
        # least one step must land well under the old flat 0.25 s floor.
        fastest = min(w["end"] - w["start"] for w in windows)
        self.assertLess(fastest, run.POLL_INTERVAL_SECONDS,
                        "every step paid the old 0.25 s floor: %.3f s" % fastest)

    def _overlap_runtime(self, analyzer_red=False, prebuilt=True):
        class OverlapRuntime(FakeRuntime):
            def run_analyzer(self, save_dir, fresh_gate, timeout):
                self.analyzer_span = [time.monotonic(), None]
                time.sleep(0.4)
                res = super().run_analyzer(save_dir, fresh_gate, timeout)
                self.analyzer_span[1] = time.monotonic()
                return res

            def run_log_validate(self, log_path, killed, no_recording, timeout):
                self.lv_started = time.monotonic()
                self.lv_calls = getattr(self, "lv_calls", 0) + 1
                return super().run_log_validate(log_path, killed, no_recording, timeout)

        rt = OverlapRuntime("pass", analyzer_red=analyzer_red)
        rt.tests_prebuilt = prebuilt
        return rt

    def _run(self, rt, spec=None):
        spec = spec or _make_spec(self.template, 30, 600)
        return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def test_prebuilt_log_validation_overlaps_the_analyzer_with_the_same_record(self):
        rt = self._overlap_runtime(prebuilt=True)
        result = self._run(rt)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        v = result["verifiers"]
        self.assertEqual("PASS", v["analyzer"]["status"])
        self.assertEqual("PASS", v["logValidate"]["status"])
        self.assertFalse(v["logValidate"]["killedRunMode"])
        self.assertEqual(1, rt.lv_calls)
        self.assertLess(rt.lv_started, rt.analyzer_span[1],
                        "the log validation must start before the analyzer finishes")
        # Log ORDER is the sequential chain's: the analyzer row, then the timing line,
        # then the logValidate row.
        log = self._log_text()
        a = log.index("verify analyzer status=PASS")
        t = log.index("verify timing analyzer=")
        lv = log.index("verify logValidate status=PASS")
        self.assertLess(a, t)
        self.assertLess(t, lv)
        self.assertIn("mode=concurrent", log)

    def test_without_a_prebuild_the_chain_stays_sequential(self):
        rt = self._overlap_runtime(prebuilt=False)
        result = self._run(rt)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertGreaterEqual(rt.lv_started, rt.analyzer_span[1],
                                "without -NoBuild both dotnet runs would build at once")
        self.assertIn("mode=sequential", self._log_text())

    def test_a_short_circuit_discards_the_speculative_log_validation(self):
        rt = self._overlap_runtime(analyzer_red=True, prebuilt=True)
        result = self._run(rt)
        # Exactly the sequential verdict and rows (AnalyzerReportOnly's gating control).
        self.assertEqual(hlib.VERDICT_PARSEK_FAIL, result["verdict"])
        self.assertEqual("analyzer", result["subkind"])
        v = result["verifiers"]
        self.assertEqual({"status": "SKIPPED", "reason": "short-circuit"}, v["logValidate"])
        self.assertEqual(1, rt.lv_calls, "the speculative run did happen")
        log = self._log_text()
        self.assertNotIn("verify logValidate status=", log)
        self.assertIn("result discarded (chain short-circuited before row 4)", log)

    def test_the_subprocess_retry_record_keeps_its_sequential_order(self):
        # A wedged first analyzer AND a timed-out first log validation: both retry
        # inside their own row, subprocessRetry lists analyzer before logValidate, and
        # the buffered log-validate retry lines are replayed after the analyzer's.
        class WedgedLvRuntime(FakeRuntime):
            def run_log_validate(self, log_path, killed, no_recording, timeout):
                self.lv_calls = getattr(self, "lv_calls", 0) + 1
                if self.lv_calls == 1:
                    return run.ToolResult(-1, True)
                return super().run_log_validate(log_path, killed, no_recording, timeout)

        rt = WedgedLvRuntime("pass", analyzer_fail_calls=1)
        rt.tests_prebuilt = True
        result = self._run(rt)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        stages = [r["stage"] for r in result["verifiers"]["subprocessRetry"]]
        self.assertEqual(["analyzer", "logValidate"], stages)
        log = self._log_text()
        self.assertLess(log.index("verify analyzer subprocess-retry RECOVERED"),
                        log.index("verify logValidate subprocess-retry: attempt 1"))


class _FastBootWatchRuntime(FakeRuntime):
    """FakeRuntime with the boot-stall watchdog's thresholds shrunk to seconds, so a
    smoke cell can drive both rules without waiting 90 s / 240 s. The margins over
    the fake's own timings (slowboot: one line every 0.3 s, MAINMENU at ~2.5 s, then
    5 s of silence) are the same shape as the production margins over real boots."""

    def boot_watchdog_limits(self):
        return hlib.BootWatchdogLimits(no_growth_seconds=2.0, mainmenu_deadline_seconds=6.0)


class BootStallWatchdogSmokeTests(unittest.TestCase):
    """The boot-stall watchdog end to end (todo HARNESS-BOOT-HANG-KILLED-BUDGET).

    H69 2026-10-12: KSP wedged loading an assembly 1 s into its boot and the harness
    waited out the whole 660 s LoadGame step before a non-retried KILLED(budget).
    Guards: a boot whose KSP.log stops growing before MAINMENU is killed early as a
    RETRIED INVALID(boot-hang), a stale previous-run KSP.log carrying its own MAINMENU
    line does not disarm it, a KSP that wedges at the main menu before the seam's
    first receipt is killed the same way (todo VB-1-KSP-HANG-AT-MAIN-MENU), and a
    slow but growing boot followed by a long silence AFTER the seam's receipt never
    trips it."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-bootwatch-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "bootwatch_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _log_text(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def test_a_boot_stalled_before_mainmenu_is_killed_invalid_boot_hang_and_retried(self):
        # The previous run's KSP.log, with its own MAINMENU line, is still on disk at
        # launch. It must not mark this boot ready (the fake appends; real KSP
        # truncates - both paths skip the stale bytes).
        import _fake_ksp
        with open(os.path.join(self.instance, "KSP.log"), "w", encoding="utf-8") as fh:
            fh.write("[LOG] previous run\n" + _fake_ksp.MAINMENU_LINE)
        # A small run budget: if the watchdog failed to fire, the run would end
        # KILLED(budget) here instead of waiting out a 600 s LoadGame step.
        spec = _make_spec(self.template, 30, 25)
        rt = _FastBootWatchRuntime("boothang")
        reasons = []
        rt.capture_hang = lambda *args: reasons.append(args[4])
        started = time.time()
        result = run._run_scenario_with_retry(spec, self.instance, self.tmp, rt, self.logger)
        wall = time.time() - started

        self.assertEqual(2, rt.launch_count, "boot-hang must be retried once")
        self.assertEqual(["boot-hang", "boot-hang"], reasons)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"], result.get("subkind"))
        self.assertEqual(hlib.BOOT_HANG_SUBKIND, result["subkind"])
        self.assertEqual(2, result["attempt"])
        self.assertTrue(result["kspExit"]["killed"])
        hang = result["driver"]["bootHang"]
        self.assertEqual(hlib.BOOT_STALL_RULE_NO_GROWTH, hang["rule"])
        self.assertIn("MechJebLib", hang["lastLine"])
        self.assertGreaterEqual(hang["stallSeconds"], 2)
        # The killed boot is not evidence about Parsek: save verifiers are skipped.
        self.assertEqual("SKIPPED", result["verifiers"]["analyzer"]["status"])
        # Attempt 1 left its own INVALID(boot-hang) record.
        firsts = [f for f in os.listdir(run.RESULTS_DIR) if f.endswith("_SMOKE-fake.json")]
        self.assertEqual(1, len(firsts), os.listdir(run.RESULTS_DIR))
        with open(os.path.join(run.RESULTS_DIR, firsts[0]), "r", encoding="utf-8") as fh:
            first = json.load(fh)
        self.assertEqual((hlib.VERDICT_INVALID, hlib.BOOT_HANG_SUBKIND),
                         (first["verdict"], first["subkind"]))
        log = self._log_text()
        self.assertEqual(2, log.count("boot-hang: rule=no-growth"))
        self.assertIn("lastLine='[LOG] Load(Assembly): MechJeb2/Plugins/MechJebLib'", log)
        self.assertIn("retry scenario=SMOKE-fake attempt=2", log)
        self.assertNotIn("boot ready via=", log)
        self.assertNotIn("budget exceeded", log)
        self.assertLess(wall, 60.0)

    def test_a_slow_growing_boot_then_silence_after_the_seam_receipt_never_trips(self):
        spec = _make_spec(self.template, 30, 600)
        rt = _FastBootWatchRuntime("slowboot")
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "%s (%s)" % (result["verdict"], result.get("subkind")))
        self.assertNotIn("bootHang", result["driver"])
        self.assertFalse(result["kspExit"]["killed"])
        log = self._log_text()
        # Main-menu phase at MAINMENU, latched off at the seam's receipt (before the
        # first seam response), and silent after: the 5 s silence after the receipt
        # exceeds both shrunk thresholds.
        self.assertIn("boot at main menu", log)
        self.assertIn("boot ready via=seam-receipt", log)
        self.assertNotIn("boot-hang:", log)
        self.assertNotIn("boot ready via=seam-response", log)

    def test_a_ksp_wedged_at_the_main_menu_is_killed_invalid_boot_hang_and_retried(self):
        """VB-1 2026-10-09 (todo VB-1-KSP-HANG-AT-MAIN-MENU): KSP.log ended just after
        the MAINMENU line, the seam never logged a receipt, and the run waited out the
        LoadGame step as a non-retried KILLED(budget). The main-menu phase now kills
        it on the no-growth rule as a RETRIED INVALID(boot-hang)."""
        spec = _make_spec(self.template, 30, 25)
        rt = _FastBootWatchRuntime("menuhang")
        started = time.time()
        result = run._run_scenario_with_retry(spec, self.instance, self.tmp, rt, self.logger)
        wall = time.time() - started

        self.assertEqual(2, rt.launch_count, "a main-menu hang must be retried once")
        self.assertEqual((hlib.VERDICT_INVALID, hlib.BOOT_HANG_SUBKIND),
                         (result["verdict"], result["subkind"]))
        self.assertTrue(result["kspExit"]["killed"])
        hang = result["driver"]["bootHang"]
        self.assertEqual(hlib.BOOT_STALL_RULE_NO_SEAM_RECEIPT, hang["rule"])
        self.assertIn("MAINMENU", hang["lastLine"])
        self.assertGreaterEqual(hang["stallSeconds"], 2)
        log = self._log_text()
        self.assertEqual(2, log.count("boot at main menu"))
        self.assertEqual(2, log.count("boot-hang: rule=no-seam-receipt"))
        self.assertNotIn("boot ready via=", log)
        self.assertNotIn("budget exceeded", log)
        self.assertLess(wall, 60.0)

    def test_a_slowly_dying_killed_ksp_is_waited_for_so_the_retry_still_boots(self):
        """`taskkill /F` returns before KSP is gone. Without the post-kill wait, attempt
        2's zombie preflight sees the dying KSP and ends the run terminal
        INVALID(instance-busy), losing the retry a boot-hang is owed."""
        class SlowDyingRuntime(_FastBootWatchRuntime):
            DEATH_DELAY = 2.0

            def __init__(self, mode):
                super().__init__(mode)
                self.dying_pid = None
                self.dying_until = 0.0

            def kill_tree(self, proc):
                pids = super().kill_tree(proc)
                self.dying_pid = proc.pid
                self.dying_until = time.time() + self.DEATH_DELAY
                return pids

            def _dying(self):
                return self.dying_pid is not None and time.time() < self.dying_until

            def poll_exit(self, proc):
                if self._dying() and proc.pid == self.dying_pid:
                    return None
                return super().poll_exit(proc)

            def ksp_running(self, instance_dir):
                return self.dying_pid if self._dying() else None

        spec = _make_spec(self.template, 30, 25)
        rt = SlowDyingRuntime("boothang")
        result = run._run_scenario_with_retry(spec, self.instance, self.tmp, rt, self.logger)
        self.assertEqual(2, rt.launch_count, "attempt 2 must boot, not be refused busy")
        self.assertEqual((hlib.VERDICT_INVALID, hlib.BOOT_HANG_SUBKIND),
                         (result["verdict"], result["subkind"]))
        log = self._log_text()
        self.assertEqual(2, log.count("[Boot-Wait] killed process exited after"))
        self.assertNotIn("instance-busy", log)
        self.assertNotIn("still alive after", log)


class ReferenceDllAdmissionSmokeTests(unittest.TestCase):
    """The reference-DLL admit check end to end (todo
    HARNESS-MODDED-COMPAT-NEVER-PROVISIONED). 2026-10-12: the MC lanes on
    modded-compat flew a two-week-old Parsek.dll because nothing provisions that
    instance and admit compared its DLL only with its own manifest. Guards: a
    secondary instance whose deployed DLL differs from stock-minimal's is refused
    pre-boot (no launch) as INVALID(drift) naming the provision command; a match,
    or no reference DLL to compare with, admits and flies."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-refdll-")
        self.instance = os.path.join(self.tmp, "automation", "modded-compat")
        self.reference = os.path.join(self.tmp, "automation", "stock-minimal")
        _write_manifest(self.instance, "modded-compat")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "refdll_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    @staticmethod
    def _deploy(instance_dir, payload):
        path = os.path.join(instance_dir, run.PARSEK_DLL_REL)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(payload)

    def _attempt(self, profile="modded-compat", instance_dir=None):
        spec = _make_spec(self.template, 30, 600)
        spec["instanceProfile"] = profile
        rt = FakeRuntime("pass")
        result = run.run_attempt(spec, instance_dir or self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return result, rt, fh.read()

    def test_a_secondary_instance_on_another_build_is_refused_before_boot(self):
        self._deploy(self.instance, b"parsek build of 2026-09-26")
        self._deploy(self.reference, b"parsek build of today")
        result, rt, log = self._attempt()
        self.assertEqual(0, rt.launch_count, "a stale instance must never boot")
        self.assertEqual((hlib.VERDICT_INVALID, "drift"),
                         (result["verdict"], result["subkind"]))
        fields = [d["field"] for d in result["admission"]["diff"]]
        self.assertEqual([hlib.REFERENCE_DLL_DIFF_FIELD], fields)
        self.assertIn("provision/provision.py --profile modded-compat", result["note"])
        self.assertIn("provision/provision.py --profile modded-compat", log)
        self.assertIn("admit parsek-dll vs stock-minimal: DRIFT", log)
        self.assertIn("admit refused: instance=modded-compat", log)
        # tier_runner reads this run as NEEDS-PROVISION, not as a product finding.
        self.assertIn("admit drift field=%s" % hlib.REFERENCE_DLL_DIFF_FIELD, log)
        self.assertIn("result=DRIFT", log)

    def test_a_secondary_instance_on_the_reference_build_flies(self):
        self._deploy(self.instance, b"parsek build of today")
        self._deploy(self.reference, b"parsek build of today")
        result, rt, log = self._attempt()
        self.assertEqual(1, rt.launch_count)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertIn("admit parsek-dll vs stock-minimal: match", log)

    def test_no_reference_dll_admits_on_the_manifest_alone(self):
        self._deploy(self.instance, b"parsek build of 2026-09-26")
        result, rt, log = self._attempt()
        self.assertEqual(1, rt.launch_count)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertIn("admit parsek-dll vs stock-minimal: skipped (no reference instance DLL", log)

    def test_the_reference_instance_is_never_compared_with_itself(self):
        _write_manifest(self.reference, "stock-minimal")
        self._deploy(self.reference, b"one build")
        result, rt, log = self._attempt(profile="stock-minimal", instance_dir=self.reference)
        self.assertEqual(1, rt.launch_count)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertIn("admit parsek-dll vs stock-minimal: skipped (same instance)", log)

    def test_a_slot_copy_of_the_reference_profile_is_compared_with_copy_one(self):
        # Keyed on the instance DIR: automation/stock-minimal-2 is a different
        # install than automation/stock-minimal, so its DLL must match it.
        copy2 = os.path.join(self.tmp, "automation", "stock-minimal-2")
        _write_manifest(copy2, "stock-minimal")
        self._deploy(copy2, b"stale build")
        self._deploy(self.reference, b"today's build")
        result, rt, log = self._attempt(profile="stock-minimal", instance_dir=copy2)
        self.assertEqual(0, rt.launch_count, "a stale slot copy must never boot")
        self.assertEqual((hlib.VERDICT_INVALID, "drift"),
                         (result["verdict"], result["subkind"]))
        self.assertIn("provision/provision.py --profile stock-minimal --copy 2", result["note"])


# ---------------------------------------------------------------------------
# Pipelined post-quit verification (owner ruling 2026-10-14). A multi-lane
# selection is driven through the production selection loop twice, once
# pipelined and once with the serial opt-out, over identical sandboxes; every
# verdict, result record, retry and archive entry must agree, and no post-quit
# read may reach the live instance once the next lane has staged.
# ---------------------------------------------------------------------------

import contextlib  # noqa: E402
import gzip  # noqa: E402
import threading  # noqa: E402
from unittest import mock  # noqa: E402

import flighteff  # noqa: E402

# Process-wide audit hook (sys.addaudithook cannot be removed), inert unless a
# test arms it: records every open / listdir made by a harness worker thread
# (the post-quit worker and the logValidate overlap both run as "verifier-*").
_WORKER_IO = {"armed": False, "paths": []}
_WORKER_IO_HOOKED = False


def _worker_io_hook(event, args):
    if not _WORKER_IO["armed"] or event not in ("open", "os.listdir", "os.scandir"):
        return
    if not args or isinstance(args[0], int) or args[0] is None:
        return
    name = threading.current_thread().name
    if not name.startswith("verifier-"):
        return
    try:
        path = os.path.abspath(os.fsdecode(args[0]))
    except (TypeError, ValueError):
        return
    _WORKER_IO["paths"].append((name, path))


def _arm_worker_io_hook():
    global _WORKER_IO_HOOKED
    if not _WORKER_IO_HOOKED:
        sys.addaudithook(_worker_io_hook)
        _WORKER_IO_HOOKED = True
    _WORKER_IO["paths"] = []
    _WORKER_IO["armed"] = True


def _disarm_worker_io_hook():
    _WORKER_IO["armed"] = False


def _inside(path, root):
    path = os.path.normcase(os.path.abspath(path))
    root = os.path.normcase(os.path.abspath(root))
    return path == root or path.startswith(root + os.sep)


class _SelectionRuntime(FakeRuntime):
    """FakeRuntime for a whole selection: no dotnet prebuild, a per-(scenario,
    attempt) fake-KSP mode, a machine-wide Player.log every boot rewrites, and a
    collect-logs stub that records what it was pointed at."""

    def __init__(self, plan, player_log):
        super().__init__("pass")
        self.plan = plan
        self.player_log = player_log
        self.current_scenario = None
        self.current_gen = 0
        self.attempts = {}
        self.launch_order = []
        self.collect_calls = []

    def build_tests(self, timeout):
        return run.ToolResult(0, False)

    def tests_assembly_present(self):
        return True

    def player_log_path(self, instance_dir=None):
        return self.player_log

    def launch(self, exe, args, env, cwd):
        sid = self.current_scenario
        n = self.attempts.get(sid, 0) + 1
        self.attempts[sid] = n
        self.mode = self.plan.get((sid, n), "pass")
        self.launch_order.append("%s#%d" % (sid, n))
        with open(self.player_log, "w", encoding="utf-8") as fh:
            fh.write("PLAYER gen=%d\n" % self.current_gen)
        return super().launch(exe, args, env, cwd)

    def run_collect_logs(self, label, save_name, instance_dir, timeout, player_log=None):
        text = None
        if player_log and os.path.isfile(player_log):
            with open(player_log, encoding="utf-8") as fh:
                text = fh.read()
        kspl = os.path.join(instance_dir, "KSP.log")
        log_text = None
        if os.path.isfile(kspl):
            with open(kspl, encoding="utf-8") as fh:
                log_text = fh.read()
        self.collect_calls.append({"label": label, "instanceDir": instance_dir,
                                   "playerLog": player_log, "playerText": text,
                                   "kspLog": log_text})
        return run.ToolResult(0, False, stdout="../logs/2026-07-12_0000_%s\n" % label)


class _Valid:
    errors = []
    warnings = []


class PipelinedSelectionSmokeTests(unittest.TestCase):
    """Four scenarios, one retried: A passes; B boot-crashes then passes
    (flakedThenPassed); C hits a deterministic seam error (never retried); D
    passes. The same selection runs pipelined and serial."""

    STAMP = "2026-10-14_0000"
    PLAN = {("PQ-B", 1): "bootcrash"}

    @classmethod
    def setUpClass(cls):
        # Both selections fly once for the whole class (ten fake lanes).
        cls._orig_results = run.RESULTS_DIR
        cls._orig_stamp = run._run_id_stamp
        cls._orig_stage = run.stage_fixture
        run._run_id_stamp = lambda: cls.STAMP
        cls.sandboxes = []
        try:
            cls.flights = (cls._fly(serial=False), cls._fly(serial=True))
        finally:
            _disarm_worker_io_hook()
            run.RESULTS_DIR = cls._orig_results
            run._run_id_stamp = cls._orig_stamp
            run.stage_fixture = cls._orig_stage

    @classmethod
    def tearDownClass(cls):
        for box in cls.sandboxes:
            shutil.rmtree(box, ignore_errors=True)

    @classmethod
    def _specs(cls, template):
        def seam(sid):
            spec = _make_spec(template, 30, 600)
            spec["id"] = sid
            return spec
        c = seam("PQ-C")
        # A kind-less ListHandles: the fake seam answers REJECTED kind-arg-missing,
        # a deterministic seam error (#2016) that must never be retried.
        c["driver"]["steps"] = [
            {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
             "expect": "OK", "budget": 30},
            {"cmd": "ListHandles", "args": {}, "expect": "OK"},
            {"cmd": "FlushAndQuit", "expect": "OK"},
        ]
        c["expectations"]["logContracts"]["required"] = []
        return [seam("PQ-A"), seam("PQ-B"), c, seam("PQ-D")]

    @classmethod
    def _fly(cls, serial):
        box = tempfile.mkdtemp(prefix="parsek-pipelined-")
        cls.sandboxes.append(box)
        instance = os.path.join(box, "instance")
        os.makedirs(instance)
        _write_manifest(instance, "stock-minimal")
        template = os.path.join(box, "fresh-career")
        os.makedirs(template)
        with open(os.path.join(template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        run.RESULTS_DIR = os.path.join(box, "results")
        rt = _SelectionRuntime(dict(cls.PLAN), os.path.join(box, "Player.log"))
        dll = os.path.join(instance, run.PARSEK_DLL_REL)
        gen_dll_sha = {}
        orig_stage = cls._orig_stage

        def staging(spec, instance_dir, runtime, logger):
            # Stage, then make the instance unmistakably the NEXT lane's: a fresh
            # KSP.log (KSP truncates it at boot), a generation stamp in the staged
            # save, and different DLL bytes. A post-quit read of the live instance
            # after this point would carry the wrong generation.
            out = orig_stage(spec, instance_dir, runtime, logger)
            rt.current_gen += 1
            gen = rt.current_gen
            rt.current_scenario = spec.get("id")
            with open(os.path.join(instance_dir, "KSP.log"), "w", encoding="utf-8") as fh:
                fh.write("[LOG] HARNESS-TEST staged gen=%d\n" % gen)
            save = os.path.join(instance_dir, "saves", out[1])
            if os.path.isdir(save):
                with open(os.path.join(save, "gen.txt"), "w") as fh:
                    fh.write("%d" % gen)
            os.makedirs(os.path.dirname(dll), exist_ok=True)
            with open(dll, "wb") as fh:
                fh.write(b"dll gen=%d" % gen)
            gen_dll_sha[gen] = hashlib.sha256(b"dll gen=%d" % gen).hexdigest()
            return out

        run.stage_fixture = staging
        logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "pq_harness.log"))
        env = {k: v for k, v in os.environ.items()
               if k not in (hlib.SERIAL_VERIFY_ENV, hlib.RESULTS_ARCHIVE_OPT_OUT_ENV)}
        if serial:
            env[hlib.SERIAL_VERIFY_ENV] = "1"
        args = mock.Mock(instance_dir=instance, no_coverage=True, serial_verify=False)
        specs = cls._specs(template)
        if not serial:
            _arm_worker_io_hook()
        try:
            with mock.patch.dict(os.environ, env, clear=True), \
                    mock.patch.object(hlib, "validate_spec", lambda *a, **k: _Valid()), \
                    mock.patch.object(run, "resolve_mission_schemas", lambda s, lg=None: (None, [])):
                code = run._run_selection(specs, specs, {}, box, args, rt, logger, None,
                                          "id=PQ-*")
        finally:
            _disarm_worker_io_hook()
            logger.close()
            run.stage_fixture = orig_stage
        results = {}
        for name in sorted(os.listdir(run.RESULTS_DIR)):
            if name.endswith(".json") and not name.endswith(("_status.json", "_mission.json")):
                with open(os.path.join(run.RESULTS_DIR, name), encoding="utf-8") as fh:
                    obj = json.load(fh)
                if isinstance(obj, dict) and "runId" in obj:
                    results[obj["runId"]] = obj
        with open(logger.log_path, encoding="utf-8") as fh:
            log_lines = fh.readlines()
        return {"box": box, "instance": instance, "code": code, "rt": rt,
                "results": results, "log": log_lines, "gen_dll_sha": gen_dll_sha,
                "results_dir": run.RESULTS_DIR,
                "archive": os.path.join(box, *hlib.RESULTS_ARCHIVE_RELPATH),
                "worker_io": list(_WORKER_IO["paths"])}

    @staticmethod
    def _normalized(result, box):
        out = copy.deepcopy(result)
        for key in ("startedUtc", "endedUtc", "wallSeconds", "attemptsWallSeconds"):
            out.pop(key, None)
        text = json.dumps(out, sort_keys=True)
        return json.loads(text.replace(json.dumps(box)[1:-1], "<BOX>"))

    def _both(self):
        return self.flights

    def test_same_verdicts_results_and_retries_either_way(self):
        piped, serial = self._both()
        self.assertEqual(serial["code"], piped["code"])
        self.assertEqual(1, piped["code"], "PQ-C's INVALID makes the selection red")
        self.assertEqual(sorted(serial["results"]), sorted(piped["results"]))
        self.assertEqual(5, len(piped["results"]), "A, B a1, B a2, C, D")
        for rid in sorted(serial["results"]):
            with self.subTest(runId=rid):
                self.assertEqual(self._normalized(serial["results"][rid], serial["box"]),
                                 self._normalized(piped["results"][rid], piped["box"]))
        by_scenario = {}
        for r in piped["results"].values():
            by_scenario.setdefault(r["scenarioId"], []).append(r)
        b = sorted(by_scenario["PQ-B"], key=lambda r: r["attempt"])
        self.assertEqual([(1, "INVALID", "boot-crash"), (2, "PASS", "")],
                         [(r["attempt"], r["verdict"], r["subkind"]) for r in b])
        self.assertTrue(b[1]["runId"].endswith("_a2"))
        self.assertEqual("flakedThenPassed", b[1]["note"])
        (c,) = by_scenario["PQ-C"]
        self.assertEqual(("INVALID", "driver-verdict-mismatch"), (c["verdict"], c["subkind"]))
        self.assertEqual("kind-arg-missing", c[hlib.RETRY_SKIPPED_KEY]["reason"])
        for sid in ("PQ-A", "PQ-D"):
            self.assertEqual(["PASS"], [r["verdict"] for r in by_scenario[sid]])

    def test_the_retry_flies_one_lane_later(self):
        piped, serial = self._both()
        self.assertEqual(["PQ-A#1", "PQ-B#1", "PQ-B#2", "PQ-C#1", "PQ-D#1"],
                         serial["rt"].launch_order)
        # Pipelined: B's attempt-1 verdict is known only after C has flown, so the
        # retry flies right after C (the lane in flight), ahead of D.
        self.assertEqual(["PQ-A#1", "PQ-B#1", "PQ-C#1", "PQ-B#2", "PQ-D#1"],
                         piped["rt"].launch_order)

    def test_no_post_quit_read_touches_the_live_instance(self):
        piped, serial = self._both()
        for flight in (piped, serial):
            order = flight["rt"].launch_order
            for rid, r in flight["results"].items():
                with self.subTest(mode="serial" if flight is serial else "pipelined", runId=rid):
                    gen = order.index("%s#%d" % (r["scenarioId"], r["attempt"])) + 1
                    shots_log = os.path.join(flight["results_dir"], rid + "_shots", "KSP.log")
                    with open(shots_log, encoding="utf-8") as fh:
                        text = fh.read()
                    self.assertIn("staged gen=%d\n" % gen, text)
                    self.assertEqual(1, text.count("staged gen="), text[:200])
                    if r["snapshot"]["ran"]:
                        with open(os.path.join(flight["results_dir"], r["snapshot"]["path"],
                                               "gen.txt")) as fh:
                            self.assertEqual(str(gen), fh.read())
                    if flight is piped:
                        # The serial path hashes the instance DLL at the scenario's
                        # end (after B's retry restaged it); pipelined archives the
                        # hash taken when each lane's own KSP exited.
                        with open(os.path.join(flight["archive"], rid, "manifest.json")) as fh:
                            self.assertEqual(flight["gen_dll_sha"][gen],
                                             json.load(fh)["parsekDllSha256"])
        # collect-logs (non-PASS lanes) read the lane's own private copy, Player.log
        # included, never the instance the next lane had already staged.
        calls = piped["rt"].collect_calls
        self.assertEqual(["PQ-B", "PQ-C"], sorted(c["label"] for c in calls))
        order = piped["rt"].launch_order
        for call in calls:
            gen = order.index("%s#1" % call["label"]) + 1
            self.assertFalse(_inside(call["instanceDir"], piped["instance"]))
            self.assertIn("staged gen=%d\n" % gen, call["kspLog"])
            self.assertEqual("PLAYER gen=%d\n" % gen, call["playerText"])
        # Every file the worker threads opened or listed: none under the instance,
        # and (positive control: the hook sees worker I/O) some under the copies.
        io = piped["worker_io"]
        live = [p for _t, p in io if _inside(p, piped["instance"])]
        self.assertEqual([], live)
        copies = os.path.join(piped["results_dir"], run.POST_QUIT_COPY_DIRNAME)
        self.assertTrue(any(_inside(p, copies) for _t, p in io))
        # The private copies are gone once their lane landed.
        self.assertEqual([], os.listdir(copies) if os.path.isdir(copies) else [])

    def test_the_harness_log_keeps_each_scenario_whole(self):
        piped, serial = self._both()
        lines = piped["log"]
        self.assertTrue(any(hlib.HARNESS_LOG_LANE_BEGIN_MARKER in ln for ln in lines))
        self.assertFalse(any(hlib.HARNESS_LOG_LANE_BEGIN_MARKER in ln
                             for ln in serial["log"]), "serial logs exactly as before")
        for flight in (piped, serial):
            facts = flighteff.parse_harness_log(flight["log"])
            for rid, r in flight["results"].items():
                with self.subTest(runId=rid):
                    expected_attempts = 2 if r["scenarioId"] == "PQ-B" else 1
                    self.assertEqual(expected_attempts, facts[rid]["cost"]["attempts"])
                    self.assertEqual(expected_attempts - 1, len(facts[rid]["retries"]))
        for rid, r in piped["results"].items():
            with self.subTest(runId=rid):
                block = "".join(hlib.slice_harness_log_for_run(lines, rid))
                own = [x for x, o in piped["results"].items()
                       if o["scenarioId"] == r["scenarioId"]]
                for other, o in piped["results"].items():
                    marker = "lane flight end runId=%s " % other
                    if other in own:
                        self.assertIn(marker, block)
                        self.assertIn("%s.json" % other, block)
                    else:
                        self.assertNotIn(marker, block)
                        self.assertNotIn("%s.json" % other, block)
                self.assertEqual(1, block.count(hlib.HARNESS_LOG_COST_MARKER))
                with gzip.open(os.path.join(piped["archive"], rid,
                                            os.path.basename(_log_name(piped)) + ".gz"),
                               "rt", encoding="utf-8") as fh:
                    self.assertEqual(block, fh.read())

    def test_a_tier_summary_reads_the_same_either_way(self):
        piped, serial = self._both()

        def rows(flight):
            return sorted((r["scenarioId"], r["attempt"], r["verdict"], r.get("note", ""))
                          for r in flight["results"].values())
        self.assertEqual(rows(serial), rows(piped))
        for flight in (piped, serial):
            with open(os.path.join(flight["results_dir"], "summary.txt")) as fh:
                summary = sorted(" ".join(ln.split()[1:]).rsplit(" wall=", 1)[0]
                                 for ln in fh)
            flight["summary"] = summary
        self.assertEqual(serial["summary"], piped["summary"])


def _log_name(flight):
    return os.path.join(flight["results_dir"], "pq_harness.log")


class PipelinedEdgeSmokeTests(unittest.TestCase):
    """The pipelined loop's two degraded paths: a post-quit copy that fails
    (verified in place, before the next lane stages) and a lock lost while a
    lane is in post-quit work or owes a retry."""

    def setUp(self):
        self.box = tempfile.mkdtemp(prefix="parsek-pipelined-edge-")
        self.instance = os.path.join(self.box, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.box, "fresh-career")
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        self._orig_stage = run.stage_fixture
        run.RESULTS_DIR = os.path.join(self.box, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "edge_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        run.stage_fixture = self._orig_stage
        self.logger.close()
        shutil.rmtree(self.box, ignore_errors=True)

    def _select(self, ids, plan, heartbeats=None, copy_fails=(), budgets=None,
                serial=False, runtime_cls=None, interrupt_at_stage=None, patches=(),
                args_extra=None):
        rt = (runtime_cls or _SelectionRuntime)(plan, os.path.join(self.box, "Player.log"))
        orig_stage = self._orig_stage
        self.results_at_stage = {}
        stages = []

        def staging(spec, instance_dir, runtime, logger):
            stages.append(spec.get("id"))
            if interrupt_at_stage is not None and len(stages) == interrupt_at_stage:
                raise KeyboardInterrupt()
            rt.current_scenario = spec.get("id")
            self.results_at_stage[spec.get("id")] = sorted(
                n for n in os.listdir(run.RESULTS_DIR)
                if n.endswith(".json") and n.count("_") == 2)
            return orig_stage(spec, instance_dir, runtime, logger)
        run.stage_fixture = staging
        specs = []
        for sid in ids:
            spec = _make_spec(self.template, *((budgets or {}).get(sid, (30, 600))))
            spec["id"] = sid
            specs.append(spec)
        orig_copy = run._take_post_quit_copy

        def copy(run_id, *a, **k):
            if any(run_id.endswith(s) for s in copy_fails):
                return None
            return orig_copy(run_id, *a, **k)
        beats = iter(heartbeats or [])
        env = {k: v for k, v in os.environ.items()
               if k not in (hlib.SERIAL_VERIFY_ENV, hlib.RESULTS_ARCHIVE_OPT_OUT_ENV)}
        if serial:
            env[hlib.SERIAL_VERIFY_ENV] = "1"
        arg_values = dict(instance_dir=self.instance, no_coverage=True, serial_verify=False,
                          keep_stop_request=False)
        arg_values.update(args_extra or {})
        args = mock.Mock(**arg_values)
        self.interrupted = False
        with contextlib.ExitStack() as stack:
            stack.enter_context(mock.patch.dict(os.environ, env, clear=True))
            stack.enter_context(mock.patch.object(hlib, "validate_spec",
                                                  lambda *a, **k: _Valid()))
            stack.enter_context(mock.patch.object(run, "resolve_mission_schemas",
                                                  lambda s, lg=None: (None, [])))
            stack.enter_context(mock.patch.object(run, "_take_post_quit_copy", copy))
            stack.enter_context(mock.patch.object(run, "heartbeat_run_lock",
                                                  lambda *a, **k: next(beats, True)))
            for target, name, value in patches:
                stack.enter_context(mock.patch.object(target, name, value))
            try:
                code = run._run_selection(specs, specs, {}, self.box, args, rt,
                                          self.logger, "lock", "id=PE-*")
            except KeyboardInterrupt:
                self.interrupted = True
                code = None
        results = {}
        for name in os.listdir(run.RESULTS_DIR):
            if name.endswith(".json"):
                with open(os.path.join(run.RESULTS_DIR, name), encoding="utf-8") as fh:
                    obj = json.load(fh)
                if isinstance(obj, dict) and "runId" in obj:
                    results.setdefault(obj["scenarioId"], []).append(obj)
        with open(self.logger.log_path, encoding="utf-8") as fh:
            log = fh.read()
        return code, results, rt, log

    def _stopping_runtime(self, at_launch=1):
        stop = os.path.join(run.RESULTS_DIR, hlib.STOP_REQUEST_FILENAME)

        class _Stopping(_SelectionRuntime):
            def launch(rt, exe, args, env, cwd):
                if len(rt.launch_order) + 1 == at_launch:
                    with open(stop, "w", encoding="utf-8") as fh:
                        fh.write("requested\n")
                return _SelectionRuntime.launch(rt, exe, args, env, cwd)
        return _Stopping, stop

    def _assert_stopped_after_a(self, serial):
        cls, stop = self._stopping_runtime()
        code, results, rt, log = self._select(["PE-A", "PE-B", "PE-C"], {}, serial=serial,
                                              runtime_cls=cls)
        self.assertEqual(0, code)
        self.assertEqual(["PE-A#1"], rt.launch_order)
        self.assertEqual(["PASS"], [r["verdict"] for r in results["PE-A"]])
        # Unstarted lanes get NO row: a resume must find them unflown.
        self.assertNotIn("PE-B", results)
        self.assertNotIn("PE-C", results)
        self.assertIn(hlib.STOP_HONOURED_MARKER, log)
        self.assertIn("dropped=2", log)
        self.assertFalse(os.path.exists(stop), "an honoured request must be consumed")

    def test_a_stop_request_ends_the_pipelined_selection_at_the_next_lane(self):
        self._assert_stopped_after_a(serial=False)

    def test_a_stop_request_ends_the_serial_selection_at_the_next_lane(self):
        self._assert_stopped_after_a(serial=True)

    def test_a_stop_request_still_flies_the_retry_a_flown_lane_owes(self):
        cls, _ = self._stopping_runtime()
        code, results, rt, log = self._select(["PE-A", "PE-B"], {("PE-A", 1): "bootcrash"},
                                              runtime_cls=cls)
        self.assertEqual(["PE-A#1", "PE-A#2"], rt.launch_order)
        self.assertNotIn("PE-B", results)
        self.assertIn("dropped=1", log)

    def test_a_request_sent_before_the_loop_is_kept_when_the_caller_says_so(self):
        # tier_runner clears stale requests itself and passes --keep-stop-request,
        # so a request made during its own phases stops the run before lane one.
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        with open(os.path.join(run.RESULTS_DIR, hlib.STOP_REQUEST_FILENAME), "w") as fh:
            fh.write("during provisioning\n")
        code, results, rt, log = self._select(
            ["PE-A", "PE-B"], {}, args_extra={"keep_stop_request": True})
        self.assertEqual([], rt.launch_order)
        self.assertEqual({}, results)
        self.assertIn("dropped=2", log)

    def test_a_stale_stop_request_is_dropped_at_selection_start(self):
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        stop = os.path.join(run.RESULTS_DIR, hlib.STOP_REQUEST_FILENAME)
        with open(stop, "w", encoding="utf-8") as fh:
            fh.write("left over\n")
        code, results, rt, log = self._select(["PE-A", "PE-B"], {})
        self.assertEqual(0, code)
        self.assertEqual(["PE-A#1", "PE-B#1"], rt.launch_order)
        self.assertIn("removed a stale stop request", log)
        self.assertNotIn(hlib.STOP_HONOURED_MARKER, log)

    def test_a_failed_copy_verifies_in_place_with_the_same_verdict(self):
        code, results, rt, log = self._select(["PE-A", "PE-B"], {}, copy_fails=("PE-A",))
        self.assertEqual(0, code)
        self.assertEqual(["PASS"], [r["verdict"] for r in results["PE-A"]])
        self.assertEqual(["PASS"], [r["verdict"] for r in results["PE-B"]])
        self.assertEqual(["PE-A#1", "PE-B#1"], rt.launch_order)
        a_rid = results["PE-A"][0]["runId"]
        # Verified on the live instance, so it landed before PE-B staged over it.
        self.assertIn(a_rid + ".json", self.results_at_stage["PE-B"])
        self.assertIn("post-quit copy", log)
        # The in-place lane's lines still land in its own post-quit block.
        block = "".join(hlib.slice_harness_log_for_run(log.splitlines(True), a_rid))
        self.assertIn("verdict=PASS scenario=PE-A", block)
        self.assertNotIn("scenario=PE-B", block)

    def test_a_lost_lock_lands_the_lane_in_work_and_refuses_the_rest(self):
        # Beat 1 flies A; beat 2 (A in post-quit work) fails.
        code, results, rt, log = self._select(["PE-A", "PE-B"], {}, heartbeats=[True, False])
        self.assertEqual(1, code)
        self.assertEqual(["PE-A#1"], rt.launch_order)
        self.assertEqual(["PASS"], [r["verdict"] for r in results["PE-A"]])
        self.assertEqual([("INVALID", "instance-locked")],
                         [(r["verdict"], r["subkind"]) for r in results["PE-B"]])
        self.assertIn("lost the machine lock mid-selection", log)

    def test_a_lost_lock_ends_an_owed_retry_on_attempt_one(self):
        # A boot-crashes; B flies while A verifies; A's retry is queued when A
        # lands, and beat 3 (before that retry) fails.
        code, results, rt, log = self._select(["PE-A", "PE-B"], {("PE-A", 1): "bootcrash"},
                                              heartbeats=[True, True, False])
        self.assertEqual(1, code)
        self.assertEqual(["PE-A#1", "PE-B#1"], rt.launch_order)
        self.assertEqual([(1, "INVALID", "boot-crash")],
                         [(r["attempt"], r["verdict"], r["subkind"]) for r in results["PE-A"]])
        self.assertEqual(["PASS"], [r["verdict"] for r in results["PE-B"]])
        self.assertIn("retry scenario=PE-A attempt=2 NOT flown", log)
        self.assertIn("scenario cost attempts=1 wallTotal=", log)

    # ---- a killed lane's KSP still tearing down when the next lane preflights ----

    def _archived(self, run_id):
        return os.path.isfile(os.path.join(self.box, *hlib.RESULTS_ARCHIVE_RELPATH,
                                           run_id, "manifest.json"))

    def _killed_then_pass(self, serial):
        code, results, rt, log = self._select(
            ["PE-A", "PE-B"], {("PE-A", 1): "hang"}, budgets={"PE-A": (1, 2)},
            serial=serial, runtime_cls=_SerialDyingRuntime if serial else _DyingRuntime)
        self.assertEqual(["PE-A#1", "PE-B#1"], rt.launch_order)
        self.assertEqual(["KILLED"], [r["verdict"] for r in results["PE-A"]])
        self.assertEqual([("PASS", "")], [(r["verdict"], r["subkind"]) for r in results["PE-B"]],
                         "the lane after a killed one must not be refused instance-busy")
        return log

    def test_a_killed_lane_does_not_refuse_the_next_one_pipelined(self):
        log = self._killed_then_pass(serial=False)
        self.assertIn("prior KSP exited after", log)

    def test_a_killed_lane_does_not_refuse_the_next_one_serial(self):
        self._killed_then_pass(serial=True)

    # ---- the selection stopping mid-lane ----

    def test_an_interrupt_while_the_next_lane_stages_lands_the_lane_in_work(self):
        code, results, rt, log = self._select(["PE-A", "PE-B"], {}, interrupt_at_stage=2)
        self.assertTrue(self.interrupted)
        (a,) = results["PE-A"]
        self.assertEqual("PASS", a["verdict"])
        self.assertIn("attemptsWallSeconds", a)
        self.assertEqual(1, log.count("scenario cost attempts=1"))
        self.assertTrue(self._archived(a["runId"]))
        self.assertNotIn("PE-B", results)

    def test_an_interrupt_before_an_owed_retry_closes_both_scenarios(self):
        # Stages: A (boot crash), B (A verifies meanwhile; its retry is queued),
        # then A's retry is interrupted while B is in post-quit work.
        code, results, rt, log = self._select(["PE-A", "PE-B"], {("PE-A", 1): "bootcrash"},
                                              interrupt_at_stage=3)
        self.assertTrue(self.interrupted)
        self.assertEqual([(1, "INVALID", "boot-crash")],
                         [(r["attempt"], r["verdict"], r["subkind"]) for r in results["PE-A"]])
        self.assertEqual(["PASS"], [r["verdict"] for r in results["PE-B"]])
        for r in results["PE-A"] + results["PE-B"]:
            self.assertIn("attemptsWallSeconds", r)
            self.assertTrue(self._archived(r["runId"]))
        self.assertIn("retry scenario=PE-A attempt=2 NOT flown: the selection stopped "
                      "(KeyboardInterrupt)", log)
        # A's held attempt-1 block was written, not dropped.
        self.assertIn("verdict=INVALID scenario=PE-A attempt=1", log)
        self.assertEqual(2, log.count("[Cost] scenario cost"))

    def test_a_raising_worker_is_an_invalid_row_not_a_lost_lane(self):
        orig = run._verify_classify_finish

        def boom(*args, **kwargs):
            if args[0].get("id") == "PE-A":
                args[13].info("Verify", "verify reached the synthetic defect")
                raise RuntimeError("synthetic worker defect")
            return orig(*args, **kwargs)
        code, results, rt, log = self._select(
            ["PE-A", "PE-B"], {}, patches=[(run, "_verify_classify_finish", boom)])
        self.assertEqual(1, code)
        self.assertEqual(["PE-A#1", "PE-B#1"], rt.launch_order, "never retried")
        (a,) = results["PE-A"]
        self.assertEqual((hlib.VERDICT_INVALID, hlib.POST_QUIT_ERROR_SUBKIND),
                         (a["verdict"], a["subkind"]))
        self.assertIn("RuntimeError: synthetic worker defect", a["note"])
        self.assertTrue(self._archived(a["runId"]))
        self.assertIn("verify reached the synthetic defect", log)
        self.assertIn("post-quit work FAILED", log)
        self.assertEqual(["PASS"], [r["verdict"] for r in results["PE-B"]])
        self.assertEqual(2, log.count("[Cost] scenario cost"))

    # ---- a Ctrl-C that lands inside the worker join ----

    def _interrupt_first_join(self, ids, **kwargs):
        orig_join = run._BackgroundVerifier.join
        orig_finalize = run._pipeline_finalize
        state = {"raised": False, "alive_at_raise": None, "finalize_while_alive": []}

        def join(bg, logger):
            if not state["raised"] and bg._thread.name.startswith("verifier-post-quit"):
                state["raised"] = True
                state["alive_at_raise"] = bg.alive()
                raise KeyboardInterrupt()
            return orig_join(bg, logger)

        def finalize(scen, umbrella_root, logger):
            alive = [t.name for t in threading.enumerate()
                     if t.name.startswith("verifier-post-quit") and t.is_alive()]
            if alive:
                state["finalize_while_alive"].append((scen.spec.get("id"), alive))
            return orig_finalize(scen, umbrella_root, logger)
        result = self._select(ids, {}, runtime_cls=_SlowVerifyRuntime,
                              patches=[(run._BackgroundVerifier, "join", join),
                                       (run, "_pipeline_finalize", finalize)], **kwargs)
        return result, state

    def _assert_landed_once(self, results, log, sid):
        (r,) = results[sid]
        self.assertEqual("PASS", r["verdict"])
        self.assertIn("attemptsWallSeconds", r)
        self.assertTrue(self._archived(r["runId"]))
        self.assertEqual(1, log.count("verdict=PASS scenario=%s attempt=1" % sid))
        self.assertEqual(1, log.count("scenario cost attempts=1 wallTotal=%ds terminal=PASS"
                                      % r["attemptsWallSeconds"]))

    def test_an_interrupted_join_still_lands_the_lane_once(self):
        (code, results, rt, log), state = self._interrupt_first_join(["PE-A", "PE-B"])
        self.assertTrue(self.interrupted)
        self.assertTrue(state["alive_at_raise"], "the interrupt must hit a live worker")
        self.assertEqual([], state["finalize_while_alive"])
        self.assertEqual(["PE-A#1", "PE-B#1"], rt.launch_order)
        self._assert_landed_once(results, log, "PE-A")
        self._assert_landed_once(results, log, "PE-B")  # flown, not yet started
        self.assertEqual(2, log.count("[Cost] scenario cost"))
        self.assertIn("waiting up to", log)

    def test_an_interrupted_in_place_join_waits_for_the_live_instance_reader(self):
        (code, results, rt, log), state = self._interrupt_first_join(
            ["PE-A", "PE-B"], copy_fails=("PE-A",))
        self.assertTrue(self.interrupted)
        self.assertTrue(state["alive_at_raise"])
        self.assertEqual([], state["finalize_while_alive"])
        self.assertEqual(["PE-A#1"], rt.launch_order, "nothing staged over the live reader")
        self._assert_landed_once(results, log, "PE-A")
        self.assertEqual(1, log.count("[Cost] scenario cost"))
        self.assertFalse(any(t.name.startswith("verifier-post-quit") and t.is_alive()
                             for t in threading.enumerate()))

    # ---- a foreign KSP refuses as fast as serial ----

    def test_a_foreign_ksp_refuses_without_the_prior_lane_wait(self):
        start = time.time()
        code, results, rt, log = self._select(
            ["PE-A", "PE-B"], {}, runtime_cls=_ForeignKspRuntime,
            patches=[(run, "PIPELINED_PRIOR_KSP_EXIT_WAIT_SECONDS", 60.0)])
        self.assertLess(time.time() - start, 30.0)
        self.assertEqual(1, code)
        for sid in ("PE-A", "PE-B"):
            self.assertEqual([("INVALID", "instance-busy")],
                             [(r["verdict"], r["subkind"]) for r in results[sid]])
        self.assertNotIn("waiting up to", log)
        self.assertEqual([], rt.launch_order)


class _SlowVerifyRuntime(_SelectionRuntime):
    """Post-quit work that takes a second (the log validation), so a lane's worker
    is still running when the next join is attempted."""

    def run_log_validate(self, log_path, killed, no_recording, timeout):
        time.sleep(1.0)
        return super().run_log_validate(log_path, killed, no_recording, timeout)


class _ForeignKspRuntime(_SelectionRuntime):
    """A KSP the harness never launched is running the whole time."""

    def ksp_running(self, instance_dir):
        return 4242


class _DyingRuntime(_SelectionRuntime):
    """A watchdog-killed KSP that the process probe still sees for DEATH seconds
    (the tree outliving KILL_EXIT_WAIT_SECONDS). The killed-run log validation
    takes VERIFY seconds, standing in for the minute the serial path spent in its
    verifier chain before the next preflight."""

    DEATH = 2.0
    VERIFY = 2.2

    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        self.killed_at = None

    def kill_tree(self, proc):
        pids = super().kill_tree(proc)
        self.killed_at = time.time()
        return pids

    def ksp_running(self, instance_dir):
        if self.killed_at is not None and time.time() < self.killed_at + self.DEATH:
            return 4242
        return None

    def run_log_validate(self, log_path, killed, no_recording, timeout):
        if killed:
            time.sleep(self.VERIFY)
        return super().run_log_validate(log_path, killed, no_recording, timeout)


class _SerialDyingRuntime(_DyingRuntime):
    """The serial path only needs VERIFY to outlast DEATH: its verifier chain runs
    before the next preflight, so no short window has to be hit."""

    DEATH = 0.5
    VERIFY = 0.7


class PipelinedVerifyOptOutTests(unittest.TestCase):
    def test_on_by_default_and_off_by_env_or_flag(self):
        self.assertTrue(hlib.pipelined_verify_enabled({}, False))
        self.assertTrue(hlib.pipelined_verify_enabled({hlib.SERIAL_VERIFY_ENV: "0"}, False))
        self.assertTrue(hlib.pipelined_verify_enabled({hlib.SERIAL_VERIFY_ENV: ""}, False))
        for value in ("1", "true", "yes", " On "):
            self.assertFalse(hlib.pipelined_verify_enabled({hlib.SERIAL_VERIFY_ENV: value},
                                                           False), value)
        self.assertFalse(hlib.pipelined_verify_enabled({}, True))

    def test_the_cli_flag_exists(self):
        self.assertIn("serial_verify", _calls_kwarg_names(run.run))

    def test_the_pipelined_loop_stops_on_a_lost_lock(self):
        source = textwrap.dedent(inspect.getsource(run._run_selection_pipelined))
        tree = ast.parse(source)
        guarded = []
        for node in ast.walk(tree):
            if isinstance(node, ast.If) and isinstance(node.test, ast.UnaryOp):
                called = {n.func.id for n in ast.walk(node.test)
                          if isinstance(n, ast.Call) and isinstance(n.func, ast.Name)}
                if "heartbeat_run_lock" in called:
                    guarded.append(any(isinstance(n, ast.Return) for n in ast.walk(node)))
        self.assertTrue(guarded and all(guarded))


def _calls_kwarg_names(fn):
    """`dest`-style names of the argparse flags fn declares."""
    tree = ast.parse(textwrap.dedent(inspect.getsource(fn)))
    out = set()
    for node in ast.walk(tree):
        if (isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute)
                and node.func.attr == "add_argument"):
            for a in node.args:
                if isinstance(a, ast.Constant) and isinstance(a.value, str) \
                        and a.value.startswith("--"):
                    out.add(a.value[2:].replace("-", "_"))
    return out


def _copy_set():
    """(files, dirs) the post-quit copy holds, as relative path tuples."""
    files = {tuple(rel.replace("\\", "/").split("/")) for rel in run.POST_QUIT_ROOT_FILES}
    dirs = {tuple(d) for d in run.POST_QUIT_COPIED_DIRS}
    return files, dirs


def _covered(rel, files, dirs):
    return rel in files or any(rel[:len(d)] == d for d in dirs)


def _in_copied_dir(rel, dirs):
    return any(rel[:len(d)] == d for d in dirs)


def _split_parts(text):
    return tuple(p for p in text.replace("\\", "/").split("/") if p)


@functools.lru_cache(maxsize=4)
def _module_functions(text):
    return {n.name: n for n in ast.parse(text).body if isinstance(n, ast.FunctionDef)}


@functools.lru_cache(maxsize=512)
def _function_nodes(fn):
    """(every node of ``fn`` in walk order, {child: parent})."""
    nodes = list(ast.walk(fn))
    return nodes, {child: node for node in nodes for child in ast.iter_child_nodes(node)}


class _InstanceReadWalker:
    """Fail-closed AST walk of every value derived from the instance root in the
    post-quit call graph of run.py (following calls into run.py / hlib functions).

    A root-derived value may only be: joined further with os.path.join (string
    literals, module string constants, ``run_save_name``, or - inside a copied
    directory - any expression); read by a known reader (open, os.path.isfile /
    isdir / exists / getsize, os.listdir / stat / walk, shutil.copy* / copytree, the
    analyzer / log-validation subprocesses), in which case the full relative path
    must be a copied file or lie inside a copied directory; passed whole (the root
    only) to collect-logs, whose own reads are checked separately; or used in a
    way that reads nothing (a truth test, a comparison, string formatting, a string
    method, ``bool`` / ``os.path.basename``, a dict value). Anything else is a
    problem, so a new kind of read cannot pass unnoticed."""

    READERS = {"os.path.isfile", "os.path.isdir", "os.path.exists", "os.path.getsize",
               "os.path.getmtime", "os.listdir", "os.scandir", "os.stat", "os.walk",
               "shutil.copy", "shutil.copy2", "shutil.copyfile", "shutil.copytree",
               "gzip.open", "open", "slimrun.compare_save", "raceparse.read_save_tree"}
    SUBPROCESS_READERS = {"runtime.run_analyzer", "runtime.run_log_validate",
                          "runtime.run_seed_analyzer"}
    NON_READS = {"bool", "os.path.basename"}
    STRING_METHODS = {"rstrip", "lstrip", "strip", "endswith", "startswith"}
    PLACEHOLDERS = {"run_save_name": "<runSave>", "snapshot_save_name": "<snapshotSave>"}
    RECORDED_PATH_KEYS = {"reportTxt", "reportJson"}

    def __init__(self, sources):
        # sources: {"run": text, "hlib": text}
        self.modules = {}
        for mod, text in sources.items():
            self.modules[mod] = _module_functions(text)
        self.files, self.dirs = _copy_set()
        self.problems = []
        self.reads = set()
        self._seen = set()

    @staticmethod
    def _dotted(node):
        parts = []
        while isinstance(node, ast.Attribute):
            parts.append(node.attr)
            node = node.value
        if isinstance(node, ast.Name):
            parts.append(node.id)
            return ".".join(reversed(parts))
        return None

    def walk(self, mod, fn_name, bindings):
        key = (mod, fn_name, tuple(sorted(bindings.items())))
        if key in self._seen:
            return
        self._seen.add(key)
        fn = self.modules[mod][fn_name]
        nodes, parents = _function_nodes(fn)
        taint = dict(bindings)
        changed = True
        while changed:
            changed = False
            for node in nodes:
                if isinstance(node, ast.Assign) and len(node.targets) == 1 \
                        and isinstance(node.targets[0], ast.Name):
                    rel = self._eval(node.value, taint, "%s.%s" % (mod, fn_name), report=False)
                    name = node.targets[0].id
                    if rel is not None and taint.get(name) != rel and name not in bindings:
                        taint[name] = rel
                        changed = True
        where = "%s.%s" % (mod, fn_name)
        for node in nodes:
            if isinstance(node, ast.Name) and isinstance(node.ctx, ast.Load) \
                    and node.id in taint:
                self._usage(node, taint[node.id], taint, parents, mod, where)

    def _component(self, arg, rel, where):
        if isinstance(arg, ast.Constant) and isinstance(arg.value, str):
            return _split_parts(arg.value)
        if isinstance(arg, ast.Name) and isinstance(getattr(run, arg.id, None), str):
            return _split_parts(getattr(run, arg.id))
        if isinstance(arg, ast.Name) and arg.id in self.PLACEHOLDERS:
            return (self.PLACEHOLDERS[arg.id],)
        if isinstance(arg, ast.Starred):
            return None
        if _in_copied_dir(rel, self.dirs):
            return ("*",)
        return None

    def _eval(self, node, taint, where, report=True):
        """The relative path a root-derived expression denotes, or None."""
        if isinstance(node, ast.Name):
            return taint.get(node.id)
        if isinstance(node, ast.Call) and self._dotted(node.func) == "os.path.join" \
                and node.args:
            rel = self._eval(node.args[0], taint, where, report)
            if rel is None:
                return None
            for arg in node.args[1:]:
                part = self._component(arg, rel, where)
                if part is None:
                    if report:
                        self.problems.append("%s: unrecognized path component %s under %s"
                                             % (where, ast.dump(arg)[:60], "/".join(rel)))
                    return None
                rel = rel + part
            return rel
        return None

    def _read(self, rel, where, how):
        self.reads.add(rel)
        if not _covered(rel, self.files, self.dirs):
            self.problems.append("%s: %s reads %s, which the post-quit copy does not hold"
                                 % (where, how, "/".join(rel) or "<instance root>"))

    def _usage(self, node, rel, taint, parents, mod, where):
        expr = node
        parent = parents.get(expr)
        # Climb through joins rooted on this value.
        while isinstance(parent, ast.Call) and self._dotted(parent.func) == "os.path.join" \
                and parent.args and parent.args[0] is expr:
            rel = self._eval(parent, taint, where)
            if rel is None:
                return
            expr, parent = parent, parents.get(parent)
        # Through value-preserving wrappers.
        while isinstance(parent, ast.IfExp) and expr is not parent.test:
            expr, parent = parent, parents.get(parent)
        if isinstance(parent, ast.keyword):
            kw = parent.arg
            expr, parent = parent, parents.get(parent)
        else:
            kw = None
        if isinstance(parent, ast.Assign) and parent.value is expr:
            if len(parent.targets) == 1 and isinstance(parent.targets[0], ast.Name):
                return
            self.problems.append("%s: root-derived value assigned to a non-name" % where)
            return
        if isinstance(parent, ast.Call) and (expr in parent.args or kw is not None):
            name = self._dotted(parent.func)
            if name in self.READERS:
                self._read(rel, where, name)
                return
            if name in self.SUBPROCESS_READERS:
                self._read(rel, where, name)
                return
            if name == "runtime.run_collect_logs" and rel == ():
                return  # collect-logs.py's reads: test_every_collect_logs_instance_read_*
            if name in self.NON_READS or (name or "").startswith("logger."):
                return
            target_mod, target_fn = None, None
            if name in self.modules["run"]:
                target_mod, target_fn = "run", name
            elif name and name.startswith("hlib.") and name[5:] in self.modules["hlib"]:
                target_mod, target_fn = "hlib", name[5:]
            if target_fn is not None:
                params = [a.arg for a in self.modules[target_mod][target_fn].args.args]
                if kw is not None:
                    param = kw
                else:
                    index = parent.args.index(expr)
                    if index >= len(params) or any(isinstance(a, ast.Starred)
                                                   for a in parent.args[:index + 1]):
                        self.problems.append("%s: root-derived value passed positionally "
                                             "past %s's named params" % (where, name))
                        return
                    param = params[index]
                self.walk(target_mod, target_fn, {param: rel})
                return
            self.problems.append("%s: root-derived value (%s) passed to %s"
                                 % (where, "/".join(rel) or "<root>", name or ast.dump(parent.func)[:40]))
            return
        if isinstance(parent, ast.Attribute) and parent.value is expr:
            if parent.attr in self.STRING_METHODS:
                return
            self.problems.append("%s: root-derived value used as .%s" % (where, parent.attr))
            return
        # Formatting makes a NEW string the walk cannot follow, so it is allowed
        # only when that string goes straight into a logger call.
        fmt = None
        if isinstance(parent, ast.Tuple) and isinstance(parents.get(parent), ast.BinOp) \
                and isinstance(parents[parent].op, ast.Mod) and parents[parent].right is parent:
            fmt = parents[parent]
        elif isinstance(parent, ast.BinOp) and isinstance(parent.op, ast.Mod) \
                and parent.right is expr:
            fmt = parent
        elif isinstance(parent, ast.FormattedValue):
            fmt = parents.get(parent)
        if fmt is not None:
            call = parents.get(fmt)
            if isinstance(call, ast.Call) and fmt in call.args \
                    and (self._dotted(call.func) or "").startswith("logger."):
                return
            self.problems.append("%s: root-derived value (%s) formatted into a string that "
                                 "is not a log line" % (where, "/".join(rel) or "<root>"))
            return
        if isinstance(parent, ast.Compare):
            return
        if isinstance(parent, (ast.BoolOp, ast.UnaryOp)) and _in_test_position(expr, parents):
            return
        if isinstance(parent, (ast.If, ast.IfExp, ast.While)) and parent.test is expr:
            return
        if isinstance(parent, ast.Dict) and expr in parent.values:
            key = parent.keys[parent.values.index(expr)]
            if isinstance(key, ast.Constant) and key.value in self.RECORDED_PATH_KEYS:
                return  # the analyzer row's report paths (remapped, never opened)
        self.problems.append("%s: unrecognized use of a root-derived value (%s) in %s"
                             % (where, "/".join(rel) or "<root>", type(parent).__name__))


def _in_test_position(expr, parents):
    """True when ``expr`` only feeds a truth test: through and / or / not up to an
    if / while / conditional-expression test (an ``x or y`` VALUE is not a test)."""
    node = expr
    parent = parents.get(node)
    while isinstance(parent, ast.BoolOp) or (isinstance(parent, ast.UnaryOp)
                                             and isinstance(parent.op, ast.Not)):
        if isinstance(parent, ast.UnaryOp):
            return True  # `not x` is a bool whatever x is
        node, parent = parent, parents.get(parent)
    return isinstance(parent, (ast.If, ast.While, ast.IfExp)) and parent.test is node


def _run_walker(run_text=None):
    if run_text is None:
        run_text = inspect.getsource(run)
    walker = _InstanceReadWalker({"run": run_text, "hlib": inspect.getsource(hlib)})
    walker.walk("run", "_verify_classify_finish", {"verify_root": ()})
    return walker


def _collect_logs_problems(text):
    """The same fail-closed walk for scripts/collect-logs.py: every ``ksp_dir``
    rooted ``/`` chain (and ``Path(ksp_dir)``) is resolved to its full relative
    path, which every read must find in the copy set."""
    files, dirs = _copy_set()
    tree = ast.parse(text)
    exempt = {"detect_save", "_detect_save_from_ksp_log", "_detect_save_from_mtime"}
    readers = {"copy_file", "copy_log", "compress_file", "copy_parsek_sidecar_dirs",
               "write_race_listing", "run_log_validation"}
    # A function that is handed a folder of the install is walked from that folder.
    handed = {"copy_save": {"save_dir": ("saves", "<runSave>")}}
    method_reads = {"is_file", "is_dir", "exists", "read_text", "read_bytes", "stat"}
    problems, reads = [], set()
    for fn in tree.body:
        if not isinstance(fn, ast.FunctionDef) or fn.name in exempt:
            continue
        params = {a.arg for a in fn.args.args}
        names = {n.id for n in ast.walk(fn) if isinstance(n, ast.Name)}
        if "ksp_dir" not in params and "ksp_dir" not in names and fn.name not in handed:
            continue
        nodes, parents = _function_nodes(fn)
        taint = dict(handed.get(fn.name, {"ksp_dir": ()}))

        def chain(expr, rel):
            parent = parents.get(expr)
            while True:
                if isinstance(parent, ast.Call) and isinstance(parent.func, ast.Name) \
                        and parent.func.id == "Path" and parent.args and parent.args[0] is expr:
                    expr, parent = parent, parents.get(parent)
                    continue
                if isinstance(parent, ast.BinOp) and isinstance(parent.op, ast.Div) \
                        and parent.left is expr:
                    right = parent.right
                    if isinstance(right, ast.Constant) and isinstance(right.value, str):
                        rel = rel + _split_parts(right.value)
                    elif isinstance(right, ast.Name) and right.id == "save_name":
                        rel = rel + ("<runSave>",)
                    elif _in_copied_dir(rel, dirs):
                        rel = rel + ("*",)
                    else:
                        problems.append("%s: unrecognized component under %s"
                                        % (fn.name, "/".join(rel)))
                        return None, None, None
                    expr, parent = parent, parents.get(parent)
                    continue
                return expr, parent, rel

        changed = True
        while changed:
            changed = False
            for node in ast.walk(fn):
                if isinstance(node, ast.Name) and isinstance(node.ctx, ast.Load) \
                        and node.id in taint:
                    expr, parent, rel = chain(node, taint[node.id])
                    if isinstance(parent, ast.Assign) and len(parent.targets) == 1 \
                            and isinstance(parent.targets[0], ast.Name) and expr is not node:
                        name = parent.targets[0].id
                        if taint.get(name) != rel:
                            taint[name] = rel
                            changed = True
        for node in ast.walk(fn):
            if not (isinstance(node, ast.Name) and isinstance(node.ctx, ast.Load)
                    and node.id in taint):
                continue
            expr, parent, rel = chain(node, taint[node.id])
            if expr is None:
                continue
            where = fn.name
            if isinstance(parent, ast.Assign):
                continue
            if isinstance(parent, ast.Call) and expr in parent.args:
                fname = parent.func.id if isinstance(parent.func, ast.Name) else None
                if fname in readers:
                    reads.add(rel)
                    if not _covered(rel, files, dirs):
                        problems.append("%s: %s reads %s" % (where, fname, "/".join(rel)))
                    continue
                if fname in handed and rel == handed[fname]["save_dir"]:
                    continue  # walked as its own function
                if fname in ("copy_render_manifest_if_current", "detect_save") and rel == ():
                    continue  # walked as its own function / only reached without --save
                if fname == "write_log_validation_failure":
                    continue  # writes the path's text, reads nothing
                problems.append("%s: %s passed to %s" % (where, "/".join(rel) or "<root>",
                                                         fname or ast.dump(parent.func)[:40]))
                continue
            if isinstance(parent, ast.Attribute) and parent.value is expr:
                if parent.attr == "glob" and _in_copied_dir(rel, dirs):
                    continue
                if parent.attr in method_reads:
                    if rel == () and parent.attr == "is_dir":
                        continue  # the install dir exists; reads nothing in it
                    reads.add(rel)
                    if not _covered(rel, files, dirs):
                        problems.append("%s: .%s() reads %s" % (where, parent.attr,
                                                                 "/".join(rel)))
                    continue
                problems.append("%s: .%s on %s" % (where, parent.attr, "/".join(rel)))
                continue
            if isinstance(parent, ast.FormattedValue):
                joined = parents.get(parent)
                call = parents.get(joined)
                if isinstance(call, ast.Call) and isinstance(call.func, ast.Name) \
                        and call.func.id == "print":
                    continue  # console text only
                problems.append("%s: %s formatted into a string that is not printed"
                                % (where, "/".join(rel) or "<root>"))
                continue
            if isinstance(parent, ast.Compare):
                continue
            if isinstance(parent, (ast.BoolOp, ast.UnaryOp)) and _in_test_position(expr, parents):
                continue
            problems.append("%s: unrecognized use of %s in %s"
                            % (where, "/".join(rel) or "<root>", type(parent).__name__))
    return problems, reads


class PipelinedVerifyCopySetTests(unittest.TestCase):
    """The post-quit copy must hold every instance path the post-quit code reads.
    A fail-closed AST walk over the call graph from _verify_classify_finish (see
    _InstanceReadWalker), and the same over scripts/collect-logs.py, with
    mutation cells proving the walk reds on the reads it exists to catch."""

    ANCHOR = '    log_path = os.path.join(instance_dir, "KSP.log")\n'

    def _run_text(self):
        return inspect.getsource(run)

    def _mutant(self, inject, helper=""):
        text = self._run_text()
        self.assertEqual(1, text.count(self.ANCHOR))
        text = text.replace(self.ANCHOR, self.ANCHOR + inject)
        if helper:
            anchor = "def run_verifiers("
            text = text.replace(anchor, helper + "\n\n" + anchor, 1)
        return _run_walker(text)

    def test_every_post_quit_instance_read_is_copied(self):
        walker = _run_walker()
        self.assertEqual([], walker.problems)
        # Not vacuous: the walk reached the reads the copy set was built from.
        for rel in (("KSP.log",), (run.RESULTS_FILE,), (run.RENDER_MANIFEST_FILENAME,),
                    ("saves", "<runSave>"), ("saves", "<runSave>", "persistent.sfs"),
                    ("saves", "<runSave>", "Parsek", "Recordings"), ("Screenshots",),
                    ("saves", "<snapshotSave>")):
            self.assertIn(rel, walker.reads)

    def test_the_walk_reds_when_the_named_saves_leave_the_copy_set(self):
        # Multiplayer T-04: the presence check and the named-save snapshot read
        # saves/<snapshotSave>; a copy set without it would verify the live instance.
        dirs = tuple(d for d in run.POST_QUIT_COPIED_DIRS if d != ("saves", "<snapshotSave>"))
        self.assertEqual(len(run.POST_QUIT_COPIED_DIRS) - 1, len(dirs))
        with mock.patch.object(run, "POST_QUIT_COPIED_DIRS", dirs):
            walker = _run_walker()
        self.assertTrue(any("saves/<snapshotSave>" in p for p in walker.problems),
                        walker.problems)

    def test_the_walk_reds_a_deeper_uncopied_read(self):
        w = self._mutant('    os.path.isfile(os.path.join(instance_dir, "Logs", "kRPC", "x.log"))\n')
        self.assertTrue(any("Logs/kRPC/x.log" in p for p in w.problems), w.problems)

    def test_the_walk_reds_a_read_through_a_helper(self):
        w = self._mutant("    _peek_extra(instance_dir)\n",
                         helper="def _peek_extra(root):\n"
                                "    with open(os.path.join(root, \"extra.txt\")) as fh:\n"
                                "        return fh.read()")
        self.assertTrue(any("_peek_extra" in p and "extra.txt" in p for p in w.problems),
                        w.problems)

    def test_the_walk_reds_unrecognized_constructions(self):
        for inject, needle in (
                ("    os.listdir(instance_dir)\n", "<instance root>"),
                ("    os.path.join(instance_dir, *parts)\n", "unrecognized path component"),
                ("    os.path.join(instance_dir, some_name)\n", "unrecognized path component"),
                ("    pathlib.Path(instance_dir)\n", "passed to pathlib.Path"),
                ("    other_save = os.path.join(instance_dir, \"saves\", \"other\")\n"
                 "    open(other_save)\n", "saves/other"),
                ('    _p = {"k": os.path.join(instance_dir, "Logs", "x.log")}\n',
                 "Logs/x.log"),
                ('    open(f"{instance_dir}/Logs/z.log")\n', "formatted into a string"),
                ('    open("%s/Logs/z.log" % instance_dir)\n', "formatted into a string"),
                ("    _o = save_dir or instance_dir\n", "BoolOp"),
                ('    open(instance_dir + "/Logs/w.log")\n', "BinOp")):
            with self.subTest(inject=inject.strip()):
                w = self._mutant(inject)
                self.assertTrue(any(needle in p for p in w.problems), w.problems)

    def _collect_logs_text(self):
        with open(os.path.join(HARNESS_ROOT, "..", "scripts", "collect-logs.py"),
                  encoding="utf-8") as fh:
            return fh.read()

    def test_every_collect_logs_instance_read_is_copied(self):
        problems, reads = _collect_logs_problems(self._collect_logs_text())
        self.assertEqual([], problems)
        for rel in (("KSP.log",), (run.RESULTS_FILE,), (run.RENDER_MANIFEST_FILENAME,),
                    ("Logs", "ModuleManager", "ModuleManager.log"),
                    ("saves", "<runSave>", "persistent.sfs")):
            self.assertIn(rel, reads)
        # detect_save (and its helpers, exempt above) only runs without --save,
        # which the harness always passes.
        src = textwrap.dedent(inspect.getsource(run.Runtime.run_collect_logs))
        self.assertIn('"--save", save_name', src)

    def test_the_collect_logs_walk_reds_a_deeper_uncopied_read(self):
        text = self._collect_logs_text()
        anchor = '    copy_file(ksp_dir / "parsek-test-results.txt", out_dir)\n'
        self.assertEqual(1, text.count(anchor))
        for inject, needle in (
                ('    copy_file(ksp_dir / "Logs" / "kRPC" / "x.log", out_dir)\n',
                 "Logs/kRPC/x.log"),
                ('    copy_file(Path(ksp_dir) / "saves" / "other" / "x.sfs", out_dir)\n',
                 "saves/other"),
                ("    os.listdir(ksp_dir)\n", "passed to"),
                ('    open(f"{ksp_dir}/Logs/z.log")\n', "not printed"),
                ("    other = save_dir or ksp_dir\n", "BoolOp")):
            with self.subTest(inject=inject.strip()):
                problems, _ = _collect_logs_problems(text.replace(anchor, anchor + inject))
                self.assertTrue(any(needle in p for p in problems), problems)


class AdmitOnlyAndIdsFileTests(unittest.TestCase):
    """`run.py --admit-only` (the full run's preflight) and `--ids-file` (its
    selection)."""

    def setUp(self):
        self.box = tempfile.mkdtemp(prefix="parsek-admit-only-")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.box, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "ao_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.box, ignore_errors=True)

    def _log(self):
        with open(self.logger.log_path, encoding="utf-8") as fh:
            return fh.read()

    def _specs(self, *profiles):
        return [{"id": "AO-%d" % i, "instanceProfile": p, "driver": {"kind": "seam"}}
                for i, p in enumerate(profiles)]

    def test_a_fit_instance_admits_every_profile_once(self):
        instance = os.path.join(self.box, "instance")
        _write_manifest(instance, "stock-minimal")
        args = mock.Mock(instance_dir=instance)
        code = run.admit_only(self._specs("stock-minimal", "stock-minimal"), self.box, args,
                              FakeRuntime("pass"), self.logger)
        log = self._log()
        self.assertEqual(0, code, log)
        self.assertEqual(1, log.count("admit instance=stock-minimal"))
        self.assertIn("admit-only summary profiles=stock-minimal drifted=- venv=n/a result=OK", log)

    def test_an_unprovisioned_instance_is_named_and_fails(self):
        empty = os.path.join(self.box, "empty")
        os.makedirs(empty)
        args = mock.Mock(instance_dir=empty)
        code = run.admit_only(self._specs("stock-minimal", "stock-tree"), self.box, args,
                              FakeRuntime("pass"), self.logger)
        log = self._log()
        self.assertEqual(1, code)
        self.assertIn("admit instance=stock-tree manifest=missing result=DRIFT", log)
        self.assertIn("drifted=stock-minimal,stock-tree", log)
        self.assertIn("result=UNFIT", log)
        # A preflight writes no result row and launches nothing.
        self.assertFalse(any(n.endswith(".json") for n in os.listdir(run.RESULTS_DIR)))

    def test_an_autopilot_lane_also_admits_the_venv(self):
        instance = os.path.join(self.box, "instance")
        _write_manifest(instance, "stock-minimal")
        specs = [{"id": "AO-ap", "instanceProfile": "stock-minimal",
                  "driver": {"kind": "autopilot"}}]
        code = run.admit_only(specs, self.box, mock.Mock(instance_dir=instance),
                              FakeRuntime("pass", venv_ok=False), self.logger)
        self.assertEqual(1, code)
        self.assertIn("mission venv-admit", self._log())

    def test_main_selects_an_ids_file_in_file_order_and_names_unknown_ids(self):
        specs = run.load_all_specs()
        first, second = specs[-1]["id"], specs[0]["id"]
        ids = os.path.join(self.box, "plan.ids")
        with open(ids, "w", encoding="utf-8") as fh:
            fh.write("# a plan\n%s\n\nNO-SUCH-LANE\n%s\n%s\n" % (first, second, first))
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            code = run.main(["--ids-file", ids, "--dry-run"])
        text = out.getvalue()
        self.assertEqual(0, code, text)
        self.assertIn("-> 2 scenarios: [%r, %r]" % (first, second), text)
        self.assertIn("'NO-SUCH-LANE'", text)
        self.assertLess(text.index("[SELECT ] %s " % first), text.index("[SELECT ] %s " % second))

    def test_main_refuses_an_unreadable_ids_file(self):
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            code = run.main(["--ids-file", os.path.join(self.box, "missing.ids"), "--dry-run"])
        self.assertEqual(2, code)


class RaceSharedFolderStagingSmokeTests(unittest.TestCase):
    """Multiplayer T-03: `[fixture.race]` stages `<instance>/rs/0` (empty or a copy of
    a committed fixture), `${raceShared}` reaches the wire as that folder, the folder
    is copied to `results/<runId>_race/` with a listing as soon as the KSP exits, the
    next race lane wipes it, and a spec without the block touches none of it."""

    FIXTURE = "rival-a"
    FIXTURE_FILES = {"players/p1/standing.cfg": "seq = 1\n",
                     "players/p1/look file.txt": "look = 2\n"}

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek harness race ")  # a space, as on Windows
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self.fixtures = os.path.join(self.tmp, "fixtures", "race")
        src = os.path.join(self.fixtures, self.FIXTURE)
        for rel, text in self.FIXTURE_FILES.items():
            path = os.path.join(src, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
        self._orig = (run.RESULTS_DIR, run.RACE_FIXTURES_DIR)
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        run.RACE_FIXTURES_DIR = self.fixtures
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "race_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR, run.RACE_FIXTURES_DIR = self._orig
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def test_rmtree_uses_the_error_keyword_this_interpreter_has(self):
        # onexc is 3.12+, the harness floor is 3.11 (onerror only). Calling the wrong
        # one raises TypeError on every race lane after the first.
        victim = os.path.join(self.instance, "rs")
        os.makedirs(os.path.join(victim, "0"))
        seen = {}
        real = shutil.rmtree

        def fake(path, **kwargs):
            seen.update(kwargs)
            (cb,) = kwargs.values()
            leftover = os.path.join(victim, "0", "stuck.txt")
            with open(leftover, "w") as fh:
                fh.write("x")
            cb(os.remove, leftover, None)  # the retry deletes what the first try left
            self.assertFalse(os.path.exists(leftover))
            real(path)

        orig = run.shutil.rmtree
        run.shutil.rmtree = fake
        try:
            self.assertTrue(run._rmtree_contained(victim, self.instance))
        finally:
            run.shutil.rmtree = orig
        expected = "onexc" if sys.version_info >= (3, 12) else "onerror"
        self.assertEqual(list(seen), [expected])

    def _spec(self, shared=None, folder_step=True):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-race"
        if shared is not None:
            spec["fixture"]["race"] = {"sharedFolder": shared}
        if folder_step:
            spec["driver"]["steps"].insert(1, {
                "cmd": "SetSetting", "args": {"name": "x", "value": hlib.RACE_SHARED_TOKEN},
                "expect": "OK"})
        return spec

    def _tree(self, root):
        out = {}
        for dirpath, dirs, files in os.walk(root):
            rel_dir = os.path.relpath(dirpath, root).replace(os.sep, "/")
            for d in dirs:
                out[(rel_dir + "/" + d).lstrip("./")] = "<dir>"
            for f in files:
                with open(os.path.join(dirpath, f), "rb") as fh:
                    out[(rel_dir + "/" + f).lstrip("./")] = hashlib.sha256(fh.read()).hexdigest()
        return out

    def _plant(self, rel, text="stale\n"):
        path = os.path.join(self.instance, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(text)
        return path

    def _commands(self):
        with open(os.path.join(self.instance, "parsek-test-commands.txt"), encoding="utf-8") as fh:
            return fh.read()

    def test_a_fixture_folder_is_staged_substituted_and_snapshotted(self):
        before = self._tree(self.fixtures)
        rt = FakeRuntime("pass", launch_files={"rs/0/players/p2/joined.cfg": "slot = 1\n"})
        result = run.run_attempt(self._spec("fixtures/race/" + self.FIXTURE), self.instance,
                                 self.tmp, rt, attempt=1, prior_boot_crashed=False,
                                 logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        shared = os.path.abspath(os.path.join(self.instance, "rs", "0"))
        self.assertIn("value=%s" % run.encode_value(shared), self._commands())
        self.assertNotIn("raceShared", self._commands())
        snap = result["raceSnapshot"]
        self.assertTrue(snap["ran"], snap)
        self.assertEqual(result["runId"] + "_race", snap["path"])
        self.assertEqual(3, snap["files"])
        copied = self._tree(os.path.join(run.RESULTS_DIR, snap["path"]))
        for rel in list(self.FIXTURE_FILES) + ["players/p2/joined.cfg"]:
            self.assertIn(rel, copied)
        with open(os.path.join(run.RESULTS_DIR, snap["listing"]), encoding="utf-8") as fh:
            listing = fh.read()
        self.assertTrue(listing.startswith(hlib.RACE_LISTING_HEADER))
        self.assertIn("files=3", listing)
        self.assertIn("%s 9 players/p1/look file.txt"
                      % hashlib.sha256(b"look = 2\n").hexdigest(), listing)
        # The committed fixture is never written: the game's file landed in the copy only.
        self.assertEqual(before, self._tree(self.fixtures))
        with open(os.path.join(run.RESULTS_DIR, result["runId"] + ".json"), encoding="utf-8") as fh:
            self.assertEqual(snap, json.load(fh)["raceSnapshot"])

    def test_an_overlay_makes_the_staged_save_a_race_save_for_the_whole_run(self):
        # Multiplayer T-48: the save snapshot after the run holds the race; the campaign
        # template and the overlay hold what they held.
        overlays = os.path.join(self.tmp, "fixtures", "race-overlay")
        slot = os.path.join(overlays, "duo", "slot0")
        os.makedirs(os.path.join(slot, "Race"))
        with open(os.path.join(self.template, "persistent.sfs"), "w", newline="\n") as fh:
            fh.write("GAME\n{\n\tFLIGHTSTATE\n\t{\n\t}\n}\n")
        with open(os.path.join(slot, "race-scenario.cfg"), "w", newline="\n") as fh:
            fh.write("SCENARIO\n{\n\tname = ParsekRaceScenario\n\tsiteSlot = 0\n}\n")
        with open(os.path.join(slot, "Race", "local.cfg"), "w", newline="\n") as fh:
            fh.write("sharedFolderPath = ${raceShared}\n")
        before = (self._tree(self.template), self._tree(overlays))
        spec = self._spec("empty")
        spec["fixture"]["raceOverlay"] = {"from": "fixtures/race-overlay/duo", "slot": 0}
        with mock.patch.object(run, "RACE_OVERLAYS_DIR", overlays):
            result = run.run_attempt(spec, self.instance, self.tmp, FakeRuntime("pass"), attempt=1,
                                     prior_boot_crashed=False, logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        save = os.path.join(run.RESULTS_DIR, result["snapshot"]["path"])
        with open(os.path.join(save, "persistent.sfs"), encoding="utf-8") as fh:
            self.assertIn("ParsekRaceScenario", fh.read())
        with open(os.path.join(save, "Parsek", "Race", "local.cfg"), encoding="utf-8") as fh:
            self.assertEqual("sharedFolderPath = %s\n"
                             % os.path.abspath(os.path.join(self.instance, "rs", "0")), fh.read())
        self.assertEqual(before, (self._tree(self.template), self._tree(overlays)))

    def test_an_empty_folder_wipes_every_prior_race_folder(self):
        self._plant("rs/0/stale.cfg")
        self._plant("rs/7/old/other.cfg")
        ok, _, subkind = run.stage_fixture(self._spec("empty"), self.instance, run.Runtime(),
                                           self.logger)
        self.assertTrue(ok, subkind)
        self.assertEqual({"0": "<dir>"}, self._tree(os.path.join(self.instance, "rs")))

    def test_the_next_lane_wipes_the_folder_after_the_snapshot_was_taken(self):
        rt = FakeRuntime("pass", launch_files={"rs/0/players/p2/joined.cfg": "slot = 1\n"})
        deferred = run.run_attempt(self._spec("fixtures/race/" + self.FIXTURE), self.instance,
                                   self.tmp, rt, attempt=1, prior_boot_crashed=False,
                                   logger=self.logger, defer_post_quit=True)
        # The next lane stages over the instance before lane 1's verification lands.
        ok, _, _ = run.stage_fixture(self._spec("empty"), self.instance, run.Runtime(),
                                     self.logger)
        self.assertTrue(ok)
        self.assertEqual({}, self._tree(os.path.join(self.instance, "rs", "0")))
        result = deferred.finish(self.logger)
        self.assertTrue(result["raceSnapshot"]["ran"])
        copied = self._tree(os.path.join(run.RESULTS_DIR, result["raceSnapshot"]["path"]))
        self.assertIn("players/p2/joined.cfg", copied)
        self.assertIn("players/p1/standing.cfg", copied)

    def test_an_unknown_fixture_refuses_staging_before_any_wipe(self):
        prior = self._plant("rs/0/keep.cfg")
        ok, _, subkind = run.stage_fixture(self._spec("fixtures/race/nope"), self.instance,
                                           run.Runtime(), self.logger)
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        self.assertTrue(os.path.isfile(prior))

    @unittest.skipIf(os.name == "nt", "symlink creation needs privileges on Windows")
    def test_a_linked_race_root_is_refused_and_nothing_behind_it_is_deleted(self):
        sentinel = self._plant("GameData/keep.txt", "keep\n")
        os.symlink(os.path.join(self.instance, "GameData"), os.path.join(self.instance, "rs"))
        ok, _, subkind = run.stage_fixture(self._spec("empty"), self.instance, run.Runtime(),
                                           self.logger)
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        self.assertTrue(os.path.isfile(sentinel))
        self.assertFalse(run._rmtree_contained(os.path.join(self.instance, "rs"), self.instance))
        self.assertTrue(os.path.isfile(sentinel))

    def test_a_spec_without_the_block_touches_no_race_folder(self):
        prior = self._plant("rs/0/keep.cfg", "keep\n")
        result = run.run_attempt(self._spec(folder_step=False), self.instance, self.tmp,
                                 FakeRuntime("pass"), attempt=1, prior_boot_crashed=False,
                                 logger=self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertNotIn("raceSnapshot", result)
        self.assertTrue(os.path.isfile(prior))
        self.assertEqual({"0": "<dir>", "0/keep.cfg": hashlib.sha256(b"keep\n").hexdigest()},
                         self._tree(os.path.join(self.instance, "rs")))
        self.assertFalse([n for n in os.listdir(run.RESULTS_DIR) if "_race" in n])

    def test_every_committed_spec_without_a_race_folder_is_inert(self):
        sentinel = self._plant("rs/0/keep.cfg", "keep\n")
        before = self._tree(self.instance)
        specs = run.load_all_specs()
        self.assertGreater(len(specs), 500)
        for spec in specs:
            with self.subTest(spec=spec.get("id")):
                if hlib.spec_pair(spec) is None and hlib.spec_race_fixture(spec) is not None:
                    # A race lane (test_hlib.RaceSharedFolderSpecTests.RACE_FOLDER_SPECS
                    # names them): the cells below stage its folder.
                    self.assertIn("race", spec["tags"])
                    continue
                if hlib.spec_pair(spec) is not None:
                    # A paired lane (multiplayer T-54) on the pair folder: outside the
                    # parallel runner it has no folder, so staging refuses and touches
                    # nothing, and there is nothing to snapshot.
                    self.assertTrue(hlib.spec_uses_pair_folder(spec))
                    self.assertFalse(run.stage_race_shared(spec, self.instance, self.logger))
                    snap = run._snapshot_race_shared("r", spec, self.instance, self.logger)
                    self.assertEqual((False, "no-shared-folder"), (snap["ran"], snap["reason"]))
                else:
                    self.assertIsNone(hlib.spec_race_fixture(spec))
                    self.assertTrue(run.stage_race_shared(spec, self.instance, self.logger))
                    self.assertIsNone(run._snapshot_race_shared("r", spec, self.instance,
                                                                self.logger))
        self.assertEqual(before, self._tree(self.instance))
        self.assertTrue(os.path.isfile(sentinel))

    def test_a_committed_spec_stages_the_same_tree_with_the_race_step_removed(self):
        spec = next(s for s in run.load_all_specs() if s.get("id") == "CS-0-new-career-game")
        trees = []
        for patched in (False, True):
            instance = os.path.join(self.tmp, "inst-%s" % patched)
            os.makedirs(instance)
            ctx = (mock.patch.object(run, "stage_race_shared", lambda *a: True)
                   if patched else contextlib.nullcontext())
            with ctx:
                ok, _, subkind = run.stage_fixture(spec, instance, run.Runtime(), self.logger)
            self.assertTrue(ok, subkind)
            trees.append(self._tree(instance))
        self.assertEqual(trees[0], trees[1])
        self.assertFalse(any(k == "rs" or k.startswith("rs/") for k in trees[0]))

    def test_the_results_archive_keeps_the_listing(self):
        rt = FakeRuntime("pass")
        result = run.run_attempt(self._spec("empty"), self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        archive = os.path.join(self.tmp, "archive")
        done = run.archive_run_results(result["runId"], run.RESULTS_DIR, archive, None,
                                       self.logger, instance_dir=None, worktree=None)
        self.assertTrue(done)
        self.assertIn(result["runId"] + hlib.RACE_LISTING_SUFFIX, os.listdir(done))
        self.assertNotIn(result["runId"] + hlib.RACE_SNAPSHOT_DIR_SUFFIX, os.listdir(done))


class SnapshotSavesSmokeTests(unittest.TestCase):
    """Multiplayer T-04: `[fixture] snapshotSaves` makes a full fake run copy each
    named save to `results/<runId>_save-<suffix>/` beside the run save's `_save/`:
    staged clean, carried by the pipelined post-quit copy, kept by retention per
    scenario and save, and a declared save the run did not leave reds
    PARSEK-FAIL(snapshot-save-missing)."""

    RUN_SAVE = "fresh-career"

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek harness snap ")  # a space, as on Windows
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, self.RUN_SAVE)
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "snap_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self, saves=("${runSave}-b", "${runSave}-c")):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-snap"
        if saves is not None:
            spec["fixture"]["snapshotSaves"] = list(saves)
        return spec

    def _game_writes(self, *suffixes):
        return {"saves/%s-%s/persistent.sfs" % (self.RUN_SAVE, s): "GAME { save = %s }\n" % s
                for s in suffixes}

    def _plant(self, rel, text="stale\n"):
        path = os.path.join(self.instance, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(text)
        return path

    def _read(self, *parts):
        with open(os.path.join(*parts), encoding="utf-8") as fh:
            return fh.read()

    def _attempt(self, rt, spec=None, **kw):
        return run.run_attempt(spec or self._spec(), self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger, **kw)

    def test_two_saves_are_snapshotted_beside_the_run_save(self):
        self._plant("saves/fresh-career-b/stale.txt")
        result = self._attempt(FakeRuntime("pass", launch_files=self._game_writes("b", "c")))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        rid = result["runId"]
        self.assertTrue(result["snapshot"]["ran"])
        self.assertEqual(rid + "_save", result["snapshot"]["path"])
        recs = result["snapshotSaves"]
        self.assertEqual(["fresh-career-b", "fresh-career-c"], [r["save"] for r in recs])
        for rec, suffix in zip(recs, ("b", "c")):
            self.assertTrue(rec["ran"], rec)
            self.assertEqual(rid + "_save-" + suffix, rec["path"])
            self.assertEqual(1, rec["files"])
            self.assertEqual("GAME { save = %s }\n" % suffix,
                             self._read(run.RESULTS_DIR, rec["path"], "persistent.sfs"))
        # Staging removed the prior run's folder, so nothing stale was copied.
        self.assertFalse(os.path.exists(os.path.join(run.RESULTS_DIR, rid + "_save-b",
                                                     "stale.txt")))
        self.assertEqual({"status": "PASS", "missing": []},
                         result["verifiers"]["snapshotSaves"])
        with open(os.path.join(run.RESULTS_DIR, rid + ".json"), encoding="utf-8") as fh:
            self.assertEqual(recs, json.load(fh)["snapshotSaves"])
        self.assertFalse([n for n in os.listdir(run.RESULTS_DIR)
                          if n.endswith(run.SAVE_SNAPSHOT_TMP_SUFFIX)])

    def test_the_pipelined_path_snapshots_from_the_private_copy(self):
        deferred = self._attempt(FakeRuntime("pass", launch_files=self._game_writes("b", "c")),
                                 defer_post_quit=True)
        self.assertIsNotNone(deferred.post_quit_copy)
        # The next lane stages over the instance before lane 1's verification lands;
        # staging removes the declared saves.
        ok, _, _ = run.stage_fixture(self._spec(), self.instance, run.Runtime(), self.logger)
        self.assertTrue(ok)
        self.assertFalse(os.path.exists(os.path.join(self.instance, "saves", "fresh-career-b")))
        result = deferred.finish(self.logger)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        for rec in result["snapshotSaves"]:
            self.assertTrue(rec["ran"], rec)
            self.assertTrue(os.path.isfile(os.path.join(run.RESULTS_DIR, rec["path"],
                                                        "persistent.sfs")))
        self.assertFalse(os.path.exists(deferred.post_quit_copy.root))

    def test_a_declared_save_the_run_did_not_leave_reds_the_run(self):
        result = self._attempt(FakeRuntime("pass", launch_files=self._game_writes("b")))
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, hlib.SNAPSHOT_SAVE_MISSING_SUBKIND),
                         (result["verdict"], result["subkind"]))
        self.assertEqual({"status": "FAIL", "missing": ["fresh-career-c"]},
                         result["verifiers"]["snapshotSaves"])
        b, c = result["snapshotSaves"]
        self.assertTrue(b["ran"])
        self.assertEqual((False, None, "no-produced-save"), (c["ran"], c["path"], c["reason"]))
        self.assertTrue(result["snapshot"]["ran"])

    def test_retention_keeps_the_window_per_save_and_leaves_other_names_alone(self):
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        keep = hlib.SAVE_SNAPSHOT_KEEP_PER_SCENARIO
        old = []
        for i in range(keep + 1):
            rid = "2026-01-0%d_0000_SMOKE-snap" % (i + 1)
            with open(os.path.join(run.RESULTS_DIR, rid + ".json"), "w") as fh:
                json.dump({"runId": rid, "scenarioId": "SMOKE-snap"}, fh)
            for name in (rid + "_save-b", rid + "_save-c", rid + "_save"):
                os.makedirs(os.path.join(run.RESULTS_DIR, name))
                os.utime(os.path.join(run.RESULTS_DIR, name), (1000.0 + i, 1000.0 + i))
            old.append(rid)
        os.makedirs(os.path.join(run.RESULTS_DIR, "dead_save-b.harness-tmp"))
        os.makedirs(os.path.join(run.RESULTS_DIR, "dead_save.harness-tmp"))
        # A document names the oldest.
        with mock.patch.object(run, "_cited_minutes", lambda logger: {"2026-01-01_0000"}):
            result = self._attempt(FakeRuntime("pass", launch_files=self._game_writes("b", "c")))
        names = set(os.listdir(run.RESULTS_DIR))
        for suffix in ("_save-b", "_save-c", "_save"):
            kept = sorted(n for n in names if n.endswith(suffix) and "SMOKE-snap" in n)
            self.assertEqual(keep + 1, len(kept), (suffix, kept))
            self.assertIn(result["runId"] + suffix, kept)
            self.assertIn(old[0] + suffix, kept)
            self.assertNotIn(old[1] + suffix, kept)
        self.assertNotIn("dead_save-b.harness-tmp", names)
        self.assertNotIn("dead_save.harness-tmp", names)

    def test_the_sweep_prunes_named_saves_too(self):
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        for name in ("a_save-b.harness-tmp", "keep_race", "keep_shots"):
            os.makedirs(os.path.join(run.RESULTS_DIR, name))
        run.sweep_results_dir(self.logger)
        self.assertEqual({"keep_race", "keep_shots"},
                         {n for n in os.listdir(run.RESULTS_DIR)
                          if os.path.isdir(os.path.join(run.RESULTS_DIR, n))})

    def test_a_spec_without_the_key_is_unchanged(self):
        prior = self._plant("saves/fresh-career-b/keep.txt", "keep\n")
        result = self._attempt(FakeRuntime("pass"), spec=self._spec(saves=None))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertNotIn("snapshotSaves", result)
        self.assertNotIn("snapshotSaves", result["verifiers"])
        self.assertTrue(os.path.isfile(prior))
        self.assertFalse([n for n in os.listdir(run.RESULTS_DIR) if "_save-" in n])

    @unittest.skipIf(os.name == "nt", "symlink creation needs privileges on Windows")
    def test_a_linked_prior_save_refuses_staging_and_deletes_nothing_behind_it(self):
        sentinel = self._plant("GameData/keep.txt", "keep\n")
        os.makedirs(os.path.join(self.instance, "saves"), exist_ok=True)
        os.symlink(os.path.join(self.instance, "GameData"),
                   os.path.join(self.instance, "saves", "fresh-career-b"))
        ok, _, subkind = run.stage_fixture(self._spec(), self.instance, run.Runtime(),
                                           self.logger)
        self.assertEqual((False, "staging"), (ok, subkind))
        self.assertTrue(os.path.isfile(sentinel))


class RaceFolderHarnessStepSmokeTests(unittest.TestCase):
    """Multiplayer T-06: a `{ harness = "raceFolder" }` step runs in run.py between
    two seam steps, writes no channel line, changes only `<instance>/rs/0`, and a
    refused one (bad args that slipped past validation, a missing target, a link)
    stops the drive as INVALID(harness-step) with the cleanup tail only."""

    FIXTURES = {"holder-gen1": {"players/p1/standing.cfg": "holder = p1\n"},
                "holder-gen2": {"players/p1/standing.cfg": "holder = p2\n",
                                "players/p2/standing.cfg": "seq = 2\n"}}

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek harness racefolder ")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self.fixtures = os.path.join(self.tmp, "fixtures", "race")
        for name, files in self.FIXTURES.items():
            for rel, text in files.items():
                path = os.path.join(self.fixtures, name, *rel.split("/"))
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "w", encoding="utf-8", newline="\n") as fh:
                    fh.write(text)
        # Files a step must never touch: beside the shared folder, in the instance,
        # and outside the instance.
        self.outside = {os.path.join(self.instance, "rs", "keep.cfg"): "keep\n",
                        os.path.join(self.instance, "outside.txt"): "outside\n",
                        os.path.join(self.tmp, "beyond", "beyond.txt"): "beyond\n"}
        self._orig = (run.RESULTS_DIR, run.RACE_FIXTURES_DIR)
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        run.RACE_FIXTURES_DIR = self.fixtures
        self.log_path = os.path.join(run.RESULTS_DIR, "racefolder_harness.log")
        self.logger = run.HarnessLogger(self.log_path)

    def tearDown(self):
        run.RESULTS_DIR, run.RACE_FIXTURES_DIR = self._orig
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _plant_outside(self):
        for path, text in self.outside.items():
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)

    def _assert_outside_untouched(self):
        for path, text in self.outside.items():
            with open(path, encoding="utf-8") as fh:
                self.assertEqual(text, fh.read(), path)

    def _tree(self, root):
        out = {}
        for dirpath, _dirs, files in os.walk(root):
            for f in files:
                rel = os.path.relpath(os.path.join(dirpath, f), root).replace(os.sep, "/")
                with open(os.path.join(dirpath, f), "rb") as fh:
                    out[rel] = fh.read()
        return out

    def _spec(self, harness_steps):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-racefolder"
        spec["fixture"]["race"] = {"sharedFolder": "fixtures/race/holder-gen1"}
        steps = spec["driver"]["steps"]
        # LoadGame, SetSetting, <harness steps, each followed by a SetSetting>,
        # RunTests, FlushAndQuit.
        tail = steps[2:]
        del steps[2:]
        for n, args in enumerate(harness_steps):
            steps.append({"harness": "raceFolder", "args": args})
            steps.append({"cmd": "SetSetting", "args": {"name": "after%d" % n, "value": "1"},
                          "expect": "OK"})
        steps.extend(tail)
        return spec

    def _run(self, spec, launch_files=None):
        self._plant_outside()
        # Staging wipes the whole rs/, so the sentinel beside rs/0 is written by the
        # "game" at launch, like its own files.
        files = {"rs/keep.cfg": "keep\n"}
        files.update(launch_files or {})
        rt = FakeRuntime("pass", launch_files=files)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.logger.close()
        with open(self.log_path, encoding="utf-8") as fh:
            self.log = fh.read()
        self.logger = run.HarnessLogger(self.log_path)
        with open(os.path.join(self.instance, "parsek-test-commands.txt"), encoding="utf-8") as fh:
            self.commands = fh.read()
        return result

    def test_every_op_runs_in_order_and_touches_only_the_shared_folder(self):
        before_fixtures = self._tree(self.fixtures)
        spec = self._spec([
            {"op": "edit", "path": "players/me/standing.cfg"},
            {"op": "delete", "path": "players/me/payload"},
            {"op": "replace", "from": "fixtures/race/holder-gen2", "path": "players/p2"},
            {"op": "replace", "from": "fixtures/race/holder-gen2",
             "path": "players/p1/standing.cfg"},
        ])
        result = self._run(spec, launch_files={
            "rs/0/players/me/standing.cfg": "seq = 1\n",
            "rs/0/players/me/payload/rec.prec": "x\n"})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        rows = result["driver"]["harnessSteps"]
        self.assertEqual(["0003", "0005", "0007", "0009"], [r["id"] for r in rows])
        self.assertTrue(all(r["met"] and r["harness"] == "raceFolder" for r in rows), rows)
        self.assertTrue(result["driver"]["allExpectedMet"])
        # No channel line for a harness step; every seam step still has its own.
        for sid in ("0003", "0005", "0007", "0009"):
            self.assertNotIn("id=%s " % sid, self.commands)
        for sid in ("0002", "0004", "0006", "0008", "0010", "0011", "0012"):
            self.assertIn("id=%s " % sid, self.commands)
        self.assertNotIn("raceFolder", self.commands)
        # In order: the previous seam step answered, the harness step ran, then the
        # next seam line was written.
        for prev, sid, nxt in (("0002", "0003", "0004"), ("0004", "0005", "0006"),
                               ("0006", "0007", "0008"), ("0008", "0009", "0010")):
            a = self.log.index("drive resp id=%s " % prev)
            b = self.log.index("harness step=%d id=%s raceFolder" % (int(sid) - 1, sid))
            c = self.log.index("drive step=%d id=%s " % (int(nxt) - 1, nxt))
            self.assertLess(a, b)
            self.assertLess(b, c)
        snap = self._tree(os.path.join(run.RESULTS_DIR, result["raceSnapshot"]["path"]))
        self.assertEqual(b"seq = 1\n" + hlib.RACE_FOLDER_EDIT_BYTES,
                         snap["players/me/standing.cfg"])
        self.assertNotIn("players/me/payload/rec.prec", snap)
        self.assertEqual(b"seq = 2\n", snap["players/p2/standing.cfg"])
        self.assertEqual(b"holder = p2\n", snap["players/p1/standing.cfg"])
        self.assertEqual(before_fixtures, self._tree(self.fixtures))
        self._assert_outside_untouched()

    def test_a_whole_folder_replace_swaps_the_folder(self):
        result = self._run(self._spec([{"op": "replace", "from": "fixtures/race/holder-gen2"}]),
                           launch_files={"rs/0/players/me/own.cfg": "own\n"})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        self.assertEqual({"players/p1/standing.cfg": b"holder = p2\n",
                          "players/p2/standing.cfg": b"seq = 2\n"},
                         self._tree(os.path.join(self.instance, "rs", "0")))
        self.assertEqual({"files": 2, "met": True},
                         {k: result["driver"]["harnessSteps"][0][k] for k in ("files", "met")})
        self._assert_outside_untouched()

    def _assert_refused(self, result, needle):
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"], result.get("note"))
        self.assertEqual(hlib.HARNESS_STEP_INVALID_SUBKIND, result["subkind"])
        self.assertEqual(1, result["attempt"])
        row = result["driver"]["harnessSteps"][0]
        self.assertFalse(row["met"])
        self.assertIn(needle, row["reason"])
        self.assertFalse(result["driver"]["allExpectedMet"])
        # The drive stopped: the steps after the refusal were skipped, the cleanup
        # FlushAndQuit was still driven.
        self.assertNotIn("id=0004 ", self.commands)
        self.assertNotIn("id=0005 ", self.commands)
        self.assertIn("id=0006 cmd=FlushAndQuit", self.commands)
        self.assertIn("REFUSED", self.log)
        self._assert_outside_untouched()

    def test_args_that_escape_are_refused_at_run_time_too(self):
        # Spec validation would refuse these; run_attempt does not validate, so this
        # is the run-time check alone.
        for args in ({"op": "delete", "path": "../outside.txt"},
                     {"op": "delete", "path": "../../beyond"},
                     {"op": "edit", "path": "/" + self.outside_path()},
                     {"op": "delete", "path": ""},
                     {"op": "delete", "path": ".."},
                     {"op": "replace", "from": "fixtures/race/../../beyond"},
                     {"op": "replace", "from": "fixtures/race/nope"}):
            with self.subTest(args=args):
                result = self._run(self._spec([args]))
                self._assert_refused(result, "args refused")

    def outside_path(self):
        return os.path.join(self.instance, "outside.txt").lstrip("/")

    def test_a_missing_target_is_refused(self):
        result = self._run(self._spec([{"op": "delete", "path": "players/nobody"}]))
        self._assert_refused(result, "does not exist")
        self.assertEqual(hlib.HARNESS_STEP_INVALID_SUBKIND,
                         result["verifiers"]["driverValidity"]["subkind"])

    @unittest.skipIf(os.name == "nt", "symlink creation needs privileges on Windows")
    def test_a_link_inside_the_folder_is_never_followed(self):
        beyond = os.path.join(self.tmp, "beyond")
        cases = [({"op": "delete", "path": "out/beyond.txt"}, ("rs/0/out", beyond)),
                 ({"op": "delete", "path": "out"}, ("rs/0/out", beyond)),
                 ({"op": "edit", "path": "f.cfg"},
                  ("rs/0/f.cfg", os.path.join(beyond, "beyond.txt"))),
                 ({"op": "replace", "from": "fixtures/race/holder-gen2",
                   "path": "out/players"}, ("rs/0/out", beyond)),
                 ({"op": "replace", "from": "fixtures/race/holder-gen2"},
                  ("rs/0/players/out", beyond)),
                 # A link that stays inside the folder is not followed either.
                 ({"op": "delete", "path": "alias/p1/standing.cfg"},
                  ("rs/0/alias", "players")),
                 ({"op": "edit", "path": "alias/p1/standing.cfg"},
                  ("rs/0/alias", "players"))]
        real_stage = run.stage_race_shared
        for args, (rel, dest) in cases:
            with self.subTest(args=args):
                def stage_then_link(s, inst, lg):
                    ok = real_stage(s, inst, lg)
                    link = os.path.join(inst, *rel.split("/"))
                    os.makedirs(os.path.dirname(link), exist_ok=True)
                    os.symlink(dest, link)
                    return ok
                with mock.patch.object(run, "stage_race_shared", stage_then_link):
                    result = self._run(self._spec([args]))
                self._assert_refused(result, "link")
                self.assertTrue(os.path.isfile(os.path.join(beyond, "beyond.txt")))
                with open(os.path.join(self.instance, "rs", "0", "players", "p1",
                                       "standing.cfg"), encoding="utf-8") as fh:
                    self.assertEqual("holder = p1\n", fh.read())

    @unittest.skipIf(os.name == "nt", "symlink creation needs privileges on Windows")
    def test_a_linked_shared_folder_is_refused(self):
        self._plant_outside()
        os.makedirs(os.path.join(self.instance, "rs"), exist_ok=True)
        os.symlink(os.path.join(self.tmp, "beyond"), os.path.join(self.instance, "rs", "0"))
        ok, reason = run.apply_race_folder_step({"op": "delete", "path": "beyond.txt"},
                                                self.instance)
        self.assertFalse(ok)
        self.assertIn("not the plain", reason)
        self._assert_outside_untouched()

    @unittest.skipIf(os.name == "nt", "symlink creation needs privileges on Windows")
    def test_a_link_in_the_fixture_is_not_copied(self):
        os.symlink(os.path.join(self.tmp, "beyond"),
                   os.path.join(self.fixtures, "holder-gen2", "players", "leak"))
        os.makedirs(os.path.join(self.instance, "rs", "0"))
        self._plant_outside()
        ok, reason = run.apply_race_folder_step(
            {"op": "replace", "from": "fixtures/race/holder-gen2"}, self.instance)
        self.assertFalse(ok)
        self.assertIn("link", reason)
        self.assertEqual({}, self._tree(os.path.join(self.instance, "rs", "0")))

    def test_dry_run_plan_names_the_step(self):
        spec = self._spec([{"op": "delete", "path": "a"}])
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            run.print_dry_run_plan([spec], lambda p: self.instance, self.logger)
        self.assertIn("[HARNESS] step=2 raceFolder op=delete from=- path=a", out.getvalue())


class RaceSaveHarnessStepTests(unittest.TestCase):
    """Multiplayer T-43: a `{ harness = "raceSave" }` step changes one save of the lane."""

    SPEC = {"fixture": {"saveTemplate": "fixtures/saves/fresh-career", "race": {"sharedFolder": "empty"},
                        "snapshotSaves": ["${runSave} - Sam"]}}
    SAVE = "GAME\n{\n\tversion = 1.12.5\n\tpersistentTimestamp = 2026-06-12T22:09:56.1981619Z\n\tSCENARIO\n\t{\n\t\tname = Funding\n\t}\n\tFLIGHTSTATE\n\t{\n\t}\n}\n"

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek harness racesave ")
        self.saves = os.path.join(self.tmp, "saves")
        for rel, text in {"fresh-career/persistent.sfs": self.SAVE,
                          "fresh-career - Sam/persistent.sfs": self.SAVE,
                          "fresh-career - Sam/Parsek/Race/race.cfg": "a",
                          "fresh-career - Sam/Parsek/Race/local.cfg": "b",
                          "fresh-career - Sam/Parsek/Race/own/player.cfg": "c"}.items():
            path = os.path.join(self.saves, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
        self.logger = run.HarnessLogger(os.path.join(self.tmp, "h.log"))

    def tearDown(self):
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, op, save):
        step = {"harness": "raceSave", "args": {"op": op, "save": save}}
        return run.run_harness_step(step, 3, "0004", self.tmp, self.logger, spec=self.SPEC)

    def _files(self):
        return sorted(os.path.relpath(os.path.join(d, f), self.saves).replace(os.sep, "/")
                      for d, _, files in os.walk(self.saves) for f in files)

    def test_lose_keeps_the_join_record_and_the_save(self):
        row = self._run("lose", "${runSave} - Sam")
        self.assertTrue(row["met"], row)
        self.assertEqual(["fresh-career - Sam/Parsek/Race/own/player.cfg",
                          "fresh-career - Sam/persistent.sfs", "fresh-career/persistent.sfs"],
                         self._files())
        again = self._run("lose", "${runSave} - Sam")
        self.assertFalse(again["met"])
        self.assertEqual(hlib.HARNESS_STEP_INVALID_SUBKIND, again["subkind"])

    def test_newer_adds_one_mark_and_changes_only_the_timestamp(self):
        self.assertTrue(self._run("newer", "${runSave}")["met"])
        with open(os.path.join(self.saves, "fresh-career", "persistent.sfs"), encoding="utf-8") as fh:
            text = fh.read()
        self.assertEqual(1, text.count("raceLinkFormat = 99"))
        node = "".join("\t%s\n" % line for line in run.raceoverlay.NEWER_RACE_NODE)
        # The timestamp too: KSPCommunityFixes loads a save with the old one from memory.
        self.assertEqual(self.SAVE.replace("1981619Z", "1981610Z"), text.replace(node, ""))
        # A race save is refused, not given a second mark.
        self.assertFalse(self._run("newer", "${runSave}")["met"])

    def test_craft_copies_the_run_saves_own_into_another(self):
        self.assertFalse(self._run("craft", "${runSave} - Sam")["met"])         # it has none
        ship = os.path.join(self.saves, "fresh-career", "Ships", "VAB")
        os.makedirs(ship)
        with open(os.path.join(ship, "Flea.craft"), "w", encoding="utf-8") as fh:
            fh.write("ship = Flea\n")
        self.assertTrue(self._run("craft", "${runSave} - Sam")["met"])
        with open(os.path.join(self.saves, "fresh-career - Sam", "Ships", "VAB", "Flea.craft"),
                  encoding="utf-8") as fh:
            self.assertEqual("ship = Flea\n", fh.read())

    def test_no_other_save_is_touched(self):
        before = self._files()
        for op, save in (("craft", "${runSave}"), ("craft", "default"), ("lose", "${runSave}"), ("lose", "default"), ("newer", "${runSave} - Rita")):
            with self.subTest(save=save):
                self.assertFalse(self._run(op, save)["met"])
        self.assertEqual(before, self._files())


class RaceFolderHarnessStepAfterAnUnmetStepSmokeTests(unittest.TestCase):
    """Multiplayer T-06 review: a harness step runs only while every step driven
    before it is met. On a MISSION-OK run a post-mission step that answers ERROR does
    not stop the drive (the run reds PARSEK-FAIL(mission-outcome) or (unmet-step)),
    and a later harness step premised on that step's work (a delete of a file it
    should have written) would fail and turn the Parsek fault into the terminal
    INVALID(harness-step), dropping its cause. The harness step is skipped instead,
    so the earlier step owns the verdict; with nothing unmet before it, a failing
    harness step still reads INVALID(harness-step), never retried. Built from
    PostMissionOutcomeSmokeTests' kerbal-lost run."""

    DELETE = {"harness": "raceFolder",
              "args": {"op": "delete", "path": "players/p1/standing.cfg"}}

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-racefolder-unmet-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "b1-pad-craft")
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.log_path = os.path.join(run.RESULTS_DIR, "racefolder_unmet_harness.log")
        self.logger = run.HarnessLogger(self.log_path)

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _run(self, ksp_mode, with_harness_step=True, launch_files=None):
        spec = _make_autopilot_spec(self.template)
        spec["fixture"]["race"] = {"sharedFolder": hlib.RACE_SHARED_EMPTY}
        tail = [dict(s) for s in PostMissionOutcomeSmokeTests.TAIL]
        if with_harness_step:
            # After EvaChuteDeploy, before StopRecording: index 5 of the driver.
            tail.insert(2, dict(self.DELETE))
        spec["driver"]["steps"] = spec["driver"]["steps"][:3] + tail
        # Blind, so the only thing that can red the run is a step's own verdict.
        spec["expectations"]["logContracts"] = {"required": [], "forbidden": []}
        rt = FakeRuntime(ksp_mode, mission_mode="ok", venv_ok=True,
                         launch_files=launch_files)
        result = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                                 prior_boot_crashed=False, logger=self.logger)
        self.logger.close()
        with open(self.log_path, encoding="utf-8") as fh:
            self.log = fh.read()
        self.logger = run.HarnessLogger(self.log_path)
        with open(os.path.join(self.instance, "parsek-test-commands.txt"),
                  encoding="utf-8") as fh:
            self.commands = fh.read()
        return result

    def _retries(self, result):
        v = hlib.Verdict(result["verdict"], result["subkind"], False, "")
        return hlib.should_retry(v, attempt=1, retry_policy="once")

    def test_an_earlier_outcome_error_keeps_its_verdict(self):
        """THE review cell: without the fix this reads INVALID(harness-step)."""
        baseline = self._run("autopilot-kerballost", with_harness_step=False)
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, "mission-outcome"),
                         (baseline["verdict"], baseline["subkind"]))
        result = self._run("autopilot-kerballost")
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, "mission-outcome"),
                         (result["verdict"], result["subkind"]), result.get("note"))
        self.assertFalse(self._retries(result))
        self.assertEqual("EvaChuteDeploy",
                         result["verifiers"]["missionOutcome"]["firstUnmet"]["cmd"])
        self.assertNotIn("harnessStep", result["verifiers"])
        row = result["driver"]["harnessSteps"][0]
        self.assertEqual("0006", row["id"])
        self.assertFalse(row["met"])
        self.assertTrue(row["skipped"])
        self.assertIn("0005", row["reason"])
        self.assertNotIn("REFUSED", self.log)
        self.assertIn("harness step=5 id=0006 raceFolder", self.log)
        # The tail after the skipped step is still driven, as without the step.
        for sid, cmd in (("0007", "StopRecording"), ("0008", "CommitTree"),
                         ("0009", "FlushAndQuit")):
            self.assertIn("id=%s cmd=%s" % (sid, cmd), self.commands)

    def test_the_skipped_step_does_not_touch_the_folder(self):
        result = self._run("autopilot-kerballost", launch_files={
            "rs/0/players/p1/standing.cfg": "holder = p1\n"})
        self.assertEqual("mission-outcome", result["subkind"])
        self.assertTrue(result["driver"]["harnessSteps"][0]["skipped"])
        with open(os.path.join(self.instance, "rs", "0", "players", "p1", "standing.cfg"),
                  encoding="utf-8") as fh:
            self.assertEqual("holder = p1\n", fh.read())

    def test_with_nothing_unmet_before_it_a_failing_step_is_still_invalid(self):
        """The mirror direction: the same tail, every seam step OK, and the delete
        fails on its own -> terminal INVALID(harness-step), never retried."""
        result = self._run("autopilot")
        self.assertEqual((hlib.VERDICT_INVALID, hlib.HARNESS_STEP_INVALID_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))
        self.assertFalse(self._retries(result))
        row = result["driver"]["harnessSteps"][0]
        self.assertFalse(row["met"])
        self.assertNotIn("skipped", row)
        self.assertIn("does not exist", row["reason"])
        self.assertIn("REFUSED", self.log)

    def test_with_nothing_unmet_before_it_a_met_step_still_passes(self):
        result = self._run("autopilot", launch_files={
            "rs/0/players/p1/standing.cfg": "holder = p1\n"})
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        self.assertTrue(result["driver"]["harnessSteps"][0]["met"])
        self.assertFalse(os.path.exists(
            os.path.join(self.instance, "rs", "0", "players", "p1", "standing.cfg")))


class RaceParseRowSmokeTests(unittest.TestCase):
    """Multiplayer T-38: the raceParse row in a full fake run. It reads the race
    shared-folder snapshot and the lane's produced saves (the private post-quit copy on
    the pipelined path), so a next lane that wipes the instance first changes nothing;
    armed, a rival id in a produced save reds PARSEK-FAIL(race-isolation) and a scan
    that proves nothing reads INVALID(race-parse); private data in the shared folder reds
    PARSEK-FAIL(race-folder-leak); unarmed, it reports only; a spec without [fixture.race] gets no row."""

    FIXTURE = "two-players"
    PLAYER_A = "p_" + "a" * 32
    PLAYER_B = "p_" + "b" * 32
    REC_A = "a" * 8 + "0" * 24
    REC_B = "b" * 8 + "0" * 24
    RUN_SAVE = "fresh-career"

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek harness raceparse ")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, self.RUN_SAVE)
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write(self._sfs(self.PLAYER_A))
        self.fixtures = os.path.join(self.tmp, "fixtures", "race")
        self.folder = test_racefolder.folder(self.PLAYER_A, self.PLAYER_B, flight=self.REC_A,
                                             second_flight=self.REC_B)
        for rel, data in self.folder.items():
            path = os.path.join(self.fixtures, self.FIXTURE, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as fh:
                fh.write(data)
        self._orig = (run.RESULTS_DIR, run.RACE_FIXTURES_DIR)
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        run.RACE_FIXTURES_DIR = self.fixtures
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "raceparse_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR, run.RACE_FIXTURES_DIR = self._orig
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _sfs(self, player):
        return ("GAME\n{\n\tSCENARIO\n\t{\n\t\tname = %s\n\t\t%s = %s\n\t}\n}\n"
                % (raceparse.RACE_MARK_SCENARIO, raceparse.RACE_MARK_PLAYER_KEY, player))

    def _spec(self, gating=True, shared=None, saves=None, race=True):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-raceparse"
        if race:
            spec["fixture"]["race"] = {"sharedFolder": shared or "fixtures/race/" + self.FIXTURE}
        if gating is not None:
            spec["expectations"]["race"] = {"gating": gating}
        if saves:
            spec["fixture"]["snapshotSaves"] = list(saves)
        return spec

    def _leak(self, save=None, rival=None):
        return {"saves/%s/Parsek/Recordings/own.prec.txt" % (save or self.RUN_SAVE):
                "parent = %s\n" % (rival or self.REC_B)}

    def _attempt(self, spec, launch_files=None, **kw):
        return run.run_attempt(spec, self.instance, self.tmp,
                               FakeRuntime("pass", launch_files=launch_files), attempt=1,
                               prior_boot_crashed=False, logger=self.logger, **kw)

    def test_an_armed_leak_reds_race_isolation(self):
        result = self._attempt(self._spec(), self._leak())
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, hlib.RACE_ISOLATION_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))
        row = result["verifiers"]["raceParse"]
        self.assertEqual((raceparse.STATUS_FAIL, True, True),
                         (row["status"], row["gating"], row["leaked"]))
        self.assertEqual(result["runId"] + "_race", row["raceSnapshot"])
        (save,) = row["saves"]
        self.assertEqual((self.RUN_SAVE, self.PLAYER_A, 1), (save["save"], save["ownPlayer"],
                                                             save["findingCount"]))
        self.assertIn("Parsek/Recordings/own.prec.txt", save["findings"][0])
        self.assertIn(self.REC_B, save["findings"][0])

    def test_an_armed_clean_run_passes(self):
        result = self._attempt(self._spec())
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        row = result["verifiers"]["raceParse"]
        self.assertEqual((raceparse.STATUS_PASS, False, False),
                         (row["status"], row["leaked"], row["unevaluable"]))
        # Not vacuous: B's player, recording and mission ids were looked for, and every
        # file of the folder was read.
        self.assertEqual(3, row["saves"][0]["idsScanned"])
        self.assertEqual((raceparse.STATUS_PASS, 2, 1),
                         (row["folder"]["status"], row["folder"]["players"],
                          row["folder"]["playersWithSave"]))
        self.assertFalse(row["folderLeaked"])

    def test_the_board_oracle_reads_the_log_of_the_run(self):
        import test_raceboard as board
        good = board.bobs_turn(before={})
        wrong = board.bobs_turn(before={}, after=board.held(board.ANA))
        for log, gating, verdict, subkind, status in (
                (good, True, hlib.VERDICT_PASS, "", "PASS"),
                (wrong, False, hlib.VERDICT_PASS, "", "FAIL"),
                (wrong, True, hlib.VERDICT_PARSEK_FAIL, hlib.RACE_BOARD_SUBKIND, "FAIL"),
                ("", True, hlib.VERDICT_INVALID, hlib.RACE_PARSE_INVALID_SUBKIND, "ERROR")):
            with self.subTest(status=status, gating=gating):
                if os.path.isfile(os.path.join(self.instance, "KSP.log")):
                    os.remove(os.path.join(self.instance, "KSP.log"))   # a real boot starts it over
                spec = self._spec()
                spec["expectations"]["race"].update(board.block(gating))
                result = run.run_attempt(
                    spec, self.instance, self.tmp,
                    FakeRuntime("pass", ghost_lifecycle_log_text=log), attempt=1,
                    prior_boot_crashed=False, logger=self.logger)
                self.assertEqual((verdict, subkind), (result["verdict"], result["subkind"]),
                                 result.get("note"))
                self.assertEqual(status, result["verifiers"][raceboard.ROW_NAME]["status"])
        self.assertNotIn(raceboard.ROW_NAME, self._attempt(self._spec())["verifiers"])

    def _shared(self, name, text):
        """The game writes one file into its player's part of the shared race folder."""
        return {"rs/0/players/%s/%s" % (self.PLAYER_A, name): text}

    def test_private_data_the_game_shared_reds_race_folder_leak(self):
        record = self.folder["players/%s/player.cfg" % self.PLAYER_A].decode("utf-8")
        for leak, name, text in (
                ("money", "player.cfg", record + "funds = 25000\n"),
                ("save-name", "player.cfg", record.replace("2026-12-22T18:30:05Z", self.RUN_SAVE)),
                ("path", "player.cfg", record.replace("2026-12-22T18:30:05Z", "C:\\Users\\x")),
                ("file", "local.cfg", "look = 1\n")):
            with self.subTest(leak=leak):
                result = self._attempt(self._spec(), self._shared(name, text))
                self.assertEqual((hlib.VERDICT_PARSEK_FAIL, hlib.RACE_FOLDER_LEAK_SUBKIND),
                                 (result["verdict"], result["subkind"]), result.get("note"))
                row = result["verifiers"]["raceParse"]
                self.assertEqual((False, True), (row["leaked"], row["folderLeaked"]))
                self.assertEqual([leak], row["folder"]["leaks"], row["folder"]["findings"])

    def test_what_others_leave_in_the_folder_passes_an_armed_scan(self):
        # A sync program's files, a standing that is half there and the harness's own edit.
        record = self.folder["players/%s/player.cfg" % self.PLAYER_A].decode("utf-8")
        files = self._shared("player.cfg", record + hlib.RACE_FOLDER_EDIT_BYTES.decode("ascii"))
        files.update(self._shared("desktop.ini", "[.ShellClassInfo]\n"))
        files.update(self._shared("player (1).cfg", record))
        files.update(self._shared("player.cfg.parsek-part", record[:40]))
        files["rs/0/players/%s/standings/000002.pstd" % self.PLAYER_B] = "STANDING\n{\n"
        result = self._attempt(self._spec(), files)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        folder = result["verifiers"]["raceParse"]["folder"]
        self.assertEqual((0, 2), (folder["findingCount"], folder["unreadCount"]), folder)
        self.assertEqual((1, 1, 1), tuple(folder["filesByKind"][k]
                                          for k in ("sync", "conflict", "leftover")))

    def test_a_standing_the_save_shared_and_the_folder_lacks_is_no_pass(self):
        files = {"saves/%s/Parsek/Race/own/index.cfg" % self.RUN_SAVE:
                 "indexVersion = 1\ncopiedOut = 000001.pstd\n"}
        self.assertEqual(hlib.VERDICT_PASS, self._attempt(self._spec(), files)["verdict"])
        gone = os.path.join(self.fixtures, self.FIXTURE, "players", self.PLAYER_A, "standings")
        shutil.rmtree(gone)
        result = self._attempt(self._spec(), files)
        self.assertEqual((hlib.VERDICT_INVALID, hlib.RACE_PARSE_INVALID_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))

    def test_an_unarmed_folder_leak_is_reported_and_moves_no_verdict(self):
        result = self._attempt(self._spec(gating=False), self._shared("local.cfg", "look = 1\n"))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        self.assertTrue(result["verifiers"]["raceParse"]["folderLeaked"])

    def test_a_shared_file_that_does_not_read_is_no_pass(self):
        name = "payload/%s.%s.prec" % (self.REC_A, test_racefolder.HASH)
        result = self._attempt(self._spec(), self._shared(name, "x\n"))
        self.assertEqual((hlib.VERDICT_INVALID, hlib.RACE_PARSE_INVALID_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))

    def test_an_unarmed_leak_is_reported_and_moves_no_verdict(self):
        for gating in (None, False):
            with self.subTest(gating=gating):
                result = self._attempt(self._spec(gating=gating), self._leak())
                self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
                row = result["verifiers"]["raceParse"]
                self.assertEqual((raceparse.STATUS_FAIL, False, True),
                                 (row["status"], row["gating"], row["leaked"]))

    def test_the_row_reads_the_snapshots_after_the_next_lane_wiped_the_instance(self):
        deferred = self._attempt(self._spec(), self._leak(), defer_post_quit=True)
        self.assertIsNotNone(deferred.post_quit_copy)
        # The next race lane stages over the instance before lane 1's verification:
        # the shared folder is wiped and the run save is re-staged without the leak.
        ok, _, _ = run.stage_fixture(self._spec(shared="empty"), self.instance,
                                     run.Runtime(), self.logger)
        self.assertTrue(ok)
        self.assertEqual([], os.listdir(os.path.join(self.instance, "rs", "0")))
        self.assertFalse(os.path.exists(os.path.join(self.instance, "saves", self.RUN_SAVE,
                                                     "Parsek")))
        result = deferred.finish(self.logger)
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, hlib.RACE_ISOLATION_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))
        row = result["verifiers"]["raceParse"]
        self.assertEqual(len(self.folder), row["folderFiles"])
        self.assertEqual(1, row["saves"][0]["findingCount"])

    def test_a_named_save_is_scanned_against_its_own_player(self):
        # B's save names B in its mark, so A's player id is the rival there.
        b_save = self.RUN_SAVE + "-b"
        files = {"saves/%s/persistent.sfs" % b_save: self._sfs(self.PLAYER_B)}
        files.update(self._leak(save=b_save, rival=self.PLAYER_A))
        result = self._attempt(self._spec(saves=["${runSave}-b"]), files)
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, hlib.RACE_ISOLATION_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))
        run_row, b_row = result["verifiers"]["raceParse"]["saves"]
        self.assertEqual((self.RUN_SAVE, 0), (run_row["save"], run_row["findingCount"]))
        self.assertEqual((b_save, self.PLAYER_B, 1),
                         (b_row["save"], b_row["ownPlayer"], b_row["findingCount"]))
        self.assertIn(self.PLAYER_A, b_row["findings"][0])

    def test_an_armed_scan_with_no_rival_reads_invalid(self):
        result = self._attempt(self._spec(shared="empty"))
        self.assertEqual((hlib.VERDICT_INVALID, hlib.RACE_PARSE_INVALID_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))
        row = result["verifiers"]["raceParse"]
        self.assertEqual((raceparse.STATUS_VACUOUS, True), (row["status"], row["unevaluable"]))

    def test_a_missing_named_save_names_its_own_cause(self):
        result = self._attempt(self._spec(saves=["${runSave}-b"]))
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, hlib.SNAPSHOT_SAVE_MISSING_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))
        row = result["verifiers"]["raceParse"]
        self.assertEqual((raceparse.STATUS_ERROR, True), (row["status"], row["unevaluable"]))

    VERA = "p_d97b2b29bc9c4d5b8abc438a748281a8"
    TORN = {"rs/0/players/%s/standings/000003.pstd" % VERA: "STANDING\n"}

    def _structure(self, gating=True, saves=None, **row):
        """The race of the golden format folder and its player's own copy, with one row of
        structure windows. The leak scan stays unarmed: the two halves are armed apart."""
        golden = os.path.join(os.path.dirname(os.path.dirname(HERE)), "Source", "Parsek.Tests",
                              "Fixtures", "FormatGolden", "v5")
        race = os.path.join(self.fixtures, "golden")
        if not os.path.isdir(race):
            shutil.copytree(os.path.join(golden, "shared"), race)
            shutil.copytree(os.path.join(golden, "Parsek", "Race", "own"),
                            os.path.join(self.template, "Parsek", "Race", "own"))
            with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
                fh.write(self._sfs(self.VERA))
        spec = self._spec(gating=None, shared="fixtures/race/golden", saves=saves)
        spec["expectations"]["race"] = {"structure": {"gating": gating, "player": [
            dict(row, slot=0)]}}
        return spec

    def test_an_armed_structure_window_that_holds_passes(self):
        spec = self._structure(standings=2, latestSeq=2, latestComplete=2, links=1, behind=0,
                               brokenLinks=0, gaps=0, unusable=0, missingFiles=0, changedFiles=0,
                               mirrorDiffs=0)
        result = self._attempt(spec)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        row = result["verifiers"]["raceParse"]
        self.assertEqual(("PASS", True, []), (row["structure"]["status"],
                                              row["structure"]["gating"],
                                              row["structure"]["mismatches"]))
        (player,) = row["structure"]["players"]
        # No flight of the golden folder was flown again, so that one count has nothing to read.
        self.assertEqual(["supersededShared"], [k for k, n in player["read"].items() if not n])

    def test_an_armed_structure_window_that_does_not_hold_reds_race_structure(self):
        result = self._attempt(self._structure(behind=0, mirrorDiffs=0), self.TORN)
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, hlib.RACE_STRUCTURE_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))
        structure = result["verifiers"]["raceParse"]["structure"]
        self.assertEqual(["race.structure.slot0.behind", "race.structure.slot0.mirrorDiffs"],
                         [m.split(" ")[0] for m in structure["mismatches"]])

    def test_an_unarmed_structure_window_is_reported_and_moves_no_verdict(self):
        result = self._attempt(self._structure(gating=False, behind=0), self.TORN)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        structure = result["verifiers"]["raceParse"]["structure"]
        self.assertEqual(("REPORT", 1), (structure["status"], len(structure["mismatches"])))

    def test_an_armed_structure_window_over_an_unread_save_reads_invalid(self):
        spec = self._structure(saves=["${runSave}-b"], mirrorDiffs=0)
        result = self._attempt(spec, {
            "saves/%s-b/persistent.sfs" % self.RUN_SAVE: "GAME\n{\n"})
        self.assertEqual((hlib.VERDICT_INVALID, hlib.RACE_PARSE_INVALID_SUBKIND),
                         (result["verdict"], result["subkind"]), result.get("note"))

    def test_the_plan_says_which_half_is_armed(self):
        for gating, needle in ((True, "raceStructure(armed: "), (False, "raceStructure(report-only"),
                               (None, "")):
            spec = self._structure(gating=gating is True, gaps=0)
            if gating is None:
                spec["expectations"].pop("race")
            out = io.StringIO()
            with contextlib.redirect_stdout(out):
                run.print_dry_run_plan([spec], lambda p: self.instance, self.logger)
            self.assertIn("raceParse(report-only leak scan)", out.getvalue())
            self.assertEqual(bool(needle), "raceStructure(" in out.getvalue())
            self.assertIn(needle, out.getvalue())
            self.assertEqual(0 if gating is None else 1, out.getvalue().count("raceStructure("))
            self.assertNotIn("raceBoardOracle(", out.getvalue())
        spec["expectations"]["race"] = {"structure": {"gaps": 0},
                                        "board": {"gating": True, "readings": ["x"]}}
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            run.print_dry_run_plan([spec], lambda p: self.instance, self.logger)
        self.assertIn("raceStructure(report-only windows), raceBoardOracle(armed: ", out.getvalue())

    def test_a_spec_without_the_race_fixture_has_no_row(self):
        result = self._attempt(self._spec(gating=None, race=False))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("note"))
        self.assertNotIn("raceParse", result["verifiers"])
        self.assertNotIn("raceSnapshot", result)


class ReadSaveStructureRewindPointListingTests(unittest.TestCase):
    """run.read_save_structure attaches the Parsek/RewindPoints listing beside a
    Parsek save, so the rewind block's two file facets are measured."""

    _SFS = ("GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n"
            "\t\tREWIND_POINTS\n\t\t{\n\t\t\tPOINT\n\t\t\t{\n"
            "\t\t\t\trewindPointId = rp_kept\n\t\t\t\tsessionProvisional = False\n"
            "\t\t\t}\n\t\t}\n\t}\n}\n")

    def _save_dir(self, rp_files):
        d = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, d, ignore_errors=True)
        with open(os.path.join(d, "persistent.sfs"), "w", encoding="utf-8") as fh:
            fh.write(self._SFS)
        if rp_files is not None:
            rp_dir = os.path.join(d, "Parsek", "RewindPoints")
            os.makedirs(rp_dir)
            for name in rp_files:
                with open(os.path.join(rp_dir, name), "w", encoding="utf-8") as fh:
                    fh.write("x")
        return d

    def test_listing_is_attached_and_unlisted_files_counted(self):
        snap = run.read_save_structure(self._save_dir(["rp_kept.sfs", "rp_reverted.sfs"]))
        self.assertEqual(("rp_kept.sfs", "rp_reverted.sfs"), snap.rewind_point_files)
        rewind = run.saveparse.observed_structure_facets(snap)["rewind"]
        self.assertEqual(2, rewind["rewindPointFiles"])
        self.assertEqual(1, rewind["unlistedRewindPointFiles"])

    def test_a_missing_folder_is_a_measured_empty_listing(self):
        snap = run.read_save_structure(self._save_dir(None))
        self.assertEqual((), snap.rewind_point_files)
        self.assertEqual(0, run.saveparse.observed_structure_facets(snap)["rewind"]["rewindPointFiles"])


import _partparity_fixture as _ppfx  # noqa: E402
import partparity as _pp  # noqa: E402


class PartParityHarvestSmokeTests(unittest.TestCase):
    """The part parity harvest leg and the partParity row over the REAL run loop
    (fake runtime; design-part-ghost-parity.md 5.1, 6, 10). The fake KSP answers
    `PartParitySweep op=reset` by clearing <root>/parsek-partparity/<label>/ and
    `op=run` by copying a synthetic sweep into it; run.py must move the directory out
    of the instance into results/<runId>_partparity/<label>/ while the lock is held,
    judge it there (never through the pipelined private copy), write the verdicts file
    beside it, archive only the manifest and the sidecars, and classify the three
    instrument gates as INVALID."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-pp-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "eva2-lko-crewed")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self.src = os.path.join(self.tmp, "sweep-src")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "pp_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _spec(self, label="pp1"):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-partparity"
        spec["driver"]["steps"] = [
            {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent"},
             "expect": "OK", "budget": 30},
            {"cmd": "PartParitySweep", "args": {"label": label, "op": "reset"},
             "expect": "OK", "budget": 60},
            {"cmd": "PartParitySweep", "args": {"label": label, "op": "run", "skins": "all",
                                                "controls": "true", "maxSeconds": "60"},
             "expect": "OK", "budget": 60},
            {"cmd": "FlushAndQuit", "expect": "OK"},
        ]
        spec["expectations"]["logContracts"]["required"] = []
        spec["expectations"]["partParity"] = {"gating": False}
        spec["retry"] = {"policy": "none"}
        return spec

    def _run(self, spec, defer=False, source=True, **kwargs):
        rt = FakeRuntime("pass", part_parity_source=self.src if source else None, **kwargs)
        out = run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                              prior_boot_crashed=False, logger=self.logger,
                              defer_post_quit=defer)
        if defer:
            self.assertIsInstance(out, run._DeferredAttempt)
            self.assertIsNotNone(out.post_quit_copy)
            # The private copy never carries the sweep: it is already under results/.
            for _root, dirs, files in os.walk(out.post_quit_copy.root):
                self.assertNotIn(hlib.PARTPARITY_INSTANCE_ROOT, dirs)
                self.assertFalse(any(f.endswith(_pp.SIDECAR_SUFFIX) for f in files))
            out = out.finish(self.logger)
        return out

    def _pp_dir(self, result, label="pp1"):
        return os.path.join(run.RESULTS_DIR, hlib.partparity_results_dir_name(result["runId"]),
                            label)

    def _log(self):
        with open(self.logger.log_path, encoding="utf-8") as fh:
            return fh.read()

    def test_the_sweep_is_moved_judged_in_place_and_reported(self):
        _ppfx.build_sweep(self.src, parts=3)
        result = self._run(self._spec())
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        label_dir = self._pp_dir(result)
        self.assertTrue(os.path.isfile(os.path.join(label_dir, _pp.MANIFEST_FILE)))
        # MOVED, not copied: the instance no longer holds the label dir.
        self.assertFalse(os.path.isdir(os.path.join(
            self.instance, hlib.PARTPARITY_INSTANCE_ROOT, "pp1")))
        row = result["verifiers"]["partParity"]
        self.assertEqual(_pp.STATUS_REPORT, row["status"])
        self.assertEqual("moved", row["harvest"]["labels"][0]["result"])
        self.assertGreater(row["harvest"]["labels"][0]["files"], 20)
        self.assertEqual(3, row["sweeps"][0]["counts"]["cases"])
        self.assertEqual(9, row["sweeps"][0]["recomputed"])  # 8 controls + 1 sampled part
        with open(os.path.join(label_dir, _pp.VERDICTS_FILE), encoding="utf-8") as fh:
            doc = json.load(fh)
        self.assertEqual(_pp.VERDICTS_SCHEMA, doc["schema"])
        self.assertEqual(result["runId"], doc["runId"])
        log = self._log()
        self.assertIn("[PartParity] harvest run=%s label=pp1 result=moved" % result["runId"], log)
        self.assertIn("verify partParity status=REPORT gating=False subkind=- label=pp1", log)

    def test_the_pipelined_path_judges_the_same_dir_with_the_same_verdict(self):
        _ppfx.build_sweep(self.src, parts=3)
        result = self._run(self._spec(), defer=True)
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertEqual(_pp.STATUS_REPORT, result["verifiers"]["partParity"]["status"])
        self.assertTrue(os.path.isfile(os.path.join(self._pp_dir(result), _pp.VERDICTS_FILE)))

    def test_a_bad_control_is_invalid_parity_controls(self):
        _ppfx.build_sweep(self.src, control_outcome="bad")
        result = self._run(self._spec())
        self.assertEqual((hlib.VERDICT_INVALID, "parity-controls"),
                         (result["verdict"], result["subkind"]))
        self.assertIn("partParity label=pp1 controls: ctl-ghost-flip:bad", self._log())

    def test_a_sweep_that_never_wrote_is_invalid_parity_incomplete(self):
        # op=reset made the label dir, op=run wrote nothing into it: no manifest.
        result = self._run(self._spec(), source=False)
        self.assertEqual((hlib.VERDICT_INVALID, "parity-incomplete"),
                         (result["verdict"], result["subkind"]))
        self.assertEqual("moved", result["verifiers"]["partParity"]["harvest"]["labels"][0]["result"])

    def test_a_label_the_instance_never_held_is_recorded_absent(self):
        record = run._harvest_part_parity(self._spec(label="ghost"), "RID", self.instance,
                                          self.logger)
        self.assertEqual([{"label": "ghost", "result": "absent", "files": 0, "bytes": 0}],
                         record["labels"])
        self.assertIsNone(run._harvest_part_parity(_make_spec(self.template, 30, 600), "RID",
                                                   self.instance, self.logger))

    def test_a_tampered_sidecar_is_invalid_parity_instrument(self):
        _ppfx.build_sweep(self.src)
        path = os.path.join(self.src, "ctl-ghost-flip" + _pp.SIDECAR_SUFFIX)
        with open(path, encoding="utf-8") as fh:
            doc = json.load(fh)
        doc["views"][1]["realPx"] += 3
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(doc))
        result = self._run(self._spec())
        self.assertEqual((hlib.VERDICT_INVALID, "parity-instrument"),
                         (result["verdict"], result["subkind"]))

    def test_an_armed_lane_reds_parsek_fail_part_parity(self):
        _ppfx.build_sweep(self.src, parts=2, part_ghost_shift=3)
        spec = self._spec()
        self.assertEqual(hlib.VERDICT_PASS, self._run(spec)["verdict"], "report-only")
        spec["expectations"]["partParity"]["gating"] = True
        result = self._run(spec)
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, "part-parity"),
                         (result["verdict"], result["subkind"]))

    def test_a_cross_volume_rename_falls_back_to_copy_and_delete(self):
        _ppfx.build_sweep(self.src, parts=1)
        orig = os.rename

        def rename(a, b):
            if hlib.PARTPARITY_INSTANCE_ROOT in str(a):
                raise OSError(18, "Invalid cross-device link")
            return orig(a, b)
        with mock.patch.object(run.os, "rename", rename):
            result = self._run(self._spec())
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertEqual("copied",
                         result["verifiers"]["partParity"]["harvest"]["labels"][0]["result"])
        self.assertFalse(os.path.isdir(os.path.join(
            self.instance, hlib.PARTPARITY_INSTANCE_ROOT, "pp1")))

    def test_any_other_rename_failure_is_recorded_and_reds_incomplete(self):
        _ppfx.build_sweep(self.src, parts=1)
        orig = os.rename

        def rename(a, b):
            if hlib.PARTPARITY_INSTANCE_ROOT in str(a):
                raise PermissionError(13, "locked")
            return orig(a, b)
        with mock.patch.object(run.os, "rename", rename):
            result = self._run(self._spec())
        harvest = result["verifiers"]["partParity"]["harvest"]["labels"][0]
        self.assertEqual("failed", harvest["result"])
        self.assertIn("PermissionError", harvest["reason"])
        self.assertEqual((hlib.VERDICT_INVALID, "parity-incomplete"),
                         (result["verdict"], result["subkind"]))

    def test_the_archive_takes_the_manifest_and_sidecars_only(self):
        _ppfx.build_sweep(self.src, parts=2)
        result = self._run(self._spec())
        archive = os.path.join(self.tmp, "archive")
        final = run.archive_run_results(result["runId"], run.RESULTS_DIR, archive,
                                        self.logger.log_path, self.logger,
                                        instance_dir=self.instance)
        self.assertIsNotNone(final)
        names = sorted(os.listdir(os.path.join(final, "partparity", "pp1")))
        self.assertEqual(2 + len(_pp.CONTROL_IDS) + 1, len(names))  # sidecars + manifest
        self.assertIn(_pp.MANIFEST_FILE, names)
        self.assertTrue(all(n == _pp.MANIFEST_FILE or n.endswith(_pp.SIDECAR_SUFFIX)
                            for n in names), names)
        # The archive's own manifest.json is still the run's, and lists the sweep files.
        with open(os.path.join(final, "manifest.json"), encoding="utf-8") as fh:
            arch = json.load(fh)
        self.assertEqual(result["runId"], arch["runId"])
        self.assertIn("partparity/pp1/manifest.json", [f["name"] for f in arch["files"]])

    def test_retention_prunes_the_oldest_partparity_dirs_and_spares_shots(self):
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        for i in range(hlib.PARTPARITY_KEEP_DIRS + 2):
            d = os.path.join(run.RESULTS_DIR, "2026-01-0%d_0000_X_partparity" % (i + 1))
            os.makedirs(os.path.join(d, "pp1"))
            os.utime(d, (1000 + i, 1000 + i))
        os.makedirs(os.path.join(run.RESULTS_DIR, "2026-01-01_0000_X_shots"))
        run._prune_partparity_dirs("2026-01-01_0000_X_partparity", self.logger)
        left = sorted(n for n in os.listdir(run.RESULTS_DIR) if n.endswith("_partparity"))
        self.assertEqual(hlib.PARTPARITY_KEEP_DIRS + 1, len(left))
        self.assertIn("2026-01-01_0000_X_partparity", left)      # protected
        self.assertNotIn("2026-01-02_0000_X_partparity", left)   # oldest unprotected
        self.assertTrue(os.path.isdir(os.path.join(run.RESULTS_DIR, "2026-01-01_0000_X_shots")))

    def test_retention_keeps_the_pictures_of_red_and_yellow_parts(self):
        def sweep(day, verdicts, invalid=None):
            root = os.path.join(run.RESULTS_DIR, "2026-01-%02d_0000_X_partparity" % day)
            os.makedirs(os.path.join(root, "pp1"))
            for part in list(verdicts or {"A": None}) + ["ctl"] * (verdicts is not None):
                if part == "ctl":
                    with open(os.path.join(root, "pp1", _pp.CONTROL_IDS[0] + ".png"), "w") as fh:
                        fh.write("x")
                    continue
                for tail in (".png", ".thumb.png", ".part.json"):
                    with open(os.path.join(root, "pp1", part + "--1" + tail), "w") as fh:
                        fh.write("x")
            if verdicts is not None:
                with open(os.path.join(root, "pp1", _pp.VERDICTS_FILE), "w") as fh:
                    json.dump({"invalidSubkind": invalid, "cases": [
                        {"caseId": p + "--1", "part": p, "verdict": v, "reasons": []}
                        for p, v in verdicts.items()]}, fh)
            os.utime(root, (1000 + day, 1000 + day))
            return root

        def pictures(root):
            return sorted(n for n in os.listdir(os.path.join(root, "pp1")) 
                          if n.endswith(".png") and n != _pp.CONTROL_IDS[0] + ".png")

        mixed = sweep(1, {"A": "pass", "B": "fail", "C": "warn", "D": "pass"})
        green = sweep(2, {"A": "pass"})
        unread = sweep(3, None)
        invalid = sweep(4, {"A": "pass"}, invalid="parity-controls")
        newest = [sweep(10 + i, {"A": "pass", "D": "fail" if i == 0 else "pass"})
                  for i in range(hlib.PARTPARITY_KEEP_DIRS)]
        for _ in range(2):   # a second pass changes nothing
            run._prune_partparity_dirs("", self.logger)
            self.assertEqual(["B--1.png", "B--1.thumb.png", "C--1.png", "C--1.thumb.png",
                              "D--1.png", "D--1.thumb.png"], pictures(mixed))
            self.assertTrue(os.path.isfile(os.path.join(mixed, "pp1", "A--1.part.json")))
            self.assertTrue(os.path.isfile(os.path.join(mixed, "pp1", _pp.THINNED_MARKER)))
            self.assertFalse(os.path.isdir(green))
            self.assertEqual(2, len(pictures(unread)))
            self.assertEqual(2, len(pictures(invalid)))
            self.assertTrue(all(len(pictures(n)) == 4 for n in newest))

    @unittest.skipUnless(os.name == "nt", "junctions")
    def test_retention_never_goes_behind_a_link(self):
        away = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, away, True)
        for sub in ("sweep/pp1", "label"):
            d = os.path.join(away, *sub.split("/"))
            os.makedirs(d)
            with open(os.path.join(d, "A--1.png"), "w") as fh:
                fh.write("x")
            with open(os.path.join(d, _pp.VERDICTS_FILE), "w") as fh:
                json.dump({"cases": [{"caseId": "A--1", "part": "A", "verdict": "pass"}]}, fh)
        os.makedirs(run.RESULTS_DIR, exist_ok=True)
        for i in range(hlib.PARTPARITY_KEEP_DIRS):
            os.makedirs(os.path.join(run.RESULTS_DIR, "2026-01-1%d_0000_X_partparity" % i, "pp1"))
        old = os.path.join(run.RESULTS_DIR, "2026-01-01_0000_X_partparity")
        os.makedirs(old)
        links = {os.path.join(run.RESULTS_DIR, "2026-01-02_0000_X_partparity"): "sweep",
                 os.path.join(old, "pp1"): "label"}
        for link, target in links.items():
            subprocess.run(["cmd", "/c", "mklink", "/J", link, os.path.join(away, target)],
                           check=True, capture_output=True)
            self.addCleanup(lambda p=link: os.path.lexists(p) and os.rmdir(p))
        os.utime(old, (1000, 1000))
        run._prune_partparity_dirs("", self.logger)
        for sub in ("sweep/pp1", "label"):
            self.assertEqual(sorted(os.listdir(os.path.join(away, *sub.split("/")))),
                             sorted(["A--1.png", _pp.VERDICTS_FILE]))

    def test_a_lane_with_no_sweep_has_no_row_and_no_dir(self):
        result = self._run(_make_spec(self.template, 30, 600), source=False)
        self.assertNotIn("partParity", result["verifiers"])
        self.assertFalse(any(n.endswith("_partparity") for n in os.listdir(run.RESULTS_DIR)))

    def test_the_dry_run_names_the_harvest_and_the_row(self):
        buf = io.StringIO()
        with mock.patch("sys.stdout", buf):
            run.print_dry_run_plan([self._spec()], lambda _p: "C:/instance", self.logger)
        out = buf.getvalue()
        self.assertIn("[HARVEST] move parsek-partparity/pp1 -> results/<runId>_partparity/", out)
        self.assertIn("partParity(labels: pp1; INVALID(parity-controls|parity-instrument|"
                      "parity-incomplete|parity-host-damaged|parity-state-press)", out)
        self.assertIn("parts report-only", out)
        spec = self._spec()
        spec["expectations"]["partParity"]["gating"] = True
        buf = io.StringIO()
        with mock.patch("sys.stdout", buf):
            run.print_dry_run_plan([spec], lambda _p: "C:/instance", self.logger)
        self.assertIn("parts armed -> PARSEK-FAIL(part-parity)", buf.getvalue())


class _BootSwitchRuntime(FakeRuntime):
    """A fake runtime whose LATER boots run another fake mode (``later_mode``): a second
    boot that crashes, or any per-boot difference a leg needs."""

    def __init__(self, mode, later_mode=None, **kwargs):
        super().__init__(mode, **kwargs)
        self.later_mode = later_mode
        self.boot_modes = []

    def launch(self, exe, args, env, cwd):
        if self.launch_count >= 1 and self.later_mode is not None:
            self.mode = self.later_mode
        self.boot_modes.append(self.mode)
        return super().launch(exe, args, env, cwd)


class TwoBootSmokeTests(unittest.TestCase):
    """Two-boot lanes (`relaunchAfter`, design-autotest-harness-core.md "Two-boot lanes",
    lane MRW-4) and the staging clear of the rewatch return points, over the REAL run
    loop: the fake game answers the Rewatch verb, quits on `op=abandon` with its return
    point marker left, and at its next boot recovers any marker another process left,
    which makes the relaunch and the staging clear observable without a game."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-twoboot-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance, exist_ok=True)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template, exist_ok=True)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "twoboot_harness.log"))
        self.rewatch_root = os.path.join(self.instance, *hlib.REWATCH_RETURN_POINT_SEGMENTS)

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    LOAD = {"cmd": "LoadGame", "args": {"save": "${runSave}", "name": "persistent",
                                        "scene": "spacecenter"}, "expect": "OK", "budget": 30}
    START = {"cmd": "Rewatch", "args": {"op": "start", "tree": "latest"}, "expect": "OK"}

    def _spec(self, steps, required=(), forbidden=()):
        spec = _make_spec(self.template, 30, 600)
        spec["id"] = "SMOKE-twoboot"
        spec["driver"]["steps"] = steps
        spec["expectations"]["logContracts"]["required"] = list(required)
        spec["expectations"]["logContracts"]["forbidden"] = (
            ["\\[Parsek\\]\\[ERROR\\]"] + list(forbidden))
        # Validated as a committed spec would be (the smoke template is an absolute temp
        # path, which only a committed spec may not use).
        vspec = copy.deepcopy(spec)
        vspec["fixture"]["saveTemplate"] = "fixtures/saves/fresh-career"
        res = hlib.validate_spec(vspec, run.load_registry())
        self.assertTrue(res.ok, res.errors)
        return spec

    def _two_boot_spec(self, mode="exit"):
        last = ({"cmd": "Rewatch", "args": {"op": "abandon"}, "expect": "OK"}
                if mode == "exit" else
                {"cmd": "Rewatch", "args": {"op": "status"}, "expect": "OK"})
        last = dict(last, relaunchAfter=mode)
        return self._spec(
            [self.LOAD, self.START, last, self.LOAD, {"cmd": "FlushAndQuit", "expect": "OK"}],
            required=[
                "\\[Rewatch\\] Adopted drone=4242 member=rec_fake0",
                "\\[Rewatch\\] Recovered unfinished rewatch folder=fresh-career restored=1 "
                "deleted=0 unchanged=3 verified=True",
                "\\[Rewatch\\] Recovery message shown folder=fresh-career posted=True",
                "(?s)Adopted drone=.*?\\[harness\\] ---- relaunch: boot 2 .*?"
                "Recovered unfinished rewatch",
            ],
            forbidden=["\\[Rewatch\\] Leave reason="])

    def _run(self, spec, rt):
        return run.run_attempt(spec, self.instance, self.tmp, rt, attempt=1,
                               prior_boot_crashed=False, logger=self.logger)

    def _harness_log(self):
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return fh.read()

    def _assert_two_boot_pass(self, result, rt, mode):
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"],
                         "expected PASS, got %s (%s)" % (result["verdict"],
                                                         result.get("subkind")))
        self.assertEqual(2, rt.launch_count)
        self.assertTrue(all(s["met"] for s in result["driver"]["steps"]))
        self.assertEqual(5, len(result["driver"]["steps"]))
        self.assertEqual(2, result["kspExit"]["boots"])
        row = result["kspExit"]["relaunches"][0]
        self.assertEqual(hlib.step_id_for_index(2), row["afterStep"])
        self.assertEqual(mode, row["mode"])
        self.assertEqual(2, row["boot"])
        self.assertIn("KSP.boot1.log", row["setAside"])
        # The stitch put boot 1 back in front of boot 2 and removed the set-aside file.
        self.assertFalse(os.path.exists(os.path.join(self.instance, "KSP.boot1.log")))
        with open(os.path.join(self.instance, "KSP.log"), "r", encoding="utf-8") as fh:
            log = fh.read()
        marker = hlib.RELAUNCH_STITCH_MARKER % 2
        self.assertLess(log.index("Adopted drone="), log.index(marker))
        self.assertLess(log.index(marker), log.index("Recovered unfinished rewatch"))
        self.assertEqual(2, log.count("SessionStart runUtc="))
        # Boot 2 replayed the journal: no id was answered twice.
        with open(os.path.join(self.instance, "parsek-test-responses.txt"), "r",
                  encoding="utf-8") as fh:
            ids = [l.split()[0] for l in fh if l.strip()]
        self.assertEqual(len(ids), len(set(ids)), ids)
        # No re-staging between the boots: one stage line in the attempt.
        self.assertEqual(1, self._harness_log().count("[Stage] stage save="))
        # Boot 2's recovery consumed the marker boot 1 left.
        self.assertFalse(os.path.isdir(os.path.join(self.rewatch_root, "fresh-career")))

    def test_an_exit_relaunch_waits_for_the_quit_and_reads_one_log(self):
        rt = FakeRuntime("pass")
        result = self._run(self._two_boot_spec("exit"), rt)
        self._assert_two_boot_pass(result, rt, "exit")
        self.assertEqual(0, result["kspExit"]["relaunches"][0]["exitCode"])

    def test_the_old_file_is_planted_once_between_the_boots(self):
        spec = self._two_boot_spec("exit")
        spec["driver"]["steps"][2]["relaunchOldFile"] = "notes/mrw4-old.txt"
        rt = FakeRuntime("pass")
        result = self._run(spec, rt)
        self._assert_two_boot_pass(result, rt, "exit")
        path = os.path.join(self.instance, "saves", "fresh-career", "notes", "mrw4-old.txt")
        self.assertTrue(os.path.isfile(path))
        self.assertGreater(time.time() - os.path.getmtime(path),
                           hlib.RELAUNCH_OLD_FILE_AGE_SECONDS - 60)
        self.assertEqual(1, self._harness_log().count("planted an old file between the boots"))

    def test_the_clock_is_raised_once_between_the_boots(self):
        spec = self._two_boot_spec("exit")
        spec["driver"]["steps"][2]["relaunchAddSeconds"] = 600
        sfs = "GAME\n{\n\tFLIGHTSTATE\n\t{\n\t\tUT = 3.5\n\t}\n}\n"
        with open(os.path.join(self.template, "persistent.sfs"), "w", encoding="utf-8") as fh:
            fh.write(sfs)
        path = os.path.join(self.instance, "saves", "fresh-career", "persistent.sfs")
        rt = FakeRuntime("pass")
        real_launch = rt.launch
        seen = []

        def launching(*args, **kwargs):
            with open(path, "r", encoding="utf-8") as fh:
                seen.append(fh.read())
            return real_launch(*args, **kwargs)
        rt.launch = launching
        self._assert_two_boot_pass(self._run(spec, rt), rt, "exit")
        self.assertEqual([sfs, sfs.replace("3.5", "603.5")], seen)
        self.assertEqual(1, self._harness_log().count("raised the save's clock between the boots"))

    def test_the_held_file_is_held_across_the_relaunch_and_let_go_after_the_next_step(self):
        spec = self._two_boot_spec("exit")
        spec["driver"]["steps"][2]["relaunchHoldFile"] = "persistent.sfs"
        rt = FakeRuntime("pass")
        opened = []
        real_open = run._open_exclusive
        real_launch = rt.launch
        closed_at_launch = []

        def opening(path):
            handle = real_open(path) if os.name != "nt" else open(path, "rb")
            opened.append((path, handle))
            return handle

        def launching(*args, **kwargs):
            closed_at_launch.append([h.closed for _, h in opened])
            return real_launch(*args, **kwargs)
        rt.launch = launching
        run._open_exclusive = opening
        try:
            result = self._run(spec, rt)
        finally:
            run._open_exclusive = real_open
        self._assert_two_boot_pass(result, rt, "exit")
        self.assertEqual([os.path.join(self.instance, "saves", "fresh-career",
                                       "persistent.sfs")], [p for p, _ in opened])
        # Not held in boot 1; held when boot 2 starts; free at the end.
        self.assertEqual([[], [False]], closed_at_launch)
        self.assertTrue(opened[0][1].closed)
        self.assertIn("released the held file (step id=%s answered)" % hlib.step_id_for_index(3),
                      self._harness_log())

    def test_a_step_hold_is_taken_before_the_command_and_let_go_after_the_answer(self):
        spec = self._two_boot_spec("exit")
        steps = spec["driver"]["steps"]
        steps[3] = dict(steps[3], holdFile="persistent.sfs")
        rt = FakeRuntime("pass")
        real_open, real_format = run._open_exclusive, run.format_command_line
        events, handles = [], []

        def opening(path):
            handles.append(open(path, "rb"))
            events.append("hold " + os.path.basename(path))
            return handles[-1]

        def formatting(step_id, verb, args):
            self.assertNotIn("holdFile", args)
            events.append("%s held=%s" % (step_id, [not h.closed for h in handles]))
            return real_format(step_id, verb, args)
        run._open_exclusive, run.format_command_line = opening, formatting
        try:
            result = self._run(spec, rt)
        finally:
            run._open_exclusive, run.format_command_line = real_open, real_format
        self._assert_two_boot_pass(result, rt, "exit")
        held, after = hlib.step_id_for_index(3), hlib.step_id_for_index(4)
        self.assertEqual(["hold persistent.sfs", held + " held=[True]"],
                         events[events.index("hold persistent.sfs"):][:2])
        self.assertIn(after + " held=[False]", events)
        self.assertIn("holding a file for step id=%s" % held, self._harness_log())
        self.assertIn("released the held file (step id=%s answered)" % held,
                      self._harness_log())

    def test_a_missing_file_is_not_held(self):
        drive = run.DriveResult()
        self.assertFalse(run.hold_file(drive, self.tmp, "none.txt", self.logger))
        self.assertIsNone(drive.held_file)
        run.release_held_file(drive, self.logger, "nothing held")
        self.assertIn("file NOT held", self._harness_log())

    def test_an_existing_file_is_never_overwritten(self):
        save = os.path.join(self.tmp, "a-save")
        os.makedirs(save)
        path = os.path.join(save, "mine.txt")
        with open(path, "w") as fh:
            fh.write("mine")
        self.assertFalse(run.plant_old_file(save, "mine.txt", self.logger))
        with open(path) as fh:
            self.assertEqual("mine", fh.read())
        self.assertFalse(run.plant_old_file(os.path.join(self.tmp, "none"), "x", self.logger))
        self.assertFalse(os.path.exists(os.path.join(self.tmp, "none")))

    def test_a_kill_relaunch_crashes_the_first_boot_and_recovers_in_the_second(self):
        rt = FakeRuntime("pass")
        result = self._run(self._two_boot_spec("kill"), rt)
        self._assert_two_boot_pass(result, rt, "kill")
        self.assertIn("killing KSP (pid=", self._harness_log())

    def test_without_the_relaunch_the_lane_reads_as_a_crash(self):
        # Negative control: the same steps with no relaunchAfter. Boot 1 quits after the
        # abandon and the next LoadGame finds no game: the batch crash it really is.
        spec = self._two_boot_spec("exit")
        del spec["driver"]["steps"][2]["relaunchAfter"]
        rt = FakeRuntime("pass")
        result = self._run(spec, rt)
        self.assertNotEqual(hlib.VERDICT_PASS, result["verdict"])
        self.assertEqual(1, rt.launch_count)
        self.assertNotIn("boots", result["kspExit"])

    def test_an_abandon_that_never_quits_is_killed_at_the_exit_window(self):
        rt = FakeRuntime("rewatch-abandon-hang")
        with mock.patch.object(hlib, "RELAUNCH_EXIT_WAIT_SECONDS", 1.0):
            result = self._run(self._two_boot_spec("exit"), rt)
        self.assertEqual(hlib.VERDICT_KILLED, result["verdict"], result.get("subkind"))
        self.assertEqual(1, rt.launch_count)
        self.assertIn("scope=%s" % hlib.RELAUNCH_KILL_SCOPE, self._harness_log())

    def test_a_second_boot_that_dies_before_answering_is_a_boot_crash(self):
        rt = _BootSwitchRuntime("pass", later_mode="bootcrash")
        result = self._run(self._two_boot_spec("exit"), rt)
        self.assertEqual(["pass", "bootcrash"], rt.boot_modes)
        self.assertEqual(hlib.VERDICT_INVALID, result["verdict"])
        self.assertEqual("boot-crash", result["subkind"])
        # The crashed attempt still stitched its two boots.
        with open(os.path.join(self.instance, "KSP.log"), "r", encoding="utf-8") as fh:
            self.assertIn(hlib.RELAUNCH_STITCH_MARKER % 2, fh.read())

    def test_staging_clears_a_return_point_and_boot_logs_another_lane_left(self):
        # A lane killed mid-rewatch left its marker (from another process) and a set-aside
        # boot log. Staging the next lane removes both, so this lane's boot recovers
        # nothing (the fake recovers any foreign marker at boot: the forbidden line).
        mdir = os.path.join(self.rewatch_root, "fresh-career")
        os.makedirs(os.path.join(mdir, "copy"), exist_ok=True)
        with open(os.path.join(mdir, "rewatch-marker.cfg"), "w") as fh:
            fh.write("phase = Ready\nsession = another\n")
        with open(os.path.join(self.instance, "KSP.boot1.log"), "w") as fh:
            fh.write("another lane's boot\n")
        spec = self._spec([self.LOAD, {"cmd": "FlushAndQuit", "expect": "OK"}],
                          forbidden=["Recovered unfinished rewatch"])
        result = self._run(spec, FakeRuntime("pass"))
        self.assertEqual(hlib.VERDICT_PASS, result["verdict"], result.get("subkind"))
        self.assertEqual([], os.listdir(self.rewatch_root))
        self.assertFalse(os.path.exists(os.path.join(self.instance, "KSP.boot1.log")))
        self.assertIn("rewatch return points cleared: 1 entry", self._harness_log())
        self.assertIn("removed 1 set-aside boot log(s)", self._harness_log())
        self.assertNotIn("boots", result["kspExit"])

    def test_set_aside_and_stitch_on_disk(self):
        with open(os.path.join(self.instance, "KSP.log"), "w", newline="") as fh:
            fh.write("boot one\r\n")
        with open(os.path.join(self.instance, "Player.log"), "w", newline="") as fh:
            fh.write("unity one\n")
        moved = run.set_aside_boot_logs(self.instance, 1, self.logger)
        self.assertEqual(["KSP.boot1.log", "Player.boot1.log"], moved)
        with open(os.path.join(self.instance, "KSP.log"), "w", newline="") as fh:
            fh.write("boot two\r\n")
        # Player.log of boot 2 never written: the stitch still keeps boot 1's.
        run.stitch_boot_logs(self.instance, 2, self.logger)
        with open(os.path.join(self.instance, "KSP.log"), "r", newline="") as fh:
            self.assertEqual("boot one\r\n" + hlib.RELAUNCH_STITCH_MARKER % 2
                             + "\nboot two\r\n", fh.read())
        with open(os.path.join(self.instance, "Player.log"), "r", newline="") as fh:
            self.assertEqual("unity one\n" + hlib.RELAUNCH_STITCH_MARKER % 2 + "\n",
                             fh.read())
        self.assertEqual([], [n for n in os.listdir(self.instance)
                              if hlib.is_relaunch_set_aside_name(n)])
