# Design: Harness Core (Module M-A5)

Status: DRAFT (2026-07-12). Module M-A5 of the Automated Testing Plan
(`docs/dev/automated-testing-plan.md`, sections 3, 4, 9, 10, 11b row M-A5). This
is the Step 3 design doc the plan's section 11b mandates before any code; the
vision + gameplay scenarios are the plan itself plus the scenario catalog
(`docs/dev/automated-testing-scenario-catalog.md`). The scenario-spec format and
the coverage-ledger tool are "new data that persists", so this is the full
workflow, no shortcuts.

Consumed contracts (already merged, read as authorities, never re-specified
here): the command seam `docs/dev/design-autotest-command-seam.md` (M-A2), the
autorun hooks `docs/dev/design-autotest-autorun-hooks.md` (M-A3), the offline
analyzer + per-save baseline `docs/dev/design-autotest-offline-analyzer.md` /
`docs/dev/design-autotest-findings-baseline.md` (M-A1 + follow-on), and the
stack setup / provisioner `docs/dev/design-autotest-stack-setup.md` (M-A6). This
doc pins against their PUBLIC contract surfaces (channel-file grammar, env-var
contract, `RED=` gate token, manifest admission projection), never their
internals, so a later Gloops file relocation does not break it.

Module boundary / submodule readiness (harness ownership, the Parsek-repo
contract surface it consumes, and the split recipe) is enumerated once, for the
whole `harness/` tree including this M-A5 half, in
`docs/dev/design-autotest-stack-setup.md` under "Module boundary and submodule
readiness". `run.py` / `hlib.py` reach the Parsek repo ONLY through that
contract surface (`scripts/*.ps1`, `collect-logs.py`, the dotnet-test analyzer,
the seam/hooks env vars, the deployed Parsek DLL); everything they generate
(`harness/results`, `harness/coverage`) stays under `harness/`.

Plain ASCII, no em dashes, no emoji.

---

## Problem

