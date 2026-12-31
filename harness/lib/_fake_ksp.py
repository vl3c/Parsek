"""Fake-KSP stub process for the M-A5 run.py shell smoke test.

An agent cannot pilot a real KSP (MEMORY: in-game-sweep-needs-operator), so the
run.py I/O shell is exercised by this stub: a real child process that reads the
M-A2 command file, writes scripted response + journal lines, and drops a
BATCH_COMPLETE-bearing KSP.log + a results file -- exactly the artifacts a real
game leaves -- so the harness's tail / dedupe / budget-kill / verify plumbing is
driven end to end with NO Unity. It is launched by the smoke test's FakeRuntime
in place of KSP_x64.exe.

Modes:
  pass       respond OK to every command; on RunTests emit BATCH_COMPLETE
             (failed=0) + a clean results file; exit 0 on FlushAndQuit.
  hang       respond to the boot steps, then WEDGE on RunTests (never respond),
             so the harness run-budget watchdog must kill the process tree.
  bootcrash  exit(1) immediately with no response line (boot-phase self-exit).
  boothang   write two boot lines and then WEDGE before MAINMENU (the H69 shape:
             KSP.log stops at an assembly load and never grows again), never
             reading a command, so the harness boot-stall watchdog must fire.
  slowboot   grow KSP.log one line every SLOWBOOT_LINE_GAP_SECONDS for
             SLOWBOOT_LINES lines, write the MAINMENU scene-change line and the
             seam's receipt line for the first command (as the real seam does a
             fraction of a second after MAINMENU), then go SILENT for
             SLOWBOOT_POST_MENU_SILENCE_SECONDS before answering like `pass`: a
             slow-but-growing boot the watchdog must not trip on, and a silence
             after the seam's receipt it must never fire on.
  menuhang   boot normally to the MAINMENU line and then WEDGE (the VB-1 shape:
             KSP.log ends just after MAINMENU, the seam never logs a receipt),
             never reading a command, so the watchdog's main-menu phase must fire.
  autopilot  respond OK to every command (M-B1 handoff: LoadGame -> SetSetting ->
             [mission phase, no channel traffic] -> CommitTree -> FlushAndQuit);
             simulate Parsek AUTO-RECORD by emitting "Recording started" on
             LoadGame + "Recording stopped" on CommitTree and dropping ONE .prec
             recording into the staged save, so the flown scenario's
             recordings.count.min>=1 + REC log rules are satisfied exactly as a
             real auto-recorded flight would satisfy them.
  autopilot-loadfail
             like autopilot, but the boot LoadGame returns verdict=ERROR (a boot
             that never settled to FLIGHT). No recording is started/dropped. run.py
             must SKIP the mission spawn (design handoff step 1: only hand off after
             a LoadGame OK) so a dead boot never burns the mission budget.
  autopilot-kerballost
             like autopilot (the mission flies and returns MISSION-OK), but the
             post-mission EvaChuteDeploy answers verdict=ERROR msg=eva-chute-kerbal-lost
             and logs the matching [Parsek][ERROR] line. This is EVA-4-atmo-chute
             flight 3 (2026-07-25) verbatim: a MISSION-OK run whose subject died in the
             seam tail. The harness must red it on the OUTCOME channel, not only on a
             spec-authored expectation regex.
  autopilot-evarefused
             like autopilot, but the post-mission EvaExit answers
             verdict=REJECTED msg=kerbal-not-aboard - a SPEC fault (a typo'd kerbal
             name), not a flight outcome. The harness must classify it exactly as the
             same refusal pre-mission would be: a retryable driver-stage INVALID, never
             PARSEK-FAIL against the mod.
  multipass  like pass, but a multi-category RunTests (category "A,B" / "all") emits
             a per-category BATCH_COMPLETE line for each token PLUS the final
             category=multi:<count> aggregate (all failed=0), the M-A3 multi-category
             autorun shape.
  multinoagg like multipass, but OMITS the category=multi:<count> aggregate line (the
             per-category lines are present, the summary is not) -- the defined-fault
             shape the harness must red batch-incomplete instead of reading green off a
             per-category line.
  multimismatch
             like multipass, but the category=multi:<count> aggregate declares ONE MORE
             category than per-category lines present (a category batch cut off before
             its BATCH_COMPLETE) -- the SF2 count-mismatch defined fault the harness must
             red batch-incomplete instead of reading green off the mis-counted aggregate.
  repeatfail like pass, but every RunTests AFTER the first emits failed=1 and writes a
             results file with one FAIL row: L13's second-batch failure, which the
             batch row used to miss by reading only the first same-category line.
  repeatcut  like pass, but every RunTests after the first answers OK and emits NO
             BATCH_COMPLETE (a later batch cut off before its summary): the harness
             must red batch-incomplete, never pass off the earlier line.
  scene-route-wrong
             R12 negative control. Like `pass`, but the boot LoadGame IGNORES its
             scene= argument: it still answers verdict=OK (with scene=SPACECENTER in the
             payload, so the divergence is on the wire) and the batch then runs at
             SPACECENTER with every test scene-skipped -- `total=5 passed=0 failed=0
             skipped=5 ... scene=SPACECENTER`. This is the B10 shape verbatim: a batch
             that executed ZERO tests while every cheap contract (`failed=0`, a nonzero
             BATCH_COMPLETE, exit 0, a clean analyzer) reads green. The ONLY thing that
             can red it is the anti-vacuity WHOLE-tally pin naming the scene, so a spec
             carrying one must go PARSEK-FAIL here and PASS under `pass` -- same spec,
             only the fake lies. See test_run_smoke.SceneRoutedBootSmokeTests.
  rewatch-abandon-hang
             like pass, but `Rewatch op=abandon` answers OK and then does NOT quit (a
             quit that never comes): the harness's relaunch exit wait must kill the tree
             (KILLED, scope relaunch-exit).

Every mode answers the Rewatch verb (docs/dev/design-mission-rewatch.md): op=start writes
a return-point marker under GameData/Parsek/PluginData/Rewatch/<save>/ and answers
`state=Watching ...`; op=status answers the state; op=stop removes the marker and answers
`state=Idle ...`; op=abandon answers OK and quits with the marker left behind. At boot, a
marker left by an EARLIER boot is recovered (the real recovery addon's two lines, marker
removed), which is what makes the two-boot lane shape and the staging clear observable
without a game. Like the real seam, a boot replays the channel journal first, so a
relaunch never re-answers an id an earlier boot already answered.

The honest modes HONOUR `scene=`: absent -> FLIGHT (the pre-R12 focusable route),
`scene=spacecenter` -> SPACECENTER, `scene=trackstation` -> TRACKSTATION. The landing
scene is reported on the LoadGame response AND on the BATCH_COMPLETE line, which is
where a spec's tally pin reads it from.

ASCII only; stdlib only.
"""

