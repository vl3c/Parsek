# harness/ - Parsek automated-testing module

For WHAT IS DONE / PROVEN / GATED across the whole initiative (modules,
test cases, roadmap), see `docs/dev/autotest-status.md` - the single status
authority. This README owns module MECHANICS only.

This directory is a self-contained module. It is designed so it could later be
split into its own repository and consumed by Parsek as a git submodule at this
same path. Keep it that way.

## Ownership boundary

Everything the harness fetches or generates lives UNDER `harness/`:

- Code: `run.py`, `lib/` (`hlib.py` pure decision library + `oracle.py`, the
  M-B2 pure ledger oracle, + `saveparse.py`, the M-C2 pure save-structure
  parser/evaluator behind the `saveParse` verifier row - `[expectations.rewind]`,
  `[expectations.recordings.structure]`, the gate-12
  `[expectations.recordings.points]` block that asserts recordings actually
  RECORDED something rather than merely existing as `.prec` files, and
  `[expectations.routes]`, the SUPPLY-ROUTE block over the `ROUTES` /
  `DORMANT_ROUTES` nodes: route count, statuses by `RouteStatus` NAME, stops,
  SOURCE rows, origin / destination bodies, route-id and endpoint-pid identity,
  plus a `codecRejects` counter for a route the game would DROP on the next
  load. There is deliberately NO escrow facet - `RouteStore`'s `cargoEscrow` is
  pure RAM and no save carries it; and `[expectations.recordings.sampling]`,
  the recorder SAMPLING-QUALITY block measured by `samplingq.py` over the
  produced save's `.prec.txt` mirrors: every gap of the focused vessel's
  absolute per-frame sections held to the declared `samplingDensity` preset's
  min / max / threshold bounds with a one-physics-frame allowance of
  `0.02 * rate`, the rate per gap read off the recorder's `warpRuns=` token on
  `TrackSection closed:` - see "Recording under physics warp" below),
  + `raceparse.py`, the pure race evaluator (multiplayer plan T-05) behind
  the `raceParse` verifier row (T-38, see "The raceParse row" below):
  `collect_rival_ids` reads the
  rival player, recording and tree ids off a shared-folder listing,
  `leak_scan` searches every file of a produced save outside `Parsek/Race/`
  for them (file names, text with the ConfigNode path of the line, raw binary
  bytes, and the inflated text of `PSN0` snapshots), and `save_equivalence`
  diffs two produced saves canonically under the pinned `EQUIVALENCE_MASK`
  (UT values within a tolerance, values that differ by nature ignored, each
  entry with its written reason; owner question Q-13 option (a)); statuses
  PASS / FAIL / VACUOUS (no rival id) / ERROR (a save that cannot be read
  whole never reads clean); `evaluate_race_parse` is the row's evaluation over
  every save a race lane produced,
  + `racefolder.py`, the other half of that row (T-38): `scan_folder` reads the
  shared folder and names everything private in it, by lists of the files, nodes
  and keys that the exporter may write and by what the lane's own saves hold,
  + `racestructure.py`, the structure facets of that row (T-21): whether what
  each player shared holds together (the chain of standings, the newest whole
  one, the files it names, the save's own copy), held against the windows of
  `[expectations.race.structure]`,
  + `rendercompose.py`, the M-A7 pure render-composition parser / clock-math
  re-derivation / RC-* rule set behind the `renderCompose` verifier row
  (`[expectations.renderComposition]`, evaluated over the produced
  `parsek-render-manifest.txt`; REPORT-ONLY, no committed spec arms it),
  + `ghostlife.py`, the pure flight-scene ghost-lifecycle parser/evaluator
  behind the `ghostLifecycle` verifier row (`[expectations.ghostLifecycle]`:
  GhostRenderTrace MeshSpawned/MeshDestroyed per-recId spawn/destroy balance,
  spawn-census window, `spawnLines` / `destroyLines` line-count windows (the
  repeat-replay leak the set-based balance cannot see; on a looping lane only
  with the v2 producer's overlap destroy lines; never honest when copies are
  alive at log end - killed run, no teardown - or when tracing was enabled
  mid-run), zero-spawn vacuity floor, and
  (v2) `destroyedReasons.required`, per-vessel-name `vessels` windows and the
  `phase=LoopCycle` census (`cycleLines`), and (v3) the `attitude` sub-table
  over the `AfterUpdate` lines' `dRotDeg=` attitude residual (`maxRotDeg`
  ceiling, `minSweepDeg` rendered-rotation floor, `resolvedLines` window, per
  `rotRef` `refs`); REPORT-ONLY unless armed via
  `GHOSTLIFE_ARMED_SPECS` - empty as shipped),
  + `flightcensus.py`, the flight-scene ghost census behind the `flightCensus`
  row (`[expectations.flightCensus]`: the mod's `[GhostCensus]` lines name every
  recording a clock puts on screen with its state, its visible parts and the
  reason when it is not drawn; keys `missing`, `vessels`, `partsWhole`,
  `allowedSkipReasons`; REPORT-ONLY unless armed via `FLIGHTCENSUS_ARMED_SPECS`;
  docs/dev/done/plans/flight-ghost-census.md),
  + `partparity.py`, the pure part ghost parity verifier behind the
  `partParity` row (docs/dev/design-part-ghost-parity.md sections 5, 6, 10):
  run.py's harvest leg MOVES each `<instance>/parsek-partparity/<label>/` a
  lane's `PartParitySweep` steps name into `results/<runId>_partparity/`
  right after the drive, inside the lock (own retention pass; only the
  manifest and the sidecars reach the results archive), and the row judges it
  there: a bad control, a Python recompute of the shape measures that
  disagrees with the C# sidecar, an unfinished sweep, a sweep the C#
  host-integrity guard stopped (the host broke, deorbited or vanished), or a
  state run where more than half of one family's state cases failed their
  press or timed out (design D.6) is a terminal `INVALID(parity-controls |
  parity-instrument | parity-incomplete | parity-host-damaged |
  parity-state-press)` from the
  start; the per-part verdicts are REPORT-ONLY unless armed via
  `[expectations.partParity] gating = true` (the roster
  `PARTPARITY_ARMED_SPECS` in `lib/test_hlib.py`); armed, the P5 regression
  gate reds `PARSEK-FAIL(part-parity)` on a measure that drifted past its
  tolerance from the committed baseline `partparity/baseline-<profile>.json`
  or a fail the accepted list `partparity/accepted.toml` does not cover
  (writer and checker `tools/part_parity_baseline.py`, see "The part parity
  baseline" below); a mod pack's label has the read list
  `partparity/read-<profile>.json` instead (`partparityread.py`),
  + `careercmp.py`, the pure career comparer behind the `careerCompare` row
  (`[expectations.careerCompare]`: a reference save and its rewind /
  fast-forward candidates, diffed facet by facet; REPORT-ONLY unless armed
  via `CAREERCMP_ARMED_SPECS`; see "The career-compare row" below),
  + `soakcheck.py`, the pure leak-soak judge behind the `soak` row
  (`[expectations.soak]`: the `memprobe` lines a lane's `MemoryProbe` steps log,
  judged across repeated cycles; REPORT-ONLY unless armed via
  `SOAK_ARMED_SPECS`; see "The soak row" below),
  `provision/` (`provlib.py` pure, `provision.py`
  shell), `missions/` (M-B1: mission shells + `lib/mlib.py` pure mission
  decisions + `bootstrap_venv.py`), and their `test_*.py`. run.py drives
  seam-only scenarios AND autopilot scenarios (the mission handoff spawns the
  mission subprocess with the venv python; venv admission runs at pre-launch
  ADMIT), plus the M-B2 ledger-oracle verifier (pre-launch seed baseline,
  per-run action manifest, expected-vs-save diff -> PARSEK-FAIL(ledger) on
  hard drift). On an autopilot scenario whose mission step comes back UNMET,
  run.py drives the CLEANUP tail steps only (`hlib.SEAM_VERB_TAIL_ROLE`;
  design-autotest-harness-core.md "The unmet-mission tail"), so a scenario
  whose tail contains irreversible in-world verbs cannot fire them over a
  flight that never reached its envelope. The same cleanup-only tail follows
  any seam step whose miss already makes the attempt a driver-stage INVALID
  (design "The unmet-step stop"), so a refused step no longer drives the rest
  of the spec into its timeouts.
- Declarative inputs: `scenarios/*.toml` (incl. `[expectations.ledger]`),
  `coverage/registry.toml`, `provision/pins.toml`, `provision/profiles/*.toml`,
  `missions/<name>.schema.toml` + `missions/requirements.txt`.
- Generated per-run (gitignored): `results/<runId>.json` + `<runId>.manifest.json`
  + `<runId>_mission.json`.
- The runId is `<UTC minute>_<scenarioId>[_run<N>][_a<N>]`. Every per-run
  artifact is keyed by it ALONE, so it is resolved against what `results/`
  already holds rather than assumed free (`hlib.resolve_run_id` over
  `hlib.claimed_run_ids`), then STAKED (`results/<runId>.claim`,
  exclusive-create, never reaped) so two CONCURRENT invocations cannot both take
  a free id: a second run of one scenario inside the same minute
  takes `_run2` and run.py Warns naming both ids -- it never overwrites an
  earlier run's result JSON, `_shots` dir, `_save` / `_save-<suffix>`
  snapshot, `_race` snapshot or contact sheet.
  `_a<N>` is a
  different axis: the `[retry] policy` re-flying ONE run, which deliberately
  shares the stem and is distinguished by the attempt suffix.
- Caches + scratch (gitignored): `provision/.cache/` (release zips, the
  module-owned git source clones `krpc-src` / `krpc_mechjeb-src`, kRPC compile
  refs, the built `TestingTools.dll`) and `provision/.stage/`.
- Shared artifact cache (umbrella root, outside git):
  `<umbrella>/automation/.artifact-cache/<sha256>`. DOWNLOAD looks each pinned
  release zip up there by its committed sha256 before downloading, re-hashes the
  entry on every use (a mismatching entry is ignored and replaced), and populates it
  from every verified download, so a fresh worktree provisions without the network
  once any worktree has. Seed it from zips you already have, without the network:
  `python harness/provision/provision.py --seed-cache-from ../Parsek-<other>/harness/provision/.cache`
  (only files whose hash matches a pin are copied; exit 0 means every pinned
  artifact is cached). Contract: `docs/dev/design-autotest-stack-setup.md` ->
  DOWNLOAD.
- Generated outputs (gitignored): `results/`, `coverage/coverage.*`, `flake.json`.

Provisioned KSP instances live at the umbrella root under `automation/`
(gitignored), NOT here. The dev KSP install (`../Kerbal Space Program/`) is a
documented READ-ONLY source (never written).

## The only reach-out into Parsek

The harness consumes a fixed Parsek-repo contract surface (which would remain in
the Parsek repo under a submodule split): `scripts/analyze-recordings.ps1`,
`scripts/validate-ksp-log.ps1`, `scripts/inject-recordings.ps1`,
`scripts/collect-logs.py`, the dotnet-test-hosted `Parsek.Analyzer`, the deployed
`Source/Parsek/bin/Debug/Parsek.dll` under test, and the launch-time seam/hooks
env contracts (`PARSEK_TEST_COMMANDS`, `PARSEK_AUTORUN_TESTS`, etc.).

Do NOT add new reads or writes outside `harness/`, `automation/`, the target
instance, the read-only dev KSP install, or that contract surface. The pinned
kRPC / KRPC.MechJeb git sources are cloned into `provision/.cache/<comp>-src`
(NOT the umbrella `mods/` clones); `--krpc-src <path>` optionally overrides the
kRPC source with an existing clone.

The instance's kRPC `PluginData/settings.cfg` is OWNED by the provisioner: every
provision/repair pass overwrites it with the complete golden template
(`provlib.KRPC_GOLDEN_SETTINGS_LINES`), discarding any hand or in-game edits by
design - a PARTIAL file zero-defaults every omitted key and silently disables
all RPC execution (maxTimePerUpdate=0). Tune kRPC by editing the template, not
the instance file.

Full enumeration + submodule split recipe:
`docs/dev/design-autotest-stack-setup.md` ("Module boundary and submodule
readiness"), cross-referenced from `docs/dev/design-autotest-harness-core.md`.

## Live observability (what is the run doing RIGHT NOW)

The observability surface for a running (or just-finished) mission flight,
newest-first (design authority: `docs/dev/design-live-observability.md`):

- `results/<runId>_mission.stdout.log` - the LIVE mission log. Written
  unbuffered by the mission subprocess, so its tail is current to the last
  poll frame (~0.5 s). Line format `[Mission][LEVEL][Phase] message`;
  telemetry lines are rate-limited to ~1 Hz, phase transitions / actions /
  [Plan]/[Point]/[Throttle]/[Warp] events are loud one-shot lines.
- `results/<ts>_harness.log` - the per-invocation harness log (which step the
  orchestrator is in; the mission stdout is folded in AFTER the mission
  exits, so mid-flight you read the mission log directly).
- `results/<runId>_status.json` - the live status file (Phase 2, shipped):
  every production mission rewrites it atomically every ~2 s with the
  decoded snapshot, the machine decision state (phase, rounds,
  planAttempts, bodyBlank, burn latches, warp commands), and the last 10
  sparse events. The status CLI prefers it when fresh and falls back to
  log parsing (older runs / a stalled mission process).
- In-log observability (Phase 2): a ~5 s rate-limited `machine phase=...`
  decision-state line, a trailing `ut=` token on the telemetry line, loud
  `gate <field> old->new | <snapshot values>` lines on every machine
  latch/gate flip, and a 20-frame `window dump` (compact one-line-per-frame
  ring buffer) on phase transitions / flakes / vessel-lost / gate flips.

`status.py` renders all of that as one panel so an operator report ("looks
stuck at 1x", "warp oscillating") maps to machine state in ONE step:

```
python status.py                    # newest run, one shot
python status.py --watch 5         # re-render every 5 s
python warp_audit.py results/<runId>_mission.stdout.log   # no-1x-coast PR-gate audit
python warp_audit.py <log> --fail-on-violation            # exit 1 on any 1x coast segment
python status.py --run 2026-07-22_1210    # a specific run (prefix ok)
python status.py --raw 40          # last 40 raw mission-stdout lines
python status.py --head 650        # REPLAY: panel as of the first 650 lines
```

The panel shows: scenario + attempt + run age, log liveness (last-write age),
current phase with time-in-phase (game est. via the time-to-SOI drift, wall
est. via the 1 Hz telemetry cadence, budget from the scenario TOML), the last
telemetry line decoded one labeled field per line, the last sparse events,
the full phase history with durations, and a heuristic WHAT IS IT DOING line
(e.g. it names a PLAN-CORRECTION over-cap plan-removal loop -- which looks
like a silent 1x hang in game -- and predicts the fall-through time).
Stdlib only; parsers are pure functions tested in `lib/test_status.py`.

### The paused-clock watchdog (a game parked behind a stock dialog)

Every mission phase budget is GAME time, so a paused game stops all of them.
Stock KSP opens `FlightResultsDialog` about 60 s after the active vessel is
destroyed and pauses the game, which used to leave the mission polling frozen
telemetry until its WALL budget ran out (RB-1 `2026-09-27_1353` lost about
1,100 s). The fly loop now feeds `mlib.paused_clock_step` on every poll: when
`KRPC.Paused` reads true on every poll for `mlib.PAUSED_CLOCK_WALL_SECONDS`
(15 s) of wall time with UT unchanged, the mission ends as a vessel loss,
`MISSION-ASSERT-FAIL` with a reason starting `vessel-lost (paused-clock: ...`
(INVALID(mission), retried once like every other vessel-loss terminal). The
log shows `gate paused-clock armed`, then `cleared` or a `[Warn]` `gate
paused-clock TRIP | frozenUt=... pausedFor=...`. The pause RPC is spent only on
a poll whose UT did not move. It never trips while a native warp runs (the
warp watchdog owns pauses then), after a seam step (perform() blocks for the
whole step, so the watch re-arms), when the machine state declares
`game_pause_owned` (no mission does today), or on an unread pause state.

### The boot-stall watchdog (a KSP that hangs before MAINMENU)

A KSP that wedges during its own boot used to be noticed only when the first
LoadGame step's wait ran out: 660 s, then a non-retried `KILLED(budget)` (H69
`2026-10-12_0623`, KSP.log stopped 1 s in at `Load(Assembly): MechJebLib`).
`run.py`'s `BootWatch` now tails THIS launch's KSP.log from launch until the seam
has acknowledged the first command (the `Scene Change : From LOADING to MAINMENU`
line and then the seam's `[TestCommands] recv id=` receipt, or any seam response)
and kills the process tree when the log has not grown for 90 s
(`hlib.BOOT_STALL_NO_GROWTH_SECONDS`) or MAINMENU has not appeared within 240 s
(`hlib.BOOT_MAINMENU_DEADLINE_SECONDS`; 600 s on `modded-bluedog`, whose 2.6 GB of
textures are not measured yet, and on `stock-nofixes`, which boots without the fast loader; `BOOT_MAINMENU_DEADLINE_BY_PROFILE`). Between MAINMENU and the receipt only the
90 s no-growth rule applies (rule `no-seam-receipt`): VB-1 `2026-10-09_0755` went
silent 0.5 s after MAINMENU, the seam never received LoadGame, and the run waited
out 660 s as a non-retried KILLED. The attempt is `INVALID(boot-hang)`, an
environment fault retried once like `boot-crash`, so a hung boot costs at most
240 s plus a retry instead of 660 s and a lost lane. The harness log carries
`[Boot-Wait] boot-hang: rule=<no-growth|no-mainmenu|no-seam-receipt> stall=<s> ...
lastLine=...`, and the result JSON a `driver.bootHang` record; a normal boot logs
`boot at main menu` and then `boot ready via=seam-receipt elapsed=<s>`, after which
the watchdog is off for the attempt. The
previous run's KSP.log (still on disk at launch) is never read as this boot's.
After this kill (and after a budget kill) the harness waits up to 30 s for KSP to
actually exit (`run.KILL_EXIT_WAIT_SECONDS`), so the retry's zombie preflight does
not refuse a still-dying KSP as `INVALID(instance-busy)`; past the bound it Warns
and carries on.
Thresholds come from 115 archived boots: MAINMENU at 23.6-42.1 s (median 23.8 s),
longest pause between two boot log lines 5.6 s. Contract:
`docs/dev/design-autotest-harness-core.md`, "Driving the seam".

### A game that stands still (`tools/hang_dump.py`)

A KSP that freezes ends as `KILLED` (or `INVALID(boot-hang)`), and the kill takes every trace of the
cause with it. So right before each such kill `run.py` looks at the instance's KSP.log and Player.log
(`Runtime.capture_hang`): when neither was written for 60 s (`hangdump.SILENT_SECONDS`) it takes the
evidence first, up to about 7 minutes, normally under one. A game that still logs is killed at once, as before.

What it takes, into `<umbrella>/logs/dumps/<YYYY-MM-DD>/<runId>/`:

- `report.txt`: read this. Whether the main thread runs (a loop) or waits, which threads used CPU or moved
  between three listings, and every thread's stack with the functions of the mods and of KSP named.
- `stacks-1..3.txt`: what the debugger printed (`cdb -pv`, attached without stopping the game for good). For
  a `UnityPlayer` function the report adds the plain offset, to be looked up with Unity's symbols later.
- `small.dmp`: threads, handles and the memory the stacks point at. `PARSEK_HARNESS_HANG_FULL_DUMP=1` asks for
  everything instead (17 GB on the modded copy), written only when 20 GB stay free after it.

The debugger knows no Mono, so a mod's function is a bare address to it. The tool reads Mono's own table of
compiled methods out of the game's memory (read only, nothing runs inside the game) and takes the place of
each field from the accessor functions of the `mono-2.0-bdwgc.dll` the game runs; a DLL of another shape gives
a report without names, with the reason in its `compiled methods:` line. Below a thread's frames come the
return addresses found in its raw stack: the debugger often loses its way at the first mod function, this does
not, but one left behind by an earlier call can be among them.

The harness log has `[Hang]` lines, the result JSON `driver.hangEvidence`. It never changes a verdict and never
fails a run. It needs cdb (Windows SDK, "Debugging Tools for Windows"); `PARSEK_HARNESS_NO_HANG_DUMP=1`
switches it off. A dump holds the owner's save: it stays on the PC and never goes to GitHub.

By hand, on a game that runs (each listing stops it for a second or two):
`python tools/hang_dump.py --instance <install dir> --pid <pid> --label <name> --no-dump`.
Decisions and decoding: `lib/hangdump.py`.

### The chute-unobservable terminal (a pad hop watching the wrong parts)

B1, SBR (through B1) and EVA-4 build their runner with `read_chute=True`, and the
snapshot carries that as `chute_read_on`. If the chute read returns "" (no
readable parachute) on the DESCENT-entry frame AND the frame before it, the
machine ends the mission BEFORE the arm: `MISSION-ASSERT-FAIL` with a reason
starting `chute unobservable (part identity?)`, INVALID(mission) at the harness
like any vessel-loss terminal. That is the RB-1 `2026-09-27_1353` shape (a
fixture whose part identities kRPC read off a clone: `on 0 parachute(s)`, then a
230 m/s impact). One faulted read does not trip it, and the post-landing recovery
frames never reach it. The runner's `deploy_chute` action now logs `[Chute]
deployed N parachute(s)` (Warn on 0 or on a raise). Contract: edge case 22 of
`docs/dev/design-autotest-mission-library.md`.

## Flight efficiency (where the wall time goes)

`tools/flight_efficiency.py` measures the REAL-TIME cost of finished runs: how
much mission wall time ran at 1x while nothing happened, how much ran at a rails
factor below the altitude-legal one, which 1x stretches were real burns, and what
the harness spent outside the mission. It only reads run artifacts (no flight,
no KSP, no change to any result); pure core `lib/flighteff.py`, thin shell
`tools/flight_efficiency.py`, tests `lib/test_flighteff.py`.

```
python tools/flight_efficiency.py                                  # this worktree's results/ + the archive
python tools/flight_efficiency.py --run-id 2026-10-01_1231_B11-mun-orbit
python tools/flight_efficiency.py --results-glob "C:/.../Parsek-*/harness/results" \
    --since 2026-10-01 [--scenario B11-mun-orbit] [--per-run] [--top 10] [--json-out eff.json]
```

Run ids carry the UTC date and minute (`run.py` stamps them with
`datetime.now(timezone.utc)`, `hlib.RUN_ID_TIMESTAMP_FORMAT`), so `--since` filters by
UTC date: a run started at 01:30 local in UTC+3 is filed under the previous day.

Inputs per run, each optional: `<runId>_mission.stdout.log` (telemetry, phase
changes, warp actions), `<runId>_mission.json` (`warpUtilisation` calibrates the
wall clock per phase visit), `<runId>.json` (startedUtc / endedUtc / attempts /
driver steps), `<runId>_shots/KSP.log` (local wall stamps of boot, scene changes
and every seam command), and the `<stamp>_harness.log` that wrote the result
(lock, retry and `[Cost]` facts; run.py logs no wall stamps). A run with neither
a mission log nor a KSP.log is skipped with a reason; a run seen in several
worktrees is analysed once (the copy with the most artifacts wins).

With no `--results-dir` / `--results-glob` it also reads the machine-wide
results archive (next section), whose KSP.log is `KSP.log.gz` and is read through
gzip. `--archive-dir DIR` adds an archive to an explicit selection;
`--no-archive` drops it.

The estimation contract (full text in the `lib/flighteff.py` docstring):

- Each telemetry interval lands in exactly one bucket: `idle` (1x, orbit static
  within 1 m, outside any atmosphere and off the ground), `lowWarp` (rails below
  the legal factor from mlib's `STOCK_WARP_ALTITUDE_LIMITS`), `physicsWarp` (any
  PHYSICS warp above 1x: the policy's 4x PARK / kx COAST dwells, the DIY flip, and
  kRPC `WarpTo`'s own PHYSICS x3-4 tail; shown as its own column and total, never
  recoverable), `burn` (1x with a changing orbit; `thr=` is never read, MechJeb
  owns the throttle), `atmoOrGround`, `warped`, `unclassified`.
- Idle is split by a deterministic cause: dwell phase, attitude-align (apErr
  above 5 deg), waiting-for-node, soi-approach, coast-to-apoapsis,
  coast-to-entry, coast-to-periapsis, other-coast.
- Native warp_to ramp. While a kRPC native `warp_to` is running (the telemetry
  `warpTo=` target is ahead of ut) the game steps its own rate down as the target
  nears: kRPC asks for a rate of the seconds left and KSP eases between stock rates.
  There the target is also capped at the best stock rails rate at most seconds left
  / 2 (`NATIVE_WARP_RAMP_SECONDS`, `flighteff.native_warp_cap`; 2 s is the smallest
  constant under which no ramp-down frame of the 2026-10-11 archive reads low), and
  an interval at or above that cap is `warped`, not `lowWarp`. A native ramp-UP
  frame below the cap still reads low (the 10 s overhead absorbs it), and rails
  with no `warpTo=` (a machine `set_rails_warp`, MechJeb autowarp) is measured
  against the legal rate exactly as before.
- Recoverable per contiguous idle / lowWarp run = wall - game / target rate - a
  fixed 10 s ramp-and-settle overhead, floored at 0. The target is the best legal
  rails rate at the run's minimum altitude, except attitude-align (4x physics,
  because rails warp freezes rotation) and the POLICY-AWARE targets: B5's PARK
  dwell and kx's COAST wait run at 4x physics warp by policy (the recorded
  coverage needs per-frame physics), so their target is 4x, not rails (scoped to
  the `b5_decide` / `kxrw_decide` machines; PARK and COAST name other machines'
  phases too). The ideal assumes a warp-to that lands exactly on the next event,
  so treat the figure as an upper bound on what a warp policy can win.
- By design. 1x time the mission warp policy keeps on purpose is estimated the
  same way but reported as `byDesign`, beside the recoverable total and never in
  it (per phase, run, cause and lane; recommendation rows carry `byDesign: true`
  and `byDesignReason` and print in their own "BY DESIGN (not counted)" section).
  The policy table (`flighteff.BY_DESIGN_POLICY`): B4's DEORBIT attitude slew
  (rails freezes rotation), the m3 HOLD-DEPART / HOLD-ARRIVE / HOLD-PARK render
  holds, TRANSFER-BURN node waits (not held: a held TLI moved B13's landing site),
  MJ-ASCENT's node wait and coast to apoapsis (MechJeb's ascent executor
  cancels a second warp), and BDOCK's STATION-ASCENT / INT-ASCENT node waits (the
  same MechJeb ascent, engaged on both legs). Plus the capture lead: a CAPTURE-BURN node wait whose
  node is at most `NODE_WAIT_ORIENT_LEAD_SECONDS` (120 s) + the hold's 5 s
  arrival tolerance + the half burn away is the executor's align-and-settle after
  the hold released, so only the earlier seconds stay recoverable. The half burn
  comes from the machine's own `node-wait: ... halfBurn=` action line; a visit
  without one (a pre-policy run, or no hold) uses the constants alone, short by
  the half burn (~10 s on a Mun capture). And the BDOCK rendezvous lead (the
  `bdock_decide` / `sdock_decide` / `rdock_decide` machines only): the RENDEZVOUS
  hold rails-warps to node UT - half burn - 120 s (earlier when the 5 km
  closest-approach guard clamps it) and cancels 15 s before that target
  (`RV_WARP_ARRIVAL_TOLERANCE_SECONDS`, which dodges kRPC WarpTo's PHYSICS tail),
  so a RENDEZVOUS node wait is by design from the hold's warp target - 15 s on.
  The target comes from the hold's `warp_to_ut` action for that node (matched by
  `nodeUt=` within 1 s); a declined or window-capped hold uses its `node-wait:`
  text (nodeUt - halfBurn - 120, or the ca-clamp UT when earlier, - 15); a node
  with no hold line (a pre-hold run) uses nodeUt - 135 s, short by the half burn.
  Each such node prints a `rendezvous lead:` line and a `rendezvousLeads` entry on
  its phase row. The capture hold releases 5 s before its target, the rendezvous
  hold 15 s; each lead uses its own machine's tolerance. The lead constants and the
  4x index are mirrored from mlib and pinned by `lib/test_flighteff.py`.
  Plus the MechJeb executor settle (any machine, any phase): in a visit with no
  `node-wait:` hold line, a 1x waiting-for-node stretch that ends in the
  executor's OWN rails warp resuming (the next sample is RAILS above 1x with no
  `warpTo=`, and the machine issued no warp_to / warp_to_ut / non-zero
  set_rails_warp or set_physics_warp during the stretch) is MechJeb's
  AlignedAndSettled gate at ignition - 600 s, not a missing warp
  (`flighteff.EXECUTOR_WAIT_REASON`). A stretch ending in a burn, a phase change,
  the log's end or a machine warp keeps its classification, and a visit with a
  hold line is left to the leads. And the docking autopilot (the
  `bdock_decide` / `sdock_decide` / `rdock_decide` machines only, the rendezvous
  lead's scope): the DOCK phase is MechJeb's docking autopilot closing on the port
  at `dockSpeedMetersPerSec` (default 0.5 m/s), so its 1x coast is by design and
  the lever is that spec key (`flighteff.DOCK_AUTOPILOT_REASON`).
- Outcome-sensitive. CIRCULARIZE node waits (B22) stay recoverable, but the row
  carries `outcomeSensitive: true` and says a warp there may move the outcome;
  the owner kept them recoverable (2026-10-03), a backlog target that needs a
  verification flight before any warp. B22 now holds the park round-out behind
  `circularizeNodeWaitWarp` (pending that re-fly): in a CIRCULARIZE visit whose
  own `node-wait:` action line printed a half burn, the wait inside the capture
  lead formula (120 s + 5 s + half burn) is by design and prints a
  `circularize lead:` line; a visit without such a line gets no lead.
- Long burns (60 s or more of 1x with a changing orbit) are reported as
  physics-warp candidates with an optional x2 saving that never enters a total.
- Blocking `warp_to` hops emit no telemetry; such a gap is bucketed `warped` and
  given the wall its visit leaves over, and a hop whose effective rate is below
  half the legal one is flagged `slow-warp-to-gap`.
- Overhead rows tile startedUtc..endedUtc (the KSP.log local clock is aligned to
  UTC by an offset rounded to the quarter hour, out-of-order mod stamps are
  skipped): preLaunch, kspBoot, seamSteps (per verb), seamGaps, missionEnvelope
  and its spawn/connect residue, quit, postQuitTail. A missing anchor reports
  unknown, never a guess; run.py never waits on the machine lock, so there is no
  lock-wait row.

Each recommendation names its code site: the mission shell and the mlib state
machine that drives the phase, plus the spec `missionParams` keys that control it
(`lib/test_flighteff.py` pins every named key to a `params.get` in mlib).

### Authoring a fast lane (checklist for every new spec)

Owner directive 2026-10-14: a new lane ships with the speed work already done, so no
later efficiency pass has to revisit it. The 2026-10-11..14 passes (PRs #2080-#2095) are
where each item below came from. Apply every item that fits the lane, and say in the
spec header which ones were considered and not applied, and why. The bar is the owner's:
the lane must still pass and still catch the bugs it exists for; faster is better within
that.

1. **Reuse a flight before adding one.** If the new lane's flight is a prefix of (or
   identical to) an existing lane's flight on the same fixture, add its expectations,
   tokens and `[dimensionsCovered]` claims to that host instead of writing a new spec
   (the shared-flight merges, #2094; audit
   `docs/dev/research/harness-dwell-and-shared-flight-audit-2026-10-14.md`).
2. **No fixed-length idle waits.** Since #2017 an inert seam step costs one frame. A
   wait for game time is `WarpToUT` with an explicit UT (`args = { ut = "<UT>",
   maxRate = "1" }` when it must stay at 1x, a rails rate when it may warp), never a
   chain of no-op steps or a wall-clock sleep (#2080, #2083).
3. **Dwell and hold lengths are the minimum that proves the claim**, not a round
   number: size `dwellHoldSeconds`, `dwellLeadSeconds`, `soiDwellLeadSeconds` /
   `soiDwellTrailSeconds` and similar keys from what the verifier actually needs to
   observe (#2090 cut V24W 900 -> 120 s, V3F / V3R 300 -> 20 s with no lost signal).
4. **Burns stay at 1x** (owner ruling; no physics warp during a burn). Everything
   around them warps under the mission warp policy below.
5. **b5 coasts.** Arm `soiNativeLeadSeconds` (at least
   `mlib.soi_native_lead_floor`, below `soiLeadSeconds`) when the coast has an SOI
   crossing BEFORE the target approach (home-SOI exit, a planet entry before a moon)
   or when it starts in the target parent's orbit. The target approach itself always
   stops at the arrival re-correction window (`mlib.coast_soi_arrival_lead`, #2095):
   there an armed lane holds 1x until three predicted arrivals in a row read good,
   then warps on to the armed lead (the arrival look, `mlib.ARRIVAL_LOOK_MAX_FRAMES`;
   it gives up after 12 frames and coasts the window as an unarmed lane does). About
   40 s of wall per target approach, and the re-correction can fire on lanes whose
   conic KSP loses on rails, where two readable frames used to be all it got.
   Park-orbit round-out skips (`circularizeNodeWaitWarp`) and the approach latch need
   a plain-main variance baseline and a confirm flight first; today only B21 arms the
   round-out skip.
6. **Fail fast on a doomed attempt.** When the mission can tell the outcome is
   already lost (an orbit that re-enters in a stay-in-orbit phase, a node whose
   resulting periapsis is inside the atmosphere), end it with a clear
   `MISSION-ASSERT-FAIL` reason instead of riding the fall at 1x (#2092, #2093). Set
   `[retry] policy = "none"` when the lane's outcome is deterministic, so a red is not
   flown twice.
7. **Tight count windows.** Pin `count`, `rewindPoints`, `tombstones` and similar
   windows to the measured value (or the smallest honest range) after the first
   flight, so a variance regression reds instead of hiding (#2084).
8. **Tier by measured cost.** After the first flights, a lane whose
   `coverage/duration.json` p50 is at least `hlib.LONGHAUL_MIN_P50_SECONDS` (1,800 s)
   belongs in `longhaul`, not `operator` / `nightly` (#2088).
9. **Measure before declaring it done.** Run
   `python tools/flight_efficiency.py --scenario <id>` on the first green flight and
   act on any 1x idle or capped-coast waste it reports, or record in the spec header
   why it stays.
10. **Open the canopy low.** A settled canopy sinks at about 6.7 m/s, so every 100 m of
    trigger altitude costs 15 s at 1x and 7 s under the 2x canopy warp (see "The mission
    warp policy"). Size
    `chuteFullDeployAltMeters` as the measured brake plus about 300 m, not as a round
    number: the pad-hop craft brakes within 935 m, so its lanes trigger at 1,400 m
    (`missions/lib/test_pad_hop_canopy.py` holds the band).

### Harness overhead (seam polling and the verifier build)

Two harness-side costs the analyzer measured outside the mission (HARNESS-OVERHEAD
in `docs/dev/todo-and-known-bugs.md`), and what `run.py` does about them:

- **Seam polling** (`seamGaps`, 13.7 s per run). The addon pumps the command file
  every frame, so a synchronous verb answers within a frame or two. `drive_seam`
  sleeps `hlib.seam_poll_interval(seconds since the write)`: 25 ms for the first
  2 s after each command write, then the old 0.25 s. The response file is read
  incrementally (`run.ResponseTail`: only the bytes past the last offset, only
  complete lines answer a step, first terminal line per id wins, a shrunken file
  restarts the tail), so a GUI census lane no longer re-reads thousands of lines
  per poll. `result.response_lines` reads exactly what the whole-file reader
  returned.
- **The verifier build** (`postQuitTail`, 16.8 s per run). `analyze-recordings.ps1`
  and `validate-ksp-log.ps1` each ran `dotnet test`, whose build check cost about
  9.4 s and 7.3 s. `run.py` now builds `Source/Parsek.Tests` ONCE per selection,
  before the first lane (`dotnet build ... -p:SkipKspDeploy=true`, from the
  worktree root, so it never deploys), then passes `-NoBuild` to both scripts and
  to the ledger seed analyzer (the injector has always run `--no-build`, so an
  injected lane in a fresh worktree no longer needs a hand build first). A failed,
  timed-out or assembly-less build refuses the WHOLE selection pre-boot with one
  terminal `INVALID(tooling-build)` row per scenario (flake-exempt, like
  `instance-locked`): the verifiers never judge a flight with stale rules. Log:
  `[Build] tests prebuild ok wall=...` or `tests prebuild REFUSED ...` with the
  build output tail.
- **Focused discovery.** `dotnet test --filter` still discovers every test of
  `Parsek.Tests` (52,500 of them, most of the 17 to 18 s a verifier took in December
  2026). `analyze-recordings.ps1`, `validate-ksp-log.ps1` and `inject-recordings.ps1`
  therefore set `PARSEK_TEST_ONLY_CLASS` to the one class they run, and
  `Source/Parsek.Tests/TestShardFramework.cs` discovers only that class (an unknown
  name fails the run). They also pass `RunConfiguration.TreatNoTestsAsError=true`: a
  filter that matches nothing used to exit 0.
- **Analyzer and log validation run concurrently** once prebuilt
  (`hlib.verifiers_may_overlap`): with `-NoBuild` the two `dotnet test` runs share
  no build outputs, and the analyzer writes only under the produced save's
  `analysis/` while the log validation only reads `KSP.log`. The log validation
  is speculative: it starts beside the analyzer, its log lines are buffered and
  replayed at row 4's position, and its result is used only if the chain reaches
  row 4; on an analyzer short-circuit it is joined and discarded. Verdicts, rows,
  the `subprocessRetry` order and the log order are the sequential chain's;
  `verify timing analyzer=... logValidate=... mode=concurrent|sequential` is the
  new line. Without a prebuild (a `run_attempt` driven directly) the chain stays
  sequential and the scripts build for themselves.
- **Pipelined post-quit verification** (owner ruling 2026-10-14; ~10.4 s per lane
  measured between KSP's exit and the next boot). By default, once a lane's KSP has
  exited, `run.py` copies everything the post-quit steps read out of the instance
  into `results/.verify-private/<runId>/` (`KSP.log`, `parsek-test-results.txt`,
  the render manifest, the ModuleManager logs, `saves/<runSave>/`, this run's
  screenshots, and the machine-wide `Player.log`), then runs the verifier chain,
  classification, collect-logs, the snapshot, the artifact copy and the result
  writes on that copy on a worker thread while the next lane stages and boots. One
  KSP at a time, at most one lane in post-quit work, the lock heartbeated before
  every flight. Verdicts and result records are the serial path's; what changes:
  a retry flies one lane later (`A, B, B_a2, C` becomes `A, B, C, B_a2` when B
  retries), each flight is bracketed by `[Lane] lane flight begin/end` lines, and a
  scenario's post-quit lines (verify, Result, Retry, Cost) are written as one block
  at its terminal. `[Pipeline] post-quit copy ... wall=` is the copy's cost. A
  KSP the harness killed gets up to 180 s to exit before the next preflight
  refuses instance-busy; a worker that raises gives its lane an
  INVALID(`post-quit-error`) row; Ctrl-C waits for the lane in post-quit work
  and closes every open scenario before the lock is released. Opt
  out with `PARSEK_HARNESS_SERIAL_VERIFY=1` or `run.py --serial-verify` (the serial
  loop, unchanged). Contract: `docs/dev/design-autotest-harness-core.md`
  "Pipelined post-quit verification".

### The mission warp policy (what a mission warps, and why)

Operator ruling 2026-10-01: burns stay at 1x, so their precision never changes;
the idle 1x stretches around them are warped. The pure decisions live in
`missions/lib/mlib.py` (section "MISSION WARP POLICY", tests
`missions/lib/test_mission_warp_policy.py`); the runner only reads three inputs
the decisions need: the vessel mass, and the body's atmosphere depth and surface
gravity from the game's `CelestialBody` (cached per body). An unread input fails
every decision closed, which is the pre-policy 1x behaviour.

- **Capture-node waits (rails).** MechJeb 2.15.1's NodeExecutor warps to 600 s
  before ignition, then aligns at 1x until it is within 1 deg AND turning slower
  than 0.001 rad/s, calling `MinimumWarp` every tick while it does, so a craft
  that never settles idles the whole 600 s (B11's and B13's capture: ~590 s).
  The b5 machine therefore HOLDS the CAPTURE-BURN hand-off (`node_wait_ut`),
  rails-warps itself to node UT - half the burn (`dv * m / 2F`, an
  over-estimate) - `NODE_WAIT_ORIENT_LEAD_SECONDS` (120 s), landing before any
  predicted SOI change, and only then engages the (autowarping) executor, which
  aligns and burns exactly as before. No burn watchdog runs during the hold (the
  executor was never engaged). The transfer, the ejection and the park round-out
  are NOT held by default: there the executor settles inside its own lead, so a
  hold saves nothing, and a held TLI measurably moved the burn (it ended 3.7 s
  earlier on all three Mun verification flights, which re-timed the arrival).
  Two per-lane spec keys extend the hold where a craft never settles (owner
  rulings 2026-10-14 and 2026-11-06, each lane kept only after a check flight
  inside its gates): `circularizeNodeWaitWarp` holds the CIRCULARIZE park
  round-out (B19, B20, B21, B22) and `transferNodeWaitWarp` holds the
  TRANSFER-BURN hand-off (B24, B29, B30, B37, and since 2026-12-21 B43, B46, B48,
  RF-21 and B47's third leg). Arm it only on a lane whose burn idles: `python
  tools/flight_efficiency.py --scenario <id>` prints about 600 s of
  `waiting-for-node` for it. On a craft that settles in 5 to 20 s the hold costs
  its own 120 s lead, and the key covers the escape and the transfer burn of a
  visit alike. Both decline, rails only, when the
  executor is not observed idle, the phase's warp budget is spent or the orbit
  is below the body's rails limit. The lunar return machines (`mor_decide`,
  `mlr_decide`, `msc_decide`) have the same hold in front of their own burns, armed
  per phase by `returnNodeWaitWarpPhases` (CS-6c: `LOWER-BURN-PE` and
  `LOWER-BURN-AP`; CS-7: `DEPART-BURN`); tests `missions/lib/test_return_node_hold.py`.
  Nor is the
  ascent's circularization node: MechJeb's ascent engages the executor
  internally and the 1x there is its align-and-settle, which needs physics. The
  executor's autowarp flag is never turned off: it is MechJeb GLOBAL persistent
  state and would outlive the run. For the same reason the runner forces it ON
  each time it engages the ascent or executes the circularization node
  (`_force_node_executor_autowarp`, one `[MjConfig] node executor autowarp forced
  on for ...` line naming the value it found): the ascent's physics warp and its
  coast to apoapsis both read it, so an ascent flown after any lane that left it
  off coasted at 1x (2026-11-05 full run: B7's retry and B16, about 20 wall-min
  each).
- **Vacuum landing coasts (rails).** MechJeb's untargeted landing never warps,
  so DESCENT rails-warps an airless-body impact coast (periapsis below 0,
  descending, orbit static for 2 frames, landing autopilot observed engaged)
  down to a floor of `max(1.5 x approach altitude, approach + 10 km)` (Mun
  37.5 km, Minmus 22 km), so the recorder's Approach crossing and the braking
  burn run at 1x physics.
- **Physics dwells (physics warp, 4x).** A dwell whose check needs physics
  runs under physics warp instead of rails, which would freeze the attitude,
  pack every loaded vessel and turn the recorded coverage into on-rails
  checkpoint sections: the PARK dwell (tumble ceiling + recorded parked
  coverage; warped only while in-gate) and the kx COAST wait (post-separation
  coverage; above the atmosphere with the throttle read zero; the kx shell's
  `max_physics_warp` is a per-state callable that allows 4x in COAST only). Each
  drops to 1x 15 s before it can end, so a commit or seam step never runs warped,
  and a decorator on `b5_decide` / `kxrw_decide` drops any warp the policy still
  holds on the frame the machine turns terminal (vessel lost, left the SOI, a
  give-up), so the cleanup tail never runs warped.
  Physics warp keeps every physics frame, so the recorded sections stay per-frame
  physics sections; the lanes' count, structure and log expectations all passed
  on the verification flights.
- **Parachute descents (physics warp, 2x, the only warp a mission commands inside an
  atmosphere; 2026-12-22).** A craft hanging under a full canopy has nothing to decide
  for 36 to 105 game-s, so the B1, GS-1 and B4 machines, and every machine that
  delegates to one of them (56 lanes; 3 of them never open a canopy on the flown craft), fly that hang at
  2x. It starts once the canopy has read `Deployed` for 8 s (stock reports it at the
  start of the opening animation) and the sink rate has moved at most 1 m/s on 3
  consecutive frames, below 15 m/s. It ends at 100 m above the ground or sea, so the
  touchdown is a 1x touchdown, and at once on any throttle, a canopy that no longer reads
  `Deployed`, an altitude that stops falling (the frozen-telemetry loss detector counts
  1x frames only), an unread value, or any exit from the phase. Never 4x: nothing has
  measured it. Measured on archived flights whose seam waits already ran a canopy
  descent at 2x: the GS1 booster sinks at 2.428 m/s at 1x (GS-1, VN-1) and at 2.426 to
  2.434 m/s at 2x (CA-1, MRW-9, MRW-10 in the background; L13, RF-L2 as the active
  vessel), and the longest recorded gap is 3.02 s against 3.04 s, one frame. The key
  `chuteDescentPhysicsWarp = false` turns it off; `B1-pad-hop` and
  `GS-1-auto-chute-booster` set it and stay the 1x controls. The six raw-kRPC shells permit
  2x only while such a descent has started it (`mlib.chute_descent_max_physics_warp`); any
  other physics warp there is still a flake. Pure decision `mlib.chute_descent_warp_step`,
  tests `missions/lib/test_chute_descent_warp.py`. Not covered: EVA-4's machine hands its
  pod over within 6 s of the full canopy, and the MechJeb landings on Duna (B17L).
- **B4's REENTRY exo coast** hops while still ascending after the cutoff, not only
  while descending (`ascending_coast_hops`).
- **BDOCK rendezvous node waits (rails, operator ruling 2026-10-02).** MechJeb's
  rendezvous autopilot hands each node it plans to the same NodeExecutor, so each
  rendezvous burn idled ~600 s at 1x (BDOCK-1 `2026-09-30_1732`: two burns, 1,178
  of RENDEZVOUS' 1,458 wall-s). The capture hold cannot be copied (the autopilot
  re-engages the executor itself, and disabling it would remove and re-plan its
  nodes), so the bdock machine turns the executor's `autowarp` OFF (its
  `StateWarpAlign` then only aligns, with no `MinimumWarp`), rails-warps itself to
  the node-wait target and turns `autowarp` back ON at the first 1x frame (on rails
  the executor would test a 10 deg cone and warp itself to ignition). The node, the
  autopilot and the executor are otherwise untouched. A hold arms only with the
  autopilot observed on, a node pending, and two static-orbit frames at 1x (the
  executor parked after its own far warp); each node is held at most once. The
  target vessel never comes inside 5 km of a hold warp: kRPC's closest approach
  over the next orbit (`target_ca_ut` / `target_ca_distance`) either clears it or
  clamps the warp end, using the slower of the secant speed and the node's dv, and
  every held frame re-checks the live distance. Rails only: kRPC's `WarpTo` falls
  back to physics warp below the body's factor-1 rails limit (or with throttle up),
  so the plan refuses there and a held warp that reads PHYSICS is dropped; and since
  `WarpTo`'s own last ~3-4 game-s read PHYSICS mode, the hold cancels its warp 15 s before
  target (`RV_WARP_ARRIVAL_TOLERANCE_SECONDS`). The RENDEZVOUS -> MATCH-VELOCITY gate is
  MechJeb's own completion test (`rendezvous_ap_done`: d < 1.05 x approach + 2 m, v < 1 m/s),
  because the AP finishes anywhere inside that band. Pure decisions:
  `rendezvous_node_wait_plan` / `rendezvous_ca_warp_limit` (section "RENDEZVOUS
  NODE WAITS"), tests `missions/lib/test_rendezvous_node_wait.py`; each decision
  prints one `gate rvWarp` line. BDOCK-2 inherits it (its machine delegates to
  `bdock_decide`).

- **Docking approaches (faster, never warped).** Warp cannot run while MechJeb's
  docking autopilot flies, so its speed limit is the lever. `dockFarSpeedMetersPerSec`
  (1 m/s on BDOCK-1, BDOCK-2, CI-9, VN-4 and VN-10) flies the approach faster while the
  target port is beyond `dockFarDistanceMeters` (30), then drops once to
  `dockSpeedMetersPerSec`, so the last 30 m and the contact are unchanged. It costs
  monopropellant: leave it off a lane that has aborted a dock with empty tanks (AST-3,
  LSD-5) until its craft carries more.

Not warped by design: B4's retrograde slew (an attitude slew, outside the
ruling's coasts and node waits; rails freezes rotation). Turn it faster instead:
kRPC's AutoPilot caps the turn rate at the available angular acceleration times
its `stopping_time`, whose 0.5 s default turned the Kerbal X orbiter at 0.49 deg/s
(350 s for the half turn), and `retroStoppingTimeSeconds` raises it (3 on B4 and
MAPBR-1; the attitude gate still decides when the burn starts). Also not
warped: the ascent's circularization align-and-settle (MechJeb-internal), the landed
settle.
Never warped: a commanded burn, the inside of an atmosphere outside the 2x canopy
window above (MechJeb's own ascent warp aside), a pending stage or seam step, a real-time replay (GS-8's WATCH / PLAYBACK-WAIT stay 1x by design).
Every warp the policy emits carries its reason in the action's text, so the
mission log line reads `action warp_to_ut value=... text=node-wait: ...`.

### Recording under physics warp (the sampling block)

KSP's physics warp (`TimeWarp.Modes.LOW`, 2x-4x) sets `Time.fixedDeltaTime =
0.02 * rate` (decompiled `TimeWarp.updateRate`): every physics frame still runs,
each one advancing GAME time by `0.02 * rate`. The recorder decides on game UT
(`TrajectoryMath.ShouldRecordPoint` over `Planetarium.GetUniversalTime()`), so its
bounds hold under physics warp up to that coarser frame. The PWR family
(`PWR-1/2/3-physwarp-ascent-{low,medium,high}`) flies B2's ascent (MechJeb runs 2x
physics warp from ~42 km to ~70 km with the engine burning) plus a 4x
`WarpToUT ladder=phys` LKO coast at each density, and gates it through
`[expectations.recordings.sampling]` (`harness/lib/samplingq.py`):

| key | measured over every in-scope gap |
|---|---|
| `density` | REQUIRED: `low` / `medium` / `high`; the bounds come from it (`samplingq.DENSITY_PRESETS`, source-synced to `ParsekSettings.cs`) |
| `overMax` | gap > maxInterval + one frame at that gap's rate |
| `subMin` | 0 < gap < minInterval (forced / high-fidelity samples; the "denser than declared" tell) |
| `duplicates` / `backsteps` | repeated / reversed UT inside one section (a boundary seed shared by two sections is legitimate) |
| `dirMisses` / `speedMisses` | the turn / speed change one frame before the later sample already exceeded the threshold (linear estimate, 25 % tolerance) |
| `jumps` | chord longer than (faster speed + surface rotation) x gap |
| `physGaps` / `physTriggered` | anti-vacuity: gaps recorded under physics warp, and those that closed on a trigger |

In scope: ACTIVE (`src` absent / 0), ABSOLUTE (`ref = 0`) sections with two or
more points; background and relative sections run proximity cadences and
anchor-local coordinates. A `.prec` with no `.prec.txt` mirror, an unparseable
mirror, no in-scope section, or (with a `phys*` window declared) a log with no
`warpRuns=` token are DEFINED mismatches.

## Ledger audit (one run's economy, offline)

`tools/ledger_audit.py` reads ONE run folder (its `KSP.log`, or the archive's
`KSP.log.gz`, at the top or one level down, plus any saved
`Parsek/GameState/ledger.pgld` under it; a bare log path reads no ledger) and writes `audit.txt` into that folder
(and prints it): the patched-recalc pool timeline, a table of identities credited
twice within one ledger walk, and one PASS / FAIL / EXPECTED / SKIP / REPORT row
per check. It only reads; it changes no verdict. Pure core `lib/ledgeraudit.py`,
thin shell `tools/ledger_audit.py`, tests `lib/test_ledgeraudit.py`.

```
python tools/ledger_audit.py <run-folder-or-KSP.log> [--expect FILE] [--baseline PATH] [--out FILE] [--no-write]
```

Exit 0 when no check FAILs, 1 when one does, 2 on a usage error. The checks (ids
as the report and the expectations file name them):

| id | reads | status |
|---|---|---|
| `ledger-anomaly` | `[LedgerTrace] phase=Anomaly` | FAIL on any; SKIP when no `[LedgerTrace]` line (`ledgerTracing` off) |
| `recalc-rate` | `phase=Structural` (one per PATCHED recalc) | REPORT: count, mean and peak-60 s rate, the pool timeline; FAIL only past `maxStructuralPerMinute` |
| `paid-twice` | `[Milestones] Credited milestone '<id>'`, split at `[Milestones] Reset: cleared N credited milestones` | FAIL on an id credited twice in one walk |
| `subject-over-cap` | `[ScienceModule] Earning:` / `Earning (cap hit):` | FAIL when `creditedTotal > maxValue + 1e-6` |
| `take-back` | `[TakeBack] Took back`, `take-back shortfall` | FAIL unless EXPECTED |
| `take-back-off` | `Timeline break not recorded for load kind=` | FAIL |
| `stock-pool-adjustment` | `StockPoolAdjustment:` (Funds / ScienceModule / Reputation) | REPORT, one row per (pool, action) with its walk count |
| `debt` | `Debt charge:`, `Spending charged into science debt` | FAIL unless EXPECTED |
| `hard-stop` | `ABORTING rewind ledger patch`, `Failed to deserialize action`, `refusing to upgrade to amount=`; `NOT affordable` | FAIL; `NOT affordable` FAIL unless EXPECTED |
| `deferred-patch` | `RecalculateAndPatch: deferred KSP state patch (` vs the next `drawdown-guard authoritativeReduction=` | REPORT (see below) |
| `load-kind` | `[LoadPolicy] Load classified:` per `[Diagnostics] OnLoad: Nms (...)` | FAIL on two classifications in one OnLoad; REPORT when no OnLoad line delimits loads |
| `refly-leftover` | `outcome=unbound-refly-provisional`, `retired-empty-provisional` | REPORT (by design: a Re-Fly provisional with no recorder bound is reachable from ordinary play, one line per InvokeRewind); EXPECTED when the lane lists it |
| `merge-refused` | `Merge dominance check sess=... result=refuse` | REPORT; FAIL only with `mergeMustPass = true` |
| `already-owned`, `same-craft`, `finalizer-oddity` | `is already owned at ut=`; `chain is pid-only`, `live-launch-guid-unknown`; `subsurface-destroyed-suppressed`, `recovered sub-surface live-orbit fallback` (with recording ids) | REPORT |
| `ground-truth` | `[LedgerGroundTruth] result: hardFailures=` + the divergence report's `facet=` lines | FAIL on `hardFailures > 0`; lists facets, hard vs report-only |
| `walk-past-clock` | the walk decision lines (`OnLoad: post-rewind current-UT cutoff decision`, `OnKspLoad recalc decision:`, `Commit ledger walk: full replay (cutoffUT=null), live clock not trusted`, `Current-timeline recalc: full replay (cutoffUT=null)`), `RecalculateAndPatch: actionsTotal=... cutoffUT=`, then the walk's `PatchFunds` / `PatchScience` / `PatchReputation: a -> b` | FAIL when the decision says `useCurrentUtCutoff=False` with rows ahead of a ready clock and a pool then rose (RW-2, L13); REPORT for a rising full replay whose line cannot say (untrusted commit clock, unready clock, no decision line) and for the Re-Fly start's `cutoffUT` 1e308 horizon walk (by design) |
| `guarded-clamp` | `Patch<Pool>: GUARDED UPLIFT clamped` / `GUARDED DRAWDOWN clamped` (leak = `clampedTo - wouldBeTarget`) | PASS for an opposite pair on one resource within 10 s that nets to about 0 (an ordering transient); a one-sided line FAILs unless the lane lists `guarded-one-sided` |
| `leak-shape` | `[StockPoolReference] Patch<Pool>: filed StockPoolAdjustment amount=X reason=leak`, the walk's `... skipped (not effective):` funds / science amounts, `Loaded (DiscardReFly)` | FAIL when a leak equals (within 0.01) the zeroed rows' sum or one of them in the same walk (stock paid the duplicate, the patch filed it again), or when a leak row lands in the first two patched walks after a `Loaded (DiscardReFly)` (RW-5) |
| `warnings` | every `[Parsek][WARN]` / `[ERROR]` line by subsystem | REPORT; with `--baseline` lists the normalized keys only this run has |
| `ledger-ut0` | saved `ledger.pgld` rows at UT 0 other than the three seed types | REPORT; SKIP with no saved ledger |

Walks. Every visible recalc walk pass resets every module first, so the
MilestonesModule reset line opens a walk (the conversion-leg re-walk included).
Probe, projection and clone walks run inside `ParsekLog.SuppressScope` and log
nothing, so nothing has to be excluded; `SourceSyncTests` pins that every
module-clone walk in `RecalculationEngine` is one of those four suppressed methods.
`deferred-patch` stays REPORT-only: a deferral normally stays open across a scene
change (a live tree defers in FLIGHT and the commit's recalc after the scene change
patches), so the report lists the scene changes crossed with a deferral open and
whether one is open at log end, without judging them.
`walk-past-clock` binds each walk to the decision line that started it (or its input
summary; the cutoff-less summary is `VerboseOnChange`, so it can be missing) and its
patch lines to the `drawdown-guard` line up to the next walk boundary. The revert
follow-up walk (`ApplyBudgetDeduction: singletons ready after`, plus `Revert budget walk:`
on a fixed build) has no rows-ahead reading of its own and often runs before the
in-session decision line of the same load, so it takes that decision's reading when both
sit in one `Load classified` window within 10 s. `guarded-clamp` reads each clamp's leak
from the `filed StockPoolAdjustment amount=` line its patch filed just before it (older
builds: `clampedTo - wouldBeTarget`, then `live - running`). The log does not
say how much of a rise is the rows ahead, so a rise after a stated rows-ahead decision
is the RW-2 signature rather than a measured amount. The audit writes stdout as UTF-8
with replacement, so a log line with an arrow or a dash never crashes a cp1252 console.

Expectations (TOML, or JSON for a `.json` file) say what a lane does on purpose. A
key or name the audit does not know is a usage error, and only the expectable
findings (`take-back`, `debt`, `not-affordable`, `refly-leftover`, `guarded-one-sided`)
can read EXPECTED, so no expectation can mask an anomaly, a double credit, an abort, a
walk past the clock or a leak that repeats a zeroed duplicate:

```toml
expected = ["not-affordable"]          # whole finding kinds
expectedLines = ["Took back"]          # literals: matching expectable lines read EXPECTED
maxStructuralPerMinute = 30            # arms recalc-rate
mergeMustPass = true                   # arms merge-refused
```

An expectation that matched nothing is listed in the header (the lane did not show
it); it does not fail. Every literal the checks key on is listed in
`ledgeraudit.SOURCE_ANCHORS` with its C# file, and `test_ledgeraudit.SourceSyncTests`
reads those files comment-stripped, so a rewording reds `harness/lib` instead of a
check silently reading 0. Most of the input is `Verbose` (on by default);
`ledgerTracing` (off by default) gates the two `[LedgerTrace]` checks and the row lines of
every walk: `paid-twice`, `subject-over-cap`, `debt`, `stock-pool-adjustment` and the
zeroed-row half of `leak-shape` name how many walks printed no rows, and the first three read
SKIP when none did.

## Contact sheets (V3): what a run leaves for the human eye

Every attempt - PASS included - runs a light UNCONDITIONAL artifact step in
`run.py`: the run's `KSP.log` (bounded - whole file up to 256 MiB, else first
8 MiB + last 248 MiB with an explicit truncation marker; decision in
`hlib.plan_artifact_log_copy`) plus any `Screenshots/` files stamped inside
the run's wall-clock window (`hlib.select_run_screenshots`) land in
`results/<runId>_shots/`. That last clause was DEAD until 2026-09-10: nothing in
the game ever wrote a file there except the player's F1 key, so every run's
image half was empty. The `CaptureScreenshot` seam verb feeds it now (see the
GUI census below). The heavy non-PASS
collect-logs snapshot is unchanged, and the verdict is written durably BEFORE
the artifact copy starts (a kill mid-copy can never cost a result). A
retention pass then bounds cross-run growth (`hlib.select_shots_dirs_to_prune`:
newest 40 `*_shots` dirs / 2 GiB total kept, the current run's dir always
protected) -- only the heavy shots dirs are pruned; result JSONs, summary, and
the contact pages (which embed the extracted key lines as text) are permanent.

`tools/contact_sheet.py` then renders `results/<runId>_contact.html` - any
captured images next to the run's key log lines (`BATCH_COMPLETE`, every
`faithful-parity summary`, every `phase=Anomaly` raise with its +/-3 nearest
`probe frame summary` lines) plus the verifier verdict rows - and
`results/index.html` (all runs newest-first, verdict-colored). Self-contained
static HTML, no external assets; generated failure-isolated at the end of
every attempt (a sheet failure is a Warn, never a verdict change), and safe on
every partial input (no KSP.log, no images, malformed result JSON). A lane on an
operator-local fixture keeps no `_shots/KSP.log` (see "Flights on a local fixture are
kept slim"). By hand:

```
python tools/contact_sheet.py                # all sheets + index
python tools/contact_sheet.py --run-id <id>  # one run's sheet + index
python tools/contact_sheet.py --index-only   # just the index
```

`tools/gui_tree_view.py` is its sibling for GUI-TREE DUMPS. When something arms
`GuiTreeRecorder` in-game, the mod writes one Repaint pass's whole control tree to
`<KSP root>/Screenshots/<label>.gui.json` - kind, screen rect, text, tooltip, style,
enabled state and nesting for every window, group, scroll view and control it drew -
and the always-collect artifact step picks it up with the screenshots (`.gui.json` is
in `hlib.ARTIFACT_SHOTS_SUFFIXES`, matched as a SUFFIX so a plain `.json` in that
directory is left alone). This renders one into
`<label>.gui.html`: outlined boxes at every node's rect over the matching screenshot,
coloured by kind, beside a collapsible, filterable tree of the whole structure. It is
what makes a Parsek window readable to someone who cannot see the game. Same contracts
as the contact sheet - stdlib only, self-contained static HTML (the screenshot inlined
as a data URI), read-only, and safe on a malformed or truncated dump, which it reports
on the page rather than raising. Schema and producer:
`docs/dev/design-gui-tree-dump.md`. Its unit tests are `lib/test_gui_tree_view.py`,
under `lib/` rather than beside the tool because CI discovers `lib/` only.

```
python tools/gui_tree_view.py <label>.gui.json          # one page beside the dump
python tools/gui_tree_view.py --batch results/<runId>_shots   # every dump + gui-tree-index.html
```

Read the page's amber notes strip FIRST. A dump whose Harmony interceptions were
bypassed still parses and still renders, and is still missing controls; the strip is
where `NOT PATCHED` and `patched but never hit` show up.

A DUMP IS PROCESS-WIDE. The recorder intercepts UnityEngine's IMGUI funnels, not
Parsek's draw code, so the tree contains every window the process drew that frame -
stock's and any other addon's included. On `stock-minimal` that is Parsek plus stock.

DUMPS EXIST NOW, and until 2026-09-11 nothing had ever produced one. There was no way to
ARM the recorder from outside the game - its API is `internal` and the only caller was the
in-game `GuiTree` cell - so the viewer, the harvest and the notes strip had never had an
input. The `DumpGuiTree label=<name>` seam verb closed that, and the census's first flight
wrote the first ones: 23 under `results/2026-09-10_2255_GUI-1-census-ksc_shots/` (22 census
labels plus the `GuiTree` cell's own `parsek-guitree-probe`) and 5 under
`results/2026-09-10_2259_GUI-2-census-flight_shots/`, every one at `patched=17/17` with
every anomaly counter zero, and `--batch` rendered all 23 of GUI-1's into `<label>.gui.html`
plus `gui-tree-index.html` in that directory. Both of those lanes read INVALID on one seam
step each (neither of them a dump), so what those runs proved is the RECORDER rather than a
green lane - AND BOTH READ GREEN THE NEXT DAY: `results/2026-09-11_0548_GUI-1-census-ksc_shots/`
(PASS, 23 dumps) and `results/2026-09-11_0551_GUI-2-census-flight_shots/` (PASS, 4), which
are the directories to read now. The reading, premise by premise, and the two things it did
not settle: `docs/dev/design-gui-tree-dump.md` -> "What the first flight measured".

### The GUI-census sheet (`tools/gui_contact_sheet.py`)

A second, narrower sheet for the one case the V3 page is the wrong shape for: a
GUI census, whose product is 20+ full-size window screenshots and no log at all.
The V3 sheet is a per-run VERDICT page - small thumbnails next to key log lines
and verifier rows, answering "did this run pass and does it look right". A layout
review asks "show me every window big enough to read", which wants large images,
label-grouped ordering, no log panel, and a page in the SAME directory as the PNGs
so the folder can be handed to a viewer as one unit.

```
python tools/gui_contact_sheet.py results/<runId>_shots
python tools/gui_contact_sheet.py --run-id <runId> [--title "KSC census"]
```

It writes `index.html` INSIDE the shots directory, grouped by the capture label's
scene prefix (`ksc-`, `flight-`, `map-`, `trackstation-`, `editor-`, then
anything else under `other` - a label it does not model is still SHOWN, because
this is a viewer and a silently dropped image shortens a census a reviewer is
counting). No two of the three page tools write the same path: this one owns
`index.html` inside a `*_shots` dir, the V3 sheet owns `<runId>_contact.html` and
`index.html` at the results ROOT, and `tools/gui_tree_view.py --batch` - the other
tool a census points at that SAME shots dir - owns `gui-tree-index.html` there,
which is why its index does not carry the plain name. Neither is part of the run
flow - this one is run by hand, after the fact.

COPY A CENSUS OUT IF IT MATTERS. `results/<runId>_shots/` is the one artifact
directory the retention pass bounds (`hlib.select_shots_dirs_to_prune`: newest 40
dirs / 2 GiB), and a 20-PNG census is not small. The sheet lives inside that
directory, so pruning takes the page with the pictures; the V3 `_contact.html`
survives and then points at images that are gone.

Part ghost parity as one module (lanes, the regenerate / view / media commands, where
every output lives and what is safe to delete): `harness/partparity/README.md`.

### The part parity baseline (`tools/part_parity_baseline.py`)

The armed `partParity` row compares each sweep with the committed baseline
`partparity/baseline-<profile>.json` (per label and case, the band of the raw measures over the
reading runs that pinned it) and the accepted list `partparity/accepted.toml` (case / view /
measure, reason, todo id; `noisy = true` also waives the drift rule for a measure that moves run
to run). Rules, tolerances and their measured basis: `docs/dev/design-part-ghost-parity.md`
section 10 and Appendix F. A fix that removes a difference removes its accepted entry and
re-pins the label in the same commit. The tool reads only manifests and sidecars, so the
results archive's copy of a run serves as well as `results/`:

```
python tools/part_parity_baseline.py write --label pp1 <run1 sweep dir> <run2 sweep dir>
python tools/part_parity_baseline.py check <sweep dir> [--notes]
python tools/part_parity_baseline.py spread <sweep dir A> <sweep dir B> [--skip-noisy]
python tools/part_parity_baseline.py accepted <sweep dir> ...
```

`write` refuses (exit 3) while a run holds a fail the accepted list does not cover and prints a
TOML block for each, with an empty reason and todo to fill in: a difference is never accepted
silently. `check` exits 1 on a gate red. Tests `lib/test_partparity_gate.py`, which also check
the committed files: the list parses, every todo id is a todo header, every baseline file is in
its canonical rendering, and every armed PP lane has a section per label it sweeps.

**The read list (mod packs).** A label with no baseline section is gated by its section of
`partparity/read-<profile>.json`: the fails of a flight somebody looked at, with their sizes and a
reason each. `python tools/part_parity_baseline.py read --label pp81 [--why 'CASES=TEXT'] <sweep dir>`
writes it and refuses (exit 3) while a failing case has no reason; `check` reads it by itself. How
to arm a lane: `harness/partparity/README.md`; rules and measured numbers:
`docs/dev/design-part-ghost-parity.md` Appendix I. Tests `lib/test_partparityread.py`.

### The part parity viewer (`tools/part_parity_view.py`)

The page over a part ghost parity sweep (`results/<runId>_partparity/<label>/`, or a copy of
one): every part of the install, real against ghost, one continuous scroll grouped part >
skin > view, each view a REAL | GHOST | DIFFERENCE row, flagged parts first (an FX case adds its plume
strips, real and ghost in lock step, and its effect rows). Verdicts and their
trigger lines are `lib/partparity.py`'s, never typed on the page. It writes `index.html` +
`data.js` (all sidecars as one JS literal, so it opens from `file://`), by default into
`<sweep>/viewer/` with the images referenced in place; `--out <dir>` copies them. Two sweep
directories show two profiles with cross links (`stock=<dir> restock=<dir>`), and
`--baseline <dir>` marks the cases that moved; `--pinned` marks them against the committed
baseline and accepted list instead, through the armed gate itself (moved = a gate red on the
case). It refuses to write into the repository tree
outside `results/`. Contract: `docs/dev/design-part-ghost-parity.md` section 8; tests
`lib/test_part_parity_view.py`.

```
python tools/part_parity_view.py results/<runId>_partparity/pp1
python tools/part_parity_view.py stock=<dir> restock=<dir> --baseline <older dir> --out ../../logs/partparity/<name>
python tools/part_parity_view.py results/<runId>_partparity/pp1 --pinned --out ../../logs/partparity/<name>
```

### The GUI mirror (`tools/gui_mirror.py`)

The third page a census can produce, and the only one that is not a list of
pictures: ONE self-contained HTML file that BEHAVES like Parsek's GUI. Windows are
laid out from the captured control rects, so column widths, insets and row strides
are the game's to the pixel; the colours are sampled out of the PNGs (the dump
records a style NAME and not a colour, so the blue clickable rows and the dimmed
ones exist only in the pixels); tabs, launchers, folds and pickers are clickable
and switch to the capture of that state.

```
python tools/gui_mirror.py   --shots results/<runId>_<specId>_shots [--shots ...]   --repo <repo-root> --out gui-mirror.html --index gui-mirror-index.json   [--no-photos] [--budget-mb 16] [--default-fixture NAME] [--stamp UTC]
```

Nothing about a window is written into the generator - not a label, not a tooltip,
not a column width. Everything is read from `<label>.gui.json`, the matching
`<label>.png`, that run's `KSP.log` (which is where the window / tab / complexity
mode / scene of each capture comes from, and the only record of a stock modal's
title and buttons) and the lane's `fixture.saveTemplate`. So the page CANNOT drift
from the game: there is nothing to update when a window changes, only a census to
re-fly.

**A click with no capture behind it flashes the control and says
`no capture for this state yet`.** That is the whole interaction contract. A click
resolves by ranking the captures that EXIST - the plain state before a named one,
the first tab before a later one - and refuses when nothing matches; the page never
fabricates a screen, because a plausible fabrication sends a reader to fix a bug
that is not there while a gap sends them to fly a lane. The left rail lists every
window and state that HAS a capture with its dataset, and every state the seam
knows with none, greyed; each window header folds its own list.

Pass several runs of the same lane at once and the page grows a **Compare** view:
BEFORE is the earliest capture of a
`(fixture, window, tab, state, mode, scene)` key, AFTER the latest, drawn side by
side by the same renderer, with the CHANGELOG entries and struck `GUI-*` todo
entries that name that window printed beside them and the node / row / header-to-cell
numbers measured off the two dumps. Each window's section opens with its own
counts - states real and mocked, changed / unchanged / new / gone, captures with
how many superseded, and its known-uncaptured list.

**Coverage is DISTINCT KEYS, not files.** The 2026-09-22 corpus is 314 captures
behind 182 keys: 132 of them are SUPERSEDED, a later run of the same lane having
photographed the same key, and the mirror shows the latest while keeping the older
as its pair's BEFORE. Two more mechanical flags keep a capture from reading as
coverage it is not: `hover not captured` (the pointer op's own `tooltip=-`, or a
frame byte-identical to a sibling of the same run) and
`label disagrees with the log` (filed under the log, as always; the badge is what
is new). `gui-mirror-index.json` carries all of it.

**The review loop.** Every state view and Compare pair carries a one-line note
plus a `keep` / `change` / `unsure` verdict, held in `localStorage` (every access
guarded) and exported as a `parsek-gui-mirror-notes/1` JSON blob and a markdown
table with a copy button and a select-all fallback; pasting a blob back merges it.
`#win=<token>[&view=compare]` opens the page scoped to ONE window, which is the
unit a review round covers. A capture a gallery lane took under a synthetic view
model declares itself in its own dump, files under the dataset `mock` so Compare
can never pair it with a real capture, and badges `MOCKED DATA`; the default
dataset is pinned and is never the mocked one. Contracts:
`docs/dev/design-gui-mirror.md` 14-17, `docs/dev/design-gui-state-gallery.md`.

The page is NOT committed (it is 27 MB of inlined PNG on the present corpus); the
generator, its tests (`lib/test_gui_mirror.py`) and
`docs/dev/design-gui-mirror.md` are. Regenerate after a census. It writes wherever
`--out` says and claims no path inside a shots directory, so it collides with
neither `index.html`, `<runId>_contact.html` nor `gui-tree-index.html`.

### Measuring the mirror against the frame (`tools/gui_mirror_fidelity.py`)

How close the mirror's rendering actually is to the game, as numbers rather than
as an impression. It opens the generated page itself in a headless Chromium at a
deep link the generator ships for it (`#cap=<capture id>&bare=1`: one capture's
stage, 1:1 CSS pixels, top-left, no chrome, no photograph, no animation), then
compares that screenshot against the census PNG **inside the Parsek window rects
only** - the rest of the frame is the game's scene.

```
python tools/gui_mirror_fidelity.py   --shots results/<runId>_<specId>_shots [--shots ...]   --repo <repo-root> --out-dir <a scratch folder>   [--browser PATH] [--window main] [--capture <id>] [--limit N]   [--jobs 4] [--browser-jobs 1] [--page an-existing-mirror.html]   [--triples 10] [--budget-ms 2500] [--timeout 120]
```

`--jobs` is worker threads (they overlap the browser wait with the measurement,
which is the Python-bound half); `--browser-jobs` is how many browser launches
may be in flight, separately, because four heavy pages at once made Edge exit 0
with no screenshot and no stderr. `--page` reuses an already-generated page,
which is what makes a before/after pair comparable. Exit codes: 3 no browser,
4 the batch halted part-way and the report covers only what came before it.

Four metrics, per capture and aggregated per window and per control class
(`kind|style|text`): **TEXT** - the ink bounding box of every text-bearing leaf
control in the frame against the mirror's inside the same rect (dx, dy, the width
ratio, and a `clipped` flag for a run that ends at the rect edge where the
frame's ends inside it); **FILL** - the median colour of each painted control's
own surface, frame against mirror, which the mirror sampled off that very frame,
so a delta means the page is not painting what it stored; **PRESENCE** - controls
with ink in the frame and none in the mirror, or the reverse, grouped so each
group is one fixable class; **WINDOW** - the mean absolute luminance difference
over the window rect, for ranking only.

It writes `report.json`, a self-contained `index.html` (worst captures first,
with a frame crop / mirror crop / difference heatmap triple for the worst N) and,
unless `--page` names one, the `mirror-bare.html` it measured, all into
`--out-dir`. The browser's own working files - one profile per worker, one
screenshot per capture - go to short temp directories and are removed at the end,
with anything that would not go named on stderr. The browser is optional equipment: with none
installed it exits 3 saying which paths it probed, and every unit test
(`lib/test_gui_mirror_fidelity.py`) passes without one. Nothing it produces is
committed - the outputs are screenshots and heatmaps by the hundred, and one test
cell fails if any tracked file under `harness/` or `docs/` is an image or carries
an inlined image payload.

Numbers, what they found and what is still different:
`docs/dev/design-gui-mirror.md` section 11.

### The map mirror (`tools/map_mirror.py`)

The map-view counterpart of the GUI mirror, for judging how looped missions and
supply routes are drawn on the map and in the tracking station. A lane that runs
`DumpMapGeometry label=<label>` (and `CaptureScreenshot` with the same label) leaves
`<label>.map.json` (`parsek-map-geometry/1`: every Parsek trajectory line, orbit and
icon drawn at that instant, plus the planets) and `<label>.png` in its shots dir. This
turns any number of those into ONE self-contained page: a rail of lanes and captures,
and per capture to-scale SVG drawings computed from the numbers (the camera's view
beside the screenshot, a top-down and an edge-on close-up per body that carries a
line, the whole system from above; pan, zoom, hover) plus a measured table per ghost
(icon to its own lines, altitude range per line, the gap at every seam between
consecutive lines, distance from a reference path). Facts only, no verdicts.

```
python tools/map_mirror.py --shots "results/*_shots" --out map-mirror.html --index map-mirror-index.json [--budget-mb 16] [--no-photos] [--stamp UTC]
```

Same contracts as the GUI mirror: stdlib only, no network, photos inlined under the
budget (re-encoded down a ladder when the originals do not fit) and the page REFUSED
rather than written over it, a malformed or wrong-schema dump listed as unreadable
with the field named. It writes where `--out` says; do not commit the page. Tests:
`lib/test_map_mirror.py` (two hand-built sample dumps in `lib/testdata/`). Design and
what every number means: `docs/dev/design-map-mirror.md`; the dump format:
`docs/dev/design-map-geometry-dump.md`.

### Running a GUI census end to end

TEN FLOWN CENSUS LANES IN FOUR WAVES, PLUS A TEN-LANE FIFTH WAVE AUTHORED
2026-09-21, all `tier = "operator"` and all flown on request only. (`GUI-9-playback-toggle-map-scope` carries the `gui-census` tag and drives the same
ops, but it is a LIVE PROOF of the playback tick box's map scope rather than a census of
chrome, so it is not in the table below and step 1 does not apply to it.
`GUI-11-census-kerbals-crewed` is committed and `tier = "operator"` too; nothing in this
file records a flight for it, so it has no row below either.)

WAVE 1 (2026-09-10, flown green 2026-09-11) is `GUI-1-census-ksc` and
`GUI-2-census-flight`: every Parsek window's CHROME, in Advanced and Basic, on the
OPERATOR-LOCAL `c1-gui` host. Step 1 below is theirs and theirs alone.

WAVE 2 (2026-09-11, ALL SIX FLOWN PASS the same day) is six lanes on COMMITTED fixtures,
one host each, and they need NO staging - `run.py --id <lane>` is enough. WAVE 3
(2026-09-15, FLOWN PASS the same day) is one lane on the same footing,
`GUI-10-census-dialogs`: the first pictures of any Parsek MODAL, which nothing in the seam
could put on screen until `op=raise` / `op=dismiss` shipped. WAVE 4 (2026-09-15, FLOWN PASS
the same day) is `GUI-12-census-testrunners`, which CLOSES THE WINDOW CLASS: the global
Ctrl+Shift+T runner was the last Parsek window with no picture and no seam route, and the
three seam additions listed under "The census op vocabulary" below are what bought it. The
two are the last rows below:

| lane | host | what it photographs |
|---|---|---|
| `GUI-3-census-logistics-routes` | `interbody-route-recorded` | Logistics populated and fully expanded, Structure ON a route and ON a mission, the Missions / Recordings tabs over a four-mission corpus, one tooltip strip (NO hover painted) |
| `GUI-4-census-missions-docked` | `bdock-recorded` | the Missions / Recordings tabs collapsed then expanded then collapsed over a 19-sidecar dock harvest, all four Timeline filter modes (the three RewindPoints populate `Re-Fly`, NOT `Rewind/FF`), the Timeline commanded at its 520x150 floor and drawing at 606x245, both group-picker titles |
| `GUI-5-census-career-ksc` | `career-earned-ksc` | all four Career State tabs and both Kerbals tabs over an EARNED career (a 15-action ledger, real milestone rewards; its nine contracts are OFFERED so Contracts draws `Active (0)`), all four Timeline modes over a career event stream, one tooltip strip (NO hover painted) |
| `GUI-6-census-flight-playback` | `gloops-airshow` + `part-showcase`, `TimeJump` 55 | the flight status block with `Active Ghosts > 0`, the flight-only Watch column, the map view with ghost markers, the watch-mode overlay, and Real Spawn Control |
| `GUI-7-census-flight-recording` | `b1-pad-craft` | the flight status block Idle / RECORDING / Ready, and two attempts at the hover echoes (the tooltip strip and the disabled-control reason) - NEITHER painted |
| `GUI-8-census-empty-states` | `fresh-science` | every window's EMPTY form, and the science-mode Career banners |
| `GUI-10-census-dialogs` (run `2026-09-15_1538`, PASS attempt 1, 67 s, 8 + 8) | `bdock-recorded`, at the Space Center (`scene = "spacecenter"`: this host's activeVessel is focusable, so the default route would boot into FLIGHT) | six of the 21 modals STANDING - the two informational popups (`actionblocked`, `savefailed`), both Settings wipe confirmations, and the two that need a committed recording (`fastforward`, `seal`) - each with `op=dialog` reporting its name, title and ordered buttons beside the PNG, plus the two typed refusals (`dialog-target-unavailable` for `rewind`, which has no rewind owner on this host, and `dialog-already-open` for a second modal) |
| `GUI-12-census-testrunners` (run `2026-09-15_2057`, PASS attempt 1, 89 s, 7 + 7) | `career-earned-ksc`, at the Space Center (`scene = "spacecenter"`) - the one census lane whose CONTENT is host-independent, since both runner windows read the assembly's `[InGameTest]` attributes rather than the save | BOTH in-game test runner windows in their real states: the Settings-launched one (`testrunner`) idle, every fold closed, one category expanded, and with REAL RESULTS after running the `GuiTree` category through its own runner (`discovered=1 total=1 passed=1 failed=0`, the summary moving to `1 passed` and the header to `GuiTree (1/1)`), plus the global Ctrl+Shift+T one (`testrunnerglobal`) idle, closed and one category expanded - ITS FIRST PICTURES OF ANY KIND. The two differ by exactly 3 nodes at every comparable state, which the dumps name as the `Search:` label, the text field and the 24 px clear button the global window does not draw |

WAVE 5 (2026-09-21, ALL TEN FLOWN GREEN the same day, plus both amended lanes, on one
pinned automation DLL, every lane's final verdict PASS on attempt 1 at 53-92 s wall) is TEN
lanes, `GUI-13` through `GUI-23` (`GUI-16` was retired with the manual ghost-only
recorder it photographed, and `GUI-23` on 2026-10-21 with the route funds gate it
photographed, todo LOGISTICS-WITHOUT-MONEY), plus amendments to `GUI-1` and `GUI-6`. It is a different kind of wave from the four above it, and
the difference is the input: waves 1 to 4 walked SURFACES (which window, which tab, which
modal), while wave 5 came from a read-only STATE-COVERAGE AUDIT that enumerated the
visibly distinct draw branches of those surfaces from the source and checked each against
the `.gui.json` dumps the census had already written. Its reading was that all 14 windows
were MODELLED and none was COVERED: what had been photographed was the product's RESTING
state, with every in-progress, blocked, held, refused, superseded and authoring state
absent. NO NEW C# LANDED WITH IT - every lane uses ops and verbs that already shipped, and
the single highest-yield lever (`MissionConfig tree=... loop=true`, used by ten-plus
non-GUI specs and by zero GUI ones) had simply never been pointed at a window.

Six of the ten are ordinary census lanes on committed hosts (`GUI-13`..`GUI-19`).
THE OTHER FOUR ARE A NEW SHAPE: `GUI-20`..`GUI-23` CLONE the `RVR-8` / `RVR-10` /
`RVR-13` / `RVR-17` driver chains and append a census capture tail, which no non-GUI spec
had ever carried. They exist because the Logistics window's whole failure vocabulary - the
`Held:` Status cell, the yellow dated `Last run held on <date>: ...` detail line,
`Recent runs:`, the Runs column's `N, M held` (all as reworded by Logistics Model 1,
2026-10-02; the lanes were designed against the earlier `Last cycle blocked: ... (checked N
ago)` line, the separate Delivery badge and the `Cycle = N / M skipped` column) - is only on
screen while a route is actually holding, and no static fixture can be in that state. The
clones deliberately declare NO `[expectations.routes]` block: the ORIGINALS keep that
gating, and dropping it is what lets a clone append the extra `TimeJump` that moves a held
run's date (it aged the old `(checked N ago)` suffix) without reding a cycle-count window. RVR-14's clone was DROPPED
rather than written, because under the old all-or-nothing rule it held with RVR-13's own
literal. Since 2026-12-23 (a run fills each stop up to its room and is held only when
nothing fits) RVR-14 delivers a PARTIAL run, a window state no census lane photographs yet.

| lane | host | what it photographs |
|---|---|---|
| `GUI-13-census-logistics-candidates` | `rover-route-recorded` (SPACECENTER) | the Logistics window's Candidates section POPULATED, collapsed then with every `cand:<treeId>` detail panel open - the route-CREATION workflow, which GUI-3's own header records as still owed. That host is the route-CANDIDATE fixture by construction: two fully sealed trees and no `ROUTES` node |
| `GUI-14-census-settings-and-facility` | `fresh-career` (SPACECENTER) | both Settings Wipe buttons GREYED (the window's only two disabled controls, claimed from the dump's `enabled` field rather than from hover), Low and High sample density, all five Diagnostics toggles armed - then a driven `KscAction upgrade-facility` so Career State's Facilities tab has a row above level 1 and Milestones a credited row, both also at the declared 520x200 floor |
| `GUI-15-census-career-contracts` | `career-contract-pad` (SPACECENTER) | the Career State Contracts tab with REAL ROWS, on the one fixture whose ledger sidecar carries two accepts and no terminal row - every prior capture, including the operator's own dense career, read `Active (0)` |
| `GUI-17-census-missions-loop-mun` / `GUI-18-census-missions-loop-duna` | `mun-orbit-recorded` / `duna-direct-recorded` (FLIGHT - `MissionConfig` is `RequiresFlight`) | the Missions tab with a loop ARMED: eight states behind one switch, against every prior dump reading `value=False`. The pair takes the two LABEL forms of the period cell (phase-locked, re-aim), which are a different control set from the editable field rather than a different string |
| `GUI-19-census-timeline-supersede` | `refly-a-recorded` (FLIGHT) | the Timeline window over the one committed fixture carrying a `RECORDING_SUPERSEDES` entry, across all four tabs in FLIGHT - three of which had ZERO captures in that scene, and FLIGHT is the only scene the `W` column draws in. Plus the third and last period rendering, the editable form |
| `GUI-20-census-logistics-hold-second-cycle` | RVR-8's `rover-relay-c-recorded` (FLIGHT) | the richest of the four clones, because RVR-8 delivers a cycle before it blocks (rover A's tank staged empty, so the second run is held on the spent source): the Paused row with its dated hold detail line, `Recent runs:`, the dated `Last delivered on <date>: ...` line, Runs `1, 1 held` - then the ACTIVE section with `Pause` and the `Held:` Status cell (declared a MAY) |
| `GUI-21-census-logistics-hold-origin-empty` | RVR-10's host + its `liveState` patch (FLIGHT) | the `OriginLacksCargo` hold over a drained source, the yellow `Held:` Status cell on the PAUSED row (the cyan `New (not yet run)` cell and guidance line it was designed for are gone since Logistics Model 1), Runs `0, 1 held`, and NO `Recent runs:` header - a blocked run emits no ledger cargo rows, so the ABSENCE is the state |
| `GUI-22-census-logistics-hold-destination-full` | RVR-13's host + its `liveState` patch (FLIGHT) | the `DestinationFull` hold over an endpoint with its tank AND its slots full (either one with room lets the run fly, owner ruling 2026-12-23). The `<dest> tanks full:` capacity line is NOT bought and cannot be: it is gated on `RouteStatus == DestinationFull`, which the loop dispatch path never assigns |

WAVE 6 (authored AND FLOWN 2026-09-22, all four PASS on attempt 1 at 55-88 s wall, nine
flights on one pinned DLL) is FOUR lanes, `GUI-24` through `GUI-27`, and its input is
the SEAM rather than an audit: PR #1734 added the automation-only operations that write
the window state a player writes with a click - `UiAction op=state` (a window's scalar
view state), `op=sort` (a table's column and direction), `op=select` (the Missions tab's
include affordance), `op=edit` (the three in-place rename editors), `op=run await=false`
(dispatch a batch and LEAVE IT RUNNING), three Logistics raise rows and
`RouteCommand action=link|unlink|set-cadence`. Wave 5's audit named these states as
unreachable; this wave photographs them.

THREE OF THE FOUR WRITE STATE A SAVE WOULD KEEP - both archive flags, `op=select`'s two
Mission fields, the recording rename a rival arm commits, and a route's link and cadence.
Each runs on the throwaway copy the harness stages from its template, and NO FIXTURE IS
EVER HARVESTED FROM THESE RUNS. That is a LANE RULE, not a property of the ops: nothing in
the seam can tell a staged fixture from a real career.

| lane | host | what it photographs |
|---|---|---|
| `GUI-24-census-timeline-filters` | `fixtures/local-saves/c1-gui` (SPACECENTER) | the Timeline window's scalar view state: each of the three source toggles OFF, the archive filter ON, the Custom range revealed with the window's only two sliders, two time-range presets and the entry list scrolled - eight states that read one identical value in every dump the census holds. Plus the Career window's two `Pending in timeline` folds COLLAPSED, which draw only under the divergence layout a long career produces |
| `GUI-25-census-missions-state-sort-edit` | `interbody-route-recorded` (SPACECENTER) | both archive filters of the Missions window, four sort states across its two COLLIDING tables (the Recordings tab's Phase sort replaced the Info-toggle capture when the toggle was removed 2026-09-26), and all three in-place rename editors ARMED but not committed - the mid-edit layout no census gesture could reach, since the arming gesture is a double-click. Plus the Logistics route table sorted, the `Confirm: Delete Route` modal, and a round-trip-linked route at a non-1x cadence. The only committed host carrying stable Mission ids, auto root group names AND two routes at once |
| `GUI-26-census-createroute-and-running-batch` | `rover-route-recorded` (SPACECENTER) | the Route Trim window's Create form (`op=target window=routetrim mission=`; it replaced the `Create Supply Route?` confirm on 2026-12-12), which needs a drawn route candidate carrying both `Tree` and `Analysis` - which only this host has. Plus the in-game test runner photographed WHILE a batch runs: `await=false` is the only way past the default form, which cannot terminate until the batch stops and so always photographs results |
| `GUI-27-census-missions-include` | `bdock-recorded` (SPACECENTER) | the Missions tab's per-vessel include affordance: every vessel and every derived partner journey excluded (the greyed tab), every one included again (the partner-journey renderer's first picture), and one vessel excluded among included siblings |

THREE STATES IN THIS FAMILY HAVE NO HOST AT ALL and are filed rather than faked, each
re-derived from the committed bytes: no fixture and not the operator's own career carries
an archived RECORDING or an archived MISSION (so both archive captures show the FILTER
CONTROL moving, never a row), no fixture carries a DORMANT route (so
`popup=deletedormantroute` is declared as a REJECTED), and Real Spawn Control's four sort
states cannot be reached because `op=sort` refuses a closed window and that window
FORCE-CLOSES itself when there is no nearby spawn candidate. A fourth, the `" (partial)"`
inclusion suffix, was not reachable through `op=select key=vessel:` (it resolves a ROW and
applies to ALL of its own interval keys, so the outcome is `All` or `None`); since coverage
wave 6 `key=leg:<intervalKey>` writes ONE interval key and reaches it
(`MS-1-mission-leg-trim-clone`).

**THREE MORE CAME OUT OF THE FLIGHTS, and if you author a census lane read these first**
- each was a run that PASSED every pinned line over a picture showing the wrong thing, a
failure mode no log contract can catch:

1. **A full-width IMGUI window HIDES a raised `PopupDialog` in the PNG.** A `PopupDialog`
   is uGUI; KSP's legacy `OnGUI` pass paints over it. Both Logistics modals were invisible
   in their first captures while `op=dialog` reported `open=true count=1` and the dismiss
   confirmed the modal had stood through the capture. `op=close` the covering window before
   any raise. GUI-10 never hit it because only the 250 px `main` window was open.
2. **`op=run await=false` is a RACE the seam cannot win, and the best margin on record is
   about one second.** `running=` is read at DISPATCH. `TrajectoryMath`'s whole eight-cell
   batch ran in 149 ms and the capture landed 58 ms later, so the PNG read `idle | 8 passed`
   under a label claiming a running batch. `Periodicity` is the LONGEST SPACECENTER
   category measured at 1.43 s, and 816 ms of that is ONE of its nine cells - so GUI-26's
   screenshot, requested 115 ms in, is reproducible, while the `.gui.json` beside it was
   written SIXTEEN MILLISECONDS before `BATCH_COMPLETE` and is correct by a coin flip. So:
   the PNG is the product of a running-batch label, the dump pin stays at `patched=` and
   says nothing about the batch (a pin that demanded a running dump would be flaky on a
   16 ms race), and the image is read after the flight.
3. **`op=expand key=all` cannot open a GROUPED display block**, so a recording inside one is
   undrawable and `op=edit field=recordingname` on it answers `edit-not-drawn`. The
   Recordings tab has two block kinds and only `ChainId` is enumerated;
   `DrawGroupedRecordingBlock` keys its block `"<groupName>::<identity>"`. Key such an edit
   to a single-member block.

All seven are in `docs/dev/todo-and-known-bugs.md` under
`GUI-CENSUS-WAVE6-RESIDUE-2026-09-22`.

Steps 2 to 6 below apply to any census lane. In order:

1. **Stage the host - WAVE 1 ONLY.** Those two lanes need a save with rows in every
   window, which is the operator's own long-lived career - it cannot be committed and
   cannot be minted by a builder, so it is an OPERATOR-LOCAL fixture:

   ```
   python tools/stage_local_fixture.py \
       --from "../Kerbal Space Program/saves/c1" --as c1-gui --no-quicksaves
   ```

   Without it the run is refused PRE-BOOT as `INVALID(staging)` with that command in
   the error (`hlib.local_fixture_hint`). See `fixtures/local-saves/README.md`. The six
   wave-2 lanes skip this step entirely: their hosts are committed, which is also why
   their analyzer rows are left GATING where wave 1's are declared report-only.

2. **Provision, so the automation instance carries the DLL these lanes need.** Both
   lanes drive `CaptureScreenshot`, `UiAction` and `DumpGuiTree`, and a stale
   automation DLL answers `not-implemented-v1` after a whole boot:

   ```
   cd Source/Parsek && dotnet build          # from the building checkout's own dir
   cd harness && python provision/provision.py --profile stock-minimal
   ```

   Then verify the AUTOMATION DLL carries the verbs (the repo's CLAUDE.md, "Verify the
   deployed DLL after building" - a UTF-8 `#Strings` grep for `DumpGuiTreeImpl`, not a
   UTF-16-only one).

3. **Fly.** One lane at a time; they share the machine lock.

   ```
   python run.py --id GUI-1-census-ksc
   python run.py --id GUI-2-census-flight
   python run.py --id GUI-3-census-logistics-routes      # and GUI-4 .. GUI-8
   python run.py --id GUI-10-census-dialogs
   python run.py --id GUI-12-census-testrunners
   ```

   MEASURED WALL, so a run that has not finished in a couple of minutes is stuck rather
   than slow. Every figure below is a PASS on attempt 1:

   | lane | wall | captures (PNG + dump) | reading run |
   |---|---|---|---|
   | `GUI-1-census-ksc` | 96 s | 22 + 22 (+ the recorder's own probe) | `2026-09-11_0548` |
   | `GUI-2-census-flight` | 57 s | 4 + 4 | `2026-09-11_0551` |
   | `GUI-3-census-logistics-routes` | 80 s | 14 + 14 | `2026-09-11_1548` |
   | `GUI-4-census-missions-docked` | 67 s | 16 + 16 | `2026-09-11_1551` |
   | `GUI-5-census-career-ksc` | 66 s | 17 + 17 | `2026-09-11_1553` |
   | `GUI-6-census-flight-playback` | 74 s | 12 + 12 | `2026-09-11_1556` |
   | `GUI-7-census-flight-recording` | 59 s / 63 s | 8 + 8 | `2026-09-11_1559`, re-flown with the two hover flags as `2026-09-15_1539` |
   | `GUI-8-census-empty-states` | 61 s | 12 + 12 | `2026-09-11_1601` |
   | `GUI-10-census-dialogs` | 67 s | 8 + 8 | `2026-09-15_1538` |
   | `GUI-12-census-testrunners` | 89 s | 7 + 7 | `2026-09-15_2057` |

   THE WALK IS THE SMALLER HALF, measured off GUI-1's own log: KSP boot to the seam's first
   `recv` takes 37 s, the `LoadGame` 8 s, and all 115 steps - 22 captures, 22 dumps, the tab
   walk and the one-cell batch - 29 s. So a slower host moves the boot, not the census, and
   wave 2's 59 to 80 s over 50 to 82 steps is the same shape. The budgets are far above every
   measurement (1500 / 1000 for wave 1, 1200 / 1200 / 1200 / 1200 / 900 / 900 for wave 2) on
   purpose: the product is the images and the trees, and a KILLED run leaves neither.

   THE WAVE-2 QUESTIONS ARE ANSWERED, and the answers are why the budgets stay where they
   are rather than being tightened to the measurement: `GUI-3`'s `Set Parent Group` DID
   resolve an auto-generated group name and its link picker DID open with no arming click
   (both are gone from the game since);
   `GUI-6`'s part-showcase corpus DID give Real Spawn Control a candidate, which closes
   GUI-CENSUS-SPAWN-CONTROL-NEEDS-A-CANDIDATE-HOST. In every lane the speculative steps sat
   in the last third BECAUSE a driver-INVALID run still harvests every picture taken before
   it; none of them was needed, since all six passed first time.

   THE HOVER CAPTURES ARE STILL THE OPEN QUESTION, and worth knowing before you author a
   hover step. Measured on those runs: `op=pointer` lands the OS cursor on the control (read
   back within 1 px) and IMGUI's hover does NOT paint, so a tooltip or disabled-echo capture
   is a picture of the un-hovered window -
   GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT.
   The op now carries two OPT-IN flags aimed at exactly that, both defaulting false so every
   lane written before them is byte-identical: `focus=true` brings the game window to the
   foreground before the move (so it owns the input queue when the move lands), and
   `nudge=true` sends one relative `SendInput` `(+1,0)`/`(-1,0)` pair after it, so the
   window receives a real `WM_MOUSEMOVE` rather than only a new cursor position - which is
   the discriminator, since `SetCursorPos` WARPS the cursor and Unity's per-frame sample
   follows a warp while the mouse EVENT stream does not. The answer reports what they did
   (`focus= nudge= fgOutcome= fg= tooltip=`, appended after `via=` so the existing wave-2
   log contracts still match), and `tooltip=` is the strip text as of the settled frame -
   the reading four census captures could not state at all. `GUI-7-census-flight-recording` is
   the lane armed with them, and BOTH HAVE NOW FLOWN AND BOTH REFUTED THE HOVER (run
   `2026-09-15_1539`, PASS attempt 1): `fgOutcome=attached` on one move and `already` on the
   other with `fg=true` after both, the `SendInput` pair accepted on both, and `tooltip=-`
   either way. The same run measured WHY, through the probe the strip latch writes from
   inside a Parsek `OnGUI` Repaint: `Event.current.mousePosition` reads screen origin
   (`eventScreen=0.0,0.0`) on every probe while `Input.mousePosition` tracks the commanded
   point exactly (`input=133,558` -> GUI y 162 against a commanded `133,161`). So the
   position IMGUI computes its hit test from never follows the cursor at all, and neither
   flag changes that. Treat the pair as the MEASUREMENT it turned out to be: they stay in so
   a future candidate is compared against a reading, and a hover lane must still not pin a
   non-empty strip. THE OPERATOR-DESKTOP CAVEAT GETS WORSE WITH `focus=`: the
   op already yanks the operator's own cursor machine-wide, and `focus=true` additionally
   STEALS the foreground from whatever he is doing mid-run. Both facts go on one Info line
   per move, so a run whose captures look wrong reads back against "someone was using the
   mouse".

4. **Read the pictures**, from inside the run's own shots directory:

   ```
   python tools/gui_contact_sheet.py results/<runId>_shots
   ```

5. **Read the trees**, which is the half the pictures cannot carry:

   ```
   python tools/gui_tree_view.py --batch results/<runId>_shots
   ```

   `--batch` writes one `<label>.gui.html` per dump plus a `gui-tree-index.html` in
   that directory, each page inlining the matching `<label>.png` behind the boxes -
   which works because the two verbs are driven as a PAIR under one label. The index
   is deliberately NOT `index.html`: step 4 above wrote that file into the same
   directory, and a shared name would mean this step silently replaced the picture
   sheet. Read each page's amber notes strip FIRST.

6. **Copy the directory out** if the census matters (the retention pass above).

### Stock gameplay settings per run (`[runtime] kspSettings`)

The game-settings test axis flies a lane at a stock `settings.cfg` value the shared
instance does not carry, without re-provisioning it for everyone:
`kspSettings = { MAX_VESSELS_BUDGET = 8, DECLUTTER_KSC = false }` under `[runtime]`.

- **A closed key set**: `MAX_VESSELS_BUDGET` (int >= -1) and `DECLUTTER_KSC` (bool,
  written `True` / `False`). Any other key or a wrong-typed value is an INVALID-SPEC
  (`hlib.validate_ksp_gameplay_settings`).
- **Same patch / restore contract as the census frame below**, on its own marker
  (`settings.cfg.harness-gameplay-restore`): marker first, then only the declared values
  rewritten; teardown restores and deletes the marker; every run's STAGE heals a leftover
  marker first; re-provisioning deletes one.
- **Fails closed.** A declared delta the shell cannot apply (an unwritable file, a
  declared key the file has no line for, which an append would leak past the restore)
  refuses the run pre-boot as `INVALID(staging)`: a lane flown at the profile's budget
  would measure the wrong game. A leftover marker whose stage heal FAILS refuses EVERY run,
  declaring or not, because the file may still carry another lane's values. The
  window-size override below only warns, because a cropped frame is still a frame.
- Consumers: `VB-1-ghost-vessel-budget` (ghost map vessels vs a binding stock budget) and
  `RACE-28-older-saves-refused` (a multiplayer game over a budget that is off).

### Ledger walk row lines (`[runtime] ledgerTracing`)

A ledger walk prints a line for each row of the career (`Earning: subject=`,
`Credited milestone '`, `Reservation bounded by`, `Complete: contractId=` and the like) only
while the `ledgerTracing` setting is on; off, it prints one
`Ledger walk row lines off (ledgerTracing=False): rows=N` line. With it off a `required`
pattern on a row line never matches and a `forbidden` one never fires. A lane that reads one
declares `ledgerTracing = true` under `[runtime]` (the settings sidecar is staged with it on,
so the first load's walks print too; teardown puts it back off) or turns it on with a
`SetSetting` step. `hlib.LEDGER_WALK_ROW_LITERALS` lists the line heads and
`LedgerWalkRowReaderTests` holds every lane to it.

### The census frame (`[runtime] screenResolution`)

Every GUI census lane (`gui-census` tag) declares `screenResolution = "1920x1080"` under
`[runtime]`, and no other lane does (`ScreenResolutionSpecTests` in `lib/test_hlib.py`
pins that set against the tag). The provisioned `stock-minimal` instance runs KSP at
1280x720, which cropped every Parsek window wider or taller than that (Missions floors at
1355 px, Logistics at 1410 px, several Settings states run past 720 px). The render and
map lanes stay at 1280x720 because their readings may depend on pixel sizes.

- **Allowed values** are `"1280x720"` (the profile default, a no-op) and `"1920x1080"`;
  anything else, and any unknown `[runtime]` key, is an INVALID-SPEC, so a misspelled
  opt-in cannot silently fly at 720p.
- **How it is applied.** A Unity `-screen-width` argument would not survive: KSP's
  `GameSettings` calls `Screen.SetResolution` from its own `settings.cfg` ten frames
  after boot. So STAGE writes a restore marker (`settings.cfg.harness-screen-restore`,
  the original `SCREEN_RESOLUTION_WIDTH` / `SCREEN_RESOLUTION_HEIGHT` / `FULLSCREEN`
  values) and then rewrites exactly those three values in the instance-root
  `settings.cfg` (windowed). TEARDOWN, in the per-attempt finally, writes the original
  values back and deletes the marker, so the file is byte-identical after the run (a
  provisioned `settings.cfg` carries all three keys; a key a hand-made file lacked is
  appended by the apply and stays).
- **Crash safety.** Every run's STAGE first restores from any marker it finds, whether
  or not that run declares a size, so a run whose harness process was killed before
  teardown is healed by the next run on the instance. A marker left in place (a restore
  that failed) is never overwritten: a run that finds one flies at the current size with
  a Warn, and its teardown retries the restore. Re-provisioning also deletes a leftover
  marker, since SETTINGS rewrites the whole file. Teardown can run while KSP is still
  alive after an exception on the harness side; KSP may then rewrite `settings.cfg` when
  it exits, but the next run's zombie check refuses to start while any KSP is live, and
  its stage heal runs after that. The one gap: a run from an OLDER branch without this
  code would fly at the leaked size until a newer run stages.
- **The desktop has to hold the window.** The run clamps each axis to the primary
  monitor's work area minus the window frame, read DPI-aware, and logs a Warn naming the
  size it used. The dev machine's desktop (2560x1440, work area 2560x1392, frame 16x39)
  hosts 1920x1080 unclamped.
- **What reads it.** Every `.gui.json` records the `screen` it was taken at, and
  `tools/gui_mirror.py` / `tools/gui_mirror_fidelity.py` size each capture from its own
  dump, so a mirror built over 1280x720 and 1920x1080 corpora renders each at its frame.

### Ghost samples of any lane (`[runtime] ghostSamples`)

`ghostSamples = "all"` (or recording tree ids separated by commas) under `[runtime]` makes the game write what
it did with each ghost of those missions, twice a second and at every change: recorded time, place on its body,
launch number, mesh and visible parts, camera and watch, map icon and line. It works on any existing lane, on
every install, changes nothing the lane judges, and keeps the lane out of a shared boot. The file is
`results/<runId>_shots/parsek-ghost-samples.jsonl` (at most 64 MB); its format is in
`docs/dev/design-autotest-autorun-hooks.md` -> "Ghost samples".

**Comparing them** (`tools/compare_ghost_samples.py`, pure half `lib/ghostcompare.py`):

```bash
dotnet build ../Source/Parsek.Tests -m:2 -p:SkipKspDeploy=true
python tools/compare_ghost_samples.py --samples results/<runId>_shots/parsek-ghost-samples.jsonl \
    --log results/<runId>_shots/KSP.log --save results/<runId>_save --tree <start of the tree id> \
    --out ../../logs/investigations/<topic>
```

Give the save the run left behind: a load can cut a recording in two, and the second half then has a new id every time, which
only that save shares with the samples (a run stopped before it saved left the staged one). A slim save ("Flights on a local
fixture are kept slim") is refused until `rebuild_local_save.py` has put it together. It works for a loop, a supply route's flight, a rewatch and a flight replayed after a rewind, on any save. The C# test
project first writes, for exactly the sampled frames, where the calculated flight and the recording have each ship
(`GhostExpectationsTests`, about half a minute; the save is only read). A replay is held to the recording. Where a recording holds
nothing for its first seconds (30 at most) and then a coast, it is held to the orbit of that coast. A loop or
route is held to the calculated flight, and a difference of that one from the recording counts as planned only when it is
of a kind the rules know (turned with its body, an aimed arc, a burn carried
on that arc, an aimed arc in place of a burn, circling, beside the live station) and the calculated check
of that launch passed; else it is a fault. What became of a burn elsewhere than recorded is
told by its change of speed, with gravity and the turning of the body taken out: the recorded change (within a tenth and 8 m/s) is a carried burn, none
(under 1.5 m/s) an aimed arc in its place, as round the Sun, and anything else is another shape, a fault, also where a single sample leaves the way by more than that; one too short for two ways
of 0.4 s is held to the length of its way only, and one that keeps its height is called turned before this is asked. Each ship of each launch gets `ok`, `planned`, `not measured` or `fault`; a
`note` changes no verdict. `--log` takes the path of the run's `KSP.log` also where a slim run left it compressed (`KSP.log.gz`) or only a
pointer to it (`KSP.log.where.txt`), and reads it line by line, however long it is; a log with a part left out, or one that did not begin to
sample this flight as often as the samples say (`[GhostSamples] sampling follow=`), keeps the run from being called ok. The log of another run of
the same mission is not noticed. **Limits:** a ghost may stand 5 m from its place, plus the float step of the scene. A replay is held to the
recorded points and orbits themselves. Where the game's rule (`CoastArc`) bends the way between two points of a burn or a coast, that is the bent
place alone, not the straight line too, if it is no further from the line than the recorded speeds allow; a ghost beside it is a fault. The bend is
held to the speeds recorded at its two points (`ArcSpeeds` in the C# test project; in the row `bendoff` of `bendtol` m/s, and `bendopen`, the metres
that leaves open in the middle). One that leaves and arrives at those speeds counts at any width. One that does not, or has no recorded speed at an
end, counts up to 40 m, and a wider one is `not measured`. **What the game and the expectation still share:** the recording as it was loaded, its points, speeds
and orbits, and the choice of the piece that holds a moment; which stretches bend at all, and a bend of up to 40 m the speeds do not bear out; in a
burn the size of the bend, which the game takes from the same two speeds (how it turns them is checked, from the stretches beside); and for a loop or a
route the plan and the path of the calculated flight, which is the game's own code and has its own check (`LoopCheck`). A place on a point or an orbit is worked out
without the game's path code. Added is only what is left of the way the game leads a
ship from its last point onto the orbit predicted from there. An expectation file without the bent places (`bend`, written since
2026-12-27) allows what the recording does not say between two points, up to 40 m; past that a
sample beside their straight line is `not measured`, with how many and how far, and never ok; one on the line is good. Nothing is a share of the distance to a body. A sample within a tick of a
joint between two pieces of a recording may stand on either piece, up to a tick of its way further. The body is the one the
calculated flight has. Beside the live station of a dock the place is `not measured` unless the sample says how far that station
was. A ship that still comes over from its own path to that station is drawn between the two, by the way the station is turned, which nothing here
knows: how far from the station that can put it (from the one share less the other to both, `side` and `over` in the row) and how far off its place (twice `side`) is `not measured`, and more is a fault. While a ship is
docked at a real station the map shows the station alone, which the calculated check accepts. **Parts:** as many must be drawn as the game counts on the ghost, that count is held to the recording (what the ship began with, less
what its events drop or destroy; a recording without that count in the expectation file is `not measured`), and a loop draws as many as the rewatch did when both are in the samples; samples without
the counts are `not measured`. **Hidden as too far away** is a fault for the watched ship and for one that should stand inside the range of
a mesh (50 km, read from `ParsekConfig.cs`) from the scene, else `not measured`; a ghost whose mesh is off has no place. The first line of a ghost whose mesh comes on, or is said to be hidden, within a second is
`not measured`. A gap counts from the last frame a ghost was seen in to the
next one. A replay whose expected place the test project could only take from the product's own positioner (beside a real
station) says so in a note. A note is also a ship that is still drawn at its end while the watch holds it there, and the end of a flight when it was watched to 16 s before it or nearer: a watch counts
down to the end, so a lane leaves some seconds before, and the report says how many seconds nobody saw. Each launch needs good
samples on both sides of its own liftoffs, landings, docks, undocks and edges of space; a burn, or a whole recording, that
only another launch of the same samples was watched for is a note (`seen in another pass only`). The rewatch speaks for no
launch. The runs of a route are counted from where it was switched on; a launch the route kept at home is not expected, and a
route that is switched off is no flight. `--dry N` compares the samples the calculated flight itself would give
for N launches: it checks the tool and a mission before a flight; with `--route` that flight is a supply route. With `--lane
scenarios/X.toml` too, only what that lane would watch of it is compared: what comes out as not measured is what the lane misses. `--samples` can be given twice, for a replay and a loop
flown in two runs. Exit code: 0 ok or planned, 1 fault, 2 not measured, 3 could not compare.

**Writing such a lane** (`tools/make_loop_lane.py`, pure half `lib/looplanes.py`): from the rows of the calculated check it
writes the lane of a mission, its rewatch and then two or three launches of its loop, with 10 s at 1x around an event at the
time that launch has it. `--plan` says what each pass stops for:

| Plan | Rewatch | Launch 1 | Later launches |
|---|---|---|---|
| `short` (default, 2 launches) | every event but the burns; warped | every event; a coast that would fly above 50x is jumped, with one look at its middle when it is over 3000 s | liftoff, landing, dock, undock, edges of space and the end; every coast over 25 s is jumped |
| `pilot` (3) | every event; warped | every event; warped | as `short`'s launch 1 |
| `warp` (3) | every event; warped | the same | the same |
| `ends` (2) | none | the end; the way there is jumped | the same |
| `bodies` (2) | none | into and out of a body's space, landings and the end; the way there is jumped | the same |

Behind an undock the watch is started again on the ship the lane goes on with, because the game stays with the vessel the watch
was started on. No plan turns `ghostRenderTracing` on: its lines for every ghost and frame were nine tenths of a log of 1.6 GB, and
the comparison reads none of them. The live check `loop-seam-teleport` needs that trace, so in these lanes the comparison alone
looks for jumps.

A jump loses nothing the comparison could read, because ghosts are hidden above 50x. It is not possible in a rewatch, and
not while a watch runs, so the lane leaves the watch, jumps to 6 s before the stop, waits 5 s at 1x until the ship in focus stands still on its legs (a watch
is refused while it moves over the ground) and watches again (about 6 s, 8 s more for
a mission that docks: a real station that is still loaded would stay where it stands). A watch names the recording its ship
has at that moment; the dry check finds one that is asked for before it begins. Several `--mission` numbers make one lane
that flies them in one boot, each from the save as it was; `--boot-minutes 45` shares all missions out that way.
Every pass is watched at 1x from 8 s before its end to after it. When the watched flight ends the watch holds for 3 s of game
time, also while other ships of the flight are under way or the next launch leaves, so a launch is left 1.5 s after its end; then the lane waits at 1x to
5 s after it without a watch. A rewatch counts down and leaves by itself at its end: the lane waits across that and never asks it to stop (that would be
refused), so nothing of it is seen after its end. The end is the last one the rows give a time for. Past a planet it can lie months after the last recorded
moment and after the next launch of the same ship: the last jump then goes to a minute before that launch (before the last recorded moment, where the rows hold no later
launch) and the rest is warped under one watch, because a watch started later would be of the new launch, and the lane goes on with the first launch after that end. Where the rows have no time for it the tool
says "the end has no time" and writes no lane.
`--estimate` prints the time of every mission in the rows. The tool checks a lane before it writes it (every event a pass is
flown for in a 1x stretch, every end watched at 1x just before and just after it, a watch on before and after every landing, dock, undock and edge of space, waits in order, a valid spec, the save of the launch there for a rewatch). A committed fixture cut
from a flight has no such save: `--no-rewatch`. A flight a supply route was made from cannot be looped by hand, so stage a career with
`stage_local_fixture.py --drop-routes` and give that staged copy as `--save-dir`. `--resumes` is for a ship in focus whose recording goes on after a load. Lanes go to
`scenarios/local/`, which git ignores: a lane of a private save is not committed. `--focus-pid` names the ship the loop is
seen from: far from the path (a watch ends by itself within 30 km of it, `GhostNearShip`, which the lane forbids), not on the ground (it is
put down anew after every watch; the tool refuses such a ship), and with no docking port beside another one's, or the watch is refused
(`unsafe:DockingCapture`). Where the save has no such ship, `--focus-away` puts the one in focus on an orbit round the Sun first
(`CheatTeleport op=orbit-direct`), with `--resumes` when its recording goes on after the load.

### The census op vocabulary (what a coverage lane reaches for)

The lanes above photograph WINDOWS, with the wave-3 one photographing MODALS. A
code-derived inventory of the player-facing
surfaces found 22 of 57 with a picture after wave 1, and the rest needed either data the
fixture lacked, a CLICK, or a surface the GUI-tree recorder cannot see at all. `UiAction`
carried six further ops for the last two classes, and wave 2 drove all six - taking the
reading to 27 of 57 (`docs/dev/design-gui-inventory.md` section 2, which also records that
the "105" this paragraph used to carry was a hand-sum error). `raise` and `dismiss` came next
and are what wave 3 flies, taking it to 33 of 57; `run` is the newest, and wave 4 flies it to
34 of 57 with the window class CLOSED. The full contracts are in
`docs/dev/design-autotest-command-seam.md` -> `#### UiAction`, and what follows is the
authoring summary.

| op | shape | what it reaches |
|---|---|---|
| `pointer` | `op=pointer x= y=` or `op=pointer park=true`, plus `[focus=] [nudge=]` | moves the REAL OS cursor into the client, INTENDED to make Unity's own hit test run: hover styles, `GUI.tooltip`, the per-window tooltip echo strip, the disabled-hover echo. MEASURED 2026-09-11: the cursor lands (read back within 1 px) and the hover does NOT paint, so none of those four surfaces is reachable yet - GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT. `park=true` goes to the client corner so a LATER capture is hover-free, which still works and is still worth doing. `focus=true` (take the foreground first) and `nudge=true` (one relative `SendInput` pair after the move, so the window gets a real `WM_MOUSEMOVE`) are the two OPT-IN flags aimed at that defect, both defaulting false and both unflown; the payload reports `focus= nudge= fgOutcome= fg= tooltip=` |
| `find` | `op=find window= text= [ctrl=] [index=]` | captures one in-memory GUI tree and answers a control's `x y w h cx cy`, so a spec chains `${stepN.cx}` / `${stepN.cy}` into a `pointer` step. The MATCH LADDER is exact, then prefix, then contains, first rung with any hit winning outright - which is what lets `text=Real Spawn Control` address the live `Real Spawn Control (0)` without a spec guessing the count |
| `expand` | `op=expand window=<missions\|logistics\|kerbals\|testrunner\|testrunnerglobal> key=<all\|none\|prefix:value> [state=]` | a window's own set-of-expanded-keys: group folders, chain blocks, mission vessel / leg rows and each mission's Collapse / Expand (`mission:<id>`, named keys only: `key=all` / `key=none` skip it; the Events foldout's `digest` prefix is gone), logistics route / candidate / section rows, Kerbals roster / flights folds, and - since wave 4 - either test runner's category folds through ONE `category:` prefix, one set per window with `window=` saying which (`TestCommandUiState.ExpandableWindowNames` is the authority on the list). BOTH runner windows OPEN with every category expanded, each seeding its fold set from its own discovery, so `key=none` is the load-bearing direction there: GUI-12 read `changed=113 expanded=0 total=113` on each, then `changed=1 expanded=1 total=113` for `key=category:GuiTree` |
| `target` | `op=target window=<structure\|profile> mission=<id or name>`, or `window=routehistory route=<id or name>` | opens the Structure window (the Mission Log) or the Mission Profile ON a mission (its Mission id, tree id or name) through its production opener, so it draws a populated window instead of empty chrome; `route=` on either is refused (`target-route-retired`: a route's runs are the Route History, `window=routehistory route=`). `window=routetrim` takes exactly one of `route=<id or name>` (the Trim form of a stored route, through the detail Trim... button's opener) or `mission=<tree id>` (the Create form of a route candidate the Logistics window draws; `target-not-a-candidate` otherwise, both `target-route-and-mission`) |
| `trim` | `op=trim window=routetrim [trimRow=N trimTick=<true\|false>] [trimPress=<apply\|createpaused\|createactivate\|cancel>]` | the open Route Trim window: no argument reads it (mode, rows, ticks, tickable rows, whether the confirm is enabled, the choice, the summary, result and warning lines); `trimRow` + `trimTick` ticks or clears one section through the row's own click body; `trimPress` presses one button through its own body (Apply / Create Paused / Create and Activate refused while the confirm is greyed). `routetrim-not-open` without an open window |
| `run` | `op=run window=<testrunner\|testrunnerglobal> category=<InGameTest category>` | runs ONE in-game test category through THAT WINDOW'S OWN `InGameTestRunner` - the category header `Run` button's body - so a capture can show the window's own results table populated. NOT the `RunTests` verb, and that is the whole point: each runner window builds its own runner with its own reflection discovery, so a `RunTests` batch drives a THIRD runner and leaves both windows reading "not run". Two-phase, polling `!runner.IsRunning`; `category=` is REQUIRED (never defaulted to everything) and the refusals are typed - `run-unsupported-window`, `run-category-arg-missing`, `run-category-unknown` (zero discovered tests), `run-runner-not-ready` (the window never drew, so its runner does not exist yet - put an `op=open` before it), `run-already-running`, `run-await-arg-invalid`, and the post-call `run-not-finished`. AN OPTIONAL `await=` (ABSENT MEANS TRUE, so every lane written before it is byte-identical) switches it: `await=false` returns as soon as the batch is confirmed dispatched, which is the ONLY way a capture can show the runner's RUNNING control bar - the default form returns once the batch has ENDED, so the table it photographs is always a finished one. Its payload is its own (`started= finished= discovered= running=`) and NOT the tally: mid-batch a Running row counts into `total` and into none of passed/failed/skipped. A category whose cells are all scene-ineligible finishes INSIDE `RunCategory`, so `finished=true` is a legitimate OK. By default the op's own runner is read by the addon's safe-point gate and nothing else executes mid-batch; under `await=false` a NARROW, OPT-IN relaxation admits exactly the six non-mutating verbs (`CaptureScreenshot`, `DumpGuiTree`, `RecordingState`, `MissionMark`, `ExportRenderManifest`, `ListHandles`) and still holds every other one - including `UiAction` itself, `RunTests`, and `FlushAndQuit`, which ends the process and would skip the runner's baseline revert. A held verb WAITS as long as the batch takes rather than timing out: the deferral clock is pinned for that pair. A LANE FLYING IT PINS `uiaction run ok ... failed=0` AND NOT THE `BATCH_COMPLETE` TALLY: `hlib.validate_spec` reserves the tally for a batch OWNER (a `RunTests` step XOR `[driver.autorun]`), and `CommittedBatchTallySourceSyncTests` only cross-checks those, so a pinned count here would be a hardcoded number with no gate keeping it true |
| `dialog` | `op=dialog` | reports the live Parsek `PopupDialog` (`name title buttons`), which `DumpGuiTree` cannot see because a popup is uGUI |
| `state` | `op=state window=<timeline\|missions\|kerbals> key=<name> state=<true\|false>\|value=<v>` | a window's SCALAR view state, the sibling of `expand` for the states that are single fields rather than sets. Timeline keys: `srcRecordings` / `srcActions` / `srcEvents` (the three filter-row source toggles, all reading `true` in every census dump), `archived`, `customRange` (reveals the window's only two sliders), `preset` (a VALUE key taking one of `Last Day` / `Last 7d` / `Last 30d` / `This Year` / `All`), `scrollY` (a VALUE key in pixels). Missions keys: `archived`, `scrollX` (`archivedMissions` was removed with the Missions tab's archive filter, 2026-09-30) (a VALUE key in pixels: the horizontal offset the window has only while a narrow screen caps it below its natural width; reads back 0 otherwise), `scrollY` (the list offset of the tab in front, 2026-12-26) (`expandedStats` was removed 2026-09-26 with the Recordings tab's Info toggle). Kerbals key: `scrollY`. `archived state=true` SHOWS archived rows (the Timeline's own positive sense, and the same persisted flag the Recordings tab's Archive checkbox writes in the opposite label sense). A mission's Collapse / Expand is not a state key: drive it with `op=expand window=missions key=mission:<id>`. TWO-SHAPED GRAMMAR: a bool key takes `state=` and REFUSES `value=`, a value key the mirror (`state-value-arg-not-for-key` / `state-bool-arg-not-for-key`), and neither has a default direction. `archived` IS ONE FLAG NAMED ONCE, valid on BOTH windows and always in the Timeline's positive sense: the Timeline's Archived toggle and the Recordings tab's Archive checkbox write the same PERSISTED bool (`GroupHierarchyStore.HideActive`) in opposite label senses, so a lane that sets it runs on a throwaway staged save. `key=srcRecordings state=false` is `REJECTED state-clamped-by-tab` while the tier filter is `rewindff` or `refly` - those tabs' own draw pass forces it back on - and the answer names the live tab. `scrollY` is the one key whose `after=` may legitimately differ from `want=`: the scroll view clamps it to its own content, which is why the payload reports the settled read-back |
| `sort` | `op=sort window=<missions\|logistics\|spawncontrol> column=<name> dir=<asc\|desc>` | a sortable table's column and direction, written through the same two fields the header click writes PLUS that window's own cache invalidation (the Recordings tab needs `InvalidateSort`, Logistics needs both section row counts cleared; without them the table keeps its old row order under the new arrow). 20 Missions sort states, 16 Logistics and 8 Spawn Control were unphotographed. ON `window=missions` THE OP APPLIES TO THE SELECTED TAB: that one window hosts two tabs whose column sets collide, so the seam narrows the vocabulary to the live tab, answers `sort-column-not-on-tab` for the other tab's column, and reports `tab=` in the payload - put an `op=tab` step first. Both args are REQUIRED |
| `select` | `op=select window=missions key=<vessel:<key>\|link:<id>\|leg:<intervalKey>\|all\|none> include=<true\|false> [mission=<id>]` | the Missions tab's per-vessel include affordance, its per-INTERVAL (leg) include (`leg:`, coverage wave 6: ONE `MissionCompositionNode.HeadLegId` through the interval checkbox's own body `MissionsWindowUI.ApplyIntervalInclusion`, so unticking a launch interval start-trims the loop) and its cross-tree partner-journey include, through `MissionVesselRowBuilder.ApplyVesselInclusion` and `Mission.IncludedForeignDockLinkIds` - the greyed / `" (partial)"` rows and an entire recursive renderer that had zero coverage. Key grammar is `expand`'s (split at the FIRST colon, so a mission interval key keeps its inner ones) and the bulk tokens CARRY their direction, so `include=` beside one is `select-include-with-bulk-key`. THIS IS THE ONE OP IN THE FAMILY THAT WRITES STATE PERSISTED WITH THE SAVE (`Mission.ExcludedIntervalKeys` / `IncludedForeignDockLinkIds` are serialized by the Mission codec), so a census lane using it runs on a THROWAWAY staged copy of its fixture - the op cannot enforce that, it is a lane rule. It reproduces the production click's conditional tail (`MissionStore.ClearLoopsConflictingWith` when including a link on a looping mission), because skipping it leaves two conflicting loops armed |
| `edit` | `op=edit window=missions field=<recordingname\|groupname\|missiontitle\|vesselname> key=<row> [draft=<text>] [commit=<true\|false>]` | puts one of the in-place rename editors into EDIT MODE with a draft: a label becomes a `GUILayout.TextField`, so it is a LAYOUT change and not a restyle, and the arming gesture is a double-click the seam does not synthesise. `commit=` DEFAULTS TO FALSE, the opposite of the seam's other write ops, because none of these commits is "write a name" - a group or mission-title commit renames a root group plus its auto `/ Debris` and `/ Crew` subgroups plus `Mission.Name` atomically and rejects BOTH halves on a collision, and a recording commit silently drops a row that has left the committed list. `key=` means a RecordingId, a group NAME, a Mission id or (`vesselname`, the Missions tab's ship-row rename) a `<missionId>:<headRecordingId>` pair depending on `field=`, and the reject says which. `draft=` and not `text=` (that key is `op=find`'s). Assert on the payload's `armed=`, which is the settled read-back of the row-key sentinel; a commit step reports `armed=false` by design, its own body having cleared it. The other six in-place editors are NOT driveable - see the todo entry for why the two Logistics ones and the four period / auto-loop / warp ones need a different mechanism |
| `raise` | `op=raise popup=<one of seven>` | calls ONE dialog's own production spawn site and STOPS, so the modal STANDS to be reported and photographed. The closed set is `actionblocked`, `savefailed`, `rewind`, `fastforward`, `seal`, and - since wave 6 - the two Logistics confirms `deleteroute`, `deletedormantroute`, each resolving "the first one" out of the store the window itself draws. (`createroute` left on 2026-12-12 with the confirm itself, replaced by the Route Trim window's Create form. The two Settings wipe confirmations `wiperecordings` / `wipemilestones` left on 2026-09-26 with the Settings Data Management section.) Every row's spawn is reachable by a pure in-process call with data the host already carries. `deletedormantroute` will answer `dialog-target-unavailable` on any fixture with no dormant route, which is the normal shape - that bubble only grows on a rewound save. A raise while any Parsek popup stands is `REJECTED dialog-already-open` |
| `dismiss` | `op=dismiss popup=<same> [press=<OK\|Cancel>]` | takes it down. NO `press=` is the DEFAULT and means `PopupDialog.DismissPopup`, because most of these confirms mutate the save; the seam REFUSES every mutating confirm (`press-not-allowed`), so the only pressable labels across the whole table are the informational `OK` and the confirms' `Cancel` |
| `mock` | `op=mock window=<kerbals\|structure\|profile\|spacerace> mockState=<catalogue id\|none>` or `op=mock describe=true` | THE GUI STATE GALLERY primitive: hands ONE window a synthetic VIEW MODEL from a catalogue compiled into `Parsek.dll` while the real IMGUI draw code computes every rect and every string, so a census can photograph states no save reaches (43 states in P1: lost / retired / stand-in chains on Kerbals, the divergence banner and the Flow column on Career State, six unphotographed terminal statuses and the route pickup forms on Structure List). A PAIRED op - `mockState=none` is the clear (and a clear naming another window is refused rather than tearing down whatever was live), and every exit path clears unconditionally. SPELLED `mockState=` AND NOT `state=` because that key is ONE closed true/false vocabulary across three other ops, the same rule that made `op=find`'s filter `ctrl=` rather than `kind=`. ITS READ-BACK IS DRAW-PRODUCED AND THREE-PHASE, which is the whole point: phase 1 applies the window's chrome and captures it WITHOUT the mock, phase 2 installs the data and captures again, and every WITNESS string - derived from the payload through the real per-column formatters, the row carrying the state's declared branch first - must be present in the second capture over THAT WINDOW's own subtree and absent from the first. Reading back the field just written is the vacuous read-back `op=rect` had to be fixed for; a witness the unmocked window already draws witnesses nothing, which is what the baseline catches. NOTHING IT INJECTS CAN REACH A SAVE: every member is a UI-layer field no writer reads, enforced by `scripts/grep-audit-gui-mock-writeset.ps1`, and `SaveGame` refuses `save-refused-gui-mock` while a scope is live. A mocked capture announces itself forever through a `mock` block in its `.gui.json`. Ten typed refusals (`mock-arg-missing`, `mock-state-unknown`, `mock-window-unsupported`, `mock-state-window-mismatch`, `mock-refused-scene`, `mock-refused-session-live`, `mock-refused-mode` - the current complexity mode hides that window's launcher, so no player can have it on screen - `mock-not-applied`, `mock-restore-failed`, and `mock-scope-broken`, which means the model was there and WENT AWAY and sends an author to a missing suppression site). `SaveGame`, `LoadGame` and `RunTests` each refuse `save-refused-gui-mock` while a scope is live. NEVER FLOWN. The hlib gate that refused a committed spec driving it lifted when `tools/gui_mirror.py` learned the dump's `mock` block (a mocked capture files under the `mock` dataset, so it cannot pair against a real one in Compare); the first committed use is `GUI-4-census-missions-docked`'s two Mission Profile states, unflown. Design: `docs/dev/design-gui-state-gallery.md` |
| `warp` | `op=warp window=spawncontrol` | presses the Real Spawn Control table's FIRST row "Warp" button right after the next physics step, when a mouse press comes too (to the spawn on a `Ready` row, to just before the departure on a `Leaves` row) through the button's own click body `SpawnControlUI.ExecuteRowWarp`, so the `Real Spawn Control: warp to '<vessel>' recording #N` line and the time jump it triggers are the ones a player's click produces. `op=sort` picks which row is first. The answer comes one physics step later (the jump runs inside the press; the spawn at recording end belongs to the playback loop, so assert it with log contracts). Refuses, pressing nothing: `window-not-open` (the window is shut - it auto-closes with zero candidates), `warp-no-candidate-row`, `warp-button-disabled` (the row is `Too fast`, `Leaving` or `Passed` - a greyed button is not clicked; the refusal carries the button's own disabled-hover text), and `warp-unsupported-window` for any other window. First consumer: `RSC-1-real-spawn-control-warp`. Optional `slow=<40..250>`: 5 s of frames held for that many ms, then the press in a frame of several physics steps, after all of them (first consumer `RSC-10-three-warps-in-a-row`) |

`RouteCommand action=cargo route=<sel> item=<resource or part name> [stop=<n>] [deliver=true|false]
[spaces=1..99]` (2026-12-27) presses a cargo row of the route's details; RVR-35 is its lane. A route
stores each part type in one inventory slot unless a lane raises it, so a spec whose later runs are to
store the same part again sets `spaces=` first (RVR-2, RVR-16).

`RouteCommand` GREW THREE ACTIONS in the same wave, and they are not `UiAction` ops - the
verb is its own. `action=link route=<sel> [partner=<sel>]` calls `RouteStore.LinkRoutes`;
an ABSENT `partner=` means the first other route that has no partner, which is the only form a
committed spec can write. The game itself has no link button since 2027-01-01 (todo
ROUTE-LINK-REMOVED), so this is how a lane gets a linked pair. `action=unlink route=<sel>` calls `RouteStore.UnlinkRoute`. `action=set-cadence
route=<sel> cadence=<int N >= 1>` calls `RouteCadence.ApplyMultiplier`, which writes BOTH
`CadenceMultiplier` and a recomputed `DispatchInterval` and rebases the dispatch clock -
the cadence takes `cadence=` and NOT `interval=`, because that key already means "seconds
passed to the builder" on `action=create`. All three then dirty the Logistics window's
throttled legibility cache exactly as the production handlers do, so a capture taken
straight after an action shows the NEW Interval / Next / Destination cells rather than the
pre-action ones. Nine typed refusals: `unknown-partner`, `partner-ambiguous`,
`cadence-arg-missing`, `cadence-arg-invalid` (arg-class - a better selector in the spec) and
`link-self`, `link-already-linked`, `link-no-candidate`, `route-not-linked`,
`cadence-unchanged` (gate-class - an earlier step or a different fixture). All nine map to a
finer `driver-*` subkind; `route-action-refused` deliberately does not, being a POST-ACT
ERROR.

`action=rescan route=<sel>` (2026-10-25, lane RS-1) is the Logistics window's "Re-scan for
endpoint" button through its own click body (`LogisticsEndpointRescan.Run`, shared with the
button): a miss answers OK with `allResolved=false`, a full hit hands the route to
`RouteOrchestrator.TryRecoverEndpointLostAfterRescan` (`recovered=true`). A route whose row
draws no enabled button is refused `rescan-not-offered` (gate-class).

`StockScreen` IS A VERB, NOT A `UiAction` OP, and it is the census route onto the STOCK
KSP screens Parsek annotates (R&D, the Astronaut Complex from the KSC and from the VAB,
Mission Control, Administration, a KSC facility's right-click menu, the launch-site crew
picker, the VAB with a craft loaded and its crew panel). `UiAction` cannot reach them: it
drives Parsek's IMGUI windows and is refused `ui-host-unavailable` in the editor. The shape
is `StockScreen screen=<rnd|astronaut|missioncontrol|administration|facilitymenu|launchsite|editor|crewdialog>
act=<open|close|select|hover> [item=] [part=] [pane=]`; the per-screen table is
`docs/dev/design-autotest-command-seam.md` -> `#### StockScreen`. Every screen opens through
its own building entry point, a row is selected through its own radio button, and a hover
MOVES THE OPERATOR'S CURSOR onto the control (stock uGUI tooltips follow the OS cursor, unlike
IMGUI hover - see the hover paragraph above) and spawns its stock tooltip if the pointer did
not; every non-hover call despawns the tooltip and parks the cursor again. It presses no stock
action. Because the annotations are uGUI, a `DumpGuiTree` beside these PNGs would be empty of
the subject; instead every `CaptureScreenshot` logs `[StockUiOverlay] record label=<label> ...`
lines with the decision records of each open stock screen, the shape `tools/gui_mirror.py`
reads beside the overlay's own `decorate` pass lines. `GUI-28-census-stock-screens` is the
lane.

SIX AUTHORING RULES that cost a flight if missed:

- **Coordinates are CLIENT pixels, y DOWN.** The same frame the dumps' `rect` uses, so an
  `op=find` answer drops straight into `op=pointer` with no arithmetic. Do NOT hand-write
  coordinates read off a PNG viewer that reports y-up.
- **A POINTER LANE MUST SAY SO IN ITS HEADER.** The op moves the operator's own cursor,
  machine-wide; there is no way to hover without doing that. It logs an Info line on every
  move for exactly this reason, so a run whose captures look wrong can be read back against
  "someone was using the mouse". Park the pointer (`op=pointer park=true`) before any
  capture that must NOT show a hover. A lane adding `focus=true` says THAT too: it steals
  the operator's foreground mid-run, which the same Info line records.
- **`op=rect` now CLAMPS to the window's own minimum** and reports `clamped= minW= minH=`.
  Command the floor outright rather than a number below it: `missions` is 1355 and
  `logistics` 1410, both wider than the 1280 px `stock-minimal` profile, which is why the
  census lanes fly at 1920x1080 (the census frame, above); a capture flown before
  2026-09-24 is CLIPPED at 1280. `op=describe` carries every window's floor as
  `w<i>min=`, so read a describe before choosing a size. Since 2026-09-26 the op then
  applies the SCREEN fit a resizable window that cannot fit the screen takes before it
  draws (capped to the screen width, moved on-screen), so on a 1280 px frame `missions` / `logistics`
  commanded at their floors read back at 1280 with `clamped=true`, and their content
  scrolls sideways (`GUI-29-census-wide-windows-1280`, `op=state key=scrollX`).
- **Ids are save-specific; `key=all` and `recording=first` are not.** A committed spec
  cannot carry a mission id or a route id from a local fixture, so prefer the bulk forms,
  or discover an id with `ListHandles` / `op=find` and chain it. A COMMITTED fixture is the
  exception and wave 2 uses it: a route id read off the fixture's own `persistent.sfs` is
  stable and ASCII, where its display name may not be (`interbody-route-recorded`'s two
  route names both carry a U+2192 arrow).
- **A PINNED `describe` ECHO CARRIES THE WHOLE WINDOW TABLE.** `op=describe` reports
  `windows=<n>` for the seam's TABLE, not for the scene's drawn set, so adding or removing a
  window row moves that number on EVERY census lane at once, and every spec that pins the echo
  has it re-pinned in the same commit (the table has 12 rows today). A row changed without that
  sweep reds every lane that pins the echo. The last row is the global Ctrl+Shift+T runner
  (last in the table, because the main window has no button for it).
- **Order the speculative steps LAST.** The always-collect leg harvests on a driver-INVALID
  run exactly as it does on a PASS, so every capture taken before a failing step is on disk.
  Both first-wave lanes proved it: each read INVALID on ONE step and both kept every picture.
  A lane whose header names a question should put that question after its pictures.

THE DIALOG SEQUENCE NOW HAS A FIRST STEP, which is what `op=raise` / `op=dismiss` added.
The census shape is `UiAction op=raise popup=<name>` (put the modal up and leave it) ->
`UiAction op=dialog` (assert what is up: name, title, ordered buttons) ->
`CaptureScreenshot label=<...>` (the picture) -> `DumpGuiTree label=<...>` (the same label,
so the two read as a pair) -> `UiAction op=dismiss popup=<name>` (take it down, unpressed
unless the button is one of the two harmless labels). Nothing in between dismisses a popup,
which is what makes the middle three steps safe.

THE DUMP IS NOT THE EVIDENCE HERE, THE PNG IS, and that is structural rather than a
shortcoming of any lane: every Parsek modal is a stock `PopupDialog`, which is uGUI, and
`GuiTreeRecorder` patches `GUI.DoWindow` - the IMGUI funnel - so a dialog CANNOT appear in a
`.gui.json` at all. The dump beside each capture describes the IMGUI windows BEHIND the
modal, which is worth having (it pins what the frame contained) and says nothing about the
dialog. The machine-readable half of the dialog is the `op=dialog` step and the raise's own
response.

WHAT USED TO BLOCK IT, kept because the three refusals are wedge guards that should not
change and a future author will otherwise try them again. MEASURED while authoring wave 2,
against the source rather than by trying it:

- `ExitToSpaceCenter` REFUSES `REJECTED dialog-required variant=<RegularMerge|ReFlyAttempt|
  SwitchSegmentSession>` rather than driving an exit into a modal. That refusal is the wedge
  guard working as designed: a driven exit into an outstanding merge decision does not fail,
  it WEDGES behind a `ControlTypes.All` lock until the step budget expires.
- `AnswerMergeDialog` RAISES AND ANSWERS IN ONE CALL - `DriveReFlyConclusion` performs the
  scene exit and `TryInvokeMergeButton` presses the button inside the same completion pass -
  so there is no frame between the two in which a capture could stand. It is additionally
  `markerLive`-gated to the re-fly popup, so a plain whole-tree merge dialog is structurally
  unmatchable.
- `SimulateStockSwitchClick` turns all THREE pre-switch dialog cases into typed REJECTEDs,
  for the same wedge reason.

None of those three is the door `op=raise` uses: it calls a dialog's OWN spawn site, which
is a pure in-process method whose whole body is the `SpawnPopupDialog` call plus its button
lambdas. That reaches seven of the 21, and `GUI-10` will photograph six of them. The other
fourteen stay FILED with their reason in `docs/dev/todo-and-known-bugs.md` rather than being
raised over synthetic state - the tree merge dialog would need a synthetic `RecordingTree`
whose commit writes invented history, the pre-switch dialog needs a live `Vessel` and
re-spawns itself on any non-button teardown, the ghost icon menu lives inside a Harmony
Prefix, the Tracking Station popup's scene runs no `ParsekUI`, and the rest need a live
RewindPoint, session marker, `Route` or group closure.

`op=dialog`'s NEGATIVE assertion is still worth pinning on every other census lane -
`uiaction dialog open=false count=0`, which all six wave-2 lanes carry - because a modal
nobody expected would sit over every capture after it. The tree merge dialog holds
`ControlTypes.All` while it stands, so answer it before any verb that needs input; the
`seal` row is the one raisable dialog with the same property, and `op=dismiss` releases that
lock explicitly when it dismisses without pressing.

Read the seam's own lines before reading the layout: every dump step pins
`patched=17/17`, so a lane that goes red there is telling you a UnityEngine IMGUI funnel
signature drifted out from under its Harmony patch - a fact about the recorder, not about
the window in the picture. On the first flight (2026-09-10) all 56 arms across the four
runs read 17/17 with zero repairs, and the two green reading runs of 2026-09-11 added 27
more (23 on GUI-1, 4 on GUI-2) at the same 17/17, so that reading is now a REGRESSION
check rather than an open question.

## The produced-save snapshot (harvest from here, not from the instance)

Every attempt also copies its PRODUCED SAVE into

```
results/<runId>_save/
```

before the machine lock is released (a lane on an operator-local fixture keeps only the
files it changed: "Flights on a local fixture are kept slim"). It is the whole save directory verbatim -
`persistent.sfs` plus the `Parsek/` sidecar tree (Recordings, Saves, GameState,
RewindPoints) - and the naming mirrors `*_shots` (the runId already carries the
scenario id, so it is not spelled twice).

**Why it exists.** The produced save lives at `<instance>/saves/<saveTemplate
leaf>`, and the leaf is shared by every scenario staging from the same template.
`stage_fixture` `rmtree`s it as its first destructive act, and the machine lock
is released when a run ENDS - exactly when the produced save's useful life
begins. So the next sibling run destroys the finished run's output within
seconds (measured: 9 s), silently, and the harvest that follows describes a
pad-bound vessel for a flight that reached orbit. That cost one wrong diagnosis
and a ~51-minute flight before the snapshot existed
(`HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN` in the todo doc).

**HARVEST FROM THE SNAPSHOT.** Every `--save-dir` consumer
(`tools/harvest_bdock_station.py` and the `tools/build_*_recorded.py` wrappers
around it) takes an arbitrary directory, so point it at the snapshot:

```
python tools/harvest_bdock_station.py --save-dir results/<runId>_save \
    --target-name <fixture> --expect-situation ORBITING
```

The older advice - chain `cp -r <instance>/saves/<leaf> <snapshot>` into the same
command as the run - is retired: run.py now does that itself, inside the lock,
which is earlier than any chained command can be. The instance save still works
and is what to use when a run's `snapshot.reason` says the copy was skipped; it
is just the racy source.

**Every verdict is snapshotted** (`hlib.decide_save_snapshot`), including
PARSEK-FAIL - a failing save is the only copy of the state that produced the
failure. The refusals are named, never silent: `no-produced-save` (an early
refusal that never staged), `spec-opt-out` (a spec declaring `[harvest]
snapshotProducedSave = false`; no committed spec does), `size-cap` (a runaway
save over 2 GiB), `free-disk-floor` (the copy would leave the volume under 5
GiB). A copy that fails is a Warn with `ran=false` and NEVER moves the verdict.
Each run records `snapshot: {ran, path, bytes, files, reason}` in its result
JSON next to `collectLogs`, and logs one `[Harness][Info][Snapshot]` line either
way.

One more `reason` is not a refusal: `not-attempted` means the phase never ran.
It is what the `INVALID(instance-locked)` and invalid-spec rows carry (neither
reached staging, so neither has an instance to copy from), and what a result
JSON holds if the process died between the durable verdict write and the copy.
Read it as "no snapshot exists", never as "the copy was refused".

**Retention is per scenario:** `hlib.select_save_snapshot_dirs_to_prune` keeps
the newest 3 `*_save` dirs PER SCENARIO (a global window would let a busy
scenario evict another scenario's only copy), always protecting the current
run's. A snapshot whose scenario cannot be read from its result JSON buckets
alone and is never pruned by a neighbour's budget. Snapshots are gitignored; a
fixture harvested from one is what gets committed.

The same pass sweeps orphaned `results/<runId>_save.harness-tmp` dirs
(`hlib.select_stale_save_snapshot_tmp_dirs_to_sweep`). The copy lands in that
tmp name and is renamed, so a killed run leaves no partial `_save` dir to
mis-harvest - but the tmp dir it does leave is invisible to the retention window
above (it does not end in `_save`) and only a rerun of the same runId would ever
overwrite it, so without this sweep it leaks a whole save's worth of bytes
forever. It is NAME-gated (`<runId>` + `_save` + `.harness-tmp` exactly) and
spares the current run's own tmp name, since the pass can run while that copy is
still being written. Between the two, the retention pass touches nothing under
`results/` but `*_save/` and `*_save.harness-tmp/`.

### Named-save snapshots (`results/<runId>_save-<suffix>/`)

A lane that creates a second save (a `NewGame as=<runSave>-<suffix>` step, a race
lane's second career) names it in advance under `[fixture]`:

```toml
snapshotSaves = ["${runSave}-b"]     # or the literal "<runSaveName>-b"
```

(a save the multiplayer setup pages make is `<game name> - <player name>`; a lane that names its game
`${runSave}` declares it as `"${runSave} - <player name>"`)

and run.py treats each one like the run save (multiplayer T-04): staging removes
a prior `saves/<runSave>-<suffix>/` first (fail closed, `INVALID(staging)` when it
cannot), so a folder present after the flight is this run's; the pipelined
post-quit copy holds it (`run.POST_QUIT_COPIED_DIRS`, `<snapshotSave>`); the
post-quit step copies it right after the run save, with the same size and
free-disk refusals (the `[harvest]` opt-out names the run save only), the same
tmp-and-rename, a Warn and `ran=false` on a failed copy, into

```
results/<runId>_save-<suffix>/
```

The result JSON carries `snapshotSaves: [{save, ran, path, bytes, files,
reason}, ...]`, one record per declared save (no key for a spec without the
list), and the verifier detail a `snapshotSaves: {status, missing}` row.
Harvest from it the same way: `--save-dir results/<runId>_save-<suffix>`.
Retention keeps the newest 3 PER SCENARIO AND SUFFIX
(`hlib.select_snapshot_save_dirs_to_prune`) and sweeps orphaned
`<runId>_save-<suffix>.harness-tmp` dirs (`hlib.select_stale_snapshot_save_tmp_dirs`),
from the run and from `run.py --sweep-results` (the parallel runner's end-of-run
sweep); a slot child skips it like the other passes. The run save's pass never touches these
names (they do not end in `_save`), and the reverse holds too.

The validator (`hlib.validate_snapshot_saves`) accepts only `${runSave}-<suffix>`
or `<runSaveName>-<suffix>` with a `[A-Za-z0-9_]` suffix (the `NewGame as=` rule),
so a name can never leave `saves/`; it refuses the run save itself, a duplicate in
either form, and a suffix whose dir name would END in a name another results pass
keys on (`hlib.RESULTS_NAME_SUFFIXES`: `_save`, `_race`, `_shots`, ...). It warns
when no step arg names the save. A declared save ABSENT after the run reds
`PARSEK-FAIL(snapshot-save-missing)`, but only on a valid driver stage and as the
very last red (after `unmet-step`): every step met its expect, so the step that
names the save answered OK without leaving it. A run that already failed keeps
its own verdict, and the missing save's record reads `no-produced-save`.

### The race shared-folder snapshot (`results/<runId>_race/`)

A spec with a `[fixture.race]` block (see "The race shared folder" under the
fixture section) also leaves the shared folder the lane's KSP wrote, copied to

```
results/<runId>_race/                 the folder verbatim (gitignored)
results/<runId>_race.listing.txt      one line per file: sha256, bytes, path
```

The copy is taken in the MAIN thread as soon as the seam returns (KSP has quit),
before the post-quit verify worker starts and before the next lane stages,
because staging the next race lane wipes `<instance>/rs/` and a pipelined lane's
verifiers run after that. A later evaluator (T-38 and on) reads
`results/<runId>_race/`, never the instance. The listing's first line is
`# parsek race shared-folder listing v1`, the second `# run=<runId> files=N
bytes=M`, then `<sha256> <bytes> <path>` sorted by forward-slash path
(`hlib.format_race_listing`). The result JSON carries `raceSnapshot: {ran, path,
listing, files, bytes, reason}` with reason `copied`, `no-shared-folder` (the
folder was gone at KSP exit), `copy-failed <Exception>` or `not-attempted`; a
spec without the block has no `raceSnapshot` key at all. Like the save snapshot
the copy lands in `<runId>_race.harness-tmp` and is renamed, a failure is one
`[Warn][Snapshot]` line and never moves the verdict, and retention keeps the
newest 3 `*_race` dirs per scenario and sweeps orphaned `_race.harness-tmp` dirs
(skipped under a parallel-runner slot, like the other results sweeps). The
listing goes to the results archive; the payload does not.

### The raceParse row (the gated leak scan)

Every spec with a `[fixture.race]` block gets the `raceParse` verifier row
(multiplayer T-38); no other spec gets a row, a flag or a log line. It reads
only the run's snapshots: the shared folder from `results/<runId>_race/` and the
run save plus each `snapshotSaves` save from the post-quit copy (the live
instance on the serial path), so a next lane that has already wiped the shared
folder and re-staged the saves changes nothing. For each save it takes the
save's own player from the race mark in its `persistent.sfs` (one `SCENARIO`
node named `ParsekRaceScenario` with one `playerId`; no mark, or one that names
neither a race nor a player, means the save is in no race and every player of the folder is a rival), collects the ids of
every OTHER player of the folder (`raceparse.collect_rival_ids`) and runs the
leak scan over the save, skipping `Parsek/Race/` and the harness-written
`analysis/` folder. So two saves of one lane each see the other's player as a
rival. The row lands under `verifiers.raceParse` with `status` (PASS / FAIL /
VACUOUS / ERROR / SKIPPED), `gating`, `leaked`, `unevaluable`, the folder's file
count and problems, unrecognised folder names, and one entry per save (own
player, ids scanned, files scanned and skipped, the first 20 findings with file
and line, errors, and `witness`). `witness` is the facet of R3E-19
(`raceparse.read_witness`): per rival what this save's `witness.cfg` holds, namely how
many standings it has seen, the highest of them beside the newest one in the shared
folder, the refused ones with their marks (`files-changed:...`), and what in the file
is not sound. It is report-only: it moves no status, and a lane that changed a file
(T-37) reads its marks there. SKIPPED on a killed attempt (torn save) and on a driver-INVALID
one.

The row also reads the shared folder itself for what must never cross (design 4.3,
6.1, 6.3, 7.12): `racefolder.scan_folder`, with the outcome under `folder` and
`folderLeaked`. It works from what is ALLOWED: every file must be one of the
exchange and every node and key one its writer shares, trajectories and ghost
snapshots included (both are unpacked), so a new shared key reds until
`racefolder.py` lists it. Allowed values are then held against the lane's saves.
A finding names the file, the key and its class, never the value, because result
JSONs and logs are passed on. The classes:

| Class | What it is |
|---|---|
| `file` | not a file of the exchange (`local.cfg`, a vessel snapshot, a save file), nor a sync program's |
| `key` | a key, node or comment that no writer of that file shares |
| `money` | funds, science or reputation, as a key or as a value other than zero in a trajectory's points |
| `counter` | a trajectory with the save's own write counter or in another layout: the save's file, not the shared copy |
| `text` | the note of a flight event that no replay reads (a crew transfer names a kerbal) |
| `path` | a path of a PC: a drive, a network share, a home folder |
| `name` | a kerbal of the lane's saves anywhere but on a flag, or the PC's account or computer name in any case and with any separator (four letters or more, no everyday word); the name a player chose is public |
| `save-name` | the name of a save of the lane |
| `recording` | a flight that the player's own save says is not committed |
| `rival` | another player's id, flight or mission in a player's folder |

A shared file that does not read whole is an error, never a pass. So is a folder
with no standing of a player whose save says it put one there (the `copiedOut`
notes of `Parsek/Race/own/index.cfg`).

Not everything in the folder is this build's own work:

- **A sync program's files** (`desktop.ini`, `.stfolder`, `.stversions`, `.dropbox`,
  `.dropbox.cache`, OneDrive's and Google Drive's temporary files) and its conflict
  copies do not red by name. They are searched, a copy by the rules of the file it is
  a copy of.
- **A leftover** (`.tmp`, `.parsek-part`, `.bak.*`) is judged as the file it would have
  become, so a whole private trajectory reds under any such name, and `local.cfg.tmp`
  reds `file`.
- **A torn standing** is a fault of the structure facets, not of this scan.
- **The harness's own `raceFolder op=edit`** appends one comment
  (`hlib.RACE_FOLDER_EDIT_BYTES`); exactly those bytes are taken off first.
- **A rival with no save in the lane** may fly another Parsek. His files are searched
  for money, paths, names, ids and the save's own counter, but a key, node or file the
  lists lack is only noted, and a file of a newer format is noted as unread. The same
  file from a player who has a save in the lane reds or is an error.

`unread` and `unjudged` in the row hold those notes; they move no verdict. What the
scan cannot tell: whether a flight in an OLDER standing was taken back since; which
flights of a mission were committed, once a quickload put the mission back to
`isActive` (its `MISSION` row says that it was committed once, so its flights are
`unjudged`); a rescued kerbal's first name in a ship's name; and a kerbal's name
inside a name the player typed (it goes out as typed).

Two sessions of one save (multiplayer T-27, lane RACE-4): `[expectations.race]
sameSession = { without = "<name>", with = "<name>", gating = <bool> }` names two
saves the lane wrote with `SaveGame` into ONE of its race saves, after the same
session without rivals and with them. They are compared value by value under
`raceparse.EQUIVALENCE_MASK`; the result is `verifiers.raceParse.sameSession` with a
status of its own. With its own `gating = true` a difference reds
`PARSEK-FAIL(race-isolation)` and a pair it cannot read is `INVALID(race-parse)`. This
half does owe reading runs: a value that differs between any two sessions gets a mask
entry with its reason, everything else is a finding. Mask kinds: `tolerance` (a number, or
a comma list number by number), `ignore` (present on both sides) and `skip-node` (a whole
node, whatever it holds).

Arming the leak scan: `[expectations.race] gating = true` (`[expectations.race]`
needs `[fixture.race]`, and a race lane that leaves it unarmed validates with a
warning). Unarmed, the row reports and never moves the verdict. Armed, a rival
id in any save reds `PARSEK-FAIL(race-isolation)` and anything private in the
shared folder `PARSEK-FAIL(race-folder-leak)`, checked first and second among the
verifier reds (ahead of the analyzer: a leaked rival file is the cause the
analyzer, expectation and ledger rows would each see a symptom of), and a scan
that proves nothing (a snapshot or save it cannot read whole, a save whose own
player it cannot tell, a save with no rival id to look for, a folder with no race
in it) is the terminal
`INVALID(race-parse)`, checked last, so it only ever replaces a PASS (a missing
`snapshotSaves` save keeps its own `snapshot-save-missing` red). Unlike the
other armed rows no reading run is owed: a rival id in the own save is never
legitimate, so a race lane arms the scan from its first flight. The armed set
is pinned by `RACEPARSE_ARMED_SPECS` in `lib/test_hlib.py`
(`test_no_committed_spec_arms_the_leak_scan_unlisted`): a spec names itself
there in the commit that arms it. `tools/mutation_check.py --race-only` (the
`race-leak` mutator) proves an armed lane's scan still bites over its archived
runs.

#### The structure facets (`[expectations.race.structure]`)

The third thing the row reads (multiplayer T-21, `racestructure.py`): whether what
each player shared holds together. Every facet is measured for every player on every
run, from the folder snapshot and the `Parsek/Race/own/` of the lane's saves, and
lands under `verifiers.raceParse.structure` (`status`, `gating`, `declared`, one
entry per player, `mismatches`, `errors`). A lane declares windows for the players
it knows by their site slot (slots are given out in joining order; player ids are
new in every run):

```toml
[expectations.race.structure]
gating = true                 # its own key: the leak scan is armed apart
players = 2                   # player folders
[[expectations.race.structure.player]]
slot = 0                      # the creator
latestSeq = { min = 2 }       # a bare number is an exact pin
brokenLinks = 0
```

| Facet | What it counts | Read from |
|---|---|---|
| `standings` | standings the game can use | - |
| `latestSeq` | the highest share number | - |
| `latestComplete` | the highest usable standing with every file it names | - |
| `links` | standings that name the one before them with the bytes it has | - |
| `cutFlights` | flights that end earlier in the newest standing than in one before it: a merged Re-Fly keeps only the part before the separation | - |
| `behind` | standing files newer than `latestComplete` | standing files |
| `brokenLinks` | standings that do not follow the one before: other bytes, none named, or one passed over | standings that name one that is there |
| `gaps` | numbers missing between 1 and the highest | standing files |
| `unusable` | standings the game refuses (half there, another player's, a newer format) | standing files |
| `missingFiles` | files a usable standing names that are not there | files named |
| `changedFiles` | such files with other bytes than their name, the standing or the mission file says | named files that are there |
| `supersededShared` | recordings that a Re-Fly of the save replaced and the newest standing still has | recordings the save's Re-Flys replaced |
| `mirrorDiffs` | the join record and the standings differ between the save's own copy and the folder, a payload file differs, or one that a standing names is only in the save | files of the own copy |

The first five count what is there: 0 reds unless the window says 0. The others
count faults: one that was read from nothing reds as `nothing to read`, so a clean
0 always had something behind it (a player's single first standing has no link:
declare `links = 0` there, not `brokenLinks`). A slot that nobody or two players
have reds. Conflict copies and cut-off writes are not read; a standing whose
predecessor is gone is counted as `unlinked` and shows in `gaps`.

`milestoneDates` is a table beside the facets: per achievement, a window on how many dates of it the
newest standing has (`milestoneDates = { "Kerbin/SurfaceEVA" = 2 }`).

Unarmed, the windows only report. Armed, one that does not hold reds
`PARSEK-FAIL(race-structure)`, checked right after `save-structure`; a folder that
could not be read whole, or a save that could not while `mirrorDiffs` is declared, is
`INVALID(race-parse)`. A lane arms its windows after two report-only reading runs and
names itself in `RACE_STRUCTURE_ARMED_SPECS` in `lib/test_hlib.py` in that commit;
RACE-6 is the first. The witness log gets its facet with R3E-19.

### The raceBoardOracle row (`[expectations.race.board]`)

Who should hold each first, worked out without Parsek, against what the game's board
says (multiplayer T-51, `lib/raceboard.py`). Only a spec with the block gets the row:

```toml
[expectations.race.board]
gating = false                          # report-only until two reading runs
readings = ["rcb1-synced", "rcb1-shared"]   # MissionMark labels, each after a ListHandles kind=board
final = false                           # true: a lane after the end date, see below
empty = false                           # true: flights that reach no row of the ladder
```

The expected holder of a row is the player whom stock awarded it first. That comes from
the award lines of the log (`Milestone enriched:`), the date from the event line before
each (of a fly-by the crossing; of one with nobody flying the ship the date the game shares it
with), the player from the save that was loaded, and the row's points from `LADDER`, a
copy of `standard-1` that `test_raceboard.SourceSyncTests` holds to the game's. The awards
of the lanes flown before come with the shared folder: each row lists its own and the
handed ones (`awards`), and `tools/campaign_runner.py` writes them into the next stage's
`race-handover.json`. At every reading the row compares the holder and points of each
first, that nothing else is on the board, and each player's points and count.

`FAIL` is a board that differs (armed: `PARSEK-FAIL(race-board)`, right after
`race-structure`); `ERROR` a log or hand-over that does not say enough and `VACUOUS` one
where nobody had reached anything (armed: `INVALID(race-parse)`). Two dates less than two
seconds apart let either player hold the row. A lane that takes a flight back, uses a
debug tool that costs the date its points, plays without retakes, flies past the end date, or
starts from a committed folder in which somebody has flown must not declare the block:
the oracle does not know those rules (it notices only a clock that ran back and a second
award). With `final = true`, for a lane that only looks after the end date, each reading is
also held against the last `Final score:` line of the log: the holders and their dates, the
winners (the highest sum by `LADDER`) and a counted share of every player who reached
anything. When the last lane of every player passes, all of them had the same final score.
With `empty = true`, for a game whose flights reach no row (`science-two`), an empty board at every reading is
the `PASS`, and a row that stock awarded to anybody the `FAIL`.
The campaign lanes have the block; a lane that arms it names itself in
`RACE_BOARD_ARMED_SPECS` in `lib/test_hlib.py`. `tools/mutation_check.py --race-only` gives
each first on each board to the other player, to nobody and leaves it out, and wants red.

### The raceStats row (`[expectations.race.stats]`)

The numbers of the Statistics and Records tabs, worked out again from the flights
(multiplayer R9-06, `lib/racestats.py`). Only a spec with the block gets the row:

```toml
[expectations.race.stats]
gating = true
players = 2                             # how many players must have shared numbers
counted = ["launches", "peak"]          # entries that the flights must give somebody a number of
sane = { "hardest-landing" = [0.5, 30.0] }   # rows the folder's flights do not tell: there, and in this range
```

It reads the run's copy of the shared folder and the lane's own log. For EVERY player in the
folder it works out the entries in `racestats.COUNTED` from the samples and the ends of the
flights, by rules of its own written from the plan (section 4), and holds each against the `STATS`
row that the player's game shared: a number may differ by one and a half steps of what the tab
shows, a count by nothing, and a row that is missing or that no flight gives is wrong too. Then it works out who
holds each record from both players' rows and compares that with the last `Records compared:` line of
the log. So two halves of a pair that both pass named the same holders.

`FAIL` is a difference (armed: `PARSEK-FAIL(race-stats)`, right after `race-board`). `ERROR` is a flight
that does not read, a log with no such line, or an entry in `counted` that no flight gives (armed:
`INVALID(race-parse)`). What it does not judge stands in the row as `unjudged`: where a ship came
down on a world with no air, and the time to a dock of a ship that came up as part of another one. It knows
the worlds Kerbin, Mun and Minmus and the Sun, and flights that were flown without debug tools.

`lib/testdata/racestats/` is the folder and the two logs of RACE-66 without KSP. `Race66LaneLogTests` (xUnit)
plays both halves with the game's own code and fails when the folder is not what it writes; after a
change of the counting write it again with `PARSEK_WRITE_RACE_STATS=1` and that class. The lanes that
have the block are in `RACE_STATS_ARMED_SPECS` in `lib/test_hlib.py`.

## The machine lock (one PC owner at a time)

The machine has ONE owner at a time: a serial `run.py`, a
`provision/provision.py`, or the parallel runner (`tools/parallel_runner.py`),
OR it is shared by up to two (three when the owner is away) COPY LEASES, one
per agent thread (see "Copy leases" below). Every machine owner refuses while a
lease is live. The owners are arbitrated by ONE lockfile:

```
<umbrella-root>/automation/.ksp-machine.lock
```

Under the owner, each install copy (a SLOT, see "Install slots" below) has its
own slot lock, `automation/.ksp-slot-<slot>.lock`, so the parallel runner's
children can fly several copies at once without taking the machine lock
themselves.

**Why the MACHINE and not only the instance directory.** Some of what an
automation run uses is machine-global: the single GPU (and its VRAM), the
owner's desktop and foreground, the Unity screen prefs every KSP on the PC
shares (`HKCU\Software\Squad\Kerbal Space Program`), and the results / index
files the post-run bookkeeping rewrites. Before slots existed the kRPC ports
were too: every instance listened on 50000/50001, and a per-instance lock let
two profiles both launch and both bind 50000, where the loser's bind fails soft
and its mission then drives the WINNER's game, a live path to a false PASS. The
ports are now per slot and stamped before every launch, and a launch whose port
already accepts a connection is refused `INVALID(port-busy)`; the machine lock
still decides WHO may fly at all, and the slot locks decide where.

**What takes it.** A whole serial `run.py` invocation (acquired before the spec
loop, released in a `finally`, timestamp heartbeated at each scenario boundary),
a whole `provision.py` run including `--repair` and `--copy K --remove`, and a
whole parallel runner run (payload `kind = "parallel-runner"` plus a random
`token`, heartbeated from a thread). A nightly therefore holds the machine for
its full duration, which is the point. A serial `run.py` also takes the slot
lock of each instance it flies, before that instance's first lane, and keeps it
to the end of the invocation.

**What takes only a slot lock.** A `run.py --slot <s>` child of the parallel
runner. It never takes the machine lock; instead it requires that the machine
lock carries its runner's token (`PARSEK_HARNESS_RUNNER_TOKEN`) and that the
runner pid (`PARSEK_HARNESS_RUNNER_PID`) is alive, at selection start and at
every attempt boundary (`slotrun.decide_runner_token`). A child whose runner is
gone stops `INVALID(runner-token)` instead of flying on beside a new owner.

**What takes neither,** deliberately: `--dry-run` and `--admit-only` (launch
nothing), the unit suites, venv bootstrap, `collect-logs.py`, and `dotnet
build`'s deploy to the DEV instance. Locking routine dev builds behind an 8h
harness hold would be worse than the disease; the dev install stays under the
hash-verify discipline in `.claude/CLAUDE.md`.

**On contention** every shell fails FAST (no queueing): a serial `run.py`
writes one `INVALID(instance-locked)` result per selected scenario and exits 1;
`provision.py` aborts `EC-10`, both when the machine lock is held and when any
LIVE slot lock exists (a runner that lost its machine lock may still have a KSP
flying in some copy); the parallel runner exits 3 having started nothing; a
slot child whose slot lock is held refuses `INVALID(slot-locked)`. Nobody ever
touches a holder's lockfile. The refusal names the holder's pid, worktree,
selection and start time.

**Stale locks** (machine and slot alike, one `machinelock` protocol) are
reclaimed automatically two ways: the holder pid is dead, or the lease
(`provlib.DEFAULT_LEASE_SECONDS`, 8h) has expired - the second is the backstop
for Windows pid reuse, which pid-liveness alone cannot escape. A live run
heartbeats its timestamps, so expiry never fires on a genuinely running
selection. If you are certain nothing is running and want the machine back now,
delete the lockfile (and any `.ksp-slot-*.lock` beside it).

**The zombie preflight** still runs per attempt and is the backstop for KSPs no
lockfile knows about (a manual launch, an orphan from a killed run). In a
serial run it stays COARSE: any live `KSP_x64.exe` refuses `INVALID(instance-busy)`,
so a dev-instance KSP being open also refuses a harness run - a deliberate
false-positive, since a serial run is meant to be the only KSP on the GPU. In a
slot child it is PATH-SCOPED: only a KSP whose exe lives in that child's own
instance dir counts (`slotrun.blocking_ksp_pid`; KSP pids are taken by name
from a process snapshot and their exe paths read with
`QueryFullProcessImageNameW`; a KSP whose path cannot be read stays listed and
counts as busy, never as somebody else's; a sibling's KSP that is starting or
exiting hides its path for a moment, so when no other KSP blocks the lane the probe
is repeated for up to `UNREADABLE_KSP_REPROBE_SECONDS`, 10 s, before it refuses),
because the sibling copies are expected to be running. Do not
narrow the serial probe without re-reading this section (the deferred residual
R8 "`_ksp_running_against` coarseness" in `docs/dev/design-autotest-stack-setup.md`
- NOT the unrelated R8 in `autotest-roadmap.md`): it is a second, independent
guard.

### Known constraint: the key is the umbrella root

The lockfile paths are derived from the umbrella root, so exclusion holds across
checkouts that SHARE an umbrella - the documented sibling-worktree layout. Two
invocations given different `--umbrella-root` values, or run from a checkout
whose parent differs (e.g. a nested `.claude/worktrees/<name>` isolation
worktree), resolve DIFFERENT lockfiles while still contending for the same
machine-global GPU, desktop and Unity prefs (the kRPC port check still refuses a
launch whose port is taken). This is deliberate: a truly machine-global path
would serialize the unit suites and `--umbrella-root` test runs against real
runs. `--instance-dir` bypasses umbrella resolution entirely, so pointing it at
the shared automation instance from an odd umbrella flies that instance under a
different lock. Prefer the default umbrella; treat those flags as
single-operator tools.

## Install slots (several KSP copies on one PC)

A SLOT is one provisioned KSP install copy a lane can fly in. Copy 1 of a
profile is the profile's own `automation/<profile>`; copy k >= 2 is
`automation/<profile>-<k>`, provisioned identically. The slot name is the
directory's basename (`stock-minimal`, `stock-minimal-2`, ...). The contract
(names, ports, lock / stamp / snapshot paths, process ownership) is
`lib/slots.py`; the run.py decisions on top of it are `lib/slotrun.py`. The
serial path uses slots too: a plain `run.py` flies copy 1 of each lane's
profile and holds that slot's lock.

**Measured on the owner's PC (2026-11-14).** One copy takes about one CPU
core, about 4.3 GB of RAM at its peak (9.4 GB commit) and about 1 GB of VRAM
in its 1280x720 window (the earlier ~5 GB VRAM figure was a fullscreen copy).
Free RAM is 14.8 GB with no KSP running and 6.07 GB at its lowest with two
copies flying. One, two and three copies all ran at full speed (no slowdown),
three with 1.7 GB of RAM free; RAM is the limit. So: 2 copies while the owner
uses the PC, 3 when the owner is away; 4 does not fit. A copy is about 0.7 GB on disk (Squad and SquadExpansion
are junctions to the dev install, and the 3.7 GB of Unity asset files in `KSP_x64_Data` are hard links
to it, design `docs/dev/design-autotest-stack-setup.md` CLONE "Shared asset files"). A copy with a
junction or hard link that leads out of the umbrella is refused, by provisioning and by `run.py`
(same doc, "No copy leads out of the umbrella").

**Disk floor.** `run.py` refuses a lane `INVALID(disk-floor)` before staging or booting KSP when the disk
that holds the instance has under 15 GB free (`hlib.DISK_FLOOR_DEFAULT_GB`; `PARSEK_HARNESS_DISK_FLOOR_GB`
overrides it, `0` turns it off). Not retryable and flake-exempt; every remaining lane of the selection
refuses the same way until space is freed.

**Provisioning a copy.**

```
cd harness && python provision/provision.py --profile stock-minimal --copy 2
cd harness && python provision/provision.py --profile stock-minimal --copy 3
cd harness && python provision/provision.py --profile stock-minimal --copy 3 --remove
cd harness && python provision/provision.py --check-leftovers   # mods a copy holds that its profile no longer names
```

`--copy K` (default 1) provisions `automation/<profile>-<K>` exactly like copy
1 (same stack, same DEPLOY of this worktree's `Parsek.dll`) and stamps the
slot's kRPC ports. An extra copy must leave 8 GiB free on the volume after its
copy (copy 1 keeps 512 MiB): extra copies are optional capacity and must not
eat the owner's working space. `--remove` deletes copy K >= 2 under the
machine lock: it refuses copy 1, a dir that aliases the dev install or is
itself a link, a live slot lock, or a KSP running from the dir, and it unlinks
every junction first, so the delete never follows one into the dev install.
Provisioning refuses `EC-10` while any slot lock is live. A profile's own copy goes
only with `--remove-finished-profile`, which the owner's cleanup command passes for a
profile whose lanes are done; a test session never uses it. Contract:
`docs/dev/design-autotest-stack-setup.md`, "Provisioning slot copies".

**kRPC ports.** Each profile owns a block of 20 ports: stock-minimal 50000,
stock-tree 50020, modded-compat 50040, modded-restock 50060, c1-career 50080, steam-mirror
50100, modded-realchute 50120, modded-parts 50140, modded-planets 50160, modded-sites 50180,
modded-planes 50200, modded-rockets 50220, modded-bluedog 50240, modded-discovery 50300,
modded-procedural 50320, modded-nertea 50340, modded-b9aero 50360, modded-stations 50380, modded-usi 50400, stock-nofixes 50420, modded-minor-planets 50440, modded-sterling 50460, modded-raidernick 50480, modded-terrain 50500, modded-strategia 50520, modded-starship 50540, modded-range 50560, modded-ferram 50580, modded-lights 50600, modded-background 50620, modded-wildblue 50800, modded-realplume 50640, modded-funding 50660, modded-rescale 50680, modded-cryo 50700, modded-avalanche 50720, modded-krash 50760, modded-kiu 50780, modded-seamless 50840, modded-buffalo 50820, modded-paint 50740, modded-pbr 50900, modded-scrapyard 50880, modded-jnsq 50860, modded-wheels 50940, modded-sunkworks 50920; copy k uses
`base + 2*(k-1)` for RPC and the next port for the stream. Before EVERY launch
(serial or slot) run.py
writes the instance's `GameData/kRPC/PluginData/settings.cfg` with its slot's
ports and passes the same ports to the mission, then refuses
`INVALID(port-busy)` when either port already accepts a connection on
127.0.0.1 (a mission would otherwise drive whatever listens there). Copy 1 of
stock-minimal keeps 50000/50001; copy 1 of stock-tree and modded-compat moves
to 50020 / 50040 on its next provision or run. Provisioning VERIFY expects the
slot's stamp (`krpcSettingsSha256` re-hash `reason=not-slot-stamp` is drift),
and `--repair` re-stamps.

**`run.py` slot mode** (what the parallel runner runs per lane; a human rarely
types it):

```
python run.py --slot stock-minimal-2 --ids <lane> --tests-prebuilt --no-coverage \
    --keep-stop-request --report-json <path> --window desktop --desktop-id <guid>
```

- `--slot S` flies only lanes of S's profile, in `automation/S` (a lane of
  another profile is refused `INVALID(slot-profile-mismatch)`; `--slot` and
  `--instance-dir` are exclusive). It needs the runner env described in "The
  machine lock" (`INVALID(runner-token)` otherwise), takes only its slot lock
  (`INVALID(slot-locked)` when held), forces serial verify (no
  `.verify-private` copies), and skips what a sibling would race: the results
  prune sweeps, the run-index append, the coverage / flake / duration refresh
  and the stale stop-request clear (a stop request is honoured read-only). The
  runner does those once at its end, through the maintenance flags
  `run.py --sweep-results` and `run.py --refresh-coverage`, which run under the
  machine lock or a live runner's token.
- `--tests-prebuilt` (slot mode only) skips the selection-start Parsek.Tests
  build; the caller built it.
- `--report-json PATH` writes a `parsek-run-report/1` JSON at the end,
  refusals included: `{schema, slot, exitCode, lanes: [{id, verdict, subkind,
  failureClass, attempts, runIds, wallSeconds, resultPaths}]}`. A lane's
  verdict and subkind are its last attempt's; `failureClass` is empty on PASS /
  EXPECTED-FAIL, else the subkind or verdict; a selected lane with no result
  reads `NOT-RUN` (`slotrun.build_run_report`). Serial runs accept it too.
- `--window desktop|minimize|normal` (default `normal`) and `--desktop-id GUID`:
  see "Window placement" below.
- The harness log is `<stamp>_<slot>_harness.log`, so two children that start
  in the same second never share one.
- Launch spacing: a slot child starts KSP at least 15 s after the previous KSP
  start on the machine (`automation/.ksp-launch-stamp`, guarded by an O_EXCL
  mini-lock; retries pass through it too), so the boot focus grabs and the
  boot contention do not pile up. It also waits until every game started
  shortly before is at the loading step which opens
  `Squad/KSPedia/squadcorefx.ksp` for itself alone (its KSP.log or Player.log
  says `AssetLoader: Loading bundle definitions`), because the copies share
  that file (a junction to the dev install) and two games there at once leave
  one standing still for good. Usually the 15 s cover it; beside other games
  the step comes after 24 to 35 s. No wait for a copy with a `Squad` folder of
  its own, none once that game is gone, and never past 90 s after its start.
  The starts of the last 90 s are listed in `automation/.ksp-launch-recent.json`.

**The six parallel-run INVALID subkinds** (`hlib.PARALLEL_RUN_INVALID_SUBKINDS`)
are pre-boot refusals about the MACHINE, never the scenario: `port-busy`,
`runner-token`, `slot-locked`, `slot-profile-mismatch`, and the two copy-lease
ones `lease-invalid` / `lease-exclusive`. None is retried and all
six are flake-exempt (`hlib.FLAKE_EXEMPT_INVALID_SUBKINDS`), like
`instance-locked`. Listed apart from them, `partner-lost`
(`hlib.PAIR_INVALID_SUBKINDS`) is a paired lane's partner ending or timing out at a
barrier (or a paired lane flown alone): terminal, never retried, flake-exempt
("Paired lanes" under "Parallel runs").

**Every launch, serial or slot.** KSP gets `-logFile <instance>/Player.log
-screen-fullscreen 0 -screen-width W -screen-height H` (W/H read back from the
instance settings.cfg after the lane's screen patch). So each install keeps its
own `Player.log` in its root (the `%USERPROFILE%\AppData\LocalLow\Squad\Kerbal
Space Program\Player.log` file is no longer the harness's), collect-logs gets it
through `--player-log`, and a fullscreen value in the shared Unity prefs can no
longer win the boot frames. Reference-DLL admission compares every instance
except the reference DIR itself (`automation/stock-minimal`) against the
reference DLL, so copies admit exactly like copy 1.

**Unity screen prefs.** Every KSP on the PC, the owner's Steam play install
included, reads and writes ONE registry key for its window mode and size
(`HKCU\Software\Squad\Kerbal Space Program`, the `Screenmanager*` and
`UnitySelectMonitor*` values), and every KSP quit writes its own mode back. The
machine-lock HOLDER (a serial `run.py`, or the parallel runner) therefore
snapshots those values at its start into `automation/.unity-prefs-snapshot.json`
and restores them after its last KSP exited (`tools/unity_prefs.py` begin / end,
pure `lib/unityprefs.py`). The snapshot doubles as the crash marker: one left by
a run that died is restored before the next run snapshots. Slot children never
touch the key. A prefs failure is one Warn and never costs a run. By hand:
`python tools/unity_prefs.py {begin|end}`.

**Sound.** Every copy is silent. The profiles set `MASTER_VOLUME = 0`, but a mod can
play past the game's own volume (steam-mirror did, 2026-12-24), so `run.py` also
mutes each KSP it starts in Windows' volume mixer until it exits
(`tools/audio_mute.py`, log lines `[Audio]`). Windows keeps that mute per program, so
it holds for the copy's own `KSP_x64.exe` and never for the Steam or dev install.
Parsek's own audio path runs as before. A failure is one Warn and never costs a run.

**Window placement.** `--window desktop` hands KSP `PARSEK_AUTOMATION_DESKTOP_ID`
(the target virtual desktop) and, when the foreground window at launch is not a
harness KSP (one under `<umbrella>/automation/`; the owner's own KSP elsewhere
gets its foreground back), `PARSEK_AUTOMATION_RETURN_FOREGROUND` (its hwnd); Parsek's armed seam addon
moves its own window there and hands the foreground back, logging one
`[TestCommands] window placement desktop=<moved|failed hr=..|skipped|no-window>
foreground=<...>` Info line (`docs/dev/design-autotest-command-seam.md`, "Addon
lifecycle"). After boot run.py reads that line and minimises the child's window
(`SW_SHOWMINNOACTIVE`, measured at full speed with real screenshots) unless it
says `desktop=moved`. `--window minimize` always minimises; `normal` leaves the
window alone. With `PARSEK_TEST_COMMANDS=1` Parsek also skips stock's
focus-loss input lock, so an unfocused copy can still warp.

**Parallel runs** use all of the above: see "Parallel runs
(`tools/parallel_runner.py`)" under "Running a tier on request".

## Copy leases (two agent threads, two copies)

A COPY LEASE gives one worktree (one agent thread) one install copy for as long
as its work takes: its own `provision.py` and any number of `run.py` calls,
with gaps between them. Two threads holding two leases fly at the same time,
each on its own Parsek.dll, and neither can provision over the other's copy.
Contract: `lib/leases.py` (pure), `provision/leaseio.py` (file I/O),
`tools/ksp_lease.py` (the CLI).

```
cd harness
python tools/ksp_lease.py claim --owner "<thread name>"        # lowest free copy, provisioned first
python tools/ksp_lease.py claim --owner "<thread name>" --copy 2
python tools/ksp_lease.py claim --owner "<thread name>" --wait 60   # wait in turn, up to 60 min
python provision/provision.py --profile stock-minimal --lease  # this worktree's DLL to THIS copy only
python run.py --lease --id LANE-A                                  # flies in the leased copy (or --tag, --ids-file)
python tools/ksp_lease.py status                                # every lease + the machine lock
python tools/ksp_lease.py renew --ttl-hours 4
python tools/ksp_lease.py release                               # when the thread's flights are done
```

- **Files.** The registry entry `automation/.ksp-lease-<slot>.json` holds the
  slot, a random token, the owner label, the worktree, claim / renew times, the
  time to live and the DLL pin. The worktree keeps the slot and the token in
  `harness/.ksp-lease.json` (gitignored), which `run.py --lease` and
  `provision.py --lease` read, so no token is carried between shell calls. A
  worktree holds at most one lease; claiming again renews it.
- **Lifetime.** Live until `renewedAt + ttlSeconds` (default 3 h, at most 12 h).
  No pid is involved: a lease spans processes on purpose, to cover the gaps
  between calls that used to leave the machine lock free mid-recipe. Every
  leased `run.py` renews it at selection start and at each attempt boundary;
  `renew` and a repeated `claim` push it out by hand; `release` ends it. A
  lease left behind simply expires.
- **Claim.** Made while holding the machine lock for a moment (exit 3 when a
  serial run, a plain provision or the parallel runner owns the PC), refused
  `cap-reached` beyond `--cap` copies in use (default 2 while the owner uses the
  PC; `--cap 3` when the owner is away), `slot-leased` when the asked copy is
  another thread's, `slot-flying` when a KSP runs from it with no lease,
  `slot-locked` while a run still flies in it. A copy is in use when it has a
  live lease or a KSP is running from it, told by the exe's install folder
  under `automation/`; the owner's own game (Steam, or any other folder) is
  never counted. `status` prints the same count. A worktree runs the claim code
  of its own commit, so merge `origin/main` before claiming. Without
  `--copy` the lowest free copy is chosen, provisioned copies first; an
  unprovisioned one is named and must be provisioned under the lease. The
  claim pins the copy's deployed Parsek.dll sha256 (when it has one).
- **Waiting in turn.** A claim refused because the copies are taken puts its
  worktree on the waiting list, `automation/.ksp-copy-waiting.json`, and prints
  its place (`waiting: place 2 of 4`). A freed place goes to the worktree that
  has waited longest among those that could take it; any other claim is refused
  `waiting-turn` and names who is ahead. A worktree that could not take a copy
  anyway (its own `--cap` is reached, the copy it asked for is in use) holds
  nobody up, so pass the `--cap` that is allowed right now. Asking again keeps
  the place; five minutes without asking gives it up, and so do five minutes in
  which a machine owner keeps every claim out (exit 3). `--wait MINUTES` asks
  every 20 s until it has a copy: use it instead of a polling loop, in a
  background shell when the wait is long. `status` lists who waits. The list
  only orders claims: it never ends a lease or a game, so release a copy when
  its flights are done. A checkout older than the list claims without looking
  at it.
- **Machine owners refuse while a lease is live.** A serial `run.py` writes
  `INVALID(instance-locked)` rows, a plain `provision.py` (and `--copy K
  --remove`) aborts `EC-10` naming the lease, the parallel runner exits 3,
  `tier_runner.py` skips. Each takes the machine lock first and checks the
  registry while holding it (`leaseio.acquire_machine`), so a lease and a
  machine owner never both hold the PC. Four cases fail closed: a lease or slot
  lock on a profile this checkout does not know (claimed from a newer branch)
  counts like any other, and `status` marks it; an expired
  lease still counts as live while a live process holds its copy's slot lock
  (an attempt longer than the lease, whose next boundary renews it); a
  registry file that exists but cannot be read counts as live until its mtime
  is older than the longest time to live; and a live slot lock with no lease
  and the machine lock free refuses the machine owner too (`EC-10` naming the
  slot), since whatever holds it is flying a KSP that owner cannot see.
- **`provision.py --lease`** takes only the leased copy's slot lock (aborting
  `EC-10` while a run flies there), checks only a KSP running from that copy
  (`EC-1`), provisions that copy (`--copy` defaults to the lease's; another
  copy or `--remove` is refused) and, on success, re-pins the lease to the DLL
  it deployed.
- **`run.py --lease`** takes only the leased copy's slot lock, never the
  machine lock and never the Unity prefs duty; it admits the copy against the
  lease's DLL pin instead of copy 1's DLL (a copy deployed over by anyone reads
  `INVALID(drift)` before boot; an unpinned lease refuses the same way), scopes
  the zombie probe to its own copy, spaces its launch like a slot child, and
  defaults to `--window desktop` (the last virtual desktop that is not the
  current one; one desktop falls back to minimise). It refuses
  `INVALID(lease-invalid)` with no live lease (none, released, expired, or
  re-claimed by another worktree; also mid-selection, which stops the rest),
  `INVALID(slot-profile-mismatch)` for a lane of another profile and
  `INVALID(lease-exclusive)` for a lane that moves the cursor or takes the
  foreground (`parallel.exclusive_reason`), which needs the whole machine.
  Everything else a serial run does stays: this worktree's results, coverage
  and retention sweeps are its own, and the run-index append takes the
  machine-wide mutex `automation/results-archive/.index-append.lock`.
- **Unity screen prefs.** The first live claim takes the snapshot and the last
  release restores it (the machine owner's duty when no lease exists). A
  snapshot left by expired leases is restored by the next holder's start, as
  after a crash.
- **Known limit.** Two worktrees flying the SAME lane in the same minute get
  the same runId, and the second copy to the machine-wide results archive
  overwrites the first's folder (each worktree's own `results/` is intact).
- **What it does not change.** The parallel runner still owns the whole
  machine for its run; a lease does not fly through it. `--hold` watch lanes,
  exclusive lanes, paired lanes and any run on two or more slots need the
  machine, so they fly with no lease live. A campaign ladder flies either way:
  `campaign_runner.py --lease` ("Campaign chains" -> "Under a copy lease").

## Running a tier on request (agent-driven)

Tests are run BY TYPE, on request: the operator asks an agent for a tier and the
agent flies it and reports back. The `run-tier` project skill
(`.claude/skills/run-tier/SKILL.md`) encodes that flow - coordination preflight,
build/instance agreement, invocation, and what to say about the result. The same
command works typed by hand:

```
cd harness && python tools/tier_runner.py --tier daily     # or nightly / operator / longhaul
```

`tools/tier_runner.py` is a thin wrapper around `run.py` that owns only what
`run.py` cannot: keeping the box awake for the duration, refusing to queue
behind a busy machine, classifying the whole invocation, and leaving a one-line
trace to read afterwards. It never decides a verdict, never re-runs a scenario,
and never provisions.

The `daily` tier flies with `run.py --shared-boot`: its eligible lanes (23 of 41 on 2026-12-30)
share a KSP process, eight at most, and fly before the others ("Several lanes in one KSP process"
below). A lane that is not a clean PASS there flies again alone, and only that flight counts; the
tally leaves the first one out and says how many there were. No other tier and no full run shares
(`tier_runner.SHARED_BOOT_TIERS`). `python run.py --tier daily` flies every lane alone, and so
does the runner with `PARSEK_HARNESS_SERIAL_VERIFY=1`.

| Tier | Specs | What it is |
|---|---|---|
| `daily` | 27 | the everyday set |
| `nightly` | 203 | the full cadence set; hours |
| `operator` | 148 | explicit-invocation-only specs (see below) |
| `longhaul` | 6 | the operator-class lanes of 30 min or more each (see below) |
| `full` | all | every lane of every tier on every install, planned by the runner (see "The full run" below) |

Spec counts are as of 2026-10-14 and DRIFT as specs land; recount with
`python run.py --dry-run --tier <t>` (launches nothing, takes no lock).

`--tier` is an EXACT match, so the tiers are disjoint: `--tier nightly` does not
re-run the daily specs, and `--tier operator` does not fly the long-haul lanes.
Asking for two types means two requests, deliberately - one run holds the
machine, and the second would skip rather than queue.

**The `longhaul` tier** (owner ruling 2026-10-14) holds the operator-class lanes
whose measured wall, `coverage/duration.json` p50, is at least 1,800 s
(`hlib.LONGHAUL_MIN_P50_SECONDS`): `B16-eve-orbit`, `B19-dres-orbit`,
`B20-moho-orbit`, `B21-eeloo-orbit`, `B22-jool-orbit` and
`CS-7-career-mun-landing` (added 2026-12-22), about 3.5 h of median wall
together (V24W left again on 2026-10-14 after its dwell cut). Split out so a
`--tier operator` request stays affordable; it is on request exactly like
`operator` (`hlib.ON_REQUEST_TIERS`, no cadence maps to it). The set is pinned by
`LongHaulTierMembershipTests` in `lib/test_hlib.py`; moving a lane in or out is an
owner call made by editing the spec's `tier` and that tuple together.

**The `operator` tier is requestable** even though `hlib.CADENCE_TIERS` maps no
cadence to it: the carve-out's rule is that an operator-tiered spec runs "ONLY
on an explicit `--tier operator` / `--id` invocation", and this runner's
invocation is exactly that - not a `--cadence` sweep that would pick the tier up
implicitly. The cost the carve-out protects against is real, though (a
(b)-tiered spec is EXPENSIVE AND UNFLOWN), so treat that tier, and `longhaul`
even more so, as a deliberate, occasional request.

**`--tier operator` now contains two lanes that need a hand-staged fixture.**
`GUI-1-census-ksc` and `GUI-2-census-flight` name an OPERATOR-LOCAL template
(`fixtures/local-saves/c1-gui`, see "Operator-local fixture saves" below), which
is gitignored and exists only where somebody staged it. Without it each is
refused PRE-BOOT as `INVALID(staging)` with the staging command in the error -
and that subkind is TERMINAL (not in `hlib.RETRYABLE_INVALID_SUBKINDS`), so it
does not retry, and it is not an admission-drift shape either, so
`tier_runner.py` classifies the whole invocation **RED** rather than
NEEDS-PROVISION. Nothing is broken when that happens and no other spec is
affected, but the tier's exit code is 1 and somebody has to read why. So before
asking for `--tier operator`, either stage the fixture

```
python tools/stage_local_fixture.py --from "<KSP>/saves/c1" --as c1-gui --no-quicksaves
```

or run the tier by id, naming the specs you actually want
(`python run.py --id ...`), which is the normal shape for a census anyway - its
product is images somebody is about to look at.

**Policies the runner enforces:**

- **Wake hold.** The runner pins the system awake for the whole invocation
  (`ES_CONTINUOUS|ES_SYSTEM_REQUIRED`). Without it, a multi-hour tier nobody is
  sitting with is suspended by the idle timer about two minutes in, mid-flight.
- **Skip, do not queue.** If the machine lock is held or any `KSP_x64.exe` is
  alive, the runner exits 3 having invoked nothing, and the requester is told
  who holds it. Letting `run.py` refuse instead would stamp one junk
  `INVALID(instance-locked)` result JSON PER SELECTED SPEC (46 for the nightly
  tier) into `results/` and onto the index, burying real history under a run
  that never flew.
- **Never auto-provision.** An unfit instance reports `NEEDS-PROVISION`
  (exit 2) and stops. Provisioning DEPLOYs whatever
  `Source/Parsek/bin/Debug/Parsek.dll` the invoking worktree holds, which is as
  likely to be a half-finished build as a release candidate; which worktree's
  DLL the automation instance carries is the session's explicit choice, made
  under `.claude/CLAUDE.md` "Harness flights: who may fly what",
  never the tool's. The one
  exception is a full run invoked with `--provision`, where the requester named
  that choice on the command line.
- **Never re-run a finding.** `run.py` owns retry policy; a PARSEK-FAIL that
  reaches the history line already survived it.

Runner exit codes: `0` GREEN, `1` RED (a finding, a KILLED, an XPASS, or the
"flew nothing" shape), `2` NEEDS-PROVISION, `3` SKIPPED (or STOPPED, below), `4`
runner internal error.

### The full run (`--tier full`)

Every lane, on demand. `daily` + `nightly` alone leave out the whole `operator`
tier (the RW / CS / STR campaigns, most render and loop lanes, the stock-tree
lanes) and `longhaul`; a full run flies all of them in one request:

```
cd harness && python tools/tier_runner.py --tier full --plan-only   # look first: plan + admission, flies nothing
cd harness && python tools/tier_runner.py --tier full --provision   # provision every install from THIS build, then fly
cd harness && python tools/tier_runner.py --tier full               # fly against the installs as they are
cd harness && python tools/tier_runner.py --stop                    # (from another shell) pause at the next lane
cd harness && python tools/tier_runner.py --tier full --resume      # continue the newest plan
```

`full` is not a harness tier. The runner PLANS the run and hands `run.py` the
ordered id list through `run.py --ids-file`, so it is still one `run.py`
invocation: one machine lock, one Parsek.Tests build, one coverage refresh.

- **Order.** Tier by tier: `daily`, `nightly`, `weekly`, `perpr`, `operator`,
  `longhaul` (`tier_runner.FULL_RUN_TIER_ORDER`): a broken build shows inside the
  first half hour, and the five-hour long-haul set comes last. Inside a tier the
  reference install `stock-minimal` first, then `stock-tree`, then
  `modded-compat`, then `modded-restock`, then `c1-career` (V's career mirror, whose
  only lanes sit on an operator-local fixture), then `steam-mirror` (a permanent copy of V's
  Steam install with all its mods), then `modded-realchute` (modded-restock plus RealChute,
  operator lanes PP-16 / PP-17 only), then `modded-parts` (modded-restock plus the pinned part
  mods, operator part parity lanes only), then `modded-planets` (modded-compat plus Outer Planets
  Mod, operator lane OPM-1 only), then `modded-sites` (stock-minimal plus Kerbal Konstructs,
  KSC Enhanced and KSC Switcher, operator lanes KKS-1 / KSW-1 / KSCE-1 / KSCE-2 only), then `modded-planes`, `modded-rockets` and
  `modded-bluedog` (modded-restock plus the part packs, operator part parity lanes only), then
  `modded-discovery` (stock-minimal plus ResearchBodies, operator lane RBD-1 only), then
  `modded-procedural` (modded-restock plus the procedural part mods, operator lanes PP-49 /
  PP-50 / PP-93 / PP-94 / PP-139 only), then `modded-nertea` (modded-compat plus Nertea's engine and tank packs, operator
  lanes PP-53 to PP-56 and MINE-25 only), then `modded-b9aero` (B9 Aerospace, SXT Continued and Ven's Stock Revamp,
  operator lanes PP-58 to PP-61 only), then `modded-stations` (modded-restock plus the station, shuttle and surface part
  packs, operator lanes PP-62 to PP-65 only), then `modded-usi` (modded-restock plus the USI packs and
  Kerbal Foundries, operator lanes PP-66 to PP-69, PP-77, PP-140, PP-147 to PP-150 and PP-195 only), then `stock-nofixes` (stock-minimal without
  KSPCommunityFixes, operator lanes NCF-1 to NCF-4 only), then `modded-minor-planets` (modded-planets plus
  Minor Planets Expansion, operator lanes OPM-10 to OPM-13 only), then `modded-sterling` (modded-compat plus
  Sterling Systems, Modular Launch Pads and smaller packs, operator lanes PP-78 to PP-81, PP-95 to PP-97 and
  PP-109 to PP-111 only), then
  `modded-raidernick` (modded-restock plus the Raidernick packs and FASA, operator lanes PP-82 to PP-85 only), then
  `modded-realplume` (stock-minimal plus RealPlume, operator lanes PP-86 and PP-87 only), then
  `modded-terrain` (stock-minimal plus BurstPQS and an orbit decay mod, operator lanes BPQ-1, BPQ-2 and PP-134
  only), then `modded-strategia` (stock-minimal plus ReStrategia, operator lanes SGA-1 / SGA-2 only), then
  `modded-starship` (modded-restock plus Starship Expansion Project and its launch tower, operator lanes
  PP-121 / PP-122 / PP-163 only), then `modded-range` (stock-minimal plus Physics Range Extender,
  operator lanes PP-98 and PP-99 only), then `modded-ferram` (modded-restock plus Ferram Aerospace Research,
  operator lanes FERR-1, FERR-2, PP-88 and PP-90 only), then `modded-lights` (stock-minimal plus three light mods and
  Mk-33, operator lanes PP-123 and PP-154 only), then `modded-background` (stock-minimal plus Background Resource
  Processing and BonVoyage, operator lanes PP-130 / PP-131 only), then `modded-rescale` (stock-minimal with the stock planets 2.5 times
  larger, operator lanes PP-135 / PP-136 only), then `modded-cryo` (stock-minimal plus
  DeepFreeze and USI Life Support, operator lane FRZ-1 only), then `modded-avalanche` (stock-minimal plus Avalanche and
  Pasiphae Launch Systems, operator lane PP-141 only), then `modded-seamless` (stock-minimal plus
  Seamless and Loading Screen Manager, operator lanes SML-1 to SML-6 and LSM-1 only), then `modded-krash` (stock-minimal plus KRASH, operator lane
  KRASH-1 only), then `modded-kiu` (modded-restock plus the KIU Pack, operator lanes PP-144 to PP-146 and
  PP-156 only), then `modded-funding` (stock-minimal plus State Funding,
  Bureaucracy and Mission Controller 3, operator lane FMP-1 only), then `modded-paint`
  (modded-restock plus Textures Unlimited and ReStock Recolour, operator lanes PP-142 / PP-143 / PP-157 /
  PP-158 only), then `modded-wildblue` (stock-minimal plus MOLE, Pathfinder, Mk-33 and Decals,
  operator lanes WBI-1, PP-152, PP-153, PP-155, PP-185 and PP-186 only), then `modded-buffalo` (stock-minimal plus Buffalo 2, DSEV and Airships,
  operator lanes PP-159 to PP-161 only), then `modded-pbr` (modded-restock plus ReStockPBR with Technicolor,
  operator lanes PP-113 / PP-114 only), then `modded-scrapyard`
  (stock-tree plus ScrapYard, operator lane PP-170 only), then `modded-jnsq` (stock-minimal with JNSQ's planets,
  operator lanes PP-165 to PP-168 only), then `modded-wheels` (modded-restock plus REKT, Recycled Parts, Retro Future,
  PLANA, Critter Crawler and Stockalike Mining Extension, operator lanes PP-181 to PP-184, PP-188 and MINE-24 only), then `modded-sunkworks` (stock-minimal plus
  Sunk Works Maritime, operator lanes PP-190 to PP-193 only); inside that, spec file order. A test pins that every
  `hlib.TIERS` member is either flown or named in `FULL_RUN_EXCLUDED_TIERS`
  (today only `pending-fixture`, whose fixture does not exist yet).
- **Skipped lanes are named, never dropped.** A lane on an operator-local
  fixture that is not staged here (the GUI censuses) would only refuse pre-boot
  `INVALID(staging)`, so the plan skips it and prints its staging command.
- **Plan files.** `results/tier-runs/full_<stamp>.plan.json` holds the ordered
  ids, the skipped lanes, the start time and the git HEAD; `full_<stamp>.ids` is
  what `run.py` reads. The plan prints one line per (tier, install) segment with
  its lane count and measured p50 wall; lanes with no measured wall are counted,
  never guessed. On 2026-10-31: 523 lanes, about 21.5 h of measured p50 plus 169
  lanes never timed (most of the 37 stock-tree lanes among them), so plan on a
  day and a half.
- **Admission preflight.** Before anything flies, `run.py --ids-file <plan>
  --admit-only` admits every install the plan touches, plus the mission venv
  when the plan holds an autopilot lane. It reads files only (no lock, no build,
  no launch, no result row). An unfit piece stops the run `NEEDS-PROVISION`
  (exit 2) with the exact command for each: `provision.py --profile <p>` per
  drifted install (reference first, since the others admit against its DLL),
  `missions/bootstrap_venv.py` for the venv. Every lane still admits itself at
  launch; the preflight only saves flying 300 lanes into a wall.
- **`--provision`** provisions every install the plan flies, and always the
  reference install first (the others admit against its DLL, even on a resume
  with no `stock-minimal` lane left),
  from THIS worktree's `bin/Debug/Parsek.dll`, bootstraps the mission venv, then
  runs the preflight. It is the explicit opt-in to "never auto-provision": build
  the commit you mean to test in a sibling worktree, then invoke from there.
- **`--stop`** writes `results/stop-request`. `run.py` checks it at every lane
  boundary (serial and pipelined): the lane in flight, its verification and an
  attempt-2 retry it already owes all finish; unstarted lanes are dropped with
  NO result row, and the log says `stop request honoured ... dropped=N`. The
  invocation then reads `STOPPED` (exit 3), unless something already went red,
  which keeps its RED. The runner drops a leftover request at its own start and
  passes `run.py --keep-stop-request`, so a request sent during its own phases
  (a long `--provision`, the preflight) is honoured: between phases it stops the
  run before `run.py` starts, and `run.py` honours one it finds before lane one.
  A bare `run.py` (no `--keep-stop-request`) drops a request it finds at
  selection start as stale. `--stop` works on any tier's run, not only a full
  one.
- **`--resume [PLAN]`** continues the newest `full_*.plan.json` (or the named
  one): a plan lane whose latest `summary.txt` line since the plan started is
  settled is skipped, everything else flies, in plan order. Only an attempt-1
  `INVALID` is unsettled (it may be a retry the interrupted run never flew, or a
  refusal the resume is meant to cure, such as an install provisioned since).
  Resume as often as needed; the window stays the plan's start. A resume warns
  when the worktree's HEAD differs from the plan's: the remaining lanes fly
  whatever the installs carry now. A Ctrl-C or a crash mid-lane leaves that lane
  without a settled line, so a resume flies it again. A plan lane whose spec was
  renamed or deleted since can never settle: the runner warns before flying, and
  an invocation that would otherwise read GREEN with plan lanes still unsettled
  reads RED, naming them.
- **History.** One `history.txt` line per invocation (`tier=full`), whose detail
  ends with `plan=<file> whole-run=[...]`: the latest verdict per plan lane
  across every invocation of that plan, plus `pending=N of M`. That last field
  is the one to read after a resume.

### Several lanes in one KSP process (`run.py --shared-boot`)

`run.py --shared-boot[=N]` (default off, on in `tier_runner.py --tier daily`; N is the most lanes per
boot, default 8, 2 to 20) flies
eligible lanes that need the same boot in one KSP process, so only the first pays the boot. It
works with `--lease`; it is refused with `--slot`, `--hold` and `--serial-verify`.

- **Which lanes.** `python tools/shared_boot_plan.py [--per-boot N] [--tier T] [--list]` prints the
  lanes that may share, why each other lane may not, and the boots saved. The rules are
  `lib/sharedboot.py` (`ineligible_reason`, `boot_key`). A new seam verb makes its lanes
  `verb-undecided` (they fly alone and a unit cell reds) until it is put in `SHARED_VERBS` or
  `SOLO_VERBS` there.
- **Order.** The eligible lanes fly first, grouped by boot; every other lane follows, alone.
- **Reading a result.** A `PASS` row that carries `sharedBoot` (`boot`, `index`, `after`) counts like
  any other. Anything else from a shared boot is written as `INVALID` subkind `shared-boot-refly`,
  `mode = "shared-boot-provisional"`: no counter, index or coverage reader takes it, and the lane
  flies again alone at the end of the selection. The flight alone is the lane's verdict. The log
  line `shared-boot re-flight ... LEAK SUSPECT` names a lane that was red only in the shared boot
  (its line in `summary.txt` ends with `mode=shared-boot-provisional`):
  read its `sharedBoot.after` list, and file what leaked.
- **Its KSP.log** is the boot, one `[harness-shared-boot]` line, then only that lane's part.
- `flight_efficiency.py` leaves these runs out, and their `wallSeconds` holds no boot.

Design, traced scenarios and risks: `docs/dev/plans/plan-harness-shared-boot.md`.

### Parallel runs (`tools/parallel_runner.py`)

Flies lanes on two or three provisioned KSP copies at once (slots: copy 1 is
`automation/<profile>`, copy k is `automation/<profile>-<k>`, `lib/slots.py`),
one `run.py --slot <s>` child per lane. Provision the extra copies first
(`provision.py --profile stock-minimal --copy 2`, then `--copy 3`); the slot
model, the child's flags, ports, locks, `Player.log` and window placement are
in "Install slots" above, and who owns the PC in "The machine lock". Use 2
slots while the owner works at the PC and 3 when the owner is away (measured:
RAM runs out at 4). Everything is plain text in and out, so an
agent can drive it:

```
cd harness && python tools/parallel_runner.py run --name nightly-1 --tier nightly --slots 2
cd harness && python tools/parallel_runner.py run --name fix-1 --ids-file lanes.txt --ids A,B
cd harness && python tools/parallel_runner.py run --name race-1 --tag race --slots 2
cd harness && printf 'A\nB\n' | python tools/parallel_runner.py run --name x --ids-file -
cd harness && python tools/parallel_runner.py status --name nightly-1
cd harness && python tools/parallel_runner.py set-slots --name nightly-1 3   # 2 while you work, 3 when away
cd harness && python tools/parallel_runner.py stop --name nightly-1
cd harness && python tools/parallel_runner.py resume --name nightly-1
```

- **Selection.** `--ids-file F` (repeatable; `-` reads stdin; one id per line,
  `#` comments and blank lines ignored), `--ids a,b,c`, `--tier T` and `--tag G`
  (both repeatable) add up; a lane selected twice flies once.
  `--tag` matches exactly as `run.py --tag` does (`hlib.select_scenarios`: the
  value is one entry of the spec's `tags`). Any unknown id or tier, and any tag no
  spec carries, refuses the whole run up front, naming every one. The race lanes
  of the multiplayer work (id prefix `RACE`, `SITES`, `RCA`, `RCB` or `RCI`, the
  part before the first `-`) all carry the tag `race` and no other spec does
  (`hlib.race_tag_problem`, held by `test_hlib.RaceTagConventionTests`), so
  `--tag race` flies exactly those lanes. A lane on an unstaged
  operator-local fixture is not flown and is named. `--dry-run` prints the plan,
  the slots found and the window choice, and writes nothing.
- **Order and slots.** Longest p50 first (`coverage/duration.json`, else the
  median PASS wall in `<umbrella>/automation/results-archive/index.jsonl`, else
  120 s). A lane needs a free slot of its `instanceProfile`; at most
  `control.json` `slots` lanes run at once (re-read before every start, so
  `set-slots` takes effect at the next start and never stops a running lane).
  After a start the next waits 15 s (the dispatch gap, equal to the launch
  spacing every child enforces anyway). Memory guard: beyond the first running
  lane, a lane starts only when a floor is left AFTER the new copy has fully
  loaded. For RAM and VRAM separately (`GlobalMemoryStatusEx`, `nvidia-smi`; a
  reading that is not available is not a refusal): projected = reading - the
  remaining footprint of each booting copy - one full footprint for the new
  copy, held when under 1.5 GB (`MIN_FREE_RAM_GB` / `MIN_FREE_VRAM_GB`). A copy
  footprint is 4.5 GB RAM and 2 GB VRAM (`COPY_FOOTPRINT_*_GB`); a booting
  copy still owes `footprint * max(0, 1 - elapsed / 60 s)`
  (`BOOT_WINDOW_SECONDS`), because the reading already holds what it has taken.
  The hold reason shows the arithmetic, e.g. `free RAM 10.4 GB - booting
  3.1 GB - new copy 4.5 GB = 2.8 GB < 1.5 GB`. Every wait (dispatch gap,
  memory, slots, exclusive, slot busy, drain, stop) is logged once per change
  in `runner.log` and `events.jsonl` (a memory wait once per change of the
  reading, the held resources or the running / booting counts, not per tick of
  the boot ramp); `status` shows the last memory deferral.
- **Preconditions.** The runner refuses a lane profile with no provisioned slot
  and slots that deploy different `Parsek.dll` builds (sha256, naming the odd
  slot): both exit 2. It takes the machine lock for the whole run (payload
  `kind = "parallel-runner"`, a random `token`, the run name), heartbeats it
  from a thread and releases it at the end; a held lock exits 3 with nothing
  started. Children get `PARSEK_HARNESS_RUNNER_TOKEN` / `PARSEK_HARNESS_RUNNER_PID`
  and take only their slot lock. On Windows the children run in a Job Object
  with KILL_ON_JOB_CLOSE, so a dead runner takes its children and their KSPs
  with it. Parsek.Tests builds once (run.py's own selection build) and every
  child runs `--tests-prebuilt --no-coverage --keep-stop-request --report-json`.
- **Windows.** `--window desktop` (default) puts every test window on the last
  virtual desktop that is not the current one (read once from
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops`);
  with one desktop it falls back to `minimize` and prints one hint (Win+Ctrl+D
  makes a second). `minimize` and `normal` are passed through. The mode is
  resolved ONCE by the runner and handed to every child as `--window` /
  `--desktop-id` (what a child then does: "Install slots" -> "Window
  placement"). The Unity Screenmanager prefs every KSP shares are snapshotted
  at the start and restored after the last child exited (the runner is the
  machine-lock holder, so it owns that duty; children never touch the key).
- **Exclusive lanes** move the OS cursor or take the foreground:
  `[runtime] exclusive = true` (LT-1, GUI-7), or a step the runner recognises
  (`UiAction op=pointer`, any `focus=true`, `StockScreen act=hover`, a
  `RunTests` category in `parallel.POINTER_TEST_CATEGORIES`). They are NOT
  flown by default (`summary.txt` names them as `notFlown`);
  `--include-exclusive` flies them last, alone, with `--window normal`.
- **Stop and resume.** `stop` sets `control.json` `stop`; `results/stop-request`
  (what `tier_runner.py --stop` writes) is honoured too. Running lanes finish,
  nothing new starts, and the run reads STOPPED (exit 3) unless something is
  already red. `resume` flies every planned lane without a settled line in the
  run's `summary.txt` (tier_runner's rule: only an attempt-1 INVALID, or a lane
  whose child left no report, flies again) and clears the stop flag. A
  `results/stop-request` already present once the runner holds the machine
  lock (on `run` and on `resume`, tier_runner's rule) belongs to a run that
  ended: it is removed with one `removed a stale stop request` line, so it
  cannot stop the new run before a lane flies.
- **Run folder** `results/parallel/<run>/`: `plan.json` (lanes with profile,
  p50 and its source, exclusive reason; window mode; git HEAD), `control.json`
  (`slots`, `stop`), `events.jsonl` (start, dispatch, wait, finish, stop, end),
  `runner.log`, `lanes/<id>.<seq>.log` and `.report.json` per child, and
  `summary.txt`: one line per finished lane
  (`<ended> <VERDICT> <id> attempts=N wall=Ns slot=S runIds=a,b`; `NO-REPORT`
  when the child left no report) and a final `# totals` line. The children
  still write `results/summary.txt` and every result JSON as usual.
  The runner rewrites its files by a temp file and a rename; while another
  process holds the target open (a `tail -f`, an antivirus scan) the rename is
  retried for 10 s and then the text is copied over the file in place, so a
  reader never ends the run. Watch the runner's console capture rather than
  `summary.txt` all the same.
- **End of run.** Once, after the last child exited and while the lock is
  still held: the run index append with every run id the reports name
  (`tools/run_index.py` `append_runs`), then `run.py --refresh-coverage` and
  `run.py --sweep-results` under the runner's token (the coverage / flake /
  duration refresh and the results retention sweeps, which slot children skip).
  A failure there is one Warn and never changes a verdict.
- **Exit code.** run.py's selection rule: 0 when every planned lane ended PASS
  or EXPECTED-FAIL; 1 on any PARSEK-FAIL, INVALID, KILLED, XPASS, NO-REPORT, on
  lanes left unflown without a stop, or a failed Parsek.Tests build; 2 for a
  refused selection or a provisioning problem; 3 for a held lock or a stop; 4
  when the runner itself broke. Decisions: `lib/parallel.py`; tests:
  `lib/test_parallel.py`.

#### Paired lanes (`[pair]`, multiplayer T-54)

Two lanes that must fly at the same time on two KSP copies, sharing one folder
(the multiplayer race lanes: one copy publishes, the other reads). Each half
names its group and role:

```
[fixture.race]
sharedFolder = "pair"        # optional: ${raceShared} is the pair's one folder

[pair]
group = "PAIR-1"             # letters, digits, dash, underscore; at most 32
role = "A"                   # "A" or "B"; a group has exactly one of each

[driver]
steps = [
  { cmd = "LoadGame", args = { save = "${runSave}", name = "persistent" }, expect = "OK" },
  { harness = "barrier", args = { name = "placed", timeout = 240 } },
  { cmd = "FlushAndQuit", expect = "OK" },
]

[retry]
policy = "none"
```

Run a pair with the parallel runner (the whole machine, so with no copy lease
live anywhere) on at least two copies of its profile
(`provision.py --profile stock-minimal --copy 2` first):

```
cd harness && python tools/parallel_runner.py run --name pair-1 --ids PAIR-1a-shared-folder-handshake --slots 2
```

- **Selection.** Selecting either half adds the other (one `added <id>: the
  partner of a selected paired lane` line). A half with no partner, two halves of
  one role, halves on different profiles or tiers, different barrier names or
  order, one half on the pair folder and the other not, an exclusive half, or two
  group ids that differ only in case (one folder on Windows) refuses the whole
  selection (exit 2). A profile with fewer than two provisioned
  copies refuses the run (exit 2, naming `provision.py --copy 2`).
- **Dispatch.** A pair is one unit in the order (ranked by its longer half, A
  then B) and starts whole or not at all: both halves need a free slot of the
  profile at once, inside `slots`, and the memory guard charges both copies (with
  nothing running, the first half is the free first lane, as for any lane, and
  the second is charged: the runner reads memory before a pair starts from idle
  too). While the pair waits for slots, or for memory while a lane runs, no later
  lane starts, so single lanes cannot starve it. A pair held by memory with
  NOTHING running does not hold the dispatch (nothing would free the memory):
  later lanes start in order, and when nothing else can start the run ends red
  with the pair pending and a line naming the pair and the memory arithmetic
  (`... nothing runs to free memory and memory guard (pair G, two copies): ...`;
  free memory, then `resume`). That idle judgement is made only on a reading
  taken with nothing running and at least `IDLE_SETTLE_SECONDS` (10 s) after the
  last lane ended: the runner drops its cached reading at every start and every
  finish (a reading taken while the lane ran still counts its copy), and a game
  that just exited may not have handed its memory back yet. Until such a
  reading exists the pair keeps the dispatch (`waits for a settled idle memory
  reading`), so no later lane starts ahead of it at the idle moment; the wait is
  bounded, because the runner reads afresh once the settle has passed and that
  reading decides. A fresh reading that fits starts the pair at once, settle or
  not. A reading taken before the last start never admits another start. With `slots` 1 the pair never starts and the run
  ends red with `lanes left unflown`: `set-slots 2`, then `resume`.
- **Folders.** At dispatch, under the machine lock, the runner wipes and
  recreates the shared folder `<umbrella>/automation/rs/<run>/<group>/` and the
  barrier folder `results/parallel/<run>/pairs/<group>/`, and passes them to both
  children as `run.py --pair-shared <dir> --pair-dir <dir>` (with `--slot`
  only). A child checks both are exactly those paths, with no link on the way,
  and never wipes the shared folder (its partner may already be writing). With
  `sharedFolder = "pair"`, `${raceShared}`, the `raceFolder` step and the
  `results/<runId>_race/` snapshot all use the shared folder.
- **The barrier step** `{ harness = "barrier", args = { name, timeout } }` (a
  harness step: run.py executes it between seam steps, nothing goes to the
  command channel). The child writes `<name>.<role>.arrived` in the barrier
  folder and waits for its partner's arrival file. When its drive ends (or it
  skips a barrier after an unmet step) it writes `<role>.ended`; the runner
  writes the same file when a child exits, as a backstop. A partner's arrival
  wins over its ended file, but not over `<name>.<role>.gaveup`, which a half
  writes when it gives a barrier up (timeout or partner ended): its arrival file
  stays behind, and a late partner reads that barrier lost, never met.
  `timeout` is 1..3600 s and under `runtime.budgetSeconds`; names are unique per
  spec, ignoring case (they are file names on Windows); every paired spec has at
  least one barrier and `[retry] policy = "none"` (a retry would fly one half
  alone). The result JSON's `driver.harnessSteps` row reads `met`, `reason` and
  `waited`.
- **Partner lost.** A partner that ended or timed out before the barrier gives
  the survivor `INVALID(partner-lost)`: terminal, flake-exempt, never retried
  (`hlib.PAIR_INVALID_SUBKINDS`, listed apart from the machine refusals). When a
  half ends green but its partner left no verdict (`NO-REPORT`, `NOT-RUN`, or no
  line), the runner rewrites the green half to `INVALID` attempts=1 with the note
  `partner-lost: partner <id> left ...`, so no pair reads PASS with one half
  unflown. A paired lane flown outside the runner (serial `run.py`) is refused
  pre-boot `INVALID(partner-lost)`.
- **Resume** treats the pair as one unit: both halves fly again when either is
  unsettled, unless one already ended red (a finding is never re-flown away).
  At each dispatch the runner writes a `NOT-RUN ... note=pair-dispatched:_no_verdict_yet`
  line for BOTH halves to `summary.txt` before either child starts, so a half's
  latest line is never a verdict from an earlier flight of the pair: a runner
  that dies between the two reports leaves the other half pending (the run reads
  red, lanes left unflown) and the next `resume` flies the pair again. A
  pair-dispatched line is pending but neither a verdict nor red: the totals and
  `status` count it as pending only (a flying half shows as running, not done),
  and a pair whose halves honour a stop before flying reads STOPPED (exit 3) with
  both halves pending, as an unpaired stopped lane does.
- **Serial runs.** `run.py --dry-run` prints a `[PAIR   ]` line for a paired
  lane; flown by `run.py` itself (no `--pair-dir`) it is refused pre-boot.
- **Status.** `status` shows `pair=<group>/<role>` on a running half; the plan
  line reads `PAIR <group> role <role> (both halves start together)`. Decisions:
  `lib/parallel.py` (`complete_pairs`, `_pair_decision`, `pair_guard`) and
  `lib/hlib.py` "Paired lanes"; tests: `lib/test_pairs.py`.

**A folder each, and a sync client between them.** Two players at home do not look into one
folder: each has its own, and OneDrive or Syncthing carries files from one to the other. A pair
flies that way with

```
[fixture.race]
sharedFolder = "pair-synced"                 # the same in both halves
start = "fixtures/race/campaign-start"       # optional: what both folders hold at first
```

- Each half stages its OWN folder `<umbrella>/automation/rs/<run>/<group>/<role>/`, empty or a copy
  of `start`; `${raceShared}`, the `raceFolder` step and the `results/<runId>_race/` snapshot of a
  half all use that one. The runner does what it does for `"pair"`.
- Each half has one sync client (`lib/foldersync.py`), which reads the partner's folder and writes
  into the half's own. It never touches a file that the half's own game wrote. A half says what the
  client does with the harness step `folderSync`:

```
{ harness = "folderSync", args = { op = "pull", how = "names" } }   # one pass, then it stands still
{ harness = "folderSync", args = { op = "start" } }                 # from here on by itself, also in a mission
{ harness = "folderSync", args = { op = "wait", timeout = 90 } }    # until nothing is still to come
```

- `pull` leaves the folder in one of three states a real program passes through: `how = "names"`
  brings the standings and not the files they name, `"half"` those files with half their bytes under
  their own names, `"whole"` everything. A pull that writes nothing fails the step (a state no file
  is in proves nothing), so put a barrier before it that the partner reaches after he has shared.
- `start` runs it in the background to the end of the drive, one look each half second: a standing
  arrives after 0.5 to 1.5 s, another file after 2 to 9 s, and two in five stand half written for 4 s
  first. The order comes from a seed of the group and the role, so it is the same at each flight
  as far as the games write at the same moments.
- `wait` needs a `start` before it, and a barrier that says the partner is done writing.
- A refused step is `INVALID(harness-step)`; the harness log says `sync client stopped: files= halves=
  deleted= fault=` at the end of the drive. Tests: `lib/test_foldersync.py`, `lib/test_pairs.py`.
- It is not OneDrive. What only a real program does (online-only files, conflict copies, a file held
  open for minutes) stays with step S8 of the multiplayer plan and with RACE-2's fixture.

**What a red pair is read against.** The patterns of RACE-30 to RACE-32 are matched against sample
lines by `lib/test_race_pair_lanes.py`: change a pattern and its sample together. Those of RACE-66 are
matched by `Race66LaneLogTests` (xUnit) against what the game's own code logs.

### Campaign chains (`tools/campaign_runner.py`)

Flies a declared LADDER of committed lanes in order, each lane staging the
previous lane's produced save instead of its own committed fixture: the
scripted career (CS-0 to CS-7) replayed end to end, or any range of it. It is
the parallel runner with a different queue: the machine lock, slot and DLL
checks, the one Parsek.Tests build, the Unity prefs, the `run.py --slot`
children, the dispatcher (`parallel.decide_next`), stop / resume and the
end-of-run bookkeeping are the parallel runner's own (above), so all of that
reads the same here; the lock payload's selection names `campaign-runner run=<name>`.

```
cd harness && python tools/campaign_runner.py run --ladder cs-career --name cs-1 --from CS-3 --to CS-4b --slots 1
cd harness && python tools/campaign_runner.py run --ladder cs-career --name cs-all --dry-run
cd harness && python tools/campaign_runner.py status --name cs-1
cd harness && python tools/campaign_runner.py stop --name cs-1
cd harness && python tools/campaign_runner.py resume --name cs-1
cd harness && python tools/campaign_runner.py promote --name cs-1 --stage CS-4
cd harness && python tools/campaign_runner.py run --lease --ladder cs-career --name cs-2 --from CS-4 --to CS-4b
```

- **Under a copy lease (`run --lease`, multiplayer T-60).** The normal way while
  other sessions fly: the lanes go one after another on this worktree's leased
  copy ("Copy leases"), each through `run.py --lease --stage-from <stage>/in`,
  with the same handover, broken-chain rule, `stop`, `resume` and run folder.
  Claim and provision first, with the ladder's profile:
  `ksp_lease.py claim --owner <task> --profile stock-tree`, then
  `provision.py --profile stock-tree --lease`. No machine lock is taken; each
  `run.py --lease` renews the lease at its attempt boundaries, builds
  Parsek.Tests, appends the index and sweeps as it always does, and the runner
  renews the lease between lanes and when one attempt has used up half of it.
  - Refused with one line and nothing written: no live lease, a lane of another
    profile, a cursor or focus lane, half of a pair, `--slots` above 1 (a lease
    is one copy; two-slot runs and pairs need the whole machine), a copy whose
    DLL is not the lease's pin (all exit 2); a run already flying in the copy, or
    a second leased campaign of the same worktree (exit 3,
    `results/campaign/.lease-runner.lock`).
  - The lease ending mid-campaign (released, expired, re-claimed), the copy being
    re-provisioned between lanes, or `run.py` answering `lease-invalid` /
    `slot-locked` stops it like `stop` does: a lane in the air finishes and is
    harvested, nothing new starts, exit 3, and `campaign.txt` ends with
    `stopped: <why>`. Claim again and `resume`; the lane the copy was refused to
    is flown then, not counted as a red.
  - `resume` keeps the way the campaign was started; `resume --lease` moves one
    started on the whole machine under the lease.
- **The ladder** `harness/campaigns/<name>.toml` (`schema = 1`, `name`, an
  optional `[harvest]` default, one or more `[[chain]]` of `[[chain.stage]]`).
  A stage is a spec `id` (each spec flies once per ladder), an optional
  `label` (`--from` / `--to` take either), and the `handover` of the edge into
  it: `chain` (the default) stages the previous stage's save; `fixture` stages
  the stage's committed fixture and needs a `reason` naming why the edge cannot
  be replayed yet. A chain's first stage always stages its committed fixture.
  `carryCraft = [...]` names builder-made craft a chained stage launches that
  its committed fixture holds and the previous save does not; they are copied
  from `fixtures/saves/<leaf>/Ships/VAB` into the chained save. A library craft
  (`fixtures/shared-ships.toml`) needs nothing: the save is staged under the
  spec's own template leaf, so the overlay keyed by that leaf applies as for any
  run. `after = [...]` names stages of OTHER chains that must be green first.
  `harvest = { keepParsek, allowNoVessel, expectMode, expectSituation }` are
  `tools/harvest_bdock_station.py`'s gates. The runner refuses (exit 2), naming
  every problem: an unknown key or spec, a template outside `fixtures/saves/`,
  a fixture edge with no reason, an `after` cycle, and any craft a stage
  launches that its staged save would not carry (`campaign.craft_reach_problems`,
  which `test_campaign.CommittedLadderTests` also holds for every committed
  ladder). `--from` / `--to` pick a range of ONE chain; its first stage stages
  its committed fixture.
- **The handover.** When a stage ends PASS or EXPECTED-FAIL its produced save
  is taken from the run's own snapshot (`results/<runId>_save`, copied out of
  the instance under the lock, run.py's default for every lane) and harvested
  at once with `harvest_bdock_station.harvest` into
  `results/campaign/<name>/<chain>/<NN>-<id>/out/<next stage's leaf>/`. The
  instance save is never read: a sibling run sharing the template re-stages it
  within seconds. The next chained stage gets a fresh copy in its own `in/`
  folder plus a `handover.json` carrying the runner's token, and its child runs
  `run.py --slot <s> --stage-from <stage>/in`. run.py accepts `--stage-from`
  only from such a child: slot mode, one lane, a folder named `in` under
  `results/campaign/`, a handover marker naming that lane and the runner token
  of `PARSEK_HARNESS_RUNNER_TOKEN`, and a `persistent.sfs` in it
  (`campaign.stage_from_refusal`), or from a leased campaign's `--lease` child,
  whose token must match its live runner's `.lease-runner.lock`; anything else
  exits 2 before any lane flies, and the flag without `--slot` or `--lease` is a
  usage error. `stage_fixture` then copies
  that folder in place of the template, under the spec's own leaf.
- **A race folder** passes the same way beside the save (multiplayer T-50). A stage whose spec has
  `[fixture.race] sharedFolder = "handover"` names with `raceFrom = "<spec id>"` the lane, of any
  chain, whose shared folder it starts from; key and spec go together or the ladder is refused, and
  so are a source without a race folder and a range that leaves the source out. It waits for that
  lane as for an `after`. The runner takes the folder from the run's own snapshot
  (`results/<runId>_race`) through `harvest_bdock_station.write_race_folder`, so with every check
  of `--race-folder`, into the source's `out-race/race/`; a folder it refuses breaks the chain
  there. The waiting stage gets a copy as `race/` beside its `in/`, with the marker
  `race-handover.json`, and its child runs `run.py ... --race-from <stage>/race`, accepted on the
  same terms as `--stage-from` (`campaign.race_from_refusal`). `raceFrom` may be a list: the runner
  puts those folders together as a sync client would (`copy_race_folders`). Each player writes only
  their own folder, so for each player the one with the newest standing is taken whole; a file of the
  race itself, such as `race.cfg`, that is not the same in all of them breaks the chain. The stage
  waits for all of them, and their awards all go into the marker.
- **A broken chain.** A stage that is not green, a green stage whose run left
  no snapshot, or a harvest gate that refuses breaks its chain there: later
  stages never fly, so none stages a stale save. `campaign.txt` (rewritten after
  every stage) names the stage, its verdict, run ids and any handover reason,
  and lists the stages not flown, e.g. `chain career BROKEN at
  CS-4-career-orbit-return: PARSEK-FAIL attempts=2 runIds=a,b; not flown: ...`.
  A second chain keeps flying.
- **Resume.** `resume --name N` flies from the first stage of each chain that
  is not green (the stage that broke, then the rest), staging the last green
  stage's harvested save again; green stages are never re-flown. It uses the
  ladder table frozen in `campaign.json` at `run`, so a later ladder edit does
  not change a run halfway.
- **Two chains** run side by side on two slots of their profile (`--slots 2`):
  among ready stages the earlier chain in ladder order goes first, and `after`
  holds a cross-chain dependency. `--dry-run` prints each stage's source and
  the p50 schedule and writes nothing.
- **Promotion.** `promote --name N --stage S` re-harvests a green stage's save
  over its successor's committed fixture (`fixtures/saves/<leaf>`), keeping any
  committed craft the save lacks; only into a successor whose edge is a
  `chain` handover. Commit it and re-run the harness suites.
- **Run folder** `results/campaign/<name>/`: `campaign.json` (the plan and the
  ladder table), `campaign.txt` (the verdict), `control.json`, `events.jsonl`
  (adds `settle` per stage), `runner.log`, `lanes/`, `summary.txt`, and per
  stage `<chain>/<NN>-<id>/` with `stage.json` (verdict, attempts, run ids,
  handover result, source, harvested leaf), `handover.json`, `in/` and `out/`.
  Uncommitted, under `results/`.
- **Exit code** 0 every selected stage green; 1 a chain broke, or stages were
  left unflown without a stop; 2 a refused ladder, range or name, a profile
  with no slot, slots on different DLLs, a lease that cannot fly the range; 3 a
  held lock or leased copy in use, or a stop or a lost lease that left
  stages unflown; 4 the runner broke.
- **The committed ladder** `campaigns/cs-career.toml`. CS-3 and CS-3b are
  `fixture` edges: a genuine New Game offers random contract GUIDs, which CS-3
  accepts by the committed `cs-career-new` GUIDs, and CS-3b accepts a PartTest
  offered during CS-3's committed flight and hires an applicant seeded by hand
  (T-58's accept-by-type selector removes both). From CS-3b on every edge
  chains. Past CS-6 a chained replay can red on count windows read off the
  committed hosts (todo CS-LADDER-CHAIN-PINS).

- **The race ladders** `campaigns/race-mun.toml`, `game-three.toml`, `game-four.toml` and `science-two.toml` are generated;
  see the next section.

Decisions: `lib/campaign.py`; tests: `lib/test_campaign.py`, whose shell smoke
drives the real runner, the real harvest and run.py's own `--stage-from` check
and `stage_fixture` over a fake child (`lib/_fake_campaign_child.py`): the
handover, a middle stage that fails, a resume, a green stage without a
snapshot, every snapshot and instance save overwritten mid-chain, and two
chains on two slots. `lib/test_campaign_lease.py` flies the leased route through
the real `run.py --lease` over the fake KSP (`lib/_fake_lease_child.py`), with
the lease released, expired, re-pinned or refused at each point.

#### The race campaign (`tools/build_race_campaign.py`, multiplayer T-50)

Two scripted players fly the scripted career's own flights in one race, in turn on one install:
`RCA-k` is Ana's (the stock space center), `RCB-k` Bob's (site 2). Nobody writes these specs. The
schedule `campaigns/schedules/<name>.toml` says who flies which CS stages on which day, and the
command writes one spec per lane and the ladder:

```
cd harness && python tools/build_race_campaign.py            # write what changed
cd harness && python tools/build_race_campaign.py --check    # exit 1 when a file is old
python tools/ksp_lease.py claim --owner <task> --profile stock-tree
python provision/provision.py --profile stock-tree --lease
python tools/campaign_runner.py run --lease --ladder race-mun --name <run>
```

- **A lane** is its CS spec as that spec is today: steps, mission parameters, counts, log patterns.
  Added are the race folder and the player's overlay; an exchange with the board read back after the
  load (`<mark>-synced`) and after the flight's commit (`<mark>-shared`), and one before the save;
  a `WarpToUT` in the Space Center to the launch day, before the editor; and, with `look`, a warp on
  the pad to a moment of a rival's flight, whose ghost must be in the air (`<mark>-looked`). Stages
  that only act in the Space Center are folded into the next lane that flies. `flies = false` is a
  turn without a flight: one exchange and a look at the board (RCB-5, the end of the game).
- **What a lane takes over loosened**, because another day and another site change it: the recording
  count is the player's count before plus what the CS stages add to their own hosts
  (`recording_counts`); the science left after a tech purchase is any number while the lane has not
  flown; a splashdown, which a CS spec forbids where an earlier stage had it, is allowed; and Bob may
  recover from water without that milestone, which an earlier flight of his may have had.
- **A change** of a CS spec or of the schedule reds `lib/test_race_campaign.py`, which compares every
  generated file byte for byte, until the command has run again. The keys are explained in the
  schedule itself. A schedule is refused with every problem named, among them two dates for one row
  less than a day apart, since who holds the row would then hang on the flight.
- **The board patterns follow from the days**: who holds what at each exchange, and one `Holder
  changed:` line for each row that is not as the player was last told. `gate` says up to which
  exchange they are required.
- **The leak scan is armed.** The structure facets want one standing of a player when they come into the
  race and one more after each flight, all of them whole; they report until the lane's `armStructure`,
  which is set after two flights that read without a mismatch. The flights the campaign fixture already
  holds are in both saves and both players share them, so they count as nobody's
  (`raceparse.host_flight_ids`); a rival's own flight still reds.
- **A lane that has not flown** (`status` holds NEVER FLOWN) requires `passed=[1-9][0-9]*` of its batch
  and is in `INTERIM_PIN_IDS`; once the status in the schedule says otherwise the CS spec's own
  split is written. `countSlack` widens such a lane's recording count, where the site may change how
  the CS flight ends; the parser refuses it once the lane has flown.
  `scienceLeft` is the science a flown lane keeps after its node, where the lanes before it earn other
  than the CS stage's own save holds; without it the CS spec's pin is written. `recoverScience` raises the
  least that the recovery must pay, where the CS spec's own floor would let a repeated reading pass for a first.
- **All files are out** when the folder's state at the mark is `UpToDate left=0`. `copied out ... files=`
  counts the files of that share, `of=` those of the whole standing, so they differ after the first share.

**Games of three and four players** (owner, 2026-12-26) are two more schedules of the same command,
`game-three` (lanes `RACE-34<player><turn>`) and `game-four` (`RACE-35<player><turn>`, `a` to `d`). What
they are for, who can fly at once and how long they take: `docs/dev/plans/multiplayer/r7-owner-review.md`,
section 5. They use keys `race-mun` does not:

- `prefix = "RACE-34"`: the lane ids begin with it and the player's letter in place of `RCA-`.
- `joinLook = 2` on a player who is not in the start folder: they join with their first lane, with
  this suit colour, at a seat the overlay has no folder for (`[fixture.raceOverlay] player`, below).
- `folder` is a list of lanes whose folders are put together, or `"start"` for any player's first lane.
  What a lane finds on the board follows from the lanes that are in its folder, not from all lanes
  before it in the table; a player's lane must have their own lane before in it.
- `takes` left out: the rows of the ladder that the CS spec's own required milestones reach, by
  `raceboard.LADDER`.
- `ends = true`: the game has an end date. Lanes that fly have it far off and may write no final score;
  the lanes after them, without a flight, have it reached. Each of those must have every flight in its
  folder, find the final score the oracle works out (`final = true`) and be told who won; the
  generator works the winner out from `raceboard.LADDER` and refuses a level end.

**The science game** `science-two` (lanes `RACE-52<player><turn>`) is a fourth schedule, over CS-1 and CS-2: Bob flies the
same experiments after Ana, with her flight in his game, and has to earn their science himself. `[harvest] expectMode`
gives a schedule's lanes their coverage (`career`, or `science-mode` and `science-game`), and a lane on whose
boards nobody can hold a row declares the oracle's `empty = true`. Its first lane reports the leak scan and is not
judged by it: nobody else is in the game yet, so there is no rival's id to look for.

`test_race_campaign.GameTests` plays the games as log lines through every pattern and the oracle and
turns single lanes red; `GameStagingTests` stages every lane with run.py's and the runner's own code.

xUnit `RaceCampaignLaneLogTests` matches every race pattern with lines the game's own code makes for
the ten turns, and proves that 23 kinds of defect turn a lane red.

**The integration lanes** `RCI-k` (T-55) come from the same command. The table
`campaigns/integration/rival-campaign.toml` names nine single-player lanes with rewinds, Re-Flys,
loads, a save switch and a route; each is written again as a lane inside a race, with all its steps,
pins and patterns, Ana's overlay on its own fixture and the folder `fixtures/race/campaign-rival`.
Added are exchanges in the Space Center with the board and a mark after each (`rci1-load`,
`rci1-f-committed`), a look at Bob's hop from the last flight, whose ghost must be in the air and no
vessel, and `silent` stretches in which nothing may be shared (a running Re-Fly, another save).
A window on the single-player lane's ledger or save reports until the lane has flown. A red here can be
a defect of the single-player lane: look at that lane's last run first. `lib/raceintegration.py` holds
the rules, `lib/test_race_integration.py` the byte-for-byte comparison, and xUnit
`RaceIntegrationLaneLogTests` plays every lane's own steps over its fixture and the folder with the
game's own exchange, board and ghosts, and proves that thirteen defects turn a lane red.

### Reviewing a run

When a requested tier finishes - hours later for a nightly - four surfaces, each
answering a different question:

1. **`results/index.html`** - one open. Every run newest-first, verdict-colored,
   linking each run's contact sheet.
2. **`results/tier-runs/history.txt`** - one line per invocation
   (`<utc> tier=… outcome=… exit=… <tally> log=…`). A MISSING line means the
   runner never got that far: it was never started, or it died before its
   history append. The named `results/tier-runs/<tier>_<stamp>.log` holds that
   invocation's full tee.
3. **`results/summary.txt`** tail - the raw verdict-per-attempt ledger.
4. **`coverage/flake.json`** - which scenarios are drifting toward quarantine.

What a red means:

- **PARSEK-FAIL** - a finding. File it (forensics go in
  `docs/dev/todo-and-known-bugs.md`). NEVER re-run it away: run.py already owns
  retry policy, so a PARSEK-FAIL that reached the history line survived it.
- **INVALID** with subkind `drift` / `manifest-missing` / `provision-incomplete`
  - the instance is not fit; the runner labels the whole invocation
  `NEEDS-PROVISION`. Provision from the intended worktree
  (`cd harness && python provision/provision.py --profile stock-minimal`). A
  `drift` on the field `deployedParsekDll.sha256.vsReference` means a secondary
  instance (`modded-compat`) carries another Parsek.dll than `stock-minimal`, the
  instance routine provisioning keeps current; its `admit refused` line names the
  command, `python provision/provision.py --profile modded-compat`. Nothing
  provisions that instance for you, so provision it whenever you provision
  `stock-minimal` and mean to fly the MC lanes.
- **KILLED** - a budget kill. Always called out explicitly in the tally so it
  cannot hide behind twenty passes beside it.
- **INVALID `boot-hang`** - KSP stalled before MAINMENU (or at the main menu
  before the seam's first receipt) and the boot-stall watchdog killed it (see "The boot-stall watchdog"). Retried once; two in a row
  point at the instance (a corrupt plugin, a mod load wedge), not at Parsek.
- **INVALID with `retrySkipped` in its result JSON** - the attempt failed on a
  deterministic seam error (an `ERROR` / `REJECTED` reply whose reason is in
  `hlib.DETERMINISTIC_SEAM_ERROR_REASONS`: a protocol reject, a spec-text argument
  refusal, `active-vessel-lost`, an executor `not-eva`, CommitTree's
  `not-in-flight`), so `run.py` did not fly the retry (operator ruling
  2026-10-06). The harness log carries a `[Retry] retry skipped ... stepId=...
  verb=... reason=...` line. Recheck it by hand; every other retryable INVALID
  (timeouts, deferrals, mission / autopilot / tooling faults) still retries once.
  Contract: `docs/dev/design-autotest-harness-core.md`, "Deterministic seam
  errors are not retried".
- **XPASS** - amber. An expected-fail guard now passes: confirm the bug is
  closed, then remove the `expectedFail` key so it stops being expected.

### Quarantining one defect (`[expectedFail]`)

`[expectedFail] bugId = "<todo id>"` demotes a matching PARSEK-FAIL to
EXPECTED-FAIL (green). What "matching" means is set by the other two keys, and
the narrower the better, because EXPECTED-FAIL absorbs everything it matches:

- no `subkind` - ANY PARSEK-FAIL demotes (except `mission-outcome`, which must be
  named). Avoid.
- `subkind = "<class>"` - only a PARSEK-FAIL of that class demotes. For
  `expectation` that is still EVERY log-contract token in the spec.
- `subkind = "expectation"` plus `mismatches = [...]` - only a run whose
  `verifiers.expectations.mismatches` list (in `results/<runId>.json`) is EXACTLY
  that set demotes. `subkind = "save-structure"` works the same way over the
  saveParse row's ARMED mismatch list (`verifiers.saveParse.armedMismatches`, e.g.
  `"recordings.sampling.jumps 1 != 0"`). An opt-in `optionalMismatches = [...]`
  plus a filed `optionalBugId` tolerates ONE intermittent second defect: the run
  demotes when every `mismatches` token is present and nothing outside the two
  lists is (no committed spec uses it today; PWR-3 did until 2026-10-03). Copy the strings from the defect's red run, e.g.
  `"logContracts.required not matched: <pattern>"` or
  `"logContracts.forbidden matched: <pattern>"`. An extra red, or a declared one
  that stopped failing, stays PARSEK-FAIL, and run.py Warn-logs the
  `unexpected=` / `missing=` difference. Validation rejects an entry naming a
  pattern the spec does not declare, and any unknown `[expectedFail]` key.

Full contract: `docs/dev/design-autotest-harness-core.md`, "Per-token signatures".

### The analyzer row's mode (`[expectations.analyzer] gating = false`)

The offline-analyzer row (verifier 3) GATES by default, and every committed spec
but the two GUI-census lanes leaves it that way. A spec may declare
`[expectations.analyzer] gating = false` to make it REPORT-ONLY: the analyzer
still runs, its verdict is still recorded (`status = "REPORT"` beside
`verdictStatus` / `red` / `subkind` / `topRule`, plus a WARN naming them), and it
neither short-circuits the chain nor moves the verdict.

Read a `REPORT` analyzer row as "measured, not judged on" - the findings are in
`results/<runId>.json` and are worth reading; the run's verdict came from the
other rows.

It exists because the alternative was worse in a way that is easy to miss. The
chain SHORT-CIRCUITS on a non-PASS analyzer, so quarantining a lane with
`[expectedFail] subkind = "analyzer"` left every later row SKIPPED - log
validation, results, anomalies, `expectations` and its log contracts, saveParse,
render composition, ghost lifecycle, the ledger oracle. The lane then asserted
nothing at all while its spec header claimed otherwise. Turning ONE row off is a
smaller loss than turning them all off.

Because it IS a loss, the declaring set is an allowlist:
`ANALYZER_REPORT_ONLY_ALLOWLIST` in `lib/test_hlib.py` names the specs permitted
to declare it, and that cell reds when any other committed spec does. Declare it
only when the HOST carries findings the lane neither causes nor observes (the
census case: someone's long-lived career, whose old recordings a screenshot lane
has nothing to do with), never to get past a finding the lane produced. Full
contract: `docs/dev/design-autotest-harness-core.md`, verifier 3.

### The career-compare row (`[expectations.careerCompare]`)

Turns "rewind the career to the start, fast-forward back to the same date,
compare the saves" into a verdict. The lane saves a REFERENCE save
(`SaveGame name=<ref>`), rewinds, fast-forwards back to the same UT and saves
one or more CANDIDATES; every file lands in the produced save folder
`<instance>/saves/<runSave>/<name>.sfs`. The row (7f, after partParity) reads
each declared pair there and `lib/careercmp.py` diffs them:

```toml
[expectations.careerCompare]
gating = true
pairs = [ { reference = "rwff1-ref", candidate = "rwff1-cycle1" } ]
known = [ { facet = "kerbals.careerLog", todo = "REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET" } ]
minCompared = { milestones = 10, vessels = 1 }   # optional, per pair
tolerances = { "pools.funds" = 1.0 }               # optional overrides
also = ["vessels.resources", "vessels.storedParts", "routes"]   # optional extra facets
```

Facets: `pools.funds` / `pools.science` / `pools.reputation` (tolerances 1.0 /
0.01 / 0.01), `techs` (Available techs and their purchased parts), `facilities`
(levels), `contracts` (by guid, settled states only: Active, Completed, Failed,
Cancelled, DeadlineExpired, Declined; Offered and other random offer churn is
info), `milestones` (the ProgressTracking tree as paths; a missing body node is
its own line naming the body and its sub-milestone count), `milestones.ut`
(reached / completed UTs, 1 s), `milestones.details` (a milestone's own crew
and vessel record), `kerbals` (type, state, trait, experience;
Applicant and Unowned kerbals are random and only counted), `kerbals.careerLog`
(CAREER_LOG entries and the CAREER_LOG / FLIGHT_LOG `flight` counters),
`vessels` (FLIGHTSTATE vessels matched by name and type, duplicates paired by
best orbit match; sit, crew, part count, then lat / lon / alt on the surface or
REF / SMA / ECC / INC / LAN / LPE in flight, never MNA / EPH; ghost map vessels
and SpaceObjects excluded), `ghostVessels` (the count of ghost map vessels
saved) and `alarms` (the stock Alarm Clock by alarm id: type, title, description,
whether it rang, its UT, 1 s, and the NAME of the ship it points at, `<none>` for
no ship and `<missing>` for one the save does not hold). The other tolerance keys are `kerbals.experience`, `facilities`,
`vessels.smaRel`, `vessels.ecc`, `vessels.angleDeg`, `vessels.latLonDeg` and
`vessels.altM`.

Three more facets are compared only when the block names them in `also`, because most
rewinds let a ship burn, fill or route differently on purpose: `vessels.resources` (the
sum of each resource over a paired vessel's parts, tolerance 0.1, without ElectricCharge
and IntakeAir), `vessels.storedParts` (units of each part name in its inventories) and
`routes` (by route id: in use or dormant, status, completed and skipped cycles). First
users: FFL-168 and FFL-169.

Report lines read `<facet> <key>: ref=<x> cand=<y>`, prefixed with the pair.
Missing scenario on both sides skips the facet; on one side it is a mismatch.
A facet listed in `known` is reported and never gates (an entry with a
`key = "<prefix>"` covers only the lines whose key starts with it, e.g. one
milestone path, and the rest of that facet still gates; one with `added = <n>`
covers only up to n items per pair that the candidate has and the reference
lacks, e.g. a stand-in kerbal, whose name differs in every run); one that showed no
mismatch on any pair is reported as `knownButClean` (the bug may be fixed).
`minCompared` gates when a facet compared fewer items than declared on any
pair (the comparer looked at nothing). A missing pair file or a parse error
gates as its own line. Armed, any of these reds `PARSEK-FAIL(career-compare)`;
unarmed, the row is `REPORT`. Driver-INVALID and killed runs record `SKIPPED`.
The armed set is the `CAREERCMP_ARMED_SPECS` roster in `lib/test_hlib.py`
(pre-registered ids with no spec file yet are tolerated). A pair file no
`SaveGame` step names is a pre-launch warning.

Offline, the same comparer runs over any two save texts:
`careercmp.format_comparison(careercmp.compare_careers(ref_text, cand_text))`
returns the per-facet report lines (compared count, mismatches, info).

### The soak row (`[expectations.soak]`)

Turns "no memory or storage leak, however many times we cycle" into a verdict.
The lane runs one cycle N times and ends each with a `MemoryProbe
label=<prefix><n>` seam step. The probe (non-mutating; by default a full GC,
`Resources.UnloadUnusedAssets` and 5 settle frames first, `collect=false` skips
them) logs ONE line on the TestCommands tag:

```
memprobe label=rff8-cycle3 collect=true gcBytes=... unityAllocated=... ... rewindPointsFiles=... elapsed=2.1s
```

Its keys (`lib/soakcheck.py` `METRIC_KEYS`, kept equal to the C# by
`MemoryProbeSourceSyncTests`): `gcBytes`, `unityAllocated`, `unityReserved`,
`monoUsed`, `monoHeap`, `textureMemory`; `gameObjects` (active),
`gameObjectsAll` (inactive and prefabs too), `meshes`, `materials`, `textures`,
`vessels`, `ghostMapVessels`, `mapStateEntries` (the ghost map's per-ghost
tables, summed), `ghostStates` (flight engine or KSC playback); `recordings`,
`trees`, `ledgerActions`, `gameStateEvents`, `contractSnapshots`, `baselines`,
`milestones`, `rewindPoints`, `supersedes`, `retirements`, `tombstones`,
`logRateKeys`, `logOnChangeKeys`; and the save folder: `saveBytes` / `saveFiles`
(everything), `saveBytesNet` / `saveFilesNet` (without the save-root named saves
and stock's `Backup/`, which a lane that saves every cycle grows by design),
`namedSaveBytes` / `namedSaveFiles`, `persistentBytes`, `parsekBytes` /
`parsekFiles` and bytes / files of `Parsek/Recordings`, `Parsek/Saves`,
`Parsek/GameState`, `Parsek/RewindPoints`. A reading the scene cannot supply is
`-1`.

The row (7g, after careerCompare) reads those lines out of KSP.log:

```toml
[expectations.soak]
gating = true
probes = "rff8-cycle"   # label prefix; probes ordered by the number after it
warmup = 2              # first N cycle probes excluded from the judgement
minProbes = 10          # fewer cycle probes than this gates
counts = ["recordings", "ledgerActions", "vessels"]   # must stay EXACTLY equal
[expectations.soak.growth]                            # max least-squares slope per cycle
gcBytes = 8000000
saveBytesNet = 65536
```

Every `counts` and `growth` metric is reported with first, last, min, max and
slope (`verifiers.soak.metrics`, and the `verify soak` harness line). A gap in
the cycle numbers, fewer probes than `minProbes`, a repeated label (the last
line wins), a metric a probe does not carry or reads as `-1`, a changed count or
a slope over its limit is a problem; armed, any problem reds
`PARSEK-FAIL(soak-growth)` (after career-compare, before ledger), unarmed the
row is `REPORT`. Driver-INVALID and killed runs record `SKIPPED`. A metric is
judged one way (`counts` or `growth`, never both). The armed set is the
`SOAK_ARMED_SPECS` roster in `lib/test_hlib.py`. Fewer `MemoryProbe` steps
named `<probes><n>` than `minProbes` is a pre-launch warning. A probe's
garbage collection and asset unload make it a few seconds long; keep probes out
of timing-sensitive stretches.

### The machine-wide results archive (survives worktree removal)

`results/` lives inside a worktree and is gitignored, so removing the worktree
deletes its run history (a ~860-run corpus `tools/flight_efficiency.py` relied on
was lost that way). After every scenario run, `run.py` therefore copies each
attempt's durable small artifacts to

```
<umbrella>/automation/results-archive/<runId>/
    <runId>.json  <runId>_status.json  <runId>_mission.json
    <runId>_mission.stdout.log  <stamp>_harness.log.gz  KSP.log.gz  manifest.json
```

`KSP.log.gz` is the collected `_shots/KSP.log` gzipped (for a lane on an operator-local
fixture it is the run's only copy). `<stamp>_harness.log.gz`
is only THIS scenario's block of the per-invocation harness log
(`hlib.slice_harness_log_for_run`: from after the previous scenario's
`[Cost] scenario cost` line to this scenario's own, with the invocation's
`[Lock]` lines prepended), so an N-scenario nightly stores N small blocks rather
than N growing copies of one log; when the run id is not in the log the whole log
is kept and `manifest.json` says `"harnessLog": "full"` instead of `"slice"`. A
pipelined invocation (the default) writes a scenario's flights live and its
post-quit block at its terminal, so its lines are not contiguous; the slice then
lifts out the `[Lane]`-bracketed flights, finds the Cost block, and puts back the
flights whose run ids that block wrote, so the slice still holds the whole
scenario and nothing of its neighbours. The DLL sha256 a pipelined run archives is
the one hashed when that lane's KSP exited.
A race lane (`[fixture.race]`) also archives `<runId>_race.listing.txt`
(names, sizes and sha256 of the shared folder, not its payload); the entry is
optional, so a lane without one lists nothing as missing.
Screenshots, saves, race folders and contact sheets are NOT archived. `manifest.json` records the worktree, its git
HEAD, the deployed Parsek.dll sha256 and every file's archived and source size.
Missing optional files are listed there, not fatal. The copy runs after the
scenario's `[Cost]` line (so the archived harness log holds its retry and cost
facts), is built in a dot-prefixed temp dir and renamed into place (re-archiving
a run id replaces it whole, except an entry of another run or one whose `KSP.log.gz`
the new copy lacks: a run id has a resolution of one minute, so two worktrees flying
one lane can share it, and the first keeps the entry), and is verdict-neutral: a failure is one
`[Warn][Archive]` line. Decisions: `hlib.plan_results_archive` /
`build_results_archive_manifest`; copy: `run.archive_run_results`.

- Opt out: `PARSEK_HARNESS_NO_ARCHIVE=1`. The smoke tests never reach the real
  umbrella because every test entry point hands `run.py` a temp dir as its
  umbrella root.
- Back-fill an existing results dir (a surviving snapshot, an old worktree):
  `python tools/archive_results.py --from <results-dir> [--from ...] [--since
  YYYY-MM-DD] [--overwrite] [--dry-run]`. Runs already archived are skipped
  unless `--overwrite`, which counts an entry it may not replace as failed; nothing in `--from` is touched. Source harness logs may
  be plain or `.gz`; each run keeps only its own block, gzipped.
- Size: about 0.4 MB per run (median 384 KB, max 437 KB over 10 flown runs): the
  2.2 MB KSP.log gzips to about 210 KB, the harness-log block to about 14 KB, and
  the uncompressed mission stdout (about 250 KB) is most of the rest. Growth is
  linear in runs. A KSP.log at the 256 MB artifact cap gzips to 10-25 MB. Nothing
  prunes the archive; it is meant to be permanent.

### Trimming old flights (`tools/trim_results.py`)

The retention passes above bound each worktree by COUNT (3 saves per scenario, 40
`_shots` dirs, 6 `_partparity` dirs), which over many worktrees is still tens of GB. The
passes over saves and `_shots` leave out what "Documents read" below names and what a
`.keep` file marks, so such a flight stays past the count; while the documents cannot be
read, every dated one stays. They read the documents only when something would go, and at
most every 30 minutes.
This one goes by AGE. Rules: `lib/resultstrim.py` (pure); files: `tools/trim_results.py`.

- **What goes:** the `_save` copies, the pictures and the archived KSP.log in `_shots`, and
  the `_partparity` pictures of parts that passed.
- **What must hold for a run, all of it:** older than 3 days by its run id and by its newest
  write (14 days when its verdict is not PASS); its result JSON is in the results archive;
  no document names its minute; no `results/<runId>.keep` file; its archived harness log
  says it staged only saves committed under `fixtures/saves/`, and its spec names no
  `local-saves` fixture (anything else may be a copy of the owner's own save).
  Anything unreadable keeps the run, and a document source that cannot be read stops the
  whole trim.
- **Where:** only a `harness/results` folder inside the umbrella, reached through no link or
  junction; anything else is refused, and a link found inside a save copy is not followed.
- **What never goes:** result files, logs, contact sheets, sidecars, dumps, every picture of
  a part that failed, warned or was flagged in any sweep still in the results dir, and the
  loose pictures of the part comparison lanes. While a sweep there has no readable
  verdicts, no part picture goes at all.
- **Documents read:** tracked text on `origin/main`, `origin/multiplayer` and the head of
  every worktree on the PC and their uncommitted text files (not `harness/coverage`, whose
  run ids are timing data), and the umbrella's `docs`, `logs/flights` and
  `logs/for-threads`. A run named only in a pull request comment or on a branch that is not
  checked out is NOT seen: mark it with a `.keep` file.
- **By hand:** `python tools/trim_results.py` lists (`--from DIR`, `--salvage` for the results
  of removed worktrees, `--verbose` for every item); `--delete` asks for a typed `yes`.
- **By itself:** `run.py` trims its own worktree after a selection, at most every 12 hours,
  only while `<umbrella>/automation/results-trim.txt` holds the word `on`. That file is the
  owner's switch and does not exist by default; an agent never creates it. A `--slot` child
  never trims. Each trimmed run leaves a line in `results/trim-log.jsonl`.

### Compressed text (`scripts/compress_text.py`)

After a selection `run.py` compresses the text files (saves, logs, dumps over 8 KB) of the last
day's results in place with Windows' own lossless compression, and `collect-logs.py` does the
same with its folder. Every program reads them as before: name, date, length and content stay,
only the space on disk shrinks, to about a seventh. So a folder's size on disk is below the sum
of its file lengths. Verdict-neutral, below normal priority, not in a `--slot` child, nothing on
Linux.

### The run index and lane health (`tools/run_index.py`)

The archive lives on the one machine that flew the runs. `tools/run_index.py`
(a thin shell over the pure `lib/runindex.py`, which documents every key) turns
it into data any session can read:

- `<archive>/index.jsonl`: one JSON line per archived run attempt, schema
  `parsek-run-index/1`, sorted keys, ordered by start time then run id. A row
  carries the lane, tier, profile, start, wall and mission wall, attempt, the
  attempt it retried (`retryOf`) and whether it decided its scenario run
  (`final`, `byRetry`; all three derived over the whole index, see "Linking a
  retry" below), the verdict / subkind / note, the commit and DLL hash
  prefixes, the worktree FOLDER NAME (never a path), and `health`: compact
  KSP.log figures (bytes, lines, Parsek lines per level, raw Unity exception
  lines by hlib's rule, the top 3 subsystem tags, and the performance facts the
  mod logs today: OnLoad / OnSave ms, playback and recording frame-budget
  exceedances, scene-load recording and ghost counts, recording growth at stop).
  No wall clock and no absolute path enters a row, so a rebuild of the same
  archive is byte-identical. About 460 bytes for a fake-KSP smoke run and about
  730 for a run that logs every fact (measured over synthetic 2.2 MB logs);
  5000 such runs are about 3.7 MB.
- `<archive>/lane-health.json` (`parsek-lane-health/1`): per lane, from its
  latest PASS, Parsek lines / warnings / errors per subsystem tag and per module.
  Tags map to modules through the committed `scripts/arch/log_tags.json`
  (generated from the compiled IL by `scripts/arch/logtags.py`; the harness reads
  the file and never imports scripts/arch). A tag the map lacks is counted under
  `unmapped`, never an error. Its size is bounded by lanes, not runs: at most
  about 7 KB per lane when a lane logs every tag.

`run.py` appends each scenario's archived attempts to `index.jsonl` right after
it archives them (`run._index_archived_runs`). It is verdict-neutral: a failure
is one `[Warn][Archive] run index append FAILED ...; verdict unaffected` line,
and `PARSEK_HARNESS_NO_ARCHIVE=1` skips it with the archive. Appending is
idempotent by run id. A back-fill (`tools/archive_results.py`) does not append:
run `rebuild` after one. A line of a NEWER index schema (a newer tool wrote it)
is kept byte for byte where it stood, through append, rebuild and publish, and
never read by a query; a truncated or unparseable line is dropped by the next
write (`rebuild` restores its run from the archive). The Info line counts both:
`keptNewerSchema=N` and `droppedUnreadable=N`, each shown only when above 0.

Linking a retry. Nothing archived links a retry to the attempt it retried:
run.py stamps every attempt's run id from its own start minute (only a `_run<N>`
ordinal is carried), so attempt 1 `2026-11-01_1000_X` is retried by
`2026-11-01_1014_X_a2`, and pipelined, attempt 2 flies a whole lane later with
other lanes' rows in between. `runindex.link_attempts` infers the link: attempt
N (N > 1) joins the LATEST row that started before it and has the same lane,
worktree folder and origin; attempt N-1; a verdict run.py retries (INVALID with
a subkind in `hlib.RETRYABLE_INVALID_SUBKINDS`; a row with no subkind does not
qualify); and an end (`started` + `wall`, or `started` when `wall` is missing)
at most `RETRY_LINK_MAX_GAP_SECONDS` (4 h) before attempt N started; and that no
later-started attempt N has already claimed. Attempts N are matched newest
first, so one lane listed twice in a pipelined selection still pairs in order.
The 4 h bound covers one whole lane plus a boot:
`RetryLinkBoundCoversWorstLaneTests` (in `test_runindex`) reds when the worst
committed spec budget plus twice 900 s of overhead outgrows it. Limits: an attempt whose attempt 1 was
never archived, was archived from another worktree or by a back-fill, or ended
more than 4 h earlier stands alone as a run of its own (final, `byRetry`, no
`retryOf`); if the run that should have been retried was not archived but an
older retryable INVALID of the lane ended within 4 h, the attempt joins that one;
two worktrees of one folder name on two machines merged by `publish` share a
key; and a 30 / 90-day window that cuts attempt 1 off counts the retry as its
own run. Counts, the flake rate and the pass rate group attempts along
`retryOf`.

What a row may hold. A row is published, so every string it copies from a
result or manifest is a token (letters, digits, `._+()-`; no space, separator
or colon) or it is withheld with a fixed gap (`subkind withheld`, `tier
withheld`, ...; the lane then comes from the run id). A `note` is kept only in
the shape run.py or hlib writes it (`runindex.NOTE_RULES`, pinned to the source
by `NoteProducerSourceSyncTests`): `flakedThenPassed`, the Parsek.Tests build
and machine-lock refusals, `post-quit work raised <ExceptionType>` (the
exception text, which can hold a full path, is dropped) and the admission
DLL-drift note without its command hint; any other note is withheld (`note
withheld`). A KSP.log tag that is not a token is counted as `(not-a-tag)`.

```
python tools/run_index.py rebuild [--health-out <archive>/lane-health.json] [--jobs 4] [--progress 200]
python tools/run_index.py append --run <runId> [--run ...]
python tools/run_index.py import-snapshots --from <umbrella>/logs [--dry-run] [--list] [--append]   # see below
python tools/run_index.py lane <LANE>                 # last run, last PASS (date, commit, DLL), 30/90-day and
                                                      # all-time counts, flake rate, wall p50 / p90
python tools/run_index.py summary [--top 20]          # per verdict and tier, never passed, last run not PASS,
                                                      # flakiest, slowest, specs with no run
python tools/run_index.py lane-table [--with-specs]   # Markdown, one row per lane
python tools/run_index.py trend <LANE> [--last 10]    # verdict, wall, warnings, errors, log volume per run
python tools/run_index.py health-regressions          # report-only, see below
python tools/run_index.py health-build                # lane-health.json from an existing index
python tools/run_index.py lanes-for (--module M | --subsystem TAG) [--min-lines 5]
python tools/run_index.py race-leaks                  # exit 1 when a single-player lane logs a race line,
                                                      # or when no such lane was read
python tools/run_index.py publish --index F [--health F] --repo DIR --remote R --branch metrics [--dir flights]
python tools/run_index.py fetch --repo DIR --remote R --branch metrics [--dir flights] --out F [--health-out F]
```

Windows (30 / 90 days) end at the newest start time in the index, not at the
wall clock, so the same index always answers the same way. The flake rate is
the scenario runs whose final attempt passed after a failed one, over all
scenario runs. `health-regressions` names a lane whose latest PASS has more
warnings or errors than the median of its previous five PASS runs (it needs
three), or at least 1.3 times their median wall time, log bytes or Parsek lines;
it gates nothing. `lanes-for` lists a lane only when its latest PASS logged at
least `--min-lines` (default 5) lines of the module or tag, or any warning or
error of it: one boot or scene load writes a few one-shot lines of most modules,
so without a floor every lane matches (all 578 for Logistics on the real
archive). It prints how many lanes fell under the floor; `--min-lines 0` lists
them all. The default is a guess, not yet calibrated on the real archive.

`race-leaks` holds single player to its contract with the multiplayer race
(`design-competitive-multiplayer.md` 15.8): a lane without the tag `race` logs no
race line but the gate's `Gate: not a race save reason=no-mark ...`, which every
save with no race mark writes once per scene. It reads `lane-health.json` (each
lane's latest PASS), prints how many single-player lanes it read, and exits 1 naming
each lane that logged another, or when it read none. The race
tags are the ones a race folder (`RaceCore`, `RaceExport`, `RaceWorld`) writes and
the `Race...` ones other mod code writes, from `scripts/arch/log_tags.json`; the
in-game tests' own tags do not count. A single-player lane therefore hosts no race
test category: RACE-20 does. A health file an older tool wrote does not count the
gate's lines apart and reads every one as a leak: run `health-build` first.

Where it is published (owner ruling 2026-11-12): the `metrics` branch, the one
CI's `metrics` job appends `metrics.jsonl` to, with the flight results kept apart
from the unit-test results so each history is easy to check. The flight files
live in the branch's `flights/` folder (`flights/index.jsonl`,
`flights/lane-health.json`, `flights/README.md`); every flight publish is one
commit whose subject starts with `flights: `, so `git log -- flights/` (or a
grep on the subject) is the flight history alone and `git log -- metrics.jsonl`
the CI one. `--branch` still has no default; pass `--branch metrics`. `--dir`
moves the folder (`--dir ""` is the branch root, the first layout: `index.jsonl`,
`lane-health.json`, `RUN-INDEX.md`).

`publish` and `fetch` move the index through a git branch with plumbing only (no
checkout, no local branch): fetch the branch tip into `FETCH_HEAD`, union the
remote rows with the local ones by run id (the LOCAL row wins; lane health by
lane, the newer source run wins), write the blobs with `hash-object`, `mktree`,
`commit-tree` on top of the tip (an orphan commit when the branch is new), and
push `<sha>:refs/heads/<branch>`. The tree rule: start from the tip's tree, and
in each folder on the way down (`ls-tree` of that folder, fed back to `mktree`
record for record) replace only the tool's own three entries of its folder;
every other entry of the root and of the folder, its mode included, is carried
over byte for byte, and any other path is refused. A root-layout index, lane
health and `RUN-INDEX.md` this tool wrote (checked by content: the readme's
heading, run-index lines only, the lane-health schema) are unioned into the
folder's copies and removed in the same commit; a same-named root file of anyone
else is left alone. A rejected push is re-fetched, re-merged and retried (4
attempts); an unchanged index pushes nothing. `fetch` reads the folder, and the
root-layout files when the folder holds no index.

The two writers coexist: CI's `scripts/arch/metrics_append.py` checks the tip
out whole and commits only `metrics.jsonl` (its `git clean` removes untracked
files only), so it never drops `flights/`; the flight publish never writes
outside its folder. `test_ci_metrics_append_and_the_flight_publish_share_one_branch` (in
`test_runindex.GitPublishTests`) drives both
against one temp bare repo in alternation, each racing the other once.

A back-filled row whose manifest names a run folder or a log snapshot as its
worktree (named like the run id or `<YYYY-MM-DD_HHMM>[_label]`) stores no
worktree. Such rows link to each other (`link_attempts` keys on the missing
worktree too) and never to a row that has one.

Health facts are only what the mod logs. The `frame` fact is the one that reads
the seam's TestCommands tag rather than Diagnostics: a lane's `FrameProbe
label=<l> frames=<N>` steps (automation only, map icons plan step 12; lane GUI-9
runs `all-on` and `all-off`) each log one `frameprobe label= frames= scene=
mapView= frameMsAvg= frameMsP50= frameMsP95= ... ghostMapVesselsMax= ...
presenceMsAvg= ... directorMsAvg= ... placementMsAvg= ... gcGen0=` line (a section
never entered reads `n/a`), and the row keeps `[count, maxP50Ms, maxP95Ms,
maxGhostMapVessels]`; the per-label readings stay in the line, and a spec
requires such a line by label and frame count only, never by value. NOT logged,
so not measured: frame time on frames under the 8 ms playback / 4 ms recording
budget outside a `FrameProbe` window (no frame-time percentiles against ghost
count) and per-frame allocations or GC counts.
`runindex.NOT_LOGGED` names the one log line each would need. Each fact parser
is pinned to its C# literal and writer call by
`test_runindex.HealthFactSourceSyncTests`, so a reworded line reds there instead
of silently reading zero.

#### Snapshot rows: past runs known only from a collect-logs folder

Before the archive existed, run.py ran `scripts/collect-logs.py` for every
non-PASS run, and those folders (`<umbrella>/logs/<local YYYY-MM-DD_HHMM>_<scenarioId>/`)
outlived the result JSONs of deleted worktrees. `import-snapshots` copies each
harness one into the archive so it survives the deletion of `logs/`:

```
python tools/run_index.py import-snapshots --from <umbrella>/logs --dry-run [--list]
python tools/run_index.py import-snapshots --from <umbrella>/logs [--append]
```

It writes `<archive>/<runId>/` holding `KSP.log.gz` and `snapshot.json`
(schema `parsek-run-snapshot/1`: lane, runUtc, started, commit prefix, dirty,
profile, dll, the source folder NAME, the tool) and no `<runId>.json`, through a
hidden `.<runId>.snapshot-tmp` folder and one rename. It never replaces an
existing folder or file, and a second run imports nothing (`already-imported`).
Each folder is imported or skipped with a counted reason; nothing is guessed:

- `not-a-snapshot-folder` (no `<date>_<HHMM>_<label>` name), `label-not-a-token`
  (the label is the lane, kept as written, renamed and deleted lanes included),
  `no-ksp-log`;
- `dev-snapshot` (log-validation.txt's `Log path:` is the dev
  `...\Kerbal Space Program\KSP.log`), `no-instance-log-path` (not
  `...\automation\<profile>\KSP.log`), `not-armed` (the log lacks
  `[TestCommands] armed (PARSEK_TEST_COMMANDS=1)`, which only a harness launch
  writes);
- `no-run-utc` / `several-sessions` (not exactly one
  `[Parsek][INFO][Init] SessionStart runUtc=<epoch>`, the boot time; the
  folder-name time is local and never read);
- `duplicate` (an earlier folder of this batch has the same lane and runUtc),
  `already-imported`, `already-archived` (the archive holds a run.py run of the
  lane whose id minute is the boot minute or the one before: run.py stamps the
  run id before KSP boots); `unreadable (<ErrorType>)`.

The run id is the boot minute in UTC plus the label (`_run<N>` when taken). The
commit is the `Commit:` hash of git-state.txt (prefix only) and `dirty` says
whether its status section listed anything. The DLL hash is read defensively:
a line that is not a Parsek log line, names `Parsek`, then whitespace (the table
pads the name column) and a version, and carries
exactly one 64-hex run (the KSPCommunityFixes mod table); anything else records
none. The dry run prints the counts by outcome and reason, how many imports
carry a commit / dirty / DLL / profile, and the archived verdicts of the runs an
`already-archived` folder matched: a PASS there would mean the harness did
collect logs for a passing run, and the `NOT-PASS` verdict below would be wrong.
On the real PC the snapshots that matched an already archived run were
PARSEK-FAIL 70, INVALID 21, XPASS 1 and PASS 0, so `NOT-PASS` means "not a plain
PASS" and includes XPASS.

On the PC: back-fill any surviving results dirs first (`tools/archive_results.py`;
a back-fill skips an existing folder, so a snapshot imported first at the same
minute would keep the run's real result out), then the dry run, read its counts,
then the import, then `rebuild --health-out ...`, then `publish`.

What a snapshot row says: `origin` `snapshot`, verdict `NOT-PASS` (only that it
was not a PASS), attempt 1, `final` false, the start (runUtc), lane, profile,
commit, `dirty` (only when true), DLL, and the log's `health`. What it cannot
say: the verdict, subkind, note, attempt, tier, wall or worktree. The schema
stays `parsek-run-index/1`: the row adds new VALUES of existing keys and one
optional key, so an older reader still parses it. Snapshot rows appear in
`trend` (with their origin) and the lane's history (`lane` prints the last one,
`lane-table` a Snapshots column, a lane known only from snapshots reads
`(snapshots only)`), and are counted on their own (`snapshots` in every window
and in `summary`). They never enter a pass rate, flake rate, run or attempt
count, last run, last PASS, last-not-PASS, wall percentile, lane health or
`health-regressions`, and never link as or to a retry (the link key carries the
origin). A lane known only from snapshots is not a spec with no run. The other
archive readers skip the folder: `flight_efficiency.discover_archive` (no
run-id-named JSON), `mutation_check` (no plain KSP.log, no stamped result JSON),
`archive_results` (leaves an existing folder alone) and the rebuild's PASS
pre-pass (result JSONs only); `SnapshotImportToolTests` pins each.

### What accumulates, and what may be pruned

Permanent by design, and NOT to be pruned by any automation: `results/*.json`,
`results/summary.txt`, the per-run `*_contact.html` + `index.html`,
`results/<ts>_harness.log`, and the mission stdout logs. They are the whole
historical record, and they are small (text).

Automatically bounded: `results/<runId>_shots/` (run.py keeps the newest 40 dirs
/ 2 GiB - the only heavy artifacts), `results/<runId>_save/` (the produced-save
snapshots; newest 3 PER SCENARIO), and `results/tier-runs/*.log` (the runner
rotates its OWN logs at 60 days; it never touches anything else, and never
`history.txt`).

Safe to prune by hand if the disk ever demands it: old `_shots/` dirs and old
`<ts>_harness.log` files. A `_save/` dir may be deleted once its fixture is
harvested and committed - but check first, because it is the ONLY surviving copy
of that run's produced save. **Never delete `results/*.claim`** - the run-id stakes
are exclusive-create and load-bearing (see the ownership boundary above);
deleting one lets a future run overwrite an earlier run's records.

## Checking that the gates bite (`tools/mutation_check.py`)

An operator tool (trust risk 8, phases 1 and 2): it answers "would this lane red if
the thing its gate watches stopped happening?" over runs ALREADY archived on this
machine. It launches nothing and never fails anything; survivors are listed for
triage. Pure cores `lib/mutlib.py` (log, count, exception, anomaly and facet-level
save mutations), `lib/mutsave.py` (save-level edits, phase 2), `lib/mutledger.py`
(ledger-oracle edits, phase 2), `lib/mutmission.py` (mission-chain edits, phase 2) and
`lib/mutforbid.py` (forbidden-token injection, phase 2), plus the `race-leak`
mutator in `lib/mutsave.py` (multiplayer T-38), thin shell
`tools/mutation_check.py`, tests `lib/test_mutlib.py`, `lib/test_mutsave.py`,
`lib/test_mutledger.py`, `lib/test_mutmission.py` and `lib/test_mutforbid.py`.

```
python tools/mutation_check.py                    # every gating spec, newest green archive each
python tools/mutation_check.py --spec B1-pad-hop  # one lane
python tools/mutation_check.py --archive ../../logs/<stamp>_<specId>   # one run folder
python tools/mutation_check.py --list-archives --spec B1-pad-hop
python tools/mutation_check.py --save-only        # save-level edits only, no KSP.log needed
python tools/mutation_check.py --ledger-only      # ledger-oracle edits only
python tools/mutation_check.py --mission-only     # mission-chain edits only
python tools/mutation_check.py --forbidden-only   # forbidden-token injection only
python tools/mutation_check.py --race-only        # the race-leak and race-board mutators only
```

`--race-only` serves every spec that arms the raceParse leak scan from the newest
results archive whose row reads PASS over its `<runId>_race/` snapshot and its
produced saves (`<runId>_save/` plus each `snapshotSaves` copy the run record
names; collect-logs folders carry no race snapshot). Per save it appends the first
rival id to a sidecar under `Parsek/Recordings/` (a fresh `mutcheck.prec.txt` when
there is none) and asks the real evaluator and `hlib.classify_verdict` for
PARSEK-FAIL(race-isolation); a save with its persistent.sfs removed must read
INVALID(race-parse). Into the race folder it plants one private thing per class it
can (`file`, `key`, `money`, `path`, `save-name`, `name`, `rival`), which must read
PARSEK-FAIL(race-folder-leak) under that class. Gates `race-leak:<save>`,
`race-leak:folder:<class>` and `race-leak:no-persistent-sfs`: PROVEN, VACUOUS (the edit stayed green), UNCHECKED (no rival id to plant).

Archives: every `<umbrella>/*/harness/results` (`<runId>.json` +
`<runId>_shots/KSP.log` + `<runId>_save/`) and every `<umbrella>/logs/<stamp>_<specId>/`
collect folder (`KSP.log`, `saves/<save>/`, `parsek/Recordings/`). Per spec it
tries the newest `--max-tries` (3) archives until one replays green against the
CURRENT spec; a lane with none reports "baseline not green" and is skipped. A
collect-logs folder carries NO verdict (collect-logs runs only on a non-PASS run, and
the folder holds no result JSON), so a green baseline there means only that today's
replayable evaluators pass over that log - the run itself may have red on a verifier
this tool does not replay. An archive with no saved recordings leaves
`recordings.count` unchecked; the lane notes it. The report lands in
`results/mutation-check/<stamp>.md` (gitignored).

What it replays - only the gating evaluators that are pure over an archive:

| Evaluator | Mutations |
|---|---|
| `hlib.evaluate_expectations` (logContracts + `recordings.count`) | per required pattern: delete every matched line; drop each link of an ordered chain (`[\s\S]*?`, `.*` under `(?s)`, `\r?\n`); keep only its boot- or teardown-phase matches; perturb each number inside the matched spans (+1, and to zero); the recording count +1 / -1 / 0 |
| `hlib.scan_unity_exception_stacks` + `evaluate_unity_exceptions` | inject a Parsek throw-site exception, and a stock throw with a Parsek caller |
| the anomaly sweep | one raise of each gated token |
| `saveparse` windows (armed blocks only) | the measured facet +1 / -1 / 0 against the evaluator's own window rule |
| `saveparse.parse_parsek_scenario` + `evaluate_save_structure` (armed blocks only; `mutsave`) | edits to the archived `persistent.sfs` (and to the `Parsek/RewindPoints` listing beside it, for the rewind block's file facets) that push each window across each declared bound, plus per-block faults (torn save, no ParsekScenario node, a missing `pointCount`, a route the codec drops, a missing `completedCycles`, an unread rewind-point listing) |
| `hlib.evaluate_expectations`, `logContracts.forwardedSeeds` (`mutlib.mutate_forwarded_seeds`) | on each seed line that satisfies an item: delete the line, drop the item's first expected entry, add an unknown extra seed, add a lone half of the item's first acceptable group |
| `hlib.evaluate_expectations`, forbidden list (`mutforbid`) | a line each forbidden regex itself matches, injected framed (`[LOG hh:mm:ss.mmm] `) and then bare, just before the quit marker |
| the mission chain (`mlib.resolve_flight_verdict` / `build_mission_result`, `missionverify`, `hlib.classify_mission_step` / `classify_verdict`; `mutmission`) | each archived assertion with its reading removed, a blind replay of the shell's `evaluate` with no telemetry, each post-mission outcome step answered ERROR / REJECTED / never, result-file faults |
| `ledgerverify.evaluate` (the ledger oracle as `run.py` calls it; `mutledger`) | each hard pool moved just past its tolerance (produced value and seed, both sides), each declared manifest amount moved across and each non-zero entry removed, an armed `captureCrossCheck` fed an unexplained award and shifted captured awards, each roster claim broken, plus faults (torn analysis, no careerSave block, `parsed = false`, no seed, an unknown-kind entry, a missing pool, a missing roster facet) |

Phases come from the log itself: `boot` is before the first seam `exec ... start`
line, `teardown` after the `flushandquit: Application.Quit` marker. A required
pattern whose matches span two phases is listed as multi-phase, and one that a
boot or teardown line ALONE satisfies is a triage survivor (the gate passes
without the run doing the thing).

Survivor classes: `triage` (read it), `intended` (the spec declares the tolerance:
an `allowedAnomalies` entry, or a caller-shape exception under a
`maxParsekThrowSite`-only block per the 2026-09-22 ruling), `info` (a free field:
a UT, a pid, a window's width). A number is triaged when it moves from zero to
nonzero, or from nonzero to zero, and the lane still passes - for EVERY field except
an identifier-shaped one (`pid`, `id`, `idx`, `index`, `inst`, `rec`, `slot`, `dist`,
the UT fields, a `...Root` part pid, and an unlabelled number), which stays `info`.
A nonzero value moved by one is `info` (magnitude, not presence).
Every triage survivor is re-decided by the real `hlib.evaluate_expectations` over
the full mutated text; the cheaper incremental re-check used for the rest is held
equal to it by `LaneEvaluatorTests`.

Save-level edits (phase 2 PR 1, `lib/mutsave.py`). The facet-level row above proves a
window is not too wide; it cannot prove the number is READ. A window whose parser path
is dead (a renamed node, a key the writer stopped emitting) measures a constant, and a
`max = 0` tripwire reads a dead path's zero as a pass. So for every window of every
ARMED block the checker edits the save itself: just below a `min` (or an exact pin) it
removes contributors - drop `RECORDING` / `RECORDING_TREE` / supersede / tombstone /
rewind-point / `BRANCH_POINT` / FLIGHTSTATE `VESSEL` / `ROUTE` / `STOP` / `SOURCE` nodes,
clear a `terminalState`, relabel a route status, connection kind or body name, lower
`pointCount` or a cycle counter; just above a `max` it adds them (clones, or a minimal
synthesized node when the save has none). Route `ids` / `destinationVesselPids` get a
re-pointed id. The edited tree is written back as ConfigNode text and read by the REAL
parser and evaluator, so the plan never decides the outcome: an edit kills only when the
window's own label appears in the armed mismatches. Per window the report gives
`PROVEN` (a crossing edit red it), `VACUOUS` (an edit was built and the window stayed
green: the re-measured value never moved - a dead path - or moved without crossing, or
crossed and the evaluator still passed) or `UNCHECKED` (a bare `min = 0`, a `max` more
than 256 additions away, or no constructible edit: a checker limit, not a finding). The
"Vacuous save-parse gates" section names the spec, the block and the window. Edits run
over the save cut down to `GAME` values, the ParsekScenario node and FLIGHTSTATE vessel
values, but only when that reduced tree measures exactly what the full save measures;
otherwise over the full save (the lane notes it).

`--save-only` runs just the save-level edits, with the ARMED save-parse blocks as the
whole baseline (no KSP.log), over the newest `--max-tries` archived produced saves whose
armed blocks pass, then the spec's committed `fixture.saveTemplate` when that passes
(`--no-fixtures` skips it; an operator-local template is never read). A full run (no
`--save-only`) adds the same edits to any lane whose archive carries a save.

The rewind block's two FILE facets (`rewindPointFiles`, `unlistedRewindPointFiles`) read
the `Parsek/RewindPoints` folder beside the save, not the `.sfs` text. The checker reads
that listing through the live verifier's own reader (`run.read_rewind_point_listing`, the
one `run.read_save_structure` calls), so a save is judged with exactly the listing a
flight would see: a missing folder is an empty listing (0 files), an unreadable one leaves
the facets unmeasured (a defined `not measured` mismatch). The edits change a copy of the
listing, never the disk: below a bound they drop files (`rewindPointFiles`: listed files
first, so the unlisted count stays put; `unlistedRewindPointFiles`: unlisted ones only),
above it they add a fresh `.sfs` no POINT lists, and an armed rewind block with a file
window gets the `unread-listing` fault (no listing at all must red the file windows, never
read as zero). A results archive under `<umbrella>/automation/results-archive/` keeps no
produced save, so these edits need the worktree's `harness/results/<runId>_save/`.

Ledger-oracle edits (phase 2 PR 2, `lib/mutledger.py`). The ledger verifier needs the
run's seed, and the archive already carries it: `run.py` writes the seed's careerSave-shaped
audit copy into `results/<runId>.manifest.json`, and the produced save's careerSave block is
in the snapshot's `analysis/*.analysis.json`. The verifier's decisions live in
`lib/ledgerverify.py` (`run._run_ledger_oracle` only adds the logger and the manifest
write), and the checker calls that same function over edited inputs, so it cannot drift from
a flight. For every spec with `[expectations.ledger]` or `[expectations.world]`:

- each hard pool the seed carries (`funds`, `sciencePool`, `reputation`) has its produced
  value set just past the facet tolerance either side of the expected value, and its seed
  value moved so the expected value crosses (gates `ledger.<pool>:produced` /
  `ledger.<pool>:seed`), plus a `ledger:drop-<pool>` fault;
- each declared manifest amount is moved until the expected value crosses
  (`manifest[i].<facet>`; the reputation curve is non-linear, so the shift is doubled up to
  12 times, PLANNED with `oracle.compute_expected` but decided by the full verifier), and
  each entry with a non-zero amount is removed (`manifest[i]:removed`);
- with `captureCrossCheck = "gate"`, a stock award line no entry explains is appended to
  the log and each captured award's amount is moved past the tolerance
  (`ledger.captureCrossCheck`);
- each `[expectations.world.roster]` `present` name is dropped from the produced roster and
  each `absent` name added (`world.roster.present[<name>]` / `world.roster.absent[<name>]`);
  world vessel resources are reported UNCHECKED (no committed spec declares one);
- faults: a torn analysis file, no careerSave block, `parsed = false`, no seed and a
  missing roster facet must route to INVALID(tooling); an unknown-kind manifest entry must
  red as a dropped expected effect.

A kill counts only on the gate's own facet (a pool edit needs a hard divergence on that
pool, a roster edit one naming that kerbal, a capture edit a hard `unexpected-award`). A
gate is `PROVEN` when every crossing edit is killed (a tolerance has two sides, so a
one-sided compare leaves a survivor), `VACUOUS` when one survives (the reason names the
side, and whether the planned expected value even moved), `UNCHECKED` when no edit could be
built. Edits run over the log with every line the stock-award capture cannot read blanked
(line ordinals kept), but only when that log captures exactly what the full log does.

`--ledger-only` runs just these edits over the newest `--max-tries` results archives that
carry a `<runId>.manifest.json` and a snapshot analysis file, the first whose verifier
passes being the baseline. Collect-logs folders carry no seed and never serve. A full run
(no `--ledger-only`) adds the same edits to a lane whose archive carries them.

Forbidden-token injection (phase 2 PR 3, `lib/mutforbid.py`). Phase 1 never injected a
forbidden line; its evaluator only notices a forbidden pattern one of its required-pattern
edits happens to create. For every pattern in `[expectations.logContracts] forbidden`,
`sample_match` generates a string the regex itself matches (a walk over the parsed regex:
literals, classes, branches, repeats at their minimum, back-references; lookarounds and
anchors are left to a final `re.search`, and up to 12 passes rotate the choices). The line
is injected framed as a KSP log line, then bare at line start, and the real
`hlib.evaluate_expectations` (with the spec's forbidden list) must report THAT pattern
matched. Gates `forbidden[<pattern>]`: `PROVEN` (red on the framed or bare line),
`VACUOUS` (a self-matching line injected both ways stayed green, e.g. `^` without
`(?m)`), `UNCHECKED` (the archived log already matches it, or no self-matching string could
be generated). A heuristic list beside it names patterns carrying a word (four or more
letters, no digits) that appears in no `Source/Parsek/**/*.cs`: a renamed message leaves
its forbidden token unable to fire. It is triage only (a stock part, tech or fixture name
reads the same). `--forbidden-only` runs just this over the newest archived KSP.log that no
forbidden pattern already matches; the other gates need not replay green.

Mission-chain edits (phase 2 PR 3, `lib/mutmission.py`). The mission's verdict is decided
in the mission subprocess and read back by `run.py`. The read (JSON parse plus the `schema`
gate), the driver-stage subkind map and the driver-validity composition (the autopilot
carve-out and the `missionOutcome` row) moved out of `run.py` into `lib/missionverify.py`
unchanged; `run.py` keeps the file read, the log line and the R10 override. Inputs are the
archived run record (`<runId>.json`), the mission result (`<runId>_mission.json`) and the
mission shell module (`missions/<mission>.py`, imported without kRPC). The baseline must
replay green: verdict MISSION-OK, the real `resolve_flight_verdict` reproducing the archived
verdict and reason from the archived rows, `validate_mission_result` clean, the composed
`mission` / `missionOutcome` rows equal to the archived ones, and `hlib.classify_verdict`
PASS. Then:

- each assertion row with its reading removed (`value` None, unmet) goes back through
  `resolve_flight_verdict`, `build_mission_result`, `serialize_mission_result`, the shared
  read, `classify_mission_step`, the composition and `classify_verdict`; the kill is
  INVALID(mission) with the mission reason naming THAT assertion (`mission.assert[<name>]`).
  An unmet mission is a driver-INVALID by design (mission-vs-Parsek orthogonality), so a
  PARSEK-FAIL or a PASS is a survivor;
- the blind replay: the shell's real `evaluate` over the machine's initial state
  (`build_state` on the spec's `missionParams`) with no frames, and with frames whose every
  field reads unread (NaN, "", -1, False). Each archived assertion must be unmet
  (`mission.blind[<name>]`; met with no telemetry is VACUOUS) and the blind outcomes must
  not classify PASS (`mission:blind-verdict`). An evaluator that raises on blind input is
  UNCHECKED (the runner would write MISSION-ERROR, but the row is not attributable);
- each post-mission outcome step (`hlib.post_mission_step_gates`) answered ERROR must
  classify PARSEK-FAIL(mission-outcome), REJECTED INVALID(driver-verdict-mismatch), and
  never answered INVALID(driver-stage) (`missionOutcome[<cmd>#<id>]`);
- faults: a torn result, a bumped `schema` and no `verdict` must classify
  INVALID(tooling-mission); an empty assertion list and a vessel-lost terminal
  INVALID(mission); a phase timeout INVALID(autopilot-flake).

A non-finite float in an assertion's value or detail is written as null
(`AssertionOutcome.to_dict`), and a serializer fault that still escapes falls back to the
minimal result (`serialize_mission_result_failsafe`), so the checker, like the runner, always
has a result to read (todo KXRW-RESULT-NAN-DETAIL).
`--mission-only` runs just these edits over the newest results archives carrying a mission
result; a full run adds them to a lane whose archive carries one. Not reached: a threshold
pushed across its bound inside an evaluator (the telemetry frames are not archived), so the
blind replay proves an assertion reads telemetry, not which side of its bound it compares.

An archive whose ledger inputs or mission result cannot be read (OSError) no longer drops
the lane: its `ledger:inputs` / `mission:inputs` gate reads UNCHECKED with the reason and
the lane's other checks still run.

Not replayed: the C# log validator, the offline recording analyzer, the in-game
`testResults` / batch tally row, the ghost-lifecycle row (`ghostlife`) and render
composition.

## Two-boot lanes: crash and relaunch (`relaunchAfter`)

A lane that must prove what the NEXT start of the game does (lane MRW-4: KSP dies
mid-rewatch, and the next start's main-menu recovery puts the save back) runs KSP twice in
one attempt, on the same install, staged once. The step that ends a boot carries the
step-level key `relaunchAfter`:

```toml
{ cmd = "Rewatch", args = { op = "abandon" }, expect = "OK", relaunchAfter = "exit" },
{ cmd = "LoadGame", args = { save = "${runSave}", name = "persistent", scene = "spacecenter" }, expect = "OK", budget = 300 },
```

- `"exit"`: the step quits the game itself (`FlushAndQuit`, `Rewatch op=abandon`); run.py
  waits up to 120 s for the process to exit, else kills it (`KILLED` scope `relaunch-exit`).
- `"kill"`: any other seam step; run.py kills the process tree right after the answer (a
  crash: no quit path runs).
- The next step must be a `LoadGame` of the staged save (the next boot's handshake);
  `relaunchAfter` is refused on a mission-phase step, the last step, a step that expects
  anything but `OK`, and an `autorun` driver.
- `relaunchOldFile = "<path inside the save folder>"` on the same step (optional): between
  the boots run.py writes a small file there, dated 30 days back (lane MRW-4: a file that is
  not the rewatch's). Never over an existing file; only plain relative paths.
- `relaunchHoldFile = "<path inside the save folder>"` on the same step (optional): run.py
  opens that file with no sharing before it launches the next boot and lets it go once the
  next boot's `LoadGame` has answered (lane MRW-19: another program uses a file of the save).
  That `LoadGame` may expect `REJECTED`. The lock is real on Windows only.
- `relaunchAddSeconds = <seconds>` on the same step (optional): between the boots run.py adds
  that to the clock of the run save's `persistent.sfs` (FLIGHTSTATE's own `UT`) and changes
  nothing else: a save played on while Parsek was not installed (lane MRW-20).

- `holdFile = "<path inside the save folder>"` on ANY seam step, one-boot lanes included
  (optional): run.py opens that file with no sharing before it writes the step's command and
  lets it go once the step has answered (lane QL-20: another program uses a recording's file
  during a save, and during a load). The path may name a captured handle, for example
  `Parsek/Recordings/${act.bg0rec}.prec`. A file that cannot be opened is a warning in the
  harness log (`file NOT held`), so the lane must require the game's own line about it.

Between the boots run.py moves `KSP.log` / `Player.log` aside (`KSP.boot1.log`), launches
again exactly as the first time (same env, args, launch spacing, window handling) and
stages nothing: the save, the channel files and `GameData/Parsek/PluginData/` stay as
boot 1 left them. It works the same under `run.py --lease`, the slot lock and `--slot`
(the attempt's lock covers every boot). After the drive the boots' logs are stitched into
one `KSP.log` / `Player.log`, with `[harness] ---- relaunch: boot 2 of this attempt starts
here ----` between them, so a logContract reads both boots and can order them by that
line. The result record carries `kspExit.boots` and `kspExit.relaunches`. The C# log
validator reads only the latest session (the last boot's), so its recording rules follow
the last boot's steps. Staging every lane removes any set-aside boot log and the
instance's rewatch return points, so a lane killed between its boots leaves nothing for
the next. Contract: `docs/dev/design-autotest-harness-core.md` -> "Two-boot lanes (the
relaunch)"; smoke legs `test_run_smoke.TwoBootSmokeTests` (fake modes `pass` and
`rewatch-abandon-hang`), pure cells `test_hlib.RelaunchStepTests`.

## Watch lanes: looping a mission for the owner to watch (`run.py --hold`)

A watch lane sets up a looped mission and puts the camera on it: a liftoff, a landing
near a base, an approach and docking, or a transfer between bodies in map view. Flown
unattended it is an ordinary light `operator` lane (setup, one screenshot, plus a
map-geometry dump in map view, FlushAndQuit; the TP picture lanes' expectations). Flown
with `--hold` it is ATTENDED: the harness runs the setup steps, stops before
`FlushAndQuit` (or before the step `[watch] holdBefore = "<label>"` names), and keeps KSP
open until the owner closes it; then it collects logs and writes an `OBSERVED` result,
never `PASS`. Contract: `docs/dev/design-autotest-harness-core.md` -> "Attended hold
mode (watch lanes)"; pure decisions in `lib/watchlane.py`.

```
python run.py --id WL-2-landing-mun --hold                    # a committed lane
python run.py --spec scenarios/local/WL-mine-duna.toml --hold  # an operator-local lane
```

What a hold does and does not do:

- It takes the machine lock like any run and heartbeats it while held (and refuses
  `--slot`: a hold needs the owner at the screen). It flies ONE scenario, once.
- No run budget and no budget kill. A setup step that misses its `expect` or gets no
  reply in its step wait starts the hold early (subkind `setup-incomplete`) instead of
  killing the game. The boot-stall watchdog still applies.
- The hold ends when KSP exits, when the stop request is dropped (`tools/tier_runner.py
  --stop`, or create `results/stop-request`; the harness closes KSP), or after
  `--hold-max-minutes` (default 240, 0 = none).
- The result (`results/<runId>.json`) carries `mode = "hold"` and a `hold` block. It is
  not archived, not appended to the run index, and every coverage / flake / duration /
  lane-health reader drops it (`hlib.is_hold_result`). The screenshots and KSP.log land
  in `results/<runId>_shots/` and collect-logs runs, as on any non-PASS run.

**The committed lanes** (each one scene, on a committed fixture):

| Lane | Scene | Host | View |
|---|---|---|---|
| `WL-1-liftoff-kerbin` | liftoff | `refly-a-recorded` (the Flea on the pad is the camera's vessel) | watch camera from 5 s after the launch |
| `WL-2-landing-mun` | landing | `mun-landing-recorded` (the real landed Kerbal X is the camera's vessel) | watch camera from 60 s before touchdown |
| `WL-4-transfer-duna` | transfer | `duna-park-recorded` | map view framed on the Sun at the re-aimed transfer's mid-coast |

**Making one** (`tools/make_watch_lane.py`, pure half `lib/watchlane.py`):

```
python tools/make_watch_lane.py --save fixtures/local-saves/mycareer --list
python tools/make_watch_lane.py --save fixtures/local-saves/mycareer --tree "name:Duna Express"     --scene transfer --id WL-mine-duna --map-focus Sun --map-distance 5e10
```

`--tree` takes a tree id or a handle resolved against the save: `first`, `latest`
(committed order) or `name:<mission name>` (the Missions-tab name, case-insensitive);
the spec pins the resolved id and keeps the handle in `[watch] treeHandle`. The seam
verbs `MissionConfig`, `StartLoopPlayback` and `EnterWatchMode` accept the same handles
live, so a hand-written spec may say `tree = "latest"`. `--scene` picks the view
preamble: `liftoff` / `landing` / `docking` put the flight camera on the ghost in watch
mode (the ghost must be on the active vessel's body and within 300 km of it, so pick
the vessel with `--focus-pid`), `transfer` opens the map and frames `--map-focus` from
`--map-distance` metres (`--map-pitch`, default 60). Without `--at` the lane rides
from 15 s before the mission's next launch to the launch at 1x and watches from
there; with `--at UT` it jumps there first. To find a UT, fly the lane once without `--at` and read
the `startloopplayback` payload (`relaunchUt`) and the `missionconfig applied:` line
(`phaseAnchorUt`, `spanStartUt`, `loiterCuts`) in its KSP.log: for a loop with no loiter
cut, live UT = phaseAnchorUt + (recorded UT - spanStartUt). A lane on a committed
fixture is written to `scenarios/` (regenerate it with the command its header records;
`test_watchlane` reds a hand edit), one on a local fixture to the gitignored
`scenarios/local/`.

**How to ask for a watch lane.** Tell the agent the save, the mission and the moment:
"make a watch lane of `Duna Express` in my career save `Vlad Career`, I want to see the
landing at the base". The agent stages the save (`tools/stage_local_fixture.py --from
"<KSP>/saves/Vlad Career" --as vlad-career`), lists its trees (`make_watch_lane.py
--list`), generates the lane with `--tree "name:Duna Express" --scene landing` and the
camera vessel (`--focus-pid`, the base), flies it once unattended to read the instant
off the log, regenerates it with `--at`, and then asks you to sit at the screen before it
runs `run.py --spec ... --hold`. You close KSP when you have seen enough; the result says
`OBSERVED` and nothing counts it.

**Agent checklist for a hold** (learned on the first owner-watched holds, 2026-11-26):

- Fly the lane unattended once first (no `--hold`) and look at its screenshot: a hold that
  fails in setup wastes the owner's time at the screen.
- Hand over well before the moment: `--at` at least two to three minutes ahead of the event.
  The game runs at 1x from the hand-over, and a 64 s lead meant the dock was over before the
  owner looked.
- Tell the owner the instant the harness log prints `[Hold] HOLDING` (and push a
  notification): say what the camera is on and when the event happens.
- Check the camera target is the vessel the owner means (the screenshot header reads
  `Watching: <name> (<distance>)`); a watch ends when its recordings end and drops back to the
  active vessel, which reads as "the camera lost the anchor".
- A loop replays a mission at a later time. A ghost recorded next to a real vessel (a station,
  a base) meets it only if that stretch was recorded relative to it; an absolute approach plays
  far from where the vessel is by then (the withdrawn WL-3: 208 km).
- Take the machine only through the lock and say so to the sessions that are queued; send
  "done" when the hold ends. Never provision under another session's run.
- File what the owner sees as a todo entry with the log lines and the run id; a hold result
  lives only in the worktree's `results/`, so copy the run folder to
  `<umbrella>/logs/flights/<label>/` before the worktree goes.

## Fixture saves and the shared craft library

`fixtures/saves/<name>/` holds committed KSP save templates; `run.py::stage_fixture`
copies one verbatim into the provisioned instance's `saves/` for each run. Their
contents and the pinned career constants are documented in
`fixtures/saves/README.md`.

A craft flown by two or more of those fixtures is committed ONCE under
`fixtures/ships/` and overlaid into the staged save's `Ships/VAB/` at stage time,
per `fixtures/shared-ships.toml`. That directory is what kRPC's
`SpaceCenter.launch_vessel("VAB", <name>, ...)` resolves
`<save>/Ships/VAB/<name>.craft` against, so the craft has to BE there at run time -
it just no longer has to be there in git. Committing a physical copy per save cost
180,799 duplicated lines across 27 files (twelve byte-identical `Kerbal X.craft`),
and made every copy an independent drift risk: `build_dd1_craft.py` had grown a
three-path gate purely to chase its own copies.

Three rules when adding or harvesting a fixture:

- **Needs a shared craft?** Add the save's row to `shared-ships.toml`. Do NOT copy
  the `.craft` into the fixture - `SharedShipsManifestTests` (in `lib/test_hlib.py`)
  hashes the whole fixture tree and reds on any file byte-identical to a library
  craft, including one that was renamed.
- **Craft used by exactly one fixture?** It stays physically in that fixture and is
  NOT listed (`gloops-airshow/Ships/VAB/Auto-Saved Ship.craft` is the only one
  today). The same test reds a library craft that drops to one consumer.
- **Adds or changes a `.prec`?** The xUnit `TrajectoryCodecFixtureIdentityTests` pins every
  committed trajectory sidecar under `fixtures/` (and `Source/Parsek.Tests/Fixtures/`) in
  `Source/Parsek.Tests/Fixtures/TrajectoryCodecIdentity/manifest.tsv` and reds on a new,
  removed or changed one. Regenerate the manifest in the same commit:
  `PARSEK_WRITE_CODEC_MANIFEST=1 scripts/cloud-test.sh -method
  "Parsek.Tests.TrajectoryCodecFixtureIdentityTests.RegenerateManifest"` (Windows: the same
  variable with `dotnet test --filter`); the row diff names exactly the harvested files.

### The race shared folder (`[fixture.race]`)

A multiplayer race lane exchanges files with its rival through one shared
folder. The spec declares it, and the staged folder is the only one a race verb
may name:

```toml
[fixture.race]
sharedFolder = "empty"                  # or "fixtures/race/<name>", "handover", "pair" or "pair-synced"
endDate = "now"                         # optional: "now", "now+300" or a UTC time, 2099-12-31T00:00:00Z
```

`endDate` writes the game's end date into the staged folder's `race.cfg` and the staged save's own
copy (`run._stage_race_end`), which must be the same: the creator's game puts its copy back over
another one. `"now"` is the time of the staging, or the date the folder already has when that is past,
so every lane of a chain after the end has one date. `"now+<seconds>"` (10 to 9999) is that long after the
staging, about a minute and a half before the first step runs: the end passes while the lane plays (RACE-41). No player can move the date of a real game; the
harness does, so that no lane waits for one. Not with `"empty"` or a pair's folder.

`"pair"` is for a paired lane only (see "Paired lanes" under "Parallel runs"):
`${raceShared}` is then the pair's one folder `<umbrella>/automation/rs/<run>/<group>/`,
which the parallel runner wiped at dispatch; staging only checks it is that exact
path with no link on the way (`run._pair_shared_root`) and never wipes it, and
the rest of this section's staging rules do not apply.

- `"empty"` stages an empty folder; `"fixtures/race/<name>"` copies the committed
  folder `harness/fixtures/race/<name>/` in (a bare name of letters, digits, `-`
  and `_`; no `..`, no backslash, no absolute path, no nesting). An unknown name
  is refused by the validator (`hlib.validate_race_fixture`, called from
  `validate_spec` with the committed set `run.list_race_fixtures()`). The folders,
  what is in each and how they are written again: `fixtures/race/README.md`.
- `"handover"` copies the folder another lane of a campaign left ("Campaign chains", `raceFrom`),
  which only `run.py --race-from` names, so such a lane flies only through the campaign runner;
  by hand it ends `INVALID(staging)` before the game starts, and so does any other race lane
  that is given a folder.
- The placeholder `${raceShared}` is substituted as a WHOLE seam-step arg value
  with the absolute path of `<instance>/rs/0` (`hlib.race_shared_dir`). It is
  short on purpose (Windows path length), inside the target instance (the
  ownership boundary above), and per instance, so every install slot has its own
  and two parallel lanes never share one. The folder arg of a race verb
  (`hlib.RACE_FOLDER_ARG_BY_VERB`: `RaceSetup folder=`, `RaceCommand path=`)
  accepts only `${raceShared}`; the token needs the block, and a mission param
  may not carry it (only seam step args are substituted).
- `stage_fixture` (step 2d, after the save template) wipes the whole
  `<instance>/rs/` and stages `rs/0` for EVERY race lane, so no lane reads an
  earlier lane's folder. It validates and locates the fixture before it wipes,
  refuses a target outside the instance or inside `harness/fixtures/`, refuses
  to delete through a link or junction, uses extended-length paths on Windows,
  and logs one `[Stage] race shared folder staged path=... from=... files=N
  bytes=M wiped-prior=...` line. A spec without the block never touches `rs/`.
- What KSP left in the folder is snapshotted at KSP exit: see "The race
  shared-folder snapshot" under the produced-save snapshot section.

#### The race overlay (`[fixture.raceOverlay]`, multiplayer T-48)

A campaign fixture carries no race. This block turns the STAGED copy of one into a
player's race save, so one fixture serves single player and every seat of a race:

```toml
[fixture.raceOverlay]
from = "fixtures/race-overlay/<name>"
slot = 0                                # the seat, 0 to 3
player = { id = "p_<32 hex digits>", name = "Cora", look = 2 }   # optional: a seat with no folder
```

- `player` makes the seat from the overlay's first one: the same race and settings, another player,
  seat and suit colour. Staging also writes that player's `player.cfg` into the shared folder, as the
  join in the game does. Refused for a seat that has a folder and for a player the shared folder has.
- `stage_fixture` (step 3c, after the injector and the save patches) adds the one
  `SCENARIO` node of `<name>/slot<N>/race-scenario.cfg` after the save's last scenario
  and copies `<name>/slot<N>/Race/` to `<save>/Parsek/Race/`. Every other line and file
  of the save stays as it was, and neither the template nor the overlay is written.
- The block needs `[fixture.race]`. Any lane with `[fixture.race]` whose staged save has a
  `Parsek/Race/local.cfg` gets the absolute path of its own `rs/0` over the
  `${raceShared}` token there, so a save harvested with `--race-folder` needs no overlay.
- Refused before the game starts (`INVALID(staging)`): a missing overlay or seat, a link
  in it, a node of another seat or another name, a `local.cfg` without the token or, in a
  race save staged without an overlay, one that names any other folder, and a template that
  already is a race save.
- A chained stage (see "Campaign chains") starts from the race save the previous stage
  wrote: the overlay is not laid again, and that save must be the declared seat's.

Code: `harness/lib/raceoverlay.py` (pure), `run.stage_race_overlay`. Layout and rules of
the overlay files: `fixtures/race-overlay/README.md`.

#### Harvesting a race fixture (`--race-folder`, multiplayer T-59)

A flown race lane's folder becomes a committed race fixture through the same
harvest tool as its save, with one flag pair:

```bash
python tools/harvest_bdock_station.py --save-dir results/<runId>_save \
    --target-name <save-fixture> --keep-parsek \
    --race-folder results/<runId>_race --race-name <name>
```

- The folder is copied to `fixtures/race/<name>/`, the folder a spec stages with
  `sharedFolder = "fixtures/race/<name>"`. A flown player folder is design 15.10's
  recorded opponent.
- Refused even with `--force`, before anything is written: a `--race-folder`
  that is not a `*_race` folder strictly inside `harness/results/` (resolved
  through every symlink; a `..` component is refused however it resolves, so is
  an absolute path elsewhere), a link anywhere inside the folder, a folder that
  cannot be listed whole (`raceparse.walk_folder`), and a `--race-name` that
  `hlib.is_race_fixture_path` would not accept. The two flags go together.
- Refused unless `--force`: a folder that differs from its
  `results/<runId>_race.listing.txt` (a file gone, added or changed since the
  run), a missing listing, and a break of the shared-folder grammar (design 4.1,
  read with `raceparse.collect_rival_ids`): a file that is neither `race.cfg` nor
  under `players/<id>/`, a payload name with no content hash, a player with no
  `player.cfg`, no player at all. Safe-write leftovers (`.tmp`, `.bak.<guid>`)
  are skipped and logged. The copy is file by file and checked byte for byte.
- Refused unless `--force` too: what a player shared does not hold together
  (`race_chain_facets`, over the structure facets of the raceParse row): a broken
  chain, a standing the game refuses, a named file that is missing or has other
  bytes, a player folder whose name is no player id. Gaps and a newest standing that
  is not whole are normal in a shared folder and only logged (`race folder chain:`).
- The save half prunes the rival cache `Parsek/Race/rivals/` from EVERY
  `--keep-parsek` harvest, with or without the flag (see "What a fixture must NOT
  carry"); the rest of `Parsek/Race/` (`local.cfg`, `race.cfg`, `own/`) is kept,
  with `local.cfg`'s `sharedFolderPath` reset to `${raceShared}` (the flying PC's
  path never reaches the repository) and its `saveFolder` dropped (a staged copy
  that kept it would read as the copy of another save and share nothing).
- Committing a race fixture adds `.prec` payload under `harness/fixtures/`, which
  `TrajectoryCodecFixtureIdentityTests` pins: regenerate its manifest in the same
  commit (`PARSEK_WRITE_CODEC_MANIFEST=1` on its `RegenerateManifest` fact).

#### The harness-side folder step (`harness = "raceFolder"`)

A race lane changes the shared folder between two seam steps the way a rival's
sync client or a tampering player would, with a driver step that run.py runs
itself and never writes to the command channel (multiplayer T-06):

```toml
{ harness = "raceFolder", args = { op = "replace", from = "fixtures/race/holder-gen2" } }
{ harness = "raceFolder", args = { op = "replace", from = "fixtures/race/holder-gen2", path = "players/p2" } }
{ harness = "raceFolder", args = { op = "edit", path = "players/p1/standing.cfg" } }
{ harness = "raceFolder", args = { op = "delete", path = "players/p1/payload" } }
```

- `replace` without `path` makes the whole folder a copy of the committed
  fixture; with `path` it makes that entry (file or folder) a copy of the
  fixture's entry at the same relative path. `edit` appends
  `hlib.RACE_FOLDER_EDIT_BYTES` (a ConfigNode comment line) to an existing
  file, so its bytes change while it still parses. `delete` removes an existing
  file or folder.
- `path` is relative to `${raceShared}`: forward slashes, plain segments, no
  empty, `.` or `..` segment, nothing absolute, no colon or backslash, no
  Windows device name (`hlib.race_folder_path_problem`). A whole segment of
  `path` may be `${<label>.<field>}` of an earlier seam step, because a player's
  id is new in every run: `path = "players/${me.playerId}/payload"` after a
  `RaceCommand action=status` step labelled `me`. run.py puts the value in and
  checks the path again. No other arg takes a token. The step takes only `harness` and `args`, needs
  the `[fixture.race]` block, and must sit after the boot and before a later
  seam step (never after `FlushAndQuit`); validate_spec refuses anything else
  before a boot.
- At run time `run.apply_race_folder_step` re-checks the args, then refuses a
  shared folder that is not the plain `<instance>/rs/0`, and a target or
  fixture entry whose path passes through a link or junction or holds one. A
  refused or failed step is the harness's fault: the drive stops with the
  cleanup tail only and the attempt reads `INVALID(harness-step)`, terminal,
  never PARSEK-FAIL.
- A harness step runs only while every step driven before it is met (the
  mission and every seam step; `hlib.harness_step_skip_reason`). After an unmet
  step that did not stop the drive (a post-mission ERROR on a MISSION-OK run,
  which reds `PARSEK-FAIL(mission-outcome)` or `PARSEK-FAIL(unmet-step)`) it is
  skipped and the drive goes on, so that step keeps its own verdict: a harness
  step premised on its work (a delete of a file it should have written) cannot
  turn the Parsek fault into `INVALID(harness-step)`, and skipping it cannot
  turn the red run green.
- Each step logs one `[Drive] harness step=<i> id=<id> raceFolder op=... from=...
  path=... result=done files=N bytes=M` line (or `... REFUSED: <why> ->
  INVALID(harness-step)`, or `... SKIPPED (skipped: the earlier step <id> ...)`),
  and the result JSON carries `driver.harnessSteps` (id, op, from, path, met,
  reason, files, bytes, and `skipped: true` on a skipped step) outside
  `driver.steps`.
- The second harness step kind is `barrier` (`{ harness = "barrier", args = {
  name, timeout } }`), the rendezvous of a paired lane; it needs a `[pair]`
  block, and a lost partner reads `INVALID(partner-lost)`, not
  `INVALID(harness-step)`. See "Paired lanes" under "Parallel runs".
- The third kind is `raceSave` (multiplayer T-43), which spoils one of the lane's own
  race saves while the game is at the main menu, so that the Continue page meets it:
  `{ harness = "raceSave", args = { op = "lose", save = "${runSave} - Sam" } }`
  removes `race.cfg` and `local.cfg` from the save's `Parsek/Race/` (the player's own
  join record stays), and `op = "newer"` gives a save without a race a mark only a
  newer Parsek reads. `save` is `${runSave}` or an entry of `snapshotSaves`. The rules
  above hold for it, and its result row carries `op` and `save`.
  `op = "unchanged"` only looks (RACE-16, RACE-17): after a load the game refused, the
  run save's race mark and the files under its `Parsek/` must still be what
  `[fixture.raceOverlay]` laid there; the rest of `persistent.sfs` is stock's, whose Load
  button writes it first. It needs that block and a template without Parsek data. A changed
  save reads `INVALID(harness-step)` too, with `the game changed <file>` as the reason:
  that one is Parsek's fault, not the harness's.
  `op = "single"` takes that overlay out of the run save again, so that a lane whose first
  load is refused has a game to go on from.
  `newer` and `single` also change the last digit of `persistentTimestamp`: KSPCommunityFixes
  loads the last save the game wrote from memory while `persistent.sfs` still has that line, so
  without it the edit is never read. A new step that edits that file goes through
  `raceoverlay.with_other_timestamp`.
  `op = "craft"` copies the run save's own craft into a save that `RaceSetup` made, which
  comes with none, before a `GoToEditor craft=` there (RACE-29).
- The fourth kind is `folderSync`, the sync client of a pair whose halves have a folder each
  (`sharedFolder = "pair-synced"`): "A folder each, and a sync client between them" under "Paired lanes".

### Operator-local fixture saves (`fixtures/local-saves/`)

One lane family needs the opposite of a committed fixture. Every save under
`fixtures/saves/` is small, synthetic and SHAPED - a clean-slate career, a pad
craft, a harvested recorded tree - which is right for a lane that asserts a
mechanism. The GUI census asserts nothing about a mechanism: it opens every
Parsek window and photographs it, and what it needs from a host is DENSITY. A
Missions window with missions in it, a Recordings table with rows, a Career State
window with contracts, a Kerbals roster with kerbals, a Logistics window with
routes. A window with nothing in it photographs as an empty box, which tells a
reviewer nothing.

The only save like that is the operator's own long-lived career. It cannot be
committed (tens of megabytes, and it is a personal save) and it cannot be
synthesised - the point IS the accumulated content, not a shape a builder script
could mint. So a spec may name a template under the SEPARATE prefix
`fixtures/local-saves/<leaf>`, which the operator fills from a save he already
has:

```
python tools/stage_local_fixture.py --from "<KSP>/saves/c1" --as c1-gui --no-quicksaves
python tools/stage_local_fixture.py --list
python tools/stage_local_fixture.py --as c1-gui --remove
```

The copy is verbatim by default (`persistent.sfs`, `persistent.loadmeta`, every
`Parsek/<dir>` sidecar tree, `Ships/`, `AddOns/`); `--no-quicksaves` drops the
save's own quicksave / backup `.sfs` files - keeping `persistent.sfs` and
everything under `Parsek/`, `RewindPoints/*.sfs` included - which on a long
career is usually most of the bytes and none of the content a census reads. The
leaf is also the RUN SAVE NAME inside the instance, so it follows the same
filename-safe rule `validate_spec` applies to `runSaveName`.

Three properties hold with the fixture ABSENT, which is every machine but the
operator's:

- Every committed suite stays green. `hlib.is_local_fixture_template` classifies
  such a template from its PATH, not from a hand-maintained spec-id list, and the
  per-spec cells that read a template off disk skip a local lane with a stated
  reason.
- A run that tries to fly one is refused PRE-BOOT as `INVALID(staging)` with the
  staging command in the error (`hlib.local_fixture_hint`), not with a bare
  "directory missing".
- The prefix is deliberately NOT under `fixtures/saves/`. That is the deciding
  reason rather than tidiness: `test_saveparse.
  test_fixture_set_is_exactly_the_committed_set` lists the DIRECTORIES under
  `fixtures/saves/` and compares them to a pinned set, so a staged local fixture
  there would red that cell on the one machine that can actually fly the lane -
  green for everyone who cannot, red for the operator.

A local-fixture lane is `tier = "operator"` (run on request; on any other machine
it cannot run at all) and may assert that a window DREW, never WHAT it drew: the
host is unreproducible by construction, so every gating expectation -
`recordings.count`, `saveParse` blocks, the ledger oracle - belongs on a
committed fixture. Full rationale: `fixtures/local-saves/README.md`.

Two consequences worth knowing BEFORE asking for such a lane:

- **`--tier operator` reds without the fixture.** The two GUI-census lanes live
  in that tier, and an unstaged local template is a TERMINAL
  `INVALID(staging)` - it does not retry, and it is not an admission-drift
  shape, so `tier_runner.py` classifies the whole invocation RED rather than
  NEEDS-PROVISION. Stage the fixture first, or run the specs you want by
  `--id`. See "Running a tier on request" above.
- **The images are NOT permanent.** A census's product lands in
  `results/<runId>_shots/`, which is the one artifact directory the retention
  pass bounds (`hlib.select_shots_dirs_to_prune`: newest 40 dirs / 2 GiB, and a
  20-PNG census is not small). A run whose pictures are worth keeping must be
  COPIED OUT of `results/` - the per-run `_contact.html` / `index.html` survive
  pruning, but they then point at images that are gone.

### Flights on a local fixture are kept slim

A lane on an operator-local fixture stages the owner's whole career (429 MB, 5871 files) and
changes a few MB of it, so `run.py` keeps only those (`lib/slimrun.py`). It applies to every
lane whose `fixture.saveTemplate` is under `fixtures/local-saves/`, after the verifier chain
has read the full files, on a private copy as well as in place; no other lane and no verdict
changes. `PARSEK_HARNESS_KEEP_FULL=1` keeps everything as for any other lane.

| | PASS | not PASS |
| --- | --- | --- |
| produced save, changed files only | `results/<runId>_save/` | `logs/<stamp>_<lane>/saves/<name>/` (outlives the worktree and the retention pass); no `_save` |
| `KSP.log.gz` | results archive; not archived: `results/<runId>_shots/` | results archive; not archived: `logs/<stamp>_<lane>/` |
| `Player.log.gz`, test results, ModuleManager logs, git state | - | `logs/<stamp>_<lane>/` |
| pictures and dumps | `results/<runId>_shots/` | `results/<runId>_shots/` |

- **The save.** A file is left out only when the template holds the same content (sha256 over
  both, never size and time), under its own path or another one: Parsek moves recordings into
  `_quarantine`. `persistent.sfs` is always kept. `slim-save.json` beside the kept files names
  the template and lists every file left out with size and hash. The template is only read,
  never linked to. A file that cannot be compared or read makes the run keep the whole save.
- **Put it together again** before giving it to the analyzer, a harvest tool or KSP, since a
  slim save read as it is looks like one that lost its recordings:

  ```
  python tools/rebuild_local_save.py <folder with slim-save.json> --out <new folder> [--template DIR]
  ```

  It checks every file against its hash and writes nothing when one is missing or changed. So
  the template must still be there: staging the leaf again or removing the worktree takes the
  unchanged files away, and then `--template` has to name another folder that holds them (the
  save it was staged from, another worktree's copy).
- **The log.** Kept whole up to 2 GiB of text (then head and tail). Where a `KSP.log` would have
  been, `KSP.log.where.txt` names the kept file in its first line; `slimrun.resolve_log(path)`
  follows it and `slimrun.read_log_text` reads it, as the contact sheet, `gui_mirror.py`,
  `flight_efficiency.py` and `ledger_audit.py` do. The run's own copy is deleted only when the
  archive holds the same bytes and the pointer is written. With the archive off or failed, and
  for a `--hold` run, which is never archived, the log stays with the run, and only a PASS then
  has it where the retention pass can take it.
- `tools/mutation_check.py` reads neither: it needs a run kept in full.
- Measured on `2026-12-27_1556_CLG-1-career-mun-landing-loop-and-rewatch` (15 minutes): a
  run that did not pass keeps 61 MB (1.55 GB before), a PASS 37 MB (0.6 GB before).

### Stock copies of an operator-local mission (`tools/build_stock_landing_copy.py`)

A local fixture never leaves the operator's PC. When a lane needs one of HIS
missions on every machine (the W1 landings plan: "Eve 3 - PL", "Duna 3 - PL" from
his Steam install), the builder cuts a committable STOCK copy out of it: the
committed stock template's `persistent.sfs` (default `fixtures/saves/fresh-sandbox`:
GAME header, roster, scenarios, no vessel) with a ParsekScenario node holding ONE
committed tree, its MISSION row, the supersede rows and folders inside that tree,
and that tree's sidecars (`.prec`, `_vessel.craft`, `_ghost.craft`) and nothing
else: no other tree or vessel, no ledger or `GameState/`, no rewind point, crew
reservation, vessel-name decision or log. On the operator's PC:

```
python tools/stage_local_fixture.py --from "<Steam KSP>/saves/<save>" --as eve3-pl --no-quicksaves
python tools/build_stock_landing_copy.py --from eve3-pl --mission "Eve 3 - PL" --as eve3-landing-stock
python tools/build_stock_landing_copy.py --as eve3-landing-stock --check
```

It refuses, listing every reason at once and writing nothing: a selector naming no
committed tree or more than one; a tree with no or several MISSION rows or a
`foreignDockLink`; a value naming another tree's recording; a non-stock body; a
part name not in the stock part list with no `--map-part OLD=NEW` (a map target
must be stock too; a `--keep-string` never waves a part through); a crew name the
template roster lacks with no `--map-crew OLD=NEW` onto a roster kerbal (crew names
come from the template only, as in `build_duna_one_recorded.py`); a non-Squad flag;
a sidecar whose bytes match neither the hash the save names nor a `_versions/`
copy, a missing `.prec`, an unknown sidecar layout; any `.prec` string-table entry
it cannot classify as a stock body, a stock part, a tree recording id, a roster
kerbal, a stock flag or `unknown` (a vessel or site name the operator wants kept is
passed with `--keep-string`, a rename with `--map-value OLD=NEW`); a template that
carries a vessel. It changes only: non-stock `MODULE` nodes of every snapshot PART
and non-stock `VESSELMODULES` children are dropped; mapped values are rewritten
(tree, snapshots, `.prec` string table, `part=<name> pid=<n>` details); `rewindSave
= parsek_rw_*` and BRANCH_POINT `rewindPointId` are cleared; a re-encoded
sidecar's hash key follows its new bytes; Title / Description and the UT. Binary
sidecars are decoded (PSN0 snapshots; PSK0 `.prec` layouts 1 and 2, of which only
the string table is rewritten) and re-encoded with zlib level 9, so the same input
gives the same bytes; a sidecar that needs no edit is copied byte for byte.

Where "stock" comes from: part names from the committed generated
`docs/dev/research/stock-tech-tree-part-unlocks.md` (read from the Squad and
SquadExpansion part configs by `tools/list_tech_unlocks.py`; the ksp-refs clone
carries no part configs), or straight from a `--gamedata <KSP>/GameData` the
builder scans the same way; PartModule / VesselModule names from the lists in
`lib/stocklandingcopy.py`, derived from KSP 1.12.5's Assembly-CSharp.dll
(`--print-stock-modules <dll>` re-derives them with ikdasm and prints any
difference; the matching cell in `lib/test_stocklandingcopy.py` runs only with
`PARSEK_SLC_DERIVE_MODULES=1`, about 30 s).

A session never commits an output (the source is only on the operator's PC).
Committing one means adding its name to `test_saveparse`'s pinned fixture set and
an entry to `fixtures/saves/README.md` in the same commit.

### Flights nobody recorded (`injectedRecordings = "forged-NAME"`)

A preset of this family writes a computed flight into the host save, so a shape no save holds can be looped, run as a
route and looked at. `forged-NAME` is the flight NAME of `Source/Parsek.Tests/LoopRules/ForgedFlights.cs` (stock
bodies), or one of `RetouchedFlights.cs`, whose record holds one thing more than the forge writes (a flight for a lane alone,
in no matrix), or `HomeFromMinmus.cs` (a player's flight rebuilt from its orbits); `forged-opm-NAME` one of `OuterPlanetsFlights.cs`, for `instanceProfile = "modded-planets"` only;
`forged-mpe-NAME` one of `MinorPlanetsFlights.cs`, for `instanceProfile = "modded-minor-planets"` only;
`forged-x25-NAME` one of `ForgedFlights.cs` again, computed with the stock planets 2.5 times larger
(`RescaledFlights.cs`), for `instanceProfile = "modded-rescale"` only; `forged-jnsq-NAME` one of the same or one
of `RescaledFlights.cs` itself, in JNSQ's planets, for `instanceProfile = "modded-jnsq"` only. A new entry
in any list is a preset by its name alone: no table here, in `hlib` or in `inject-recordings.ps1` names flights.

- What the save gets: the tree, its sidecars and its mission entry (loop off), written by the product; the clock 100 s
  past the flight's end; and each station the flight docks at as a live vessel, `Forged Station A` (pid 2710512000) and
  `B` (2710513000), or the letters the flight gives them, with a tank of 660 of 720 LiquidFuel, on the recorded orbit. The host's own vessels stay; it may have none. A save
  names a station's body by its number in the running game, for the Outer Planets Mod `OuterPlanetsTable.GameNumber`; a
  lane with a station at a body of the mod needs that body's `index=` pinned in FFL-4.
- Ids are made from the flight's own definition, so a spec names its tree outright: `tree = "<id>"`. `ForgedSaveTests`
  prints the right one when a changed definition moves it, and reads every injected save back.
- The tree reads sealed: `RouteCommand action=create` needs no `SealSlot`.
- Host: a sandbox save with a craft on the pad and no recordings (`pad-runway-pair`; `gloops-airshow` on
  `modded-planets`). The committed lanes are the `FFL-*` specs, and their steps are flown headless by `ReplayLaneSpecTests`
  (loops, found by themselves) and `RouteTimelineLaneTests` (routes: add a new one to the list there).
- A flight round the Outer Planets is computed from `OuterPlanetsTable`. FFL-4 holds that table to the running game;
  a lane that flies to a body FFL-4 does not read adds the body's line (a test says which are missing). OPM-10 does the
  same for the bodies of Minor Planets Expansion (`MinorPlanetsTable`), on its own install.

### Per-spec live endpoint state (`[[fixture.liveState]]`)

One fixture, many endpoint states. A SUPPLY ROUTE replays a recorded run against
the CURRENT LIVE ENDPOINTS, so most of what a dispatch lane measures is decided by
two numbers that live in `FLIGHTSTATE` and nowhere else: what the source holds at
the crossing, and how much headroom the destination has. Authoring the origin-empty,
origin-partial, cargo-missing, destination-full, destination-partial and
destination-empty edges as separate FIXTURES would mean one full save tree per
variant (a `persistent.sfs` plus ~39 sidecars) whose Parsek payload is
byte-identical to its siblings and whose only difference is a single `amount =`
line - N re-harvests to maintain and N shapes in `RECORDED_FIXTURES` that can drift
apart without anything noticing.

A spec declares the state it wants instead:

```toml
[fixture]
saveTemplate       = "fixtures/saves/rover-relay-c-recorded"
injectedRecordings = "none"

[[fixture.liveState]]
pid       = 90564594                 # rover B, the pickup source
resources = { LiquidFuel = 0 }       # drain the tank
inventory = "clear"                  # and empty both containers
```

* `pid` - a `FLIGHTSTATE` `persistentId`. Exactly one vessel must carry it.
* `resources` - resource name -> amount. Exactly one matching `RESOURCE` node must
  exist on that vessel (a multi-tank vessel is REFUSED rather than guessed at: "100"
  would mean two different things and the tokens derived from it would be
  underivable). An amount above `maxAmount` is a SPEC ERROR and aborts; it is never
  clamped, because a silent cap makes every derived token wrong while the run stays
  green. The words `"full"` and `"empty"` in place of a number write EVERY tank of that
  resource (to its own `maxAmount`, or 0), so they also serve a multi-tank vessel
  (IR-6b's two stations).
* `partResources` - the per-tank form for a vessel carrying a resource in more than
  one tank: an array of `{ part = "<PART name>", resources = { <Resource> = <amount> } }`.
  `part` is the PART node's `name =` exactly as the save writes it (dot form) and must
  match exactly ONE part on the vessel; each resource must match exactly one RESOURCE
  node in that part, under the same `maxAmount` / negative refusals. The same part
  twice in one entry, or a resource named both here and in `resources`, is refused as
  ambiguous. Each write adds `<part>/<Resource> <before>-><after>` to the note's
  `resources=[...]` list. Exclusive with `remove = true`.
* `addTanks = [{ part = "<PART name>", resource = "<Resource>", amount = N, maxAmount = M }]` -
  give one part a RESOURCE node it does not have, for a vessel whose recorded craft has no
  tank for what the lane needs it to hold. The part is matched as in `partResources`; a part
  that already has the resource, or an amount above `maxAmount`, is refused. The note gains
  `<part>/<Resource> none-><amount>`. Exclusive with `remove = true`. LSD-7 uses it so Station A
  can pay the ship's circling fuel.
* `inventory` - `keep` (the default; omit the key), `clear` (empty every
  `ModuleInventoryPart` and drop its `inventory` CSV key, the shape KSP itself
  writes), or `restore-dock-endpoint:<windowIndex>` (restore from that route
  window's own `DOCK_ENDPOINT_INVENTORY` snapshot - the fixture's own recorded
  bytes).
* `fill = { part = "<partName>", slots = N }` - CLONE a `STOREDPART` node ALREADY
  PRESENT IN THIS SAVE into EVERY FREE SLOT of every `ModuleInventoryPart` on the
  vessel. `part` may list several names separated by bare commas, dealt in turn over
  the free slots (RVR-22). See the section below; it is a separate key, composable
  with `inventory`.
* `situation = "LANDED"` - rewrite a PRELAUNCH vessel's own `sit` to LANDED and
  nothing else, so a rover a rollout left PRELAUNCH counts as landed from the start
  (`DriveVessel` drives a PRELAUNCH one too since 2026-12-24). "LANDED" is the only value and PRELAUNCH
  with `landed = True` the only accepted source; anything else is refused at staging.
  The note gains `situation=PRELAUNCH->LANDED`. Exclusive with `remove = true`. TSS-1
  uses it on `pad-runway-pair`'s runway rover.
* `vesselType = "Debris"` - rewrite the vessel's own `type` to Debris and nothing
  else, so stock's EVA construction `PickupPart` (which picks up only off a Debris or
  DroppedPart vessel) will take a leaf off a multi-part vessel, the state a player
  reaches through stock's own vessel-type dialog. "Debris" is the only value; a vessel
  already Debris is refused at staging. The note gains `vesselType=<old>->Debris`.
  Exclusive with `remove = true`. EVA-20 uses it on `eva-construct-pad`'s rover.
* `remove = true` - DELETE the vessel's whole `VESSEL` node, the only way to author
  "the endpoint this route names is no longer in the save" without a second harvest.
  Exclusive with `resources` / `partResources` / `inventory` / `fill` (each would
  patch a node this entry then deletes). `activeVessel` is a positional INDEX into the FLIGHTSTATE vessel list, so
  the patch keeps the focus on the same craft: removing a vessel BEFORE the focused one
  decrements `activeVessel` (the patch note reads `activeVessel=<old>-><new>`),
  removing one AFTER it leaves the index alone, and removing the focused vessel ITSELF
  is REFUSED (no index can name a craft that is gone). EVA-9 relies on the re-point:
  it removes the index-0 asteroid so the capsule stays the focus. It does NOT by itself
  produce an `EndpointLost` hold -
  `RouteEndpointResolver` walks root-part -> pid -> SURFACE PROXIMITY, so on a
  surface endpoint a removal only opens the third step, and whether that step misses
  is a property of what else is parked near the recorded coordinates (on
  `rover-route-recorded` ONE removal does not miss: the fallback finds another rover
  1.03 m from the recorded dock point and, since the 2026-09-04 operator ruling,
  TRANSFERS the route's persisted stop onto it - RVR-18).
* **MORE THAN ONE ENTRY MAY REMOVE, and that is how a miss is authored.** Entries
  apply in file order and each re-resolves its own span from the already-shortened
  text, so a second deletion is not a special case; the re-point and the
  focused-vessel refusal are re-checked per entry against the index the save still
  carries, so any order of removals keeps the focus on the same craft. RVR-19 is the first lane to use it:
  it deletes BOTH other surface vessels so the only candidate left inside the radius
  is the route's own TRANSPORT, which the ruling forbids transferring onto, and the
  cycle finally holds `EndpointLost`. The general point, because the roadmap got it
  wrong once: a reachability claim made about ONE application of a staging mode is
  not a claim about the mode.

#### `fill` - authoring a FULL inventory from recorded bytes

The DESTINATION-SLOTS-FULL edge needs a destination with no free slot, and on
`rover-relay-c-recorded` no amount of playing gets there: rover A has two
`ConformalStorageUnit` containers of three slots, ships three stored parts, and one
delivery cycle consumes at most two of the three that are free. (It IS reachable by
playing `rover-route-recorded` - 3 of 6 free, one cycle consuming all three - which
is RVR-16, and is why this key was not built earlier.) Full slots alone do not hold a
run: one is held only when nothing it carries fits at any stop, so RVR-20 fills the
slots and delivers the fuel, and RVR-13 fills the slots AND the tank and is held.

```toml
[[fixture.liveState]]
pid  = 4280917262
fill = { part = "evaChute", slots = 3 }
```

**THE PLACEMENT RULE, and it is the whole of the mode:** clone a `STOREDPART` node
ALREADY PRESENT IN THIS SAVE for that part name into EVERY FREE SLOT of EVERY
`ModuleInventoryPart` on the vessel - containers in FILE order, slots ASCENDING
inside each. Nothing about a clone is authored except its ADDRESS: `slotIndex`
becomes the target slot and the nested `PART`'s `persistentId` is re-stamped to a
value no line in the save already carries. Every other byte - `quantity`,
`stackCapacity`, `variantName`, `cid`, the whole nested `PART` - is the recorded one.
The bytes are RECORDED; only the placement is authored, which is the difference from
the "a fill mode would be invented bytes" position this key replaces.

* **`part`** - the template is looked up in a stated order: this vessel's own
  containers, then any other `FLIGHTSTATE` vessel's, then any route window's
  `DOCK_ENDPOINT_INVENTORY` snapshot (re-indented by the same lift a restore uses).
  No template anywhere is a REFUSAL naming the part and all three places.
* **`slots`** - the per-container slot capacity, DECLARED because the save does not
  carry it: `InventorySlots` is a part-config property and the string appears zero
  times in `persistent.sfs` (the fixture's craft sidecars are compressed `PSN0`
  blobs). A bare `fill = "<partName>"` string was rejected for exactly this - with
  no capacity, "every free slot" would have to be inferred from the highest observed
  `slotIndex`, which reads a FULL container as capacity-1 and fills nothing: a
  declaration that reads as "fill it" and patches nothing, the failure this whole
  mechanism exists to prevent. The applier CROSS-CHECKS the declared number against
  the bytes and refuses any existing `slotIndex >= slots`.
* **Why `persistentId` and only `persistentId`.** Measured: inside `FLIGHTSTATE` all
  72 `persistentId` values are distinct, so a verbatim duplicate breaks the one
  uniqueness the key exists for. `cid` is shared BY CONSTRUCTION across instances of
  a part kind (`evaChute` reads `cid = 4294400076` in all three rovers) and is left
  alone; `uid`, `mid` and `launchID` are `0` on every stored part. A template
  carrying more than one `persistentId` line at any depth is REFUSED rather than
  half-stamped.
* **Composes with `inventory`, and the order is fixed.** The inventory mode runs
  FIRST, so `inventory = "clear"` + `fill` fills every slot and `fill` alone fills
  what the fixture left free. The fill's TEMPLATE, though, is resolved BEFORE that
  mode runs - `clear` would otherwise delete the very stored part the fill names,
  and "empty it, then fill it with the part this fixture holds" is a coherent
  declaration. Exclusive with `remove = true`, like the other patch keys.
* **A fill that would place NOTHING is an ERROR, not a pass** - no free slot, no
  container, no template, a duplicated `slotIndex`: all refused pre-boot with the
  cause named and KSP never launched.
* **VOLUME IS NOT CHECKED BY THE APPLIER, and that is a deliberate scope line rather
  than an omission.** `packedVolumeLimit` is a part-config property that appears
  nowhere in `persistent.sfs`, so the applier has nothing to check against, and stock
  does not need it to LOAD the save: decompiled, `ModuleInventoryPart.OnLoad` adds
  each `STOREDPART` at its own `slotIndex` with no volume and no `InventorySlots`
  bound applied - the one thing it will not survive is a DUPLICATE `slotIndex`, which
  throws, and which the applier refuses pre-boot. So an over-volume fill boots fine
  and is a question for the LANE, not for the staging: Parsek's own delivery planner
  is where volume is enforced (`LiveDeliveryCapacityProbe.ProbeInventoryUnitsThatFit`,
  vessel-summed limits), and a lane that means to test the SLOT gate must check its
  fill leaves volume headroom or it will measure the volume gate instead. RVR-20's
  header does exactly that arithmetic (120 of budget against 85 staged, 35 free).

RVR-20 is the lane this key exists for, and it is **LIVE-PROVEN**: first census
`2026-09-06_2027`, PASS attempt 1, wall 56 s, every verifier PASS, `expectations
mismatches=0`, staged by `liveState patched pid=4280917262 name=A
resources=[LiquidFuel 200->0] inventory=keep fill=evaChute x3 slots=3
[c0s1,c0s2,c1s2] from this vessel's own container (slot 0)`. That flight held the
cycle on `stored-part:evaChute` under the old all-or-nothing rule; since 2026-12-23
the fuel is delivered and the stored parts stay behind (`partial=1`, `2026-12-23_1437`).
A no-op fill would still red it: RVR-15 measured the unfilled state delivering parts.

A sibling key, `[fixture.career] funds`, staged a career funds pool for the supply-route
funds gate; it was retired 2026-10-21 with route money (todo LOGISTICS-WITHOUT-MONEY), and
a spec still declaring it is refused pre-launch.

**THE 2026-09-03 `remove = true` ADDITION IS LIVE-PROVEN TOO**, on RVR-18
(`2026-09-03_2011`, PASS attempt 1 - `liveState patched pid=2123618197 name=rover fuel 0
removed=1`, and the route then resolved through the proximity step to a different
vessel).

**LIVE-PROVEN 2026-09-03** across the six RVR-8..RVR-15 lanes that stage one: every
harness log carries its patch line (e.g. `liveState patched pid=90564594 name=B
resources=[LiquidFuel 200->0] inventory=keep`) and every run then measured the route
gate reading exactly that state. A patch that had silently done nothing would have left
those lanes measuring the UNPATCHED fixture - where the cycle DELIVERS - so their own
required tokens are the mechanism's falsification rather than a separate assertion
about it. `inventory = "clear"` is proven too (RVR-12, RVR-15): it is the only mode
that rewrites container bodies rather than one `amount =` line, and KSP loaded,
resolved and gated both saves without complaint.

WHERE IT RUNS AND WHAT IT TOUCHES. `run.py::stage_fixture` step 3b, on the STAGED
COPY, after the template copy and after any injection (last writer wins). FLIGHTSTATE
only: no recording, window, branch point, origin proof or ledger row is ever
rewritten - the route windows are the patcher's INPUT, so editing one would make a
restore unfalsifiable. Line endings are preserved (`rover-relay-c-recorded` is LF
where every builder-authored fixture is CRLF).

FAIL CLOSED, PRE-BOOT. A pid the save does not carry, a resource the vessel does not
have, an amount over capacity, a window index out of range: every one aborts as
`INVALID(staging)` with the cause named and KSP never launched. The shape is checked
one layer earlier still, by `hlib.validate_spec`, so a malformed declaration is
INVALID-SPEC before the instance is even prepared. There is deliberately no
fail-open path: a patch that quietly did nothing would leave the lane measuring the
UNPATCHED fixture and reporting green.

ONE IMPLEMENTATION, SHARED WITH THE BUILDER. `harness/lib/savepatch.py` owns the
snapshot-lift, slot-placement and `inventory` CSV logic, and
`tools/build_rover_relay_c_recorded.py` (whose step 3 does the same edit at BUILD
time, to stage that fixture at start-of-cycle) calls it rather than carrying a copy.
`lib/test_savepatch.py` asserts the identity with `is` and proves the sharing
behaviourally: applying `restore-dock-endpoint:<N>` to an endpoint the builder
already restored from the same window is a BYTE-IDENTICAL no-op, and clearing then
restoring returns the committed bytes exactly.

WHAT IT CANNOT DO, and why that is a property of the bytes: there is no
`restore-undock-endpoint:<N>` and no `relocate`. An `UNDOCK_ENDPOINT_INVENTORY`
snapshot is not a census of the resulting inventory (on `rover-relay-c-recorded`
window 1 it carries four items, two of them the same part name at the same
`slotIndex`, against a live rover holding six, with no container index recorded), so
nothing inside those bytes assigns them to containers. A `relocate` mode would change
NOTHING for a route whose endpoint still carries a live pid: `RouteEndpointResolver`'s
pid step is position-blind and wins before proximity is consulted, so moving a vessel
is only observable once its pid is gone - which is what `remove` already does.

The destination-slots-full edge on `rover-relay-c-recorded` was in that list until
2026-09-06, on the reasoning that a fill "would mean authoring `STOREDPART` nodes no
snapshot ever wrote". It does not: `fill` CLONES a stored part the save already
carries, so the bytes are recorded and only the placement is authored. RVR-20 is that
lane, and it flew green on 2026-09-06. It remains true that the edge cannot be reached by
PLAYING this fixture - rover A starts with three free slots and one cycle consumes at
most two - and that the limit is a property of THAT fixture rather than of the
mechanism: on `rover-route-recorded` the destination starts with three free slots and
one cycle consumes ALL THREE (a three-part manifest), so RVR-16, its tank staged full by
a single `resources` declaration, delivers the parts once and is held on the next run.

### Per-spec inventory seeds (`[[fixture.crewInventory]]`, `[[fixture.partInventory]]`)

Two sibling surfaces seed a starting inventory without a second harvest. Both write
stock's own compact form: the node's lowercase `inventory = <csv>` key is set and its
`STOREDPARTS` child is DROPPED, so `ModuleInventoryPart.OnLoad` builds every stored
part from the part prefab (nothing authors a PART snapshot by hand). Stock silently
skips a CSV name that is not an available cargo part and any name past the slot
count, and the patch has no part database, so a lane asserts what its seam step reads
back (the `EvaGroundScience` `inventory=` / `sourceInventory=` fields) rather than
trusting the declaration. The CSV must be part names separated by bare commas.

| Surface | Keys | Node it rewrites | Fails closed (pre-boot `INVALID(staging)`) on | Log line |
|---|---|---|---|---|
| `[[fixture.crewInventory]]` | `kerbal`, `inventory` | `GAME / ROSTER / KERBAL / INVENTORY` of the named roster kerbal (a sibling of FLIGHTSTATE, loaded into the EVA kerbal when it leaves the vessel) | not exactly one ROSTER; the kerbal named zero or several times; not exactly one INVENTORY on the kerbal; an INVENTORY with no `inventory` key to rewrite | `crewInventory patched kerbal=... inventory <old>-><new> storedPartsDropped=N` |
| `[[fixture.partInventory]]` | `pid`, `part`, `inventory` | the one `ModuleInventoryPart` MODULE on the FLIGHTSTATE vessel with that `persistentId`, on the part with that save name (the key is inserted beside `name = ModuleInventoryPart` when absent) | not exactly one FLIGHTSTATE vessel with the pid; not exactly one PART of that name on it; not exactly one `ModuleInventoryPart` on that part | `partInventory patched pid=... name=... part=... inventory <old, or ->-><new> storedPartsDropped=N` |
| `[[fixture.partPose]]` | `pid`, `part`, `position`, `rotation` | `position` and `rotation` of the one PART of that save name on the FLIGHTSTATE vessel with that `persistentId`: a part that was turned or moved on its vessel since (a station's port, LSD-28) | not exactly one vessel with the pid; not exactly one PART of that name; the root, or a part others hang on; no `position` or `rotation` on it | `partPose patched pid=... name=... part=... position <old>-><new>`, and one for `rotation` |

`partInventory` exists because a stock kerbal carries one Breaking Ground deployable at
a time (2 slots, 40 L against 25-35 L per part): a cluster lane seeds a container (EVA-8
seeds the Mk1-3 pod) and the kerbal takes each part out with `EvaGroundScience
action=take`. The container's slot count and volume are part-config properties the
save does not carry, so the patch does not check them. A duplicate `kerbal`, or a
duplicate (`pid`, `part`) pair, is INVALID-SPEC. `run.py::stage_fixture` applies the
patches in the order `liveState`, `career`, `crewInventory`, `partInventory`, `partPose`,
`windowRootParts`, all on
the staged copy. Contract and decompiled rationale: `harness/lib/savepatch.py`.

### The root part of an old dock window (`[fixture] windowRootParts = [<pid>, ...]`)

A dock window recorded since 1.0 names the root part of the vessel it docked with, as
`endpointRootPartUId` and as `rootPartUId` in its `ENDPOINT_AT_DOCK` node (a route's stop is
copied from that node); the hosts recorded before 1.0 have neither, so a route made from
them knows a base by its `persistentId` alone, and Parsek never takes cargo back out of a ship
known only that way. For each named pid the staged copy gets both keys as a recording of today
writes them: the root part `uid` of the one FLIGHTSTATE vessel with that `persistentId`, in every
window that docked with it (`windowRootParts patched pid=... endpointRootPartUId=... windows=N`).
Fails closed pre-boot `INVALID(staging)` on not exactly one vessel with the pid, no root part
uid, no window for the pid, or a window that lacks the node or names another root.

### The Tracking Station intro (`[fixture] trackingStationIntroDone = true`)

Most committed fixtures carry stock's `SCENARIO name = ScenarioNewGameIntro` with
`tsComplete = False`. Decompiled KSP 1.12.5: `TutorialScenario.Start` ->
`ScenarioNewGameIntro.OnTutorialSetup` -> `TSTutorialSetup` sets the control lock `intro_TS`
on a Tracking Station entry while `tsComplete` is false, and that lock holds TIMEWARP, so
`WarpToUT` refuses above 1x there (`warptout refused reason=warp-locked holders=intro_TS`). A
lane whose subject is a faster warp IN the Tracking Station declares this key, and
`run.py::stage_fixture` (after the inventory seeds) patches the STAGED copy: `tsComplete =
True`, or, when `kscComplete` and `editorComplete` are already True, the whole intro node is
removed (stock's own end state: with all three done `OnTutorialSetup` removes the scenario and
saves `persistent` on the next scene entry, and the scenario is added only to new games, so it
does not come back). A save with no intro node is a logged no-op; several intro nodes, or one
without a `tsComplete` key, fail closed pre-boot `INVALID(staging)`. Only `true` is accepted.
Log line: `trackingStationIntroDone patched tsComplete <old>->True[; ScenarioNewGameIntro
removed ...]`. Contract: `savepatch.apply_ts_intro_done`; cells `test_savepatch_ts_intro.py`
and `test_run_smoke.TrackingStationIntroStageTests`.

### A rewind point's clock (`[fixture.rewindPointClock]`)

`{ rp = "rp_...", laterSeconds = 1.25 }` moves the FLIGHTSTATE `UT` of the staged
`Parsek/RewindPoints/<rp>.sfs` later (above 0, at most 5 s). A Re-Fly of that point then starts
later than the point's own time, as after a slower load, which no step can produce: how long the
load takes is a few tenths of a second and differs per run. Only that line moves; the point's `ut`
in `persistent.sfs` stays. A missing or compressed point, or a save without one readable
FLIGHTSTATE `UT`, aborts pre-boot `INVALID(staging)`. Log line: `rewindPointClock patched rp=<id>
UT <old>-><new>`. Contract: `savepatch.apply_rewind_point_clock`; cells
`test_savepatch_rp_clock.py`; lane RF-23.

### An old damaged rewind point (`[[fixture.rewindPointDamage]]`)

`{ rp = "rp_...", corrupted = true, missingPart = "<part>" }`, one table per point, either key or
both. `corrupted` adds `corrupted = True` to the point's `POINT` node in the staged
`persistent.sfs`, the lasting mark versions before 1.0.6 saved and this build never writes for a
missing mod. `missingPart` renames every ship part of that name in the staged
`Parsek/RewindPoints/<rp>.sfs` to `<part>.modgone`, as if the mod that brings it were gone. A
point or part that is not there, a compressed point, or a point already marked aborts pre-boot
`INVALID(staging)`. Log line: `rewindPointDamage patched rp=<id> <what>`. Contract:
`savepatch.apply_rewind_point_corrupted` / `apply_rewind_point_missing_part`; cells
`test_savepatch_rp_damage.py`; lane RF-30.

### Recording sidecars: what is committed and what is derived

A fixture's `Parsek/Recordings/` carries the AUTHORITATIVE sidecars - `<id>.prec`
(trajectory) and `<id>_vessel.craft` / `<id>_ghost.craft` (snapshots), all binary -
plus ONE derived text mirror, `<id>.prec.txt`.

Parsek writes a readable text mirror beside each of the three at runtime
(default-on diagnostics). Only the trajectory one is committed, because scenario
headers cite values read straight out of it (`V6M-mun-player-loop`,
`V6T-mun-ts-arrival`, `V7M-minmus-player-loop`, `M1-mission-loop-unit`). The two
SNAPSHOT mirrors are not committed: nothing cites one, they cost 334,023 lines
over 99 files, and they are strictly derived - an offline decode reconstructs all
99 byte-for-byte from the retained binaries, which are a strict superset of the
text. **To read one, load the fixture in KSP**; the text is regenerated from the
binary that is still in git. The two halves come back by different routes, which
is worth knowing before relying on either: the VESSEL mirror has a real write-path
fallback (`ReconcileReadableSidecarMirrors`'s `AuthoritativeSidecar` branch,
`RecordingSidecarStore.cs:1313-1321`), while the GHOST mirror has none - it comes
back only because `LoadSnapshotSidecarsFromPaths` hydrates the snapshot from the
binary at load (`:443-449`), so the in-memory branch fires on the next save. Gated by
`CommittedFixtureMirrorTests`, which also asserts the binaries and the cited
`.prec.txt` are still there - dropping a mirror is only safe while the thing it is
rebuilt from survives.

### What a fixture must NOT carry

Harvesting a produced save brings along everything KSP and Parsek wrote beside
the state a scenario needs. Five populations are exhaust, all pruned by
`harvest_bdock_station.py` and gated in `lib/test_hlib.py`,
`lib/test_saveparse.py` and `lib/test_harvest.py`:

| Not committed | Why | Gate |
| --- | --- | --- |
| `*_vessel.craft.txt`, `*_ghost.craft.txt` | derived; the mod rebuilds them from the committed binaries | `CommittedFixtureMirrorTests` |
| `Parsek/Saves/parsek_rw_*.sfs` + their `rewindSave =` hints | Rewind-to-LAUNCH quicksaves are RUN exhaust, not fixture payload: the `InvokeRewindToLaunch` seam verb (added 2026-08-27 with GS-4) reaches the one the run's OWN recording captured, never a committed one - a fixture-committed `parsek_rw_*` would be a stale world snapshot nothing can validate, and the one analyzer rule that looks (`Inv9RewindPoint`) only checks existence and parseability, never content | `CommittedFixtureRewindSaveTests` |
| `quicksave.sfs` / `quicksave.loadmeta` | near-copy of the fixture's own `persistent.sfs`; every in-game quickload uses a NAMED slot | `test_no_fixture_commits_a_quicksave` |
| `Parsek/Race/rivals/` (a race save's rival cache) | a cache rebuilt at the next sync and never part of the save (design 4.4); its `.prec.txt` mirrors would be read as own recordings by the `OptimizerTransferCohesionTests` glob over `fixtures/saves/`. Pruned at exactly that path; the rest of `Parsek/Race/` stays | `test_harvest.CommittedFixtureRivalCacheTests`, `RaceRivalCachePruneTests` |
| the shared-folder path in `Parsek/Race/local.cfg` (`sharedFolderPath`, design 6.1) | the absolute path of the folder on the PC that flew the lane, so the operator's install path in a public repository. Every `--keep-parsek` harvest resets the value to `${raceShared}` (the same treatment as the `envInfo` launch arguments; the rest of the file stays byte for byte, but for `saveFolder`, which goes), and refuses, before writing, a local.cfg where another value still looks like an absolute path (drive letter, leading slash or backslash, `~`) | `test_harvest.CommittedFixtureRaceLocalTests`, `RaceLocalFolderPathTests` |

Two look like exhaust and are **payload** - do not confuse them:

- `Parsek/RewindPoints/rp_*.sfs` is deep-parsed by
  `RewindInvoker.PartLoaderPrecondition.Check`, and `test_saveparse` pins the
  count. Rewind-to-SEPARATION (the `InvokeRewind` seam verb) is a different
  system from the Rewind-to-LAUNCH quicksaves above.
- `<id>.prec.txt` is a live test input, not just a review surface:
  `OptimizerTransferCohesionTests` globs every fixture's `*.prec.txt` recursively
  and `ReaimTransferSynthesizerTests` names one directly.

The file/hint pairing matters: deleting a `parsek_rw_*.sfs` while leaving its
`rewindSave =` key dangles the reference, which `Inv9RewindPoint` WARNs on and
escalates to FAIL for a `CommittedProvisional` recording - analyzer RED under the
Forbid fresh-save gate. Both halves go together, which is what the gate pins.

`tools/harvest_bdock_station.py` drops harvested craft the library already holds
and prints the manifest row to add, and prunes the snapshot mirrors and
`Parsek/Saves` so a harvest cannot re-commit them. The overlay fails CLOSED, pre-boot, as `INVALID(staging)` on every way it can be
unsatisfiable - a declared craft missing from the library, a fixture that both
declares and commits one, and a manifest that is missing or unparseable. Never
silently, because the symptom otherwise surfaces minutes later as a
`launch_vessel` failure classified against a perfectly good spec. The
missing-manifest case is deliberately NOT treated as "degrade to the pre-library
behaviour": before the dedup a verbatim copytree carried the craft, and now it
carries nothing, so degrading would stage twelve fixtures craftless and report
success. A save with no manifest row is legitimate (most fixtures need no shared
craft) and logs a `no rows for save=` line, so the harness log can always tell
"overlay ran" from "no row".

The consumer-side gate is `test_every_spec_that_launches_a_craft_can_resolve_it`:
every spec with a `driver.missionParams.craftName` must resolve that craft from
its own fixture either physically or through a manifest row. That is the cell
that catches a dropped row before it costs a flight - the weaker "the saveTemplate
names a real directory" form stays green when a row goes missing. Pure resolution:
`hlib.plan_shared_ship_overlay` / `hlib.validate_shared_ships_manifest`.

## The flight profile catalog (`docs/dev/flight-profiles.md`)

`python harness/tools/lane_catalog.py` writes every lane spec, flattened to one row and
summarized for gap-hunting, into the GENERATED `docs/dev/flight-profiles.md`. The file is
gitignored: its counts conflicted between any two branches that added a lane. It holds lanes per family, host save, body, seam
verb, timeline operation (rewind-to-launch, Re-Fly, revert, reload, save, warp,
time jump, scene change, vessel switch, new game), mission machine and in-game
category; a body x timeline-operation and a family x timeline-operation matrix; and
the seam verbs, `registry.toml` dimension values and `[InGameTest]` categories no
lane uses. Status is quoted from the status rows (`lib/statusdoc.py` reads
`docs/dev/autotest-status.md` and the files of `docs/dev/autotest-status/`), which stay
the authority. Pure derivations in `lib/lanecatalog.py`; `--json -` prints the per-lane
data; `lib/test_lanecatalog.py` builds the document in memory and reds when a lane is
missing from it. Bodies are a name scan and timeline operations come from seam verbs
only, so a mission's own kRPC warps and an unnamed Kerbin do not show.

## Spec authoring: pinning a multi-category batch

A batch-owning spec drives ONE `RunTests` step. Since 2026-09-07 that step may name
a COMMA LIST, so one KSP boot can carry the long tail of one- and two-test
categories instead of one boot each:

```toml
[[driver.steps]]
cmd = "RunTests"
args = { category = "Watch,Unity,Bug289" }
expect = "OK"
budget = 540
```

The runner batches each constituent in turn, prints one `BATCH_COMPLETE` line per
constituent, and prints the `category=multi:<n>` aggregate last. The RUN gates on
the aggregate (union `failed`, cross-checked against the per-category line count).
The CONSTITUENTS are gated statically, at `--dry-run` time, and that is what a spec
author has to satisfy: **every constituent needs its own whole pin**, and a
constituent's pin is probed against ONLY its own patterns.

```toml
[expectations.logContracts]
required = [
  "BATCH_COMPLETE v1 total=2 passed=2 failed=0 skipped=0 category=Watch scene=FLIGHT",
  "BATCH_COMPLETE v1 total=4 passed=4 failed=0 skipped=0 category=Unity scene=FLIGHT",
  "BATCH_COMPLETE v1 total=2 passed=2 failed=0 skipped=0 category=Bug289 scene=FLIGHT",
]
```

Rules, each of which `validate_spec` names when it rejects:

- Each constituent's pin needs a LITERAL `category=` and a LITERAL `scene=`. Without
  both, its tally cannot be cross-checked against the C# attributes.
- Each constituent's own pattern must reject that constituent's whole vacuous family
  (`passed=0 failed=0 skipped=total`). A SIBLING's pattern does not count: it rejects
  those probes by category-token mismatch - for the wrong reason - and leaning on it
  is the dodge the single-category rule originally existed to close.
- No empty token (`"A,,B"`, a leading or trailing comma) and no duplicate (`"A,A"`).
  A duplicate is batched twice, and one pinned line then leaves one batch ungated.
- `"all"` and an ABSENT category are still refused: their constituent set is decided
  at run time, so "every constituent is pinned" cannot be checked here at all.
- Still one `RunTests` step per spec.

Deriving the numbers: `total` is attribute-exact per constituent - the `[InGameTest]`
declarations of that category, counting the ones the two filters skip - so derive it
from `Scene` / `AllowBatchExecution` plus the fixture's LoadGame route, exactly as
for a single-category spec. `passed` / `skipped` are NOT derivable (run-time
`InGameAssert.Skip` decides the split); pin them from the lane's first census run,
and until then use the interim `passed=[1-9][0-9]*` form and declare the spec in
`MultiCategoryBatchWiringGroupTests.INTERIM_PIN_IDS`.

A constituent that can execute NOTHING at the lane's boot scene (wholly
scene-ineligible, or wholly batch-disabled on the chosen batch path) is refused by
that test family rather than carried: its `passed=0` would otherwise hide behind a
green aggregate. Put it in a lane that boots its scene, or drop it from the selector.

New lanes join `MultiCategoryBatchWiringGroupTests.GROUP` (`id -> (scene,
{category: total})`) in the commit that commits them. Full contract and rationale:
`docs/dev/design-autotest-harness-core.md` -> "AMENDMENT 2026-09-07 - Multi-category
batch contract".

## Terrain survey for the space-race sites (`tools/kerbin_equator_scan.py`)

A read-only measuring tool for design spike S1 of
`docs/dev/design-competitive-multiplayer.md` (section 7.3): it samples stock Kerbin's
terrain height and biome along the KSC's latitude through kRPC and ranks the dry, flat
spots near a half turn and the two quarter turns from the KSC. It flies nothing and
writes nothing into a save; it needs a KSP with the kRPC server up sitting in any
loaded scene (the provisioned automation instance at the Space Center is enough).
It is not a lane: no spec, no verdict, no machine lock of its own, so run it only
while you hold the machine (no `run.py` or `provision.py` in flight).

```
missions/.venv/Scripts/python tools/kerbin_equator_scan.py            # about 90,000 samples
missions/.venv/Scripts/python tools/kerbin_equator_scan.py --selftest # no game, no kRPC
python tools/kerbin_equator_scan.py --rescore <dir>                   # no game, no kRPC
```

`--rescore` (spike S1b) scores every centre on the KSC's latitude within 3.5 degrees of each ideal place
from height bands read before: `band_stock.f32` and `band_site1.f32` to `band_site3.f32` in `<dir>`. A band
is one ASCII line `lat0 lon0 step rows columns` and then the heights as little-endian 32-bit floats, row by
row from the south-west corner. A centre passes when its 3 km footprint is at least 5 m above the sea, no
sea lies within 1 km of it, and the step from its level to the natural ground just outside the
KSC's ground patch (95th percentile; a turned 15 km square centred 2.3 km south of the space center) is at most 1.5 times the stock KSC's. It writes `score.txt` and `score.json` into
the same folder and also scores the centres the site table has now. The bands come from a scratch in-game
test that calls `PQS.GetSurfaceHeight` in a leased run, far faster than kRPC.

Output goes to `<umbrella>/logs/terrain/<YYYY-MM-DD>/` (`coarse.csv`, `biomes.csv`,
`ksc_fine.csv`, `fine_<target>_<n>.csv`, `summary.json`, `summary.txt`), never into
the repo tree.

## Harness cells that read outside `harness/`

A C# rename or a reworded log line can red `harness/lib` through one of these cells. The short list is
in `.claude/CLAUDE.md`; the text below was moved from it on 2026-12-21. A new cell of this kind is
added here in the same commit.

`ghostcompare.py` reads `LoopSimplifiedMeters` from `Source/Parsek/Config/ParsekConfig.cs` when it is imported; `test_ghostcompare.test_the_range_of_a_mesh_is_the_games_own` pins it at 50 km (flight recorder design 11.4).

`test_saveparse.StockLoadabilityTests` reads `Source/Parsek/Ghost/GhostMapPresence.cs` (the prefix) / `GhostMapVessels.cs` (the part) so the ghost ProtoVessel signature the stock-load scan keys on stays the `Ghost: ` prefix + lone `sensorBarometer` part, and walks `Source/Parsek` (line-comment-stripped) so a new `PartModule` / `VesselModule` subclass reds until the scan covers its name.

`test_saveparse.test_recorded_fixtures_carry_their_pinned_payload` greps `Source/Parsek/Recording/RecordingSchema.cs` for the numeric `CurrentRecordingSchemaGeneration = N` (the one file that holds the literal; `RecordingStore` forwards it by name), so a fixture stamped at another generation reds with the file named.

`CommittedBatchTallySourceSyncTests` walks `Source/Parsek` to keep each spec's pinned `BATCH_COMPLETE v1 total=N ... skipped=S` tally in step with the C# `[InGameTest]` attributes it counts - adding an in-game test to ANY category a committed spec pins reds locally (since the 2026-09-07 multi-category lanes LT-1 / LT-2 that is nearly every category, `MultiCategoryBatchWiringGroupTests` reds alongside for a constituent of those two), and an attribute spelling the parse does not model also reds.

`test_shared_boot.SeamLiteralTests` reads four files under `Source/Parsek/TestCommands/` for the `FlushAndQuit stay=` argument and the three log lines the shared boot cuts KSP.log at (`recv id=`, `flushandquit: saved=`, `flushandquit stay=menu: main menu settled`).

`test_flightcensus.ProducerPinTests` reads `Source/Parsek/Ghost/FlightGhostCensus.cs` for the `[GhostCensus]` tag, the field names and order of its two lines, the state words and the hide reasons.

`test_ghost_samples_file_and_variable_are_the_sampler_s_own` reads `Source/Parsek/Controllers/GhostSampleLog.cs` for the environment variable and the file name of the ghost samples.

`test_doc_spec_sync.py` reads `docs/dev`.

`test_the_c_sharp_writer_still_emits_pointcount` reads `Source/Parsek/Recording/RecordingTreeRecordCodec.cs` (the `pointCount` key it writes is the ONLY source for `[expectations.recordings.points]`).

`test_career_earned_pad.py` reads `Source/Parsek.Tests/Fixtures/C2CareerPostFix/` (the harness fixture `career-earned-pad` is DERIVED from it by `harness/tools/build_career_earned_pad.py`, asserting byte-identity; a re-harvest reds `harness/lib` naming the builder to re-run).

`test_contact_sheet.py::test_the_dump_suffix_is_the_one_the_recorder_writes` reads `Source/Parsek/GuiTree/GuiTreeRecorder.cs` (its `OutputSuffix = ".gui.json"` must stay in `hlib.ARTIFACT_SHOTS_SUFFIXES`, or no GUI-tree dump ever reaches a `_shots` dir), and its twin `test_the_map_dump_suffix_is_the_one_the_recorder_writes` reads `Source/Parsek/TestCommands/MapGeometryRecorder.cs` for `OutputSuffix = ".map.json"` (the map-geometry dump, `docs/dev/design-map-geometry-dump.md`), and a third twin `test_the_fxc_index_suffix_is_the_one_the_rig_writes` reads `Source/Parsek/InGameTests/FxFlightComparePlan.cs` for `OutputSuffix = ".fxc.json"` (the FXC flight rig's index, lane FXC-1).

`test_gui_tree_view.py`'s three source-sync cells read `Source/Parsek/GuiTree/GuiTreeJson.cs` (every JSON key the offline viewer indexes, plus `SchemaId`) and the same `GuiTreeRecorder.cs` suffix - rename one of those and the viewer degrades silently instead of failing.

`GuiCensusSeamVerbTests` reads `Source/Parsek/TestCommands/TestCommandVerbs.cs` and `TestCommandUiAction.cs` to keep hlib's inert-verb set and the UiAction window / op / mode / tab vocabularies byte-equal to the C# tables a census spec names, plus - since the 2026-09-21 wave-6 ops - `TestCommandUiWindowState.cs` (the `op=state` key table PER WINDOW, and which keys are value-shaped rather than bool-shaped, so neither the two-shaped grammar nor a key's window can drift), `TestCommandUiSelectSort.cs` (the per-window sort-column tables and the select prefixes), `TestCommandUiEdit.cs` (the `op=edit` field table and its three arg keys) and `TestCommandRouteCommand.cs` (the seven `KnownActions`, which are NOT a closed-arg row and so have no other gate).

`BootStallWatchdogTests.test_receipt_marker_is_the_csharp_receipt_literal` reads `Source/Parsek/TestCommands/TestCommandDiagnostics.cs` so `hlib.SEAM_RECEIPT_MARKER` stays the seam's `recv id=` receipt line the boot watchdog's main-menu phase waits for (reword it and every healthy boot reads as a main-menu hang).

`test_ledger_optional.MilestoneCaptureParseTests.test_the_pattern_tracks_the_csharp_literal` reads `Source/Parsek/GameActions/GameStateRecorder.Handlers.cs` so `hlib.MILESTONE_AWARD_LINE_RE` stays the `Milestone enriched:` line an optional ledger award's capture side reads (reword it and every optional award reds as booked on one side only).

`test_runindex.RaceLeakTests.test_the_idle_line_is_the_one_the_gate_writes` reads `Source/Parsek/Controllers/ParsekRaceBoot.cs` and `Source/Parsek/RaceCore/RaceGate.cs` for the race gate's `Gate: not a race save reason=no-mark ...` line (reword it and `race-leaks` names every single-player lane). RACE-20 pins the same line; xUnit `SinglePlayerInertnessTests` matches that lane's patterns against it.

`UnityStackScanTests.test_quit_markers_are_the_literals_the_mod_writes` reads `Source/Parsek/TestCommands/ParsekTestCommandAddon.cs` and `Source/Parsek/InGameTests/InGameTestRunner.cs` for the `flushandquit: Application.Quit` / `autorun exit: teardown+export complete` literals `hlib.UNITY_QUIT_MARKERS` matches (reword either and `afterQuit` silently reads 0 on every run).

`ListHandlesSourceSyncTests` reads `Source/Parsek/TestCommands/TestCommandListHandles.cs` (comment-stripped) to keep `hlib.LISTHANDLES_KIND_VALUES` equal to the kinds `ParseKind` accepts and the `expectDigest` key and its two `expect-digest-*` refusal reasons byte-equal, `TestCommandListHandlesSitesCheck.cs` for the `expectSite` / `tolerance` keys, their refusal reasons and the compared facts, and `Source/Parsek/RaceCore/SiteTable.cs` for the slots `expectSite` takes.

`test_gui_mirror.StockPairingTests.test_the_exempt_kinds_are_members_of_the_csharp_enum` reads `Source/Parsek/UI/StockUiDecorationQuery.cs` so the GUI mirror's pairing exemptions (`STOCK_INFORMATIONAL_KINDS` / `STOCK_BLOCK_ONLY_KINDS`) stay members of `StockUiDecorationKind` (rename one and the mirror would report its every mark as a pairing problem).

`test_ghost_near_vessel` reads `Source/Parsek/Controllers/GhostNearVesselTrace.cs` so the `[GhostNearVessel] sample` line stays the one `tools/ghost_near_vessel.py` measures a ghost's swing from.

`WarpToUTLadderSourceSyncTests` reads `Source/Parsek/TestCommands/TestCommandWarpToUT.cs` and `ParsekTestCommandAddon.WarpToUT.cs` (comment-stripped) to keep `hlib.WARPTOUT_LADDER_VALUES` equal to `PhysicsModeToken`, `WARPTOUT_LADDER_KEY` equal to the arg the applier reads, and the two `ladder=` refusal reasons mapped.

`test_samplingq.DensityPresetSourceSyncTests` reads `Source/Parsek/Config/ParsekSettings.cs` so the sampling block's `DENSITY_PRESETS` stay equal to the four preset getters, and `WarpRunTokenSourceSyncTests` reads `Source/Parsek/Recording/SectionWarpRuns.cs` and the `FlightRecorder*.cs` partial files (comment-stripped) for the run kinds and the `warpRuns=` token on `TrackSection closed:` that `samplingq.parse_warp_runs` anchors on (reword either and every physics-warp gap reads `unknown`).

`RecordingStateAwaitSourceSyncTests` reads `Source/Parsek/TestCommands/TestCommandRecordingState.cs` and the dispatcher's `RecordingState` case (comment-stripped) to keep hlib's `awaitRecorderLive` value set and its refusal reason byte-equal to the C# ones.

`ReadVesselResourcesSourceSyncTests` reads `Source/Parsek/TestCommands/TestCommandReadVesselResources.cs` and its applier partial so hlib's keys, target cap and refusal reasons stay byte-equal, and `test_resourceq.SnapshotDecodeTests` reads `Source/Parsek/Recording/SnapshotSidecarCodec.cs` for the `PSN0` magic and header size `resourceq` decodes.

`test_ledgeraudit.SourceSyncTests` reads the ledger modules, `LedgerTrace.cs`, `LoadReconcilePolicy.cs`, `ParsekScenario.cs` with its split files (`ledgeraudit.SRC_SCENARIO_SPLIT`, every `ParsekScenario.*.cs` declared there or in `SRC_SCENARIO_OTHER`), the Re-Fly and finalizer files and `LedgerGroundTruth*.cs` (comment-stripped) so every literal in `ledgeraudit.SOURCE_ANCHORS` the offline `tools/ledger_audit.py` keys on still exists, and so the probe / projection walks stay inside `ParsekLog.SuppressScope` (the milestone walk split assumes only visible walks log); reword one and that audit check would read 0.

`test_runindex.HealthFactSourceSyncTests` reads the files that write the run index's six performance facts (`ParsekScenario.Diagnostics.cs`, `Diagnostics/DiagnosticsComputation.cs`, `FlightRecorder.PointCommit.cs`, `FlightRecorder.StopAndFinalize.cs`: each literal and its `ParsekLog` call on the `Diagnostics` tag) and `ParsekLog.cs` (the line format, the four levels, the `| suppressed=N` suffix), so a reworded line reds instead of reading 0 on every run, and `CommittedTagMapTests` reads `scripts/arch/log_tags.json` (the tag -> module map lane health credits lines through); `GitPublishTests.test_ci_metrics_append_and_the_flight_publish_share_one_branch` imports `scripts/arch/metrics_append.py` and runs it against the flight publish on one temp branch, so a change to how CI's metrics job commits reds there if it would drop the `flights/` folder; `SnapshotSourceSyncTests` reads `Source/Parsek/Controllers/ParsekHarmony.cs` (the `SessionStart runUtc=` line on the `Init` tag), `Source/Parsek/TestCommands/ParsekTestCommandAddon.cs` (the `armed (PARSEK_TEST_COMMANDS=1)` line) and `scripts/collect-logs.py` (the folder name, `Log path:`, `Commit:` and `--- status ---` layout), the keys `run_index.py import-snapshots` reads a past run's collect-logs folder by, so a reworded one skips every snapshot instead of importing it.

`NewGameSourceSyncTests` (`harness/lib/test_hlib.py`) also reads outside `harness/`: `Source/Parsek/TestCommands/TestCommandNewGame.cs` (the verb, arg keys, tokens and reasons hlib mirrors), the applier `ParsekTestCommandAddon.NewGame.cs`, `TestCommandDispatcher.cs` (the budget) and `Source/Parsek/LogIO/NewSaveStarter.cs`, the one home of stock's new-game calls (`GamePersistence.CreateNewGame(`, `GameEvents.onGameNewStart.Fire();`, `game.Start();` in that order; xUnit `NewSaveStarterWiringTests` pins them there), which the applier reaches through its steps in order; move a call or rename a step and it reds.

`RaceSetupSourceSyncTests` reads `Source/Parsek/TestCommands/TestCommandRaceSetup.cs` (the `RaceSetup` verb, its keys and tokens), `Source/Parsek/RaceCore/RaceSetupReasons.cs` (every reason a race create or join can give, in order; `hlib.RACESETUP_REASONS` mirrors it) and the `RaceSetupSeconds` budget in `TestCommandDispatcher.cs`.

`RaceCommandSourceSyncTests` reads `Source/Parsek/TestCommands/TestCommandRaceCommand.cs` (the `RaceCommand` verb, its actions and keys), `Source/Parsek/RaceWorld/RaceSession.cs` (`ReasonOtherRace`) and `Source/Parsek/RaceWorld/RacePlayerSettings.cs` (`LocalNotWritten`).

`LoadGamePlayerLoadSourceSyncTests` (`harness/lib/test_hlib.py`) also reads outside `harness/`: `TestCommandLoadGame.cs`, the dispatcher, the applier `ParsekTestCommandAddon.cs` and `Source/Parsek/LogIO/NewSaveStarter.cs`, which holds the `LoadGame` verb's load-and-start steps (`LoadSave`, the one `GamePersistence.LoadGame(` of the verb, declared under that file in `KnownLoadInitiators`; `FirePlayerLoad`, the mod's one `onGameStatePostLoad` fire; `PrepareSpaceCenterStart`, the SPACECENTER persist; xUnit `NewSaveStarterWiringTests` pins their order). The applier calls `FirePlayerLoad` only under `playerLoad` and before every scene request, and keeps every `loadgame` log line; move a step or a line and it reds.

`test_collect_logs_race.py` reads `Source/Parsek/Recording/RaceDirectoryKeep.cs` for the `Race` folder name `scripts/collect-logs.py` lists instead of copying.

`test_raceparse.RaceMarkSourceSyncTests` reads `Source/Parsek/RaceCore/RaceFormat.cs` and `RaceLink.cs` (comment-stripped) so `raceparse.RACE_MARK_SCENARIO` / `RACE_MARK_PLAYER_KEY` stay `RaceFormat.ScenarioModuleName` / `RaceLinkCodec.KeyPlayerId`; rename either and it reds instead of every race row reading no mark. Its `test_the_witness_facets_names_are_the_c_sharp_constants` reads `WitnessLog.cs`, `StandingCodec.cs`, `RivalCache.cs` and `RacePaths.cs` there for the names of `witness.cfg` and `rivals/index.cfg`.

`test_racefolder.WriterSourceSyncTests` reads the C# writers of the shared race files under `Source/Parsek/RaceCore/` and `Source/Parsek/RaceExport/`, and `GoldenFolderTests` the folders `Source/Parsek.Tests/Fixtures/FormatGolden/v4` and `v5`, so every key a writer shares is on `racefolder.py`'s list and a clean exported folder reads clean. It also reads the format numbers, `CreatorSlot`, the `copiedOut` note of `OwnMirrorIndex.cs` and the `MISSION` / `treeId` names the scan goes by. A new shared key is added there in the same commit.

`test_racestructure.RaceSourceSyncTests` reads `StandingCodec*.cs`, `RaceManifest.cs`, `RaceLink.cs`, `RaceFormat.cs`, `RaceFileNames.cs`, `OwnMirror.cs` and `RaceLookTable.cs` under `Source/Parsek/RaceCore/` and `RaceExport/RaceExportSource.cs` for the names and limits `racestructure.py` reads a standing by; its other cells read the race and the save of `Source/Parsek.Tests/Fixtures/FormatGolden/v5`. A new race format updates the reader in the same commit.
`test_raceboard.SourceSyncTests` reads `LadderStandard1.cs`, `RaceFormat.cs` and `RacePoints.cs` under `Source/Parsek/RaceCore/` for the ladder, and `TestCommandListHandlesBoard.cs`, `ParsekTestCommandAddon.ListHandles.cs`, `TestCommandMissionMark.cs`, `ParsekRaceBoot.cs`, `GameStateStore.cs`, `FlybyCapture.cs` and `RaceExportSource.Flybys.cs` for the lines `raceboard.py` reads.
`test_racestats.SourceSyncTests` reads `RaceCore/Stats/StatTable.cs` (units, which value is best, rule numbers), `RaceCore/ContentTables/race-content-1.cfg` (the worlds) and the enum numbers in `Trajectory/TrackSection.cs`, `Trajectory/TerminalState.cs` and `Core/BranchPoint.cs`. A new rule number of an entry that `racestats.py` works out needs that rule there, in the same commit.

`RaceCampaignLaneLogTests` (xUnit) reads the generated `RCA-*` and `RCB-*` specs, so a race pattern changed in `lib/racecampaign.py` is held against the C# that writes its line.

`test_lanecatalog.CommittedTreeTests` builds the lane catalog from the specs, `harness/coverage/registry.toml`, the `[InGameTest]` categories under `Source/Parsek` and the lane status rows, and `test_hlib.AutotestStatusLaneRowTests` holds those rows (`docs/dev/autotest-status.md` and `docs/dev/autotest-status/`) to the committed specs: one row a lane, none for a lane that is gone.

## Running the tests

```
cd harness
python -m unittest discover -s lib -q
python -m unittest discover -s provision -q
python -m unittest discover -s missions/lib -q
```

The race content table's generator, which reads what lane RACE-22 dumps, has its test beside it, from the
repo root: `python -m unittest discover -s scripts/race -q`.

A `lib` test that reads a committed spec reads it through `lib/_fixture_corpus.py`
(`load_toml`, `scenario_names`): the file is parsed once per test process and every
caller gets its own copy. A module that drives `run.py` or a tool over the whole spec
set shares the same cache with `share_toml(run)` in its `setUpModule`. A loop over a
discovered set asserts that the set is not empty.

Stdlib only (no pytest, no third-party deps) on the BASE interpreter: the
mission shells lazy-import krpc inside their connect function, so all three
discovery roots run with no venv. The `lib` root is the one that reads OUTSIDE
`harness/`: `CommittedBatchTallySourceSyncTests` walks `../Source/Parsek` to
cross-check each spec's pinned `BATCH_COMPLETE` tally against the C#
`[InGameTest]` attributes, and `test_doc_spec_sync.py` reads `../docs/dev`. Both
are read-only and need the full repo checkout, not a built DLL. The ONLY third-party python lives in the
mission venv (`missions/requirements.txt`, bootstrapped by
`missions/bootstrap_venv.py`, gitignored `.venv/`), used exclusively by the
mission subprocess at flight time. A `--dry-run` provision needs no
network, downloads, or writes outside `harness/`:

```
python provision/provision.py --profile stock-minimal --dry-run
```