Every automated-testing building block now exists in isolation: the command seam
can drive a running KSP unattended (M-A2), the autorun hooks can self-fire a test
batch and quit (M-A3), the offline analyzer can red a bad save (M-A1), and the
provisioner can build byte-reproducible automation instances with an admission
manifest (M-A6). Nothing yet TIES THEM TOGETHER into an unattended pipeline. A
human still has to: pick which scenario to run, confirm the instance is the right
one, stage the fixture save, launch KSP with the right env vars, feed the seam its
commands, notice when the run wedges and kill it, run the analyzer and the log
validator and the results parser over what came out, decide whether the outcome
means "Parsek is broken" or "the autopilot flaked" or "this is the known bug we
are tracking", and write down what got covered. That orchestration is the whole
value of the initiative (plan section 0: "replace most manual playtesting with an
unattended pipeline"), and it is exactly what module M-A5 is.

M-A5 is the external Python orchestrator (`harness/run.py` plus a pure decision
library) that runs SCENARIOS start to finish with no human in the loop: select,
admit the instance, stage the fixture, launch KSP with the scenario's env vars,
drive the seam, enforce a wall-clock budget (timeout -> kill -> a KILLED verdict,
never a hang), run the verifier chain over the produced save + logs, classify the
outcome into the plan's verdict taxonomy, snapshot diagnostics on failure, and
record a per-run result plus a coverage ledger so "exhaustive" is measured rather
than asserted.

v1 is deliberately SEAM-DRIVEN ONLY. Autopilot flight (kRPC + MechJeb, module
M-B1) is out of scope. A v1 scenario is a boot channel plus an ordered list of
seam commands plus optional injection-seeded fixtures. This is not a toy subset:
the daily-tier loop the plan asks for (inject, boot, batch, exit, analyze) is
entirely seam + injection + autorun, with zero flying, so M-A5's v1 already
delivers the plan's daily cadence.

## Terminology

- **Harness / orchestrator**: the external Python process this module builds
  (`harness/run.py`). One invocation runs one SELECTION of scenarios sequentially
  against one automation instance.
- **Scenario spec**: a declarative TOML file under `harness/scenarios/` describing
  one runnable scenario (id, tier, fixture, driver, dimensions covered,
  expectations, budget, retry, expected-fail key). The plan's section 4 item 2
  artifact.
- **Driver (v1 = seam driver)**: the ordered program that makes the scenario
  happen. v1 supports exactly one driver kind, `seam`: an ordered list of M-A2
  seam commands each with the seam verdict the run REQUIRES to proceed, optionally
  plus an M-A3 autorun-batch env configuration. The `autopilot` driver kind is
  RESERVED for M-B1 and rejected by v1 spec validation.
- **Automation instance**: a provisioned KSP directory (M-A6), one of the
  profiles in `hlib.INSTANCE_PROFILES` (`stock-minimal`, `modded-compat`,
  `stock-tree`, `modded-restock`, `c1-career`, `steam-mirror`, `modded-realchute`, `modded-parts`,
  `modded-planets`, `modded-sites`, `modded-planes`, `modded-rockets`, `modded-bluedog`,
  `modded-discovery`, `modded-procedural`, `modded-nertea`, `modded-b9aero`, `modded-stations`, `modded-usi`,
  `stock-nofixes`, `modded-minor-planets`, `modded-sterling`, `modded-raidernick`, `modded-realplume`,
  `modded-terrain`, `modded-strategia`, `modded-starship`, `modded-range`,
  `modded-ferram`, `modded-lights`, `modded-background`, `modded-wildblue`, `modded-rescale`, `modded-cryo`, `modded-avalanche`, `modded-seamless`, `modded-krash`, `modded-kiu`, `modded-funding`, `modded-paint`, `modded-buffalo`, `modded-pbr`, `modded-scrapyard`, `modded-jnsq`, `modded-wheels`, `modded-sunkworks`), carrying a
  `provision-manifest.json` the harness admits against.
- **Admission**: the pre-launch gate that compares the instance's provision
  manifest against the pins the harness expects (reusing the M-A6 pure
  `provlib.compare_manifest` / `project_admission`). A nonempty diff refuses the
  run before KSP is launched.
- **Verifier chain**: the ordered set of post-run checks over the produced save +
  KSP.log + results file (plan section 9). Each returns a pass/fail plus detail.
- **Verdict**: the terminal classification of one run attempt, from the plan's
  section 10 taxonomy: `PASS`, `PARSEK-FAIL`, `INVALID`, `KILLED`,
  `EXPECTED-FAIL`, plus one addition this module introduces, `XPASS` (an
  expected-fail scenario that unexpectedly passed; see Behavior). FLAKE is NOT a
  verdict in this module: a nondeterministic attempt-1-INVALID-then-attempt-2-PASS
  pair terminates as PASS carrying a `flakedThenPassed` note (fed to the flake
  ledger), not as a distinct FLAKE verdict, so the enum stays
  `{PASS, PARSEK-FAIL, INVALID, KILLED, EXPECTED-FAIL, XPASS}`.
- **Coverage ledger**: the generated report mapping every dimension-registry value
  to the scenarios covering it and each scenario's last green run, plus the
  expected-fail table and the flake ledger.
- **Dimension registry**: the D1-D18 value set from the catalog section 1,
  materialized as a committed data file (`harness/coverage/registry.toml`) so a
  spec citing an unknown value fails validation and the coverage tool has a
  denominator.
- **Result record**: one per-run JSON file (`harness/results/<runId>.json`)
  carrying the verdict, per-verifier detail, and pointers to the heavy diagnostic
  snapshot.
- **hlib**: the pure, separately-importable, pytest-covered decision library
  (`harness/lib/hlib.py`), the M-A5 analogue of the provisioner's `provlib.py`.
  All non-trivial decision logic (spec validation, response-stream evaluation,
  verdict classification, coverage computation, flake computation, retry decision)
  lives here so it is testable with no KSP and no filesystem.

## Mental Model

```
   harness/scenarios/*.toml         harness/coverage/registry.toml
            |                                   |
            v                                   v
   hlib.validate_spec(spec, registry)  --------/     (pure; no KSP)
            |  valid
            v
   +--------------------------------------------------------------+
   |  run.py: per-scenario loop (one attempt)                     |
   |                                                              |
   |  1. ADMIT   read <instance>/GameData/Parsek/                 |
   |             provision-manifest.json; provlib.compare_manifest|
   |             nonempty diff -> INVALID (no launch)             |
   |  2. STAGE   copy fixture saveTemplate -> instance saves/;    |
   |             inject recordings (inject-recordings.ps1 /       |
   |             InjectAllRecordings) with recording OFF          |
   |  3. LAUNCH  spawn KSP_x64.exe with env:                      |
   |             PARSEK_TEST_COMMANDS=1 (+ AUTORUN/EXIT per spec, |
   |             + ANALYZER baseline mode never set here)         |
   |  4. DRIVE   append seam command lines to the channel file;   |
   |             tail the response file; match verdicts to spec   |
   |  5. BUDGET  wall-clock watchdog: exceed budget -> kill the   |
   |             KSP process TREE -> KILLED                        |
   |  6. VERIFY  ordered verifier chain over the produced save +  |
   |             KSP.log + parsek-test-results.txt                |
   |  7. CLASSIFY hlib.classify_verdict(...) -> Verdict           |
   |  8. On non-PASS: collect-logs.py <scenarioId> snapshot       |
   |  9. WRITE   harness/results/<runId>.json + summary line      |
   | 10. SNAPSHOT copy the produced save into results/<runId>_    |
   |             save/, BEFORE the machine lock is released       |
   |             (hlib.decide_save_snapshot; per-scenario         |
   |             retention + stale-tmp sweep). Verdict-neutral.   |
   +--------------------------------------------------------------+
   Steps 1-5 (and the teardown resets) are the FLIGHT and stay strictly
   serial. By default steps 6-10 are PIPELINED: they run on a worker over a
   private copy of the lane's artifacts while the next lane stages and boots
   (see "Pipelined post-quit verification"). PARSEK_HARNESS_SERIAL_VERIFY=1
   or --serial-verify runs them in place, before the next lane, as drawn.
            |
            |  retry once if hlib.decide_retry says so (should_retry,
            |  then the deterministic-seam-error veto): the decision
            |  is taken AFTER the whole attempt returns (pipelined: when
            |  its post-quit work lands, one lane later), so attempt 1
            |  keeps its own snapshot and its own results/<runId>_save/ dir
            v
   harness/coverage.py  (reads all specs + all results + registry)
            |
            v
   coverage.json / coverage.txt  +  flake.json
```

Two invariants shape the whole design:

- **The seam and the hooks own everything inside KSP; run.py owns everything
  outside.** run.py never links kRPC, never reaches into KSP memory, never parses
  a `.sfs` itself for verdicts (the analyzer and CareerSaveParser do that behind
  the seam / behind the analyzer entry point). run.py's only channels into the
  running game are: the process env vars at launch, the M-A2 command/response
  files, and the files KSP leaves on disk (KSP.log, the save, the results file,
  the analyzer report). This keeps run.py free of Unity, testable as pure Python
  over files, and immune to the GPL/kRPC entanglement the seam design already
  avoided.

- **A run never hangs and never lies.** Every wait has a budget; expiry kills the
  process tree and yields KILLED, never an indefinite block (plan section 10). And
  every verdict is derived from an explicit signal the verifier chain read, logged
  with the evidence, so a green run positively demonstrates each check ran (no
  silent pass-by-absence).

## Data Model

Three persisted formats plus one committed registry. All are "new data that
persists" per the plan section 11b, so all get round-trip / determinism tests.

### Scenario spec: `harness/scenarios/<id>.toml`

TOML, read with Python `tomllib`. Format decision and justification: the
provisioner (M-A6) already reads its `pins.toml` / `profiles/*.toml` via
`import tomllib` (`harness/provision/provision.py:44,800`), with no hand-rolled
fallback. The task brief anticipated a hand-rolled reader; the ACTUAL provisioner
uses stdlib `tomllib` (Python 3.11+), so M-A5 stays consistent and uses `tomllib`
too. One TOML dialect, one reader family, across the whole `harness/` tree. (If
the runtime is ever pinned below 3.11, the single `tomllib` import is the one
place to swap for a vendored reader; that is a one-line change confined to a
`harness/lib/toml_load.py` shim, not a format decision.)

Plan-amendment note: the plan's section 4 named YAML for the scenario spec; this
design deliberately OVERRIDES that to TOML for consistency with the provisioner
(M-A6 `pins.toml` / `profiles/*.toml`) and with the stdlib `tomllib` reader, so
the whole `harness/` tree reads one dialect with zero third-party dependencies.
Treat this paragraph as the amendment of record for plan section 4.

```toml
schema = 1
id = "B10-career-passive-safety"
tier = "daily"                       # perpr | daily | nightly | weekly | pending-fixture | operator | longhaul
# pending-fixture is a READINESS state, not a cadence: a spec whose fixture save is
# not committed yet self-declares it so it is EXCLUDED from every --cadence run (no
# cadence maps to it) instead of INVALID(staging)-ing terminally each daily run and
# self-quarantining a scenario that never ran. --tier pending-fixture still selects it;
# an operator re-tiers it to its real cadence tier the moment the fixture lands.
description = "Fresh career, stock actions only, warp + scene change + cold load; no economy drift."
instanceProfile = "stock-minimal"    # must equal a provisioned profile (manifest.profile)
tags = ["ledger", "B10", "R1", "R2"] # free-text selectors + regression ids

[fixture]
# saveTemplate: a directory under harness/fixtures/saves/ copied verbatim into
# the instance's saves/<runSaveName>/ before launch. "fresh-career" is a
# from-zero career; "none" means the driver's LoadGame targets a save the
# instance already ships (a stock Scenario save). runSaveName IS the template's
# leaf directory name (basename of saveTemplate): "fixtures/saves/fresh-career"
# stages into saves/fresh-career/, so runSaveName = "fresh-career". The driver's
# first LoadGame step MUST target that same save (see the ${runSave} note in
# [driver] below); spec validation rejects a mismatch.
saveTemplate    = "fixtures/saves/fresh-career"
# secondSaveTemplate (optional, lane SWS-2): a second committed save, staged as
# saves/<runSaveName>-b/ for a lane that leaves one career for another. A LoadGame step
# must load it (save = "<runSaveName>-b"). Every verifier reads the run save only.
# secondSaveTemplate = "fixtures/saves/career-earned-ksc-jeb-home"
# injectedRecordings: v1 value set is exactly "none" | "all-synthetic".
#   "none"          = no injection.
#   "all-synthetic" = inject the 8 synthetic recordings via inject-recordings.ps1
#                     with recording OFF by construction (plan 3.3), invoked as
#                     KSPDIR=<instanceDir> pwsh scripts/inject-recordings.ps1
#                     -SaveName <runSaveName>, so the target save matches the
#                     LoadGame name= arg. Preset/corpus-scoped injection (a named
#                     subset) is DEFERRED to M-A4 (corpus harvest) / M-B5 (preset
#                     library); v1 spec validation rejects any other value.
injectedRecordings = "none"
# craft: .craft files staged into the instance's Ships/ (rarely used by v1
# seam-only scenarios; reserved for M-B1 flying).
craft = []
# Optional [fixture.race] (multiplayer race lanes only; no other spec has it):
#   sharedFolder = "empty" | "fixtures/race/<name>" | "pair"
# ("pair": a paired lane's ${raceShared} is the pair's one folder, wiped by the
# parallel runner at dispatch, never by staging; "Paired lanes" below)
# stages <instance>/rs/0 (the whole rs/ wiped first), the seam-step arg value
# "${raceShared}" (whole value only) becomes its absolute path, and run.py copies
# it to results/<runId>_race/ at KSP exit. Contract: harness/README.md
# "The race shared folder".
# A race lane may also carry a HARNESS step (multiplayer T-06): a driver step with
# `harness = "raceFolder"` and `args = { op = "replace"|"edit"|"delete", from, path }`
# instead of `cmd`. run.py runs it itself between two seam steps (no channel line):
# it changes the staged folder, every path refused unless it stays inside it; a
# refusal is the terminal INVALID(harness-step). It runs only while every step
# driven before it is met; after an unmet step it is skipped and that step keeps
# its own verdict (no harness step hides a Parsek fault). Contract: harness/README.md
# "The harness-side folder step".
# The second kind, `harness = "barrier"` with `args = { name, timeout }`, is the
# rendezvous of a paired lane ([pair] group / role, multiplayer T-54); a lost
# partner is the terminal INVALID(partner-lost). Contract: "Paired lanes" below.
# Optional snapshotSaves = ["${runSave}-b", ...] (multiplayer T-04): the other
# saves the lane creates, removed at staging and copied after the run like the run
# save to results/<runId>_save-<suffix>/; one absent after a valid driver stage reds
# PARSEK-FAIL(snapshot-save-missing). Contract: harness/README.md "Named-save
# snapshots".
# A spec with [fixture.race] also gets the raceParse row (multiplayer T-38): the
# leak scan of every save it produced for the ids of every other player of the
# shared folder, and of that folder for anything private. Optional
# [expectations.race] gating = true arms it (pinned by RACEPARSE_ARMED_SPECS in
# lib/test_hlib.py): a rival id in a save reds PARSEK-FAIL(race-isolation), private
# data in the folder PARSEK-FAIL(race-folder-leak),
# a scan that proves nothing is INVALID(race-parse). [expectations.race.structure]
# (multiplayer T-21) holds windows over what the players shared, with a gating key of
# its own (RACE_STRUCTURE_ARMED_SPECS): one that does not hold reds
# PARSEK-FAIL(race-structure).
# Optional sameSession = { without = "<name>", with = "<name>", gating = <bool> } (T-27)
# compares two named saves of one race save value by value; with its gating a difference
# reds PARSEK-FAIL(race-isolation). Contract: harness/README.md
# "The raceParse row (the gated leak scan)". [expectations.race.board] (multiplayer
# T-51) gets the raceBoardOracle row: the board against stock's own awards, report-only
# until gating = true (RACE_BOARD_ARMED_SPECS), then PARSEK-FAIL(race-board).
# [expectations.race.stats] (multiplayer R9-06) gets the raceStats row: the numbers of
# the Statistics and Records tabs against the flights in the shared folder, armed
# PARSEK-FAIL(race-stats) (RACE_STATS_ARMED_SPECS).

[driver]
kind = "seam"                        # v1 ONLY. "autopilot" is RESERVED (M-B1) -> spec-validation reject.
# Ordered seam commands. Each: cmd + args + the seam verdict the run REQUIRES,
# plus an optional per-command budget override (else the seam's own default /
# the scenario runtime budget applies). The literal ${runSave} is substituted by
# the harness with runSaveName (the saveTemplate leaf, "fresh-career" here)
# before the line is written to the channel, so the LoadGame save= arg cannot
# drift from the staged save; spec validation requires the first LoadGame's save
# arg to be exactly "${runSave}" (or a literal equal to runSaveName). A RunTests
# step budget is capped at 540s (see spec-validation rules; the seam's own
# fallback ceiling is 600s).
steps = [
  { cmd = "LoadGame",    args = { save = "${runSave}", name = "persistent" }, expect = "OK", budget = 300 },
  { cmd = "SetSetting",  args = { name = "autoRecordOnLaunch", value = "false" }, expect = "OK" },
  # Pick a category whose tests can actually RUN where this fixture's LoadGame route
  # lands. fresh-career has no VESSEL nodes, so DecideLoadRoute settles at SPACECENTER
  # and a FLIGHT-scene category (RecordingInvariants, which this example named until
  # 2026-07-26) would be skipped WHOLESALE. See the anti-vacuity rule above.
  { cmd = "RunTests",    args = { category = "GameActionsHealth" },            expect = "OK", budget = 540 },
  { cmd = "FlushAndQuit",                                                       expect = "OK" },
]
# OPTIONAL autorun path (M-A3): instead of (or in addition to) a RunTests step,
# the batch may self-fire via the env hooks. When present the harness sets
# PARSEK_AUTORUN_TESTS / PARSEK_AUTORUN_EXIT at launch. Exactly one of {a RunTests
# step, an autorun block} should own the batch (validated).
# autorun = { tests = "RecordingInvariants", exit = true, isolated = false }
# `isolated` (R5, optional, native TOML bool) routes the batch through
# RunCategoryIncludingFlightRestore. On a RunTests STEP the same capability is an
# arg and must be the STRING "true"/"false" (step args are wire-encoded with
# str(value), so a bool would travel as `isolated=True` and the seam rejects it).
#
# OPTIONAL opt-out of the unmet-mission tail skip (see "The unmet-mission tail").
# DEFAULT true = after a mission step comes back UNMET, only the CLEANUP tail steps
# are driven. Setting it false restores the pre-2026-07-25 behaviour (drive the whole
# tail whatever the mission did) and requires a written reason in the spec, because it
# re-arms driving world-mutating verbs over a flight that never reached its envelope.
# Must be a bool (a string "false" is a spec-validation ERROR, not a coerced value).
# Declaring it on a seam-kind driver is inert and warns. It is read off [driver] ONLY,
# so writing it under [driver.missionParams] / [driver.autorun] / at the spec root is a
# spec-validation ERROR too: TOML would scope it to that sub-table and the key would be
# SILENTLY ignored, leaving a deliberate opt-out inert with nothing to notice (the same
# trap EVA-4-atmo-chute.toml documents in-line for `steps`).
# skipTailOnUnmetMission = true

# Dimension values this scenario covers. Keys/values validated against
# harness/coverage/registry.toml (catalog section 1). An unknown key or value
# fails spec validation.
[dimensionsCovered]
D8  = ["funds", "science", "reputation", "recalc-from-ut0"]
D14 = ["career", "cold-load-ut0", "scene-ksc"]
# NOTE: this example listed D16 = ["schema-gate"] until 2026-07-26. It was dropped from
# the real spec as a second vacuity: the load-time schema gate is PER-RECORDING, and a
# scenario with injectedRecordings = "none" and recordings.count 0..0 evaluates it over
# an empty set. Claim a cell only where the run actually exercises it.

# Expectations manifest. The block vocabulary is the plan section 4 item 2 schema.
# v1 EVALUATES: recordings, perRecording, logContracts, plus the analyzer red gate
# and the anomaly sweep (below). The route / loop blocks are RESERVED here
# (parsed + spec-validated) but their heavier verifiers have not landed (zero
# committed declarers) -- the spec carries them now so scenarios do not need a
# format break when those verifiers arrive. world ACTIVATED with M-B2 (ledger
# oracle, verifier 8); rewind ACTIVATED with M-C2/R9 (save-parse verifier 7b,
# report-only until a block arms gating = true), which also added the
# [expectations.recordings.structure] sub-block, and (gate 12, 2026-08-02) the
# [expectations.recordings.points] sub-block.
[expectations]
# allowedAnomalies: the scenario's bounded, documented exceptions to the Tier-C
# anomaly sweep. This is a DEDICATED field (NOT logContracts.forbidden): the sweep's
# forbidden token set is harness-owned and fixed (see the anomaly-sweep verifier);
# a scenario only ADDS known-benign exceptions here, it never redefines the sweep.
# Empty = the sweep must find zero anomaly lines.
#
# PLACEMENT IS LOAD-BEARING, and this example had it WRONG until 2026-07-26 (it sat
# at the bottom of [expectations.logContracts], which is where every spec then copied
# it from). run.py reads `expectations.allowedAnomalies`; a bare key written after an
# `[expectations.<sub>]` header is TOML-scoped to that SUB-table and is never read, so
# a declared exception is silently INERT. Keep this table AHEAD of the sub-tables.
allowedAnomalies = []                # e.g. ["polyline-orbit-overlap"] for a known-benign leg

[expectations.recordings]
# count is a count of .prec FILES. It cannot see whether a recording recorded
# ANYTHING -- two EMPTY recordings are still two files, which is exactly how the
# gate-12 defect ("AN ORBITAL EVA RECORDS NOTHING") hid: even an EXACT pin like
# { min = 2, max = 2 } is satisfied by two files with nothing in them. For that
# claim use [expectations.recordings.points].
count = { min = 0, max = 0 }
# treeShape, sectionFrameKinds, eventKinds, resourceDeltas -> reserved
[expectations.logContracts]
# required/forbidden are LITERAL KSP.log line patterns, NOT anomaly tokens (the
# anomaly sweep is harness-owned; see allowedAnomalies below).
#
# PIN THE WHOLE TALLY. This example used to read `["BATCH_COMPLETE v1 .* failed=0\\b"]`,
# and that recommendation is what let the REAL B10 read GREEN over ZERO executed tests
# for as long as it ran: an all-skipped batch has failed=0 too. Spec validation now
# REJECTS any batch contract an empty or all-skipped tally could satisfy (see the
# anti-vacuity rule above). Derive the numbers from the category's [InGameTest]
# attributes and the fixture's LoadGame route -- for this scenario, GameActionsHealth
# is 4 AnyScene batch-allowed tests and the vessel-less fresh-career fixture settles at
# the Space Center, so all four execute there:
required  = ["BATCH_COMPLETE v1 total=4 passed=4 failed=0 skipped=0 category=GameActionsHealth scene=SPACECENTER"]
# The level token is UPPERCASE in ParsekLog.Write ("[Parsek][ERROR][...]") and the
# forbidden patterns are case-sensitive re.search, so match ERROR (not Error).
forbidden = ["\\[Parsek\\]\\[ERROR\\]"]
# forwardedSeeds (optional) judges the optimizer's forwarded permanent seeds entry by
# entry rather than by count: each item is satisfied by ONE `Forwarded N permanent
# state event(s) as seeds at UT=<f>: [Type:part#pid, ...]` line carrying exactly its
# `expected` entries (pid ignored), every other entry on that line belonging to a pid
# whose seeds are exactly one `acceptableExtraGroups` group. Written as
# [[expectations.logContracts.forwardedSeeds]] tables AFTER every plain key here, e.g.
#   expected = ["Decoupled:launchClamp1", ...]
#   acceptableExtraGroups = [ { part = "R8winglet", types = ["Decoupled", "Destroyed"] } ]
# RF-9 carries it (hlib.evaluate_forwarded_seeds).
# ghostPairBow (optional) gates how far a ghost bows off the line between its recorded samples,
# from the [GhostNearVessel] lines. MRW-17 carries it; keys and rule in harness/lib/ghostbow.py.
# allowedAnomalies belongs in the [expectations] table ABOVE, not here. See the note
# there; a bare key at this point in the file binds to logContracts and is never read.
# [expectations.perRecording] terminalState / endUT / predictedTail / mergeState -> reserved
# [expectations.world]  vesselPid -> resource totals / roster (M-B2)          -> ACTIVE (verifier 8)
# [expectations.rewind] supersedeRows / tombstones / rewindPoints (M-C2/R9)   -> ACTIVE (verifier 7b, report-only until gating = true)
#   + rewindPointFiles / unlistedRewindPointFiles (the Parsek/RewindPoints folder beside the
#   save, read by run.read_save_structure; absent when unmeasured, never zero)
# [expectations.recordings.structure] trees / committedTrees / recordings /
#   terminalStates / branchPoints / ghostChainNodes (M-C2/R9)                 -> ACTIVE (verifier 7b, report-only until gating = true)
# [expectations.recordings.points] total / largest / smallest /
#   trivialRecordings (gate 12)                                              -> ACTIVE (verifier 7b, report-only until gating = true)
# [expectations.recordings.sampling] density + overMax / subMin / duplicates /
#   backsteps / dirMisses / speedMisses / jumps / physGaps / physTriggered
#   (recorder sampling quality over the sidecar mirrors, samplingq.py)      -> ACTIVE (verifier 7b, report-only until gating = true)
# [expectations.routes] count / dormant / stops / sourceRefs / cycles /
#   statuses / connectionKinds / origin+destinationBodies / ids /
#   destinationVesselPids (M-C2/R9, the ROUTES node)                          -> ACTIVE (verifier 7b, report-only until gating = true)
# [expectations.unityExceptions] maxTotal / maxParsekFrames / maxParsekThrowSite
#   (raw Unity exception count, less the frameless ones logged after Parsek's quit
#   marker - stock / mod scene teardown, todo L2-AFTER-QUIT-STOCK-NRE - and less the
#   Parsek-free stacks named in hlib.UNITY_KNOWN_THIRD_PARTY_STACKS, todo
#   MECHJEB-NODEEXEC-BACKGROUNDJOB-NRE; Parsek frame
#   anywhere on the stack; Parsek frame at the throw site - status doc
#   known-gate 11)                                                           -> ACTIVE (verifier 6b, report-only until a key is armed)
# [expectations.loop]   LoopStartUT / LoopEndUT / first-play floor (M-C2)     -> reserved (zero declarers)
# [expectations.route]  hold-reason strings (M-D1)  NOTE: SINGULAR, and a
#   DIFFERENT name from the plural `routes` block above                       -> reserved (zero declarers; validate_spec WARNs on it)

[runtime]
budgetSeconds = 600                  # wall-clock; watchdog kills on exceed -> KILLED

[retry]
policy = "once"                      # once | none  (retry-once-then-INVALID for driver stages)

[expectedFail]
# Non-empty bugId -> this scenario targets an in-flux subsystem tracked by a
# todo-doc bug id (plan section 10). A PARSEK-FAIL whose signature matches is
# demoted to EXPECTED-FAIL and does not poison triage; an unexpected PASS becomes
# XPASS. The OPTIONAL subkind narrows the signature match to ONE PARSEK-FAIL class
# (S2): when set, only a PARSEK-FAIL carrying that exact subkind is demoted, so an
# expected-fail scenario that fails a DIFFERENT way (a different subkind) still
# surfaces as PARSEK-FAIL instead of being silently swallowed. When subkind is
# EMPTY the match is bugId-only (ANY PARSEK-FAIL on the scenario demotes -- the v1
# adaptation the harness Warn-logs at demotion time), EXCEPT for the subkinds in
# hlib.NEVER_BUGID_ONLY_SUBKINDS, which require the explicit spelling. Today that is
# {mission-outcome}: EXPECTED-FAIL is GREEN (it is in GREEN_VERDICTS, sets lastGreen in
# compute_coverage, and exits 0), so a scenario quarantined for one unrelated Parsek
# defect would otherwise silently absorb "the flight killed its own subject" too.
# subkind must be one of the classifier's PARSEK-FAIL subkinds:
# {batch-crashed, analyzer, log-contract, results, anomaly, expectation, ledger,
#  mission-outcome}; an unknown subkind fails spec validation.
# The OPTIONAL mismatches list narrows the match further, to ONE defect (see
# "Per-token signatures" below). Absent = the subkind-only match above.
bugId   = ""                         # e.g. "R10-reaim-heliocentric-in-plane"
subkind = ""                         # e.g. "analyzer" to match only an analyzer PARSEK-FAIL
# mismatches = ["logContracts.required not matched: <pattern>"]
```

**Per-token signatures (`[expectedFail] mismatches`, 2026-09-26).** A subkind is a
failure CLASS, not a defect: with `subkind = "expectation"`, every unrelated
required-token miss or forbidden-token hit in the same spec also read EXPECTED-FAIL
(green), so a quarantine for one log-contract defect absorbed the next one. The
optional `mismatches` key lists the exact mismatch strings the tracked defect
produces, copied from a red run's `verifiers.expectations.mismatches` in
`results/<runId>.json` (the shapes are `logContracts.required not matched:
<pattern>`, `logContracts.forbidden matched: <pattern>` and `recordings.count <n> <
min <m>` / `> max <m>`, built from the `hlib.EXPECTATION_*_PREFIX` constants). A run
demotes only when its mismatch set EQUALS the declared set (order and duplicates
ignored); `hlib.expected_fail_signature_matched` decides, reading the failing row
through `hlib.expected_fail_observed_mismatches`.

Equality, not subset, deliberately. Subset (demote when every observed mismatch is
declared) would also keep a run green when only PART of the defect reproduces, and a
defect that changed shape - half fixed, or now failing a different way - is new
information the quarantine exists to surface, the same reasoning that makes a clean
run XPASS rather than PASS. The cost is that a defect whose tokens reproduce
intermittently reds on the runs that show a partial signature; that is the correct
cost, since such a quarantine is not describing one stable defect. An extra mismatch
stays PARSEK-FAIL under either rule. run.py Warn-logs the difference
(`mismatch signature not met: runSubkind=... unexpected=[...] missing=[...]`) when a
declared signature does not match a PARSEK-FAIL.

**Save-structure signatures and optional tokens (2026-10-02, PWR-3).** `save-structure`
joined the signature subkinds: the observed list is the row's ARMED mismatches
(`verifiers.saveParse.armedMismatches`, block-prefixed window labels such as
`recordings.sampling.jumps 1 != 0`; they embed the measured count, so a different
magnitude reds as a different defect), and validation accepts only window mismatches of a
block the spec arms. Separately, an OPT-IN `optionalMismatches` list (with a distinct,
filed `optionalBugId`) relaxes the upper bound for ONE intermittent, already-filed second
defect: a run demotes when every `mismatches` token is present and every observed token is
in `mismatches` U `optionalMismatches`. The required half keeps the flip-loud property (a
fixed required defect means no demotion), and anything outside the union still reds.
Validation refuses `optionalMismatches` without `mismatches`, without `optionalBugId`, or
with an `optionalBugId` equal to `bugId`; a `test_hlib` cell checks that every committed
quarantine's bugId and optionalBugId are filed todo heading ids (`hlib.parse_todo_bug_ids`,
which run.py also uses to resolve `bugId`). Every lane without the key keeps pure equality.

The key is supported only for the subkinds in `hlib.EXPECTED_FAIL_SIGNATURE_SUBKINDS`,
`{expectation, save-structure}` (the latter as above); for expectation: its mismatch strings are deterministic literals built from the
spec's own patterns. (A `log-contract` PARSEK-FAIL is the C# log validator, which
reports no per-token list; the gating save-structure / render-composition /
ghost-lifecycle rows are armed by no committed spec and their strings embed measured
values.) It fails closed: a declared list never matches a different subkind, a run
with no observed list, or a subkind outside that set. Spec validation
(`hlib.validate_expected_fail_block`) rejects: an unknown `[expectedFail]` key (a
misspelled narrowing key would otherwise read as absent, the WIDER match); a
`mismatches` value that is not a non-empty list of distinct non-empty strings; a
`mismatches` without a non-empty `bugId` or without a supported `subkind`; and any
entry that is not one of the three shapes above, or that names a pattern the spec's
own `[expectations.logContracts]` does not declare (such a signature could never
match, so the quarantine would silently stop absorbing its defect).

Spec-validation rules (pure, `hlib.validate_spec`): `id` unique + filename-safe;
`tier` in the enum; `instanceProfile` in `hlib.INSTANCE_PROFILES`;
`fixture.injectedRecordings` in `{none, all-synthetic}` (v1 value set; any other
value rejected, per S4); `driver.kind == "seam"` (autopilot rejected); the FIRST
step is a `LoadGame` (the boot handshake owner) whose `save` arg is exactly
`${runSave}` or a literal equal to runSaveName (the saveTemplate leaf), so the
loaded save cannot drift from the staged save; every `steps[].cmd` is a v1
IMPLEMENTED seam verb (rejecting a reserved verb like `InvokeRewind`, since v1
cannot drive it); every `steps[].expect` in the seam verdict set
`{OK, ERROR, REJECTED, TIMEOUT}` (INTERRUPTED is NOT a v1-reachable expect, since
the harness never restarts KSP mid-run to observe an at-most-once replay; see the
edge-case note); exactly one BATCH owner (a `RunTests` step XOR an
`[driver.autorun]` block, never both, never neither when `logContracts.required`
names BATCH_COMPLETE); a batch owner's contract must be able to DETECT A VACUOUS
BATCH (see the anti-vacuity rule below); exactly one QUIT owner (a `FlushAndQuit` step XOR
`autorun.exit = true`, never both, never neither); any `RunTests` step `budget`
(and any per-step budget bounding a deferred seam command) is `<= 540` seconds,
because the seam's own fallback deferral ceiling is 600s and the harness step-wait
must clear the seam's deferral budget with margin (see Budget enforcement, S8);
every `dimensionsCovered` key and value present in the registry;
`runtime.budgetSeconds > 0`; `retry.policy` in the enum; if `expectedFail.bugId`
set, it must resolve in the todo doc (warn, not hard-fail, so a scenario can land
slightly ahead of the doc entry); `[expectedFail]` carries only the keys
`bugId` / `subkind` / `mismatches`, and a `mismatches` signature passes the checks in
"Per-token signatures" above.

**Anti-vacuity rule for batch contracts (added 2026-07-26).** A spec that owns a
batch must carry a `logContracts.required` pin that an EMPTY or ALL-SKIPPED batch
cannot satisfy. The rule exists because `B10-career-passive-safety` shipped at daily
tier and read GREEN while executing ZERO tests: its `RecordingInvariants` batch ran
at SPACECENTER (the `fresh-career` fixture is vessel-less, so
`TestCommandLoadGame.DecideLoadRoute` takes the `NoVesselSpaceCenter` branch), both
FLIGHT-scene tests were scene-eligibility skipped, and the contract this document's
own example recommended - `BATCH_COMPLETE v1 .* failed=0\b` - matches
`total=2 passed=0 failed=0 skipped=2` exactly as well as two passes.

The check is by CONSTRUCTION, not syntax. A syntactic "the pattern must mention
`total=`" rule would be its own tautology (`total=\d+` pins nothing), so
`hlib.vacuous_batch_complete_probes` synthesizes every `BATCH_COMPLETE v1` line a
vacuous batch could emit for the spec's driven selector and
`hlib.batch_contract_vacuity_gap` reports the first one the spec's own patterns would
accept. The vacuous family is one-parameter because the runner's tally always
satisfies `total == passed + failed + skipped`: `passed=0 failed=0` forces
`total == skipped`, so `skipped=0` is the empty batch and `skipped=N` the all-skipped
one. Probes sweep every `GameScenes` token (the original defect was a SCENE surprise),
both the prefixed and bare log-line forms, and `skipped` over 0..256 plus every
integer literal the patterns themselves name.

Authoring guidance: pin the whole tally,
`BATCH_COMPLETE v1 total=N passed=P failed=0 skipped=S category=X scene=Y`, deriving
`N`/`P`/`S` from the category's `[InGameTest]` `Scene` and `AllowBatchExecution`
attributes plus the fixture's LoadGame route (`RunCategory` applies
`FilterSceneEligibleBatchCandidates` first, then `PrepareBatchExecution`; both mark
Skipped, and `total` is `allTests.Count(Status != NotRun)` so it counts them). `P` need
NOT equal `N` - a category with FLIGHT-scene or `AllowBatchExecution=false` members
correctly reports a nonzero `skipped`, and pretending otherwise would be a different
lie. Where a live tally has not been measured and conditional `InGameAssert.Skip`
guards make the split underivable, `passed=[1-9][0-9]*` with `skipped=[0-9]+` is the
honest interim form and carries a PENDING-OPERATOR to tighten. Deliberate exception:
`batchVacuityOptOut = true` in `[expectations.logContracts]`, which REQUIRES a
non-empty `batchVacuityOptOutReason` (an unexplained bool is how the class returns) and
is misplaced-key-guarded like `skipTailOnUnmetMission`.

**SHAPE RULE - one batch, one category (added 2026-07-26 after adversarial review).**
The probe family is built for ONE batch driven by ONE named category, so outside that
shape the guarantee simply does not hold. The shape is therefore enforced rather than
assumed, both errors waivable through the same opt-out:

- **More than one `RunTests` step is an ERROR.** The vacuity probe reads only the
  FIRST category and `batch_owners` counted 1 for any n>0, so a whole-tally pin on
  the first batch left every later batch's tally unpinned. Split the extra batch into
  its own spec (which is what `M1-mission-loop-unit` / `M2-periodicity-solver` do).
  Behind the opt-out (L13 runs `LedgerGroundTruth` before and after an F9), every
  step must name ONE category, and since 2026-10-25 (todo
  HARNESS-GATES-ON-THE-FIRST-OF-TWO-SAME-CATEGORY-BATCHES) the run-time
  `batchComplete` row gates EVERY step's batch: `hlib.spec_batch_selectors` lists
  them, `hlib.resolve_spec_batch_complete` sums `failed` over every matching line and
  reds `runsShort` (batch-incomplete) when a category driven N times printed fewer
  than N lines. The results-file cross-check reads `results_comparable_failed` (the
  file keeps the last status per test per scene, so it sees only the last batch of
  a category in a scene), and a nonzero batch `failed` reds `results` on its own.
- **A multi-category selector - `"A,B"` or an ABSENT category (RunAll) - is an
  ERROR.** The gating line for a multi-category run is the `category=multi:<n>`
  AGGREGATE, whose tally sums the constituents, so "category B executed nothing" is
  not expressible on this contract surface at all; and a pin naming one constituent
  rejected the other's probes for the wrong reason (category-token mismatch), which
  read as "no gap". Fail-closed until the aggregate grows a per-constituent surface.
  **AMENDED 2026-09-07 - see "Multi-category batch contract" below. The comma list
  is now ADMITTED on per-constituent proof; `"all"` and an absent selector stay
  errors.**

**AMENDMENT 2026-09-07 - Multi-category batch contract (the comma list).** The
shape rule's second bullet is relaxed for the enumerable case. A batch-owning spec
may name a comma list on its ONE `RunTests` step, and validate_spec admits it
WITHOUT the opt-out if and only if, for EVERY constituent `C`:

1. at least one `logContracts.required` pattern pins `category=C` literally AND a
   literal `scene=` (i.e. `hlib.BatchTallyPin.statically_checkable`), and
2. `hlib.batch_contract_vacuity_gap` returns None for `C` when handed **only the
   patterns whose literal category is `C`**.

Condition 2's filter is the whole amendment. The 2026-07-26 refusal was correct
about the dodge it named: a pattern pinning `category=A` rejects every `B` probe by
token mismatch - for the wrong reason - so probing the unfiltered required list
would report every constituent non-vacuous the moment ANY sibling was pinned.
Restricting each constituent's probe to that constituent's own patterns removes the
dodge instead of removing the shape. What made this possible without new runner work
is that the aggregate never had to grow a surface: the multi-category driver ALREADY
emits one per-category `BATCH_COMPLETE` line per constituent before the aggregate,
and `evaluate_expectations` searches every required pattern over the whole log
independently, so N whole per-category pins are simply N independent contracts.

`"all"` and an absent selector remain errors, and the reason differs in kind rather
than degree: their constituent set is decided at run time by whatever the assembly
declares, so "every constituent is pinned" is not a statement validation can
evaluate at all. A comma list writes its constituents down.

Malformed lists are rejected by name (`hlib.selector_has_malformed_tokens`): an
EMPTY token (`"A,,B"`, a leading or trailing comma) because the parse would absorb
it into a SHORTER constituent list than the author wrote - fewer categories demanded
than the runner will batch, the unsafe direction - and a DUPLICATE token (`"A,A"`)
because the runner would batch the category twice and print two `category=A` lines,
so one pinned line leaves one of the two batches ungated. That is the two-`RunTests`
-steps dodge in a different spelling.

Pure surface: `hlib.parse_batch_selector_categories(selector) -> List[str]` (`[]`
for absent/empty, `["all"]` for RunAll, stripped tokens in declaration order
otherwise), `hlib.selector_has_malformed_tokens(selector) -> Optional[str]` (the
reason, truthy exactly when malformed), and
`hlib.resolve_batch_tally_pins_by_category(required_patterns) -> Dict[str,
BatchTallyPin]` (one pin per literal category; the aggregate and any non-literal
`category=` are excluded). `resolve_batch_tally_pin` is UNCHANGED and stays the
single-category resolver: it merges first-literal-wins across every pattern, which
on a comma-list spec would fuse constituent A's `total=` with constituent B's
`scene=` into a pin describing no line the runner prints. A multi spec must use the
by-category resolver, and every repo-wide sweep that reads a pin does.

Run time is unchanged and needed no change: `run.py::_driven_category` returns the
SELECTOR verbatim, `hlib.resolve_batch_complete` already gates a multi selector on
the aggregate's union `failed` after cross-checking `multi:<n>` against the
per-category line count, and the `batchComplete` verifier row already reports
`multi=True perCategory=<n>`. The CONSTITUENTS are gated statically, at validation
time, one whole pin each.

Test surface: `MultiCategoryBatchWiringGroupTests` in `harness/lib/test_hlib.py` is
the third wiring family (membership DISCOVERED from disk by comma-list selector,
compared for set equality with its GROUP table). Per member and per constituent it
asserts the derived total, the pinned total, a whole pin unless the member is in
`INTERIM_PIN_IDS`, a NON-ZERO executable floor at the spec's scene and batch mode,
uniqueness within the spec, and no two members sharing a `(scene, category)` pair.
The executable floor is the cell the family exists for: a constituent that is wholly
scene-ineligible or wholly batch-disabled at the boot scene contributes `passed=0`
to a still-green aggregate, which is the B10 class one level down and invisible at
run time - the per-category line is present and honest. The three wiring families
(ordinary H-series, isolated, multi) are disjoint, each keyed off the spec's own
selector or batch mode rather than off an id prefix.

**Detection is PER-PATTERN, not per-line.** `evaluate_expectations` applies each
required pattern with `re.search` over the WHOLE log INDEPENDENTLY, so two patterns
can be satisfied by two DIFFERENT lines. ANDing them against one synthesized probe was
too weak: `LogContractTests.BatchCompleteFormatValid` pushes a literal
`BATCH_COMPLETE v1 total=42 passed=40 failed=1 skipped=1 ...` through `ParsekLog.Info`
regardless of what the driven batch did, so one pattern could ride that decoy while
another was satisfied by the vacuous tally. `batch_contract_vacuity_gap` now requires
ONE single required pattern to reject the entire vacuous family plus the modelled
decoys (`hlib._BATCH_DECOY_BODIES`, cross-checked against the C# literal by a unit
cell). Any NEW code path that prints a `BATCH_COMPLETE`-shaped line outside
`InGameTestRunner`'s batch end must be added to that list or the gate silently weakens.

**What the gate does NOT do.** It blocks only `passed == 0`. The
`passed=[1-9][0-9]*` interim form its own error message recommends accepts 1-of-42.
That is deliberate - it is the placeholder for an unmeasured split - but it is not a
guarantee that the batch did meaningful work, and it should be tightened to the whole
tally the first time a live run produces one.

**Batch-tally SOURCE SYNC (added 2026-07-26).** Pinning the tally whole makes `total=N`
a hardcoded copy of a number that lives in C#, so a second gate keeps the two in step:
`hlib.parse_ingame_test_declarations` reads every `[InGameTest(...)]` attribute out of
the `Source/Parsek` tree, `derive_batch_tally` models `RunCategory`'s two filters over
them, `resolve_batch_tally_pin` reads the literal tokens a spec pins (merged across all
of its BATCH_COMPLETE-naming patterns), and `batch_tally_pin_mismatches` reports every
contradiction. Without it, adding one in-game test to a pinned category reds that
category's daily scenario on its next NIGHTLY run rather than locally.

The filters are modelled IN THE RUNNER'S ORDER (`FilterSceneEligibleBatchCandidates` on
scene, then `PrepareBatchExecution` on `AllowBatchExecution=false` over what survived),
because a test failing both must be counted ONCE, in the scene bucket, exactly as the
runner counts it. What that buys, and what it cannot:

| Token | Check | Why |
|---|---|---|
| `total` | `==` derived | EXACT: `allTests.Count(Status != NotRun)` counts filtered tests, so it is the category's method count |
| `skipped` | `>=` scene-skipped + batch-skipped | FLOOR only: a test clearing both filters can still `InGameAssert.Skip` on live fixture state, which no static read predicts (`L1-passive-sandbox` pins `skipped=3` over a category whose attributes force 0) |
| `passed`+`failed` | `<=` batch-eligible | CEILING: more cannot run than are eligible |
| all four | `passed+failed+skipped == total` | the runner recounts all three over one `considered` set |

A token written as a regex class rather than a literal is left unchecked (the honest
interim form when no live tally has been measured; no committed spec uses one today).
This makes a literal `total=` a spec-authoring REQUIREMENT for a single-category
batch owner, over and above the anti-vacuity rule (which a `passed=[1-9][0-9]*` pin
alone would satisfy): `total` is the only token derivable exactly, and the only one
that catches an added or removed test. `batchVacuityOptOut` waives that requirement
along with the vacuity probe, but does NOT waive the agreement check - literal
numbers written anyway are still expected to be true. A `category=multi:<n>`
aggregate pin (a future multi-category selector) is out of scope, not failed: the
union total spans categories the pin never enumerates. The literal `all` token IS in
scope: it is what `RunAll` stamps when a spec drives `RunTests` with no category, and
its batch spans every declaration in the assembly, so the derivation runs the two
filters over all of them rather than looking up a category named "all".

**The residual, stated rather than papered over.** `skipped` being a floor and
`passed+failed` a ceiling leaves a NEAR-vacuous pin expressible: `total=42 passed=1
failed=0 skipped=41` satisfies the exact total, the floor, the ceiling and the
runner's own sum, and the anti-vacuity probes above only cover the `passed=0 failed=0`
family, so nothing static reds it. This gate does not close that and cannot: run-time
`InGameAssert.Skip` is unbounded, and a legitimate spec (`L1-passive-sandbox`) pins a
skipped count its attributes do not force, so no static rule can separate the two.
Only a MEASURED tally off a live run distinguishes them, which is why every committed
pin carries one and why the mismatch message says `passed`/`skipped` must be
RE-MEASURED, never recomputed from the derivation.

**Two failure modes, two checks.** The parse masks comment bodies and string-literal
interiors in one offset-preserving pass, which is what makes it survive multi-line
argument lists, `Category = <const>` indirection (`RouteRewindTimelineRuntimeTests`),
and `Description` values containing commas or attribute-shaped text. A RECOGNISED form
whose `Category`/`Scene` will not resolve is REPORTED with an `<unresolved:...>`
marker, never dropped. But a form never recognised at all would simply be ABSENT, and
that is the one way the gate fails open - so `unclaimed_ingame_attribute_tokens` is a
second, independent scan: every occurrence of the attribute name inside an attribute
bracket that looks like a use and that the parse claims nothing for is reported, and
the sweep asserts the list is empty.

That check paid for itself immediately. The parse originally anchored on `[`
immediately followed by the name, and the tree already carried five
`[Parsek.InGameTests.InGameTest(...)]` declarations (4 `Ledger`, 1 `Rewind`, all in
`IncompleteBallisticRuntimeTests.cs`) that it silently dropped - and that a raw
`[InGameTest(` grep drops identically, so the two agreeing on 534 corroborated
nothing. The parse now models the attribute-section grammar instead: an optional
`method:` target, an optional namespace/type qualifier, C#'s optional `Attribute`
suffix, and position anywhere in a comma-separated bracket. The corrected assembly
total is **539 declarations across 97 categories**; no PINNED category moved, so no
committed spec was wrong.

Two deliberate placements. It is a TEST-SUITE sweep, not a `validate_spec` rule,
because `validate_spec` runs inside `run.py` against a provisioned instance where the
C# tree need not exist - the harness gates a shipped DLL, not a checkout. And the
`scene=` token is taken from the PIN, not derived from the fixture's `VESSEL` nodes
through `DecideLoadRoute`, so a spec pinning the wrong scene stays self-consistent here;
the anti-vacuity gate plus a live run are what pin the route. Sweep:
`CommittedBatchTallySourceSyncTests` in `harness/lib/test_hlib.py`, discovered over
every committed spec rather than hardcoded. Discovery mirrors `validate_spec`'s own
"exactly one BATCH owner" rule - a `RunTests` step XOR a `[driver.autorun]` block,
with the same selector resolution (first `RunTests` category, else `autorun.tests`).
Matching only `cmd == "RunTests"` would leave an autorun-owned spec carrying a pinned
tally that the anti-vacuity rule validates and this one never looks at.

### Dimension registry: `harness/coverage/registry.toml`

A committed materialization of catalog section 1, the single source of truth for
what exists to cover. One table per dimension, each a list of value tokens.

```toml
schema = 1
[D1]  # recording lifecycle
values = ["auto-record-launch", "auto-record-eva", "commit-scene-exit",
          "discard-rollback", "auto-merge", "switch-segment", "ballistic-extrapolation", "..."]
[D8]  # ledger / economy
values = ["funds", "science", "reputation", "milestones", "kerbals", "facilities",
          "contracts", "strategies", "route", "recalc-from-ut0", "epoch-isolation", "..."]
# ... D2..D18 per catalog section 1. D15 (UI) carries only "timeline-projection"
#     (the one honest automated cell); everything else in D15 is out of scope.
```

The plan section 4 item 5 growth rule: a new Parsek feature adds its dimension
values here in the same PR, so the coverage report immediately shows the gap.

Authority note (N9): once committed, `registry.toml` is the AUTHORITATIVE machine
source of the dimension value set (spec validation and the coverage denominator
both read it, nothing else). The catalog (`automated-testing-scenario-catalog.md`
section 1) stays a NARRATIVE companion, not a second source of truth; there is no
automated drift check between the two, and that is an accepted call -- the registry
is what code reads, the catalog is what humans read, and a human keeps them in
sync in the same PR that adds a value.

### Result record: `harness/results/<runId>.json`

`runId = "<YYYY-MM-DD_HHMM>_<scenarioId>[_a<attempt>]"`. Machine-readable, stable
key order, deterministic (no absolute paths beyond the pointer fields, floats via
`repr`), so results diff cleanly and the coverage tool parses them without
guessing.

```json
{
  "schema": 1,
  "runId": "2026-07-12_1830_B10-career-passive-safety",
  "scenarioId": "B10-career-passive-safety",
  "tier": "daily",
  "instanceProfile": "stock-minimal",
  "startedUtc": "2026-07-12T18:30:04Z",
  "endedUtc":   "2026-07-12T18:36:56Z",
  "wallSeconds": 412,
  "missionWallSeconds": 380,
  "attemptsWallSeconds": 412,
  "attempt": 1,
  "verdict": "PASS",
  "admission": { "admitted": true, "diff": [] },
  "driver": {
    "steps": [
      { "cmd": "LoadGame", "id": "0001", "expect": "OK", "verdict": "OK", "met": true },
      { "cmd": "RunTests", "id": "0003", "expect": "OK", "verdict": "OK", "met": true },
      { "cmd": "FlushAndQuit", "id": "0004", "expect": "OK", "verdict": "OK", "met": true }
    ],
    "allExpectedMet": true
  },
  "verifiers": {
    "driverValidity": { "status": "PASS" },
    "batchComplete":  { "status": "PASS", "found": true, "failed": 0, "line": "BATCH_COMPLETE v1 total=12 passed=12 failed=0 skipped=0 category=RecordingInvariants scene=FLIGHT" },
    "analyzer":       { "status": "PASS", "red": 0, "failNonBaselined": 0, "staleNonBaselined": 0, "topFailRule": null, "reportTxt": "saves/.../analysis/persistent.analysis.txt", "reportJson": "saves/.../analysis/persistent.analysis.json" },
    "logValidate":    { "status": "PASS", "recRulesSuppressed": true, "killedRunMode": false },
    "testResults":    { "status": "PASS", "failures": 0, "path": "parsek-test-results.txt" },
    "anomalySweep":   { "status": "PASS", "hits": 0 },
    "expectations":   { "status": "PASS", "mismatches": [], "reserved": [], "observed": { "recordings": { "count": 7 } } },
    "saveParse":      { "status": "REPORT", "reason": "", "gating": false, "blocks": [], "armedBlocks": [], "mismatches": [], "observed": { "rewind": { "supersedeRows": 0, "tombstones": 0, "rewindPoints": 0, "rewindRetirements": 0 }, "recordings": { "structure": { "trees": 1, "committedTrees": 1, "recordings": 3, "terminalStates": { "Destroyed": 1 }, "branchPoints": { "Undock": 1 }, "duplicateRecordingIds": [] }, "points": { "total": 412, "largest": 300, "smallest": 5, "trivialRecordings": 0, "recordings": 3, "unparsed": 0 } } }, "parsed": true, "parseError": "", "scenarioFound": true },
    "renderCompose":  { "status": "REPORT", "reason": "", "gating": false, "blocks": [], "armedBlocks": [], "mismatches": [], "observed": {}, "parsed": null, "parseError": "missing parsek-render-manifest.txt", "findings": [], "unevaluable": {} },
    "ledgerOracle":   { "status": "SKIPPED", "reason": "no-actions-or-mb2-not-landed" }
  },
  "expectedFail": { "bugId": "", "matched": false },
  "kspExit": { "code": 0, "killed": false },
  "collectLogs": { "ran": false, "path": null },
  "snapshot": { "ran": true, "path": "<runId>_save", "bytes": 0, "files": 0, "reason": "every-verdict-default verdict=PASS" }
}
```

`snapshot` (phase 10) is the run's own copy of the produced save. `path` is the
BASENAME under `results/` (same rule as `artifacts.shotsDir`: the record stays
byte-identical across machines). `reason` is always populated - on a skip it
names which policy branch refused (`no-produced-save`, `spec-opt-out`,
`size-cap`, `free-disk-floor`) and on a failed copy it reads `copy-failed
<ExcType>`. Verdict-neutral by construction.

One further reason is `not-attempted`, and it means the phase never ran at all
rather than that a policy branch refused. Two row shapes carry it permanently:
the `INVALID(instance-locked)` row (`_write_instance_locked_result`) and the
invalid-spec row (`_write_invalid_spec_result`) - neither ever reached staging,
so neither has an instance directory to copy from. It is also what a normally
finishing run's record holds for the moment between the durable verdict write
and the copy (the placeholder is written FIRST for exactly that reason), so a
result JSON left behind by a process killed in phase 10 reads `not-attempted`
too. A consumer telling "no snapshot exists" from "the copy was refused" must
read `not-attempted` as the former.

Phase 10 also sweeps orphaned `results/<runId>_save.harness-tmp` dirs
(`hlib.select_stale_save_snapshot_tmp_dirs_to_sweep`). The copy lands in a tmp
name and is renamed, so a run killed mid-copy leaves no partial `_save` dir - it
leaves a tmp dir instead, which the per-scenario retention never sees (it does
not end in `_save`) and which only a rerun of the same runId would overwrite.
The sweep is NAME-gated and spares the current run's own tmp name, so a copy in
progress is never taken out from under itself.

`verifiers.expectations.observed` is the MEASURED counterpart of the evaluated
`[expectations.*]` facets, mirroring the spec block shape
(`hlib.observed_expectation_facets`). It exists because a PASS runs no
collect-logs and the produced save is transient, so a green run's recordings
count was otherwise unrecoverable - which is the number needed to turn a
provisional `count = { min, max }` window into an honest pin. It is ADDITIVE and
OPTIONAL: results written before it lack the key, and a consumer must read ABSENT
as "not measured", never as zero. A `None` count omits the key; a measured 0 is
recorded. Only `recordings.count` is observed HERE - it is the facet this verifier owns
(the one derived from the `.prec` FILE listing). The `recordings.structure` and
`recordings.points` sub-blocks are observed by verifier 7b, which parses the
save; one owner per facet.

`verifiers.renderCompose` (row 7c, M-A7) is the render-composition row. It reads
the produced `parsek-render-manifest.txt` off the KSP root and evaluates
`[expectations.renderComposition]` through `rendercompose.py`. It carries the
saveParse key set plus two of its own: `findings` (the structured RC-* rule
records, each with `ruleId` / `level` / `target` / `message` / `citedContract`)
and `unevaluable` (the DEFINED-unevaluable ledger, by reason). The full key set
is emitted on EVERY branch - REPORT, PASS, FAIL, `SKIPPED(driver-invalid)` and
`SKIPPED(killed)` - so a consumer never KeyErrors on the row shape, and the
measured facets ride the driver-invalid SKIPPED branch the way saveParse's do.
`parsed` is `null` when the manifest was absent (the recorder is armed at launch
only for a spec that DECLARES the block, via `PARSEK_RENDER_MANIFEST=1`), `false`
on a torn or non-manifest text, `true` otherwise. The row ships REPORT-ONLY: it
moves a verdict only for a spec whose block declares `gating = true`, which no
committed spec does.

FOUR CONDITIONAL fields exist, all tied to "The unmet-mission tail" or "The unmet-step
stop" and all emitted only in the case each names, so a record from any other run is
byte-identical to the shape above:

- `driver.skippedTailSteps` -- the ordered rows the harness chose NOT to drive,
  `{ "id": "0004", "cmd": "EvaExit", "role": "world-mutating", "reason":
  "mission-unmet" }`. Recorded OUTSIDE `driver.steps` deliberately: a step the
  harness never sent is not an unmet step, so it must not drag `allExpectedMet`
  down or read as a seam verdict miss. Ids are index-derived, so a skipped row
  still points at the spec step it stands for and skipping never renumbers.
  `reason` is `mission-unmet` (the unmet-mission tail) or `step-unmet` (the unmet-step
  stop); a skipped mission step carries `"cmd": ""` and `"phase": "mission"`.
- `verifiers.unmetMissionTail` -- `{ "status": "SKIPPED", "reason":
  "mission-unmet", "skippedSteps": [...] }`, sitting next to the verifier rows it
  explains (on this path the analyzer is triage-only and every save-reading
  verifier is SKIPPED, because the produced save is deliberately incomplete).
- `verifiers.unmetStepTail` -- the unmet-step stop's row, `{ "status": "SKIPPED",
  "reason": "step-unmet", "stoppedAt": { "id", "cmd", "verdict", "msg", "subkind" },
  "skippedSteps": [...] }`. `stoppedAt` names the step whose miss ended the drive.
  The two skip rows never appear together.
- `driver.skipTailOnUnmetMission` -- present as `false` on the MIRROR case: an UNMET
  mission whose spec opted OUT, so the full tail was driven by policy. Named after the
  spec key a reader would go looking for. Without it that run's record is
  indistinguishable from one where the policy never applied (both carry no skip rows),
  and the opt-out would live only in the harness log.

### Coverage / flake ledger: `harness/coverage/coverage.{json,txt}`, `harness/coverage/flake.json`

Generated by `harness/coverage.py` from all specs + all `harness/results/*.json` +
the registry. `coverage.json`: for every registry `(dimension, value)`, the list
of covering scenario ids and the `lastGreenRunUtc` (newest result whose verdict is
PASS or EXPECTED-FAIL for a scenario that covers it), plus the uncovered list
(values with zero covering scenarios), the expected-fail table (`bugId ->
[scenarioId]` with each scenario's latest verdict), and a rollup. `coverage.txt`:
grep-friendly, one line per value:
`<D> <value> coveredBy=<n> lastGreen=<utc|never> [UNCOVERED|EXPECTED-FAIL:<bugId>]`.
`flake.json`: per `(scenarioId, driverStage)`, a rolling 7-day window of attempt
outcomes and the computed flake rate, with a `quarantined` bool set when the rate
exceeds 20% over the week (plan section 10).

**AMENDED 2026-08-04: scenario-agnostic environment INVALIDs leave the ledger
entirely.** An attempt whose INVALID subkind is in
`hlib.FLAKE_EXEMPT_INVALID_SUBKINDS` (`tooling-venv`, `instance-locked`,
`instance-busy`, and since 2026-10-06 the selection-start build refusal
`tooling-build`) is dropped from BOTH numerator and denominator. Each is an
environment or concurrency fault — a property of the MACHINE at that moment,
identical for whatever scenario happened to be selected, so it is never evidence
about the scenario. (Scenario-agnostic is the property that earns the exemption;
"costs nothing" is NOT, and would be false: `instance-locked` / `instance-busy`
are pre-boot preflight, but `tooling-venv` has two paths — the load-bearing
pre-launch ADMIT gate AND run.py's in-flight backstop, which re-reads the stamp
at the mission step and so can trip after a boot on a venv mutated post-ADMIT,
after boot + stage + mission-budget time is already spent. Do not restate this
set as "pre-boot only".) It leaves the DENOMINATOR too because keeping it there dilutes a genuine
rate — under-quarantining is the worse error, quarantine being the signal a human
acts on. MEASURED: `CL-3-refly-crew-tombstone` reached `rate=0.50
quarantined=true` off ONE `tooling-venv` INVALID in a fresh worktree whose
gitignored `missions/.venv` had never been bootstrapped. Because quarantine is
STICKY and human-only, that misattribution was permanent, and these faults arrive
in batches — run.py's own lock comment records a sibling taking the instance
mid-nightly leaving "every remaining scenario died non-retryable
INVALID(instance-locked)", i.e. one sibling could permanently quarantine the rest
of the suite. `spec-invalid` (that scenario's own spec) and `admission` (its
subkind is caller-supplied and can carry scenario-relevant detail) deliberately
still count, as does every retryable subkind and every KILLED — those ARE the
scenario being unstable, which is what quarantine exists to catch. Ledger entries
written before the `subkind` field shipped keep their old arithmetic. The
exemption cannot release an existing quarantine; unquarantining stays human-only.
Guarded by `FlakeEnvironmentExemptionTests` in `harness/lib/test_hlib.py`.

**ADDED 2026-07-25 (telemetry audit): `harness/coverage/duration.json`, and it is
COMMITTED.** Per scenario, `{n, p50, p95, last, lastVsP50, samples}` over PASS
results only (an INVALID that died on a budget or a KILLED reaped at the wall
bound measures the BOUND, not the scenario), with a Warn when `last > 1.5 * p50`
at 3+ samples (`hlib.duration_regressions`). It is the ONLY durable cross-run
duration history - `results/*.json`, `results/summary.txt` and every `*.log` are
gitignored - and the gap was not theoretical: the B12 spec header claimed B11
was the shorter run for four measured runs each while B11 read p50 1,317 s and
B12 read p50 627 s.

**REVISED 2026-07-26 (mutation review): the ledger is SAMPLE-BASED and the write
path MERGES.** `results/` is gitignored and per-checkout, so recomputing the
whole record from it and truncate-writing replaced the committed 24-entry file
with whatever this worktree happened to fly (observed live 2026-07-25), and even
a missing-scenarios-only merge downgraded a MEASURED scenario from `n=5` to a
per-checkout `n=1` - below `DURATION_MIN_SAMPLES`, which silently DISARMS the
regression warn. The pipeline is now:
`hlib.duration_samples(results)` -> `{scenarioId: {endedUtc: wallSeconds}}` ->
`hlib.merge_durations(committed, fresh)`, which unions the samples (bounded tail
`DURATION_SAMPLE_TAIL = 10`, one JSON line per sample) and recomputes
`n/p50/p95/last` over the union. `n` counts every sample ever contributed,
including ones aged out of the tail, so the warn's arming gate reflects real
history rather than the window size. THE LEDGER ONLY EVER ADVANCES: a sample
counts as NEW only when its `endedUtc` is strictly newer than every key the
committed tail holds, because a long-lived worktree's `results/` dir keeps the
samples that already aged OUT of the tail and re-adding them would double-count
on every run (25 real samples became n=41 after one more run in the first cut of
this fix). A summary-only entry (the pre-samples shape) has no watermark, so it
bootstraps with `n = max(prior_n, len(samples))` rather than a sum - a fresh
worktree then KEEPS the committed `n` (the warn stays armed, which is the point)
and a long-lived one does not double it. Both error directions here are
UNDER-counts, which can only make the warn more conservative. `endedUtc` keying
makes repeated merges over an accumulating results dir idempotent.
`hlib.compute_durations` is
retained as the no-prior one-shot form (`merge_durations({}, ...)`) for tests and
a first write; the live path never uses it. The write is tmp + `os.replace`, and
`run.read_duration_ledger` FAILS LOUD - an existing file that does not parse /
fails the schema gate / has no scenarios map logs an Error and SKIPS the
duration write for that run, because silently treating it as empty would reopen
the wipe in the recovery path. Malformed entries are dropped by the merge and
never flagged by the warn (the warn's log line formats `last`/`p50`/`p95`/`n`,
and the file is committed and hand-editable). Three per-run duration fields ride the
result record for the same reason: `missionWallSeconds` (the mission
subprocess's own span, read through the same schema gate as the verdict) so
`wallSeconds - missionWallSeconds` IS the harness overhead in one subtraction
(MEASURED stable at 40-67 s over 16 runs: KSP boot ~35 s + verifier chain ~10 s,
which is why the individual call sites are deliberately not instrumented), and
`attemptsWallSeconds` (the sum across retry attempts) with a per-scenario
`scenario cost attempts=N wallTotal=Xs terminal=Y` Info line.

Two optional fields, each written only when it has a value so every other record is byte-identical: a `driver.steps` seam row carries `msg` (the reply's `msg=` reason, percent-encoded as on the wire), and a terminal attempt-1 record whose retry was vetoed carries `retrySkipped: {rule, reason, stepId, verb, seamVerdict}` (see "Deterministic seam errors are not retried").

### Results layout decision (harness/results vs ../logs)

Two DISTINCT stores, deliberately not merged:

- **Durable machine record** -> `harness/results/<runId>.json` + a rolling
  `harness/results/summary.txt` (one line per run: the "one-line summary the next
  interactive or chat session reads", plan section 10 Runner). Small, textual,
  lives WITH the harness, safe to keep.
- **Heavy diagnostic snapshot** -> the EXISTING `collect-logs.py` convention.
  `collect-logs.py <scenarioId>` already gathers KSP.log, Player.log,
  `parsek-test-results.txt`, the save, and the log-validation output into a
  timestamped `../logs/<ts>_<label>/` folder (sibling of the repo, gitignored per
  `.claude/CLAUDE.md`). M-A5 REUSES it verbatim on any non-PASS run rather than
  re-implementing a gigabyte snapshot; the result JSON's `collectLogs.path` points
  at it. Rationale: `collect-logs.py` is the established, git-ignored home for bulk
  state; duplicating that into `harness/results/` would bloat the durable store
  and fight the existing convention.
- **The produced-save snapshot** -> `results/<runId>_save/`, and this one DOES
  live under `harness/results/` rather than in the collect-logs tree. It is not a
  diagnostic dump but the run's OWNED copy of its output, taken inside the
  machine lock so the harvest source cannot be rewritten (phase 10); a
  collect-logs snapshot runs only on non-PASS, and a PASS is precisely the run
  whose save a fixture is harvested from. Bounded by a per-scenario retention
  window rather than left to grow.
- **A lane on an operator-local fixture** keeps the files of its save that differ from
  the template, once, and each log once, gzipped (`harness/lib/slimrun.py`; rules and
  places in `harness/README.md`, "Flights on a local fixture are kept slim").

## Behavior

### Scenario selection

`run.py --select <expr>` chooses scenarios by id, tier, tag, or cadence. `--tier
daily` runs all daily specs; `--tag R14` runs every spec tagged R14; `--id X`
runs one; `--cadence` maps a cadence name to a tier set per plan section 10
(`per-pr` -> analyzer-on-fixtures only, no KSP; `daily` -> daily tier;
`nightly` -> daily + nightly + a regression-rotation slice; `weekly` -> all).
NO cadence resolves to the `pending-fixture` tier (integration item 4): a spec whose
fixture save is not committed yet is excluded from EVERY `--cadence` run so it cannot
INVALID(staging) terminally and self-quarantine a scenario that never ran; `--tier
pending-fixture` still selects it for an operator smoke run once the fixture lands.
The two ON-REQUEST tiers, `operator` and `longhaul` (`hlib.ON_REQUEST_TIERS`), are in
no cadence set either and fly only under an explicit `--tier` / `--id`; `longhaul`
holds the operator-class lanes whose `coverage/duration.json` p50 is at least 1,800 s
(owner ruling 2026-10-14), so a `--tier operator` request stays affordable.
Selection is pure (`hlib.select_scenarios(specs, expr)`), so the exact set a
cadence resolves to is unit-tested. Selected specs are validated
(`hlib.validate_spec`); any invalid spec is reported and SKIPPED with an
`INVALID-SPEC` result (it never launches KSP), so one broken spec cannot abort the
batch.

### Instance admission (before any launch)

For the scenario's `instanceProfile`, read
`<instanceDir>/GameData/Parsek/provision-manifest.json` and project + diff it
against the EXPECTED manifest, REUSING the M-A6 pure functions
(`provlib.project_admission`, `provlib.compare_manifest`). A nonempty diff, a
missing manifest, or a manifest with a `.provision-incomplete` marker beside it
means the instance is not the one the scenario assumes: the run is refused with a
verdict of `INVALID` (subkind `admission`), the field-level diff recorded, and NO
KSP process is launched. This is the plan section 9 admission gate; classifying
it INVALID (not PARSEK-FAIL) keeps an environment drift out of the Parsek-defect
triage bucket.

Expected-manifest construction (S11): the harness does NOT hand-author the
expected pins. It derives them exactly the way the provisioner authors the on-disk
manifest -- `provlib.project_admission` over (a) the committed `pins.toml`, (b) the
scenario's `instanceProfile` (which selects the profile's mod/setting set), and
(c) the CURRENT build's `Parsek.dll` hash computed with the SAME recipe the
provisioner uses to stamp `provision-manifest.json`. The consequence is a hard
POLICY: a Parsek rebuild changes the DLL hash, so after any rebuild the instance
must be re-provisioned (`provision.py DEPLOY`, which refreshes the manifest) BEFORE
the harness runs; otherwise admission correctly reds the run as drifted (the
deployed DLL no longer matches the current build). The harness does not silently
tolerate a stale DLL -- admission is the gate that catches "you rebuilt Parsek but
forgot to redeploy the automation instance".

Reference-DLL check (2026-10-25, todo HARNESS-MODDED-COMPAT-NEVER-PROVISIONED).
The shipped check compares an instance's deployed `Parsek.dll` with ITS OWN
manifest, which catches a post-provision clobber but not an instance nobody
re-provisions: `run.py` and `tools/tier_runner.py` never provision, and the MC
lanes on `modded-compat` flew a two-week-old build on 2026-10-12. `stock-minimal`
is the instance every routine provision targets, so its deployed DLL stands for
the current build (`hlib.REFERENCE_DLL_PROFILE`). For any other profile, `run.py`
hashes both deployed DLLs and `hlib.decide_reference_dll_drift` adds one diff entry
(`deployedParsekDll.sha256.vsReference`, expected = the reference hash) when they
differ; `hlib.admit_instance` then refuses it as subkind `drift`, terminal and
pre-boot, with a `Warn` "admit refused: ..." line and a result `note` naming
`hlib.provision_command_hint(profile)` (`cd harness && python
provision/provision.py --profile <profile>`), so `tier_runner` reads it as
NEEDS-PROVISION. Skipped, with one `Info` line, for the reference instance itself
and when either DLL is absent. It does not catch a reference instance that is
itself stale. A full run (`tools/tier_runner.py --tier full`, 2026-10-31) runs the
same admission for every install it will fly before the first lane
(`run.py --admit-only`), and with an explicit `--provision` provisions all of
them from one build, reference first (`harness/README.md` -> "The full run").

### Run lock (two-harness-race decision)

Before staging, the harness acquires a per-instance RUN lock at
`<instanceDir>/GameData/Parsek/.harness-run.lock` (pid + timestamp), reusing the
M-A6 pure `provlib.acquire_lock` predicate (no lock -> acquire; live foreign pid
-> refuse; dead pid -> reclaim). Decision on WHICH lock: the harness uses its OWN
run lock, distinct from BOTH the provisioner's `.provision.lock` AND the seam's
in-KSP `parsek-test-commands.lock`. Reasons:

- The provisioner lock only exists during provisioning and is removed on
  completion (M-A6 R12), so it cannot guard a later run.
- The seam lock is written by the KSP addon AFTER KSP boots (M-A2 lock grammar),
  which is far too late to stop a second harness from staging a fixture over the
  first run's save while the first is mid-flight. The staging step (a destructive
  `saves/` overwrite) must be fenced BEFORE launch.

So the harness run lock is the PRIMARY guard (acquired pre-stage, released at run
end or reclaimed if the holder pid is dead), and the seam lock remains the SECOND
line of defense inside KSP (the addon stands down on a live foreign pid).

**What the lock deliberately does NOT cover, and the phase that closes it.** The
lock serialises RUNS and is released when a run ENDS - which is exactly when the
produced save's useful life begins, since the save directory is the
`saveTemplate` LEAF and every scenario sharing that leaf shares it. The next
sibling run's staging `rmtree` destroys the finished run's output seconds later.
Extending the lock past run end is not the fix (it would hold the machine for as
long as a harvest might take, unbounded and unattended); OWNERSHIP is. Phase 10
copies the produced save into `results/<runId>_save/` while the lock is still
held, so every finished run owns its bytes and a harvest reads a directory
nothing else can rewrite. See `HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN`
and `harness/README.md` -> "The produced-save snapshot". Both use
the same tested `acquire_lock` logic. KSP itself can only run one instance safely,
so a live run lock plus KSP holding the instance files is the real mutual
exclusion; the lock file makes the refusal fast and explicit instead of a
mysterious file-in-use error.

Zombie-KSP preflight (S10): a dead harness (crashed, or killed at the OS level
without releasing its lock) can leave a live `KSP_x64.exe` still holding the
instance's files even though `.harness-run.lock` reads reclaimable. So AFTER
acquiring / reclaiming the run lock and BEFORE staging, the harness checks that no
process is running out of the instance directory, reusing the provisioner's EC-1
approach (`provlib`'s "is a KSP process bound to `<instanceDir>`" probe used by
provisioning to refuse deploy over a live game). If one is found, the run is
refused with `INVALID` (subkind `instance-busy`), NO staging (the destructive
`saves/` overwrite would corrupt the live game's files), and the diagnostic names
the offending pid. This is distinct from the lock refusal: the lock guards against
a live SIBLING HARNESS, the zombie preflight guards against an orphaned KSP the
lock bookkeeping already forgot.

**SUPERSEDED (twice).** The per-instance `.harness-run.lock` above was replaced
on 2026-08-02 by ONE machine lock, `<umbrella>/automation/.ksp-machine.lock`,
shared with the provisioner (the two per-instance locks could not see each
other), and on 2026-11-14 the machine lock gained per-instance SLOT locks under
it, below. The reasoning above (fence staging before launch; the seam lock is
the second line; ownership of the produced save, not a longer lock) still holds.
Live contract: `harness/README.md`, "The machine lock" and "Install slots".

### Install slots and parallel runs (AMENDED 2026-11-14)

Several KSP copies can now fly lanes at once on one PC (todo
PARALLEL-HARNESS-RUNS). Measured on the owner's PC: one copy takes about one CPU
core, about 4 GB of RAM working set (9.4 GB commit) and about 5 GB of VRAM; one,
two and three copies all ran at full speed, so the limits are RAM, then VRAM:
2 copies while the owner uses the PC, 3 when away, 4 does not fit.

**Slots.** A slot is one provisioned install copy: copy 1 of a profile is its
own `automation/<profile>`, copy k >= 2 is `automation/<profile>-<k>`, and the
slot name is the directory's basename. `harness/lib/slots.py` is the one
contract (names, kRPC ports, lock / launch-stamp / prefs-snapshot paths,
`same_instance_dir`, `exe_belongs_to_instance`, `launch_wait_seconds`,
`BOOT_FILE_STEP_MARKERS`);
`harness/lib/slotrun.py` holds run.py's decisions over it. Both are pure.

**Locks.** The machine lock stays the single PC-owner token: a serial `run.py`,
a `provision.py`, or the parallel runner. Every `run.py` also holds the slot
lock (`automation/.ksp-slot-<slot>.lock`, the same `machinelock` O_EXCL / lease
/ reclaim protocol) of each instance it flies, taken before that instance's
first lane and held to the end of the invocation; a serial run holds it beside
the machine lock. A `run.py --slot <s>` child of the parallel runner takes ONLY
its slot lock. `provision.py` refuses `EC-10` while any live slot lock exists.

**Slot mode (`run.py --slot <s>`).** The child flies only lanes of its slot's
profile (`INVALID(slot-profile-mismatch)` otherwise) in `automation/<s>`. Its
exemptions, each because a sibling child would race it: no machine lock; serial
verify (no `.verify-private` copies); no results prune sweeps; no run-index
append; no coverage / flake / duration refresh; the stop request is honoured
read-only and never cleared at selection start. The runner does each of those
once at its end (`run.py --sweep-results`, `run.py --refresh-coverage`, the
run-index append of every run id its children's reports name). A child also
accepts `--tests-prebuilt` (slot mode only: the runner built Parsek.Tests once)
and every run accepts `--report-json` (`parsek-run-report/1`, written at the
end, refusals included; `slotrun.build_run_report`).

**The runner token, re-checked at every attempt boundary.** The runner stamps
a random `token` into the machine-lock payload and gives each child
`PARSEK_HARNESS_RUNNER_TOKEN` and `PARSEK_HARNESS_RUNNER_PID`. The child runs
only while the lock carries that token, the payload pid (when present) is the
env pid, and that pid is alive (`slotrun.decide_runner_token`). It checks at
selection start and again at every attempt boundary, where a serial run
heartbeats the machine lock; a failed check stops the selection
`INVALID(runner-token)`, so a child never keeps flying beside a new owner after
its runner died. The same boundary refreshes the held slot locks; one no longer
ours stops the selection `INVALID(slot-locked)`.

**kRPC ports, stamped.** Ports are derived, never parsed: profile base
(stock-minimal 50000, stock-tree 50020, modded-compat 50040, modded-restock
50060, c1-career 50080, steam-mirror 50100, modded-realchute 50120, modded-parts 50140, modded-planets 50160, modded-sites 50180, modded-planes 50200, modded-rockets 50220, modded-bluedog 50240, modded-discovery 50300, modded-procedural 50320, modded-nertea 50340, modded-b9aero 50360, modded-stations 50380, modded-usi 50400, stock-nofixes 50420, modded-minor-planets 50440, modded-sterling 50460, modded-raidernick 50480, modded-terrain 50500, modded-strategia 50520, modded-starship 50540, modded-range 50560, modded-ferram 50580, modded-lights 50600, modded-background 50620, modded-wildblue 50800, modded-realplume 50640, modded-funding 50660, modded-rescale 50680, modded-cryo 50700, modded-avalanche 50720, modded-krash 50760, modded-kiu 50780, modded-seamless 50840, modded-buffalo 50820, modded-paint 50740, modded-pbr 50900, modded-scrapyard 50880, modded-jnsq 50860, modded-wheels 50940, modded-sunkworks 50920) + `2*(k-1)` for RPC, + 1 for the stream. Before EVERY launch, serial or slot, run.py writes the
golden kRPC settings with the instance's slot ports (`provlib.stamp_krpc_settings`,
the bytes provisioning stamps; written only when they differ) and passes the
same ports to the mission. It then refuses `INVALID(port-busy)` when either
port already accepts a TCP connection on 127.0.0.1: a mission would otherwise
drive whatever listens there, another copy's KSP included. An instance dir that
is not a slot name (a test's `--instance-dir`) keeps 50000/50001.

**kRPC documentation, hidden for the boot.** kRPC v0.5.4 looks up a doc string
for every procedure by walking its whole `KRPC*.xml` again, so its service scan
at the main menu took a mean 4.6 s of every boot (539 stock-minimal boots,
December 2026; the scan alone, on the pinned release under mono: 8.1 s with the
XML, 0.3 s without, the same 9 services). run.py renames `GameData/kRPC/KRPC*.xml`
to `*.xml.parked` right before the launch and back in the attempt's teardown
(`harness/lib/krpcdocs.py`); neither ever raises. They go back because VERIFY
inventories that folder: files a killed runner left parked are restored by the
next attempt's teardown or by the next provision's INSTALL.

**Process scoping.** The zombie preflight and the wait for a killed
predecessor stay COARSE in a serial run (any `KSP_x64.exe` refuses
`instance-busy`) and are PATH-SCOPED in a slot child: only a KSP whose exe
directory equals the child's instance dir counts (`slotrun.blocking_ksp_pid`,
KSP pids taken by name from a process snapshot, exe paths from
`QueryFullProcessImageNameW`; a KSP whose path cannot be read stays listed and
counts as busy, after up to 10 s of further probes, because a sibling's KSP that is
starting or exiting hides its path for a moment: `run._reprobe_unreadable_blocker`). Reference-DLL admission is keyed on the instance DIR (only the
reference dir itself is skipped), so copies admit against copy 1 of
stock-minimal exactly like the other profiles.

**Launch.** Every launch passes `-logFile <instance>/Player.log
-screen-fullscreen 0 -screen-width W -screen-height H` (W/H read back from the
instance settings.cfg after the lane's screen patch), so each install keeps its
own Player.log and a fullscreen value in the shared Unity prefs cannot win the
boot frames. In slot mode the launch is spaced: at least
`slots.DEFAULT_LAUNCH_SPACING_SECONDS` (15 s) after the previous KSP start on
the machine, read from `automation/.ksp-launch-stamp` under an O_EXCL mini-lock
(stale after 120 s; after 120 s of waiting the launch goes ahead without it, so
spacing never stalls a run). Retries pass through the same site. The window
step (`--window desktop|minimize|normal`, `--desktop-id`) sets
`PARSEK_AUTOMATION_DESKTOP_ID` and, when the foreground window at launch is not
a harness KSP (an exe under `<umbrella>/automation/`, compared by real path;
the owner's own KSP elsewhere counts as any other window),
`PARSEK_AUTOMATION_RETURN_FOREGROUND`; after boot it reads Parsek's
`window placement desktop=...` line and minimises the child's own windows
without activating them unless the line says `desktop=moved`
(`slotrun.decide_window_action`; the C# side is
`design-autotest-command-seam.md`, "Addon lifecycle").

**Unity screen prefs.** Every KSP on the PC shares ONE registry key for its
window prefs (`HKCU\Software\Squad\Kerbal Space Program`) and writes its own
mode back on quit. The machine-lock holder (serial run.py or the runner)
snapshots every `Screenmanager*` / `UnitySelectMonitor*` value into
`automation/.unity-prefs-snapshot.json` at its start and restores it after its
last KSP exited; the snapshot doubles as a crash marker restored by the next
start. Slot children never touch it. Pure half `harness/lib/unityprefs.py`,
shell `harness/tools/unity_prefs.py`; a failure is one Warn.

**INVALID subkinds.** `port-busy`, `runner-token`, `slot-locked`,
`slot-profile-mismatch`, `lease-invalid` and `lease-exclusive`
(`hlib.PARALLEL_RUN_INVALID_SUBKINDS`) are pre-boot refusals about the
machine: not retryable, and in `FLAKE_EXEMPT_INVALID_SUBKINDS`. So is
`disk-floor` (2026-12-02, every run mode): each attempt's preflight, after the
zombie check and before staging, refuses when the instance's disk has less free
space than `hlib.disk_floor_bytes` (15 GB, `PARSEK_HARNESS_DISK_FLOOR_GB`
overrides, `0` turns it off); an unreadable free space passes. `partner-lost`
(`hlib.PAIR_INVALID_SUBKINDS`, kept apart) is a paired lane's lost partner, also
terminal and flake-exempt ("Paired lanes" below).

#### Copy leases (AMENDED 2026-11-27)

A second way to share the PC, beside the parallel runner: one agent thread
(one worktree) LEASES one copy across many calls, so two threads fly at once.
The lease registry `automation/.ksp-lease-<slot>.json` (pure contract
`harness/lib/leases.py`, I/O `harness/provision/leaseio.py`, CLI
`harness/tools/ksp_lease.py`) carries a token, the owner, the worktree, a time
to live (no pid: a lease spans processes) and the DLL pin. Claims are written
under a momentary machine lock and capped (2, or 3 when the owner is away);
every machine owner checks the registry while holding the machine lock and
refuses on a live lease (`leaseio.acquire_machine`), so the two modes exclude
each other. `provision.py --lease` and `run.py --lease` take only the leased
copy's slot lock; the run admits against the lease's DLL pin instead of copy 1's
DLL, renews the lease at every attempt boundary, scopes the zombie probe and
spaces launches like a slot child, and refuses lanes that need the whole
machine (`lease-exclusive`). `campaign_runner.py --lease` flies a campaign ladder's
lanes one after another that way. Operator contract: `harness/README.md` "Copy
leases".

#### The parallel runner (`harness/tools/parallel_runner.py`)

A thin shell over the pure `harness/lib/parallel.py`; it runs one `run.py
--slot <s> --ids <lane> --tests-prebuilt --no-coverage --keep-stop-request
--report-json ...` child per lane, so verdicts, retries and verifiers stay
run.py's own. Subcommands `run`, `resume`, `set-slots`, `stop`, `status`; state
in `harness/results/parallel/<run>/` (`plan.json`, `control.json`,
`events.jsonl`, `runner.log`, `lanes/`, `summary.txt`).

- **Preconditions.** Every lane profile needs a provisioned slot, and every
  slot used must deploy the same `Parsek.dll` (sha256); either failure exits 2.
  The runner holds the machine lock for its whole run and heartbeats it from a
  thread; a held lock exits 3 with nothing started. Children run in a Windows
  Job Object with KILL_ON_JOB_CLOSE, so a dead runner takes them with it.
- **Dispatch.** Longest p50 first (`coverage/duration.json`, else the run
  index's median PASS wall, else 120 s). A lane starts on a free slot of its
  profile while fewer than `control.json` `slots` lanes run; the count is
  re-read before every start, so `set-slots` takes effect at the next start
  and never kills a running lane.
- **Dispatch gap.** After a start, no other lane starts for 15 s
  (`parallel.DISPATCH_GAP_SECONDS`, equal to `slots.DEFAULT_LAUNCH_SPACING_SECONDS`)
  while one runs, so the runner does not queue a child that would only wait on
  the machine-wide launch stamp. The gap is not a memory measure: a 45 s gap
  capped a 2026-11-14 daily run (lanes of 46-90 s) at one start per ~46 s, and
  the third slot never got a lane.
- **Memory guard.** Beyond the first running lane, the guard asks whether
  the machine keeps a floor after the new copy has fully loaded. For RAM and
  VRAM separately (`GlobalMemoryStatusEx`, `nvidia-smi`): projected =
  reading - remaining footprint of each booting copy - one full footprint for
  the new copy, and the lane is held while projected < `MIN_FREE_RAM_GB` /
  `MIN_FREE_VRAM_GB` (1.5 / 1.5). The footprint is `COPY_FOOTPRINT_RAM_GB`
  4.5 / `COPY_FOOTPRINT_VRAM_GB` 2.0 (measured on the owner's PC, 1280x720
  window: peak 4.25 GB RAM, about 1 GB VRAM per copy). A booting copy's
  remaining footprint ramps down linearly, `footprint * max(0, 1 - elapsed /
  parallel.BOOT_WINDOW_SECONDS)` with a 60 s window (boot measured 37 s alone,
  42-45 s beside others), because the reading already holds the part it has
  taken; a full reserve on top would count it twice. A reading that is not
  available is not a refusal, and at least one lane always runs. The reason
  shows the arithmetic (`free RAM 10.4 GB - booting 3.1 GB - new copy 4.5 GB
  = 2.8 GB < 1.5 GB`); a memory wait is logged once per change of the
  reading, the held resources or the running / booting counts. The runner
  re-reads memory after every start.
- **Waits are visible.** Every wait kind (dispatch gap, memory, slots,
  exclusive, slot busy, drain, stop) is logged once per change in `runner.log`
  and as a `wait` event in `events.jsonl`.
- **Exclusive lanes.** A lane that moves the OS cursor or takes the
  foreground (`[runtime] exclusive = true`, as LT-1 and GUI-7 declare; or a
  recognised step: `UiAction op=pointer`, any `focus=true`, `StockScreen
  act=hover`, a `RunTests` category in `parallel.POINTER_TEST_CATEGORIES`) is
  skipped by default and named in the summary; `--include-exclusive` flies
  such lanes last, alone, with `--window normal`.
- **Stop / resume.** `stop` (or `results/stop-request`) lets running lanes
  finish and starts nothing new; `resume` re-flies every planned lane without
  a settled line (tier_runner's settled predicate). A stop request already
  present when `run` or `resume` takes the machine lock is stale and removed
  with one line (tier_runner's and run.py's rule).
- **Exit codes.** run.py's selection rule: 0 when every planned lane ended PASS
  or EXPECTED-FAIL; 1 on any PARSEK-FAIL, INVALID, KILLED, XPASS, a lane whose
  child left no report, lanes left unflown without a stop, or a failed tests
  build; 2 for a refused selection or a provisioning problem; 3 for a held
  lock or a stop; 4 when the runner itself broke.

Live validation on the owner's PC is owed (todo PARALLEL-HARNESS-RUNS); status
lives in `autotest-status.md`.

#### Paired lanes (AMENDED 2026-11-17, multiplayer T-54)

Two lanes that must fly at once on two copies of one profile and share one
folder (a race lane's publisher and reader). Each half carries `[pair] group =
"<id>" role = "A" | "B"`; the pure rules are `hlib` "Paired lanes" and
`parallel` (`complete_pairs`, `order_lanes`, `_pair_decision`, `pair_guard`,
`remaining_lane_ids(partners=)`).

- **Spec rules** (`hlib.validate_pair_block`, `hlib.pair_problems`). Each half
  has at least one `barrier` step, `[retry] policy = "none"` (a retry would fly
  one half alone), no `exclusive = true`, unique barrier names and timeouts in
  1..3600 s under `runtime.budgetSeconds` (names compared ignoring case: they
  are file names on Windows). A group has exactly one A and one B,
  on the same profile and tier, with the same barrier names in the same order,
  and both or neither on `sharedFolder = "pair"`; two group ids that differ only
  in case are refused (one folder on Windows). A broken pair refuses the whole
  runner selection.
- **Selection and dispatch.** Selecting a half adds its partner. The pair is
  one unit in the order (its longer half's p50, A then B) and starts whole or
  not at all: two free slots of the profile inside `slots`, and the memory
  guard charging both copies (`memory_holds(new_copies=2)`; with nothing
  running the first half is the free first lane and the second is charged, so
  the runner reads memory before a pair starts from idle too). While it waits
  for slots, or for memory while a lane runs, no later lane starts. A pair held
  by memory with nothing running is passed over instead (nothing would free the
  memory): later lanes start in order, and when nothing else can start the run
  ends (DONE) with the pair pending, naming the pair and the memory arithmetic;
  no dispatch line is written for it. The idle judgement needs a reading
  taken with nothing running and at least `IDLE_SETTLE_SECONDS` after the last
  lane of the invocation ended (`parallel.idle_reading_settled`, fed the
  reading's epoch and the last reap epoch): the runner clears its memory cache
  at every start and every reap, and a just-exited game may not have released
  its memory yet. Before such a reading the pair keeps the dispatch (a
  `memory` wait); the runner re-reads as soon as the settle has passed, so the
  wait is bounded by the settle plus one poll. A reading older than the last
  start never admits a further start (`reading_predates_start`). A profile with fewer than two provisioned copies refuses the run
  (exit 2); with `slots` below 2 the pair never starts and the run ends red with
  lanes left unflown.
- **Folders.** At dispatch, under the machine lock, the runner wipes and makes
  the shared folder `<umbrella>/automation/rs/<run>/<group>/` and the barrier
  folder `results/parallel/<run>/pairs/<group>/` (never through a link) and
  passes both to the two children (`run.py --slot <s> --pair-shared <dir>
  --pair-dir <dir>`). The child refuses any other path or a link on the way
  (`hlib.pair_child_refusal`, which folds the spec's group id with the same
  `os.path.normcase` the paths went through, so Windows' lower-cased paths match
  an upper-case group) and never wipes the shared folder. Barrier files
  never live in the shared folder. No new lock: the machine lock covers the
  wipe, and each child holds only its slot lock.
- **Barrier.** The child writes `<name>.<role>.arrived` and polls for its
  partner's (`run.wait_at_barrier`, `hlib.barrier_decision`): met when the
  partner arrived (an arrival wins over an ended marker) and has not given this
  barrier up, lost when the partner wrote `<name>.<role>.gaveup` (it gave the
  barrier up; its arrival file stays behind), wrote `<role>.ended` (its drive is
  over, it skipped a barrier, or the runner wrote it when the child exited) or
  the timeout passed. A half that loses a barrier writes its own `.gaveup`.
- **Verdict.** A lost partner is the terminal `INVALID(partner-lost)`, not
  retried and flake-exempt (`hlib.PAIR_INVALID_SUBKINDS`, kept apart from the
  machine refusals in `PARALLEL_RUN_INVALID_SUBKINDS`). A paired lane flown
  without `--pair-dir` (a serial run) is refused pre-boot with the same
  subkind. The runner's backstop `parallel.pair_guard` rewrites a green half to
  `INVALID` when its partner left no verdict (no report, NOT-RUN, or no line),
  so no pair reads PASS unless both halves flew. `resume` re-flies both halves
  when either is unsettled, unless one already settled red. Before spawning a
  pair the runner writes a NOT-RUN `pair-dispatched` line for both halves to
  `summary.txt`, so after a runner death between the two reports the
  unreported half reads pending (the run red, lanes left unflown), never an
  earlier flight's PASS. Such a line is pending but neither a verdict nor red
  (`parallel.is_pair_dispatch_marker`): `tally` and `status` count it as pending
  only, and a stop honoured by both halves before they flew reads STOPPED.

### Fixture staging

With the lock held: (1) remove any prior `saves/<runSaveName>/` in the instance;
(2) copy the fixture `saveTemplate` directory into `saves/<runSaveName>/`;
(3) if `injectedRecordings == "all-synthetic"`, inject via `inject-recordings.ps1`
invoked against THIS instance -- `KSPDIR=<instanceDir> pwsh
scripts/inject-recordings.ps1 -SaveName <runSaveName>` -- so the target save is the
one just staged and matches the driver's `LoadGame` name= arg; injection happens
with recording OFF by construction (it writes committed recordings directly, never
a live recorder, plan 3.3); (4) stage any `craft` files into `Ships/`;
(5) DELETE / rotate any stale `<instanceDir>/parsek-test-results.txt` left by a
prior run, so this attempt's results parse cannot read a previous run's rows
(the in-game runner appends/overwrites this file at batch end; a leftover from an
earlier attempt would otherwise contaminate the verifier). Staging also clears the
instance's Mission Rewatch return points (`GameData/Parsek/PluginData/Rewatch/`, so a
lane killed mid-rewatch cannot have the next boot's recovery restore its folder over the
next lane's save) and removes any set-aside boot log (`KSP.boot<N>.log` /
`Player.boot<N>.log`) a two-boot lane killed between its boots left (see "Two-boot
lanes"). Staging never touches the dev install (only the automation instance) and never
runs KSP.

### KSP launch and env

Spawn `<instanceDir>/KSP_x64.exe` (the exe path read from the provision manifest's
`instanceDir`, resolved against the umbrella root) as a child process, with a
per-run env:

- `PARSEK_TEST_COMMANDS=1` always (arms the M-A2 addon; the channel files sit at
  the instance's KSP root).
- If the spec has an `[driver.autorun]` block: `PARSEK_AUTORUN_TESTS=<tests>`,
  when `exit=true` `PARSEK_AUTORUN_EXIT=1`, and when `isolated=true`
  `PARSEK_AUTORUN_ISOLATED=1` (the M-A3 hooks; the isolated arm is R5). A spec
  driving its batch through a `RunTests` STEP instead carries the flag as a wire arg
  on that step (`isolated="true"`) and sets no env var; validate_spec forbids
  declaring both a step and an autorun block, so exactly one of the two applies.
- `PARSEK_ANALYZER_BASELINE_MODE` is NEVER set at KSP launch (it is an analyzer
  env var, consumed by a later `dotnet test`, not by KSP; setting it here would be
  meaningless and confusing).
- Tracing flags (`mapRenderTracing`, `ledgerTracing`) are pinned via seam
  `SetSetting` steps in the driver, not env, so a scenario that needs the anomaly
  sweep to have data turns them on deliberately.

The harness records the child PID and the whole process TREE (KSP spawns a
launcher on Windows) so the budget watchdog can kill the tree, not just the parent
(edge case: a killed launcher orphaning KSP).

### Instance targeting for reused scripts (S5)

Every DEV script the harness reuses defaults to the DEVELOPER install, never the
automation instance -- so the harness must target each one at `<instanceDir>`
EXPLICITLY on every invocation, and a bare call is a bug that would read/write the
wrong game:

- `inject-recordings.ps1` (staging step 3): `KSPDIR=<instanceDir>` env +
  `-SaveName <runSaveName>` (as above), so it injects into the staged instance
  save, not the dev save.
- `validate-ksp-log.ps1` (verifier 4): `-LogPath <instanceDir>/KSP.log` (the
  script defaults to the dev `Kerbal Space Program/KSP.log`), plus `-KilledRun`
  and/or the recording-rules suppression when the harness selects those modes
  (below).
- `analyze-recordings.ps1` (verifier 3): `-SaveDir <producedSave>` pointed at the
  instance's `saves/<runSaveName>/`, plus the harness-passed `-FreshSaveGate`.
- `collect-logs.py` (on non-PASS): invoked with `--save <runSaveName>` and its
  KSP-root argument resolved to `<instanceDir>`, so the snapshot gathers the
  instance's KSP.log / save / results, not the dev install's.

The harness NEVER lets one of these run against the dev `Kerbal Space Program/`;
the instance path comes from the admitted provision manifest's `instanceDir`.

### Driving the seam

The harness writes command lines to `<kspRoot>/parsek-test-commands.txt` and tails
`<kspRoot>/parsek-test-responses.txt`, exactly the M-A2 channel grammar. It
assigns monotonic-across-run ids (so the seam's at-most-once journal is stable) and
TRUNCATES the four channel files at run start (M-A2 Backward Compatibility
cross-run reuse: monotonic ids + truncate). It appends the driver's `steps` in
order (the seam is strict FIFO; the harness lets the seam serialize), and after
each append polls the response file for a terminal line for that id.

Boot handshake: the FIRST step is expected to be `LoadGame` (the boot channel; the
addon arms at process start and executes `LoadGame` at MAINMENU). The harness waits
for the `LoadGame` response up to that command's budget (default 300s). Until any
response line at all appears, the harness is in the BOOT-WAIT state, watched by a
boot budget: if the KSP process EXITS during boot-wait with no response line, that
is a boot crash (edge cases below); if the boot budget elapses with KSP still alive
and no response, the watchdog kills the tree -> KILLED.

Boot-stall watchdog (H69 2026-10-12, todo HARNESS-BOOT-HANG-KILLED-BUDGET; main-menu
phase 2026-10-25, todo VB-1-KSP-HANG-AT-MAIN-MENU): inside BOOT-WAIT, `run.py`'s
`BootWatch` tails THIS launch's KSP.log until the seam has acknowledged the first
command - `hlib.BOOT_READY_MARKER` (`Scene Change : From LOADING to MAINMENU`) AND
the seam's receipt `hlib.SEAM_RECEIPT_MARKER` (`[TestCommands] recv id=`), or any
seam response line - and is then latched off for the attempt (`hlib.boot_watch_phase`:
boot, menu, off). Before MAINMENU, `hlib.decide_boot_stall` calls the boot stalled when
the log has not grown for `BOOT_STALL_NO_GROWTH_SECONDS` (90 s; rule `no-growth`)
or the marker has not appeared within `BOOT_MAINMENU_DEADLINE_SECONDS` (240 s from
launch; rule `no-mainmenu`). Between MAINMENU and the receipt only the no-growth
rule applies, as rule `no-seam-receipt` (VB-1 2026-10-09: KSP.log ended 0.5 s after
MAINMENU with no receipt, and the run sat out the 660 s LoadGame wait as a
non-retried KILLED). The seam reads its command file only outside LOADING, so on a
healthy boot the receipt follows MAINMENU within a second (0.65 s on a collected
real log). The watchdog stops at the receipt, not at the response: after it the
seam owns the command (its deferral budget and terminal verdicts), and a LoadGame
may sit in a quiet deferral. On a stall the tree is killed through the same
`kill_tree` as the budget kill and the attempt is `INVALID(boot-hang)`, retryable
(edge 2a). The previous run's KSP.log is still on disk at launch: its `(size,
mtime)` is taken before the launch and `hlib.boot_log_scan_start` reads nothing
until the file changes, then only this boot's bytes, so a stale MAINMENU line
cannot disarm the watchdog. After the kill (and after the two `drive_seam` budget
kills) `run._wait_for_killed_exit` polls `poll_exit` for up to
`KILL_EXIT_WAIT_SECONDS` (30 s), logging the exit or a Warn on the bound: `taskkill
/F` returns before the process is gone, and attempt 2's zombie preflight would
refuse a still-dying KSP as terminal INVALID(instance-busy). Thresholds (115 archived automation boots,
2026-10-12): MAINMENU at 23.6 s min / 23.8 s median / 24.5 s p90 / 42.1 s max
after the first log line, largest gap between two boot log lines 5.6 s; KSP.log is
line-flushed. The H69 boot cost 660 s and no retry; the same hang now costs about
93 s (its log went silent 3 s after launch) and one retry, and at most 240 s for a boot that keeps
logging without reaching MAINMENU. A boot crash (exit) outranks it; the run budget
still applies.

Evidence before the kill (2027-01-01, todo FREEZE-ON-LOAD-ONCE): every kill of a game that outlived a
budget or stalled its boot first goes through `_evidence_before_kill` -> `Runtime.capture_hang` ->
`tools/hang_dump.py`. A game whose KSP.log and Player.log were silent for 60 s leaves the stacks of every
thread, with the mods' functions named, in `<umbrella>/logs/dumps/`; a game that still logs is killed at
once. Report-only: `driver.hangEvidence` names the folder, no verdict reads it, and a failure of the tool is
one Warn. Contract: `harness/README.md`, "A game that stands still".

Self-exit precedence (S6): "KSP exited on its own" (a process exit the harness did
NOT cause by a watchdog kill) classifies by WHERE the run was, and the two cases do
not overlap:

- **Boot-phase self-exit** -- the process exits while still in BOOT-WAIT (no seam
  handshake yet, zero response lines). The seam never armed, so the game died
  before it could do anything Parsek-specific: -> `INVALID` (subkind boot-crash),
  retry once. A boot crash is an environment/tooling event, not a Parsek defect.
- **Post-boot self-exit with a pending step** -- the process exits AFTER the boot
  handshake succeeded but while a driver step is still awaiting its terminal
  response (i.e. KSP got past `LoadGame` then died mid-batch, not via the driver's
  `FlushAndQuit` / `autorun.exit`). The batch aborted without finishing: ->
  `PARSEK-FAIL` (subkind batch-crashed), NOT retried (an in-batch crash is a real
  finding, and re-running it just burns another boot). A CLEAN post-boot exit --
  all required steps met, then the QUIT owner fired -- is the normal PASS path, not
  a self-exit.

Because the harness never restarts KSP mid-run, it never observes the seam's
at-most-once `INTERRUPTED` verdict (that verdict only surfaces on a seam RESTART
reading its own journal). `INTERRUPTED` is therefore unreachable in v1; the
self-exit precedence above is the complete account of an unexpected KSP death.

Response evaluation is pure (`hlib.evaluate_response_stream(response_lines,
expected_steps)`): parse each `id=.. cmd=.. verdict=..` line, DEDUPE by id keeping
the FIRST terminal line (M-A2 crash-recovery rewrites re-emit a byte-equivalent
line; first-wins matches the seam's own orchestrator contract), and for each
expected step compare the observed verdict against `expect`. A step whose observed
verdict does not equal its `expect` marks the driver stage failed at that step.
Two step keys widen that. `okWhenOff = true` on a `PartAction button=stopconverter` step
also takes the refusal `partaction-event-unavailable`: the converter is off already, which
is what the step is for (MINE-9). `okWhenWatched = true` on a `FarWatch op=start via=...` step
also takes the refusal `button-entry-refused:already-watching`, because the ship the
step asks for is watched then (a watch goes on by itself into the ship's next
recording). The loop lane tool writes it on the presses of a rewatch. Leave it off
where the lane has to notice that a watch did not end.

### Runtime handles: payload capture and `${step.field}` substitution (R10)

Before R10 the harness read a response line for its verdict only and substituted exactly
one spec-side token, `${runSave}`. Every seam verb that addresses a live object therefore
took an id the author had to bake into the TOML, and a live id is a runtime `Guid` or a
launch-assigned pid. R10 adds the one missing data path, runtime -> spec, in three
pieces: (a) a per-run CAPTURE STORE of response payloads with a `${step.field}` reference
grammar substituted into later step lines and into `[driver.missionParams]`; (b) the
mission library's runtime-computed seam args, so a machine INSIDE a live flight can list
a handle and act on it; (c) the seam's `ListHandles` verb
(`design-autotest-command-seam.md`, "#### ListHandles"), the enumeration those references
read. Every decision is pure in `hlib` / `mlib`; `run.py` and `mission_runner.py` do only
the file I/O around it.

Amendment (watch lanes, 2026-11-22): a reference may carry a numeric offset,
`${ref.field+N}` / `${ref.field-N}` (`N` a decimal), added to the captured value at
substitution time (`hlib.substitute_handle_refs`; written back as `repr(float)`). A
non-numeric field with an offset is unresolved (`no-such-field`). The watch lanes use it to
land 5 s after `StartLoopPlayback`'s captured `relaunchUt`.

**The capture store.** After a step's FIRST terminal response line (the first-wins rule
above) with `verdict=OK`, every payload field except the four envelope keys `id`, `cmd`,
`verdict`, `seq` is percent-DECODED (`hlib.percent_decode`, the inverse of run.py's
`encode_value`) and stored under the step's harness id (`0002`) and, when the step
declares one, its `label`. `ut` and `msg` are captured like any other key (a `${x.ut}`
is a legitimate `TimeJump` input). A non-OK step captures NOTHING: a refusal's payload is
diagnostic, not a handle source, and a reference to it is unresolvable by definition.
The store is per attempt (a retry starts empty) and is a local of `drive_seam`;
`DriveResult` carries only the per-step rows and the unresolved-handle record, and the
result record carries what was captured (below).

**The reference grammar.** `${<ref>.<field>}` where `<ref>` is a step `label`
(`[A-Za-z][A-Za-z0-9_-]*`, unique per spec, not `runSave`) or a harness step id
(`0001`..), and `<field>` is `[A-Za-z0-9_]+`. References may appear anywhere inside a
string arg value, several per value, whole or partial; `${runSave}` keeps its own
meaning, is the only dot-less form, and is legal ONLY as a whole value (run.py
substitutes it by whole-value equality, so an embedded `pre-${runSave}` would reach the
wire as a literal - `find_malformed_handle_tokens` names it as a fault instead). A step declares a label with a top-level `label`
key (`{ cmd = "ListHandles", label = "handles", args = { kind = "rewindpoints" } }`);
labels are preferred over numeric ids because step ids are index-derived and an inserted
step renumbers every later one. Substituted values are re-encoded by `encode_value` on
write, so an id round-trips byte-exact and a value with spaces is safe.

**Failure semantics: never a literal on the wire.** An unresolved reference is resolved
in two tiers and neither passes the `${...}` text through:

1. STATIC (`hlib.validate_spec`, before any launch -> `INVALID(spec-invalid)`): a
   malformed token (unclosed, empty, a dot-less form other than `${runSave}`), a `<ref>`
   naming no step label / id in this spec, a forward or self reference (the referenced
   step must be an EARLIER seam step - a mission step has no seam payload), a reference
   to a step whose `expect` is not `OK`, a duplicate or ill-formed `label`, and a
   `label` on a mission step. These are the faults a TOML author can make and every one
   is a boot saved.
2. RUNTIME (`drive_seam`, at the step): `hlib.substitute_step_args` returns the
   unresolved reference with a `kind`. Either way the step line is NOT written, the KSP
   process tree is brought down (the same kill path the budget watchdog uses, but
   recorded under the driver stage, not as `KILLED`), and the step row plus
   `verifiers.unresolvedHandle` record the failing reference, reason and kind. The
   driver-stage SUBKIND depends on the kind:
   - `no-such-field` - the referenced step answered OK but its payload has no such
     field: `INVALID(driver-unresolved-handle)`, NON-retryable (a second boot cannot
     grow a field the verb does not emit).
   - `no-payload` - the referenced step never answered OK (refused, timed out, or was
     skipped on an unmet tail): the consumer is unresolvable as a CONSEQUENCE, so the
     stage keeps the mapping `_stage_subkind_for` gives the FIRST unmet step (the
     refusal's own subkind, retryable by its own rule), never the consequence's.

**Observability.** `drive_seam` logs one `Drive` line per NON-EMPTY capture
(`captured id=<id> label=<l> fields=<k1,k2,...>`; every real seam OK reply carries at
least `ut`, so live logs show one per step, while a payload-less fake reply logs none)
and one per substitution (`substituted id=<id> arg=<k> ref=${...} value=<v>`), and the
result record's driver step rows gain three OPTIONAL keys, `captured` (the decoded field
map), `substitutions` (a list of `{arg, ref, value}`) and `unresolvedHandle`, present
only when non-empty so every pre-R10 record stays byte-identical
(`test_a_step_that_captures_and_substitutes_nothing_keeps_its_old_row`). The mission
step's row carries `paramSubstitutions` under the same rule. A run's proof that the id
it acted on IS the id it listed is therefore mechanical: the `substituted ... value=` line
against the response channel's own `id=<id> cmd=ListHandles verdict=OK ... rp0=<id>`
line (`parsek-test-responses.txt`, collected with the run; the KSP.log `exec id=<id>
verdict=OK` line carries NO payload) and the consumer verb's log (`invokerewind start
rp=<id>` and `StartInvoke: ... rp=<id>` for the first consumer).

**The mission bridge, both directions.** Harness -> mission: string values in
`[driver.missionParams]` are substituted from the capture store immediately before
`spawn_mission`, under the same two tiers (a static fault is spec-invalid; a runtime
miss is `driver-unresolved-handle` before the spawn). Mission -> handle: `mission_runner`
already runs an arbitrary verb with args and reads the payload back
(`_perform_seam_command`, `TelemetrySnapshot.seam_command_payload`), which is the
generalization the R10 entry asked for; `_perform_seam_commit` is left byte-identical
because five lanes are live-proven on it. What R10 adds on that side is the RUNTIME-
COMPUTED half: `mlib.seam_handle_from_payload` (a tag-gated, fail-closed field read) and
the R1 machine's RESOLVE phase - when `rewindPointId` is absent from the mission params,
R1 issues `ListHandles kind=rewindpoints`, selects `rp<count-1>` (the newest) or `rp0`
per its `rewindPointSelect` param, and folds the read id into the `InvokeRewind` args it
was previously handed statically. With `rewindPointId` set, R1's emitted actions are
byte-identical to before.

**Fake-KSP coverage.** `_fake_ksp` answers `ListHandles` with a fixed one-member
enumeration and echoes `rp=` on `InvokeRewind`; `test_run_smoke` drives a captured field
onto the wire and asserts the command line carries the listed id, drives an unknown
field to `INVALID(driver-unresolved-handle)` with no later step written, and drives an
unknown label to `INVALID(spec-invalid)` with zero boots.

### The unmet-mission tail

On a `kind = "autopilot"` driver the mission-kind step is a handoff: run.py flies
the mission, then resumes the seam. When the mission step is MET the whole tail
runs, unchanged. When it comes back UNMET, run.py drives the CLEANUP tail steps
ONLY and skips the rest.

**Why this rule exists.** The original M-B1 contract drove the remaining seam steps
regardless of the mission outcome, which was sound while every post-mission tail was
`StopRecording` / `CommitTree` / `FlushAndQuit`. `EVA-4-atmo-chute` was the first
spec whose tail contained IRREVERSIBLE IN-WORLD actions, and on its first live
flight (2026-07-24) the consequence showed up exactly as the rule now forbids: the
mission ASSERT-FAILed with `eva-window-missed` (the pod was descending at -295 m/s,
never inside the EVA envelope), the harness drove the tail anyway, and a kerbal was
EVA'd out of a pod at terminal velocity 356 m above the ground. He survived on
canopy-jerk luck, and `StopRecording` + `CommitTree` then committed the resulting
junk tree. An unmet mission is precisely the statement "the flight never reached the
state the tail assumes"; driving the tail on that evidence is unsound.

**The classification.** Each implemented seam verb carries a TAIL ROLE in
`hlib.SEAM_VERB_TAIL_ROLE`, alongside the other per-verb tables
(`IMPLEMENTED_SEAM_VERBS`, `DEFERRED_SEAM_VERBS`,
`DISPATCH_DEFERRAL_BUDGET_SECONDS`):

| Role | Meaning | Verbs |
|---|---|---|
| `cleanup` | teardown that MUST always run so the harness can collect and exit cleanly | `StopRecording`, `FlushAndQuit` |
| `inert` | observation / annotation only; reads state or stamps the log | `RecordingState`, `MissionMark` |
| `world-mutating` | changes game / world / durable state: an in-world action, a career or ledger mutation, a save write, or a persisted setting | everything else |

The unmet tail runs `cleanup` only. `inert` verbs are skipped not because they are
dangerous but because their observation is worthless on a run that is already
terminally INVALID. An UNKNOWN verb resolves to `world-mutating`: an unclassified
verb is presumed to do something, so it is skipped rather than driven blind. A unit
cell asserts the table is TOTAL over `IMPLEMENTED_SEAM_VERBS`, so promoting a verb
from RESERVED (or adding one) forces an explicit role decision instead of inheriting
a default silently.

**Why exactly those two are cleanup.** `FlushAndQuit` is the QUIT owner: skipping it
would leave KSP alive until the step-wait / run-budget watchdog kills the tree, and
KILLED outranks driver-INVALID in `classify_verdict`, so the mission's own subkind
would be MASKED and the attempt would stop being retryable. `StopRecording` is the
recorder's own teardown: it closes the recording so the recorder flushes instead of
being torn down mid-sample by the quit, and so the collected KSP.log's recording
markers pair. Two honest scope limits on that second half. First, the run's own
logValidate verifier is already SKIPPED on driver-invalid, so it is artifact honesty
rather than verdict correctness. Second, **`EVA-4` is today the only scenario that can
ever reach this role**: six specs carry a `StopRecording` step (`EVA-1`/`EVA-2`/`EVA-3`,
`S0.5`, `S0.6`, `EVA-4`), but the first five are `kind = "seam"` with no mission step so
they never take the unmet-tail path at all, and every other autopilot scenario
(`B1`/`B2`/`B4`/`B5`/`B6`/`B7`, `BDOCK-1`, the three FORGE specs) has no `StopRecording`
step, so on their unmet runs the recorder is live at quit either way. `StopRecording` is
cleanup because it is teardown that costs nothing and performs no in-world action, not
because the suite currently leans on it.

**Why `CommitTree` is NOT cleanup.** It is the one call with a real argument on both
sides, and it lands on world-mutating:

- Committing writes the failed attempt's junk tree into the durable committed set and
  applies its resource deltas to the career, so the collected save of a failed
  attempt carries a branch and a landing the flight never legitimately produced.
- Skipping it cannot cost the run a verdict. An unmet mission is already a
  driver-INVALID at `classify_verdict`'s "driver stage failed" branch, which precedes
  EVERY save-reading verifier in that precedence chain: on that path the analyzer runs
  triage-only (non-verdict), logValidate /
  testResults / anomalySweep / expectations are SKIPPED on `not driver_valid`, and
  the ledger oracle is SKIPPED with reason `driver-invalid`. Whether or not the tree
  was committed, nothing reads the save as ground truth. The "the analyzer would
  then report on an uncommitted tree" worry does not arise: it never reports
  verdict-driving findings on this path at all.
- `verifiers.unmetMissionTail` records the skip next to those SKIPPED rows, so a
  reader of the result JSON does not have to reconstruct why the save is thin.

`DiscardTree` lands world-mutating for a related reason: discarding would destroy the
exact recorded data the collect-logs snapshot exists to preserve.

`SaveGame` lands world-mutating because an explicit persist is not teardown, but with
an explicit non-claim: skipping it does NOT protect the FORGE fixture path.
`FlushAndQuit` itself forces `GamePersistence.SaveGame("persistent",
HighLogic.SaveFolder, OVERWRITE)`, the SAME slot all three FORGE specs' `SaveGame`
step targets, so a half-forged state reaches disk either way. Guarding the mint
belongs to the harvest tool (`harvest_bdock_station.py --expect-situation`), which
neither pad forge currently passes; that is tracked as its own item rather than
papered over here.

**What it buys.** No in-world action a scenario's own design says cannot happen; no
per-verb deferral budget burned on a dead attempt (EVA-4's tail alone is `EvaExit`
120s + `EvaChuteDeploy` 420s, doubled under retry-once); and a collected save / log
that carries only what the flight actually did, so the written record of a failed
run cannot be contradicted by its own artifacts.

**Scope and opt-out.** Only the UNMET path changes. A MISSION-OK run drives the full
tail exactly as before (all eleven autopilot scenarios: `B1`/`B2`/`B4`/`B5`/`B6`/`B7`,
`BDOCK-1`, `EVA-4`, and the three FORGE specs),
and a seam-only driver has no mission step, so `S0.5`/`S0.6`/`S1.4`/`S1.5`/`S4.1`,
`H5`/`H6`, `B10`, the L1 six-pack and `EVA-1`/`EVA-2`/`EVA-3` are untouched. A spec
can set `[driver].skipTailOnUnmetMission = false` to restore the legacy behaviour;
the flag defaults to the safe `true`, must be a bool (a string is a validation
error), and warns as inert on a seam-kind driver. The decision itself is pure:
`hlib.plan_unmet_mission_tail(steps, mission_index, skip_tail)` returns the per-step
disposition, the run / skip index sets, and a log-ready summary; run.py's only job is
to consult it and to log every skip.

### The unmet-step stop

The same cleanup-only tail follows a SEAM step whose verdict misses its `expect` when
that miss already makes the attempt a driver-stage INVALID. run.py asks
`missionverify.drive_stop_subkind` after each unmet step; it runs
`compose_driver_validity` over the steps driven so far, so the stop rule and the
verdict rule are one function. On a non-empty answer run.py plans the rest with
`hlib.plan_unmet_step_tail` (cleanup verbs run, everything else is skipped, a later
mission step included), records the skips with reason `step-unmet` and the
`verifiers.unmetStepTail` row, and goes straight on to `FlushAndQuit`.

**Why.** IR-2 (2026-10-24 `_0934` / `_0946_a2`): `LaunchFromEditor` came back
REJECTED and the harness drove the remaining 20 steps from the editor. Every
scene-gated verb deferred to its own timeout, about 711 s per attempt, and
`retry = "once"` flew the same refusal again: 1423 s for a verdict known at step 11.

**Why stopping cannot change a verdict.** For a fixed driven prefix no later step
can make the stage valid again or change its subkind: on a seam-only driver and
before the mission the first unmet step owns the subkind; after a MET mission the
first unmet outcome step's driver fault, or the first unmet post-mission step's
recognised refusal, owns it, and both are fixed once driven. The driver-INVALID
branch of `classify_verdict` already outranks every save-reading verifier and the
mission-outcome row. What the stop gives up is a crash or a watchdog kill the
cascade might have produced later, and either would only have masked the cause.

**What does NOT stop.** A post-mission miss that leaves the stage valid keeps
driving: a flight-outcome ERROR on an outcome verb (which reds
`PARSEK-FAIL(mission-outcome)` and whose save the verifiers still read) and a
recording verb's own ERROR (which reds `PARSEK-FAIL(unmet-step)` if nothing richer
does). A recording verb's TIMEOUT or unanswered step stops the drive like a refusal. An
UNMET mission keeps its own tail policy, including the `skipTailOnUnmetMission`
opt-out. A step that expects a refusal (`expect = "REJECTED"`) and gets it is met.
There is no spec opt-out for the stop.

**Retry.** Unchanged: the stop shortens each attempt to the refused step and the
cleanup quit, and `hlib.decide_retry`'s closed deterministic-reason veto still
decides whether the second attempt flies. A REJECTED gate refusal is not vetoed
wholesale, because most gate reasons read live state a load race can change.

### Budget enforcement and the kill

A single wall-clock watchdog runs for `runtime.budgetSeconds` from launch. Per-step
budgets (the seam's own `RunTests` / `LoadGame` deferral budgets, or a spec
`budget` override) bound how long the harness waits for one response; the run
budget bounds the whole attempt. On EITHER a per-step budget expiry with no
response OR the run budget expiring, the harness KILLS the KSP process tree
(Windows: taskkill /T on the recorded root pid) and classifies the attempt KILLED.
The kill is unconditional and hard; the harness does not try to "ask nicely" first,
because a wedged KSP is by definition not responding to the seam. The plan's
killed-run log-validation mode (below) covers the truncated log a kill produces.

Seam-budget wiring (S8): the M-A2 seam applies its OWN fallback deferral ceiling of
600s to a deferred command (a `RunTests` / `LoadGame` that parks at the seam head
waiting for a scene) before it self-emits a `TIMEOUT`. Two v1 constraints keep the
harness watchdog and the seam ceiling from fighting:

- Spec validation REJECTS any `RunTests` (or other deferred-step) `budget > 540`
  seconds -- 60s below the seam's 600s fallback ceiling -- so the spec can never
  ask the harness to out-wait the seam.
- The rule the harness enforces on every deferred step is
  `harness-step-wait >= seam-deferral-budget + 60s` margin: the harness always
  gives the seam a full deferral window plus slack to emit its own terminal
  verdict, so a genuine seam `TIMEOUT` is OBSERVED (a driver-INVALID, distinct from
  a hang) rather than pre-empted by a harness kill. A harness kill is reserved for a
  truly unresponsive process, not a slow-but-alive deferral.

Passing an explicit `budget=` ARGUMENT down to the seam command itself (so the seam
adopts the spec's per-step budget instead of its 600s fallback) is DEFERRED to
M-A5.1; v1 lives within the fixed 600s seam ceiling via the 540s cap above.

Dispatch-deferral margin for non-two-phase verbs (integration item 3): the same
"out-wait the seam + 60s so its TIMEOUT is observed" rule applies to seam verbs that
are NOT in `DEFERRED_SEAM_VERBS` but still carry a nonzero seam-side DISPATCH deferral
budget -- `AnswerMergeDialog` (60s dialog wait) and `KscAction` (60s career-ready
wait) are bounded-wait-but-quick, so they are deliberately not two-phase-deferred, yet
they DO park at the seam head up to their own budget before self-emitting a TIMEOUT. A
bare per-step wait for those verbs could KILL a genuinely-deferring verb before the
seam surfaces its (retryable driver-INVALID) TIMEOUT. `hlib.dispatch_deferral_budget` /
`required_dispatch_step_wait` mirror the C# `DeferralBudget.BudgetSeconds` table, and
`drive_seam` out-waits each non-deferred verb's dispatch budget + the 60s margin (a
spec-pinned larger per-step budget still wins; capped at the run budget). This closes
the gap where only the two-phase `RunTests`/`LoadGame`/`InvokeRewind`/`TimeJump` verbs
were protected.

### Two-boot lanes (the relaunch)

Added 2026-12-01 for lane MRW-4 (`docs/dev/design-mission-rewatch.md` 6.4: a KSP that dies
mid-rewatch, and the next start's main-menu recovery that puts the save back). One
attempt may run KSP more than once on the SAME install, staged once.

- **Grammar.** A seam step may carry the step-level key `relaunchAfter`, which ends the
  current boot once the step answered its expect: `"exit"` on a step whose OK makes the
  game quit by itself (`FlushAndQuit`, `Rewatch op=abandon`), where run.py waits for the
  process to exit (bounded by `hlib.RELAUNCH_EXIT_WAIT_SECONDS` = 120 s and the run
  budget; past it the tree is killed, `KILLED` scope `relaunch-exit`: the seam answered OK
  for a quit that never came); `"kill"` on any other seam step, where run.py kills the
  process tree right after the answer (a crash: nothing in the game runs after it).
  `hlib.validate_relaunch_steps` refuses a bool or any other value, a mission-phase step,
  `"exit"` on a step that does not quit, `"kill"` on one that does, an expect other than
  `OK`, the last step, a next step other than a `LoadGame` of the staged save
  (`${runSave}` or the runSaveName), and an `autorun` driver (its env hook would fire the
  batch at every boot).
- **An old file between the boots.** The optional companion key `relaunchOldFile` on the same
  step (2026-12-15, MRW-4) names a plain relative path inside the run save; `run.plant_old_file`
  writes a small file there once the boot's process is down, with a last write time
  `hlib.RELAUNCH_OLD_FILE_AGE_SECONDS` (30 days) in the past, the shape of a file moved during
  the previous boot. Never over an existing file.
- **A file in use at the next boot.** The other companion key, `relaunchHoldFile` (2026-12-22,
  MRW-19), takes the same kind of path. `run.hold_file` opens the file with share mode 0
  (`CreateFileW`; a plain handle off Windows, which locks nothing) once the boot's process is
  down, and `run.release_held_file` closes it when the next boot's `LoadGame` has answered,
  met or not, and on every other way out of the drive. A file that is not there is a Warn
  (`file NOT held`), so the lane's own expectations red.
- **A save played on without Parsek.** The third companion key, `relaunchAddSeconds` (2026-12-22,
  MRW-20), is a number above 0. `run.raise_clock` adds it to FLIGHTSTATE's own `UT` in the run
  save's `persistent.sfs` (`hlib.raise_save_clock`) and leaves every other byte: stock writes its
  own clock and carries the PARSEK node along unread. No such line is a Warn (`clock NOT raised`).
- **The save a rewatch's copy became.** Parsek names it `<runSave> (before rewatch <date time>)`
  (or `(after rewatch <date time>)`, what an older build's marker replaced),
  beside the run save. Like a pre-Parsek backup it stays until the next staging of that run save
  removes it (`hlib.is_run_save_backup_entry`).
- **Between the boots.** `drive_seam` (`_relaunch_between_boots`) moves the finished
  boot's `KSP.log` / `Player.log` aside as `KSP.boot<N>.log` / `Player.boot<N>.log` and
  relaunches through the attempt's own launch path (same exe, env, args, launch spacing,
  window handling, a fresh boot-stall watch whose stale-log baseline is "none"). Nothing
  is staged: the save, the four channel files and `GameData/Parsek/PluginData/` stay as
  the boot left them, and the slot lock (or the copy lease) the attempt holds covers
  every boot. The seam's journal replay (M-A2) keeps the next boot from re-running an id
  an earlier boot answered; the drive counts only responses past the boot's start toward
  "a response was seen", so a next boot that dies before its first answer is a boot crash
  (`INVALID boot-crash`), not a batch crash.
- **After the drive.** Once the last KSP is down (`_stitch_after_drive`; a hold stitches
  after the owner closed the game) each per-boot log is rewritten as every boot's text in
  order (`hlib.stitch_boot_logs`), with the line `[harness] ---- relaunch: boot <n> of this
  attempt starts here ----` in front of every boot after the first, and the set-aside
  files are removed; everything after the drive (the verifier chain, the post-quit copy,
  collect-logs, the archive) reads one log. A logContract may pin the marker to order a
  boot's lines. The result record gains `kspExit.boots` and one `kspExit.relaunches` row
  per relaunch (`afterStep`, `mode`, `boot`, `exitCode`, `exitWaitSeconds`, `setAside`);
  a one-boot run's record is byte-identical to before.
- **Log validation.** The C# validator reads the latest `SessionStart` session only, which
  is the last boot's, so its recording rules follow the last boot's steps
  (`hlib.spec_expects_live_recording_in_last_boot`; identical to
  `spec_expects_live_recording` for a one-boot spec). An earlier boot's Parsek lines are
  read by the logContract only.

### Attended hold mode (watch lanes)

Owner decision 2026-11-22 (`docs/dev/plans/remove-player-looping.md` section 10.5 item 2,
on branch `mission-clone-removal`): the visual checks the owner does by looping a mission in
the Advanced Missions tab (a liftoff, a landing near a base, a docking, a transfer in map
view) move into the harness, so he can say "take this mission, make a test out of it, I
want to watch it". Four pieces, all additive:

**1. `run.py --hold`.** One scenario (`--id` or `--spec PATH`), seam driver only
(`watchlane.hold_refusal`: no `phase = "mission"` step, no `[driver.autorun]`), never in a
slot. The run takes the machine lock as any run does, admits, stages and launches as
usual, and drives the steps before the HOLD POINT (`watchlane.plan_hold`: the step labelled
by the optional `[watch] holdBefore = "<label>"`, else the first `FlushAndQuit`, else the
end of the list). Steps from the hold point on are not written to the channel. During the
setup the run budget is not enforced; a step that misses its `expect`, outwaits its step
wait or carries an unresolved `${...}` reference starts the hold at once instead of killing
the game (the owner sees the state it stopped in). The boot-stall watchdog stays on. Then it HOLDS: no verifier chain, no budget,
only `poll_exit`, until KSP exits (the owner closes it: `owner-closed`), a stop request is
dropped (`stop-request`, the harness closes KSP) or `--hold-max-minutes` (default 240; 0 =
none) runs out (`hold-ceiling`). The hold heartbeats the machine and slot locks every 60 s
and logs a status line every 5 min.

**The result.** `watchlane.classify_hold`: `OBSERVED`, never `PASS` (the run asserted
nothing), with subkind `setup-incomplete` when a setup step did not come back as expected;
`INVALID(boot-crash | boot-hang)` when the boot never reached the seam. A hold refused
before launch (admission, preflight, staging, seed) keeps the refusal's own INVALID
verdict and is tagged like any hold record (`hold.endReason = refused-before-launch`). OBSERVED is
deliberately not a member of `hlib.VERDICTS`. The record carries `mode = "hold"` and a
`hold` block (hold index and source, setup complete, the unmet step, end reason, held
seconds, the ceiling, the skipped steps), collect-logs runs (as on every non-PASS run), and
the produced-save snapshot, artifact harvest (screenshots, KSP.log) and contact sheet run
as usual. One attempt, no retry. Kept out of every counted surface: `run._run_hold` never
archives or indexes the run and skips the coverage / flake refresh, `run.load_all_results`
drops a `mode = "hold"` record (so coverage, flake and the duration ledger never see one),
and `runindex.build_row` refuses one (so an `archive_results.py` back-fill cannot index
it either); `hlib.is_hold_result` is the one predicate. Exit code 0 on OBSERVED, 1
otherwise.

**2. The view preamble** (`watchlane.view_preamble_steps`), one per scene kind. Flight
scenes (`liftoff`, `landing`, `docking`): `EnterWatchMode tree=<id>` (the Watch button;
the ghost must be on the active vessel's body and within the 300 km watch-entry range,
so the lane's focus vessel matters: `LoadGame focusPid=`) then `CaptureScreenshot`. Map
scenes (`transfer`): `EnterMapView`, `MapCamera focus=<body> pitch= heading=0 distance=
hold=4.5` (the picture protocol of design-map-mirror.md), `CaptureScreenshot` and
`DumpMapGeometry` under one label. The setup before it (`watchlane.setup_steps`): LoadGame,
StopRecording / DiscardTree, the recorder and tracer settings, `MissionConfig loop=true`,
`StartLoopPlayback` (lands 15 s before the next launch); then either a `--at` instant
(`TimeJump ut=T`, `WarpToUT ut=T+5 maxRate=1`, the TP picture lanes' pattern, with T read
off a reading run's log) or, without one, `WarpToUT ut=${slp.relaunchUt+5} maxRate=1` (ride
the 15 s lead to 5 s past the launch at 1x so the ghost exists when the camera looks; a warp that targets the launch UT itself stops a fraction of a second short of it). No seam verb targets a
ghost in map view; in a hold the owner clicks it.

**3. The tree handle.** `tree=` on `MissionConfig`, `StartLoopPlayback` and
`EnterWatchMode` also takes `first` / `latest` (committed-tree list order, the save's
order) or `name:<mission name>` (the tree's display name, `MissionStore.DisplayNameForTree`,
case-insensitive, exactly one match), resolved by the pure
`TestCommands/TestCommandTreeHandle.cs` (REJECTED `tree-handle-no-trees` /
`tree-handle-no-match` / `tree-handle-ambiguous`). A plain id is not a handle and passes
through unchanged, so every id-pinned spec is byte-identical in behaviour. The offline twin
`watchlane.resolve_tree_handle` / `read_save_trees` resolves the same vocabulary against a
save file; `test_watchlane.TreeHandleSourceSyncTests` keeps the literals equal.

**4. The authoring path.** `harness/tools/make_watch_lane.py --save <fixture> --tree
<handle> --scene <kind> --id <lane>` (`--list` shows the save's trees) writes a spec whose
header records the generator command; the spec pins the resolved tree id (the handle is
kept in `[watch] treeHandle`). A committed fixture's lane goes to `scenarios/<id>.toml`
(`test_watchlane.CommittedWatchLaneSyncTests` regenerates every committed `[watch]` spec
and reds on a hand edit); an operator-local fixture's lane (`fixtures/local-saves/`) goes to
the gitignored `scenarios/local/`, flown with `run.py --spec`. Watch lanes are `tier =
"operator"`. Flown unattended they are ordinary light lanes (the TP picture lanes'
expectations: the verbs' ok lines, no refusal or error line).

### Pipelined post-quit verification

Owner ruling 2026-10-14: "pipelined verification - verify lane N while lane N+1
boots; same verifiers, same verdicts; a retry decision may land one lane later".
Measured before the change: after KSP exits, each lane spent ~10.4 s mean in the
verifier chain (analyzer ~8.6 s and logValidate ~7.1 s concurrently, each a pwsh +
`dotnet test --no-build` process), collect-logs, the snapshot, the artifact copy,
the contact sheet and the result writes, all before the next lane's ~25 s boot began.

**What runs where.** `run.py`'s `_run_selection_pipelined` is the default selection
loop. `run_attempt(..., defer_post_quit=True)` does ADMIT, STAGE, LAUNCH, DRIVE and
the teardown resets on the main thread exactly as before, then, instead of
verifying, takes a private copy of every instance path the post-quit code reads into
`results/.verify-private/<runId>/` (same relative layout) and returns a deferred
attempt. A worker thread (`_BackgroundVerifier`) then runs `_verify_classify_finish`
with that copy as the instance root: the whole verifier chain, classification,
collect-logs, the produced-save snapshot, the artifact copy and the result / sheet
writes. The copy is deleted when the worker finishes. A pre-launch refusal is
deferred too (it copies nothing), so the worker is the only writer of `results/`
while a lane flies.

**The copy set** (the post-quit code's every instance read; `run.py`'s section
comment cites each reader; `run.POST_QUIT_ROOT_FILES` / `POST_QUIT_COPIED_DIRS` are
the set): `KSP.log`,
`parsek-test-results.txt`, `parsek-render-manifest.txt`,
`Logs/ModuleManager/{ModuleManager,MMPatch}.log`, `saves/<runSave>/` (the analyzer
writes its `analysis/` report into the copy), this run's `Screenshots/` files
(selected at copy time with `hlib.select_run_screenshots`, the selection carried to
the artifact step), and the machine-wide Unity `Player.log` (outside the instance,
rewritten by every boot; collect-logs takes it through its new `--player-log`). The
deployed DLL's sha256 for the archive manifest is hashed on the main thread when the
lane's KSP has exited. Copies, never links: KSP truncates `KSP.log` and rewrites the
root files in place. A copy that fails (Warn `post-quit copy FAILED`) degrades that
one lane to verifying in place before the next lane stages.

`test_run_smoke.PipelinedVerifyCopySetTests` keeps the set honest with an
AST walk (`_InstanceReadWalker`) over the call graph from `_verify_classify_finish`,
following every call that passes a root-derived value into another `run.py` / `hlib`
function. A root-derived value may only be joined further (string literals, module
string constants, `run_save_name`, or any expression inside a copied directory), read
by a known reader, in which case the FULL relative path must be a copied file or lie
inside a copied directory, handed whole to collect-logs, or used in a way that reads
nothing: a truth test (an `x or y` VALUE is not one), a comparison, a string method,
formatting straight into a logger call, or the analyzer row's `reportTxt` /
`reportJson` dict values. Anything else, including a `*parts` join, a `pathlib` wrap,
an f-string or `%` that is not a log line, a concatenation or another dict value, fails
the suite. The same walk
covers `scripts/collect-logs.py`'s `ksp_dir / ...` and `Path(ksp_dir) / ...` chains
(its `detect_save` family is exempt: it runs only without `--save`, which the harness
always passes, and the test pins that). Mutation cells inject a deeper uncopied read,
a read through a helper and each unrecognized construction, and require a red.

**Serial guarantees kept.** One KSP at a time; the machine lock is still held for the
whole invocation and heartbeated before every flight (a failed heartbeat stops the
selection: the lane in post-quit work lands first, an owed retry is NOT flown and its
attempt 1 becomes the terminal, every unflown scenario gets INVALID(instance-locked)).
At most one lane is in post-quit work: the loop joins it before it starts the worker
on the lane that just flew, so lane N+2 never launches before lane N has landed.

**What the serial chain used to cover.** A watchdog kill waits at most
`KILL_EXIT_WAIT_SECONDS` (30 s) for the KSP tree; serial then spent a minute or more
in the verifier chain before the next zombie preflight. Pipelined, that preflight
comes seconds later, so after a lane whose KSP the harness killed (the deferred
attempt's `ksp_killed`), a live KSP at the next preflight is first waited for (bounded,
`PIPELINED_PRIOR_KSP_EXIT_WAIT_SECONDS` = 180 s, logged `[Preflight] ... still
running; waiting` / `prior KSP exited after`) before refusing INVALID(instance-busy):
an innocent lane is never refused for its predecessor's slow teardown. Any other live
KSP is foreign and refuses at once, as on the serial path.

**Failures inside the pipeline.** A worker that raises keeps its buffered lines and
gives its lane an INVALID(`post-quit-error`) row whose note names the exception (not
retryable, flake-exempt: a harness defect, not the scenario), and the selection goes
on. An exception or Ctrl-C in the main loop (`_pipeline_drain`) lands the lane in
post-quit work and then any lane that has flown but not started (one at a time, as in
the loop), then closes every scenario still open (an owed retry is NOT flown, the
attempt so far is the terminal) with its held lines, flakedThenPassed rewrite,
`attemptsWallSeconds`, Cost line and archive entry, before re-raising and so before
the caller releases the lock. The loop clears its `worker` only after that lane's join
returned and `_PipelineLane` remembers how far the join got (`joined` / `recorded`),
so a Ctrl-C inside the join is resumed by the drain without dropping or
double-recording the attempt. The drain first waits for the lane's thread (bounded,
`PIPELINE_DRAIN_JOIN_SECONDS`, logged; a further Ctrl-C is logged and ignored), so
nothing is finalized, and the lock is not released, while a worker (an in-place one
reads the LIVE instance) is still running.

**Retry ordering change.** A lane's verdict is known only after the next lane has
flown. Each turn the loop joins the worker, folds the result in through the same
`_ScenarioRetryState.record` the serial path uses (`hlib.decide_retry`, the #2016
deterministic-seam-error veto, `retrySkipped`), and queues an owed retry at the FRONT,
so it flies right after the lane that was in flight: serial `A, B, B_a2, C, D`
becomes `A, B, C, B_a2, D` when B retries. Attempt numbering, the `_a2` run id, the
run-instance ordinal, `flakedThenPassed`, `attemptsWallSeconds` and the
`[Classify]` / `[Cost]` lines are unchanged (`_ScenarioRetryState.finish`).

**The harness log.** Flight lines are written live. Each flight is bracketed by
`[Lane] lane flight begin scenario=<id> attempt=<n>` and `[Lane] lane flight end
runId=<runId> ...`. A scenario's post-quit lines (worker output, Retry, Classify,
Result, Sheet, Cost) are held until its terminal and written as one block, so every
`[Cost]` block still holds exactly one scenario's Result / Retry / Cost lines
(`flighteff.parse_harness_log` reads it unchanged), and
`hlib.slice_harness_log_for_run` lifts the bracketed flights out, finds the Cost
block, and puts back the flights whose run ids that block wrote: each archived slice
holds every line of its scenario (flights first, then the block) and none of a
neighbour's. A serial log carries no markers and slices as before.

**Same verdicts, same records.** The analyzer row's `reportTxt` / `reportJson` are
mapped back to the instance path the serial path records (the report survives in
`results/<runId>_save/analysis/` when the snapshot ran). `wallSeconds` /
`endedUtc` still measure the attempt to the end of its post-quit work, which now
overlaps the next lane's boot, so per-lane walls no longer add up to the tier wall.
`test_run_smoke.PipelinedSelectionSmokeTests` flies one four-scenario selection both
ways and compares every result record, the retry behaviour (a boot crash then PASS,
a deterministic `kind-arg-missing` that is never retried), the summary and the
archive; its staging hook rewrites the instance's KSP.log, save, DLL and Player.log
per lane, and an audit hook records every file a worker thread opens or lists, to
prove no post-quit read reaches the live instance once the next lane has staged.

**Opt-out.** `PARSEK_HARNESS_SERIAL_VERIFY=1` (or `run.py --serial-verify`) runs the
unchanged serial loop. Deliberately still serial in both modes: the seed baseline
(it reads the STAGED save before launch), the teardown resets, admission and the
zombie preflight. Expected saving per lane is the post-quit tail (~10 s), less the
copy (logged as `[Pipeline] post-quit copy ... wall=`) and any boot slowdown from the
verifiers sharing the CPU with KSP's load; pending a live tier comparison.

### The verifier chain (order and short-circuit)

Run after the process exits (cleanly, via FlushAndQuit / autorun-exit, or by kill).
Order chosen so the cheapest and most decisive checks run first and a driver-level
failure short-circuits before the expensive analyzer.

Subprocess timeouts (S14): every verifier that shells out (the `analyze-recordings.ps1`
and `validate-ksp-log.ps1` invocations, the `dotnet test` analyzer run, and any
future verifier subprocess) runs under its OWN per-subprocess wall-clock timeout,
distinct from the KSP run budget (which is already spent by the time the chain
starts). A verifier subprocess that exceeds its timeout is KILLED and its verifier
result is `INVALID` (subkind tooling) -- a stuck analyzer or a wedged pwsh is a
tooling failure, never a silent PASS and never a Parsek-defect PARSEK-FAIL. The
tooling INVALID follows the same retry-once policy as the analyzer-error path (the
retry re-runs only that verifier subprocess, not a fresh KSP boot).

Build once, overlap rows 3 and 4 (HARNESS-OVERHEAD, 2026-10-06). `run.py` builds
`Source/Parsek.Tests` once per selection, before the first lane, and every verifier
subprocess then runs `-NoBuild` (`hlib.classify_tests_prebuild`; a failed,
timed-out or assembly-less build refuses the whole selection pre-boot as terminal,
flake-exempt `INVALID(tooling-build)`, so a verifier never judges a flight with
stale rules). Behind that build the row-4 log validation is started SPECULATIVELY
beside the row-3 analyzer (`hlib.verifiers_may_overlap`: with `-NoBuild` the two
`dotnet test` processes share no build outputs; the analyzer writes only the
produced save's `analysis/`, the log validation only reads `KSP.log`). Its log
lines are buffered and replayed at row 4's position and its result is consumed
only when the chain reaches row 4; an analyzer short-circuit joins and discards it.
The ORDER and short-circuit semantics below are therefore unchanged: every verdict,
row, `subprocessRetry` entry and log line is what the sequential chain produces,
plus one `verify timing ... mode=` line. Without a selection prebuild the chain
runs sequentially and each script builds for itself.

1. **Driver validity** (`hlib`, from the response stream). If any required step
   verdict was not met, or the driver never got past boot, the run is
   driver-INVALID: retry-once-then-INVALID (a seam mishap / boot flake is not a
   Parsek defect). A post-boot self-exit with a pending step is the exception (->
   PARSEK-FAIL batch-crashed, per the self-exit precedence above), not a
   driver-INVALID. `INTERRUPTED` is unreachable in v1 (the harness never restarts
   KSP mid-run, so the seam's at-most-once replay verdict is never observed), so
   there is no INTERRUPTED branch here. This gate short-circuits the CLASSIFYING
   verifiers (a run that never reached its batch has nothing for the analyzer to
   judge). EXCEPTION (N6): even on a terminal driver-INVALID the harness still runs
   the analyzer ONCE in triage-only mode (its RED/FAIL/STALE counts are recorded in
   the result for debugging) but that pass is NON-VERDICT -- it cannot turn a
   driver-INVALID into PARSEK-FAIL or PASS; the verdict stays INVALID. This gives a
   maintainer the analyzer read of a broken-driver save without letting a
   possibly-torn save drive the verdict. The driver-INVALID is further sub-classified
   from the first unmet step (`_stage_subkind_for`): no response -> driver-stage,
   `TIMEOUT` -> seam-timeout, a LoadGame `ERROR` -> load-failed, and (integration item
   6) an M-C1 verb REFUSAL carrying a recognized `msg=` reason maps to the finer
   driver-* subkind via the pure `hlib.classify_seam_refusal_subkind`
   (refly-gate->driver-gate, unknown-rp/slot->driver-arg,
   no-live-dialog/choice-unavailable->driver-dialog, career-not-ready + career-state
   declines->driver-career, backward/refused-jump->driver-rewind); an unrecognized
   reason falls back to driver-verdict-mismatch. All are retry-once-then-INVALID,
   except a deterministic seam error (see "Deterministic seam errors are not
   retried" under Verdict classification): the subkind is the same, only the retry
   is skipped.
2. **BATCH_COMPLETE presence** (grep KSP.log for the M-A3 `BATCH_COMPLETE v1 `
   contract line). Absent when the spec expected a batch -> the batch hung or
   crashed mid-run: KILLED if the process was killed, else PARSEK-FAIL
   (batch-crashed). When present, parse `failed=<n>` for the results cross-check.
   For a multi-category autorun, the per-scene / aggregate lines are all parsed and
   the relevant one (matching the driven category + scene) selected. **M-A5.1 revision
   (design note N3):** v1 selected the single per-category line by exact match, which
   never matched a multi-category selector (`all` / `A,B`), false-redding the run. The
   harness now routes through the pure `hlib.resolve_batch_complete`: a multi-category
   selector gates on the `category=multi:<count>` AGGREGATE, whose `failed` is the UNION
   across categories (so `failed=0` means EVERY category passed, defended against a
   mis-summarized aggregate by taking the max of the aggregate count and the
   per-category sum), and a MISSING aggregate with per-category lines present is a
   DEFINED FAULT (reds batch-incomplete), never a silent pass off one category's line.
   **SF2:** the aggregate's `multi:<count>` is cross-checked against the per-category
   line count by STRICT EQUALITY (the count is the number of categories the autorun ran,
   one per-category `BATCH_COMPLETE` line per sequentially-run token, so exactly that
   many lines must be present). A mismatch either way - fewer lines (a category batch cut
   off before its `BATCH_COMPLETE`) OR more lines (an unexpected extra batch) - is a
   DEFINED FAULT (`category_count_mismatch`, same `present=False` treatment as a missing
   aggregate), never a silent pass off a mis-counted aggregate.
3. **Offline analyzer** over the produced save, via `scripts/analyze-recordings.ps1
   -SaveDir <producedSave> -FailOnRed` in FRESH-SAVE (Forbid) mode. Gate decision
   and subclassification come from TWO distinct sources (S1):
   - The GATE is the terminal `RED=<0|1>` token from `<save>.analysis.txt` (the SOLE
     gate source; never recompute the gate from `FAIL=`/`STALE=`, per the baseline
     doc). `RED=0` -> analyzer PASS.
   - The FAIL-vs-STALE SUBCLASSIFICATION of a `RED=1` is read from
     `<save>.analysis.json`, NOT from the txt header: `failNonBaselined` and
     `staleNonBaselined` are JSON-only fields (they are not header tokens). The
     harness parses the JSON via `hlib.parse_analysis_json` (a NAMED hlib parser,
     alongside `parse_analysis_red_token`). `RED=1` with `failNonBaselined > 0` ->
     inspect the findings list (below); `RED=1` with `staleNonBaselined > 0` and
     `failNonBaselined == 0` -> INVALID (fixture stale, points at the M-A4
     re-harvest queue, NOT a Parsek defect).
   Findings-list precedence for a `RED=1` FAIL (S2): `BASELINE-FORBIDDEN` (a stray
   `baseline.cfg` in a fresh mission save) is ITSELF a FAIL finding, so the harness
   inspects the JSON findings list by rule id and applies precedence -- a REAL
   (non-`BASELINE-*`) FAIL wins and classifies the run PARSEK-FAIL (analyzer); if
   the ONLY FAILs are `BASELINE-*`, the run is INVALID (subkind fixture-authoring,
   still surfaced/flagged so the offending template gets fixed). A real defect never
   hides behind a fixture-authoring FAIL, and a fixture-authoring FAIL never reds the
   Parsek-defect bucket.
   NOTE: `analyze-recordings.ps1` today exposes only `-UseBaseline` (Apply) and
   `-WriteBaseline`; Forbid is "passed programmatically by the mission harness
   verifier" (baseline doc). M-A5 adds a thin `-FreshSaveGate` switch to the script
   that sets `PARSEK_ANALYZER_BASELINE_MODE=forbid` for the Manual analyzer run.
   `-FreshSaveGate` is MUTUALLY EXCLUSIVE with `-UseBaseline` / `-WriteBaseline`
   (N1): the script errors out if more than one baseline-mode switch is passed,
   since Forbid, Apply, and Write are three incompatible modes. This is the one
   small production-adjacent seam M-A5 introduces; it is inert until the harness
   passes it.

   **REPORT-ONLY MODE (`[expectations.analyzer] gating = false`, 2026-09-10).** The
   row above is GATING by default and stays byte-for-byte so for every spec that
   declares nothing - which is every committed spec but the two GUI-census lanes. A
   spec may declare the block to make the row REPORT-ONLY: the analyzer still RUNS,
   its verdict is still classified and recorded (`status = "REPORT"` with
   `verdictStatus` / `subkind` / `topRule` / `red` / `failNonBaselined` beside it,
   and a WARN naming all of them), but it neither SHORT-CIRCUITS the chain nor
   reaches `classify_verdict`. Decision in `hlib.analyzer_gating` +
   `hlib.evaluate_analyzer_row`; shape validated pre-launch by
   `hlib.validate_analyzer_expectations` (a STRING `"false"` is a hard error, not a
   silently-still-gating no-op).

   WHY IT EXISTS, and it is a CHAIN property rather than a classification one. The
   only prior way to fly a lane whose HOST carries pre-existing findings was
   `[expectedFail] subkind = "analyzer"` - and because a non-PASS analyzer sets
   `short_circuited`, that quarantine left every LATER row SKIPPED: `logValidate`,
   `testResults`, `anomalySweep`, `unityExceptions`, `expectations`, `saveParse`,
   `renderCompose`, `ghostLifecycle`, `ledgerOracle`. A quarantined lane therefore
   asserted NOTHING - a GUI census that captured zero screenshots would have read
   EXPECTED-FAIL, i.e. green, while its own spec header claimed
   `[expectations.logContracts]` pinned the capture lines. The mode keeps the
   analyzer's reading in the record and lets the rest of the chain do its job.

   WHY NOT A FINDINGS BASELINE, which is the other apparent route: `run.py` invokes
   the script with `-FreshSaveGate` hard-coded, and that switch is mutually
   exclusive with `-UseBaseline` (N1 above), so a per-save baseline was never
   reachable from the harness. Plumbing one through is a change to the gating
   architecture and stays an operator decision, filed as
   `U1-GUI-CENSUS-LOCAL-HOST-REDS-THE-ANALYZER` in `todo-and-known-bugs.md`.

   SAFETY. Report-only is a real loss of a gate, so the declaring set is an
   ALLOWLIST in the M-C2 `ARMED_ALLOWLIST` shape but in the opposite direction:
   `ANALYZER_REPORT_ONLY_ALLOWLIST` in `harness/lib/test_hlib.py` names the specs
   permitted to declare it, and its cell reds when any other committed spec does. A
   second cell requires such a spec to carry a non-empty `logContracts.required` (a
   lane that gates on nothing is the state this replaces) and forbids it from ALSO
   carrying an `[expectedFail]` quarantine.

   **THE DECLARATION DEMOTES FINDINGS ONLY.** An analyzer `INVALID` is NOT demoted:
   it stays a verdict and still short-circuits, exactly as under gating
   (`hlib.analyzer_report_only_covers`). `gating = false` says "this HOST's
   recordings are not my subject", which is a statement about the SAVE; every
   INVALID subkind is a statement about the analyzer RUN instead - `analyzer-error`
   (no terminal `RED=` token, so no gate was produced at all), `tooling` (the
   subprocess timed out TWICE, the M-A5.1 subprocess retry already spent),
   `fixture-authoring` / `fixture-stale` (`BASELINE-FORBIDDEN` in a produced save, or
   a baseline nothing matches). Swallowing those reads a lane green over a save the
   analyzer never opened, and the fixture pair is the one the census lanes are MOST
   exposed to, since they are the specs staging a local fixture
   (`harness/tools/stage_local_fixture.py`, whose `analysis/` drop cites exactly this
   INVALID as its reason). `AnalyzerRow.gating` is therefore "this row ACTED" rather
   than "the spec asked for gating", and `run.py`'s REPORT relabel keys off it; a
   declared-report-only row that acted anyway gets its own WARN line so an operator
   does not read the INVALID as the declaration failing to take effect. The
   subprocess retry still fires and is still recorded in `subprocessRetry` either
   way. Driven end to end over the SAME RED=1 analyzer output in both directions -
   and over a wedged analyzer under `gating = false` - by
   `AnalyzerReportOnlySmokeTests`.

   **THE `gating` KEY IS NOW ON EVERY ANALYZER ROW**, all 252 committed specs, not only
   the 2 that declare the block: `run.py` writes `analyzer_detail["gating"]` on both
   paths (the row fold's `row.gating` when the chain ran the analyzer for a valid
   driver, the spec-declared value on the triage-only path). On the 250 undeclared
   specs it is `true` and INERT - a reader's confirmation that the row acted, nothing
   more - which matches the `saveParse` / `renderCompose` / `ghostLifecycle` rows,
   whose own `gating` keys are likewise present-and-usually-false everywhere. Nothing
   BRANCHES on it downstream; the fold already decided.
4. **Log validation + LogContract** via `scripts/validate-ksp-log.ps1 -LogPath
   <instanceDir>/KSP.log`. A failure here -> PARSEK-FAIL (log-contract). The
   validator's rules carry stable codes: `SES-000`/`SES-001` (session start/end
   markers), `REC-001`/`REC-003` (recording started/stopped presence),
   `FMT-001`/`FMT-002` (log line format/level), `WRN-001` (forbidden warning
   contract). Two SUPPRESSION PROFILES the harness selects by run shape:
   - **Recording-rules suppression (B1).** The `REC-001`/`REC-003` rules require a
     "Recording started" and "Recording stopped" line to be present and paired; a
     legitimately RECORDING-FREE scenario (the flagship B10-style daily loop -- boot,
     RunTests, quit, zero recordings) has no such lines, so those rules would RED
     every clean no-recording run and B10 could never PASS. Fix: the harness passes a
     recording-rules suppression to the validator IFF the spec's
     `expectations.recordings.count.max == 0` (and ONLY then), suppressing exactly
     `REC-001` and `REC-003` while `SES-000`/`SES-001`/`FMT-001`/`FMT-002`/`WRN-001`
     stay MANDATORY. For any scenario that expects recordings (`count.max > 0`) the
     REC rules stay mandatory, so a dropped recording in a recording scenario still
     reds. This suppression is orthogonal to the killed-run profile below (a run can
     be in one, both, or neither).
   - **Killed-run mode (S13).** On a KILLED attempt the harness ADDS `-KilledRun`
     (below), which suppresses the marker-pairing rules `SES-000`/`SES-001`/
     `REC-001`/`REC-003` (a kill legitimately truncates the tail mid-session) while
     keeping `FMT-001`/`FMT-002`/`WRN-001`. In killed-run mode only those
     format/level/warning rules can fail.
   - **Background-end mode (2026-11-28, lane FW-16).** A spec that records live
     (`spec_expects_live_recording`) and declares `[expectations]
     recordingEndsInBackground = true` gets `-RecordingEndsInBackground`, which
     suppresses `REC-003` alone. Always-tree mode never stops a recorder at a switch
     away from its vessel (it goes background), `FlushAndQuit` never commits, and the
     quit's ForceStop prints `Recording stopped` only for a live recorder that is not
     backgrounded, so a run whose recording legitimately ends in the background has no
     stop line. `REC-001` stays mandatory. `validate_spec` refuses a non-bool value and
     a true one on a spec that records nothing live (inert there: B1 already suppresses
     both). The result row carries `recStopSuppressed`.
5. **parsek-test-results.txt parse** (any `FAIL` rows in the autorun categories)
   -> PARSEK-FAIL. Cross-checked against the BATCH_COMPLETE `failed=` count; a
   disagreement between the two is itself a PARSEK-FAIL (the runner's own
   accounting is inconsistent). On a KILLED attempt this parse is TRIAGE-ONLY (S9):
   a kill can tear the results file mid-write, so whatever rows landed are recorded
   for debugging but NEVER drive the verdict -- the verdict stays KILLED. Combined
   with the stage-time rotation of the file (staging step 5), this guarantees the
   results parse reads only this attempt's rows and never lets a torn or stale file
   flip a KILLED into a PARSEK-FAIL.
6. **Anomaly sweep**: grep KSP.log for the Tier-C anomaly lines the tracers emit
   during playback sessions. The forbidden token set is HARNESS-OWNED and fixed
   (`hlib.ANOMALY_TOKENS`; "The anomaly reasons the mod raises" below lists it).
   The scenario's bounded exceptions come from its dedicated `allowedAnomalies` spec
   field (N2), NOT from `logContracts.forbidden` -- a scenario only ADDS
   known-benign tokens to allow, it never redefines the sweep set. Any hit not in
   `allowedAnomalies` -> PARSEK-FAIL (anomaly). Only meaningful when the relevant
   tracing was pinned on (a `SetSetting` step in the driver); a scenario that did
   not enable tracing sweeps trivially clean and records that. Scope note (N10):
   this grep sweep is M-A5's CHEAP v1 anomaly check; M-B5's richer render/ledger
   anomaly analysis EXTENDS this same `allowedAnomalies` contract (adding structured
   per-anomaly detail), it does not duplicate or replace the grep.
7. **Expectations manifest** (`hlib.evaluate_expectations`): the v1-evaluated
   blocks (recordings count, logContracts required/forbidden patterns) are matched
   against the produced save + KSP.log with tolerances, never golden trajectories.
   A mismatch -> PARSEK-FAIL (expectation). Reserved blocks (route/loop) are
   recorded as SKIPPED until their verifiers land; `world` left the reserved set
   with M-B2 (row 8 owns it) and `rewind` left it with M-C2/R9 (row 7b owns it,
   alongside the `recordings.structure` and `recordings.points` sub-blocks).
   NOTE the deliberate blind spot this row keeps: `recordings.count` counts
   `.prec` FILES, so it cannot distinguish a recording that traced a flight from
   one that finalized with a single point (gate 12). Row 7b owns that claim.
7b. **Save-parse structural verifier** (M-C2 / R9, 2026-07-31;
   `saveparse.evaluate_save_structure` over `saveparse.parse_parsek_scenario`):
   parses the produced save's ParsekScenario SCENARIO surfaces (RECORDING_TREE
   topology + per-recording terminal/merge state, BRANCH_POINT counts by type,
   RECORDING_SUPERSEDES rows, LEDGER_TOMBSTONES rows, RECORDING_REWIND_RETIREMENTS
   rows, REWIND_POINTS/CHILD_SLOTs) and evaluates `[expectations.rewind]`
   (supersedeRows / tombstones / rewindPoints count windows) plus
   `[expectations.recordings.structure]` (trees / committedTrees / recordings
   windows, terminalStates and branchPoints buckets by enum NAME, and the
   `ghostChainNodes` window: nodes under the ParsekScenario named in
   `saveparse.GHOST_CHAIN_NODE_NAMES`, the tripwire for the contract that ghost
   chains are re-derived on every flight load and never persisted) plus
   `[expectations.recordings.points]` (gate 12: the per-recording `pointCount`
   distribution summarised as total / largest / smallest / trivialRecordings
   count windows) plus `[expectations.routes]` (2026-09-02: the SUPPLY-ROUTE
   surface - the `ROUTES` node and its sparse `DORMANT_ROUTES` /
   `DISMISSED_ROUTE_CANDIDATES` / `PROMPTED_ROUTE_CANDIDATES` siblings -
   summarised as count / dormant / stops / sourceRefs / completedCycles /
   skippedCycles windows, `statuses` and `connectionKinds` buckets by enum
   NAME, free-form `originBodies` / `destinationBodies` buckets, and the two
   exact-SET identity keys `ids` / `destinationVesselPids`). Every routes
   aggregate is over the COMMITTED list only: a dormant route reaches no
   consumer, so folding it in would make each window mean the weaker claim.
   Two routes facets are DEFINED mismatches for a declared block, the points
   block's `unparsed` precedent - `codecRejects` (a route
   `RouteCodec.DeserializeFrom` would DROP on the next load: the save carries
   the node, the game will not) and `unparsed` (an unreadable dispatch
   counter). A third, `unknownStatuses`, is NOT a mismatch: `RouteStatus` is
   append-only, so an unknown spelling means a newer Parsek wrote the save,
   and the parser buckets it under `Active` exactly as
   `RouteCodec.ParseStatusOrWarn` will. There is NO escrow facet:
   `RouteStore.cargoEscrow` is pure RAM and no save carries it.
   `trivialRecordings` - how many recordings finalized at <= 1
   point, i.e. recorded no trajectory - is the only PER-RECORDING key and the
   one that carries the claim: the three order statistics are AGGREGATES, so a
   `largest` floor alone passes a save where one recording is healthy and every
   sibling is empty. It is a BUDGET, not a floor of zero, because several paths
   legitimately produce a low count (parent-anchored debris trim, time warp -
   the recorder samples no flat points on rails - and an unbound Re-Fly
   provisional observed on S4.1). The points facets dedupe by recording id
   first: production writes the still-active tree a second time, which would
   otherwise double a summed facet run-to-run within one spec. The structure
   census reads each committed tree ONCE for the same reason
   (`saveparse.in_flight_copy_trees`): a non-committed tree whose id is a
   committed tree's id is its in-flight copy (the copy-on-write restore attempt
   a flight keeps recording into after an in-flight commit, written on purpose
   since #2169, or a resumed Re-Fly session tree), so `trees`, `recordings`,
   `terminalStates` and `branchPoints` skip the copy's rows that repeat a
   committed id and count only what it adds. Any other repeat (two committed
   nodes, one tree, two non-committed trees) stays counted twice;
   `committedTrees` stays the raw committed-node count, and the measured-only
   `treeNodes` / `inFlightCopyTrees` / `duplicateRecordingIds` keep the copy
   visible. A top-level measured-only `stockLoad` facet (`findings`, `kinds`,
   the first five described) backs the remove-Parsek-safely promise:
   `saveparse.stock_load_findings` reads everything OUTSIDE the ParsekScenario
   node and reports a ghost map ProtoVessel (the `Ghost: ` name prefix AND the
   lone `sensorBarometer` part `GhostMapPresence` builds; `OnSave` strips them),
   a MODULE / VESSELMODULES entry naming Parsek, a leaked Parsek node or
   scenario, or a `parsek*` key. Stock's own `LoaderInfo` mod list and the
   `PARAMETERS > ParsekSettings` custom parameter node are by design. It has no
   spec block; `run.py` prints a `verify saveParse stockLoad` line only when it
   is nonzero, and `StockLoadabilityTests` holds every committed fixture .sfs
   at zero. The
   points block is a SIBLING of structure, not a key inside it, precisely because
   gating is per-block: folding it in would have auto-armed every points window
   on any spec that had already armed structure. Its source is the save's own
   `pointCount` (written unconditionally by `RecordingTreeRecordCodec`), NOT the
   `FinalizeTreeRecordings: ... points=N` log line - that line is `Verbose` and
   would go silent, fail-open, on any spec not pinning `verboseLogging`.
   REPORT-ONLY by
   default - VERDICT NEUTRALITY: S4.1 already declared a rewind block when this
   verifier landed, so a gating default would have moved a committed nightly's
   verdict with no live run to prove the readings. A block opts in with
   `gating = true` (declared by exactly ONE committed spec - `S4.1-rewind-merge`,
   armed 2026-07-31 after its report-only reading run `2026-07-31_1628`, proven
   armed by `_1635` and proven to FAIL by a `min = 1` negative control on `_1637`;
   the guard cell is an ALLOWLIST, so a second spec arming still reds until
   someone edits it deliberately); armed + mismatch -> PARSEK-FAIL
   (save-structure). GATING IS
   PER-BLOCK: only an armed block's mismatches drive PASS/FAIL, so arming a
   proven block never silently promotes a second, still-exploratory block
   (`armedBlocks` / `armed_mismatches` carry the split). Measured facets are
   recorded on every driver-valid run (the promotion path reads them out of
   `results/<runId>.json`). SKIPPED on KILLED (torn save) and driver-INVALID
   (facets still recorded for triage on the latter). Two structural faults are
   named mismatches whenever a block is declared, never zero rows: a MISSING /
   UNPARSEABLE / EMPTY persistent.sfs (a zero-byte file is what an interrupted
   save write leaves - it must not read as a clean all-zero parse), and a
   readable save with NO ParsekScenario node (AddToAllGames: its absence from
   a produced save means Parsek never loaded; `scenarioFound` is recorded on
   the row either way).
7e. **Part ghost parity** (`partParity`, `harness/lib/partparity.py`, added
   2026-11-21; contract in `design-part-ghost-parity.md` sections 5.1, 6 and 10):
   only for a lane that drives `PartParitySweep`. Right after the drive, inside
   the lock, `run.py` MOVES each swept label directory out of the instance into
   `results/<runId>_partparity/<label>/`, so the row reads it in place and the
   pipelined private copy never carries it. Five instrument gates from the
   start, each a terminal INVALID placed ahead of the contract verifiers
   (`parity-host-damaged` when the C# host-integrity guard stopped the sweep,
   ranked first, `parity-controls`, `parity-state-press` when more than half of
   one family's state cases of a state run failed their press or timed out
   (`design-part-ghost-parity.md` D.6), `parity-instrument` for a Python
   recompute of the shape measures that disagrees with the C# sidecar,
   `parity-incomplete`); the
   per-part verdicts are report-only until `[expectations.partParity] gating =
   true`, then PARSEK-FAIL (part-parity). Over a driver-INVALID run the row is
   triage only.
8. **Ledger oracle** (M-B2 hook): on a run whose expectations declare a world /
   ledger block AND M-B2 has landed, run the world-diff verifier; drift ->
   PARSEK-FAIL (ledger). In v1 this is SKIPPED with a recorded reason.
9. **Mission outcome** (`missionOutcome`, added 2026-07-26 after EVA-4 flight 3):
   AUTOPILOT drivers only. The autopilot carve-out below makes post-mission seam
   steps non-gating on driverValidity, on the grounds that a mis-recorded good
   flight is a PARSEK-FAIL(expectation) rather than a retryable driver-INVALID.
   That is right for the RECORDING verbs and is kept for them - but it silently
   assumed the expectations verifier would always notice, which holds only if the
   spec author wrote the right regex. This row closes that: post-mission OUTCOME
   verbs (`hlib.SEAM_VERB_POST_MISSION_ROLE`, the four M-C2 EVA verbs, whose
   verdicts are claims about a kerbal's in-world state no verifier re-derives) gate
   structurally. An unmet outcome step whose verdict is a real terminal (`ERROR`)
   -> PARSEK-FAIL(mission-outcome); one whose verdict is a REFUSAL / TIMEOUT /
   never-answered is a SPEC or tooling fault and routes to the driver stage with
   the same subkind its pre-mission twin would get (`hlib.classify_post_mission_
   outcome_miss`), so the same fault classifies the same way wherever it sits in the
   step list. Ordered AHEAD of log-contract / results / anomaly / expectation /
   ledger, because those see the downstream symptoms of a dead subject and this row
   names the cause. Reads `SKIPPED` (never `PASS`) when the scenario has no gating
   verb, so a blank check cannot be mistaken for a cleared one.
   REFUSED RECORDING STEP (2026-10-22, todo QL-2-RECOVER-REFUSED-WHILE-SLIDING): the
   recording verbs stay non-gating on what they RECORD, but when the FIRST unmet
   post-mission step is a recording verb the seam REFUSED with a reason the refusal
   table knows (`hlib.classify_post_mission_recording_refusal`), the run is that
   refusal's driver-INVALID, retried by the policy: the verb never acted, so nothing
   after it is evidence about Parsek (QL-2's refused `Recover` turned 17 tokens red).
   The row's `recordingRefusal` names the step. An ERROR from a recording verb, or
   an earlier ERROR miss, keeps the carve-out above.
   UNMET RECORDING STEP (2026-10-25, todo DRIVER-VALIDITY-PASSES-WITH-UNMET-STEPS):
   the refused-step rule now covers every first post-mission recording miss in which
   the seam did not carry the step out, mapped as its pre-mission twin is: no reply ->
   `driver-stage`, `TIMEOUT` -> `seam-timeout`, `LoadGame ERROR` -> `load-failed`, any
   other non-ERROR verdict -> `driver-verdict-mismatch` (L13 `2026-10-25_0016` read
   driverValidity PASS beside a timed-out ExitToSpaceCenter, and RF-C1 `_0007`
   classified PASS with one). A recording verb's own `ERROR` (it acted and failed, a
   claim about Parsek) leaves the stage valid but sets the `unmet_step` verifier fact,
   which `classify_verdict` reds `PARSEK-FAIL(unmet-step)` as its LAST red before
   PASS: a richer verdict keeps its subkind, and no run with a driven step that missed
   its `expect` can read PASS.

REVISION (post-first-live-run, 2026-07-12): the recording-rules suppression key
is NOT `expectations.recordings.count.max == 0` as originally written. The
first live S1.4 run proved that key wrong: injection-seeded scenarios carry
recordings in the SAVE (count.max > 0) yet never record live, so REC-001 and
REC-003 red-flagged a correct run. The implemented key is
`hlib.spec_expects_live_recording(spec)`: the run expects live recording IFF
the driver carries a StartRecording step or pins autoRecordOnLaunch=true via
SetSetting. Every count.max-based suppression mention in this doc reads
through that revision.


On the FIRST verifier that produces a hard failure the harness records that
verifier's detail and stops running later verifiers (they add cost, not signal),
EXCEPT it always still parses BATCH_COMPLETE and the results file if reachable
(cheap, and useful triage context). On any non-PASS it invokes
`collect-logs.py <scenarioId>` for the heavy snapshot.

### The anomaly reasons the mod raises

Every `reason=` an `EmitAnomaly` call under `Source/Parsek` (in-game tests excluded)
can write, one row each. Gated `yes` means `hlib.ANOMALY_TOKENS` holds it and a raise
reds the run unless the spec allows it; `no` means a report-only instrument
(`hlib.ANOMALY_REASONS_RAISED_UNGATED`), listed in the result under
`anomalySweep.unlistedReasons`. `AnomalyGroundTruthEnumerationTests` derives the set
from the C# source and reds when a row is missing, extra or has the wrong gate, so a
new reason adds its row HERE in the same commit. The history of the per-reason calls is
in `done/todo-and-known-bugs-v9.md`, "The harness anomaly token set has drifted".

| Raised reason | Gated | Raised by |
|---|---|---|
| `anchor-resolve-fail` | yes | `AnchorFrameResolver` through `MapRenderTrace.EmitAnchorResolveFail` |
| `clock-not-ready` | yes | `ShadowRenderDriver` through `MapRenderTrace.EmitClockNotReady` |
| `decision-vs-old-truth` | yes | `GhostRenderReconciler` |
| `decision-vs-truth` | yes | `MapRenderProbe` |
| `factory-parity` | no | `ShadowRenderDriver.AssertFactoryParity` through `MapRenderTrace.EmitFactoryParity`; a shadow comparator that draws nothing |
| `gap-vs-retire` | yes | `GhostRenderReconciler` |
| `icon-off-orbit` | yes | `MapRenderProbe` |
| `icon-teleport` | yes | `MapRenderProbe` |
| `ledger-vs-truth` | yes | `KspStatePatcher` and `FacilityStatePatcher` |
| `line-blink` | yes | `MapRenderProbe` |
| `loop-seam-teleport` | yes | `ParsekFlightGhostPositioner.TrackLoopSeamTeleport` (flight scene, `ghostRenderTracing`); sees only steps over 1,000 km |
| `parity-drift` | yes | `MapRenderProbe` |
| `polyline-orbit-overlap` | yes | `MapRenderProbe` |
| `retire-not-held` | yes | `ShadowRenderDriver` through `MapRenderTrace.EmitRetireNotHeld` |
| `rigid-seam-tangent-discontinuity` | yes | `CrossMemberSeamStitcher` |
| `seam-endpoint-outside-soi` | no | `MapRenderProbe`; a faithful interplanetary loop reads outside by design, so read `seam-endpoint summary` first |
| `unaccounted-drawn-recording` | no | `MapRenderProbe`; measures polyline coverage, not a defect |

`icon-jump` is retired (`hlib.ANOMALY_TOKENS_DEAD`): nothing raises it.

### Verdict classification

`hlib.classify_verdict(driver_result, verifier_results, expected_fail, attempt,
retry_policy)` maps to the taxonomy:

- **PASS**: driver valid, every run verifier PASS/SKIPPED, and NO `expectedFail.bugId`
  key at all. An expected-fail scenario that passes is NOT a PASS -- it is XPASS
  (N11): the key means "this is expected to fail", so a clean run is an unexpected
  event that must be surfaced, never folded silently into PASS. (An expected-fail
  scenario whose PARSEK-FAIL matches its signature is EXPECTED-FAIL, below.) The
  only PASS variant is the nondeterministic `flakedThenPassed` note: attempt-1
  INVALID then attempt-2 clean terminates PASS with the note recorded (there is no
  FLAKE verdict; see below).
- **INVALID**: admission diff, driver stage failed, boot crash (repeated boot crash
  -> subkind boot-crash-repeated, still INVALID, no new top-level verdict), boot
  hang (subkind boot-hang: the boot-stall watchdog killed a KSP that stalled before
  MAINMENU, or at the main menu before the seam's first receipt; retryable like boot-crash, checked right after it and ahead of every
  verifier flag; there is no repeated variant, a second boot-hang is terminal by the
  attempt cap), instance-locked (lock race) / instance-busy (zombie KSP), verifier tooling
  timeout, analyzer-error, spec invalid, fixture STALE / fixture-authoring
  (BASELINE-FORBIDDEN-only), the part ghost parity instrument gates
  (parity-host-damaged / parity-controls / parity-state-press / parity-instrument /
  parity-incomplete, terminal), or an armed half of raceParse that proved nothing
  (race-parse, multiplayer T-38: terminal, and checked after every red, so it only
  ever replaces a PASS). Retryable-once for driver / tooling
  stages (`retry.policy = once`): a first INVALID triggers one retry; a second
  INVALID is terminal and adds a flake-ledger entry (plan section 10 "two invalids
  => quarantine entry"). The one exception is a deterministic seam error, which is
  not retried (next subsection). `INTERRUPTED` is NOT a source here (unreachable
  in v1).
- **KILLED**: the watchdog killed the process (budget). Not retried by default (a
  hang usually recurs); recorded so the flake ledger sees repeated KILLEDs.
- **PARSEK-FAIL**: a verifier found a real Parsek defect (analyzer non-`BASELINE-*`
  nonbaselined FAIL, log-contract, results FAIL, anomaly, expectation, ledger
  drift), OR a post-boot self-exit aborted the batch (batch-crashed), OR a
  post-mission OUTCOME step failed on a MISSION-OK run (mission-outcome; added
  2026-07-26, see the `missionOutcome` verifier row), OR a driven step missed its
  expect on a valid stage (unmet-step), OR a declared `[fixture] snapshotSaves` save
  is absent after a valid stage (snapshot-save-missing, multiplayer T-04, the last
  red: every step met its expect, so the step that names the save answered OK
  without leaving it), OR an armed raceParse leak scan found a rival id in a save
  the race lane produced (race-isolation, multiplayer T-38, design 6.4; checked
  first among the verifier reds, ahead of the analyzer, because a leaked rival file
  is the cause the later rows would each red on as a symptom), or something private in
  the shared race folder (race-folder-leak, same row, design 4.3, checked second), or an
  armed window over what the players shared does not hold (race-structure, same row,
  multiplayer T-21, design 6.3, checked after save-structure), or the armed raceBoardOracle
  row found another holder than stock's awards give (race-board, multiplayer T-51, right
  after it), or the armed raceStats row found a number or a holder of the Records tab that
  the shared flights do not give (race-stats, multiplayer R9-06, right after that). NOT retried (a defect is a
  defect). Wording note on `mission-outcome`: it is the one subkind that is not
  strictly "a Parsek defect" - a kerbal killed by stock physics is a FLIGHT failure -
  but it is classified here rather than as a driver-INVALID because a driver-stage
  failure preempts and SKIPS every verifier below it (discarding the evidence that
  makes such a run diagnosable) and is retry-once, which would let an intermittent
  subject death retry into a PASS-with-a-flake-note. The subkind names the cause so a
  sweep reader is not misled by the family. There is no FLAKE verdict: nondeterminism is captured as the
  PASS-side `flakedThenPassed` note (attempt-1 INVALID -> attempt-2 PASS), and a
  PARSEK-FAIL is never retried, so no green/red retry pair exists to reclassify.
- **EXPECTED-FAIL**: the scenario carries an `expectedFail.bugId` AND this run's
  PARSEK-FAIL signature matches the expected failure (the failing verifier's
  subkind, and - when the spec declares `[expectedFail] mismatches` - that
  verifier's exact mismatch set; see "Per-token signatures"). Recorded green-for-triage (does not red the nightly).
  Promotion to a live guard is NOT automatic (N8): the bug id CLOSING is the trigger
  and an XPASS run is the evidence, but the actual promotion is always a HUMAN spec
  edit removing the `expectedFail.bugId` key -- the harness only ambers until that
  edit lands. The match is signature-based, not "any failure counts", so an
  expected-fail scenario that fails a DIFFERENT way still surfaces as PARSEK-FAIL.
- **XPASS** (new): an `expectedFail.bugId` scenario that PASSED. The harness does
  NOT silently promote it to a normal PASS (that would drop the guard the moment
  the bug flickers), and does NOT red the run (it passed). It records XPASS and
  raises an actionable amber in the coverage ledger:
  `expected-fail <bugId> now passing on <scenarioId>: confirm the bug is closed
  and remove the expectedFail key`. This is the two-part promotion contract (N8):
  the bug id CLOSING is the trigger, the XPASS run is the EVIDENCE that the guard
  can be retired, and both feed a HUMAN spec edit that removes the key. Until that
  edit lands the scenario stays expected-fail and the XPASS just keeps ambering;
  the harness never flips it automatically.


#### Deterministic seam errors are not retried (operator ruling 2026-10-06)

Ruling: "Don't retry when the failure is a definite error from the seam, and keep
retrying everything that looks like random flakiness. We can recheck failures
manually." `hlib.decide_retry(verdict, attempt, policy, result)` is the retry
authority `run.py` calls: it asks `should_retry` first (unchanged), and only when
that says retry does it consult ONE veto, `deterministic_seam_error_retry_skip`.
The veto fires when ALL of these hold:

- the attempt is INVALID with a driver-stage subkind
  (`DETERMINISTIC_SEAM_ERROR_STAGE_SUBKINDS`: driver-verdict-mismatch, load-failed,
  driver-gate / -rewind / -dialog / -arg / -career). A tooling, analyzer, boot,
  mission or autopilot INVALID never reaches the veto;
- the step the driver stage blamed (`blamed_driver_step`, the same composition as
  `missionverify.compose_driver_validity`: the first unmet row before the mission
  row, or a met mission's gating outcome row with a `driverSubkind`) is a SEAM step;
- that step's args carried no runtime `${step.field}` substitution (its row has no
  `substitutions`): a captured value can differ on the next attempt, so the retry
  would not resend the same line;
- its seam verdict is `ERROR` or `REJECTED` (never `TIMEOUT`);
- the leading token of its reply `msg` is in the closed set
  `DETERMINISTIC_SEAM_ERROR_REASONS`: the protocol rejects (`malformed`,
  `missing-id`, `malformed-id`, `missing-cmd`, `malformed-verb`, `unknown-command`,
  `not-implemented-v1`: the same spec line to the same build), three world states
  that are one-way or stably closed (`active-vessel-lost`, `not-eva` as an executor
  REJECTED, `not-in-flight` as CommitTree's settled-scene REJECTED), and the
  spec-text argument refusals (`*-arg-missing`, `*-arg-invalid` and kin, validated
  before any world read). The per-member justification is the comment above the
  set in `hlib.py`; `DeterministicSeamErrorSourceSyncTests` fails when a member is
  no longer a literal in `Source/Parsek/TestCommands`.

Left out on purpose, so still retried: every TIMEOUT and every `*-timeout` /
`*-not-settled` ERROR, `not-safe-point` and all deferrals, `recording-active`,
`warp-locked`, `start-refused`, the UI pointer errors, `no-refly-dialog` (a defer
reason only), the fixture lookups that read scene objects or mutable career state,
and the gate families. The set errs toward retrying: a missing reason costs one
boot, never a lost signal.

The veto changes the retry decision only: the verdict and subkind are unchanged.
When it fires, `run.py` logs one `[Retry] retry skipped scenario=... rule=...
stepId=... verb=... seamVerdict=... reason=...` line and the result JSON carries
`retrySkipped: {rule, reason, stepId, verb, seamVerdict}`. Every driver step row
now records its reply's `msg` (only when non-empty), which is what the veto reads.
Replay over the 48 retries on disk (2026-09-10..10-03, 8 of which passed): the set
would have skipped 0 and lost 0 passes, because every historical retry failed on a
timing reason or a reason outside the set. The EVA-8 deaths of 2026-09-29 that the
ruling cites reached the harness as `step-timeout`; today's build answers them
`active-vessel-lost` (up to 2 of those retries, 601 s, would now be skipped; both
reproduced INVALID).
### Coverage + flake generation

`harness/coverage.py` (pure core in `hlib.compute_coverage` /
`hlib.compute_flake`) reads every spec's `dimensionsCovered`, every result JSON,
and the registry. For each `(dimension, value)`: covering scenarios = specs
declaring it; `lastGreen` = newest result with verdict in {PASS, EXPECTED-FAIL}
for a covering scenario; UNCOVERED if zero covering scenarios. The expected-fail
table groups scenarios by `bugId` with their latest verdict (surfacing XPASS
ambers and still-failing keys). The flake ledger accumulates per (scenario, stage)
the last 7 days of attempts and computes the flake rate = (INVALID + KILLED) /
attempts -- KILLED counts toward the quarantine rate (N4), since a scenario that
keeps timing out is as unusable in nightly as one that keeps going INVALID. A
`flakedThenPassed` PASS still contributes its attempt-1 INVALID to the numerator
(the nondeterminism is the point of tracking it), but terminates green. `> 0.20`
sets `quarantined = true` and the coverage report flags it for redesign (plan
section 10). Quarantine is STICKY and human-gated: a quarantined scenario is
skipped in nightly (0 further attempts, so its rolling window stops moving) and
STAYS quarantined until a human EDITS the spec to fix or redesign it -- there is no
automatic unquarantine on a quiet window, because a benched scenario cannot earn
green attempts to dilute its own rate. Un-quarantine is a human-only action tied to
that spec edit. All of this is deterministic given the inputs, so the coverage tool
is fully unit-tested.

### Exit-code contract (N8)

`run.py` exits with a code a scheduler / CI step reads without parsing the result
JSON:

- **0** -- every selected scenario terminated `PASS` or `EXPECTED-FAIL` (green).
- **1** -- at least one scenario terminated `PARSEK-FAIL`, `INVALID`, `KILLED`, or
  `XPASS`. `XPASS` deliberately exits 1 as SCHEDULER-AMBER: the run itself passed,
  but an expected-fail guard now passes and a human must confirm the bug is closed
  and remove the `expectedFail` key (N8/N11), so it must NOT read green to a
  scheduler. An invalid spec (INVALID-SPEC, KSP never launched) also contributes a
  1.
- **2** -- no scenario selection was given (`--id`/`--tier`/`--tag`/`--cadence`
  absent); this is also argparse's own bad-argument exit code.

The exit code is the OR of the per-scenario outcomes; a single non-green scenario
in a batch makes the whole invocation exit 1, so a nightly step fails loudly rather
than needing the summary parsed.

### The pure decision library (hlib)

`harness/lib/hlib.py`, the M-A5 analogue of `provlib.py`, holds every non-trivial
decision as a pure function with injected clock/pid where needed:
`validate_spec`, `select_scenarios`, `evaluate_response_stream`,
`evaluate_expectations`, `classify_verdict`, `classify_expected_fail`,
`should_retry`, `plan_unmet_mission_tail` (with `seam_verb_tail_role` /
`spec_skips_tail_on_unmet_mission` / `step_id_for_index`), `compute_coverage`,
`compute_flake`, plus the small parsers
(`parse_batch_complete_line`, `parse_analysis_red_token`, `parse_analysis_json`
-- the JSON `failNonBaselined`/`staleNonBaselined`/findings-list reader from S1 --
and `parse_results_failures`). run.py is the THIN imperative shell that does I/O
(launch, tail, kill, copy, subprocess the ps1 scripts) and calls hlib for every
decision. This is the same discipline the provisioner used (provlib.py pure,
provision.py the shell) and the same the plan section 3.1 asks of the seam.

## Edge Cases

Each: scenario -> expected behavior -> v1 or deferred.

1. **KSP crashes at boot before the seam arms.** The child process exits during
   boot-wait with no response line. Boot-crash is classified on EXIT-WITH-NO-RESPONSE
   REGARDLESS OF EXIT CODE (N5): KSP can exit 0 on a clean-looking abort that still
   never armed the seam, so the "did the seam ever respond" signal, not the exit
   code, is authoritative. -> Verdict INVALID (subkind boot-crash), retry once. If
   the SAME boot-crash signature (exit code + last KSP.log lines) recurs on the
   retry, the harness records INVALID with subkind boot-crash-repeated (S7) -- a
   deterministic boot crash flagged for human triage, but STILL the INVALID verdict,
   NOT a new top-level verdict. collect-logs snapshot taken. v1.
2. **Seam response file never appears though KSP is alive** (env not passed, or
   `PARSEK_TEST_COMMANDS != "1"`, so the M-A2 addon stayed inert). -> Boot budget
   elapses with the process alive and zero response lines -> watchdog kills the
   tree -> KILLED. The KSP.log will lack the seam's "armed" line, which the harness
   records as the likely cause (env not propagated). v1.
2a. **KSP hangs during its own boot, before MAINMENU** (H69 2026-10-12: KSP.log
   stopped 1 s in at an assembly load). -> The boot-stall watchdog (Driving the
   seam) sees KSP.log stop growing for 90 s, or no MAINMENU line by 240 s, kills
   the tree and classifies INVALID (subkind boot-hang), retried once. Shipped
   2026-10-12. A boot that reaches MAINMENU and then goes silent before the seam
   logs its first receipt (VB-1 2026-10-09) is the same fault: rule
   `no-seam-receipt`, 90 s of no growth, the same INVALID(boot-hang) and retry
   (2026-10-25). A boot whose seam received the first command and then never
   answers stays edge 2.
3. **LoadGame returns ERROR msg=load-failed** (template save missing / incompatible
   / wrong KSP version). -> The `LoadGame` step's observed verdict `ERROR` != its
   `expect=OK` -> driver stage failed at step 1 -> INVALID (subkind load-failed),
   retry once. The instance stayed at the menu; the harness sends no further steps
   (they would just TIMEOUT). v1.
4. **Batch hangs vs budget** (a `RunTests` category infinite-loops; no
   BATCH_COMPLETE, no `RunTests` response). -> The `RunTests` step budget (from the
   spec / the seam's scenario budget) expires -> watchdog kills the tree -> KILLED.
   Log validation runs in killed-run mode. v1.
5. **KILLED mid-quicksave / mid-FlushAndQuit save write.** The kill can land while
   KSP is flushing a save, leaving a torn `.sfs`. -> The harness NEVER treats a
   KILLED run's produced save as ground truth: on KILLED it SKIPS the analyzer and
   the expectation/world verifiers (they would analyze a possibly-torn save) and
   relies only on the killed-run log validation + whatever BATCH_COMPLETE lines
   landed before the kill. The verdict stays KILLED regardless of the torn save.
   v1.
6. **Instance manifest drift** (admission diff nonempty, or manifest missing, or
   `.provision-incomplete` present). -> INVALID (subkind admission), NO launch, the
   field-level diff recorded (via `provlib.compare_manifest`). Points at re-running
   the provisioner. v1.
7. **Two harness runs racing one instance.** -> The harness run lock
   (`<instanceDir>/GameData/Parsek/.harness-run.lock`, `provlib.acquire_lock`)
   refuses the second run against a live holder pid (INVALID subkind
   instance-locked, no launch); a dead holder pid is reclaimed. The seam's own
   in-KSP lock is the secondary guard. v1. AMENDED: the guard is now the machine lock plus
   the instance's slot lock (see "Install slots and parallel runs"); a slot
   child refused by a held slot lock reads INVALID(slot-locked).
8. **Template save schema-generation mismatch -> STALE.** An injected/staged
   fixture carries recordings at a generation != current (an M-A4 generation bump
   landed but fixtures were not regenerated). -> The analyzer reports STALE-FIXTURE;
   the GATE `RED=1` comes from the `.analysis.txt` token, and the harness reads the
   `<save>.analysis.json` `staleNonBaselined > 0` / `failNonBaselined == 0` split
   (JSON-only fields, per S1) to classify -> INVALID (subkind fixture-stale),
   pointing at the M-A4 re-harvest queue, NOT PARSEK-FAIL (so a fixture-maintenance
   lapse does not poison Parsek triage). v1.
9. **Expected-fail scenario that unexpectedly PASSES.** -> XPASS: not silently
   promoted (would drop the guard), not red (it passed). Recorded XPASS + an
   actionable coverage-ledger amber telling the maintainer to confirm the bug id
   closed and remove the `expectedFail` key. Promotion is a manual spec edit. v1.
10. **Results dir full / locked** (cannot write `harness/results/<runId>.json`).
    -> The harness retries the result write with bounded backoff to a fallback
    (`harness/results/.pending/`), and if still failing emits the one-line summary
    to stdout + the run log so the verdict is never lost even when the durable
    record cannot land. The RUN verdict itself is already computed; only its
    persistence is degraded, and that degradation is logged Error. v1.
11. **BATCH_COMPLETE token absent** when the spec expected a batch. -> The batch
    hung or crashed. If the process was killed -> KILLED; if it exited on its own
    with no BATCH_COMPLETE -> PARSEK-FAIL (subkind batch-crashed, the batch
    aborted without finishing, e.g. an NRE storm that did not even reach its
    end-region emit). v1.
12. **RED= token absent** from the analyzer report (the analyzer itself failed to
    run, threw, or produced no `.analysis.txt`). -> Treated as an analyzer TOOLING
    failure -> INVALID (subkind analyzer-error, retry once), NOT a green pass (an
    absent gate token must never read as RED=0). The analyzer-error retry re-runs
    ONLY the analyzer subprocess (N6), not a fresh KSP boot -- the produced save is
    already on disk, so re-running the whole scenario would just burn a boot; the
    retry re-invokes `analyze-recordings.ps1` over the same save. The analyzer's own
    stderr is captured. v1.
13. **A driver step's observed verdict mismatches `expect`** (e.g. `CommitTree`
    expected OK returned ERROR no-active-tree because a prior step did not arrange
    a tree). -> Driver stage failed at that step -> INVALID (subkind
    driver-verdict-mismatch), retry once. The mismatch (expected vs got) recorded
    per step. v1. When the miss already fails the driver stage, run.py stops
    driving there and runs only the cleanup tail (see "The unmet-step stop").
14. **Seam INTERRUPTED verdict is UNREACHABLE in v1.** The seam only emits
    `INTERRUPTED` when it RESTARTS and reconciles its at-most-once journal, but the
    harness never restarts KSP mid-run (each attempt truncates the channel files and
    boots a fresh process), so the harness never observes an `INTERRUPTED` line. The
    real event -- KSP dying mid-command -- surfaces instead as a process self-exit,
    handled by the self-exit precedence (boot-phase -> INVALID boot-crash + retry;
    post-boot with a pending step -> PARSEK-FAIL batch-crashed, no retry; see
    Driving the seam / edges 1 and 11). `INTERRUPTED` is therefore NOT in the v1
    `expect` set and has no classification branch. Deferred: if M-C1 multi-session
    ever drives a seam RESTART within one scenario, an `INTERRUPTED` branch lands
    with it. v1 (scoped: unreachable).
15. **Spec invalid** (missing required field, unknown dimension value, autopilot
    driver kind, reserved seam verb in a step, both/neither BATCH owner,
    both/neither QUIT owner (FlushAndQuit XOR autorun.exit, N3), first step not
    LoadGame, LoadGame save arg not `${runSave}`/runSaveName, `injectedRecordings`
    outside `{none, all-synthetic}`, a `RunTests` budget > 540s). ->
    `hlib.validate_spec` fails it; recorded INVALID-SPEC, KSP never launched, the
    rest of the selection continues. v1.
16. **Expected-fail bugId not resolvable in the todo doc** (stale key). -> Spec
    validation WARNS (not hard-fail, so a scenario can land just ahead of its doc
    row); the coverage ledger flags the dangling bug id so it is cleaned up. v1.
17. **Anomaly sweep finds a Tier-C line** (`line-blink` /
    `parity-drift` / `polyline-orbit-overlap` / `rigid-seam-tangent-discontinuity`
    etc.) during a playback session, not listed in the scenario's `allowedAnomalies`.
    -> PARSEK-FAIL (subkind anomaly), the matching line(s) recorded. A scenario
    declares its bounded exceptions in the dedicated `allowedAnomalies` spec field
    (N2), NOT `logContracts.forbidden`, so a known-benign line does not false-red
    while the harness-owned sweep set stays fixed. v1.
18. **collect-logs.py itself fails on a red run** (KSP still holding files, or a
    partial process-tree kill left a lock). -> Best-effort: the harness waits a
    bounded grace for the process tree to fully die before invoking collect-logs,
    then records `collectLogs.ran=false` + the failure reason if it still cannot
    snapshot. The verdict is unaffected (it was already classified); only the
    diagnostic snapshot is degraded, logged Error. v1.
19. **Multi-category autorun emits several BATCH_COMPLETE lines** (per token +
    aggregate, M-A3). -> The harness parses all of them and selects the line(s)
    matching the driven categories + the scene the scenario ran in; the aggregate
    `category=multi:<n>` line drives the overall failed-count check. A missing
    per-token line for a category the scenario declared -> PARSEK-FAIL
    (batch-incomplete). **SF2:** the aggregate's `<n>` is cross-checked against the
    per-category line count by strict equality; a mismatch either way (a cut-off
    category batch or an unexpected extra batch) reds `category_count_mismatch`
    (batch-incomplete), never a silent pass off the mis-counted aggregate. v1.
20. **Duplicate response line for one id** (M-A2 crash-recovery rewrite re-emits a
    byte-equivalent terminal line). -> `evaluate_response_stream` dedupes by id
    keeping the FIRST terminal line, matching the seam's own orchestrator contract;
    the duplicate is not a second outcome. v1.
21. **KILLED-run log validation.** A timeout-kill produces a log that legitimately
    ends mid-session, so the marker-pairing rules would false-fail. -> On a KILLED
    attempt the harness runs `validate-ksp-log.ps1` with `-KilledRun`, which
    suppresses exactly the marker-pairing rule codes `SES-000`/`SES-001`/`REC-001`/
    `REC-003` and keeps `FMT-001`/`FMT-002`/`WRN-001` (S13). This mode does not
    exist in the script today; M-A5 adds the `-KilledRun` switch, which sets an env
    var the log-validation xUnit reads (sibling to the existing `PARSEK_LIVE_*`
    seam) to disable the four pairing rules; the ps1 CLEARS that env var in a
    `finally` block (the same pattern the `analyze-recordings.ps1` baseline-mode
    switch uses), so a crash mid-validation never leaks the suppression into a later
    invocation. This is the second small seam addition M-A5 introduces, required by
    plan section 9 item 1. v1.
22. **A dimension registry value with zero covering scenarios.** -> Not a run
    error; the coverage tool lists it UNCOVERED (the visible backlog, plan section
    4 item 3). v1.
23. **Flake quarantine.** A (scenario, stage) whose 7-day (INVALID + KILLED) rate
    exceeds 20% -> `compute_flake` sets `quarantined=true` (KILLED counts toward the
    rate, N4); the coverage report flags it for redesign and the harness skips it in
    nightly. Quarantine is STICKY: a skipped scenario runs 0 further attempts so its
    window cannot self-heal, and it stays quarantined until a HUMAN edits the spec to
    fix/redesign it -- there is no automatic unquarantine on a quiet window. v1.
24. **A stray `baseline.cfg` rode into the staged fixture template.** -> The
    analyzer runs in Forbid over the fresh mission save; a present baseline is a
    `BASELINE-FORBIDDEN` FAIL (`RED=1`). Findings-list precedence applies (S2): if
    the ONLY FAILs are `BASELINE-*` -> INVALID (subkind fixture-authoring), pointing
    at the offending template; but if a REAL (non-`BASELINE-*`) FAIL is ALSO present,
    the real FAIL wins and the run is PARSEK-FAIL (the baseline mistake never hides a
    genuine defect). A fresh mission save must never carry a baseline (baseline doc),
    and the harness's Forbid mode enforces it structurally. v1.
25. **Retry-once-then-INVALID for driver stages.** A driver-INVALID first attempt
    triggers one clean-slate retry (fresh stage, fresh launch); a second
    driver-INVALID is terminal INVALID + a flake-ledger entry. A retry that PASSES
    after an INVALID is recorded PASS with a `flakedThenPassed` note feeding the
    flake ledger. v1.
26. **Clock skew for lastGreen timestamps.** All result timestamps are UTC ISO-8601
    from the harness host; `lastGreen` ordering is a string compare on UTC, immune
    to local-tz / DST. An NTP jump backward could momentarily misorder two runs
    seconds apart; accepted (the coverage report tolerates second-level ordering
    noise). v1.
27. **A seam TIMEOUT verdict on a driver step** (the command sat at the seam head
    past its deferral budget, e.g. `StartRecording` in a scene that never became
    FLIGHT). -> Observed `TIMEOUT` != `expect` -> driver stage failed -> INVALID,
    retry once. Distinct from the harness watchdog KILL: a seam TIMEOUT means KSP
    is alive and advanced past the command; a harness KILL means the whole process
    was unresponsive. v1.
28. **modded-compat-only scenario selected against a stock-minimal instance.** The
    admission diff on `profile` is nonempty -> INVALID (admission). D17 / R25 / R26
    scenarios declare `instanceProfile = "modded-compat"` and the harness refuses to
    run them against the wrong instance rather than certifying the wrong stack. v1.
29. **A zombie `KSP_x64.exe` still bound to the instance** (a prior harness died
    without releasing its lock, leaving a live game holding the instance files while
    `.harness-run.lock` reads reclaimable). -> The pre-stage zombie-KSP preflight
    (S10, reusing the provisioner's EC-1 process probe) finds it and refuses with
    INVALID (subkind instance-busy), NO staging (the destructive `saves/` overwrite
    would corrupt the live game). Distinct from edge 7 (a live sibling HARNESS held
    by the run lock); here the harness lock is stale but a KSP process is not. v1.
30. **A verifier subprocess hangs** (a wedged `analyze-recordings.ps1` /
    `validate-ksp-log.ps1` / `dotnet test`, e.g. pwsh stuck on a locked file). ->
    Each verifier subprocess runs under its own wall-clock timeout (S14); on expiry
    the harness kills that subprocess and records the verifier result as INVALID
    (subkind tooling), retry-once (the retry re-runs only that subprocess). Never a
    silent PASS, never a PARSEK-FAIL. **SF1:** a subprocess retry that RECOVERS (the
    re-run clears the tooling fault, so the whole attempt PASSes without a fresh boot)
    is NOT invisible: it is recorded as a self-contained `verifiers.subprocessRetry`
    detail in the durable result JSON (auditable), and `hlib.flake_attempt_entries`
    emits a synthetic INVALID alongside the PASS so the recovered flake ACCRUES toward
    the scenario's quarantine numerator - exactly like a whole-attempt flakedThenPassed's
    attempt-1 INVALID JSON - so a chronically-wedging tool still reaches quarantine. A
    triage-only analyzer run on a driver-INVALID save (non-verdict) does NOT subprocess-
    retry (NIT 3: re-running over an already-INVALID save is pure waste). v1.
31. **Recording-free scenario (B10-style daily loop) with zero recordings.** The
    driver boots, runs `RecordingInvariants`, quits; no "Recording started/stopped"
    lines ever emit. Without B1 the `REC-001`/`REC-003` marker-pairing rules would
    RED every clean run and B10 could never PASS. -> The harness detects
    `expectations.recordings.count.max == 0` and passes the recording-rules
    suppression to `validate-ksp-log.ps1`, suppressing exactly `REC-001`/`REC-003`
    while `SES-000`/`SES-001`/`FMT-001`/`FMT-002`/`WRN-001` stay mandatory, so a
    genuinely no-recording run validates clean and can PASS. A scenario that expects
    recordings (`count.max > 0`) keeps the REC rules mandatory, so a dropped
    recording there still reds. v1.

## What Doesn't Change

- **No Parsek gameplay or in-game code changes.** M-A5 is an external Python
  orchestrator plus a coverage tool. The two small tooling seams it needs
  (`analyze-recordings.ps1 -FreshSaveGate` for programmatic Forbid, and
  `validate-ksp-log.ps1 -KilledRun` for the killed-run suppression) are additive
  switches on existing DEV scripts, inert unless the harness passes them; they add
  no new save data and no in-game behavior. The command seam, the autorun hooks,
  the analyzer core, the baseline filter, and the provisioner are consumed as-is.
- **The dev install is never touched.** The harness operates only on provisioned
  automation instances (M-A6), never the developer's `Kerbal Space Program/`.
- **No new recording / save / sidecar / ledger format.** Scenario specs, result
  records, the registry, and the coverage/flake ledgers are harness-side artifacts
  under `harness/`, not KSP save data; KSP's `GameDatabase` never loads them (they
  are `.toml` / `.json` / `.txt`, ignored like the provision manifest).
- **collect-logs.py, validate-ksp-log.ps1, analyze-recordings.ps1,
  inject-recordings.ps1, InjectAllRecordings** keep their existing behavior; M-A5
  invokes them, and only ADDS the two inert switches above.
- **The seam's at-most-once, FIFO, and lock semantics** are unchanged; the harness
  is a conforming client (monotonic ids, truncate-between-runs, first-wins dedupe,
  its own outer run lock layered above the seam lock).
- **The plan's verdict taxonomy** is used almost as-is; M-A5 ADDS the `XPASS`
  outcome for the "expected-fail unexpectedly passes" case the taxonomy did not
  name, and DROPS `FLAKE` from the verdict enum -- nondeterminism is captured as a
  `flakedThenPassed` note on a PASS (attempt-1 INVALID -> attempt-2 PASS) rather
  than as a distinct terminal verdict, so the enum is
  `{PASS, PARSEK-FAIL, INVALID, KILLED, EXPECTED-FAIL, XPASS}`.
- **The baseline Forbid contract** (fresh mission saves are absolute-gated) is
  preserved and made operational: the harness is exactly the "M-A5 harness
  verifier" the baseline doc says passes `Forbid`.

## Backward Compatibility

Greenfield module; nothing to migrate. Forward policy mirrors the provisioner: the
scenario spec, registry, result record, and coverage/flake files all carry
`schema = 1`; a schema bump makes the harness refuse an old artifact (with a clear
message) rather than silently mis-parse, consistent with the project's
no-migration stance for versioned data. New seam verbs, new dimension values, new
expectation blocks, and new tags are additive: a spec that uses only known fields
runs on a newer harness unchanged, and the reserved expectation blocks (route /
loop; world and rewind have since ACTIVATED with M-B2 and M-C2/R9) already parse
today so a scenario written now needs no format change when those verifiers land
- proven twice: S4.1's rewind block activated 2026-07-31 with zero spec edits. Result records from an older
harness version are readable by `coverage.py` as long as the top-level `schema`
matches; an unknown newer result schema is skipped with a warning (a stale
coverage run is better than a crash). The two dev-script switches default OFF, so
every existing manual invocation of those scripts is byte-identical.

## Diagnostic Logging

The harness logs to stdout AND an append-only per-INVOCATION log
`harness/results/<ts>_harness.log` (S6; one run.py invocation runs a whole
selection, so the log is keyed by the launch timestamp, not a per-scenario runId),
one decision per line, format `[Harness][LEVEL][Step] message` (mirroring ParsekLog
/ the provisioner's `[Provision]`), so a scheduled unattended run is fully
reconstructable from the log alone (plan section 10). Every branch logs; the batch-counting convention applies
to the per-response-line poll (one summary line, not one per poll).

- **SELECT**: `Info` "select expr='<expr>' -> <n> scenarios: [<ids>]"; per invalid
  spec `Warn` "spec invalid id=<id> reasons=[<...>]".
- **ADMIT**: `Info` "admit instance=<profile> manifest=<path> result=<OK|DRIFT>";
  on drift `Warn` one line per diff field
  "admit drift field=<f> expected=<e> actual=<a>".
- **LOCK**: `Info` "run-lock acquired instance=<profile> pid=<n>", or `Warn`
  "run-lock refused: live holder pid=<n>", or `Warn` "run-lock reclaimed stale
  pid=<n>".
- **PREFLIGHT**: `Info` "zombie-check instance=<profile> result=<CLEAR|BUSY>"; on
  BUSY `Warn` "instance-busy: live KSP pid=<n> bound to <instanceDir>; refusing
  (INVALID instance-busy)" (S10).
- **STAGE**: `Info` "stage save=<runSaveName> template=<t> inject=<none|all-synthetic>
  craft=<n> results-rotated=<bool>" (results-rotated notes the stale
  parsek-test-results.txt deletion, S9).
- **LAUNCH**: `Info` "launch exe=<path> pid=<n> env=[TEST_COMMANDS=1
  AUTORUN=<sel|unset> EXIT=<0|1>] budget=<s>s".
- **DRIVE**: per step `Info` "drive step=<i> id=<id> cmd=<verb> expect=<v>";
  on response `Info` "drive resp id=<id> verdict=<v> met=<bool>"; a `Verbose`
  rate-limited poll summary "poll: newLines=<n> pendingId=<id|none>".
- **BOOT-WAIT**: `VerboseRateLimited` (1 Hz) "boot-wait: elapsed=<s>/<budget>
  kspAlive=<bool> anyResponse=<bool>" so a stuck boot shows exactly what it waited
  on; `Warn` "boot-crash: process exited (exit=<c>) with no response -> INVALID"
  (classified on no-response regardless of exit code, N5; edge 1) or `Warn`
  "boot-timeout: killing tree" (edge 2). Boot-stall watchdog (edge 2a): `Info`
  "boot at main menu elapsed=<s> kspLogBytes=<n>; watching until the seam's first
  receipt" at MAINMENU, `Info` "boot ready via=<seam-receipt|seam-response>
  elapsed=<s> kspLogBytes=<n>" once, or
  `Warn` "boot-hang: rule=<no-growth|no-mainmenu|no-seam-receipt> stall=<s> elapsed=<s>
  kspLogBytes=<n> lastLine=<last KSP.log line>; killing process tree -> INVALID
  boot-hang" then `Info` "kill complete pids=[...]". Post-boot self-exit with a pending step:
  `Warn` "batch-crashed: KSP exited (exit=<c>) with step id=<id> pending -> PARSEK-FAIL"
  (S6, edge 11).
- **BUDGET / KILL**: `Warn` "budget exceeded scope=<run|step:<cmd>> elapsed=<s>;
  killing process tree root pid=<n>" then `Info` "kill complete pids=[<...>]".
- **VERIFY**: one line per verifier: `Info`
  "verify <name> status=<PASS|FAIL|SKIPPED|INVALID> <detail>" (e.g.
  "verify analyzer status=FAIL red=1 failNonBaselined=2 staleNonBaselined=0
  topRule=<ruleId>" -- the fail/stale split + top finding rule id read from the
  `.analysis.json`, S1/S2; "verify batchComplete status=PASS failed=0";
  "verify logValidate status=PASS recRulesSuppressed=<bool> killedRunMode=<bool>"
  showing both suppression profiles, B1/S13). A verifier subprocess timeout logs
  `Warn` "verify <name> status=INVALID subkind=tooling: subprocess timed out at
  <s>s" (S14). A short-circuit is logged "verify short-circuit at <name>; skipping
  later verifiers (analyzer still run triage-only)" (N6).
- **CLASSIFY**: `Info` "verdict=<V> scenario=<id> attempt=<n> reason=<why>"; for
  expected-fail `Info` "expected-fail bugId=<id> matched=<bool>"; for XPASS `Warn`
  "XPASS bugId=<id> scenario=<id>: confirm bug closed, remove expectedFail key".
- **COLLECT**: `Info` "collect-logs label=<scenarioId> -> <path>" or `Error`
  "collect-logs failed: <reason>; snapshot degraded".
- **RESULT**: `Info` "result written <path>"; on write failure `Error`
  "result write failed: <reason>; emitted to stdout+log".
- **SNAPSHOT** (phase 10): `Info` "produced-save snapshot run=<id> result=copied
  bytes=<n> files=<n> reason=<r> path=<abs>" or "... result=skipped reason=<r>";
  on a copy failure `Warn` "produced-save snapshot FAILED run=<id> (<exc>); the
  harvest source is the instance save again, verdict unaffected". Retention:
  `Info` "retention pruned <n> old save snapshot(s) (keep newest <k> per
  scenario): <names>", and for the orphan sweep `Info` "retention swept <n>
  stale save-snapshot tmp dir(s) (a run killed mid-copy leaves one): <names>".
- **RETRY**: `Info` "retry scenario=<id> attempt=2 reason=<first-verdict>" or
  `Info` "no retry (policy=<p> verdict=<V>)". Pipelined, when the lock is lost with a
  retry owed: `Warn` "retry scenario=<id> attempt=2 NOT flown: ...".
- **PIPELINE / LANE** (pipelined post-quit verification only): `Info` once per
  selection "post-quit verification pipelined: ..."; per flight `Info` "lane flight
  begin scenario=<id> attempt=<n>" and "lane flight end runId=<runId> scenario=<id>
  attempt=<n>" (the markers `hlib.slice_harness_log_for_run` keys on), and between
  them `Info` "post-quit copy run=<runId> files=<n> bytes=<b> wall=<s>s -> <dir>" or
  `Warn` "post-quit copy FAILED run=<runId> (...); verifying this lane on the live
  instance before the next lane stages".
- **COVERAGE** (`coverage.py`): `Info`
  "coverage: values=<n> covered=<c> uncovered=<u> expectedFail=<e> xpass=<x>";
  per uncovered value `Verbose`; per quarantine `Warn`
  "flake quarantine scenario=<id> stage=<s> rate=<r> over 7d".

Goal: reading only `harness/results/<ts>_harness.log` and `<runId>.json`, a developer
can reconstruct which scenario ran on which instance, which driver steps got which
verdicts, why the run was classified as it was, and where the heavy snapshot
landed, without rerunning anything.

## Test Plan

Every test states the regression it catches. Pure decision logic lives in
`harness/lib/hlib.py` and is pytest-covered in `harness/lib/test_hlib.py` (the
M-A5 analogue of `harness/provision/test_provlib.py`), so it runs in the per-PR
cadence with no KSP. The thin run.py shell (subprocess launch, file tail, process
kill, script invocation) is exercised by an operator-driven smoke run plus a
FAKE-KSP harness test (a stub process that reads the command file and writes a
scripted response file), because an agent cannot pilot KSP (MEMORY:
in-game-sweep-needs-operator).

### Pure unit tests (pytest, no KSP)

- **Spec validation accept + each reject.** A well-formed spec validates clean;
  fixtures that (a) omit a required field, (b) cite an unknown dimension value,
  (c) use `driver.kind = "autopilot"`, (d) put a reserved seam verb
  (`InvokeRewind`) in a step, (e) declare both a `RunTests` step and an
  `[driver.autorun]` block, (f) declare neither while requiring BATCH_COMPLETE,
  (g) declare both/neither QUIT owner (FlushAndQuit XOR autorun.exit, N3), (h) have
  a first step that is not LoadGame or a LoadGame `save` arg that is not
  `${runSave}`/runSaveName (S3), (i) set `injectedRecordings` outside
  `{none, all-synthetic}` (S4), (j) give a `RunTests` step a `budget > 540` (S8),
  each reject with the right reason. Fails if a malformed spec launches KSP (wastes
  a boot and produces a meaningless verdict) or a valid spec is wrongly rejected.
- **Selection resolves cadence/tier/tag/id.** `--tier daily` -> exactly the daily
  specs; `--tag R14` -> every R14-tagged spec; `--cadence nightly` -> the mapped
  tier set. Fails if a cadence silently drops or adds scenarios (the nightly
  coverage would then be wrong without anyone noticing).
- **Response-stream evaluation: verdict match + first-wins dedupe.** Given a
  response file with the expected verdicts -> `allExpectedMet=true`; a verdict
  mismatch -> the failing step flagged; a duplicate terminal line for one id -> the
  FIRST kept, the duplicate ignored. Fails if a crash-recovery rewrite (M-A2) is
  miscounted as a second outcome, or a verdict mismatch is missed (a driver failure
  reads as a pass).
- **Unmet-mission tail plan.** The role table is TOTAL over
  `IMPLEMENTED_SEAM_VERBS` (a verb promoted from RESERVED with no row FAILS the
  cell, which is how `EvaChuteDeploy` was caught) and carries no stale rows for
  verbs that no longer exist; the cleanup set is exactly
  `{StopRecording, FlushAndQuit}`; an unknown verb resolves `world-mutating`
  (fail-safe). Over the REAL committed step lists: EVA-4 skips
  `EvaExit`/`EvaChuteDeploy`/`CommitTree` and keeps `StopRecording`/`FlushAndQuit`;
  a B1-shaped tail skips `CommitTree` and keeps the quit; a FORGE-shaped tail skips
  `SaveGame`. Step ids are index-derived so a skip never renumbers; pre-mission
  steps never appear in the plan; skipped steps never enter
  `evaluate_response_stream` (a step never sent is not an unmet step);
  `skip_tail=False` returns the legacy full tail. Fails if the harness drives a
  world-mutating verb after an unmet mission, drops a cleanup verb (a skipped
  `FlushAndQuit` would turn a retryable driver-INVALID into a KILLED that MASKS the
  mission subkind), or lets a new verb inherit a role silently.
- **Verdict classification matrix.** Table-drive (driver_ok, batchComplete,
  analyzerRed{none|fail|stale|forbidden|forbidden+real-fail}, logValidate,
  resultsFail, anomaly, expectation, killed, expectedFail{none|matched|xpass},
  attempt) -> {PASS, PARSEK-FAIL, INVALID, KILLED, EXPECTED-FAIL, XPASS} (NO FLAKE
  verdict; a `flakedThenPassed` case terminates PASS with the note). Key rows:
  analyzer STALE-only -> INVALID (not PARSEK-FAIL); analyzer BASELINE-FORBIDDEN-only
  -> INVALID; analyzer BASELINE-FORBIDDEN + a real non-BASELINE FAIL -> PARSEK-FAIL
  (findings-list precedence, S2); expected-fail signature match -> EXPECTED-FAIL;
  expected-fail scenario clean -> XPASS (never a plain PASS); PARSEK-FAIL is never
  retried; driver-INVALID retries once; attempt-1 INVALID + attempt-2 PASS -> PASS
  with `flakedThenPassed`. Fails if a fixture-stale run poisons the Parsek-defect
  bucket, an expected-fail bug reds the nightly, an XPASS silently promotes and
  drops the guard, or a real defect hides behind a fixture-authoring FAIL.
- **STALE vs FAIL split from the analysis JSON.** The GATE is `RED=` from the txt
  header; the FAIL-vs-STALE split is read from the `.analysis.json` counts (S1, not
  header tokens). Given `RED=1` + JSON `staleNonBaselined=3 failNonBaselined=0` ->
  INVALID(fixture-stale); `RED=1` + JSON `failNonBaselined=2` -> PARSEK-FAIL
  (analyzer); `RED=0` -> analyzer PASS; RED token ABSENT -> INVALID (analyzer-error),
  never PASS. Fails if an absent gate token reads as green (the most dangerous
  silent pass), a stale corpus is triaged as a code defect, or the split is wrongly
  read from the txt header instead of the JSON.
- **Expected-fail signature match, not any-failure.** An expected-fail scenario
  whose bug id targets the analyzer, failing on the analyzer -> EXPECTED-FAIL;
  the SAME scenario failing on a log-contract instead -> PARSEK-FAIL (a different,
  unexpected break). Fails if "expected-fail" swallows an unrelated regression.
  The per-token row: a spec quarantined with `subkind = "expectation"` and
  `mismatches = [<its defect's tokens>]` reads EXPECTED-FAIL when exactly those
  tokens fail, and PARSEK-FAIL when an unrelated extra token also fails (or a
  declared one stops failing); with no `mismatches` key the subkind-only match is
  unchanged. Fails if a per-token quarantine absorbs a second log-contract red.
- **Coverage computation.** Given specs + results + registry, a value covered by a
  PASS run shows `lastGreen`; a value covered only by a PARSEK-FAIL run shows
  `lastGreen=never`; a value with no covering spec is UNCOVERED; an XPASS surfaces
  its amber. Fails if a red run is counted as coverage (false "exhaustive" signal)
  or a genuinely covered value shows uncovered.
- **Flake computation + quarantine.** A (scenario, stage) with 3/10 INVALIDs over
  the window -> rate 0.30, `quarantined=true`; 1/10 -> not quarantined; 2 INVALID +
  1 KILLED out of 10 -> rate 0.30, `quarantined=true` (KILLED counts, N4); and a
  quarantined scenario with a subsequent quiet window stays `quarantined=true`
  (sticky, human-only unquarantine). Fails if the 20% threshold (plan section 10)
  is mis-evaluated, a KILLED-heavy scenario escapes quarantine, or a benched
  scenario auto-unquarantines on a window it never ran in.
- **Retry decision.** Driver-INVALID + policy `once` + attempt 1 -> retry; attempt
  2 -> no retry; PARSEK-FAIL -> never retry; KILLED -> no retry; analyzer-error /
  verifier-tooling INVALID -> retry the subprocess only, not a fresh boot (N6/S14).
  Fails if a real defect is retried into a false pass, or a transient boot flake is
  not retried (nightly noise).
- **Log-validation profile selection.** `expectations.recordings.count.max == 0`
  -> the harness passes the recording-rules suppression (REC-001/REC-003 off,
  SES/FMT/WRN on, B1); `count.max > 0` -> no suppression (REC rules mandatory); a
  KILLED attempt -> `-KilledRun` (SES-000/SES-001/REC-001/REC-003 off, FMT/WRN on,
  S13); both conditions together -> both profiles applied. Fails if a clean
  no-recording B10 run reds on REC-001/REC-003 (the flagship daily loop could never
  PASS), or a killed run reds on marker-pairing.
- **BATCH_COMPLETE / results / RED / analysis-JSON parsers.**
  `parse_batch_complete_line` extracts total/passed/failed/skipped/category/scene
  from the M-A3 `v1` line and REJECTS a future `v2` line (contract guard);
  `parse_results_failures` counts FAIL rows; `parse_analysis_red_token` reads the
  terminal `RED=` (anchored end-of-line, never an earlier literal);
  `parse_analysis_json` reads `failNonBaselined`/`staleNonBaselined` + the findings
  list (rule ids) from `.analysis.json` (S1) and drives the BASELINE-* precedence
  (S2). Fails if a `v2` line is silently misparsed by a v1 harness, a save leaf
  containing `RED=0` earlier in the header spoofs the gate, or the FAIL/STALE split
  is read from the txt header instead of the JSON.
- **Admission reuse.** `provlib.compare_manifest` over a drifted manifest returns
  the field diff the harness refuses on; identical -> admit. Fails if a drifted
  instance is admitted (certifies the wrong stack) -- guards the M-A6 seam reuse.
- **Run-lock reuse.** `provlib.acquire_lock` refuses a live foreign holder,
  reclaims a dead one. Fails if two harness runs both stage over one instance.

### Result / determinism tests

- **Result JSON round-trip + determinism.** Writing then reading a result yields an
  equal object; the same inputs produce byte-identical JSON (stable key order, no
  volatile absolute paths in the compared fields). Fails if result diffs churn or a
  field is dropped, breaking the coverage parser.
- **Coverage report stability.** The same specs+results produce byte-identical
  `coverage.json`. Fails if nondeterministic dict iteration reorders values and
  makes coverage diffs unreadable.
- **Schema gate.** A result / spec / manifest with a future `schema` is refused
  with a clear message, not mis-parsed. Fails if a schema bump silently mis-admits
  old data.

### Log-assertion tests (pytest over the harness log buffer)

- Every classify branch emits a `[Harness][...][Classify] verdict=<V> reason=<...>`
  line; the boot-crash / boot-timeout / kill / short-circuit branches each emit
  their line. Fails if a decision branch is silent (a scheduled unattended run
  would be undebuggable, the whole point of the harness log).
- XPASS emits the actionable amber line. Fails if an expected-fail-now-passing
  scenario leaves no trail telling the maintainer to remove the key.

### Operator-driven / fake-KSP integration (run.py shell)

Per the MEMORY note that an agent cannot pilot KSP, the LIVE end-to-end path is a
PENDING-OPERATOR runbook; the shell is additionally covered by a fake-KSP stub so
CI exercises the tail/kill/verify plumbing without a real game:

- **Fake-KSP happy path.** A stub process reads `parsek-test-commands.txt` and
  writes a scripted `parsek-test-responses.txt` (LoadGame OK, RunTests OK,
  FlushAndQuit OK) plus a synthetic KSP.log with a BATCH_COMPLETE line and a clean
  analyzer report; run.py drives it end to end -> PASS. Fails if the tail/dedupe/
  verify wiring mishandles a well-formed run.
- **Fake-KSP hang -> KILLED.** The stub never writes a RunTests response; the
  watchdog must kill the stub tree within budget and classify KILLED, and the
  killed-run log-validation mode must be selected. Fails if the harness hangs (no
  budget enforcement) or reds a killed run on marker-pairing.
- **Fake-KSP boot crash -> INVALID + retry.** The stub exits during boot-wait with
  no response; run.py must classify INVALID(boot-crash) and retry once. Fails if a
  boot crash wedges the run or is not retried.
- **Fake-KSP boot hang -> INVALID(boot-hang) + retry; slow boot -> no trip.**
  (`BootStallWatchdogSmokeTests`, thresholds shrunk through
  `Runtime.boot_watchdog_limits`.) `boothang` writes two lines and wedges with a
  stale MAINMENU line from a "previous run" already in KSP.log: the watchdog must
  fire on no-growth, classify INVALID(boot-hang) and retry once. `menuhang` boots
  to MAINMENU and wedges with no seam receipt (VB-1): the watchdog must fire on
  no-seam-receipt, classify INVALID(boot-hang) and retry once. `slowboot` grows
  the log slowly, writes MAINMENU and the seam's receipt, then goes silent longer
  than both thresholds before answering: the run must PASS with no boot-hang line.
- **Fake-mission UNMET -> the world-mutating tail is never written to the channel.**
  Over a fake mission scripted to ASSERT-FAIL (and, separately, to write no result at
  all) with an EVA-4-shaped tail, run.py must leave `EvaExit` and `CommitTree` OUT of
  `parsek-test-commands.txt` while still writing `StopRecording` and `FlushAndQuit`,
  keep the verdict INVALID with the mission subkind and still retryable, and record
  the omission in `driver.skippedTailSteps` + `verifiers.unmetMissionTail`. The
  assertion is on the COMMAND CHANNEL FILE, the only artifact that proves a command
  was never sent. Companion cells: a MISSION-OK run drives the FULL tail with no skip
  rows at all (the non-regression guard for every flown scenario), and
  `skipTailOnUnmetMission = false` restores the legacy full tail. Fails the moment the
  harness goes back to driving irreversible in-world verbs over a flight that never
  reached its envelope.
- **Fake-KSP refused seam step -> the rest is never written to the channel.**
  (`UnmetStepStopSmokeTests`, pure cells in `test_drive_stop.py`.) A seam-only spec
  whose `ListHandles` is REJECTED must leave the later `MissionMark` / `TimeJump` out
  of `parsek-test-commands.txt`, still write `StopRecording` and `FlushAndQuit`, keep
  the refusal's own subkind, and record `skippedTailSteps` (reason `step-unmet`) plus
  `verifiers.unmetStepTail.stoppedAt`. The control cell drives every step with no skip
  rows.
- **Fake-KSP multi-lane selection, pipelined vs serial.**
  (`PipelinedSelectionSmokeTests`, `PipelinedEdgeSmokeTests`,
  `PipelinedVerifyCopySetTests`.) Four scenarios through `_run_selection` both ways:
  identical result records, verdict set, retries (boot crash then PASS; a
  deterministic seam error never retried), summary and archive; the retry flies one
  lane later when pipelined; per-lane instance mutations at stage plus an audit hook
  on the worker threads prove no post-quit read reaches the live instance. Edge
  cells: a failed copy verifies in place; a lost lock lands the lane in work, ends an
  owed retry on attempt 1 and refuses the rest.
- **PENDING-OPERATOR live smoke (once, before nightly is trusted).** On a
  provisioned stock-minimal instance, run the daily selection: confirm the harness
  admits the instance, stages the fresh-career fixture, boots via the seam
  `LoadGame`, self-fires (or drives) the `RecordingInvariants` batch, quits via
  `FlushAndQuit` / autorun-exit, runs the analyzer in Forbid (`RED=0`), the log
  validation with the recording-rules suppression on (the daily loop is a
  `count.max == 0` no-recording scenario, so REC-001/REC-003 are suppressed and the
  clean run PASSES rather than falsely redding, B1) and killed-run mode off, and the
  results parse, and writes a PASS result + a coverage line. Grep evidence: the
  `[Harness]` launch/verdict lines, the
  `BATCH_COMPLETE v1 ... failed=0` line, the `RED=0` analyzer header, and the
  written `harness/results/<runId>.json`. Then force a KILLED (a deliberately
  over-budget scenario) and confirm the KILLED verdict + killed-run log mode + the
  collect-logs snapshot. This is the first fully-unattended KSP-open cycle the plan
  section 11 Phase 2 exit criterion names.

## Deferred Items and Open Questions

Recorded so they are not lost; none blocks the v1 seam-driven daily loop.

- **Autopilot driver kind (M-B1).** The `autopilot` driver is reserved and
  rejected by v1 validation; kRPC + MechJeb flight, the mission library, and craft
  staging land with M-B1. v1 delivers the daily tier (inject, boot, batch, exit,
  analyze) with zero flying.
- **World-diff / ledger oracle verifier (M-B2).** The `[expectations.world]` /
  `[expectations.route]` blocks parse and validate today but are SKIPPED by the v1
  verifier chain; the CareerSaveParser world-diff and the action-manifest ledger
  oracle land with M-B2, at which point the reserved blocks activate with no spec
  format change.
- **Rewind / loop expectations (M-C2).** `[expectations.rewind]` /
  `[expectations.loop]` are reserved; the seam verbs that drive them
  (`InvokeRewind`, `StartLoopPlayback`, `TimeJump`) are M-A2 RESERVED verbs, so v1
  spec validation rejects a step using them. They activate when M-A2 implements the
  verbs and M-C2 adds the verifiers. UPDATE 2026-07-31: `InvokeRewind` / `TimeJump`
  implemented with M-C1, and the `rewind` half ACTIVATED with the M-C2 save-parse
  verifier (chain row 7b, report-only until a block arms `gating = true`). `loop`
  stays reserved. UPDATE 2026-08-08: the LAST of the three verbs,
  `StartLoopPlayback`, is now implemented too (the player-workflow lane's promotion,
  alongside `EnterWatchMode`), so the `loop` block's blocker is no longer the verb -
  it is that no `loop` VERIFIER exists and no committed spec declares the block.
  UPDATE 2026-09-02: the PLURAL `[expectations.routes]` block ACTIVATED on the
  same save-parse verifier (the `ROUTES` node; first declarer
  `V18T-depot-route-ts-arrival`, armed). It is NOT the reserved SINGULAR
  `[expectations.route]` named above, which was always a hold-reason-string
  surface and stays reserved with zero declarers; `validate_spec` now WARNs on
  the singular so a one-character slip cannot look like an armed gate.
- **Multi-session orchestration (M-C1).** v1 runs one KSP process per scenario
  attempt. Fly-commit-restart-observe cycles (re-fly merges, routes, synodic
  cadence, loop self-overlap) need the multi-session primitive; the result record
  and coverage schema already carry `attempt` and per-step detail that a
  multi-session extension will build on.
- **The two dev-script switches** (`-FreshSaveGate` on `analyze-recordings.ps1`,
  `-KilledRun` on `validate-ksp-log.ps1`) are the only non-Python additions M-A5
  needs; both are additive and inert by default. They are called out here rather
  than assumed so their tiny production-adjacent surface is reviewed with this
  module.
- **Q1: budget timing uses wall-clock.** The watchdog uses host wall-clock; an NTP
  jump mid-run could distort a budget. Low impact on a scheduled dev PC; a
  monotonic source is the harden.
- **Q2: process-tree kill portability.** v1 targets Windows (KSP + the dev PC);
  the process-tree kill is `taskkill /T`. A future Linux/Proton path needs a
  process-group kill; scoped out.
- **M-A5.1: explicit seam per-step `budget=` argument.** v1 lives within the seam's
  fixed 600s fallback deferral ceiling (spec caps RunTests budgets at 540s, S8);
  threading the spec's per-step budget down to the seam command so the seam adopts
  it is deferred to M-A5.1.
- **M-A5.1: subprocess-scoped tooling retry (v1 adaptation 4). REVISION: landed.**
  The verifier-chain prose above (S14, edges 12/30) describes a retryable tooling /
  analyzer-error INVALID as "re-running only that verifier subprocess, not a fresh KSP
  boot". M-A5.1 now does exactly that: a wedged `analyze-recordings.ps1` /
  `validate-ksp-log.ps1` subprocess (a tooling fault, NEVER a Parsek verdict -- an
  analyzer RED=1 is a verdict, an analyzer CRASH / no-gate-token is tooling) is
  re-invoked ONCE over the already-produced save/log before the whole-attempt retry
  burns a fresh ~10-min boot. The scope decision is the pure `hlib.classify_retry_scope`
  (stages `analyzer`/`logValidate`, subkinds `tooling`/`analyzer-error`); the re-run is
  behind the `Runtime` seam; BOTH attempts' outcomes are logged so a subprocess retry
  never masks nondeterminism. The whole-attempt retry policy + INVALID taxonomy are
  unchanged: a subprocess re-run that ALSO faults falls through to the existing
  `_run_scenario_with_retry` whole-attempt path.
- **M-A4 / M-B5: preset-scoped injection.** `injectedRecordings` in v1 is
  `none | all-synthetic` (S4); a named corpus/preset subset lands with the M-A4
  harvest queue and the M-B5 preset library.