from __future__ import annotations

import argparse
import os
import shutil
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import soakcheck  # noqa: E402  (the memprobe line shape and metric keys)

COMMANDS = "parsek-test-commands.txt"
RESPONSES = "parsek-test-responses.txt"
JOURNAL = "parsek-test-commands.journal"
RESULTS = "parsek-test-results.txt"
KSP_LOG = "KSP.log"
# PartParitySweep: `op=reset` clears <root>/parsek-partparity/<label>/; `op=run` copies
# the directory this env var names into it (the smoke legs build a synthetic sweep
# there), standing in for the capture engine. Unset: `op=run` leaves the label empty.
PARTPARITY_ROOT = "parsek-partparity"
PARTPARITY_SOURCE_ENV = "FAKE_KSP_PARTPARITY_SRC"
# Bytes added to the fake MemoryProbe's gcBytes per probe (a smoke leg's leak).
MEMPROBE_GROWTH_ENV = "PARSEK_FAKE_MEMPROBE_GROWTH"

# R12. The seam's `scene=` argument is fail-closed and lowercase-only; these are the
# GameScenes tokens each accepted spelling lands on, and absent = the pre-R12 focusable
# route. The fake reports the landing scene on both surfaces a real run carries it on
# (the LoadGame response payload and the BATCH_COMPLETE line) so a scene-route spec has
# something real to pin.
SCENE_ARG_LANDING = {"spacecenter": "SPACECENTER", "trackstation": "TRACKSTATION"}
DEFAULT_LANDING_SCENE = "FLIGHT"

# The real KSP boot-ready line (hlib.BOOT_READY_MARKER) as KSP writes it.
MAINMENU_LINE = ("[LOG 09:37:41.565] [HighLogic]: =========================== "
                 "Scene Change : From LOADING to MAINMENU =====================\n")
SLOWBOOT_LINES = 8
SLOWBOOT_LINE_GAP_SECONDS = 0.3
SLOWBOOT_POST_MENU_SILENCE_SECONDS = 5.0
# The seam's per-command receipt line (hlib.SEAM_RECEIPT_MARKER) as ParsekLog writes it.
SHARED_LINE = "[LOG 09:37:43.000] [Parsek][%s][TestCommands] %s\n"
RECEIPT_LINE = "[LOG 09:37:42.210] [Parsek][INFO][TestCommands] recv id=%s cmd=%s args=%d\n"
# Mission Rewatch return points (hlib.REWATCH_RETURN_POINT_SEGMENTS) and the marker file
# (RewatchReturnPoint.MarkerFileName).
REWATCH_SEGMENTS = ("GameData", "Parsek", "PluginData", "Rewatch")
REWATCH_MARKER = "rewatch-marker.cfg"
REWATCH_LINE = "[LOG 09:40:00.000] [Parsek][INFO][Rewatch] %s\n"


def _save_leaf(root):
    saves = os.path.join(root, "saves")
    if not os.path.isdir(saves):
        return "unknown"
    subdirs = [d for d in sorted(os.listdir(saves)) if os.path.isdir(os.path.join(saves, d))]
    return subdirs[0] if subdirs else "unknown"


def _rewatch_marker_dir(root):
    return os.path.join(root, *(REWATCH_SEGMENTS + (_save_leaf(root),)))


def _recover_rewatch(root, log_path, session):
    """The recovery addon's MAINMENU pass: a marker another process left is restored
    (nothing to copy in the fake) and removed, with the real addon's two lines."""
    base = os.path.join(root, *REWATCH_SEGMENTS)
    if not os.path.isdir(base):
        return
    for folder in sorted(os.listdir(base)):
        mdir = os.path.join(base, folder)
        marker = os.path.join(mdir, REWATCH_MARKER)
        if not os.path.isfile(marker):
            continue
        with open(marker, "r", encoding="utf-8") as fh:
            text = fh.read()
        if "session = %s" % session in text:
            continue
        _append(log_path, REWATCH_LINE % ("Recovered unfinished rewatch folder=%s restored=1 "
                                          "deleted=0 unchanged=3 verified=True statOnly=0 "
                                          "hashed=4 hashedBytes=4096 ms=5" % folder))
        _append(log_path, REWATCH_LINE % ("Recovery message shown folder=%s posted=True frames=1"
                                          % folder))
        shutil.rmtree(mdir, ignore_errors=True)


def _journal_ids(path):
    """The ids the channel journal already names (the real seam replays it at boot)."""
    ids = set()
    for line in _read_commands(path):
        cid = _parse(line).get("id")
        if cid:
            ids.add(cid)
    return ids


def _read_commands(path):
    if not os.path.isfile(path):
        return []
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            return [l.rstrip("\n") for l in fh if l.strip()]
    except OSError:
        return []


def _parse(line):
    fields = {}
    for tok in line.split():
        if "=" in tok:
            k, _, v = tok.partition("=")
            fields.setdefault(k, v)
    return fields


def _append(path, text):
    with open(path, "a", encoding="utf-8") as fh:
        fh.write(text)
        fh.flush()


def _append_first_receipt(root, log_path, wait_seconds=5.0):
    """Log the seam's receipt for the first command line, waiting briefly for the
    harness to write it (it does right after launch)."""
    deadline = time.time() + wait_seconds
    while time.time() < deadline:
        lines = _read_commands(os.path.join(root, COMMANDS))
        if lines:
            fields = _parse(lines[0])
            argc = sum(1 for k in fields if k not in ("id", "cmd"))
            _append(log_path, RECEIPT_LINE % (fields.get("id", "?"), fields.get("cmd", "?"), argc))
            return
        time.sleep(0.05)


# Shared boot (run.py --shared-boot). With SHARED_ENV set the fake logs a receipt per
# command, answers FlushAndQuit stay=flush|menu as the seam does, and acts on MissionMark
# labels, so each spec scripts its own fault:
#   fake-once       WARN once per process (a latch no save load resets)
#   fake-leak       WARN, only when another lane flew in this process before
#   fake-crash      exit(1), only when another lane flew before
#   fake-refuse     answer ERROR, only when another lane flew before
#   fake-tail       a line written only by the unload (menu return or quit)
#   fake-menuerror  stay=menu answers ERROR
#   fake-menucrash  exit(1) on stay=menu
#   fake-idledeath  exit(0) once idle at the menu
SHARED_ENV = "PARSEK_FAKE_SHARED"


def main(argv=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", required=True, help="instance KSP root (channel files live here)")
    parser.add_argument("--mode", default="pass",
                        choices=["pass", "hang", "bootcrash", "boothang", "slowboot",
                                 "menuhang",
                                 "autopilot", "autopilot-loadfail",
                                 "autopilot-kerballost", "autopilot-evarefused",
                                 "multipass", "multinoagg", "multimismatch",
                                 "repeatfail", "repeatcut",
                                 "scene-route-wrong", "rewatch-abandon-hang"])
    parser.add_argument("--max-seconds", type=float, default=120.0)
    args = parser.parse_args(argv)

    root = args.root
    log_path = os.path.join(root, KSP_LOG)
    if args.mode == "boothang":
        _append(log_path, "[LOG] ******* Log Initiated for Kerbal Space Program (fake boothang) *******\n")
        _append(log_path, "[LOG] Load(Assembly): MechJeb2/Plugins/MechJebLib\n")
        deadline = time.time() + args.max_seconds
        while time.time() < deadline:
            time.sleep(0.05)
        return 0
    if args.mode == "menuhang":
        _append(log_path, "[LOG] ******* Log Initiated for Kerbal Space Program (fake menuhang) *******\n")
        _append(log_path, "[LOG] Load(Assembly): FakeMod/Plugins/FakeMod\n")
        _append(log_path, MAINMENU_LINE)
        deadline = time.time() + args.max_seconds
        while time.time() < deadline:
            time.sleep(0.05)
        return 0
    if args.mode == "slowboot":
        _append(log_path, "[LOG] ******* Log Initiated for Kerbal Space Program (fake slowboot) *******\n")
        for i in range(SLOWBOOT_LINES):
            time.sleep(SLOWBOOT_LINE_GAP_SECONDS)
            _append(log_path, "[LOG] Load(Assembly): FakeMod%d/Plugins/FakeMod%d\n" % (i, i))
        _append(log_path, MAINMENU_LINE)
        _append_first_receipt(root, log_path)
        time.sleep(SLOWBOOT_POST_MENU_SILENCE_SECONDS)
    _append(log_path, "[LOG] [Parsek][INFO][Init] SessionStart runUtc=9000\n")
    _append(log_path, "[LOG] [Parsek][INFO][TestCommands] armed session=fake pid=%d\n" % os.getpid())

    if args.mode == "bootcrash":
        _append(log_path, "[LOG] Fatal boot error (fake bootcrash)\n")
        return 1

    responses_path = os.path.join(root, RESPONSES)
    journal_path = os.path.join(root, JOURNAL)
    session = "fake%d" % os.getpid()
    _recover_rewatch(root, log_path, session)
    processed = _journal_ids(journal_path)
    seq = 0
    deadline = time.time() + args.max_seconds
    # The scene the (fake) game is sitting in. Set by LoadGame, read by RunTests when it
    # stamps its BATCH_COMPLETE line -- the same coupling a real run has, and the whole
    # reason a wrong-scene boot is observable at all.
    landing_scene = DEFAULT_LANDING_SCENE
    run_tests_seen = 0
    memprobe_count = 0
    shared = bool(os.environ.get(SHARED_ENV))
    process_lane = 1
    labels = set()
    once_logged = False
    restart_below = None  # stay=menu: read nothing until the command file is shorter

    while time.time() < deadline:
        if restart_below is not None:
            if "fake-idledeath" in labels:
                return 0
            try:
                size = os.path.getsize(os.path.join(root, COMMANDS))
            except OSError:
                size = restart_below
            if size >= restart_below:
                time.sleep(0.02)
                continue
            restart_below = None
            processed = set()
            labels = set()
            process_lane += 1
        for line in _read_commands(os.path.join(root, COMMANDS)):
            fields = _parse(line)
            cid = fields.get("id")
            cmd = fields.get("cmd")
            if not cid or cid in processed:
                continue
            if cmd == "RunTests" and args.mode == "hang":
                # Wedge: never respond, so the harness budget watchdog kills us.
                _append(log_path, "[LOG] [Parsek][INFO][TestRunner] RunTests wedged (fake hang)\n")
                processed.add(cid)  # do not re-log; just spin below
                continue
            processed.add(cid)
            seq += 1
            if shared:
                _append(log_path, RECEIPT_LINE % (cid, cmd, len(fields) - 2))
                label = fields.get("label") if cmd == "MissionMark" else None
                if label:
                    labels.add(label)
                    _append(log_path, SHARED_LINE % ("INFO", "MISSIONMARK label=%s" % label))
                if label == "fake-once" and not once_logged:
                    once_logged = True
                    _append(log_path, SHARED_LINE % ("WARN", "fake once per process"))
                if process_lane > 1 and label == "fake-leak":
                    _append(log_path, SHARED_LINE % ("WARN", "fake leak from an earlier lane"))
                if process_lane > 1 and label == "fake-crash":
                    return 1
                if process_lane > 1 and label == "fake-refuse":
                    _append(responses_path, "id=%s cmd=%s verdict=ERROR seq=%d msg=fake-refuse\n"
                            % (cid, cmd, seq))
                    continue
                if cmd == "FlushAndQuit":
                    if fields.get("stay") != "menu":
                        _append(log_path, SHARED_LINE % (
                            "INFO", "flushandquit: saved=true game-loaded=true; %s"
                            % ("staying (shared boot)" if fields.get("stay") else "quitting")))
                    if fields.get("stay") == "flush":
                        _append(responses_path, "id=%s cmd=%s verdict=OK seq=%d saved=true\n"
                                % (cid, cmd, seq))
                        continue
                    if "fake-tail" in labels:
                        _append(log_path, SHARED_LINE % ("INFO", "fake unload line"))
                    if fields.get("stay") == "menu":
                        if "fake-menucrash" in labels:
                            return 1
                        failed = "fake-menuerror" in labels
                        if not failed:
                            _append(log_path, SHARED_LINE % (
                                "INFO", "flushandquit stay=menu: main menu settled elapsed=1.0s, "
                                        "waiting for the next lane's command channel"))
                            restart_below = os.path.getsize(os.path.join(root, COMMANDS))
                        _append(responses_path, "id=%s cmd=%s verdict=%s seq=%d %s\n" % (
                            cid, cmd, "ERROR" if failed else "OK", seq,
                            "msg=flushandquit-menu-timeout" if failed else "scene=MAINMENU"))
                        _append(journal_path, "id=%s phase=DONE seq=%d verdict=OK t=1\n"
                                % (cid, seq))
                        break
            _append(journal_path, "id=%s cmd=%s phase=EXECUTED\n" % (cid, cmd))
            # A boot that never settles to FLIGHT: LoadGame reports ERROR and no
            # recording is started (design handoff step 1 test seam).
            load_failed = (args.mode == "autopilot-loadfail" and cmd == "LoadGame")
            # EVA-4 flight 3: the kerbal's canopy is cut mid-descent and the kerbal
            # dies, so the verb's own bounded wait gives up on its named terminal.
            kerbal_lost = (args.mode == "autopilot-kerballost" and cmd == "EvaChuteDeploy")
            eva_refused = (args.mode == "autopilot-evarefused" and cmd == "EvaExit")
            # R12 scene routing. An honest boot lands where scene= asked; the
            # scene-route-wrong mode answers OK and lands at SPACECENTER regardless,
            # which is the B10 fail-open shape a spec's whole-tally pin must catch.
            if cmd == "LoadGame":
                requested = fields.get("scene")
                if args.mode == "scene-route-wrong":
                    landing_scene = "SPACECENTER"
                else:
                    landing_scene = SCENE_ARG_LANDING.get(requested, DEFAULT_LANDING_SCENE)
            if args.mode in ("autopilot", "autopilot-loadfail", "autopilot-kerballost",
                             "autopilot-evarefused") and not load_failed:
                # Simulate Parsek auto-record around the flown mission: start on
                # the launch (LoadGame) transition, drop a recording + stop it at
                # commit time, so the flown scenario has a recording by commit.
                if cmd == "LoadGame":
                    _append(log_path, "[LOG] [Parsek][INFO][Recorder] Recording started\n")
                    _drop_recording(root)
                elif cmd == "CommitTree":
                    _append(log_path, "[LOG] [Parsek][INFO][Recorder] Recording stopped\n")
            if cmd == "RunTests":
                category = fields.get("category", "RecordingInvariants")
                run_tests_seen += 1
                repeat = run_tests_seen > 1
                if args.mode == "repeatcut" and repeat:
                    pass  # the later batch never prints its summary
                elif args.mode == "repeatfail" and repeat:
                    _append(log_path,
                            "[LOG] [Parsek][INFO][TestRunner] BATCH_COMPLETE v1 total=5 "
                            "passed=4 failed=1 skipped=0 category=%s scene=%s\n"
                            % (category, landing_scene))
                    _write_results(os.path.join(root, RESULTS), category, failed=True)
                    category = None
                elif args.mode in ("multipass", "multinoagg", "multimismatch"):
                    _emit_multi_batch(log_path, category,
                                      emit_aggregate=(args.mode != "multinoagg"),
                                      count_delta=(1 if args.mode == "multimismatch" else 0))
                elif args.mode == "scene-route-wrong":
                    # Booted to the wrong scene, so BOTH runner filters skip every
                    # member: total is unchanged (it counts declarations) while passed
                    # collapses to 0. failed=0 is still true, which is exactly why
                    # `failed=0\b` alone cannot gate this.
                    _append(log_path,
                            "[LOG] [Parsek][INFO][TestRunner] BATCH_COMPLETE v1 total=5 "
                            "passed=0 failed=0 skipped=5 category=%s scene=%s\n"
                            % (category, landing_scene))
                else:
                    _append(log_path,
                            "[LOG] [Parsek][INFO][TestRunner] BATCH_COMPLETE v1 total=5 "
                            "passed=5 failed=0 skipped=0 category=%s scene=%s\n"
                            % (category, landing_scene))
                if category is not None:
                    _write_results(os.path.join(root, RESULTS), category)
            if cmd == "FarWatch" and " via=" in line:
                # A press of a table's Watch button, for the ship that is watched already.
                _append(responses_path,
                        "id=%s cmd=%s verdict=REJECTED seq=%d msg=button-entry-refused:already-watching\n"
                        % (cid, cmd, seq))
                continue
            if eva_refused:
                _append(responses_path,
                        "id=%s cmd=%s verdict=REJECTED seq=%d msg=kerbal-not-aboard\n"
                        % (cid, cmd, seq))
                continue
            if kerbal_lost:
                _append(log_path,
                        "[LOG] [Parsek][ERROR][TestCommands] evachutedeploy "
                        "eva-chute-kerbal-lost kerbal=Jebediah Kerman canopy=true "
                        "chuteState=Stowed situation=FLYING alive=false elapsed=20.5s\n")
                _append(responses_path,
                        "id=%s cmd=%s verdict=ERROR seq=%d msg=eva-chute-kerbal-lost\n"
                        % (cid, cmd, seq))
                continue
            verdict = "ERROR" if load_failed else "OK"
            # Both scene-routing verbs report their LANDING scene in the payload, as the
            # real seam does. Nothing in run.py reads it today (no payload field is ever
            # captured -- roadmap Cause C's "no runtime-to-spec data path"), so it is on
            # the wire for a human reading a collected channel file, and for whatever
            # closes that gap later. The gate is the BATCH_COMPLETE tally, not this key.
            # R10. ListHandles is the ONE verb whose payload the harness READS (the
            # capture store), so the stub answers it with a real, fail-closed
            # enumeration rather than a bare OK: a kind-less call is REJECTED
            # kind-arg-missing and an unknown family is REJECTED kind-arg-invalid,
            # exactly as the seam does, so a smoke leg can drive both.
            if cmd == "ListHandles":
                kind = fields.get("kind")
                if not kind:
                    _append(responses_path,
                            "id=%s cmd=%s verdict=REJECTED seq=%d msg=kind-arg-missing\n"
                            % (cid, cmd, seq))
                    continue
                handles = _list_handles_payload(kind)
                if handles is None:
                    _append(responses_path,
                            "id=%s cmd=%s verdict=REJECTED seq=%d "
                            "msg=kind-arg-invalid kind=%s\n" % (cid, cmd, seq, kind))
                    continue
                # kind=chains: the optional expectDigest= comparison, answered as the
                # seam answers it (the digest is fixed here, one chain, so a smoke leg
                # can drive both the match and the mismatch by what it substitutes).
                tail = ""
                if kind == "chains":
                    tail = " evaluated=true digest=%s" % _FAKE_CHAINS_DIGEST
                    expect = fields.get("expectDigest")
                    if expect is not None:
                        match = "true" if expect == _FAKE_CHAINS_DIGEST else "false"
                        handles = handles.replace(
                            "digest=%s" % _FAKE_CHAINS_DIGEST,
                            "digest=%s expected=%s match=%s"
                            % (_FAKE_CHAINS_DIGEST, expect, match), 1)
                        tail += " expected=%s match=%s" % (expect, match)
                _append(log_path,
                        "[LOG] [Parsek][INFO][TestCommands] listhandles kind=%s "
                        "count=1 truncated=false%s\n" % (kind, tail))
                _append(responses_path, "id=%s cmd=%s verdict=OK seq=%d %s\n"
                        % (cid, cmd, seq, handles))
                continue
            # WarpToUT. Answered explicitly rather than by the bare-OK default for
            # two reasons a smoke leg needs: the verb is FAIL-CLOSED on a MISSING or
            # unparseable `ut` (which a smoke leg must be able to drive without a
            # game), and its OK carries a `warptout complete` log line a spec's
            # logContract can pin.
            #
            # WHAT THE STUB DELIBERATELY DOES NOT MODEL, so nobody writes a spec
            # against a refusal it cannot reproduce: it has no clock, so it cannot
            # answer `backward-warp`; it does not range-check, so a non-finite or
            # absurd target returns OK where the real seam answers
            # `target-out-of-range`; and it ignores `maxRate` entirely, so
            # `max-rate-invalid` is unreachable here. It also does NOT model the
            # rails ladder - there is no world to simulate - so it lands the clock at
            # the requested target and reports maxRate=1, which is the shape a
            # fully-clamped real warp reports too.
            # MemoryProbe. Answered explicitly because its subject is the `memprobe` log
            # line the soak row reads: every metric soakcheck knows, flat, except gcBytes,
            # which grows by $PARSEK_FAKE_MEMPROBE_GROWTH bytes per probe (default 0), so
            # a smoke leg can drive both a clean soak and a leak. No GC, no Unity.
            if cmd == "MemoryProbe":
                label = fields.get("label")
                if label is None:
                    _append(responses_path,
                            "id=%s cmd=%s verdict=REJECTED seq=%d msg=label-arg-missing\n"
                            % (cid, cmd, seq))
                    continue
                try:
                    growth = int(os.environ.get(MEMPROBE_GROWTH_ENV, "0") or "0")
                except ValueError:
                    growth = 0
                metrics = {k: 1000 for k in soakcheck.METRIC_KEYS}
                metrics["gcBytes"] = 400000000 + growth * memprobe_count
                memprobe_count += 1
                _append(log_path,
                        "[LOG] [Parsek][INFO][TestCommands] %s label=%s collect=%s %s "
                        "elapsed=0.1s\n"
                        % (soakcheck.LINE_PREFIX, label, fields.get("collect", "true"),
                           " ".join("%s=%d" % (k, metrics[k]) for k in soakcheck.METRIC_KEYS)))
                _append(responses_path, "id=%s cmd=%s verdict=OK seq=%d label=%s gcBytes=%d\n"
                        % (cid, cmd, seq, label, metrics["gcBytes"]))
                continue
            # FrameProbe. Answered explicitly because its subject is the `frameprobe` log
            # line a spec requires by label and frame count (GUI-9) and the run index's
            # `frame` fact reads: fixed readings, the requested `frames` (default 600),
            # the placement and orbit arc sections n/a. It does not model the frames
            # range refusal or the timeout; no frames are drawn here.
            if cmd == "FrameProbe":
                label = fields.get("label")
                if label is None:
                    _append(responses_path,
                            "id=%s cmd=%s verdict=REJECTED seq=%d msg=label-arg-missing\n"
                            % (cid, cmd, seq))
                    continue
                frames = fields.get("frames", "600")
                body = ("label=%s frames=%s scene=FLIGHT mapView=True frameMsAvg=16.000 "
                        "frameMsP50=16.000 frameMsP95=20.000 frameMsMax=25.000 "
                        "ghostMapVesselsMax=0 ghostStatesMax=0 presenceMsAvg=0.100 "
                        "presenceMsMax=0.200 directorMsAvg=0.300 directorMsMax=0.400 "
                        "placementMsAvg=n/a placementMsMax=n/a gcGen0=0 "
                        "iconDriveMsAvg=0.050 iconDriveMsMax=0.100 iconDriveCallsAvg=2.0 "
                        "orbitLineMsAvg=0.050 orbitLineMsMax=0.100 orbitLineCallsAvg=1.0 "
                        "orbitArcMsAvg=n/a orbitArcMsMax=n/a orbitArcCallsAvg=n/a "
                        "vesselPatchesMsAvg=0.010 vesselPatchesMsMax=0.020 "
                        "vesselPatchesCallsAvg=4.0 probedMsAvg=0.510" % (label, frames))
                _append(log_path, "[LOG] [Parsek][INFO][TestCommands] frameprobe %s\n" % body)
                _append(responses_path, "id=%s cmd=%s verdict=OK seq=%d %s\n"
                        % (cid, cmd, seq, body))
                continue
            if cmd == "Rewatch":
                if _answer_rewatch(root, log_path, responses_path, cid, cmd, seq, fields,
                                   args.mode, session):
                    return 0
                continue
            if cmd == "WarpToUT":
                raw_ut = fields.get("ut")
                try:
                    warp_ut = float(raw_ut)
                except (TypeError, ValueError):
                    _append(responses_path,
                            "id=%s cmd=%s verdict=REJECTED seq=%d "
                            "msg=missing-warp-target\n" % (cid, cmd, seq))
                    continue
                _append(log_path,
                        "[LOG] [Parsek][INFO][TestCommands] warptout complete "
                        "reachedUT=%s ut=%s rate=1 maxRate=1 elapsed=0.1s\n"
                        % (raw_ut, raw_ut))
                _append(responses_path,
                        "id=%s cmd=%s verdict=OK seq=%d ut=%s target=%s "
                        "delta=%s maxRate=1\n"
                        % (cid, cmd, seq, raw_ut, raw_ut, warp_ut))
                continue
            if cmd == "PartParitySweep":
                label = fields.get("label", "")
                label_dir = os.path.join(root, PARTPARITY_ROOT, label)
                op = fields.get("op", "run")
                if op == "reset":
                    shutil.rmtree(label_dir, ignore_errors=True)
                    os.makedirs(label_dir, exist_ok=True)
                else:
                    src = os.environ.get(PARTPARITY_SOURCE_ENV)
                    os.makedirs(label_dir, exist_ok=True)
                    if src and os.path.isdir(src):
                        shutil.copytree(src, label_dir, dirs_exist_ok=True)
                _append(log_path,
                        "[LOG] [Parsek][INFO][PartParity] PartParity step label=%s op=%s ok=true "
                        "label=%s done=true next=0 cases=0 complete=0 crashed=0 setupFaults=0 "
                        "controls=%s wall=0.1\n"
                        % (label, op, label, "pending" if op == "reset" else "ok"))
                _append(responses_path,
                        "id=%s cmd=%s verdict=OK seq=%d label=%s done=true\n"
                        % (cid, cmd, seq, label))
                continue
            payload = ""
            if verdict == "OK" and cmd == "LoadGame":
                payload = " scene=%s" % landing_scene
            elif verdict == "OK" and cmd == "ExitToSpaceCenter":
                landing_scene = "SPACECENTER"
                payload = " scene=SPACECENTER"
            elif verdict == "OK" and cmd == "GoToTrackingStation":
                landing_scene = "TRACKSTATION"
                payload = " scene=TRACKSTATION introDismissed=false"
            elif verdict == "OK" and cmd == "LeaveTrackingStation":
                landing_scene = "SPACECENTER"
                payload = " scene=SPACECENTER introDismissed=false"
            elif verdict == "OK" and cmd == "ExitToMainMenu":
                landing_scene = "MAINMENU"
                payload = " scene=MAINMENU persisted=true"
            elif verdict == "OK" and cmd == "InvokeRewind":
                # ECHO the args back. This is what makes the R10 round trip PROVABLE
                # end to end without a real game: the response carries the very id the
                # harness substituted, so a smoke leg can compare it against the
                # ListHandles payload the id was captured from.
                payload = (" rp=%s slot=%s rewound=true"
                           % (fields.get("rp", ""), fields.get("slot", "")))
            _append(responses_path, "id=%s cmd=%s verdict=%s seq=%d%s\n"
                    % (cid, cmd, verdict, seq, payload))
            if cmd == "FlushAndQuit":
                _append(log_path, "[LOG] [Parsek][INFO][TestCommands] flushandquit: quitting (fake)\n")
                return 0
        time.sleep(0.05)

    return 0


def _answer_rewatch(root, log_path, responses_path, cid, cmd, seq, fields, mode, session):
    """Answer one Rewatch step; True when the fake game must now quit (op=abandon)."""
    op = fields.get("op")
    mdir = _rewatch_marker_dir(root)
    folder = os.path.basename(mdir)
    marker = os.path.join(mdir, REWATCH_MARKER)

    def reply(verdict, payload):
        _append(responses_path, "id=%s cmd=%s verdict=%s seq=%d%s\n"
                % (cid, cmd, verdict, seq, payload))

    if op == "start":
        if os.path.isfile(marker):
            reply("ERROR", " msg=entry-refused:session-active")
            return False
        os.makedirs(os.path.join(mdir, "copy"), exist_ok=True)
        with open(marker, "w", encoding="utf-8") as fh:
            fh.write("phase = Ready\nsession = %s\n" % session)
        for line in ("Return point saved folder=%s files=3 bytes=1024 ms=5 " % folder,
                     "Entering drone=4242 body=Kerbin startUT=990",
                     "Adopted drone=4242 member=rec_fake0"):
            _append(log_path, REWATCH_LINE % line)
        reply("OK", " state=Watching tree=tree_fake0 root=rec_fake0 startUT=990")
        return False
    if op == "status":
        reply("OK", " state=%s" % ("Watching" if os.path.isfile(marker) else "Idle"))
        return False
    if op == "stop":
        if not os.path.isfile(marker):
            reply("REJECTED", " msg=rewatch-not-watching")
            return False
        _append(log_path, REWATCH_LINE % "Leave reason=Seam state=Watching")
        _append(log_path, REWATCH_LINE % ("Return restore folder=%s restored=1 deleted=0 "
                                          "unchanged=3 verified=True" % folder))
        shutil.rmtree(mdir, ignore_errors=True)
        _append(log_path, REWATCH_LINE % "Returned scene=SPACECENTER coldReason=rewatch-return")
        reply("OK", " state=Idle scene=SPACECENTER restored=1 deleted=0 verified=True")
        return False
    if op == "abandon":
        if not os.path.isfile(marker):
            reply("REJECTED", " msg=rewatch-not-watching")
            return False
        reply("OK", " state=Watching")
        if mode == "rewatch-abandon-hang":
            return False
        _append(log_path, REWATCH_LINE % ("Quit state=Watching: the seam's abandon keeps the "
                                          "return point for the next start's recovery"))
        return True
    reply("REJECTED", " msg=op-invalid")
    return False


def _list_handles_payload(kind):
    """The R10 ListHandles payload for one family, or None when the family is not
    one of the three (which the caller answers REJECTED kind-arg-invalid).

    ONE member per family, which is all a capture / substitution smoke needs: the
    harness half being exercised is the ${step.field} path, not the seam's own
    enumeration order. The key grammar mirrors design-autotest-command-seam.md's
    "#### ListHandles" verbatim, so a spec written against the stub is written
    against the real payload's key names."""
    if kind == "rewindpoints":
        return ("kind=rewindpoints count=1 truncated=false "
                "rp0=rp_fake0000000000000000000000000001 rp0ut=1234.5 "
                "rp0provisional=false rp0corrupted=false rp0slots=1 "
                "rp0slot0=rec_fake0 rp0slot0open=true")
    if kind == "committed":
        return ("kind=committed count=1 truncated=false rec0=rec_fake0 "
                "rec0tree=tree_fake0 rec0pid=100000 rec0name=Test%20Craft "
                "rec0spawned=false rec0state=CommittedProvisional")
    if kind == "active":
        return ("kind=active tree=tree_fake0 activeRec=rec_fake0 activePid=100000 "
                "bg=1 truncated=false bg0pid=100001 bg0rec=rec_fake1")
    if kind == "chains":
        return ("kind=chains count=1 truncated=false evaluated=true digest=%s "
                "chain0pid=100000 chain0links=1 chain0tip=rec_fake0 "
                "chain0spawnUT=1234.5 chain0terminated=false" % _FAKE_CHAINS_DIGEST)
    return None


# The fake chain set's digest (any eight lowercase hex digits; the stub does not hash).
_FAKE_CHAINS_DIGEST = "0badc0de"


def _drop_recording(root):
    """Simulate a Parsek auto-recorded flight by dropping one .prec into the staged
    save's Parsek/Recordings dir. The staging step created exactly one save dir
    under saves/, so the single subdir IS the run save (the fake KSP is not told
    the leaf name by run.py)."""
    saves = os.path.join(root, "saves")
    if not os.path.isdir(saves):
        return
    subdirs = [d for d in sorted(os.listdir(saves))
               if os.path.isdir(os.path.join(saves, d))]
    if not subdirs:
        return
    rec_dir = os.path.join(saves, subdirs[0], "Parsek", "Recordings")
    os.makedirs(rec_dir, exist_ok=True)
    prec = os.path.join(rec_dir, "mission-flight.prec")
    if not os.path.isfile(prec):
        with open(prec, "w", encoding="utf-8") as fh:
            fh.write("# fake auto-recorded mission flight\n")


def _emit_multi_batch(log_path, category, emit_aggregate, count_delta=0):
    """Emit the M-A3 multi-category autorun BATCH_COMPLETE shape: one per-category
    line per token, then (unless suppressed) the final category=multi:<count>
    aggregate carrying the union tally. All failed=0 (a clean multi-category run).
    ``count_delta`` skews the aggregate's declared <count> away from the per-category
    line count (SF2 count-mismatch fault seam); 0 = a consistent count."""
    if category == "all":
        cats = ["CatOne", "CatTwo"]
    else:
        cats = [c.strip() for c in category.split(",") if c.strip()]
    total = 0
    for c in cats:
        _append(log_path,
                "[LOG] [Parsek][INFO][TestRunner] BATCH_COMPLETE v1 total=3 "
                "passed=3 failed=0 skipped=0 category=%s scene=FLIGHT\n" % c)
        total += 3
    if emit_aggregate:
        _append(log_path,
                "[LOG] [Parsek][INFO][TestRunner] BATCH_COMPLETE v1 total=%d "
                "passed=%d failed=0 skipped=0 category=multi:%d scene=FLIGHT\n"
                % (total, total, len(cats) + count_delta))


def _write_results(path, category, failed=False):
    if failed:
        text = (
            "PARSEK TEST RESULTS\n"
            "===================\n"
            "ALL RESULTS (grouped by scene)\n"
            "  FLIGHT\n"
            "    FAILED  %s.SomeTest\n"
            "\n"
            "FAILURES (grouped by scene)\n"
            "  FLIGHT\n"
            "    FAIL  %s.SomeTest\n"
        ) % (category, category)
    else:
        text = (
            "PARSEK TEST RESULTS\n"
            "===================\n"
            "ALL RESULTS (grouped by scene)\n"
            "  FLIGHT\n"
            "    PASSED  %s.SomeTest\n"
            "\n"
            "FAILURES (grouped by scene)\n"
            "  (none)\n"
        ) % category
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text)


if __name__ == "__main__":
    sys.exit(main())
