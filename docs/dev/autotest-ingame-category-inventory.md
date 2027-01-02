# In-game test category inventory

Machine-derived from `Source/Parsek` by `hlib.parse_ingame_test_declarations` +
`hlib.derive_batch_tally`. Do NOT hand-edit the table: re-derive it. The generator
that produced it is the same pair of pure functions
`harness/lib/test_hlib.py::CommittedBatchTallySourceSyncTests` uses, so a number here
that disagrees with the source is a bug in this doc, never in the source.

THAT INSTRUCTION IS ENFORCED, not merely requested:
`test_hlib.py::IngameCategoryInventoryDocTests` re-derives the category set and the
five machine-derivable columns of every row on each test run, so adding an
`[InGameTest]` anywhere - including to a category no spec pins - reds locally instead
of leaving a stale row the next wave plans against. The one column it cannot gate is
"Members with self-skip"; see the note on it below.

Status authority for the automated-testing system as a whole is
`docs/dev/autotest-status.md`; this file is the DETAIL it links to for the in-game
category axis. Counts stated in both must agree.

THE TABLE IS THE ONLY COUNT. No total is written here: a total is one line that every
branch adding a test must change, so two such branches always conflict. To read the totals,
count the declarations with `hlib.parse_ingame_test_declarations`.

## What the numbers mean

- **Decls** - `[InGameTest(...)]` methods declaring this category anywhere in the mod
  assembly. This is what `BATCH_COMPLETE`'s `total=` counts for a single
  `RunCategory` batch: `allTests.Count(Status != NotRun)`, which INCLUDES the tests
  both filters skip.
- **Exec FLIGHT / SPACECENTER / TRACKSTATION** - how many survive BOTH runner filters
  at that scene, in the runner's order: `FilterSceneEligibleBatchCandidates` on scene
  first, then `PrepareBatchExecution` on `AllowBatchExecution = false` over what
  survived. A test failing both is counted once, in the scene bucket, exactly as the
  runner counts it. These three columns model the ORDINARY batch path only, which is
  what makes them the right derivation for the pinned `skipped=` floor of the 15
  ordinary specs. For the isolated path see the next entry.
- **Batch-disabled** - declarations carrying `AllowBatchExecution = false`.
  CORRECTED BY R5 (2026-07-27). This entry used to end "These are isolated-run-only;
  no `RunTests` batch ever executes one", and the second half is no longer true. A
  `RunTests` step carrying `isolated = "true"` routes to
  `PrepareBatchExecutionIncludingFlightRestore`, whose filter is
  `AllowBatchExecution || RestoreBatchFlightBaselineAfterExecution` - so a
  batch-disabled declaration that ALSO carries
  `RestoreBatchFlightBaselineAfterExecution = true` does execute in a batch, with a
  flight-baseline quickload restored after it. Re-derived over the tree, the
  batch-disabled population splits three ways:

  | Flags | Count | Batch-reachable? |
  |---|---|---|
  | `AllowBatchExecution = false` + `RestoreBatchFlightBaselineAfterExecution = true` | 70 | Yes, on an ISOLATED batch (R5) |
  | `AllowBatchExecution = false`, no restore flag | 3 (all `Periodicity`) | No - genuinely manual-only |
  | `RestoreBatchFlightBaselineAfterExecution = true` with `AllowBatchExecution` left true | 5 (`Contracts` 2, `TestCommands` 1, `LedgerGroundTruth` 2) | Yes, on EITHER path - not counted in this column |

  Those last 5 are worth knowing about because they look like they should
  discriminate between the two paths and do not: both filters admit them, and both
  prime and restore the baseline for them, so their tallies are identical either
  way. The one place the paths differ for them is degraded - when no flight baseline
  is available, the isolated path SKIPS them with a reason, where the ordinary path
  runs them against a restore that silently no-ops - and that difference is
  fail-closed. Derive the isolated-path column with
  `hlib.derive_batch_tally(..., isolated=True)`; it is not in this table because no
  gate reads it and an ungated column goes stale.
- **Members with self-skip** - members whose body, or a helper it calls, contains an
  `InGameAssert.Skip`. This is the run-time skip surface the attributes cannot
  predict. A zero here plus a non-zero Exec column is the strongest signal a category
  will actually execute end to end. TWO CAVEATS. (1) This column is the ONLY one in
  the table not machine-gated: resolving "a helper it calls" needs a call-graph walk
  whose name resolution over-approximates, so it is a hand-verified best effort, and
  `Pipeline-Smoothing`'s entry is the known correction - it reads 1, not 0, because
  `Pipeline_Smoothing_StructuralEvent_HandlersRegistered` reaches an
  `InGameAssert.Skip` through its private `AssertHandlerRegistered` helper (see the
  bucket-A note). (2) A zero does not mean a category cannot pass vacuously - see the
  fourth trap below.
- **Driven by** - the committed scenario spec that runs this category, or `-`.

Two limits of this table, stated so nobody over-reads it:

1. A zero in "Members with self-skip" does NOT mean a category cannot pass
   vacuously. A test that walks `RecordingStore.CommittedRecordings` and asserts a
   violation count is zero PASSES over an empty store having measured nothing, and
   several do exactly that behind a silent `return` / `yield break` with a Verbose
   log instead of an `InGameAssert.Skip` - so they are reported PASSED, not Skipped,
   and no batch tally can distinguish them. The fixture is the only defence; see
   "The fourth trap" below.
2. The Exec columns are a scene-eligibility ceiling, not a promise. They say what
   the two ATTRIBUTE filters allow, which is exactly what a pinned `skipped=` floor
   can be derived from and no more.


## The table

| Category | Decls | Exec FLIGHT | Exec SPACECENTER | Exec TRACKSTATION | Batch-disabled | Members with self-skip | Driven by | Bucket |
|---|---|---|---|---|---|---|---|---|
| `AutoHireReservation` | 1 | 0 | 1 | 0 | 0 | 1 | AH-1-auto-hire-reserved-applicant (authored 2026-09-27 and LIVE-PROVEN the same day: reading run `2026-09-27_1341`, PASS attempt 1, measured the predicted `total=1 passed=1 failed=0 skipped=0`, pinned whole; re-read unchanged as AH-1's first constituent by reading run `2026-11-16_2038`). The live check for the auto-hire fix (`KerbalAutoHireApplicantPatch`, todo KSP-SETTINGS-FOLLOWUPS-2026-09-27 item 4) on the `fresh-career` host: the first applicant in roster order gets a committed future CrewHired row (the rewound state, seeded in-process), auto-hire is switched on, and the REAL stock `DefaultCrewForVessel` runs on a Mk1-3 pod two seats short. The cell asserts the prefix skipped that applicant once per short seat, `KerbalHirePatch` never refused him, he stays an Applicant and unseated, nobody is seated twice, and every seat is filled by the kept crew plus one hire per short seat; everything is reverted in its finally. Its OWN category so no pinned tally moves. The cell self-skips off career or at the crew limit | A |
| `AutoMergeCommit` | 1 | 0 | 0 | 0 | 1 | 1 | H67-automerge-commit-isolated (ISOLATED, LIVE-PROVEN 2026-09-06, run `2026-09-06_2016`: PASS attempt 1, 55 s wall, every verifier PASS or SKIPPED, `BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=AutoMergeCommit scene=FLIGHT` pinned whole. EXECUTED 1 of 1. H21's scene-exit seam with `autoMerge` FLIPPED ON, over the ORBITING `gs2-orbital-stack`: stock save-and-exit out of FLIGHT commits SILENTLY and at FULL FIDELITY, keeping the committed leaf's `VesselSnapshot` and spawn-at-end eligibility. The host is DICTATED by the cell, whose own skip says only an ORBITING vessel produces the stable-terminal shape `CommitTreeSceneExit` preserves a snapshot for - which is why this lane added the `orbiting` fixture-requirement class. All six guards were settled by host + driver as predicted, so the census rode entirely on the assertions and they held) | A |
| `AutoRecord` | 10 | 0 | 0 | 0 | 10 | 10 | H61-autorecord-isolated (ISOLATED, LIVE-PROVEN 2026-09-06, run `2026-09-06_2010`: PASS attempt 1, 82 s wall, every verifier PASS or SKIPPED, `BATCH_COMPLETE v1 total=10 passed=5 failed=0 skipped=5 category=AutoRecord scene=FLIGHT` pinned whole, `skipped=5` declared in `MEASURED_SKIPPED`. EXECUTED 5 of 10, so this is a SLICE and the category stays in bucket B on `Logistics`' precedent. The largest isolated batch in the suite, over the crewed PRELAUNCH `gs1-two-stage-pad`: launch auto-record starting exactly once, deferred EVA auto-record after a real `FlightEVA.spawnEVA`, the post-switch watch's negative case, and the two #526 pad-transient canaries. The spec header's PREDICTED 5-execute / 5-skip census held CELL FOR CELL. RESIDUE, all HOST properties and none a product claim: `AutoRecordOnPostSwitch_LandedMotion_*` and `AutoRecordOnPostSwitch_GearToggle_*` want a LANDED host, `AutoRecordOnPostSwitch_OrbitalEngineOrRcs_*` an ORBITING one, `EvaKerbalGhostHasVesselSnapshot` a MID-FLIGHT crewed one, and `EvaTwiceFromSameCapsuleProducesTwoBranches` a host with 2+ crew - `eva3-pad-3crew` would buy the last, but its launch clamps carry `RealSpawnControl_WarpToRecordingEnd_OnPad_*`'s own skip, so it trades a cell rather than closing the lane. Claims D1 `auto-record-launch` + `auto-record-eva` only: `auto-record-first-mod-switch` is NOT claimed, and the census MEASURED why - the only post-switch cell that executes here is the negative one). THREE SIBLING HOSTS were added 2026-09-07 to buy that residue from fixtures the repo already owns, each changing only the fixture so a census delta is attributable to the host alone, and ALL THREE FLEW GREEN THE SAME DAY (PASS attempt 1, every verifier PASS or SKIPPED, each pinned whole with its `skipped=` in `MEASURED_SKIPPED`): H68-autorecord-orbiting over `gs2-orbital-stack`, run `2026-09-07_1618`, 74 s wall, `total=10 passed=3 failed=0 skipped=7`, EXECUTING 3 of 10 - the ORBITING positive post-switch cell (`mode=engine situation=ORBITING autoStartCount=1`), the first orbital EVA auto-record any unattended lane has driven, and the post-switch no-op; H69-autorecord-landed over `rover-route-recorded`, run `2026-09-07_1619`, 99 s, `total=10 passed=4 failed=0 skipped=6`, EXECUTING 4 - the LANDED positive post-switch cell (`situation=LANDED autoStartCount=1`), the no-op, and both #526 canaries from LANDED including the Real Spawn Control one no clamped host can run; and H70-autorecord-pad-crew over `eva3-pad-3crew`, run `2026-09-07_1621`, 91 s, `total=10 passed=5 failed=0 skipped=5`, EXECUTING 5 including `EvaTwiceFromSameCapsuleProducesTwoBranches` for the FIRST TIME ANYWHERE (`first='Valentina Kerman' second='Bob Kerman' evaBranches=2`). H69 and H70 confirmed their headers cell for cell and string for string; H68 was REFUTED TWICE - the two-EVA cell does NOT work in orbit (the first kerbal floats in front of the hatch after the walk-clear - an INFERENCE from two different skip strings on two flights, not a logged measurement - so `spawnEVA` refuses the second EVA and H70 is the host that runs it), and its PREDICTED FAIL on `EvaKerbalGhostHasVesselSnapshot` became a measured SKIP when that cell's guard was WIDENED in `Source/` to require a crewed vessel FLYING inside an atmosphere. UNION ACROSS THE FOUR HOSTS: 8 OF 10 CELLS NOW EXECUTE SOMEWHERE. Residue reduced to TWO cells that execute NOWHERE, both HARVEST requirements: `AutoRecordOnPostSwitch_GearToggle_*` needs a LANDED craft carrying `ModuleWheels.ModuleWheelDeployment` (H69 MEASURED the rover passing its situation guard and skipping one guard later on `active landed vessel has no deployable landing-gear module the canary can toggle`, so a LANDED host is necessary but NOT SUFFICIENT), and `EvaKerbalGhostHasVesselSnapshot` needs a crewed vessel FLYING low over terrain - low enough that the EVA kerbal reaches the ground inside the cell's 10 s settle wait and its terminal reads Landed, not Splashed; a just-airborne or hovering craft over the KSC grass, not a cruise-altitude one; no committed fixture is, so a forge or a derived in-flight save sized to that bound. D1 `auto-record-first-mod-switch` is now CLOSED, claimed and measured by H68 and H69, not by H61. THE CATEGORY STAYS IN BUCKET B: no SINGLE lane drives it whole - the best is 5 of 10 - and the bucket is a per-lane property, so a four-lane union of 8 does not promote it to A. A FIFTH HOST WAS TRIED 2026-09-07 AND REFUSED: the second census ran the category over `mun-landing-recorded` (scratch CEN-5 and CEN-7, the second with a 12-step `RecordingState` dwell after StopRecording + DiscardTree) and EVERY cell skipped `recording already active`, because about 7 ms after DiscardTree the committed-tree restore re-arms and promotes the recorder again (`ArmCommittedTreeRestoreAttempt: replacing stale context ... reason=TryTakeCommittedTreeForSpawnedVesselRestore copy-on-write`). No dwell length changes that, so the seam cannot idle a committed-tree-restore host; H69 already executes the LANDED cells on `rover-route-recorded`, so no coverage is lost. Filed as `DISCARDTREE-CANNOT-IDLE-A-COMMITTED-TREE-RESTORE-HOST`. | B |
| `B9AeroParts` | 4 | 4 | 0 | 0 | 0 | 4 | PP-59-part-parity-b9aero-states (green 2026-12-25, `total=4 passed=4`; todo B9-SXT-VEN-PARTS). Four FLIGHT cells, each over EVERY loaded part that carries its module: the clips of B9 Animation Modules move or colour the part; every engine with SmokeScreen plumes lights them; the movers of the stock `FXModuleConstrainPosition` stand with their targets; the rotating ring of SXT keeps turning. Each skips without its mod | A |
| `BackgroundSeeder` | 2 | 2 | 0 | 0 | 0 | 2 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 2; the residue is the seed cell, which wants stateful parts the 1-part pod host does not carry) | B |
| `BgSoiCrossingPlayback` | 3 | 3 | 0 | 0 | 0 | 3 | SOI-3-bg-probe-mun-exit-on-rails (authored 2026-11-20 by test gap batch 3, never flown: three FLIGHT cells over the committed recording of a decoupled background probe that crossed the Mun SOI exit on rails, one Mun -> Kerbin seam with the two checkpoint sections touching at it, continuity across it on live bodies, and playback plus the map display segment on Kerbin after it. Every cell self-skips without the subject, so the interim pin `total=3 passed=[1-9][0-9]* failed=0` proves it. Its own category so S1.8's whole `SoiCrossingPlayback` tally does not move) | A |
| `Bug289` | 2 | 2 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips) | A |
| `CheatMenuBlocks` | 10 | 4 | 9 | 3 | 0 | 8 | CHEAT-1-cheat-menu-blocks (SPACECENTER, nightly). On 2026-12-09 todo TIMELINE-CHEAT-AND-EVA-ROWS added the Timeline cheat row cell (SPACECENTER: three cheats one after the other show as one T1 Cheat row, visible in Overview); CHEAT-1 pins `total=10 passed=9 skipped=1`. On 2026-12-08 the teleport test mode (`docs/dev/design-teleport-test-mode.md`, file `InGameTests/CheatTeleportTestModeInGameTests.cs`) added two cells: every teleport hook bound to its stock target (any scene, `bound=7/7`) and a direct `SetShipOrbitRendezvous` reaching stock outside the player scope while the same call inside it is taken over and refused (SPACECENTER); CHEAT-1 pins `total=9 passed=8 skipped=1`, the two new cells not yet flown. Authored 2026-12-07 (owner rulings 2026-12-07 on the Alt+F12 cheat menu, branch `cheat-lane`), NEVER FLOWN: `total=7` literal with the split regexed (predicted 6 / 1 with a HackGravity widget loaded, 5 / 2 without). Seven cells over the real stock entry points: every cheat patch's Harmony binding (any scene), stock's Add and Set under `Cheating` for funds, science and reputation, each change one live-only row and nothing for the next recalculation to adjust (SPACECENTER x3), the Hack Gravity widget's own methods leaving GeeASL unchanged (any scene), the Regenerate contracts decision on the live index (SPACECENTER), and a Rendezvous with a ghost map vessel refused (FLIGHT, scene-skipped on CHEAT-1; no lane hosts a ghost in flight for it yet). Its own category so no pinned `BATCH_COMPLETE` tally moves. Bucket **B** until a lane drives it whole (the FLIGHT cell) | B |
| `CheatMenuFollowUps` | 2 | 0 | 2 | 0 | 0 | 2 | CHEATDB-1-database-reload-ksc-ghosts and NCF-3-database-reload-no-fixes (SPACECENTER, operator), authored 2026-12-08 (todos CHEAT-DATABASE-RELOAD-KSC-GHOSTS and CHEAT-PHYSICS-GRAVITY-UNDETECTED, branch `cheat-leftovers`), NCF-3 LIVE-PROVEN 2026-12-25 `2026-12-25_2016` (2 / 0): `total=2` literal with the split regexed (predicted 2 / 0 on V22K's looped Kerbin flight, a KSC ghost alive). Two SPACECENTER cells: the recording-start gravity check reporting a body GeeASL changed outside Hack Gravity against the planetary system prefab, and stock's Alt+F12 Database reload with a KSC ghost alive (no Parsek exception, error or warning; meshes and materials kept; ghosts rebuilt from the reloaded prefabs). Its own category so no pinned `BATCH_COMPLETE` tally moves. Bucket **A**: its lane drives it whole | A |
| `CheckpointPlacement` | 6 | 6 | 0 | 0 | 0 | 6 | CKP-1-checkpoint-framed-orbit-placement (FLIGHT, nightly, stock-minimal, host `gloops-airshow`), authored 2026-12-19 (todo COAST-CHECKPOINT-SINGLE-FRAME-HOLD, PR #3337) and LIVE-PROVEN on its first flight `2026-12-19_2324` PASS attempt 1 (`total=6 passed=6 failed=0 skipped=0`, pinned whole). Six FLIGHT cells, each one synthetic recording with one OrbitalCheckpoint section that holds frames over a 1200 s elliptic conic around the active vessel's body, drawn through the real flight positioner and read through `TryResolvePlaybackWorldPosition`, both compared with an independent stock `Orbit` from the segment's elements: a single closing frame, frames turned 30 deg and a UT past the last frame are placed on the conic, a UT in a segment gap on the frames, and a loop over a surface-coupled body turns the conic with the planet while an orbit-only loop does not; each cell also proves the wrong surface lies far away and asserts the positioner's `OrbitalCheckpoint placement:` line. Self-skips without a ParsekFlight instance (and the loop cells on a body that does not rotate). Its own category so no other pinned `BATCH_COMPLETE` tally moves. Bucket **A** | A |
| `ChainTipBlockedGhost` | 2 | 2 | 0 | 0 | 0 | 2 | LT-5-long-tail-playback-flight (MULTI, appended 2026-11-16 by test gap audit B11 and MEASURED the same day: reading run `2026-11-16_2036`, PASS attempt 1, 122 s, `total=2 passed=2 failed=0 skipped=0` - every cell ran and passed - pinned whole. PROMOTED to bucket **A** (A3) by that run, on the promotion rule below). Was NOT DRIVEN (D18-CHAIN-SPAWN-BLOCKED-GHOST-6B4-NOOP, 2026-10-01, branch `chain-blocked-ghost`). Two FLIGHT cells that drive a throwaway probe through the production positioning of a spawn-blocked chain tip's held ghost: the orbit source must land on KSP's own `Orbit.getPositionAtUT` at two UTs 60 s apart, the hold source on the body-fixed end pose, both with the body-relative end attitude and one FloatingOrigin reapply entry. Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips without a ParsekFlight instance or an active vessel. | A |
| `ClawCouple` | 2 | 2 | 0 | 0 | 0 | 2 | H42 (flown 2026-08-28, executes 2 of 2) | A |
| `ClockCauseScope` | 1 | 1 | 0 | 0 | 0 | 1 | CLK-1-ground-station-contract-untagged (authored 2026-10-25 with the fix for CONTRACT-COMPLETED-BY-DEPLOYED-SCIENCE-TAGGED-TO-THE-FLIGHT and LIVE-PROVEN on its second flight `2026-10-25_0959`, PASS attempt 1; tally pinned whole at `total=1 passed=1 failed=0 skipped=0` on `career-earned-pad` in FLIGHT, whose one Active contract the cell needs). One FLIGHT cell: a real `SubmitScienceData` for a deployed-experiment subject, with the live tag pinned through the test seam, completes the Active contract through stock's `Complete()` from inside its own `OnScienceRecieved` fire; the clock-cause scope is open there, and the completion is untagged and in the ledger at once | A |
| `ClockJumpCrewLoss` | 1 | 0 | 1 | 0 | 0 | 0 | SOI-4-clock-jump-other-ships (sandbox) and SOI-5-clock-jump-crew-loss-career (career), both SPACECENTER, operator, authored 2026-12-22 (todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI), flown that day (build 1130ec69b), red only from the cell's own expectations, since corrected, re-flight owed: `total=1` literal with the split regexed. One cell: a pod with one kerbal hits the Mun under stock's rails warp and then, on the same clock, in the real forward clock jump; the ship gone, as many death reports in both (stock sends two for one kerbal), the kerbal Dead, and in a career the reputation taken must agree within 0.5 (the net change is logged only). Bucket **A**: its lanes drive it whole | A |
| `ClockJumpOtherShips` | 8 | 0 | 8 | 0 | 0 | 0 | SOI-4-clock-jump-other-ships (SPACECENTER, operator; two more cells 2026-12-28, todo PUT-BACK-SHIP-LOST-OUTSIDE-FLIGHT-FORGOTTEN, 8 / 0 in `2026-12-28_1905`: a ship Parsek put back that rails warp takes into the Mun leaves its lost row, and one put back under the ground leaves none), authored 2026-12-22 (todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI), flown that day 6 / 0 (build 1130ec69b; the lane is not green yet, for its other category): `total=6` literal with the split regexed until the lane's green flight. Six SPACECENTER cells on `mun-escape-probe-stack`: a real unloaded ship is taken past a sphere of influence change by stock's rails warp, put back, taken over the same time by the real clock jump, and the two orbits are compared at one UT (50 km). The forward jump past the fixture ship's own Mun exit, the forward jump over an added probe's whole Mun fly-by, and the Real Spawn Control (epoch-shift) jump into that fly-by. Then the loss rule: a probe whose path hits the Mun is gone after the warp and after the jump, a probe on that same path that a committed future flight holds and a landed probe live through the jump, and a probe that dips to 15 km over Kerbin lives through both. Expected 0 / 3 on the commit before the fix (which has the first three cells only) and 6 / 0 on the branch tip. Bucket **A**: its lane drives it whole | A |
| `Coalescer` | 2 | 0 | 0 | 0 | 2 | 2 | H62-coalescer-isolated (ISOLATED, flown 2026-09-06, executes 2 of 2 - LIVE-PROVEN on its second flight `2026-09-06_2017`, `total=2 passed=2 failed=0 skipped=0` pinned whole; the first flight on `gs1-two-stage-pad` read `passed=0 skipped=2` because gs1's first stage lights the engine, so the host is now the derived `coalescer-pad`, gs1 with the decoupler moved into the first stage. A REAL controlled-decoupled split over a host carrying PRELAUNCH + an engine + 2 command modules + a decoupler IN THE NEXT STAGE: the live seed residual decision line with numeric `seedLiveRootDist=` / `propagatedResidual=`, and the child's `ParentAnchorRecordingId` stamped at the focused parent at split time. Both cells executed as predicted once the stage order matched. Claims D5 `controlled-decoupled-child` only - `crash-coalescing` is NOT claimed, because neither cell crashes anything) | A |
| `ContractPack` | 3 | 0 | 3 | 0 | 0 | 3 | CCR-1-contract-pack-across-rewind (SPACECENTER, operator, `modded-discovery`), authored and LIVE-PROVEN 2026-12-28 (`_1401`, todo STRATEGIA-SUPPORT), pinned whole: `total=3 passed=3 failed=0 skipped=0`. Three cells at the end of the lane: Contract Configurator's two offer checks carry Parsek's postfix, each test contract is open once under the guid the timeline accepted, and a recalculation changes nothing. Every cell skips without the mod, the last two without the lane's steps | A |
| `ContractReachedOutcome` | 2 | 2 | 0 | 0 | 0 | 2 | L12-contract-reached-outcome-blocks-fail (authored 2026-10-24 with the fix for CONTRACT-FAIL-AFTER-REACHED-COMMITTED-OUTCOME and LIVE-PROVEN on its first flight `2026-10-24_1624`, PASS attempt 1; tally pinned whole at `total=1 passed=1 failed=0 skipped=0` on `career-earned-pad` in FLIGHT, whose one Active contract the first cell needs; the pin moved to `total=2` with the second cell, flown `2026-10-24_1657` PASS attempt 1, 2 of 2). Cell 1: a committed completion one second behind the clock, then stock's own deadline expiry through the update daemon and stock's public `Fail()`, both refused with the contract still Active and the pools unchanged. Cell 2 (STALE-OFFER-RE-ACCEPTABLE-AFTER-FLIGHT-PASSES-COMMITTED-RESOLUTION): a committed accept and completion behind the clock for a live Offered contract, then the cutoff recalculation takes the offer off the board | A |
| `Contracts` | 2 | 2 | 0 | 0 | 0 | 2 | LT-3-long-tail-career-flight (MULTI, authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2035`, PASS attempt 1, 64 s wall, every verifier PASS or REPORT, every per-constituent `BATCH_COMPLETE` line matched verbatim. Predicted on the 2026-09-07 second census (scratch CEN-1, run `2026-09-07_2007`) at 2 of 2 - the whole category with zero skips, at FLIGHT on the `career-earned-pad` career, which is what both cells' career-only guards want and what no sandbox host could give them - and the flight measured that line exactly. The FIRST execution of either cell anywhere; PROMOTED to bucket **A** (A3) by that flight, on the promotion rule below: the tally is pinned whole AND the lane drove the category whole at its own boot) | A |
| `ConverterJumpLab` | 5 | 0 | 5 | 0 | 0 | 4 | LAB-1-converter-jump-lab-ledger (authored 2026-10-17, branch `claude/lab-isru-drill-coverage-5oq37h`, LIVE-PROVEN the same day, run `2026-10-17_0622` PASS attempt 1, tally pinned WHOLE at `total=5 passed=5 failed=0 skipped=0`) on `fresh-career` at the Space Center. Five SPACECENTER cells for TA-6 and LAB-SCIENCE-NEVER-LEDGERED: after the real forward and epoch-shift jumps an unloaded drill, ISRU and lab each owe the jumped time on top of what they owed before (never-ran and non-converter fields untouched; the opposite until the owner ruling of 2026-12-29); the stock converters are known by name and save their clock under the key the shift of a ship put back reads; a stock `RecoverScienceLabs` lands one ownerless `ScienceLabEarning` row a recalc keeps; the capture pair is attached to both stock payouts | A |
| `CrewModHire` | 2 | 0 | 2 | 0 | 0 | 2 | CRM-3-crew-mod-hires (todo CREW-MODS-SKIP-THE-KERBAL-RULES; LIVE-PROVEN 2026-12-29 (run 2026-12-29_1329 PASS)). Two SPACECENTER cells, each skipped without its mod: the Hire buttons of Ship Manifest and TRP-Hire refuse when a later cost needs the money, else each kerbal has a hire row and the price is on the timeline once | A |
| `CrewManifest` | 1 | 1 | 0 | 0 | 0 | 1 | CRM-1-crew-manifest-kerbal-holds (MULTI; todo CREW-MANIFEST-SKIPS-THE-KERBAL-RULES; LIVE-PROVEN 2026-12-29 (run 2026-12-29_0858 PASS)). One FLIGHT cell, skipped without the mod: its Add, Fill Vessel, Transfer and roster editor pass over or refuse a held kerbal, a kerbal it makes gets a free hire row, and one it takes out during a recording is noted as alive | A |
| `CrewReservation` | 16 | 15 | 6 | 5 | 0 | 13 | H31 (the sixteenth cell, a mod's cockpit hatch and a held kerbal, 2026-12-28, flown `2026-12-28_1353`) | A |
| `CrewReservationLive` | 2 | 2 | 2 | 2 | 0 | 2 | LT-4-long-tail-route-flight (MULTI, added as a fourth constituent 2026-09-08, flown run `2026-09-08_1040`, executes 2 of 2 - the whole category at FLIGHT with zero skips. The census that found the host is CEN-9 (scratch, run `2026-09-08_1029`) on `depot-route-recorded`, whose store carries THREE committed recordings with a non-zero `SpawnedVesselPersistentId` that survives the load-time spawn reconcile - the one thing both cells short-circuit on, and the thing five earlier hosts did not have. CEN-10 (`2026-09-08_1030`) read the same 2 of 2 on `bdock-recorded`, so the property belongs to RECORDED stores rather than to `depot-route-recorded` alone. THE B1 READING WAS WRONG IN ITS SCOPE, not in its mechanism: the corpus writer still authors no spawned pid (`RecordingBuilder.WithSpawnedPid` has zero callers), but a recorded fixture is not an authored corpus, and the second census had only ever asked injected and career hosts. PROMOTED to bucket **A** (A3) by that flight, on the promotion rule below: the tally is pinned whole AND the lane drove the category whole at its own boot) | A |
| `DataHealth` | 4 | 4 | 4 | 4 | 0 | 0 | H14 | A |
| `DecouplerShroud` | 3 | 3 | 0 | 0 | 0 | 3 | PP-93-part-parity-decoupler-shroud (operator, `modded-procedural`), authored 2026-12-28 and not flown (todo DECOUPLER-SHROUD-SUPPORT); `total=3` literal, the split regexed until its first green flight. Three FLIGHT cells over every loaded decoupler (the first leaves out those another mod shapes): the saved shroud stands in its size and texture and leaves on its event; none when it is switched off; the mod's own decoupler in its own diameter. Each skips without the mod | A |
| `DeployLimitGhost` | 1 | 0 | 1 | 0 | 0 | 1 | BAY-1-runway-cargo-bays (nightly), added 2026-12-30, NOT FLOWN YET (todo DEPLOY-SLIDER-MOVED-IN-FLIGHT). One SPACECENTER cell: every loaded part with a Deploy Limit slider, its ghost moved by the event against a ghost built at that limit, shut against a shut one, and restarted against the old one. Skips without such a part | A |
| `DeployedScienceGhost` | 1 | 1 | 0 | 0 | 0 | 1 | LT-5-long-tail-playback-flight (MULTI, appended 2026-11-16 by test gap audit B11 and MEASURED the same day: reading run `2026-11-16_2036`, PASS attempt 1, 122 s, `total=1 passed=1 failed=0 skipped=0` - every cell ran and passed - pinned whole. PROMOTED to bucket **A** (A3) by that run, on the promotion rule below). Was NOT DRIVEN (branch `deployables-lanes`, 2026-09-28). One FLIGHT cell: every Breaking Ground deployed-science part (the eight `SquadExpansion/Serenity/Parts/DeployedScience` parts) builds a ghost from its PartLoader prefab whose deploy animation is sampled with at least one moving transform (the ladder the operator's run `logs/2026-09-28_2231_deployables` measured on all eight). Skips naming the reason when Serenity is not installed. Its OWN category so no pinned tally moves | A |
| `DisabledHoverEcho` | 1 | 1 | 1 | 1 | 0 | 1 | LT-1-long-tail-flight (MULTI, added as a 31st constituent 2026-09-08, flown run `2026-09-08_1041`, executes 1 of 1 - the whole category at FLIGHT with zero skips. Its cell measures an IMGUI hover, which Unity samples from the OS pointer, so nothing inside the engine can fake it and an unattended batch used to read "not measured" and skip; the cell now PARKS the OS pointer over its own probe button for the measurement (Windows `user32` `SetCursorPos` through a P/Invoke inside the test, previous position restored in the `finally`) and every failure mode - not Windows, no usable `user32`, no game window handle - degrades to "not placed" and leaves the original skip. Measured 1 of 1 by census CEN-12 (scratch, run `2026-09-08_1035`) on `gloops-airshow`, the lane's own host. THE B5 READING - "interactive-only, nothing available" - was a bound on the SEAM, and the seam was the wrong place to look: no harness verb can move the pointer, but the test process is inside the same window and can. PROMOTED to bucket **A** (A3) by that flight, on the promotion rule below. The self-skip column stays 1: the placement can still fail and the skip is what it falls back to) | A |
| `Diagnostics` | 6 | 6 | 3 | 3 | 0 | 1 | H27 | A |
| `DMagicPartModules` | 5 | 5 | 0 | 0 | 0 | 5 | PP-27-part-parity-dmagic-states (LIVE-PROVEN `2026-12-22_0423`, 5 / 0; todo DMAGIC-SCIENCE-REPLAY). Five FLIGHT cells over the loaded DMagic Orbital Science parts, built through the real ghost pipeline from a one-part snapshot: every part whose clip is installed opens on its event over the clip's length and folds again; the one-shot clips (drill, laser, neutron source, X-ray) play once and hold their end; a stowed signals dish hides its objects and shows them when it opens; the anomaly scanner's dish turns and its camera swings out; the bathymetry scanner's lamps follow the light events. Every cell self-skips without the mod. A Universal Storage part whose clip is in that mod's own bay model is left out, with a log line. Its own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `DockRotate` | 4 | 4 | 0 | 0 | 0 | 4 | PP-120-dock-rotate-turns (todo DOCK-ROTATE-TURNS; green 2026-12-29 `2026-12-29_1623`). Four FLIGHT cells, skipped without the mod: two docked ships, a motor and a hanging motor turned by the mod, each beside its ghost; two ships it welds stay one recording and their ghost closes the gap of the ports | A |
| `DockingPortTurns` | 3 | 3 | 0 | 0 | 0 | 3 | PP-119-docking-port-turns (todo DOCKING-PORT-TURNS; green 2026-12-28 `2026-12-28_2007`) and its twin without KSPCommunityFixes, NCF-4-docking-port-turns-no-fixes (green 2026-12-28 `2026-12-28_2143`). Three FLIGHT cells on two docked ships: turned at either port, each ghost stands as the ships do through the turn and at a loop's next pass; an undock in the middle of a turn ends it; both recorders write a turn | A |
| `EasyVesselSwitch` | 2 | 0 | 0 | 0 | 2 | 2 | EVS-1-easy-vessel-switch-clicks, isolated (todo EASY-VESSEL-SWITCH-SKIPS-GATES; flown green 2026-12-28). Two FLIGHT cells, skipped without the mod, between the flown ship and a part taken off it: the mod's click on another ship is refused in a Re-Fly, switches by itself when nothing is to be decided, and from a switch segment after that segment is decided; in a watch its camera click leaves the camera on the ghost and its switch click ends the watch first | A |
| `EmptiedPartTextures` | 1 | 1 | 0 | 0 | 0 | 1 | PP-169-replays-keep-unloaded-part-paint (todo KOE-STRIPS-GHOST-PART-TEXTURES; flown green 2026-12-29). One FLIGHT cell over every loaded part: its ghost keeps its paint when a stand-in for Kerbal OverEngineering unloaded the part's textures, and loses it with Parsek's request switched off | A |
| `EscClose` | 7 | 7 | 1 | 1 | 0 | 5 | ESC-1-esc-closes-windows (four dialog cells 2026-12-22, `DialogEscapeInGameTests`, flown 2026-12-22 7 of 7: Esc and Continue Flying on the Revert during Re-Fly dialog, Esc on the Seal confirmation, Esc on the merge dialog of a held-back scene exit, each leaving no input lock, no paused flight and no empty vessel id table; authored 2026-11-30, branch `esc-close-windows`, todo ESC-CLOSES-WINDOWS; a third cell 2026-12-01, todo PARSEK-DIALOG-BEHIND-WINDOWS: a FLIGHT cell raises a Parsek-named probe dialog over the main window and the Timeline and proves both step aside while it stands and draw again once it closes, and a probe under the cursor ghost menu name leaves them drawn; self-skips without a live ParsekUI and ParsekFlight). A FLIGHT cell walks the Esc key over live Parsek windows on the gloops-airshow host: the window opened last closes first, a press matched against the drawn rects raises the window under it, a focused text field and a real stock PopupDialog each take the press with nothing closed, the main window closes last and, in front, closes everything (self-skips without a live ParsekUI and ParsekFlight). A scene-agnostic cell pins both stock Esc readers' swallow prefixes attached. Its own category for the standing reason (a cell in an existing category moves a pinned tally) | A |
| `EvaSpawnPosition` | 2 | 2 | 0 | 0 | 0 | 2 | H20 | A |
| `FairingGhostVisual` | 2 | 2 | 0 | 0 | 0 | 2 | FGV-1-fairing-ghost-visual (authored 2026-11-07, flown green twice in its one-cell shape, interim pin `total=2`). Two FLIGHT IEnumerator cells. The first spawns four small stock fairing vessels co-orbital with the active vessel (closed nose, interstage truss, open top, colour variant), builds each one's Parsek ghost from the real vessel's own backup snapshot beside it, and photographs the pair intact, after stock `DeployFairing` + `ApplyFairingJettisonedState`, and (interstage only) after separation, then with a ghost rebuilt from the post-separation snapshot, comparing truss pieces and base-ring texture. The second does the same for a Making History engine plate (shroud + mount pattern) and an LV-T45 engine shroud, into `Screenshots/fgv-*.png`. A visual-confirmation lane: its product is the images. Self-skips without an orbiting host or the stock fairing parts | A |
| `FarWatch` | 12 | 12 | 0 | 0 | 0 | 11 | FW-20-far-watch-ingame-category (authored 2026-11-28, branch `far-watch-ingame`; 2027-01-01: a twelfth cell, `MapKeepsTheWatchedShipAndTheCommNetView`, pin `total=12 passed=10 failed=0 skipped=2` green `2027-01-01_2009`). Twelve FLIGHT cells of the far watch's camera drone (design-far-watch.md 17.3), each starting its own watch through `FarWatchController.TryStart` on a ghost the scene offers: hold watches (drone focus and hand-back, a 600-tick hold with every loaded vessel packed, no presence, `Game.Updated()` strip at the hand-over out / Following / hand-back, the camera net off an unowned ghost), follow watches on a ghost past 300 km (camera survives a skip-restore watch exit plus the ghost's retire, warp read at the ghost, navball speed), a far landed ghost's terrain, the contract fence patch points, and the completion belt refusing a mod-like parameter on the drone (`ModParameterCannotCompleteOnTheDrone`, 2026-12-08). Every cell but `ContractFencesResolve` self-skips without its ghost; on FW-20's host `TerrainUnderGhost` is expected to skip | A |
| `FelineRoverParts` | 7 | 7 | 0 | 0 | 0 | 7 | PP-125-part-parity-feline-states (six cells flown green 2026-12-28, all seven 2026-12-29; todos FELINE-ROVER-PARTS, FELINE-ROVER-HITCH). Seven FLIGHT cells over the loaded Feline Utility Rovers parts: every part with a cover, mount, lamp look or tank label beside a real spawned one, as built and after a change; the fields Parsek reads; the bay docking port's height; a real rotor without its speed curve; every rotor at its engine's power; every lamp on its own switch, its light beside the real one's; hitches bent beside their ghosts. Skips without the mod | A |
| `FinalizeBackfill` | 8 | 8 | 0 | 0 | 0 | 0 | H10 (the eighth cell, TERMINAL-ORBIT-OLDER-THAN-LAST-BURN, added 2026-12-08, flown green `2026-12-08_1958`) | A |
| `FinalizeLimbo` | 2 | 2 | 0 | 0 | 0 | 2 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips) | A |
| `FireflyGhost` | 4 | 4 | 0 | 0 | 0 | 4 | PP-73-firefly-flames-beside-real (FLIGHT, operator tier, `modded-bluedog`), flown green 2026-12-25 (`2026-12-25_0226`, todo FIREFLY-ON-GHOSTS), executes 4 of 4. The mod Firefly's flames on a ghost: the active ship and Bluedog's Apollo pod burned through Firefly's own override beside their ghosts in one frame (added light within half and double, particles within 0.7 and 1.4), the smoke's life on a moving ghost, no flame shape drawn as hull. Every cell skips without Firefly | A |
| `FireflyGhostCost` | 1 | 1 | 0 | 0 | 0 | 1 | PP-76-firefly-ghost-frame-time (FLIGHT, operator tier, `modded-bluedog`), flown green 2026-12-25 (`2026-12-25_0245`, todo FIREFLY-ON-GHOSTS), executes 1 of 1. Frame time of 1 and 4 ghosts burning with Firefly's flames and a full smoke trail at 60, 500 and 2000 m against the same ghosts dark. Its own category because it lifts the frame cap. Skips without Firefly | A |
| `Flight` | 2 | 2 | 0 | 0 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips) | A |
| `FlightGhostPosition` | 3 | 3 | 0 | 0 | 0 | 3 | GPOS-1-kerbalx-ascent-ghost-position (FLIGHT), wired 2026-11-20 (test-gap Batch 3, todo FLIGHT-GHOST-POSITION-LANES-2026-11-20, branch `test-gaps-b3-ghost-pos`) and LIVE-PROVEN on its first flight `2026-11-20_2302` (`total=3 passed=2 failed=0 skipped=1`, pinned whole), and GPOS-2-eva-chute-relative-ghost-position (FLIGHT), wired 2026-11-21 (branch `test-gaps-gpos2`, never flown, interim pin) as the host for the `relative-anchor` cell GPOS-1 skips (EVA-4's EVA kerbal on its anchor-local Relative section). V23M-mun-landing-player-loop carried the step too until 2026-11-21, when it was dropped by owner ruling (its host's stock wheel NRE storm aborts a three-cell batch). Three FLIGHT cells, one per recorded surface (`absolute`, `parent-anchored`, `relative-anchor`), that resolve each live flight ghost at the UT the engine plays it at and compare its rendered root with the recorded body-fixed place through `RouteGhostPlacement`'s comparator (pure core `FlightGhostPosition`, xUnit `FlightGhostPositionTests`). Its own category so no other pinned `BATCH_COMPLETE` tally moves. Each cell self-skips when it compared nothing, which each driving lane reds by requiring `passed=` of at least 1 and the compared summary of the surface it flies. Bucket **A** on the interim standing | A |
| `FlightIntegration` | 5 | 5 | 0 | 0 | 0 | 0 | H17 (pinned whole `total=5 passed=5` since 2026-12-08: the EVA construction pick-up scope cell, todo SEALED-FATE-RULINGS-2026-11-30) | A |
| `ForeignAnchor` | 1 | 1 | 0 | 0 | 0 | 1 | PRB-1-probes-released-one-by-one (MULTI, FLIGHT, operator), authored 2026-12-27 and LIVE-PROVEN the same day (`2026-12-27_0619`): `total=1 passed=1 failed=0 skipped=0`, pinned whole. Before that not driven (looped station dock step 4, 2026-12-11, branch `looped-dock-step4`, todo LOOPED-DOCK-LIVE-STATION). One FLIGHT cell, `ForeignAnchorSectionLive`: with a second loaded vessel outside the recording tree within 2300 m of the active vessel, a transient recorder over a scratch tree offers it as a `ForeignLive` anchor candidate with its launch guid, resolves its pose from the live vessel transform, stamps a pid-only Relative section with both surfaces and one FOREIGN_ANCHOR entry, and the anchor-local offset put back through the pose lands on the active vessel. Self-skips without such a vessel. Its OWN category so no pinned `BATCH_COMPLETE` tally moves. The natural host is a flight just after an undock or a rendezvous (BDOCK-1 after its undock, which today has no RunTests step); NEVER FLOWN. Bucket **C** until a lane drives it | A |
| `ForwardRender` | 1 | 1 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `FreeTechUnlock` | 1 | 0 | 1 | 0 | 0 | 1 | AH-1-auto-hire-reserved-applicant (MULTI, appended 2026-11-16 by test gap audit B11 and MEASURED the same day: reading run `2026-11-16_2038`, PASS attempt 1, 45 s, `total=1 passed=1 failed=0 skipped=0` - the cell ran and passed - pinned whole. PROMOTED to bucket **A** (A3) by that run, on the promotion rule below). Was NOT DRIVEN (FREE-TECH-NODE-LOST-AFTER-REWIND, 2026-10-28, branch `fix-free-tech-row`). One SPACECENTER cell that calls stock `ResearchAndDevelopment.UnlockProtoTechNode` on a locked tree node with the free-unlock capture's subscribers swapped for a probe (nothing reaches the career's recorder or ledger), asserts one capture, asserts a repeat call on the now-Available node captures nothing, and restores the node's proto entry in a finally. Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips without the R&D singleton, the tech tree, or a locked node. | A |
| `FrozenCrewThawed` | 1 | 1 | 0 | 0 | 0 | 1 | FRZ-1-frozen-crew-across-rewind (todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD; passed, 2026-12-28_2155). One FLIGHT cell, skipped without DeepFreeze or USI Life Support and on any other ship: the three kerbals thawed on the ship that came back sit in the part they were frozen in, as living crew | A |
| `GameActionsHealth` | 4 | 4 | 4 | 4 | 0 | 3 | B10 / L1 | B |
| `GhostAudio` | 12 | 11 | 3 | 2 | 0 | 1 | H30 | A |
| `GhostCables` | 2 | 2 | 0 | 0 | 0 | 2 | PP-117-tether-lines-and-cables-in-replays (FLIGHT, operator, `modded-parts`), authored 2026-12-28 (todo KSP-TETHERS-NOT-ON-REPLAYS): LIVE-PROVEN the same day (`2026-12-28_2308`): `total=2 passed=2 failed=0 skipped=0`, pinned whole. A cable of KSP Tethers from the recorded ship to another one is written when clipped on, shortened and let go (skips without the mod), and a recorded one is drawn between two ghosts at its moments only | A |
| `GhostChains` | 4 | 4 | 4 | 4 | 0 | 4 | H50 (flown 2026-08-28, executes 4 of 4) | A |
| `GhostCommNet` | 9 | 5 | 0 | 4 | 0 | 9 | CN-1-ghost-commnet-relay (FLIGHT) and CN-1T-ghost-commnet-relay-ts (TRACKSTATION), both LIVE-PROVEN 2026-09-26 (reading runs `2026-09-26_1130` / `_1131`, PASS attempt 1), over the `ghost-commnet-relay` preset (three copies of one RC-L01 + RA-2 relay craft on a Kerbin-synchronous orbit: A crewed with a Pilot over the KSC, B playback-disabled, C looped with its real run over). The ghost CommNet relay / control point of design 15.6: a synthetic three-node route with a negative control, a per-node state check against the scene's position resolver and derived powers, the REAL registered nodes carrying a free endpoint home only through themselves (the node taken out cuts it off; a control-source node is the endpoint's closest control source), the preset's operator rulings (A multi-hop control source, B registered while hidden, C unregistered), and a FLIGHT cell for an active vessel linked only to ghost relays, which skips on these lanes' pad vessel (it links KSC directly). Its OWN category for the standing reason (a cell added to `MapPresence` would move H28's pinned tally). Measured split per lane 4 passed / 5 skipped, as predicted, and pinned whole by both specs. Stays bucket **B** (B7) on the promotion rule: each lane drives a scene SLICE (4 of 9; the other scene's 4 cells scene-skip), and `ActiveVesselControlPathUsesGhostRelay` skips on both hosts, so no lane drives the category whole | B |
| `GhostCommNetLive` | 3 | 3 | 0 | 0 | 0 | 3 | CN-2-ghost-commnet-live-probe (authored 2026-09-26 and LIVE-PROVEN the same day: reading run `2026-09-26_2030`, the first flight, PASS attempt 1, `total=3 passed=3 failed=0 skipped=0` as predicted, pinned WHOLE off it). The ghost CommNet relay of design 15.6 from a REAL live vessel's own CommNet node: `duna-park-probe`'s uncrewed DD1, warped to where Duna hides every home from it, with the `ghost-commnet-live` preset's three recordings on its own orbit. The probe's `ControlPath` / `IsConnectedHome` go through the limb relay ghost and are cut without it (scenario 1), a crewed RC-L01 ghost with no relay is its control source when no path home exists (scenario 3), an occluded relay ghost links it but carries nothing home (scenario 8). Its OWN category so `GhostCommNet`'s `total=9`, pinned whole by CN-1 / CN-1T, does not move. Every cell self-skips outside its preset | A |
| `GhostCommNetTimeline` | 3 | 3 | 0 | 0 | 0 | 3 | CN-3-ghost-commnet-timeline-warp (authored 2026-09-26 and LIVE-PROVEN the same day: first flight `2026-09-26_2034` PARSEK-FAIL(expectation) on the spec's held-window tokens alone with all three cells passing, reading run `2026-09-26_2053` PASS attempt 1, `total=3 passed=3 failed=0 skipped=0` as predicted, pinned WHOLE off it). A relay's recorded timeline through a real rails warp over the `ghost-commnet-timeline` preset on `gloops-airshow`: after the warp the cells read what each transition left - an HG-5 deployable relay relaying from its recorded deploy event (scenario 9), a relay whose recording ended Destroyed holding no node (scenario 10), a relay whose Orbiting end fell inside the warp spawned and carrying its own stock CommNet node with no ghost node beside it (the hand-off half of scenario 1: the warp-deferred spawn is retried and succeeds in the same frame at EndUT, so no node is ever held and scenario 16's held position is unit-tested only); the transitions themselves are the lane's log contract. Its own category for the same reason. Every cell self-skips outside its preset | A |
| `GhostContrails` | 3 | 3 | 0 | 0 | 0 | 3 | PP-164-contrails-behind-replays (FLIGHT, operator tier, `modded-planes`; todo CONTRAILS-ON-REPLAYS), green 2026-12-30_1401, pinned `total=3 passed=3`. The trails of the mod Contrails: behind the watched replay beside the real plane's nozzles, six stand-in jets for who gets one and when it ends, the time of a frame. Every cell skips without the mod | A |
| `GhostFireReach` | 1 | 1 | 0 | 0 | 0 | 1 | GFR-1-ghost-fire-reach-frame-time (FLIGHT, operator tier, stock-minimal), authored 2026-12-16, NEVER FLOWN (todo REENTRY-FIRE-300M-REACH), interim pin `total=1`. One FLIGHT cell that times 1 and 4 burning ghosts at 250, 550, 1150 and 2200 m with no fire, with the old 300 m reach and with the shipped reach, asserts what was drawn and writes the milliseconds. Its own category because it lifts the frame cap. Self-skips without an atmosphere or a stock AerodynamicsFX | A |
| `GhostFxIntegrity` | 3 | 3 | 0 | 0 | 0 | 3 | FXR-1-ghost-engine-fx-across-refly-and-retry (FLIGHT, operator tier), authored 2026-11-16 (todo NEXT-TESTS-TO-BUILD-2026-11-11 item 7, audit B8, branch `fx-across-refly`), NEVER FLOWN: `total=3` literal with the split regexed, run three times on `refly-split-crewed-merged` (after an InvokeRewind, after a Retry-from-launch revert, after the merge with FLIGHT re-entered on the Probe by SaveGame + LoadGame `focusPid`). Three FLIGHT cells over the live ghosts: every engine's plume power matches the power the recording's applied part events give it (pure core `GhostFxIntegrity.ExpectedEnginePower`), every engine / RCS particle system and KSP emitter is owned by exactly one live ghost with no unowned `Parsek_Timeline_` root, and no live ghost replays a superseded or retired recording (xUnit `GhostFxIntegrityTests`). Its own category so no other pinned `BATCH_COMPLETE` tally moves. Each cell waits for a rebuilt ghost after the batch-start teardown and self-skips when it judged nothing, which the lane reds by requiring `passed=` of at least 1 in every session. Bucket **A** on the interim standing (wired, `total=` literal, split regexed until the reading run) | A |
| `GhostKasLinks` | 4 | 4 | 0 | 0 | 0 | 4 | PP-118-kas-links-in-replays (FLIGHT, operator, `modded-parts`), authored 2026-12-28 and LIVE-PROVEN the same day (`2026-12-28_1830`): `total=4 passed=4 failed=0 skipped=0`, pinned whole (todo KSP-TETHERS-NOT-ON-REPLAYS). A KAS pipe, winch cable and hose between the recorded ship and another one is written when linked and unlinked and its drawn copy compared piece by piece with the mod's own (skip without the mod), and a recorded pipe joins two ghosts from either of the two recordings | A |
| `GhostLifecycle` | 17 | 15 | 0 | 2 | 0 | 17 | LT-5-long-tail-playback-flight (MULTI, authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2037`, PASS attempt 1, 72 s wall, every verifier PASS or REPORT, both per-category lines matched verbatim. Predicted on the 2026-09-07 second census (scratch CEN-3, run `2026-09-07_2008`) at 4 of 17 over `gloops-airshow` + the `part-showcase` preset with a TimeJump to UT 55, so the showcase ghosts are spawned and five seconds into playback when the batch fires. MOVED OUT OF LT-1 in the same commit: LT-1's host has a corpus but nothing PLAYING at its batch UT, where it measured 2 of 17, so the category now sits on the lane that gives its cells active ghosts. The 13 skips want a loop recording (M1 owns loop units) or two overlapping recordings of one vessel - see the 2026-08-04 body read below, whose ~4-of-17 prediction this host MEASURES at exactly 4. A SLICE at 4 of 17, so the promotion rule below does NOT fire and the bucket stays **B** on `Logistics`' standing precedent, with the residue named here) | B |
| `GhostLighting` | 1 | 0 | 0 | 0 | 1 | 1 | LGT-1-ghost-lighting-night (pad) and LGT-2-ghost-lighting-orbit-shadow (orbit), authored 2026-11-30 for todo GHOST-LIT-IN-PLANET-SHADOW and LIVE-PROVEN the same day (`2026-11-30_1745`, `_1744`, PASS attempt 1, isolated RunTests, `total=1 passed=1 failed=0 skipped=0` pinned whole on both). One isolated-only FLIGHT cell (it warps the clock; the runner restores the FLIGHT baseline after it): a ghost of the active vessel built from its own snapshot stands on the vessel's pose and each is drawn alone, through a copy of the flight camera and on the final screen frame, with the sun up and again after the cell warps the vessel past the stock sunlight fade; the brightnesses must match in both. Its own category so no pinned tally moves. Self-skips without a loaded active vessel that is landed or in a stable orbit | A |
| `GhostMap` | 30 | 20 | 0 | 10 | 0 | 15 | S1.6, H44 (TRACKSTATION slice, flown 2026-08-28, executes 9 of 25 - the WHOLE TS slice, zero run-time skips). 26 since 2026-12-04: the FLIGHT probe-lens cell `ProbeLens_SamplesLiveFaithfulGhostAcrossFrames` (todo S16-PARITY-SAMPLES-NOTHING), and 28 on the `multiplayer` branch with the two P3-01 `GhostMapPrimitiveRuntimeTest` cells (FLIGHT and TRACKSTATION), flown green 2026-11-16 by H44 and S1.6 at 27 without the probe-lens cell; 29 since 2026-12-22 with the FLIGHT cell `ForeignPoseIsDrawn` (multiplayer R3W-33); flown green at 29 the same day by S1.6 (`2026-12-22_0445`) and H44 (`2026-12-22_0447`); 30 since 2026-12-23 with the FLIGHT cell `StyledGhostMapVesselKeepsColor` (multiplayer R3W-18); flown green at 30 the same day by S1.6 and H44 | B |
| `GhostMapLoad` | 2 | 2 | 0 | 0 | 0 | 1 | GC-4-vessel-cycle-skips-ghost-marker (FLIGHT, nightly), authored 2026-12-05 with todo GHOST-MAP-VESSEL-NEVER-LOADED and NOT FLOWN: on GC-4's host the chain tip's map marker `Ghost: CTD Target` sits about 140 m ahead of the Kerbal X, inside stock's default orbit load range. `GhostMapVesselNearActive_NeverLoads` finds the nearest ghost map vessel inside stock's default load range (self-skips with that reason when there is none), asserts its own load ranges are zero, that it stays unloaded and out of `FlightGlobals.VesselsLoaded` for 60 frames with no `onVesselLoaded`, then calls `Vessel.Load` three times directly (refused by the belt, at most one refusal line, no inert line); `GhostMapLoadPatchesResolve` checks the `Vessel.Load` prefix and postfix and the three ghost-only contract fences are patched. Its OWN category so MapPresence's H28 tally does not move. Pinned `total=2` with the split regexed (interim; expected passed=2 skipped=0) | A |
| `GhostMapOrbits` | 2 | 2 | 1 | 1 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 2; the map cell wants ghost map vessels, which no unattended FLIGHT batch arms). NOT an LT-2 constituent: its SPACECENTER slice measured the same skip on the census | B |
| `GhostPlayback` | 42 | 41 | 1 | 1 | 1 | 12 | S1.4, NCF-1 | B |
| `GhostReapplyFrame` | 1 | 1 | 0 | 0 | 0 | 1 | LT-5-long-tail-playback-flight (MULTI, appended 2026-11-16 by test gap audit B11 and MEASURED the same day: reading run `2026-11-16_2036`, PASS attempt 1, 122 s, `total=1 passed=1 failed=0 skipped=0` - every cell ran and passed - pinned whole. PROMOTED to bucket **A** (A3) by that run, on the promotion rule below). Was NOT DRIVEN (GHOST-SURFACE-HEIGHT-FLICKER-ON-PORTRAIT-FRAMES, 2026-09-28, branch `ghost-ground-flicker`). One FLIGHT cell that parks a probe below PQS at the active vessel's ground track through the production surface-positioning path, renders a throwaway camera between Update and LateUpdate on alternate frames (what the stock crew-portrait coroutine does) and asserts the probe draws at the same terrain-clamped altitude every frame. Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips without a ParsekFlight instance, an active vessel over PQS terrain, or a vessel within 2 km of its ground track. | A |
| `GhostSeamHandover` | 4 | 4 | 0 | 0 | 0 | 4 | SGH-1-seam-ghost-handover (FLIGHT, operator tier, stock-minimal, host `mun-landing-recorded-v4`) and SGH-2-seam-ghost-handover-career (c1-career, operator-local host `mun9-c1`), both live-proven 2026-12-17 (todo SEAM-GHOST-HANDOVER), pinned 4 / 0. Two engines play the same two recorded pieces over their seam, one hands the ghost on and one builds it, and `GhostLookComparer` compares the two objects and the two ghost states: a 15-part stock ship whose flight goes on, the same with everything switched off and then with no seed event at the seam, a transfer that throws, and every qualifying seam of the loaded save | A |
| `GhostStepCost` | 3 | 3 | 0 | 0 | 0 | 3 | PP-174-replay-step-cost-8-to-64 (FLIGHT, operator tier, stock-minimal), flown green 2026-12-31 (`2026-12-31_0425`, todo MP-GHOST-STEP-GROWS), executes 3 of 3. Three FLIGHT cells: one times Parsek's step per ghost with 8, 16, 32 and 64 copies of the flown ship, by one playback engine and by eight, and asserts every ghost stays drawn; the other holds that a drawn ghost counts as shown once, and that a ghost placed twice in a frame keeps one place entry; the third holds that launch dust pushed on every fourth frame moves as under stock's push on every frame. Its own category because it lifts the frame cap. Skips without a landed active vessel | A |
| `GhostVisuals` | 9 | 9 | 3 | 3 | 0 | 0 | H15 | A |
| `GhostWarpFx` | 1 | 1 | 0 | 0 | 0 | 1 | GWF-1-ghost-plume-under-warp (FLIGHT, operator tier, stock-minimal), authored 2026-12-02 (owner ruling 2026-12-02: a ghost's steady effects show at every warp the ghost is drawn at), LIVE-PROVEN 2026-12-02 `_2147` (PASS attempt 1): `total=1 passed=1 failed=0 skipped=0` pinned whole. One FLIGHT cell on WL-1's host: it watches a ghost with a burning engine, holds 1x, 50x and 100x rails warp for 12 frames each and requires every frame watched and shown, no FX suppression, the engine burning and its plume playing, with one picture per rate (`Screenshots/gwf-<rate>x.png`). Its own category so no pinned tally moves. Self-skips when no ghost is burning, which the lane reds by pinning `passed=1` | A |
| `GroundScienceRestore` | 1 | 1 | 0 | 0 | 0 | 1 | `RLH-3-rewind-ground-science-cluster-restored` (nightly, stock-minimal, NEVER FLOWN, authored 2026-12-11, todo REWIND-RESTORED-WORLD-PHASE-3 item 1, branch `rewind-lost-history-phase3`; `total=1` literal with the split regexed, 1 / 0 predicted). One FLIGHT cell, batch-runnable since RLH-3 (it was `AllowBatchExecution = false` when the category opened; it only reads and self-skips, so the seam's ordinary `RunTests` can run it): landed next to a Breaking Ground station a rewind replay spawned, it starts from the parts: every loaded, landed, deployed controller part has a stock cluster under its own id, every part that cluster lists names it, and every deployed experiment part in a controller's range is linked to a controller whose cluster lists it. Self-skips with no active DeployedScience or no loaded controller part (a station with no cluster fails). RLH-3 runs it after a Tracking Station Fly onto Jeb beside the station the Space Center end-spawned | A |
| `GroundedGhostHeight` | 1 | 1 | 0 | 0 | 0 | 1 | GGH-1-grounded-ghosts-stand-on-ground (stock-minimal, nightly) and GGH-2-grounded-ghosts-steam-mods (steam-mirror, operator), and since 2026-12-28 BPQ-2-burstpqs-grounded-ghosts (modded-terrain, operator, live-proven `2026-12-28_1436` 1 / 0), authored 2026-12-13 (todo GHOST-GROUNDED-LIFTED-BY-TERRAIN-FLOOR): GGH-2 live-proven `2026-12-13_1202` 1 / 0 (pinned whole); GGH-1 live-proven on the Mun `2026-12-13_1235` 1 / 0 (pinned whole; its counter-proof on the old floor read 0 / 40 ok). One FLIGHT IEnumerator cell: every live non-loop ghost on an Absolute section whose samples carry a recorded ground clearance (an EVA kerbal, a placed ground part) is drawn, after the frame, at that height above the PQS terrain within 0.05 m (negative where the terrain mesh lies below the smooth PQS surface). Self-skips when no such ghost is on screen. Bucket **A**: its lanes drive it whole | A |
| `GuiMock` | 4 | 0 | 4 | 0 | 0 | 4 | IR-19-timeline-warp-back-with-a-route-on (SPACECENTER, operator; the seam opens the Parsek window before the batch), authored 2026-12-27 and LIVE-PROVEN the same day (`2026-12-27_0432`): `total=4 passed=4 failed=0 skipped=0`, pinned whole. Before that not driven (P1 of the GUI state gallery, 2026-09-22). Appended to AH-1-auto-hire-reserved-applicant on 2026-11-16 by test gap audit B11 and removed again the same day on review, never flown: every Parsek window at the Space Center draws only behind `ParsekKSC.OnGUI`'s `if (!showUI) return;`, nothing in AH-1 raises it, and the cells would FAIL there, not skip (the no-scope cell asserts a cache built only in the draw; the Structure List apply cell finds no GUI tree). A host needs either a seam step that opens the Parsek UI (UiAction) before the batch or a cell-side `ParsekKSC.ShowUIForTesting` raise restored in a finally (todo TEST-GAP-AUDIT-2026-10-31-RESIDUE B11). Four SPACECENTER cells (five until the 2026-09-27 removal of the Career State window took its apply cell) proving the one thing no headless cell can reach: that a mocked view model, installed into a real window, is actually DRAWN, that the cache suppression holds across a live `onVesselChange` and a live ledger-invalidate dispatch, that a `SaveGame` attempt is refused while a scope is live, and that every declared suppression site is inert with no scope. Its OWN category for the standing reason - a cell added to an existing category moves a `BATCH_COMPLETE` tally committed specs pin - and it RE-OPENS the driven axis at 113 of 114, deliberately: P1 ships no lane (the gallery lanes and the `GalleryRun` batch verb are P2), so there is nothing to claim the row with yet and claiming it from an unrelated census lane would be a tally nobody measured. NEVER FLOWN - every pin in the file is a prediction, and each failure message prints what it measured so the first flight corrects a pin rather than guessing at one. The self-skip column is 5: every cell degrades to `InGameAssert.Skip` naming the missing context (no live `ParsekUI`, a window hidden by the current complexity mode, a state absent from the catalogue) rather than failing on a host it cannot use. Bucket **C** until a lane drives it | A |
| `GuiTree` | 1 | 1 | 1 | 1 | 0 | 1 | GUI-1-census-ksc (one ordinary `RunTests category="GuiTree"` step added 2026-09-11, and LIVE-PROVEN the same day: reading run `2026-09-11_0548`, PASS attempt 1, 96 s wall, every verifier PASS or REPORT, `BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=GuiTree scene=SPACECENTER` matched verbatim and now pinned WHOLE off that run. THREE EXECUTIONS READ THE IDENTICAL LINE - runs `2026-09-10_2255` and attempt 2 `_2256` first, inside a lane that read INVALID on one unrelated seam step, then `_0548` under a verdict - with the run-time self-skip NOT firing on any of them (`repaintPasses=5`, so its probe window saw a Repaint pass well inside the 240-frame budget). The lane is the KSC GUI census, so the batch runs at SPACECENTER, where the attributes derive total=1 = 0 scene-skipped + 0 batch-skipped + 1 executable - measured exactly. It draws its own probe window, so no host fixture is at stake and the census lane was the cheapest carrier rather than a considered host choice; the flights confirm that reading, since the probe drew on the one host that was tried. PROMOTED to bucket **A** by the reading run, on the promotion rule below - the tally is pinned WHOLE *and* the lane drives the category at its own boot; GUI-1 is an ordinary single-category lane, so it joins A1's path rather than A3's. The self-skip column stays 1: the cell can still give up if no Repaint arrives, and the skip is what it falls back to) | A |
| `HarvestCapScanLedger` | 3 | 0 | 3 | 0 | 0 | 3 | HV-2-scan-ledger-drill-rates (authored 2026-10-16, branch `claude/harvest-cap-scan-ledger-oo5vxg`, LIVE-PROVEN the same day: run `2026-10-16_0607` PASS attempt 1, `total=3 passed=3 failed=0 skipped=0` pinned whole) on `fresh-career` at the Space Center. Three SPACECENTER cells for the two mining rulings of 2026-10-15: a stock `ResourceMap.UnlockBiome` and a stock `UnlockPlanet` on Minmus each land one ownerless `ResourceScanUnlocked` ledger row and one event, stay locked under a recalc cut off before their UT after a rewind-style relock, and are re-applied by `PatchResourceScans` at the live clock with no second row (RESOURCE-SCAN-UNLOCKS-NOT-LEDGERED); and `FlightRecorder.ReadHarvestConverterRate` models every stock drill and ISRU prefab converter with a bounded rate, the drills' own `ModuleAsteroidDrill` / `ModuleCometDrill` reading as no output with no rock aboard (HARVEST-ROUTE-PLAUSIBILITY-CAP) and, since 2026-11-15, as a bounded rock drill at a synthetic abundance with a rock of its kind aboard (ROCK-DRILL-HARVEST-UNCAPPED; that check not yet flown). Each self-skips without Minmus, `ResourceMap` or a locked target and reverts the row, the event and the scan state. Its OWN category for the standing reason (a cell in `LedgerGroundTruth` would move HC-1's pinned tally) | A |
| `AwayDriveOrder` | 1 | 1 | 0 | 0 | 0 | 1 | PP-131-bonvoyage-drive-while-away (modded-background, operator), authored 2026-12-28 (todo BONVOYAGE-DRIVES-NOT-RECORDED), 1 / 0 live 2026-12-28 (`2026-12-28_2159`). One FLIGHT cell: gives the flown rover a BonVoyage drive order through the mod's own calls and checks that Parsek notices it; self-skips without the mod or such a rover, and leaves the order on for the lane | A |
| `AwayDriveReplay` | 1 | 1 | 0 | 0 | 0 | 1 | PP-131-bonvoyage-drive-while-away (as above), red in its first flight 2026-12-28 by the cell's own engine, fixed, 1 / 0 live the same day (`2026-12-28_2159`). One FLIGHT cell: draws the last 300 m of a committed drive with an engine of its own and checks height over the ground, nose direction, arrival at the real rover and (since 2026-12-29, 1 / 0 live `2026-12-29_0528`) that it stands there until the visit; self-skips without such a drive | A |
| `BackgroundResources` | 1 | 1 | 0 | 0 | 0 | 1 | PP-130-background-resource-processing (modded-background, operator), authored 2026-12-28 (todo BACKGROUND-RESOURCE-PROCESSING), LIVE-PROVEN 2026-12-28 (run `2026-12-28_1852`), 1 / 0. One FLIGHT cell: a supply route's own probe and writer read and take the Ore of an unloaded miner while its drills go on; self-skips without the mod or such a ship, and gives the Ore back | A |
| `CabinView` | 2 | 2 | 0 | 0 | 0 | 2 | IVA-1-cabin-view-watch-rewatch (todo IVA-VIEW-IN-WATCH; LIVE-PROVEN `2026-12-24_1345`, 2 / 0, pinned whole). Two FLIGHT cells: the interior of every loaded crew part builds with its crew and without a script, a collider or a live camera; on the flown ship the built cabin puts the eye where stock's own IVA puts it and every part of it, instruments included, stands as stock's does | A |
| `Haystack` | 3 | 3 | 0 | 0 | 0 | 3 | PP-132-haystack-go-and-terminate (same todo and lane, PASS 2026-12-28_2315). Three FLIGHT cells, skipped without the mod: its list and counts leave out a replay the Tracking Station hides; Go takes the switch rules; Terminate ends a ship recorded in the background as the Tracking Station does | A |
| `HaystackSpaceCenter` | 1 | 0 | 1 | 0 | 0 | 1 | PP-132-haystack-go-and-terminate (MULTI, todo HAYSTACK-LIST-SKIPS-THE-RULES; PASS 2026-12-28_2315). One SPACECENTER cell, skipped without the mod, which ends in FLIGHT: its Go is refused in a Re-Fly, else flies the crewed ship, which the flight takes over with a segment | A |
| `HullcamCameras` | 2 | 2 | 0 | 0 | 0 | 2 | HUL-1-hull-cameras-watch-rewatch (todo HULLCAM-CAMERAS-IN-WATCH; LIVE-PROVEN `2026-12-24_1258`, 2 / 0, pinned whole). Two FLIGHT cells: every HullcamVDS camera on every loaded part is read with a usable lens and direction; the mod's own view from the flown ship's docking port stands where Parsek places that camera, and Parsek's release gives the flight camera back. Each skips without the mod | A |
| `IdentityLoss` | 3 | 3 | 0 | 0 | 0 | 3 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 3 of 3 - the whole category at FLIGHT with zero skips) | A |
| `ImpactParts` | 2 | 2 | 0 | 0 | 0 | 2 | PP-92-part-parity-impact-states (LIVE-PROVEN 2026-12-28, pinned whole; todo IMPACT-GUN-SHOTS). Two FLIGHT cells: a ship under recording fires Impact!'s gun twice, the second time from the background, and each shot gets a recording of its own and no Rewind Point; the large spectrometer's ghost unfolds by its own event. Skips without the mod | A |
| `IncompleteBallistic` | 12 | 12 | 0 | 0 | 0 | 0 | H9 (12th cell, an open path round the live Sun ends at once, added 2026-12-23, todo SUN-ESCAPE-RUNS-TO-THE-HORIZON, not yet flown) | A |
| `FlexoTube` | 2 | 2 | 0 | 0 | 0 | 2 | PP-126-part-parity-flexible-docking-states (LIVE-PROVEN 2026-12-28, pinned whole; todo FLEXIBLE-DOCKING-TUBE). Two FLIGHT cells: the members and clips Parsek reads exist on every tube part; a real tube goes out, docks bent to a port, undocks and goes in, compared with ghosts of the same recording started with the tube in, out and docked, each also over a loop restart, and the docked ship put back has its tube as it was. Skips without the mod | A |
| `InfernalArms` | 3 | 3 | 0 | 0 | 0 | 3 | PP-101-part-parity-canadarm-states (todo INFERNAL-ROBOTICS-CONNECTION-PACKS; 3 of 3 on 2026-12-28). Three FLIGHT cells: a latching end docks another ship and lets it go through the mod's own menu methods (the dock is of kind DockingPort, the undock an ordinary one); an arm docked at both ends lets go of one (one DockedEndSwitched event, no Decoupled one, one ship); a servo in rotor mode and its ghost turn alike. Skips without the mods | A |
| `InfernalRobotics` | 1 | 1 | 0 | 0 | 0 | 1 | PP-47-part-parity-kas-ir-states (MULTI, LIVE-PROVEN 2026-12-23, pinned whole; todo INFERNAL-ROBOTICS-REPLAY). One FLIGHT cell: a real arm of an Infernal Robotics hinge, a half-size piston and a rotator held by its moving side, moved by the mod itself, read by the recorder's poll and compared with its ghost at the start, half way, at the end and from the moved snapshot. Skips without the mod | A |
| `JointBreakCheckCoroutine` | 3 | 3 | 0 | 0 | 0 | 3 | LT-5-long-tail-playback-flight (MULTI, appended 2026-11-16 by test gap audit B11 and MEASURED the same day: reading run `2026-11-16_2036`, PASS attempt 1, 122 s, `total=3 passed=3 failed=0 skipped=0` - every cell ran and passed - pinned whole. PROMOTED to bucket **A** (A3) by that run, on the promotion rule below). Was NOT DRIVEN (W8b-2 characterization of the `ParsekFlight.DeferredJointBreakCheck` coroutine, 2026-11-10, branch `refactor-w8b2-joint-break`). Three FLIGHT cells that drive the real coroutine over a synthetic parked split recorder marked destroyed, never the live one: the no-recorder skip with every split-state field cleared by the finally block, a decouple-only check with no new vessel (WithinSegment, one PartDestroyed segment event per Decoupled event among the last five part events, newest first), and a decouple-only check over a destroyed decouple-captured child (DebrisSplit, fed to the crash coalescer as a DECOUPLE seeded from the callback point; the coalescer is reset in the same frame). Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips without a ParsekFlight instance or an active vessel, or while a real split check, decouple capture or breakup window is live. | A |
| `JumpAlarmDocking` | 1 | 1 | 0 | 0 | 0 | 1 | RSC-22-alarm-during-a-docking (authored 2027-01-01, LIVE-PROVEN the same day, run `2027-01-01_0415`; todo WARP-TO-REAL-LEFTOVERS; `total=1 passed=1` pinned whole). One FLIGHT cell in orbit: a Warp that an alarm ends while the replay ship uses its RCS keeps the player beside it. Skips without the preset `spawn-room` | A |
| `JumpAlarmLanded` | 1 | 1 | 0 | 0 | 0 | 1 | H82-jump-alarm-landed (LIVE-PROVEN 2026-12-29, `2026-12-29_1928` PASS; todo DESIGN-REVIEW-2026-12-23, X1-G4; `total=1 passed=1` pinned whole). One FLIGHT cell on the ground: a Real Spawn Control Warp runs past an alarm that does nothing and ends 1 s before one that stops warp, a Fast-Forward ends 1 s before one that pauses the game, the last Warp makes the replay ship real. Skips without the preset `spawn-control-target` | A |
| `JumpAlarmOrbit` | 1 | 1 | 0 | 0 | 0 | 1 | H81-jump-alarm-orbit (LIVE-PROVEN 2026-12-29, `2026-12-29_1927` PASS; same todo; pinned whole). One FLIGHT cell in orbit: a Ready Warp ends 1 s before an alarm, beside the replay ship, which stays a replay; the next Warp makes it real. Skips without the preset `spawn-room` | A |
| `JumpAlarmSpaceCenter` | 1 | 0 | 1 | 0 | 0 | 1 | H84-jump-alarm-space-center (LIVE-PROVEN 2026-12-29, `2026-12-29_1930` PASS; same todo; pinned whole). One SPACECENTER cell: a Warp to Time runs past an alarm that does nothing, ends 1 s before one that stops warp and goes on when asked again. Skips without the preset `leaves-departure` | A |
| `JumpAlarmStation` | 1 | 1 | 0 | 0 | 0 | 1 | RSC-16-alarm-before-a-station-leaves (authored 2026-12-31, NOT FLOWN YET; todo WARP-TO-REAL-LEFTOVERS; `total=1 passed=1` pinned whole). One FLIGHT cell in orbit: a Warp to departure ends 1 s before an alarm beside the station's replay, the next one reaches 15 s before the station leaves, an alarm between the two moments rings by itself, nothing becomes real. Skips without the preset `station-raised` | A |
| `JumpAlarmTrackingStation` | 1 | 0 | 0 | 1 | 0 | 1 | H83-jump-alarm-tracking-station (LIVE-PROVEN 2026-12-29, `2026-12-29_1929` PASS; same todo; pinned whole). One TRACKSTATION cell: Warp to Spawn ends 1 s before an alarm with no ship made and the replay still selected; the next press makes the ship real. Skips without the preset `leaves-departure` | A |
| `JumpLossSpawnControl` | 1 | 1 | 0 | 0 | 0 | 1 | H89-jump-loss-spawn-control (green 2026-12-30, `2026-12-30_2146`; todo DESIGN-REVIEW-2026-12-23; `total=1 passed=1` pinned whole). One FLIGHT cell: with a real probe about to hit the Mun, the hover of Real Spawn Control's Warp names it, not while an alarm ends the jump first, and the Warp loses it. Skips without the preset `spawn-control-target` | A |
| `JumpLossTrackingStation` | 1 | 0 | 0 | 1 | 0 | 1 | H90-jump-loss-tracking-station (green 2026-12-30, `2026-12-30_2147`; same todo; pinned whole). One TRACKSTATION cell at UI Scale 2: the popup of a selected replay names a real probe about to hit the Mun, its text fits, and Warp to Spawn loses that probe. Skips without the preset `leaves-departure` | A |
| `JumpWheels` | 1 | 1 | 0 | 0 | 0 | 1 | H91-jump-with-a-parked-rover (green 2026-12-31, `2026-12-31_0328`; todo JUMP-BREAKS-ROVER-WHEELS; `total=1 passed=1` pinned whole). One FLIGHT cell: a time jump of 120 s with a parked rover in focus leaves every wheel its collider and throws nothing, and rails warp works afterwards. Skips without a parked ship with working wheels | A |
| `KaboomGlue` | 2 | 2 | 0 | 0 | 0 | 2 | PP-195-kaboom-glue (`modded-usi`, operator; todo KABOOM-GLUE-HIDES-HALF-THE-SHIP; authored 2027-01-01, first flight red, green the same day). Two FLIGHT cells, skipped without the mod: two docked ports and then a battery glued out of a ship beside its ghost, before, between, after and in a loop's next pass; glue on the recorded ship and on a ship in the background recorded without a separation, then a part blown up without glue | A |
| `KscGhostPosition` | 1 | 0 | 1 | 0 | 0 | 1 | AIR-2-runway-circuit-ksc-ghost (SPACECENTER), wired 2026-12-23 (todo NEXT-TESTS-TO-BUILD-2026-11-11), not re-flown, interim pin. One cell: every first-run ghost the Space Center replays against its recorded body-fixed place at the current UT, through `FlightGhostPosition`'s comparison. Self-skips when it compared nothing | A |
| `KSP` | 6 | 6 | 4 | 4 | 0 | 0 | H13 | A |
| `KasLinks` | 4 | 4 | 0 | 0 | 0 | 4 | PP-47-part-parity-kas-ir-states (MULTI, LIVE-PROVEN 2026-12-23, pinned whole; todo KAS-LINK-READS-AS-DOCK). Four FLIGHT cells that link two real ships with a KAS pipe while one is recorded: an attached link reads as nothing, docked mode as a dock and undocking as an undock, with a smaller ship and with a station, undocking one of two docked pipes parts the ships, and one of two breaking off keeps them together. Skips without the mod | A |
| `KerbalAlarmClockJump` | 1 | 0 | 1 | 0 | 0 | 1 | KAC-2-kerbal-alarm-clock-alarms (todo DESIGN-REVIEW-2026-12-23, X1-G4; LIVE-PROVEN `2026-12-30_2151`; `total=1 passed=1` pinned whole). One SPACECENTER cell, H84's with alarms of the mod: a Warp to Time runs past one that does nothing, ends 1 s before one that stops warp, which the mod rings, and goes on when asked again. Skips without the mod or without the lane's own alarm in its list | A |
| `KerbalAlarmClockSwitch` | 1 | 1 | 0 | 0 | 0 | 1 | KAC-1-kerbal-alarm-clock-jump-to-ship (todo KAC-JUMP-TO-SHIP-SKIPS-GATES; LIVE-PROVEN `2026-12-28_1518`). One FLIGHT cell, skipped without the mod: its Jump to Ship, pressed as its alarm window presses it, is refused in a Re-Fly, switches with the intent armed while recording, and back with the segment left behind decided first | A |
| `KerBalloonGhost` | 3 | 3 | 0 | 0 | 0 | 3 | BLN-1-balloon-rises-and-lands (operator, on `modded-parts`), LIVE-PROVEN 2026-12-28 (`2026-12-28_2259`): `total=3` literal, `failed=0 skipped=0` (todo KERBALLOONS-SUPPORT). Three FLIGHT cells, skipped without the mod: a built ghost of the balloon follows its events from folded to full to let out, a full one bursts, and the flown ship's ghost is held against its real balloon (shown parts, place, tilt, size). The last also skips without a balloon on the flown ship | A |
| `KerbalEngineerPanelsBack` | 1 | 1 | 0 | 0 | 0 | 1 | KER-3-kerbal-engineer-in-rewatch (todo KER-NUMBERS-OF-THE-CAMERA; LIVE-PROVEN `2026-12-28_1709`). One FLIGHT cell: gives back the Kerbal Engineer section `KerbalEngineerPanelsOn` changed. Skips without the mod or without that cell run before it | A |
| `KerbalEngineerPanelsOn` | 1 | 1 | 0 | 0 | 0 | 1 | KER-3-kerbal-engineer-in-rewatch (same todo; LIVE-PROVEN `2026-12-28_1709`). One FLIGHT cell: puts the mod's VESSEL section on screen with 17 readouts for the pictures of a Mission Rewatch. Skips without the mod | A |
| `FreeIvaSeat` | 1 | 1 | 0 | 0 | 0 | 1 | CRM-1-crew-manifest-kerbal-holds (MULTI; todo FREEIVA-SEAT-MOVES-A-HELD-KERBAL; LIVE-PROVEN 2026-12-29 (run 2026-12-29_0858 PASS)). One FLIGHT cell, skipped without the mod: a held kerbal who takes a seat in another part is put back in his own, a free one moves there and back | A |
| `KerbalEngineerSwitch` | 1 | 1 | 0 | 0 | 0 | 1 | KER-1-kerbal-engineer-switch-to-target (todo KER-SWITCH-TO-TARGET-SKIPS-GATES; LIVE-PROVEN `2026-12-25_1452`). One FLIGHT cell, skipped without the mod: its button, pressed as its window presses it, is refused in a Re-Fly, switches with the intent armed while recording, and back with the segment left behind decided first; the old ship becomes the target each time | A |
| `KerbalEngineerWatch` | 1 | 1 | 0 | 0 | 0 | 1 | KER-2-kerbal-engineer-in-far-watch (same todo; LIVE-PROVEN `2026-12-28_1705`). One FLIGHT cell: every line the mod draws is read before, in and after a far watch: the watched ship's name, altitude, speeds and situation, "--" for what needs the real ship, and the player's ship before and after. Skips without the mod or a far ghost | A |
| `KerbalEyes` | 2 | 2 | 0 | 0 | 0 | 2 | EVA-29-rewatch-through-his-eyes (MULTI, FLIGHT, operator), LIVE-PROVEN `2026-12-28_1716` (todo KERBAL-EYES-OUTSIDE): 2 / 0 pinned. On every loaded suit's ghost: the head, helmet and neck ring leave the picture, keep their shadow and come back; and `kerbal-eyes.png`, what he sees of himself in five directions | A |
| `KerbalInventorySpawn` | 2 | 2 | 0 | 0 | 0 | 2 | H72-kerbal-inventory-spawn (authored 2026-09-27, branch `lane-inventory-spawn`, NOT YET FLOWN: `total=2` literal with the split regexed, predicted `passed=2 skipped=0`, and both cells already required through the runner's `PASSED:` lines, over `b1-pad-craft`'s seated Jeb, whose roster entry carries a two-part inventory so neither self-skip can fire; A1, `H36`'s standing, like CN-2 / CN-3 before their reading runs; the end-to-end capture -> commit -> spawn-at-end restore is `EVA-6-placed-part-spawn-after-rewind`, a seam lane with no batch, which absorbed EVA-7 on 2026-12-22). Opened by KERBAL-INVENTORY-NOT-RESTORED-AT-SPAWN (2026-09-27, branch `kss2-inventory`). Two FLIGHT cells over the ACTIVE vessel: a `TryBackupSnapshot` captures one `INVENTORY` per crew member with a stored inventory (roster backing field, a live `KerbalInventoryScenario` instance or a loaded EVA kerbal's own module) without writing a default onto anyone who had none, and the spawn restore's roster applier replaces a kerbal's roster inventory and drops the live instance, then the spawn-failure rollback writer puts the prior back. Both self-skip without a crewed active vessel (the first also when no crew member has a stored inventory). Its OWN category for the standing reason - a cell added to a pinned category moves a committed `BATCH_COMPLETE` tally. NEVER FLOWN | A |
| `KerbalMotions` | 8 | 8 | 0 | 0 | 0 | 2 | EVA-27-kerbals-move-in-replays (MULTI, FLIGHT, operator), LIVE-PROVEN `2026-12-28_1647` with its first 7 cells (todo KERBAL-REPLAY-ANIMATIONS), the eighth, the helmet taken off, not flown yet: 8 / 0 pinned (a cell skips only without a loaded kerbal suit). Every motion on every suit against stock's clip, the pieces on the suit, the tools in hand, the flag he plants, the helmet lamp, an older recording that walks, and a picture of every motion | A |
| `KspApiSanity` | 5 | 5 | 3 | 3 | 0 | 3 | H24 | A |
| `KiuPack` | 2 | 2 | 0 | 0 | 0 | 2 | PP-156-kiu-tower-and-net (modded-kiu, operator), authored 2026-12-28 (todo KIU-PACK-SUPPORT), green 2026-12-29 (`2026-12-29_2353`): 2 / 0 pinned. Two FLIGHT cells: a real launch tower through its launch, and a real recovery ship with a booster in its net, every mesh and cable beside the ghost's; then the booster is let go. Both skip without the mod | A |
| `KonstructionShipyard` | 2 | 2 | 0 | 0 | 0 | 2 | PP-149-konstruction-shipyard (todo USI-KONSTRUCTION-AND-MKS; authored 2026-12-28, first flight red, green 2026-12-29). Two FLIGHT cells, skipped without the mod: a base in orbit builds a ship with Konstruction, once idle (the ship's recording starts and the base joins its tree) and once while it is recorded (the ship joins the base's tree); each goes on through the reload the build causes | A |
| `KonstructionWeld` | 2 | 2 | 0 | 0 | 0 | 2 | PP-147-konstruction-weld (todo KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP; authored 2026-12-28, first flight red, green 2026-12-29). Two FLIGHT cells, skipped without the mod: two docked ships welded by Konstruction beside their ghost, before, after and in a loop's next pass; a weld on the recorded ship and one on a ship in the background are recorded without a separation | A |
| `KscEnhanced` | 4 | 0 | 4 | 0 | 0 | 4 | KSCE-1-ksc-enhanced-pads-and-runway (sandbox, 1 / 3) and KSCE-2-ksc-enhanced-career-money (career, 4 / 0), both on the `modded-sites` instance profile, operator, both LIVE-PROVEN 2026-12-28: `2026-12-28_1423` 1 / 3 and `2026-12-28_1355` 4 / 0 (todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY). Four SPACECENTER cells on the real Kerbal Konstructs with KSC Enhanced: each of its four launch sites is a place of its own; the price and the refund of a pad are filed once under its name; a destroyed building of it has a readable row and stands for good once the pad is reopened; the extra money for a recovery beside it is one row. The last three self-skip outside a career. Its own category so no other tally moves | A |
| `LadderGhost` | 1 | 1 | 0 | 0 | 0 | 1 | PRB-1-probes-released-one-by-one (MULTI, FLIGHT, operator), authored 2026-12-27 and LIVE-PROVEN the same day (`2026-12-27_0619`): `total=1 passed=1 failed=0 skipped=0`, pinned whole. Before that not driven (2026-11-21, todo GHOST-LADDER-SPAWNS-DEPLOYED, branch `ghost-ladder-stowed`). One FLIGHT cell: the stock `telescopicLadder` and `telescopicLadderBay` ghosts, built from a `Retracted` and an `Extended` one-part snapshot through the real spawn pipeline, must measure a retracted mesh box diagonal under 0.8 of the extended one. Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips when PartLoader knows neither part | A |
| `LaunchpadsDock` | 1 | 1 | 0 | 0 | 0 | 1 | PP-150-launchpads-dock (todo USI-KONSTRUCTION-AND-MKS; authored 2026-12-28, first flight red, green 2026-12-29). One FLIGHT cell, skipped without Extraplanetary Launchpads: a craft built at a dock joins it without a flight of its own, and once let go is recorded in one tree with the base | A |
| `LeafVesselPlacement` | 1 | 1 | 1 | 1 | 0 | 1 | FAR-1-ike-rewind-to-launch-career (SPACECENTER), FAR-2-duna-relaunch-rewind-keeps-landed (SPACECENTER), FAR-3-ike-revert-to-launch (FLIGHT) and FAR-5-laythe-physics-warp-record (FLIGHT), all authored 2026-11-14 (the far-body timeline program, branch `pc-farrefly`), NEVER FLOWN: `total=1` literal with the split regexed. One scene-agnostic cell that reads every effective committed recording's live spawned vessel (Orbiting / Landed / Splashed terminal) against the recording's terminal place - body, orbit elements and mean-longitude phase at the clock, or great-circle distance to the terminal surface position (pure core `LeafVesselPlacement`, xUnit `LeafVesselPlacementTests`) - and fails on two live vessels holding one spawn pid. Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips when no live spawned vessel is there to compare, which each driving lane reds by requiring `passed=` of at least 1. Bucket **B** until a lane flies it; RF-28-refly-one-ship-fly-another-mission-refly-the-other (FLIGHT, authored 2026-12-27, not flown yet) runs it too | B |
| `Ledger` | 5 | 0 | 5 | 0 | 0 | 5 | H48 (flown 2026-08-28, executes 4 of 4; a fifth cell, `RescuedKerbalFlipBooksAKerbalRescueRow`, added 2026-11-23 by test-gap batch 4 and never flown, so the pin is interim at `total=5` with the split regexed: a stock Unowned -> Crew flip on a fresh roster kerbal is captured as one `KerbalRescued` event, converts into one `KerbalRescue` ledger row and is kept by the kerbals walk; the kerbal and the event are removed afterwards) | A |
| `LedgerGroundTruth` | 3 | 3 | 0 | 0 | 0 | 3 | L2, L4 (the third cell, `CurrencyTooltipLiveInvariantTest`, was added 2026-09-02 and both lanes' tallies were RE-DERIVED to total=3 ahead of a flight; all three members self-skip - career-only, singleton and live-tree guards); RF-28-refly-one-ship-fly-another-mission-refly-the-other (FLIGHT, authored 2026-12-27, not flown yet) runs it too | B |
| `LightMods` | 4 | 4 | 0 | 0 | 0 | 4 | PP-123-mod-lights-beside-real (FLIGHT, operator tier, `modded-lights`), flown green 2026-12-28, 4 / 0 (todo MOD-LIGHTS-ON-REPLAYS). The lights of Aviation Lights, Surface Mounted Lights and Engine Lighting Relit on a real craft against its ghost's: every lamp in its flash pattern, five burning engines, two decouplers; and a recording whose light mod is gone. Each skips without its mod | A |
| `LightModsCost` | 1 | 1 | 0 | 0 | 0 | 1 | PP-123-mod-lights-beside-real (as above), 1 / 0. Frame time of 1, 3 and 6 replays of nine burning engines with their lights on and off. Skips without Engine Lighting Relit | A |
| `LightOnlyClips` | 1 | 0 | 1 | 0 | 0 | 0 | PP-108-lab-lights-visit-discarded (added 2026-12-31 to a green lane; LIVE-PROVEN `2026-12-31_1525`). Reads every `ModuleAnimateGeneric` clip of every installed part: stock bays and the shielded docking port move, Station Science's labs only light, and no clip that poses a ghost reads as a lamp | A |
| `LiveGhostReentryFx` | 1 | 1 | 0 | 0 | 0 | 1 | RFX-1-reentry-glow-on-replayed-descent (FLIGHT, operator, green 2026-12-25 `2026-12-25_1513`, pinned 1 / 1). One FLIGHT cell that watches a ghost hot enough for reentry glow, samples every live ghost for up to 8 s, re-derives the raw reentry intensity from the ghost's own interpolated body, altitude and surface velocity (`GhostVisualBuilder.ComputeReentryIntensity`), and fails when a hot ghost whose effects are not suppressed stays unlit for 30 frames and 1 s. Self-skips with no hot ghost | A |
| `LocalizedName` | 3 | 3 | 3 | 3 | 0 | 0 | H29 | A |
| `LogContracts` | 10 | 10 | 8 | 8 | 0 | 2 | H26 | A |
| `Logistics` | 47 | 8 | 2 | 1 | 38 | 46 | H34 (SPACECENTER slice), H35 (FLIGHT ordinary slice), H38 (FLIGHT ISOLATED on a built pad rig, flown 2026-08-28, executes 39), H39 + H40 (the same ISOLATED slice on RECORDED hosts, both flown 2026-08-28, executing 34 and 35), RVR-1 (the same ISOLATED slice on the TARGET-BRANCH recorded host `rover-route-recorded`, authored 2026-08-30, NEVER FLOWN - predicted to convert the two dock-window cells H39/H40 both measured as unpayable by existing bytes, at the cost of the initiator cell they pin), H73 (the same ISOLATED slice on the CAREER pad rig `logi-cargo-career`, so the redelivery cell's funds-flat assertion runs with a live Funding singleton; flown 2026-10-21, executes 39, H38's split, `funds unchanged net=0`), H76 + H78 (H40's and H39's ISOLATED slices on CAREER copies of their recorded hosts, `depot-route-recorded-career` and `bdock-recorded-career`; flown 2026-10-21, executing 35 and 34, their sources' splits and rosters, `funds unchanged net=0`) and H77 (H34's SPACECENTER slice on `gloops-airshow-career`; flown 2026-10-21, executes 2, H34's split). Union across the nine FLOWN slices: 42 of 47 (H76 / H77 / H78 add no cell: each passed exactly its source's set) | B |
| `LogisticsGrapple` | 4 | 3 | 0 | 0 | 1 | 2 | H41 (ISOLATED, flown 2026-08-28, executes 3 of 4; the 4th wants a harvested Grapple window) | A |
| `LogisticsRowClick` | 1 | 1 | 0 | 0 | 0 | 1 | RVR-30-route-window-trim-goto-watch (one cell 2026-12-30, `LogisticsRowClickImguiTest`: a click anywhere on a route's row outside its buttons opens and closes it; green in `2026-12-30_1740`) | A |
| `LoopTailTurn` | 2 | 2 | 0 | 0 | 0 | 2 | LT-4-long-tail-route-flight (MULTI, fifth constituent, added 2026-12-23, flown green `2026-12-23_0332`): a looped fall that passes Ike stays one path (todo ABANDONED-STAGE-ASTEROID-AND-MULTI-SOI-LOOP), and the landing-rider cell moved from `Periodicity`, whose lane M2 always scene-skipped it (PASS in a local lane `2026-12-20_1417`) | A |
| `MainWindow` | 1 | 1 | 1 | 1 | 0 | 1 | ESC-1-esc-closes-windows (MULTI, FLIGHT, added 2026-12-27 by todo MAIN-WINDOW-BLINKS-WHILE-SCROLLING, LIVE-PROVEN the same day `2026-12-27_1418`, `total=1 passed=1`, pinned whole). The main window keeps its height in the frames where another window used the wheel or a click, beside a probe window that must lose its own | A |
| `MapMenus` | 1 | 1 | 0 | 0 | 0 | 1 | CN-2-ghost-commnet-live-probe (MULTI since 2026-12-31, todo GHOST-MENU-DEAD-UNDER-ADD-MANEUVER; flown 2026-12-31_2030, 1 / 0). One FLIGHT cell: a ghost's map menu and stock's Add Maneuver menu open at once, in both orders, and every entry of both takes a press | A |
| `MapPresence` | 5 | 5 | 2 | 2 | 0 | 2 | H28 (`AntennaSpecsProduceRelayPower` deleted 2026-09-26 with the dead `Recording.AntennaSpecs` field it walked; the ghost CommNet relay moved to `GhostCommNet`; `GhostMapVesselSituation_RaisesNoSituationChangeEvents` added 2026-11-29, todo GHOST-MAP-VESSEL-SITUATION-EVENTS, H28 re-pinned by derivation `total=5 passed=3`, not yet flown) | A |
| `MapRender` | 27 | 26 | 0 | 0 | 1 | 17 | S1.7 | B |
| `MapTypeFilter` | 2 | 1 | 0 | 1 | 0 | 2 | MTF-1 (green `2027-01-01_2007`) | A |
| `MapView` | 4 | 3 | 3 | 4 | 0 | 2 | H47 (flown 2026-08-28, executes 4 of 4) | A |
| `MepLab` | 2 | 2 | 0 | 0 | 0 | 2 | PP-116-part-parity-neos-stowed (LIVE-PROVEN 2026-12-29; todo NEOS-PLATFORM-NOT-ON-REPLAYS; pin `total=2 passed=2`). Two FLIGHT cells over Orbital Material Science's MEP-825 lab: the state and clips Parsek reads exist and the ghost gets platform and arm; a real lab folds out, sends its arm out and back, jams it on both ways and folds in, each move recorded once, and ghosts started in each of its five states stand like it at every stop, on the way and on a loop's next pass. Skips without the mod | A |
| `MergeDialog` | 2 | 0 | 0 | 0 | 2 | 2 | H63-merge-dialog-isolated (ISOLATED, LIVE-PROVEN 2026-09-06, run `2026-09-06_2012`: PASS attempt 1, 58 s wall, every verifier PASS or SKIPPED, `BATCH_COMPLETE v1 total=2 passed=2 failed=0 skipped=0 category=MergeDialog scene=FLIGHT` pinned whole. EXECUTED 2 of 2. The merge popup's own two branches driven in place over a FABRICATED pending tree - Discard clears it, Merge commits it through the real `Merge to Timeline` path - which is a different seam from H21's, where a real stock scene exit spawns the same popup. Boots `gloops-airshow`: neither cell stages or spawns, so the requirement is `loaded-vessel`. Neither REFLECTION guard fired, so the merge-dialog helpers and `ParsekScenario.Instance` both resolve at run time on KSP 1.12.5) | A |
| `MiningHarvest` | 2 | 0 | 0 | 0 | 2 | 2 | MINE-5a-rover-live-drill-harvest-cap (ISOLATED, authored 2026-11-06, LIVE-PROVEN 2026-11-07 `2026-11-07_0022`; pinned whole 2 / 0 / 0). The D5 catch-up cell's own body (`HarvestCapture_CatchUpOnLoad`, which skips on every `Logistics` host) and the live plausibility-cap measurement, on `miner-rover-landed` with its four drills deployed by the lane. Its own category so `Logistics`' pinned total=47 does not move | A |
| `MiningParts` | 1 | 1 | 0 | 0 | 0 | 1 | PP-188-stockalike-mining-extension-parts (flown 2027-01-01; todo STOCKALIKE-MINING-EXTENSION). One FLIGHT cell over every animated part of Stockalike Mining Extension: it folds out, stands still, turns while it works and stops, and the seven surface drills are all there. Self-skips without the mod | A |
| `MissionPhasing` | 4 | 4 | 0 | 0 | 0 | 2 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 3 of 4; the residue wants an airborne vessel) | B |
| `MissionRewatch` | 4 | 4 | 0 | 0 | 0 | 4 | MRW-21-rewatch-science-station-links-loaded (FLIGHT, operator), step added 2026-12-27, LIVE-PROVEN the same day (`2026-12-27_0555`, `total=4 passed=4 failed=0 skipped=0`, pinned whole): a batch inside the rewatch visit. The runner takes no baseline and skips its between-run cleanup while a rewatch runs (`InGameTestRunner.IsolationModeDuringRewatch`), because the baseline's revert is a scene load the visit refuses. Before that not driven (2026-12-10, todo REWATCH-REAL-SHIPS-UNTOUCHABLE, branch `rewatch-lock`; two more cells 2026-12-20, branch `rewatch-placed-part-ground`). Four FLIGHT cells for the Mission Rewatch interaction lock (design-mission-rewatch.md 15): in a rewatch visit, stock's own `SpawnPartActionWindow` and `SpawnCrewDialog` on a part of a loaded real vessel open nothing, `SetVesselTarget` on it (even past stock's TARGETING input lock) leaves the navigation target unchanged, and stock's mouse-over (`Part.OnMouseIsOver`) does not light the part up. All four self-skip outside a visit (Entering / Watching / Ending) and with no loaded real vessel near the camera. Its OWN category for the standing reason. The planned host is the handoff's MRW-8, which drives the same lock through `Rewatch op=probe check=part-menu-blocked` | A |
| `Missions` | 13 | 7 | 6 | 0 | 0 | 9 | M1, H54 (FLIGHT slice, flown 2026-08-28, executes **3 of 13** - see the archetype note below), LT-4-long-tail-route-flight (MULTI, authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2036`, PASS attempt 1, 56 s wall, every verifier PASS or REPORT, all three per-category lines matched verbatim; predicted on the 2026-09-07 second census, scratch CEN-4, run `2026-09-07_2010`, at 2 of 13 over `depot-route-recorded` - the dock-composition cell plus the station-mission phase-lock cell `RealSave_StationMission_PhaseLocksOrHolds`, which H54's `duna-one-recorded` host does not reach. The two lanes are different slices of ONE category, which is what the archetype note below predicts: no single real save is more than one or two archetypes. The census also read 1 of 13 on `career-earned-pad`, which is why LT-3 does not carry it. Both driving lanes execute a SLICE - H54 3 of 13, LT-4 2 of 13 - so the promotion rule does NOT fire and the bucket stays **B**, the archetype residue being the reason) | B |
| `ModAntennas` | 1 | 1 | 0 | 0 | 0 | 1 | PP-187-part-parity-commnet-antennas (green 2027-01-01_2218; todo COMMNET-ANTENNAS-EXTENSION). One FLIGHT cell: every antenna of CommNet Antennas Extension and Near Future Exploration's relay dishes, spawned for real: stock's signal and the replay's are one number folded and out, and the recorded dish stands, folds out and folds in like the real one. Skips without the mod | A |
| `ModdedCalendar` | 2 | 2 | 2 | 2 | 0 | 2 | OPM-1-outer-planets-replays (MULTI, LIVE-PROVEN 2026-12-22 run `2026-12-22_0139`, todo PLANET-MOD-SUPPORT-PRIORITY). Two any-scene cells, run in FLIGHT, over the date formatter a calendar mod installs: Parsek's dates, durations and Warp to time against the text the game's own formatter prints, on the lengths as installed and on two others (ten-hour days, fractional). Both self-skip on stock's formatter | A |
| `ModdedLaunchSites` | 3 | 0 | 3 | 0 | 0 | 3 | KKS-1-kerbal-konstructs-pads and KSW-1-ksc-switcher-moved-pad (`modded-sites` instance profile, operator, both LIVE-PROVEN 2026-12-22: KKS-1 `2026-12-22_2205` 3 / 0, KSW-1 `2026-12-22_2303` 2 / 1, pinned whole, todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY). Three SPACECENTER cells: every launch site a mod added has its circle, on its own body, where its config puts it; Parsek's pad and runway stand on the game's own spawn points; the recorded flight from the Mun pad is a free supply route origin named by the site. The first self-skips without the test pads and the third without a flight from the Mun, so KSW-1 runs two. PP-165-jnsq-pad-and-commit (`modded-jnsq`, JNSQ's own space center, LIVE-PROVEN 2026-12-30 `2026-12-30_0017`, 1 / 2) runs the middle one. Its own category so no other tally moves | A |
| `ModPartModules` | 8 | 8 | 0 | 0 | 0 | 8 | PP-23-part-parity-sspx-states (LIVE-PROVEN `2026-12-22_0426`, 8 / 0; todo MOD-PART-MODULE-REPLAY). Eight FLIGHT cells, each over the first loaded part that carries its module, built through the real ghost pipeline from a one-part snapshot: a Station Parts inflatable habitat and a Near Future curved solar panel are larger deployed than stowed; a centrifuge's ring stands before its start event, turns, and stands after its stop; a radiator SystemHeat patches glows on a hot event and is dark on a cold one; a Near Future engine shroud opens on the ignition and closes on the shutdown; a propeller turns with its engine and shows its blurred disc from 30 percent; an adjustable base leg stands at its saved length; on a part with two animation modules each module's event moves its own clip. Every cell self-skips without its mod. Its own category so no pinned `BATCH_COMPLETE` tally moves. `modded-parts` carries these mods; PP-23 requires all eight to pass | A |
| `ModPartPoses` | 3 | 3 | 0 | 0 | 0 | 3 | PP-70-part-parity-firespitter-motion (green 2026-12-25, `total=3 passed=3`; todo FIRESPITTER-WINGS), PP-90-part-parity-ferram-surfaces (authored 2026-12-28). Three FLIGHT cells over EVERY loaded part a mod module moves by code (Firespitter's wing flap and slat on both sides of the ship, its air brake, its tilting engines and B9 Aerospace's two; Ferram's control surfaces): each member the recorder's table names exists on the module; the ghost runs to each recorded target and back and stands where the module's own formula puts the real part; an engine's flames turn with it. Each skips when no loaded part has such a module | A |
| `MoonArrivalHold` | 1 | 0 | 1 | 0 | 0 | 1 | NOT DRIVEN (2026-11-07, the lone-moon arrival hold, thread "Re-time looped moon trips"). One SPACECENTER cell that walks the LIVE body graph: for every moon of every planet reachable from Kerbin, a looped trip that arrives at the planet and goes on to that one moon must engage the moon hold on the moon's live orbital period, and the per-loop hold must put the moon back within its live SOI crossing time at every replayed encounter (a landing on a tidally locked moon too). Pure planner calls, no store touched. Self-skips on a pack with no reachable moon. Its OWN category for the standing reason (a cell in `Missions` moves the M1 / H54 / LT-4 pins). Driven by `V31T` / `V32T` / `V33T`, which absorbed `V31M` / `V32M` / `V33M` on 2026-12-22; first driven by `V31M-duna-ike-continuation-player-loop` (LIVE-PROVEN 2026-11-07, `2026-11-07_2248`: `BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=MoonArrivalHold scene=SPACECENTER`), plus `V31T` (`_2258`), `V32M` (`_2252`) and `V33M` (`_2254`), all LIVE-PROVEN with the same per-category line, and `V32T` (`_2300`), every lane of the moon flight-test program Group A | A |
| `NerteaParts` | 5 | 5 | 0 | 0 | 0 | 5 | PP-54-part-parity-nertea-states (green 2026-12-25, `total=5 passed=5`; todo NERTEA-PARTS-2). Five FLIGHT cells, each over EVERY loaded part that carries its module: a pulse engine flashes, lights its plume and moves its clip while it burns and is dark after; the bell of an engine with a colour animator heats and cools; a full antimatter tank has another lamp lit than an empty one; a fusion reactor's lamps change on its event; a SpaceDust harvester, scanner or telescope moves on its event. Each skips without the mod | A |
| `OneFailingRecording` | 2 | 1 | 1 | 0 | 0 | 2 | KSG-2-one-recording-throws-others-play-on (todo PROJECT-REVIEW-2026-12-22, GPE2-5, LIVE-PROVEN 2026-12-25 `2026-12-25_2015`, 1 / 1 pinned in each scene). One cell in FLIGHT and one at SPACECENTER: a recording whose playback throws (`PlaybackEntryFailurePause.ThrowForRecordingIdForTesting`, set by the cell, cleared in a finally, by the runner's Cancel and by the next scene) is logged once, hidden and paused, the recording after it keeps its ghost and gets its real vessel at its end, and the failed one plays again. Skips without two shown ghosts, the later one within 60 s of its end | A |
| `OrbitMods` | 2 | 2 | 0 | 0 | 0 | 2 | PP-134-orbit-decay-mod-leaves-replays-alone (green 2026-12-28 on `2026-12-28_2322`, todo ORBIT-DECAY-MODS-MOVE-REPLAYS). Two FLIGHT cells: `Vessel.Die` called by anyone but Parsek leaves a ghost map vessel in the world while Parsek's own removal takes it out, and an hour of Space Weather and Atmospheric Orbital Decay leaves its orbit alone, with a control that lowers it (skips without the mod). | A |
| `OrbitSpawnClearance` | 5 | 3 | 0 | 0 | 2 | 4 | OSC-1-orbit-spawn-clearance-lko (ISOLATED, authored 2026-11-22 and LIVE-PROVEN the same day: first flight `2026-11-22_1141`, PASS attempt 1, 82 s, `total=4 passed=4 failed=0 skipped=0` - every cell ran and passed - pinned whole. PROMOTED to bucket **A** (A3) by that flight, on the promotion rule below). Category authored 2026-11-21 (todo SPAWN-ORBITAL-WALKBACK-NOT-WHERE-IT-SPAWNS / SPAWN-RESTING-ON-ROCK, and ABANDONED-STAGE-REPLAY). Four FLIGHT cells. One reads the single-point collision branch EX-2 reached until it moved to the widened `single-point-hold-wide` preset that day (an Orbiting one-point recording with no terminal orbit, ending under the active vessel, stays blocked with `VesselSpawned` false and never runs the orbit search; batchable). Two cover the orbit-route spawn clearance: a spawn on the active vessel's own orbit point moves along that orbit to a clear spot (batchable), and a spawn inside a live PotatoRoid is pushed out with the rock's velocity and a probe spawned there co-moves with it (isolated only: it spawns two vessels). The fourth (isolated only, abandoned-stage replay) checks the spawn gate's live lookup reads a vessel stock just destroyed as gone (`SpawnGateLiveLookup_AVesselJustDestroyedIsGone`). The fifth (2027-01-01, todo WARP-TO-REAL-ROOM-LARGER-THAN-THE-STATION; `total=5`, run `2027-01-01_1319` 5 of 5; batchable) reads every part of the install that opens and wants it larger open than folded. The first four self-skip without the context they need (an unpacked active vessel with colliders; the two orbit cells an orbiting one). Its own category so no pinned `BATCH_COMPLETE` tally moves. | A |
| `Optimizer` | 3 | 0 | 3 | 0 | 0 | 3 | LT-2-long-tail-spacecenter (MULTI, flown 2026-09-07, executes the whole category at SPACECENTER with zero skips. Its cells mutate the live store and skip whenever a committed recording is present, which is why that lane injects NOTHING. 2 -> 3 on 2026-09-22 (register item C2): `OnRailsBoundarySeam_SuppressesSplit_InGame`, the D3 `boundary-seam` cell; the re-pin's runs are in autotest-status.md) | A |
| `OuterPlanetsReplay` | 2 | 2 | 2 | 2 | 0 | 2 | OPM-1-outer-planets-replays (`modded-planets` instance profile, operator, LIVE-PROVEN 2026-12-22 run `2026-12-22_0139`, todo PLANET-MOD-SUPPORT-PRIORITY; pinned whole, 2 / 0 in FLIGHT and, with the boot tally at 4, 4 / 0 in TRACKSTATION). Driven twice in one boot, in FLIGHT with the map open and in TRACKSTATION. Also FFL-4-opm-polta-priax (authored 2026-12-24, never flown), in FLIGHT, for the bodies cell alone: the ghosts cell skips without the `outer-planets` preset (1 / 1 predicted). One cell prints every body of the install and compares the `outer-planets` preset's three offline radii and orbits with the live bodies; the other requires each injected recording's map ghost to orbit its own body on its recorded orbit. Both self-skip without a body named Sarnus, so every install without the planet pack skips them | A |
| `PartEventFX` | 6 | 6 | 0 | 0 | 0 | 6 | LT-5-long-tail-playback-flight (MULTI, authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2037`, PASS attempt 1, 72 s wall, every verifier PASS or REPORT, both per-category lines matched verbatim. Predicted on the 2026-09-07 second census (scratch CEN-3, run `2026-09-07_2008`) at 1 of 6 - `LightInfosValid` - over the playing `part-showcase` corpus. The FIRST execution of any cell in this category anywhere; the five skips want an active ghost whose engine / chute / fairing / decoupler FX resolve at the batch UT, which the static showcase ghosts do not give, so this is a SLICE at 1 of 6: the promotion rule below does NOT fire on a green flight that drove only part of the category, and the bucket stays **B**) | B |
| `PartEventFidelity` | 9 | 9 | 0 | 0 | 0 | 9 | H37 (sixth cell, wheel damage, added 2026-11-07; seventh, the jetpack puff burst, added 2026-12-20; eighth, a lamp that loses its light module, added and flown 2026-12-28; ninth, a strut whose far end leaves, added 2026-12-29) | A |
| `PartEventTiming` | 2 | 2 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips; its deployable cell asserted the retired pre-S2 snap on the census and is re-pinned to the shipped animated contract) | A |
| `PartParity` | 2 | 0 | 0 | 0 | 2 | 2 | NOT DRIVEN (2026-11-21, P2 of the part ghost parity tool, `design-part-ghost-parity.md`; the second cell 2026-11-22, P6 S3). Two FLIGHT cells, `AllowBatchExecution = false` (it spawns and removes one-part vessels around the active vessel and skips unless that vessel is in a stable orbit): a Ctrl+Shift+T entry that resets `parsek-partparity/ingame/` and runs one sweep step over the eight controls plus the first five stock parts; `SweepStateAcceptanceSet` runs one `states=all` step per P6 acceptance part (`parsek-partparity/ingame-state-<n>/`, the nine orbit-state controls on the first). The lanes drive the same engine through the `PartParitySweep` seam verb, not `RunTests`, so no batch tally exists to pin | C |
| `Periodicity` | 18 | 1 | 14 | 0 | 3 | 8 | M2 (the approach after a park around the Sun on five Duna windows, added 2026-12-23, todo REAIM-PARKING-APPROACH-GAPS, not yet flown; 14th cell, the re-aim eccentric loop windows, added 2026-12-18; 15th cell, the orbit-arrival turn on five Duna windows, added 2026-12-19; 16th cell, the landing turn on five Duna windows through the live resolver build, added 2026-12-20; M2 flew all three green `2026-12-20_1421`; 17th cell, FLIGHT, added 2026-12-20: a dropped stage of a turned landing placed through the real positioner turns with the planet, moved to `LoopTailTurn` 2026-12-23; 18th cell, SPACECENTER, added 2026-12-22, flown green `2026-12-23_0047`: the departure turn on five Duna windows; todos REAIM-SOI-EDGE-DEPARTURE-JUMP, REAIM-ECCENTRIC-FIXED-VINF-SEARCH, REAIM-SOI-EDGE-ARRIVAL-JUMP, REAIM-LANDING-ARRIVAL-TURN, REAIM-LANDING-DROPPED-STAGE-TURN) | B |
| `Pipeline-Anchor` | 7 | 7 | 0 | 0 | 0 | 0 | H11 | A |
| `Pipeline-Anchor-BubbleEntry` | 2 | 2 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips) | A |
| `Pipeline-AnchorPropagate` | 1 | 1 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `Pipeline-Frame` | 1 | 1 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `Pipeline-Outlier` | 1 | 1 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `Pipeline-Smoothing` | 4 | 4 | 0 | 0 | 0 | 1 | H18 | A |
| `Pipeline-Terrain` | 1 | 1 | 0 | 0 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `PartOverlays` | 4 | 4 | 0 | 0 | 0 | 4 | PP-51-part-parity-hullcam-stowed (FLIGHT, operator, `modded-parts`), flown green 2026-12-28 (`2026-12-28_1934`, PASS attempt 1, 170 s): `total=4 passed=4 failed=0 skipped=0` pinned whole. Four cells over parts that draw on the part they hang on: the real ship against its ghost, a dropped stage, every loaded one, and the frame time | A |
| `PartPacks` | 8 | 8 | 0 | 0 | 0 | 8 | PP-31-part-parity-planes-states, PP-33-part-parity-rockets-states and PP-35-part-parity-bluedog-states (LIVE-PROVEN 2026-12-23, `2026-12-23_0655` 4 / 4, `2026-12-23_0401` 6 / 2, `2026-12-23_0817` 6 / 2, pinned whole; todo PART-PACK-SUPPORT). Eight FLIGHT cells, seven over EVERY loaded part that carries their modules: the animation modules of Bluedog, Tundra and Firespitter on their events; adjustable fairings with their saved walls and after opening; Bluedog's shrouds and scuppers; engine nozzle extensions on the ignition; Firespitter propellers through run-up, disc and stop; the blades of its adjustable propellers; mesh and texture switches on two saved choices; the eighth names the Bluedog and Tundra parts with several animation modules and checks that each keeps its clip. Each skips when no installed pack carries its modules | A |
| `PlanetaryBaseParts` | 6 | 6 | 0 | 0 | 0 | 6 | PP-29-part-parity-kpbs-states (LIVE-PROVEN `2026-12-22_2150`, 6 / 0, pinned whole; todo KPBS-BASE-MODULES). Six FLIGHT cells over the loaded Kerbal Planetary Base Systems parts: each folding module and its light on their own events; a real spawned module pressed, read by the recorder's poll and compared with a ghost of its snapshot; each garage model; a corridor's arms with a neighbour and after it is decoupled; the garage side wall's two doors; the crossing's corner walls. Each skips without the mod | A |
| `PlaybackControl` | 1 | 0 | 0 | 0 | 1 | 1 | H66-playback-control-isolated (ISOLATED, LIVE-PROVEN 2026-09-06, run `2026-09-06_2015`: PASS attempt 1, 74 s wall - the most expensive per cell in the wave - every verifier PASS or SKIPPED, `BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=PlaybackControl scene=FLIGHT` pinned whole. EXECUTED 1 of 1. Commits a synthetic keep-vessel tree over `gloops-airshow`, fast-forwards the timeline into playback past the 15 s `RewindToLaunchLeadTimeSeconds` lead, and asserts the spawn happens EXACTLY ONCE and is not replaced by a second pid - checked immediately and again after a duplicate-prevention wait. Claims D9 `fast-forward` and D6 `spawn-at-end-pid-dedup`; the unsettled guard - whether `TryBuildSyntheticKeepVesselTree` succeeds unattended, which nothing had ever run - did NOT fire) | A |
| `PlaybackFidelity` | 12 | 12 | 0 | 0 | 0 | 12 | H36 (cell twelve, the part colours a loop cycle puts back, added 2026-12-22, flight owed; cells nine to eleven, ghost removal leaks, added 2026-12-16, flown green `2026-12-16_2106`) | A |
| `PreParsekBackup` | 4 | 4 | 4 | 4 | 0 | 4 | PPB-1 | A |
| `PromotionConverterSeed` | 2 | 2 | 0 | 0 | 0 | 2 | MINE-15-promotion-converter-seed (authored 2026-10-24 with the live witness for TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES' promotion seeds, PR #2221; LIVE-PROVEN on its first flight `2026-10-24_2357`, PASS attempt 1, `total=1 passed=1 failed=0 skipped=0` pinned whole). One FLIGHT cell over `miner-rover-landed` with the drills and ISRU running: the recorder's promotion seed pass emits one `ConverterActivated` seed per running converter part on a fresh recording and none on a recording that already holds a converter edge. Since 2026-12-31 a second cell makes a running drill stop itself (too little ore, a hot core) and reads who the recorder's events say stopped it (LIVE-PROVEN `2026-12-31_1520`). Both self-skip when no converter runs on the active vessel. Its own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `QuickloadResume` | 3 | 1 | 0 | 0 | 2 | 1 | H65-quickload-resume-isolated (ISOLATED, LIVE-PROVEN 2026-09-06, run `2026-09-06_2014`: PASS attempt 1, 63 s wall, every verifier PASS or SKIPPED, `BATCH_COMPLETE v1 total=3 passed=3 failed=0 skipped=0 category=QuickloadResume scene=FLIGHT` pinned whole. EXECUTED 3 of 3, i.e. the WHOLE category on the isolated path. KSP's stock PROGRAMMATIC quickload backend over `gs1-two-stage-pad`: the `DontDestroyOnLoad` bridge surviving a real quicksave / quickload on a disposable slot, and a mid-recording F5/F9 resuming the SAME `activeRecordingId`. The R6 wave's ONLY partly-batch-disabled member - ordinary executes 1, isolated executes 3 - so it is declared in `PARTLY_BATCH_DISABLED_IDS`; while interim its `passed=` was a FLOOR OF 2, since the plain `[1-9][0-9]*` spelling would accept `passed=1`, the exact line a run that lost the isolated arg prints, and the measured literal 3 now clears that ceiling by construction. Its baseline-slot literal is 2, not the category total 3: only two of the three declarations carry the restore flag. Claims nothing beyond D14 - D9 `rewind-to-launch` names Parsek's own rewind machinery, not KSP's F5/F9) | A |
| `RaceAnomalies` | 2 | 0 | 2 | 0 | 0 | 0 | RACE-54-extra-entries (GREEN 2026-12-28_2138; multiplayer R7-15; `total=2 passed=2 failed=0 skipped=0` pinned whole, once in each of two players' saves). Two SPACECENTER cells: `GreenMonolithWhereTheRaceDrawsIt` (the seed the race id gives, and Kerbin's green monolith where stock draws it with that seed) and `NoAnomalyBesideASpaceCenter` (every anomaly of Kerbin's row is on the planet and none within 10 km of the four pads). Both skip outside a race save |
| `RaceDev` | 1 | 0 | 0 | 0 | 0 | 0 | RACE-22-content-dump (AUTHORED 2026-12-22, NEVER FLOWN; multiplayer R1-19, branch `mp/r1-19-content-table`; `total=1 passed=1 failed=0 skipped=0` pinned whole). One MAINMENU cell, `DumpRaceContent`, a dev tool: it writes `race-content-dump.cfg` (tech tree, upgrades, experiments, bodies, every part's listed gameplay values as numbers and hashes) into the KSP folder and logs how the install stands against the newest race content table in the build. The three scene columns are 0 because it runs at the main menu. Bucket **B** until its first green flight | B |
| `RaceEditor` | 1 | 0 | 0 | 0 | 0 | 1 | SITES-3-launch-rules (multiplayer R1-27, authored 2026-12-23, NEVER FLOWN; `total=4 passed=2 failed=0 skipped=2` pinned whole: a boot's tally keeps `RaceLaunch`'s three cells). One EDITOR cell, `ACraftInTheWorldCountsInTheEditor`: with a ship on the pad that has no recording, the editor, where stock has no live vessels, still knows that the player has a craft in the world, so a clash of two later joiners does not move him. Self-skips with no ship in the world. Bucket **B** until its first green flight | B |
| `RaceExchange` | 5 | 0 | 5 | 0 | 0 | 5 | RACE-9-sc-batch (MULTI, LIVE-PROVEN with all five cells, `2026-12-24_0209`; multiplayer T-29; `total=5 passed=4 failed=0 skipped=1` pinned whole: `SharedFilesAreDerivedInSteps` skips for want of a flight in the race save the lane makes); RACE-8-export-self-heal-offline (over a flight, `total=5 passed=5 failed=0 skipped=0`, LIVE-PROVEN `2026-12-24_0309`, pinned whole; multiplayer T-25). Multiplayer R3E-01, R3E-02, R3E-03 and R3E-26, 2026-12-22, R1-27, 2026-12-23, and R3E-24, 2026-12-24. Five SPACECENTER cells. `WhatIsSharedIsWholeForItsReader` (R3E-24): everything the player shares is exported into a temporary shared folder, where the standing reads, each file it names has the bytes its proof asks for, and each flight's ghost loads. Self-skips outside a race save; without a committed flight it checks an empty standing (RACE-9). `AMoveCountsFromTheNextScene` (R1-27): a move to another space center noted in `local.cfg` counts for the game the next scene enters, not for the scene that stands, and is gone with its note. Self-skips outside a race save. `RescueShipsAreSharedWithoutTheKerbal` (R3E-02): every name stock can give a rescue ship and its debris is shared without the kerbal's name. `LocalFolderAndShortIds`: in the race save's own local race folder on the real disk two files are written, listed, one is moved, a move onto a taken name is refused, and both are removed again; three player ids that begin alike get three short ids. Self-skips outside a race save. `SharedFilesAreDerivedInSteps`: every committed flight's shared trajectory and ghost file is derived in small steps, two milliseconds a frame, twice, and gets the same names both times. Self-skips outside a race save and without a committed flight. Its own category so no pinned `BATCH_COMPLETE` tally moves. RACE-8 passes all five | A |
| `RaceFacts` | 7 | 7 | 0 | 0 | 0 | 7 | RACE-20-single-player-hosts (since R7-03 `total=7 passed=6 failed=0 skipped=1`, not flown yet; multiplayer R3E-08, R3E-13 and R3E-09, flown green `2026-12-24_0143`, `total=6 passed=5 failed=0 skipped=1` pinned whole; the funds cell skips on its sandbox save) and, for the race half, RACE-10-flight-batch (flown green `2026-12-24_0236`, 6 / 0, pinned whole; 7 / 0 since R7-03, not flown yet). Seven FLIGHT cells. R7-03's `CheatsStayOffInARaceOnly` presses one cheat switch on through stock's own handler, leaves another on and runs the sweep of a scene: both are off in the race, both on in a single-player save. R3E-09's two each start their own recording and drop it again: `ACheatSwitchMarksARaceFlightOnly` turns stock's unbreakable joints on and waits for two looks of the recorder, `MaxProgressionMarksARaceFlightOnly` right-clicks stock's Max Progression (four milestones) and asks for the batch's flight baseline back. R3E-13's two commit a recording of an unloaded copy of the active vessel and drop both again: `ADestroyedLeftoverIsFiledOnce` lowers the copy into the air until stock destroys it (main files the loss as `VesselDestroyed` once in every save, and a race save adds no `VesselEnded` row), `AnUnloadedLeftoverDoesNotEnd` destroys its object as a scene unload does (no row in either). In R3E-08's two, each starts its own recording, uses a tool and drops the recording again: `ToolsMarkARaceFlightOnly` calls the handler of stock's teleport with no move, `CheatedFundsMarkARaceFlightOnly` adds and takes back funds under the debug menu's reason. In a race save the recording holds the test-tools mark from its start and the tool; in a single-player save it holds nothing and its node has no `TOOL_USE`. Self-skip with a recording already running or no unpacked vessel, the funds cell also without a career. Its own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `RaceFactsTrackingStation` | 1 | 0 | 0 | 1 | 0 | 1 | RACE-20-single-player-hosts (multiplayer R3E-13, flown green `2026-12-24_0143`, 1 / 0, pinned as the boot's running tally `total=7 passed=6 skipped=1`). One TRACKSTATION cell, `ADeletedLeftoverGetsOneRow`: a committed recording's unloaded vessel is deleted by the confirm of stock's Tracking Station delete, and the ledger holds main's one `VesselTerminated` row and no `VesselEnded` row, in a race save and in a single-player save. Self-skips with no vessel in the save to copy. The race half is at the end of RACE-10-flight-batch (T-36, green 2026-12-23, `2026-12-23_1831`) | A |
| `RaceLaunch` | 3 | 0 | 2 | 0 | 0 | 3 | SITES-3-launch-rules (multiplayer R2-14, LIVE-PROVEN 2026-12-23 on its first flight `2026-12-23_0453`, PASS attempt 1, 77 s; the cells are R2-08's). In a race save created without the other launch sites: `OtherSiteLaunchRefused` (SPACECENTER: stock's `StartWithNewLaunch` from the desert site starts nothing), `OtherSitesOptionHeld` (SPACECENTER: the option is off after the load, its switch in the stock difficulty window is grey with its tooltip, and a window closed with the option on leaves it off) and `EditorListsOwnSitesOnly` (EDITOR: the launch site list holds the launch pad and the runway only). All self-skip outside such a race | A |
| `RaceLooks` | 2 | 0 | 2 | 0 | 0 | 2 | RACE-9-sc-batch (MULTI, LIVE-PROVEN 2026-12-23 with all twenty cells, `2026-12-23_1006`, 51 s; multiplayer T-29; `total=2 passed=2 failed=0 skipped=0` pinned whole in the race save the lane makes). Multiplayer R5-11; passed by hand on the PC on 2026-12-23, with and without the expansions. Two SPACECENTER cells. `SuitChoiceIsBlockedInARaceSaveOnly` (R5-14, passed by hand on the PC on 2026-12-23): stock's suit window offers every suit without a race mark; with one it opens on the worn suit, its suit buttons are grey with the reason on stock's label, a forced choice changes nothing and the helmet button works. `OwnCrewWearsTheLook`: for each of the four race looks a dresser on the loaded roster puts the crew in stock's suit of the look, once; a kerbal added or hired is dressed as he joins, applicants and tourists are not; the dress survives stock's save and load; every kerbal is put back. Runs in any save with a crew. PROMOTED to bucket **A** by that flight | A |
| `RaceMode` | 9 | 0 | 9 | 0 | 0 | 9 | RACE-9-sc-batch (MULTI, LIVE-PROVEN 2026-12-23 with all twenty cells, `2026-12-23_1006`, 51 s; multiplayer T-29; `total=9 passed=9 failed=0 skipped=0` pinned whole in the race save the lane makes). Multiplayer R1-03, 2026-11-17, R1-04 with R1-24 and R1-25, 2026-12-22, R1-18, R1-20 and R1-21, 2026-12-23. Nine SPACECENTER cells. The four newest, of which the first two have NEVER FLOWN and the third was red once on its own float comparison (fixed): `ContentProbeMatchesRnD` (R1-20: the tech tree the race's content check reads is the one stock's R&D holds, node by node, and the parts, resources, bodies, experiments, 66 physics settings and planets it reads are there; it needs no race); `PhysicsChangeIsNamed` (R1-20: with stock's `DragMultiplier` halved the comparison names it with both values, and it is put back; it needs no race); `ProgressionSettingsHeld` (R1-21: the nine progression settings are the race's after the load, the ones stock's difficulty window shows are grey in both its sections with the reason as tooltip, and a window closed with all nine changed leaves them as they were) self-skips outside a race save; `SettingsPagesOpenAndClose` (R1-18: the two pages Settings opens in a running race are built in the main menu's skin, lock the game while they are up, leave no lock and change nothing; the second needs the race's shared folder; a picture of each) self-skips outside a running race save. The race gate's three (R1-04): `GateIsTrueInARaceSave` (the gate holds the live race scenario's mark and answers yes to both questions) and `InertKeepsTheMark` (with the off-timeline state forced for one frame, `HasRaceMark` stays true and `IsRaceActive` turns false) self-skip outside a running race save; `GateReadsTheGameBeingEntered` (a resumed flight reads `FlightDriver.FlightStateCache`, every other request and an empty cache read `HighLogic.CurrentGame`; the stock statics are put back) needs only a loaded game with a persistent.sfs. The race freeze's one (R1-25), `FrozenWhileRewatching` (the race host wired the live rewatch answer; with it forced to yes a race write is refused, logged once, and allowed again after), self-skips outside a running race save. The fifth, `MarkSurvivesSaveLoad`: a `ParsekRaceScenario` proto added to a scratch copy of the loaded game (FLIGHTSTATE removed, so no vessel is built) must survive stock's `new Game(node)`, `GamePersistence.UpdateScenarioModules`, `Game.Save` and a second load byte-equal, an unknown key and child included; in a race save the live module must be instantiated and write its node back verbatim (that half logs and returns in a save with no race mark). The live proof that stock keeps and writes back the node of a `ScenarioCreationOptions.None` module (the decompiled stock code says it does: options are read only to add or remove a module). Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips without a loaded game, a save folder or the save's persistent.sfs. The four without `ContentProbeMatchesRnD`, `PhysicsChangeIsNamed`, `ProgressionSettingsHeld`, `SettingsPagesOpenAndClose` and `FrozenWhileRewatching`, which NEVER RAN in a race save, were flown by hand on 2026-12-22 (DLL sha256 prefix 87c6283533bb): 2 passed and 2 skipped in a normal save, 4 of 4 in a marked save (a Sandbox copy with a mark written by hand, at the Space Center only), and again after main was merged (1982e0536): 2 passed, 2 skipped in a normal save. Their first run that day failed on a bug of the test itself (it handed stock `Game(ConfigNode)` the GAME node, not the node that holds it), fixed before this one. PROMOTED to bucket **A** by that flight | A |
| `RaceRivalBeside` | 1 | 1 | 0 | 0 | 0 | 1 | RACE-36-beside-a-friends-station, RACE-37-beside-a-friends-lander and RACE-60-rival-through-a-pause (all green): it watches a rival's ship the running race draws within 2 km of the player's, and the next piece of its flight where that takes over, and skips without a race save or without one so near | B |
| `RaceRivalFilter` | 1 | 1 | 0 | 0 | 0 | 1 | RACE-65-rivals-filter-buttons (multiplayer R7-18, authored 2027-01-01, not flown yet; `total=1` pinned). In map view it works the rivals' filter buttons at the end of stock's filter bar: their place, color and hover, no number, a click, a right click, stock's type button and the switch of the Space Race window. It skips without ships of two rivals on the map | A |
| `RaceRivalFilterTrackingStation` | 1 | 0 | 0 | 1 | 0 | 1 | RACE-65-rivals-filter-buttons, its second batch (pinned as the boot's running tally `total=2`). The same checks in the Tracking Station, and the rows of its list | A |
| `RaceRivalDock` | 1 | 1 | 0 | 0 | 0 | 1 | RACE-46-friends-station-dock, RACE-47-friends-supply-route, RACE-49-friends-mun-station, RACE-50-rivals-long-stay, RACE-51-rivals-base-route and RACE-58-rivals-hurrying-ship (`total=1` pinned, `passed` as a count): it watches a rival's looped ship come in to its own player's station or base from 100 m and dock, within 2 km of the player's ship, for 4 s after the dock or until its launch is over (at the dock for a supply route), turns the camera to the two and takes a picture; it skips without a race save or without such a ship | B |
| `RaceRivalIsolation` | 3 | 3 | 0 | 0 | 0 | 3 | RACE-23-rival-cells-pad (MULTI, LIVE-PROVEN 2026-12-23_1743 by multiplayer T-35, 3 / 0; the soi and landing lines must read records=True contracts=True) (multiplayer R3W-30, 2026-12-23, branch `mp/r3w-23-rival-flags`). Three FLIGHT cells. `RivalSoiCrossingChangesNothing` and `RivalLandingChangesNothing` send a flight made in the cell from an orbit of the home planet into the reach of its moon, and from an orbit of the moon to its ground, where it stays; the records, contracts, currencies, ledger, noted events, recordings, vessels and network of the player are compared line by line before and after. They need a landed active vessel, and a career save to compare records and contracts. `FrozenRaceShowsRivals` (needs a shared mission): with the race's writing held as in a Mission Rewatch a rival still flies, and no file of the race folder changes. | B |
| `RaceRivalLane` | 20 | 20 | 0 | 0 | 0 | 20 | RACE-23-rival-cells-pad (MULTI, player on the pad, 18 / 2) and RACE-24-rival-cells-orbit (player in orbit, 14 / 6), both flown on 2026-12-23 by multiplayer T-35 (RACE-23 green; RACE-24 red on its own tally pattern alone); between them every cell is required by its own line (the first thirteen passed by hand on the PC on 2026-12-23). Twenty FLIGHT cells. `RivalCoastIsBridged` and `RivalStageEndsQuietly` (multiplayer T-47, 2026-12-23, branch `mp/t-47-coast-and-quiet-end`; both passed on the PC on 2026-12-23) make their flights in the cell: a coast without a record, two fifths of a round long, is flown on its orbit 10 km ahead of an active vessel in orbit, on the map as well, where the straight line runs through the planet; of two stages that end in the same second near a landed active vessel, the one that came down under its parachutes ends without an explosion and the other one explodes. `RivalFlagRecordsFromStanding`, `RivalFlagIsNotAVessel` and `RivalPlaqueOpensStockDialog` (multiplayer R3W-23 to R3W-25, 2026-12-23, branch `mp/r3w-23-rival-flags`; all three passed on the PC on 2026-12-23): three flags written into a rival's shared file and read back give two records and none on the pad (needs a shared mission); a flag 10 m from a landed active vessel stands upright within 0.1 m of its place, runs and collides with nothing, is in no vessel list and no save, and goes with its date and with the lane; one before the camera is found under the pointer, opens stock's plaque dialog with the rival's text, and the controls answer again after it. `LeftoverStaysInOrbit` and `LeftoverStandsOnSurface` (multiplayer R3W-11, 2026-12-23, branch `mp/r3w-11-leftovers`; both passed on the PC on 2026-12-23) give a rival lane one flight made in the cell that ended ten seconds ago, on the active vessel's orbit 10 km ahead of it or on the ground 2 km north of it: its ghost and its map vessel are within 50 m of the place stock's own math gives, the icon is of the type its owner gave, and it goes at the date the row names and stays without one; the first needs an active vessel in orbit, the second a landed one, neither a shared mission. `RivalEvaGhostInRivalLook` (multiplayer R5-09, 2026-12-23, branch `mp/r5-09-rival-looks`) gives four rivals one look each and the same flight, whose ship it replaces with two kerbals recorded in the expansions' suits; every kerbal of every rival's ghost must draw the stock suit of that rival's look, or the one that stands in for it; it self-skips with no mission to share or with none that begins within 50 km. `RivalLaneFrameCost` (multiplayer R3W-32, 2026-12-23, branch `mp/r3w-32-lane-cost`) lets three rivals each share the save's missions (816 flights on H15's save) and, at the moment most of them are under way and with nothing left to open or build, asserts that the median frame of the lane stays under 1 ms and 0.5 ms a ghost, a limit written before the first run (that run: 1.746 ms with 24 ghosts, on a busy PC and with the lane still opening flights, which the cell now waits out); it self-skips with no mission to share or when no rival's ghost stands. `RivalMapVesselIsGuarded` (multiplayer R3W-18, 2026-12-23, branch `mp/r3w-18-rival-map`) drives such a lane at a moment inside a flight: one map vessel with the rival's name and color, a guarded ghost, no node of the network, targetable but not flown, renamed or watched (R3W-19), in no save, gone after the flight; it self-skips with no mission to share. `LazyOpenAtWindow` (multiplayer R3W-10, 2026-12-23, branch `mp/r3w-10-lazy-open`) drives such a lane long before every flight, just outside the lead and inside it: nothing is opened before its time, then the first flight is opened before it starts, over several frames and never two flights in one; it self-skips with no mission to share. `RivalFlightPlaysAsGhost` (multiplayer R3W-09, 2026-12-23, branch `mp/r3w-09-flight-rival-lane`) drives a rival lane of its own over such a scratch cache at a moment inside one of its flights: the flight is opened and has its ghost in the rival engine, with no working collider and no vessel, unknown to the player's own engine, and it is gone with the lane; it self-skips with no mission to share. `RaceRuntimeSceneCalls` (multiplayer R3W-08, 2026-12-23, branch `mp/r3w-08-rival-scene-calls`) opens a race session over such a scratch cache and calls the scene's start and end on it: no store before and after, every shared flight between, none of them once `local.cfg` hides the rival (R3W-13), the running session untouched; it self-skips with no mission to share. `RivalStoreBuildsFromScratchCache` (multiplayer R3W-05, 2026-12-23, branch `mp/r3w-05-rival-store`) runs the real export of the save into a scratch folder, makes it one rival's cache, and builds the `RivalStore` while every trajectory and ghost file is locked: every shared flight is there and playable, and the paths the store gives load the first one; it self-skips with no mission to share. `RivalHeadersFromScratchTree` (multiplayer R3W-03, 2026-12-22, branch `mp/r3w-03-rival-header`) reads the tree files the exporter makes of the save's own missions with `RivalFlightLoader.TryReadHeaders` and asserts one header per shared flight, playable against the live bodies and equal to the own recording, nothing added to the own list, and half a file refused with every flight unplayable; it self-skips with no mission to share. `RivalPayloadFromScratchCache` (multiplayer R3W-04, 2026-12-22, branch `mp/r3w-04-rival-payload`) copies one committed recording's files (one with a Relative section when there is one) into a scratch folder, loads them with `RivalFlightLoader.TryLoadPayload` against the live bodies and parts, and asserts no Relative section, no point still in metres, installed parts in the ghost, and a missing file that makes its flight unplayable; it self-skips without such a recording. `RivalPolicyOnTestEngine` (multiplayer R3W-06, 2026-12-22, branch `mp/r3w-06-rival-policy-and-frame`) plays a `RivalFlight` made from the save's first usable committed recording on an engine of its own under `RivalPlaybackPolicy`: the ghost is built, it is gone in the frame its flight is over, no vessel is added, and a disposed policy no longer acts. `RivalFrameFlagsAndOpens` (R3W-07, same branch) runs `RivalLaneFrame` over the same flight before, inside and after its window, without and with its payload, shown and hidden. Both self-skip without such a recording. `RivalFlightFromOwnRecording` (multiplayer R3W-02, 2026-12-22, branch `mp/r3w-02-rival-flight`) builds a `RivalFlight` from the save's first committed recording with two points and no Relative section, and asserts the lists are empty before the payload, the payload attaches once, its segments are the recorded ones plus the bridges the own ghost plays, and the fixed rival answers; self-skips without such a recording. `LandedMapVesselIsInert` (R3W-17, 2026-11-17; rebuilt by R3W-33, 2026-12-22): a foreign lane's ghost standing on the ground 40 m from a landed active vessel, built on a carrier orbit through `GhostMapVessels.TryLoadGhostProtoVessel` with its pose given by the lane's provider. It asserts the pid is in the guard set at `onVesselCreate`, a one-part `Ghost: ` marker under the owner it was built for, FLYING or SUB_ORBITAL and never landed or splashed, never loaded and never unpacked over 120 frames, icon mode Placed at the lane's pose, and a real `GamePersistence.SaveGame` to a scratch slot writes no VESSEL for it; it then removes the vessel and the slot. Self-skips without a landed or splashed active vessel or under time warp. Bucket **B** until RACE-23 and RACE-24 have flown green | B |
| `RaceSaveLoad` | 2 | 1 | 1 | 0 | 0 | 2 | RACE-28-older-saves-refused (multiplayer R1-29, live-proven 2026-12-24; `total=2 passed=1 failed=0 skipped=1` pinned whole in both scenes). In a race save, over stock's own two load methods: `FlightLoadsOnlyItsOwnQuicksaves` (FLIGHT: the quicksave of the flight in the air may be loaded, a Space Center save is turned back and the flight goes on) and `SpaceCenterLoadsNothingOlderThanAMergedFlight` (SPACECENTER: a flight's save that has the merged flight may be loaded, one without it and a Space Center save are turned back; it skips without a merged flight). Both skip outside a race | B |
| `RaceSaveLock` | 5 | 1 | 4 | 0 | 0 | 5 | RACE-42-saves-need-parsek (multiplayer R7-11, NEVER FLOWN; `total=5 passed=4 failed=0 skipped=1` at the Space Center and `total=5 passed=1 failed=0 skipped=4` in flight, pinned whole). In a race save, over stock's own save and load code: `ARaceSave_IsLockedOnTheDisk_AndParsekOpensIt`, `WithoutParseksReaders_StockRefusesIt_AndLeavesTheFile` (Parsek's readers off, as in a KSP without it), `SaveLoadSave_ChangesNothingThatStockDoesNotChange`, `TheSpaceCentersLoadWindow_ReadsALockedSave` (SPACECENTER) and `F9_OpensTheLockedQuicksaveOfThisFlight` (FLIGHT, last: stock's quicksave and quickload). All skip outside a race | B |
| `RaceSetupMenu` | 3 | 0 | 0 | 0 | 0 | 0 | RACE-21-start-new-window (LIVE-PROVEN 2026-12-23 (`2026-12-23_1011`, 3 of 3); the first flight `2026-12-22_2300` was red on a lock of stock's own; multiplayer R1-14, branch `mp/r1-14-start-new-window`; `total=3 passed=3 failed=0 skipped=0` pinned whole). Three MAINMENU cells. `PagesOpenAndCloseCleanly`: Start New opens the Singleplayer / Multiplayer window, Singleplayer leads to stock's own window with stock's lock, Multiplayer to its page, Continue lists six probe saves the cell writes and deletes (four with a note) and opens with the last played one in order picked, Back / Cancel / Escape / every popup cleared each leave no lock, and every page fits the screen at UI scale 1, 1.5 and 2; one picture per page. `CreatePagesOpen` (R1-15, 2026-12-22, branch `mp/r1-15-create-join-pages`): the two Create pages over an empty folder, a refusal in words, stock's difficulty panel and back, the four suits as pictures, nothing made. `JoinPagesOpen` (R1-17, the same day and branch): the two Join pages over a folder with one game of the cell's own, the creator's suit greyed with his name, the question before a start over, nothing made. The three scene columns are 0 because it runs at the main menu. Bucket **B** until its first green flight | B |
| `RaceSites` | 4 | 0 | 4 | 0 | 0 | 4 | RACE-62-planet-mod-game (under Kopernicus) and RACE-9-sc-batch (MULTI, LIVE-PROVEN 2026-12-23 with all twenty cells, `2026-12-23_1006`, 51 s; multiplayer T-29; `total=4 passed=4 failed=0 skipped=0` pinned whole at site 1 in the race save the lane makes). Multiplayer R2-03 to R2-07 and R2-16. `PatchHeights`: in a race save the ground of sites 1 to 3 equals the stock KSC's, raised to the site's height, within 0.5 m under the pad, the runway's west end and the centre, stays below the paving at seven more points of the footprint, and none of the three patches changes a height on the far side of Kerbin. `HomeSiteMoved` (R2-04): the live launch points lie within 10 m of the pad's middle and of the runway's middle line at the player's site, over that site's ground, and what stock remembers of the space center and its ground stations agrees with where they stand within 2 m; the camera's opening view hangs within 45 m (20 m until R7-17, for Kopernicus' own view) of 459 m over the space center; it logs what stock remembers of the launch points. `CopiesPresent` (R2-07, R2-06's checks in it): a scenery copy stands at each site but the player's and none there; each holds no component outside the allow list, no tag and no trigger, has its launch point within 1 m of the real one's, turned to that site, at the site's height, and a ray at the ground layer finds the pad's surface on it as on the real one. `GrassPlates` (R2-16): the grass plates of the space center and of each copy carry their own site's colour, and none is laid over them at the stock KSC. All self-skip outside a race save. Passed by hand at sites 1, 2 and 3 on 2026-12-23. PROMOTED to bucket **A** by that flight | A |
| `RaceSitesFlight` | 6 | 6 | 0 | 0 | 0 | 6 | RACE-10-flight-batch (T-35, LIVE-PROVEN 2026-12-23, `2026-12-23_1831`) (multiplayer R2-05, R2-07, R2-09 and R2-11, 2026-12-23). `CopiesPresentInFlight`: `RaceSites`' `CopiesPresent` in a flight. `CraftStandsOnEachCopy`: stock's Set Position eases the active craft down onto the launch pad of each copy in turn; it stands there whole within 3 m of its height on the real pad, `landedAt` is empty, and the copy is drawn. It leaves the craft on the last copy. `RecoveryDistance` (R2-11): the distance stock pays a recovery by is under 3 km from the player's own launch pad and the true one from the other sites' pads. `HomeGroundStation` (R2-11): the network holds the space center's own ground station, and it sends from within 3 km of the player's site at its height; it also self-skips with the communication network off. `RetirementCirclesAtHome` (R2-05): the circles in which a parked flight has ended answer Pad and Runway at the player's own site and nothing at the launch pads of the others. `HomeMiniBiomes` (R2-09): the craft, eased onto the player's own launch pad and then onto the nearest level ground of the space center, is at `LaunchPad` and at `KSC`; it logs the ground tags within 1 km of the pad and what the biome map says there. All self-skip outside a race save. Passed by hand at sites 1, 2 and 3 on 2026-12-23 | B |
| `RaceSitesStock` | 5 | 0 | 5 | 0 | 0 | 5 | SITES-2-sites-restore (multiplayer R2-13, LIVE-PROVEN 2026-12-24 on its first flight `2026-12-24_0051`, PASS attempt 1, 87 s; `total=5 passed=5 failed=0 skipped=0` pinned whole; the cells are R2-02's, R2-03's, R2-04's, R2-07's and R2-16's). `NoPatchesWhenStock`: a single-player save loaded after a race save has no ground patch of a race and other ground at sites 1 to 3 than a race lays there. `StockRestored` (R2-04): the same reading as `HomeSiteMoved` at the stock place, and stock's own placement numbers. `NoCopiesWhenStock` (R2-07): no scenery copy hangs under Kerbin's terrain. `KerbinIsStock` (R2-02): size, turn, gravity, space center placement and nine ground heights are the ones a race asks for; the line prints each in full. `GrassPlatesWhenStock` (R2-16): nothing is laid over the grass plates' own colour. All self-skip in a race save. Its own category because it needs the other kind of save; they also passed by hand after each of the three sites on 2026-12-23 | A |
| `RaceRivalLaneTrackingStation` | 2 | 0 | 0 | 2 | 0 | 2 | RACE-24-rival-cells-orbit (its second batch, multiplayer T-36: LIVE-PROVEN 2026-12-23_1817 with one cell). `FlyReachesItsVesselPastTheDebrisLimit` (multiplayer R1-30, passed on RACE-24 on 2026-12-26, `2026-12-26_2316`): with the race's debris limit leaving the oldest vessel out of a real save, Fly gets the place in the save of the vessel it asked for, and a debris piece to be flown is saved after all, as debris; it skips without two vessels. The other cell passed by hand on two saves on 2026-12-23 (multiplayer R3W-20). `TrackingStationListsARival`: the station's rival lane opens a flight of a scratch cache and builds its map vessel, stock lists it under the rival's name, a click selects nothing, Fly is refused with the rival's text, the clean-up before stock's Fly takes it out of the live list, the lane puts it back, and it is gone with the lane; it self-skips with no mission to share. Bucket **B** until RACE-24 has flown green | B |
| `RaceSitesTrackingStation` | 1 | 0 | 0 | 1 | 0 | 1 | RACE-10-flight-batch (T-36, LIVE-PROVEN 2026-12-23, `2026-12-23_1831`, 1 / 0) (multiplayer R2-11, 2026-12-23). `MapKscNode`: in a race save the one KSC marker of the map, both the object it is drawn at and its waypoint, lies on the runway of the player's own site. Self-skips outside a race save. Passed by hand at sites 1, 2 and 3 on 2026-12-23 | B |
| `RaceStats` | 1 | 1 | 0 | 0 | 0 | 1 | RACE-54-extra-entries since R9-06, not flown with it yet (multiplayer R9-03): in the second player's save, on the pad, pinned as the boot's running tally `total=3 passed=3 failed=0 skipped=0`. `TheWatchReadsWhatStockReads` turns the watch over the flown ship on for its own recording of a few seconds, in whatever save it runs, and drops the recording: the weight and the value it notes, at the launch or in the orbit, are the ones `Vessel.GetTotalMass` and `ShipConstruction.GetPartCosts` give, launch clamps left out, and so are the parts. Self-skips without an unpacked ship on its pad or in an orbit, and with a recording already running. Its own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `RaidernickParts` | 4 | 4 | 0 | 0 | 0 | 4 | PP-83-part-parity-raidernick-states (flown 2026-12-28, 4 of 4; todo STERLING-AND-SMALL-PACKS). Four FLIGHT cells over every loaded Raidernick part that carries their modules: every door, boom and decoupler moves on its event; every engine clip moves on the ignition; every saved shape and paint is shown; every field and button Parsek reads is on its module | A |
| `ReFlyWorldPreservation` | 6 | 6 | 0 | 0 | 0 | 6 | S4.2 | A |
| `ReStockCompat` | 11 | 11 | 0 | 0 | 0 | 11 | MC-2-restock-compat (`modded-compat` instance profile, LIVE-PROVEN 2026-08-04 run `2026-08-04_2011`, PASS attempt 1, tally pinned WHOLE at `total=9 passed=8 failed=0 skipped=1`; two ghost-geometry members added 2026-11-21 (todo RESTOCK-GHOST-SKIRT-AND-CHUTE), pin now `total=11 passed=10 failed=0 skipped=1`; the one skip is `ReStockAloneNormalScanNonEmpty`'s inverse gate, which Waterfall's presence on that profile closes by design. This row read `-` until 2026-09-06 and was simply stale - the spec has driven the category since 2026-08-04) | B |
| `RealChuteGhostVisual` | 7 | 7 | 0 | 0 | 0 | 7 | PP-16-part-parity-realchute-air (LIVE-PROVEN `2026-12-21_0057`, 6 / 0 with 1 skip; todos REALCHUTE-SUPPORT and REALCHUTE-VAB-LOOKS). Seven FLIGHT cells over RealChute parts built through the real ghost pipeline from a one-part snapshot carrying the RealChute module: RC_cone_double builds one packed canopy per RealChute canopy (hidden, cap on); its two canopies open, cut and repack on their own events (the canopy index as moduleIndex); RC_stack's deploy from packed plays the pre-deployment clip, then the full clip; RC_cone_double's case takes the ProceduralChute size the snapshot names; a RealChute-patched stock chute builds and opens; RC_cone_double and a patched stock chute with non-default case, canopy and model ids draw the library canopy model at its scale, the canopy textures and the case texture (REALCHUTE-VAB-LOOKS). Every cell self-skips without RealChute. Its own category so no pinned `BATCH_COMPLETE` tally moves. The host is the `modded-realchute` profile | A |
| `RealChuteRecording` | 1 | 1 | 0 | 0 | 0 | 1 | PP-171-realchute-canopies-recorded (todo REALCHUTE-SUPPORT; green 2026-12-29 `2026-12-29_1937`). One FLIGHT cell, skipped without the mod: the two canopies of RealChute's cone open, are cut and are packed again through the mod's own methods, on the flown ship and then in the background, and each recording holds each canopy's events in order | A |
| `RecordedSignals` | 3 | 3 | 1 | 1 | 0 | 2 | H33 | A |
| `RangeExtenderFocus` | 2 | 2 | 0 | 0 | 0 | 2 | PP-98-range-extender-focus-is-no-switch (todo PHYSICS-RANGE-EXTENDER-SUPPORT; not flown yet, interim pin). Two FLIGHT cells, skipped without the mod or without a landed ship 3 to 90 km away: the mod's focus jump leaves the recording on the flown ship, and a far ship recorded in the background stays on its ground while the mod lifts it | A |
| `Recording` | 1 | 0 | 1 | 0 | 0 | 0 | LT-2-long-tail-spacecenter (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at SPACECENTER with zero skips) | A |
| `RecordingFinalization` | 3 | 3 | 0 | 0 | 0 | 0 | H19 | A |
| `RecordingInvariants` | 2 | 2 | 0 | 0 | 0 | 0 | H5 | B |
| `RecordingStore` | 2 | 2 | 2 | 2 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips over the injected 274-recording corpus) | A |
| `ReentryFx` | 4 | 4 | 0 | 0 | 0 | 2 | H52 (flown 2026-08-28, executes 3 of 3; a fourth cell 2026-12-02, the ghost sheath drawing when Firefly zeroed stock's fire, not yet flown) | A |
| `RenderComposition` | 1 | 1 | 0 | 0 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `ReplayMarks` | 3 | 3 | 0 | 0 | 0 | 3 | PP-151-replay-marks-losket (FLIGHT, operator, `modded-realchute`), LIVE-PROVEN 2026-12-29 (`2026-12-29_1215`, 3/3; todo LOSKET-MARKS-ON-REPLAYS). Three cells over Losket's scorch, soot and dust on a ghost: a real marked ship against its ghost, the scorch along an entry with a dropped stage, and the frame time. Each skips without the mod | A |
| `RepaintGhost` | 1 | 1 | 0 | 0 | 0 | 1 | PP-158-repaint-in-flight-replay (modded-paint, operator), authored 2026-12-28, passed in the first flight 2026-12-29 (todo TEXTURES-UNLIMITED-SUPPORT). One FLIGHT cell: up to three painted parts of each kind that puts materials of its own on a ghost, repainted by the event, against a ghost built in that paint and, after a restart, the built one. Skips without a paintable part | A |
| `RepaintRecording` | 1 | 1 | 0 | 0 | 0 | 1 | PP-158-repaint-in-flight-replay (same todo, passed in the first flight 2026-12-29). One FLIGHT cell: a ship under recording painted twice through Textures Unlimited's own methods writes one event for each. Skips without a recording or a paintable part | A |
| `ResearchBodies` | 5 | 0 | 5 | 0 | 0 | 5 | RBD-1-hidden-planet-finds (`modded-discovery` instance profile, operator, LIVE-PROVEN `2026-12-23_0200`, 5 / 0, tally pinned whole; todo RESEARCHBODIES-SUPPORT). Five SPACECENTER cells over the real mod's own methods: a replayed flight finds no planet and a real vessel does; a research plan's bills and refund are filed once under the planet's name; a found planet raised again shows at stock's discovery level; a found planet hidden again comes back when the clock reaches its row; the two-level Observatory is filed at level 2 and not upgraded again. The first four self-skip without the mod, a career or a hidden planet, the fifth without an upgraded Observatory (the lane upgrades it first). Its own category so no other tally moves | A |
| `ResourceManifest` | 1 | 1 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `ResourceReconciliation` | 1 | 0 | 1 | 0 | 0 | 0 | LT-2-long-tail-spacecenter (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at SPACECENTER with zero skips) | A |
| `ResourceTopBar` | 2 | 0 | 2 | 0 | 0 | 2 | H71-resource-topbar-ksc (authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2038`, PASS attempt 1, 46 s wall, every verifier PASS or REPORT, the `BATCH_COMPLETE` line matched verbatim, and exactly ONE ERROR line in the log - the spec's own named carve-out for the top-bar probe's `Science reconcile dump (post-walk)`, with no other. Predicted on the 2026-09-07 second census (scratch CEN-2, run `2026-09-07_2017`) at 1 of 2 over `career-earned-ksc`, the vessel-less earned career built for it: `CurrencyTooltipResolvesWidgetScreenRects` executes and passes. The FIRST execution of either cell anywhere - both are career-only AND read the stock currency widgets, which exist only at the Space Center, so LT-2's sandbox host skipped them "career-only" and every FLIGHT career skipped them "no currency widget present". `TopBarReflectsLedgerAfterRecalc` skipped because on an EARNED career the ledger reconstruction runs above the live pools and the drawdown guard uplift-clamps the funds / science patch. THAT SKIP WAS RE-READ AS THE CONTRACT ON 2026-09-08 and the category is now driven WHOLE at 2 of 2, run `2026-09-08_1038`: the clamped branch is not an unmeasurable state, it is the drawdown guard doing its job, and it is the branch EVERY seeded career takes (seed == live, so seed + the cell's probe credit > live; census CEN-8 on `fresh-career` skipped identically, which is what converted "an earned-career property" into "every host the suite owns"). The cell now asserts the guard on that branch - live funds and science hold their pre-probe values and no `OnFundsChanged` / `OnScienceChanged` fires - and keeps the original delta-and-event contract for a host whose reconstruction lands at or below live. PROMOTED to bucket **A** by that flight, on the promotion rule below; H71 is an ordinary single-category lane, so it joins A1's path rather than A3's. The ERROR-line carve-out for the probe's own reconcile dump is unchanged) | A |
| `RevertFlow` | 1 | 0 | 0 | 0 | 1 | 1 | H64-revert-flow-isolated (ISOLATED, LIVE-PROVEN 2026-09-06, run `2026-09-06_2013`: PASS attempt 1, 60 s wall, every verifier PASS or SKIPPED, `BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RevertFlow scene=FLIGHT` pinned whole. EXECUTED 1 of 1. The first committed spec anywhere to drive STOCK REVERT TO LAUNCH: over `gs1-two-stage-pad` it records, stages off the pad, invokes KSP's own revert through the `FlightDriver` reflection surface, and asserts Parsek soft-unstashes the live tree with NO merge dialog. The fifth guard - whether the `FlightDriver` revert surface resolves on this KSP build, never exercised at run time anywhere before - did NOT fire, so the probe is live against KSP 1.12.5. Claims D1 `commit-revert-merge` with a stated honest limit: this is the REVERT half only) | A |
| `RevertVesselStrip` | 1 | 1 | 0 | 0 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `Rewind` | 39 | 27 | 6 | 0 | 6 | 25 | R7a / R7c | A |
| `RewindSaves` | 1 | 1 | 1 | 1 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips over the injected corpus) | A |
| `RouteDockCapture` | 6 | 0 | 0 | 0 | 6 | 6 | H55 (ISOLATED, GREEN run 2 2026-09-01 `total=6 passed=6 failed=0 skipped=0`, nightly; run 1 `passed=1 failed=5` - RED on an authoring defect in the cells' own partner rig, which carried no `ModuleCommand` part so the undocked half was debris and no split branch, hence no route-window completion, was created; rigs re-rooted on a probe core, and run 2 pins the whole tally. The ordinary path executes 0 of 6, so the isolated arg is the only way to run any of it. Pins `total=6` exactly, `failed=0` asserted, plus one REQUIRED token per cell) + H56 (ISOLATED, AUTHORED 2026-09-02, NEVER FLOWN - the SAME six cells on a SECOND host, `rover-route-recorded`, whose active vessel is a 17-part LANDED rover instead of H55's PRELAUNCH pad rig. Two products H55 structurally cannot buy: the origin-proof probe's non-PRELAUNCH branch, which decides roadmap Tier B item 4, and the SURFACE flavor of the five capture cells. Driver, batch and token shapes are H55's step for step so a census delta is attributable to the host alone; `total=6` is shared and attribute-exact, so a seventh cell reds BOTH members, and the `passed=`/`skipped=` split is interim until its first census) | B |
| `RouteEscrowContention` | 7 | 0 | 0 | 0 | 7 | 7 | H60 (ISOLATED, LIVE-PROVEN 2026-09-02 `2026-09-02_1314` PASS attempt 1, `total=2 passed=2 failed=0 skipped=0` pinned whole, nightly - roadmap Tier C item 10, two STORED routes contending for ONE physical source through the production `RouteOrchestrator.Tick`. A MULTI-STOP holder route reserves its SUMMED pickup manifest at dispatch, fires only its first window, and the still-held second window blocks a competitor on the competitor's OWN crossing with the M6 `source-reserved:` token; the holder's second window then releases AND debits in the same instant, so the competitor stays blocked on unchanged numbers with the cause flipped `escrow` -> `physical` - the reserve/release PRE-IMAGE invariant driven live. A second cell drives the only release that DOES free a competitor: `RouteStore.RemoveRoute` on the holder mid-cycle. Its own category, not two more `RouteDockCapture` or `Logistics` cells, precisely so those categories' pinned `total=6` / `total=47` do not move. Pins `total=2 passed=2 failed=0 skipped=0` WHOLE, plus eight phase tokens - six production `[Route]` lines and one `EscrowContention:` summary per cell, with the measured `raw=11 netted=5` / `raw=5 netted=5` pair carrying the pre-image invariant. A THIRD cell (2026-10-16, roadmap IR-10, todo ROUTE-ESCROW-LOST-ON-SCENE-SWITCH) runs the production scene-switch escrow clear between the holder's windows and asserts the next tick's pre-pass rebuilds the hold before the competitor gates; the pin moved to `total=3 passed=3` with its own token block. Two more cells (2026-11-16, todo ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW: a docked-origin competitor holds on the holder's escrow, and a drained source caps the holder's delivery at what it picked up) moved it to `total=5` with an INTERIM split until their reading run. A sixth cell (2026-12-24, todo ROUTE-SHIPS-SENT-TO-A-STATION-THAT-WILL-BE-FULL: a route launch waits while a ship on the way will fill the station) moved it to `total=6`. A seventh (2027-01-01, todo ROUTE-PRIORITY-AT-A-SHARED-DEPOT: the depot keeps the load of the more important of two routes) moved it to `total=7`, the split INTERIM until its reading run. ARMED DISCIPLINE COMPLETE the same day: armed re-flight `2026-09-02_1339` PASS attempt 1 on the whole pin with `mismatches=[]`, and a negative control - cell 1's `causeAfterWindow` flipped `physical` -> `escrow` - red on exactly that one token with zero forbids, so the pin discriminates rather than merely passes. The two runs drew different source pids and read identical amounts. D10 `multi-origin-escrow` is CLAIMED off the completed discipline, as a third owner contributing the ORCHESTRATOR-driven form H38's and H40's hand-reserved cell cannot reach) | A |
| `RouteGhostPlacement` | 1 | 1 | 0 | 0 | 0 | 1 | H59-surface-route-map-lines (FLIGHT) and V27M-rover-route-endpoint-substituted-map-lines (FLIGHT), both wired 2026-11-16 (todo NEXT-TESTS-TO-BUILD-2026-11-11 item 5, audit B3, branch `item5-route-ghost-position`) after the lanes' map session, NEVER FLOWN with the step: `total=1` literal with the split regexed. One FLIGHT cell that resolves every ghost-driving route's loop unit through the route's own delivery clock, asserts the engine's render clock reads the same loop UT, re-derives the member's recorded place from its body-fixed samples and compares it with the rendered ghost root: 3 m + float grid + one frame of motion horizontally, the recorded / terrain-plus-clearance window vertically (pure core `RouteGhostPlacement`, xUnit `RouteGhostPlacementTests`). Its own category so no other pinned `BATCH_COMPLETE` tally moves. Self-skips when no route ghost sample was compared, which each driving lane reds by requiring `passed=` of at least 1. Bucket **A** on the interim standing (wired, `total=` literal, split regexed until the reading run) | A |
| `RouteLifecycle` | 8 | 8 | 8 | 8 | 0 | 8 | RVR-3 (flown once 2026-09-01, `total=6 passed=4 failed=2`; the two failures were CONTRACT DRIFT - see the triage note - and the category is now 8 cells pinning BOTH halves of the armed-pause state machine. Pins `total=8` exactly with `passed=`/`skipped=` interim, `failed=0` asserted, plus a REQUIRED PASS token per resolution cell, and declares no render-composition expectations block, which is what keeps the five crossing cells from self-skipping) | B |
| `RouteLiveAnchor` | 1 | 1 | 0 | 0 | 0 | 1 | LT-4-long-tail-route-flight (MULTI, authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2036`, PASS attempt 1, 56 s wall, every verifier PASS or REPORT, all three per-category lines matched verbatim. Predicted on the 2026-09-07 second census (scratch CEN-4, run `2026-09-07_2010`) at 1 of 1 - the whole category with zero skips - over `depot-route-recorded`, the suite's only committed Active route, after H40's StopRecording + DiscardTree kill pair, and the flight measured that line exactly. The FIRST execution of this cell anywhere; a committed supply route is what it wants and no injected corpus carries one. PROMOTED to bucket **A** (A3) by that flight, on the promotion rule below) | A |
| `RouteRewindTimeline` | 7 | 7 | 7 | 7 | 0 | 1 | H6 | B |
| `RouteStartDockedOrigin` | 3 | 0 | 0 | 0 | 3 | 3 | H57 (ISOLATED, LIVE-PROVEN 2026-09-06 `2026-09-06_1650` PASS attempt 1, `total=3 passed=3 failed=0 skipped=0` pinned WHOLE - a THIRD cell, the predecessor-window pickup (ROUTE-ORIGIN-PROOF-PICKUP-PREDATING-THE-RECORDING): the run starts docked, takes NOTHING while recording, and the PREVIOUS recording of the same launch holds the window that bracketed the load, and the bind read `pickup=GainFromPredecessorWindow pickupValidated=1 predecessorUndockUT=NaN` - the OPEN-window shape. `total=3` is attribute-exact and the split is now literal; the id has LEFT `IsolatedBatchWiringGroupTests.INTERIM_PIN_IDS`. PRIOR: LIVE-PROVEN 2026-09-02 `2026-09-02_1044` PASS attempt 1, `total=2 passed=2 failed=0 skipped=0` pinned whole, nightly - Tier B item 4, the START-DOCKED origin subject. Two cells that reuse the `RouteDockCapture` rig but dock BEFORE the recorder starts, so their product is the start-time ORIGIN PROOF rather than a route window: the subject docks a partner rig into the active vessel, starts the recording docked, undocks and delivers LiquidFuel to a SECOND partner, then reads the proof back off the captured recording; the negative control undocks BEFORE the start and must capture nothing. Its own category, not a seventh `RouteDockCapture` cell, precisely so H55's and H56's pinned `total=6` does not move. Pins `total=2` exactly with `passed=`/`skipped=` interim and `failed=0` asserted) | A |
| `SaveLoad` | 4 | 4 | 4 | 4 | 0 | 2 | H51 (flown 2026-08-28, executes 4 of 4) | A |
| `ScanSatMaps` | 1 | 1 | 1 | 1 | 0 | 1 | SCN-1-scansat-map-across-rewind (todo SCANSAT-SCANNERS-AND-MAPS; LIVE-PROVEN `2026-12-23_0138`, 1 / 0 in each of its three runs); SCN-2 and SCN-3 (todo MOD-ADDED-LATER-MISSING-AFTER-REWIND; LIVE-PROVEN `2026-12-23_0213`, `2026-12-23_0217`, 1 / 0 each) run it once each after a rewind. One cell for any scene, batch-runnable only in an automation run, run three times by the lane: it marks a patch of a map and sees the row filed, sees the patch gone after a Rewind to Launch, and sees it back once the clock passed the date. Skips without SCANsat. Any-scene, so all three scene columns | A |
| `ScanSatParts` | 3 | 3 | 0 | 0 | 0 | 3 | PP-46-part-parity-scansat-stowed (todo SCANSAT-SCANNERS-AND-MAPS; LIVE-PROVEN `2026-12-23_0134`, 3 / 0, pinned whole). Three FLIGHT cells: every SCANsat scanner's clip unfolds and folds on its ghost; a real scanner switched on is read by the recorder's table and its ghost matches; a satellite spawned out of range is registered with SCANsat. Each skips without the mod | A |
| `SceneAndPatch` | 7 | 4 | 3 | 2 | 0 | 4 | H53 (FLIGHT slice, flown 2026-08-28, executes **2 of 7** - two residual skips are DRIVER-state, see below) + LT-2-long-tail-spacecenter (MULTI, SPACECENTER slice appended 2026-09-10; reading run `2026-09-10_1734` executes **3 of 7**, all three attribute-eligible cells PASSED, including `ParsekKscRelativePlaybackUsesRecordedAnchor`'s first execution anywhere; pinned whole `total=7 passed=3 failed=0 skipped=4`). Union 4 of 7 distinct cells (`PreTransitionForVesselSwitch_LiveTreeShape_Bug266` is scene-agnostic and executes on both lanes, so the two slices make 5 cell-scene executions over 4 cells) | B |
| `SceneExitMerge` | 2 | 0 | 0 | 0 | 2 | 2 | H21 | A |
| `ScienceDataLog` | 1 | 1 | 0 | 0 | 0 | 1 | SDM-1-science-data-eva-moves (FLIGHT, operator tier, stock-minimal), authored 2026-11-29 (todo SCIENCE-DATA-MOVES), LIVE-PROVEN 2026-11-29 `_1349`: run once after the lane's commit and SaveGame, `total=1 passed=1 failed=0 skipped=0` pinned in full. One FLIGHT cell that builds the mission Log of every committed tree holding science data moves, as the Log window builds it, logs each Science row (`Science data Log row:`), asserts a `Data ...` row per such tree, and compares the tree's moves in memory with the MOVE nodes of the saved persistent.sfs (`Science data saved: ... memory=N saved=N`). Its own category so no pinned tally moves. Self-skips when no committed tree holds a move, which the lane reds by pinning `passed=1` and its counts. RAN 2026-11-29 `_1349`: 1 passed | A |
| `ScrapYard` | 3 | 0 | 3 | 0 | 0 | 3 | PP-170-scrapyard-parts-across-rewind (`modded-scrapyard`, operator; todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND), LIVE-PROVEN 2026-12-29 (run `2026-12-29_2358` PASS), tally pinned whole. Three SPACECENTER cells over the real mod, each skipped without it: a used part survives its own node as text; the build counts take a raise and never a lower number; the store and the counts are what the rows of the timeline add up to | A |
| `SeatGhostKerbal` | 1 | 1 | 0 | 0 | 0 | 1 | SEAT-4-seat-replay-kerbal-visibility (FLIGHT, operator tier, stock-minimal), authored 2026-11-23 (test-gap list batch 4, todo SEAT-REPLAY-KERBAL-VISIBILITY-2026-11-23), NEVER FLOWN: run once over UT 41-47 of the replay, across the recorded dismount at 44.90, `total=1` literal with the split regexed. One FLIGHT cell that samples for 6 s every live ghost's kerbal parts (the `kerbalEVA*` PART nodes of its snapshot, matched by crew name) and fails when one kerbal is drawn on two ghosts, or on none, for 10 consecutive frames. Its own category so no pinned tally moves. Self-skips when no live ghost carries a kerbal part. NEVER RUN | A |
| `SectionTailHole` | 7 | 7 | 0 | 0 | 0 | 7 | SGH-3-section-tail-hole (FLIGHT, operator tier, stock-minimal, host `mun-landing-recorded-v4`), live-proven 2026-12-26 with three cells, pinned 4 / 0 (todos REWATCH-ENDS-IN-SECTION-TAIL-HOLE, SHIPS-BLINK-AT-DOCK-SEAM and PROBE-FIRST-HALF-SECOND-MISSING). The real engine and flight positioner play a made-up probe through two sections that end after their last sample; its ghost stays drawn, on its path; and a made-up ship that undocks, drawn until the two ships after it are, plain and looped, and one that breaks up, drawn without its lost part until its next recording is (2026-12-31, not flown yet); and a made-up probe drawn from the moment it comes off its ship, with 0.52 s to its next sample; and (2026-12-31, not flown yet) a ship placed as a chain does, on its orbit over 0.2 s left out before it; and (flown green 2026-12-31, `2026-12-31_1547`, 6 / 0) a ship beside another one no recording holds, drawn with its map icon 4 s and 1.3 s past its last samples there, and a landed ship that stands in a scene that begins between two pieces of its flight; and (flown green 2027-01-02, `2027-01-02_0530`, 7 / 0) a made-up probe whose recording is cut as it leaves the air, 0.14 s after its last sample there, in a new and in a saved recording |
| `Serialization` | 4 | 4 | 4 | 4 | 0 | 1 | H25 | A |
| `ServoFollowers` | 1 | 1 | 0 | 0 | 0 | 1 | SRV-1-hinge-followers-ghost (FLIGHT, operator tier, stock-tree), authored 2026-11-20 (branch `test-gaps-b3-servo-lane`), NEVER FLOWN: `total=1` literal with the split regexed, run after the lane's recorded hinge swing has replayed on the ghost in the same FLIGHT scene, and the cell's own pass line required. Bucket **A** on the interim standing. Was NOT DRIVEN (GHOST-SERVO-CHILDREN-STATIC, 2026-11-20, branch `test-gaps-servoghost`). One FLIGHT cell: a three-part snapshot over a stock Breaking Ground hinge, rotation servo or piston (part on the servo's moving node, part surface-attached on its base side) is built through the real ghost pipeline, a recorded robotic event moves the servo, and the moving-side part must follow while the base-side part holds; a return to the spawn value must put the follower back at its snapshot pose. Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips without Breaking Ground. NEVER RUN | A |
| `ServoMirroredPose` | 1 | 1 | 0 | 0 | 0 | 1 | SRV-3-mirrored-hinge-pair-ghost (FLIGHT, operator tier, stock-tree), authored 2026-11-21 (branch `test-gaps-rotor`, todo GHOST-HINGE-POSE-MODEL-INITIAL-ANGLE), NEVER FLOWN: `total=1` literal with the split regexed, run after the lane's recorded mirrored hinge pair has replayed, and the cell's own pass line required. One FLIGHT cell over the COMMITTED recording whose start snapshot carries a hinge symmetry pair with one half `mirrorRotation = True`: its ghost is built through the real pipeline, the two moving transforms must be mirror images at spawn (0.05 deg) and at stock's persisted `servoTransformRotation` (1.0 deg), every other posed servo at stock's pose too, and mirror images again (1.0 deg) after the pair's recorded robotic events replay to their last settled stop. Its own category so `ServoFollowers`' pinned tally does not move. Self-skips without the subject. NEVER RUN | A |
| `Settings` | 5 | 4 | 3 | 4 | 0 | 2 | H46 (flown 2026-08-28, executes 4 of 5; the 5th is TRACKSTATION-scoped) | B |
| `ShipManifest` | 1 | 1 | 0 | 0 | 0 | 1 | CRM-2-ship-manifest-kerbal-holds (todo CREW-MODS-SKIP-THE-KERBAL-RULES; LIVE-PROVEN 2026-12-29 (run 2026-12-29_1242 PASS)). One FLIGHT cell, skipped without the mod: its Add, Fill, transfers and roster editor pass over or refuse a held kerbal, an allowed transfer arrives, and a kerbal it makes gets a free hire row | A |
| `ShipOnShip` | 2 | 2 | 0 | 0 | 0 | 2 | SOS-1-ship-stands-on-a-ship-again (AUTHORED 2026-12-29, never flown; todo SHIP-STANDING-ON-A-SHIP-MOVED-OFF). Two FLIGHT cells beside a landed active vessel: a two-part and a one-part probe that stood on another ship when their flight ended are put back on it by the end-of-recording spawn. Skip off solid ground. Their own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `ShipPlaceBase` | 1 | 1 | 0 | 0 | 0 | 1 | H85-base-modules-back-beside-the-player (LIVE-PROVEN 2026-12-29, `2026-12-29_2055` PASS, pinned whole; todo DESIGN-REVIEW-2026-12-23). One FLIGHT cell beside a landed active vessel: two base modules 6 m apart come back near the player where they stood, whole, with no jump at the load. Skips off solid ground | A |
| `ShipPlaceBaseVisit` | 1 | 1 | 0 | 0 | 0 | 1 | H86-base-modules-back-while-away (LIVE-PROVEN 2026-12-29, `2026-12-29_2057` PASS, pinned whole; todo DESIGN-REVIEW-2026-12-23). One FLIGHT cell over the `base-modules` preset after the Tracking Station put both back: they stand where they stood when the player flies there. Skips without the preset | A |
| `ShipPlaceTakenFlat` | 2 | 2 | 0 | 0 | 0 | 2 | H87-lander-beside-its-taken-place-flat (LIVE-PROVEN 2026-12-29, `2026-12-29_2059` PASS, pinned whole; todo DESIGN-REVIEW-2026-12-23). Two FLIGHT cells: a lander whose place is taken comes back upright on the nearest level spot beside it, and in its place once that is free; two ships of one track that come back in one frame stay apart. Skip off solid ground | A |
| `ShipPlaceTakenSlope` | 1 | 1 | 0 | 0 | 0 | 1 | H88-lander-beside-its-taken-place-slope (LIVE-PROVEN 2026-12-29, `2026-12-29_2207` PASS, pinned whole; todo DESIGN-REVIEW-2026-12-23). The same on ground of 5.5 to 16 degrees on the Mun. Skips without such ground near the player | A |
| `ShipyardLateLinks` | 3 | 3 | 0 | 0 | 0 | 3 | DKN-13-built-ship-late-on-record (todo USI-KONSTRUCTION-AND-MKS; authored 2026-12-30, green 2026-12-30). Three FLIGHT cells, skipped without a kerbal on EVA: a ship a base built docks with a ship of the recorded flight nobody flies, absorbed and as the one that stays, and is pocketed whole; its base joins the flight each time | A |
| `SmallReplayFaults` | 3 | 2 | 0 | 0 | 1 | 3 | H80-small-replay-faults (ISOLATED, authored 2026-12-29, LIVE-PROVEN the same day on its second flight, run `2026-12-29_1614`, 74 s wall, `total=3 passed=3 failed=0 skipped=0` pinned whole; todos CABIN-LIGHTS-OF-THE-OTHER-SHIP, GHOST-OF-A-DEPLOYED-PART-COMES-LATE, FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT). Three FLIGHT cells on the flown ship: its cabin lights switched under the background recorder's poll (batchable), a replay that starts seconds before its first orbit and is drawn on it from the start (batchable, needs an orbiting ship off rails), and the recorded ship lowered by 3 km during 10x warp (isolated only: it records, warps and moves the ship). | A |
| `SmokeScreenPlumes` | 4 | 4 | 0 | 0 | 0 | 4 | PP-86-part-parity-realplume-orbit (PASS 2026-12-29_0208; todo REALPLUME-SUPPORT). Four FLIGHT cells over every loaded engine with a SmokeScreen plume (RealPlume, B9 Aerospace): every curve of every plume reads the same as in SmokeScreen's own code; every engine lights its plumes on the ghost; the drawn particles of recoloured plumes carry the node's colours and stay within its size limit; over SmokeScreen's particle limit the plumes of all ghosts are thinned | A |
| `SnapshotBaseline` | 7 | 7 | 0 | 0 | 0 | 7 | H32 | A |
| `SnapshotSidecars` | 2 | 2 | 2 | 2 | 0 | 2 | ST-3-snapshot-sidecars-bdock (single-category, authored 2026-09-26 by coverage wave 5 on `bdock-recorded`, the one committed Storage-shaped host with a committed AliasVessel recording: every snapshot sidecar probed as DeflateV1 and decoded, a live vessel snapshot round-tripped through the product writer and reader, and an AliasVessel copy run through the product save (no `_ghost.craft`) and load (ghost restored from the vessel). LIVE-PROVEN: reading `2026-09-25_2158` and armed `2026-09-25_2203`, both PASS attempt 1, executes 2 of 2 - the whole category at FLIGHT with zero skips, `total=2 passed=2 failed=0 skipped=0` pinned whole. Its own category so `Storage`'s whole-pinned tally on ST-1 / ST-2 does not move) | A |
| `SoiCrossingPlayback` | 3 | 3 | 0 | 0 | 0 | 3 | S1.8 | A |
| `SpaceRace` | 2 | 0 | 2 | 0 | 0 | 2 | RACE-62-planet-mod-game (with the added planets; one skips there) and RACE-9-sc-batch (MULTI, LIVE-PROVEN 2026-12-23 with all twenty cells, `2026-12-23_1006`, 51 s; multiplayer T-29, branch `mp/t-29-race-9-host`; `total=2 passed=2 failed=0 skipped=0` pinned whole in the race save the lane makes). Multiplayer R4-02, 2026-12-22. Two SPACECENTER cells. `LadderMembersExistInStock`: every milestone id of the race ladder `standard-1` is in stock's live progress tree under the id the ledger records it by (`QualifyMilestoneId`), so a misspelt one cannot score nothing in silence, and (R7-04) each row's points are what the running game pays for it. Needs no race save. Self-skips without stock's progress tracking, and after its checks where a mod changed stock's payments or a planet pack leaves out a body the ladder names. `WindowDrawsAtTheSpaceCenter` (R4-13, 2026-12-23): in a race save the Space Race window opens, draws the running race and each of the five gallery boards, and closes without leaving its lock. PROMOTED to bucket **A** by that flight | A |
| `SpaceRaceFlight` | 1 | 1 | 0 | 0 | 0 | 1 | RACE-10-flight-batch (multiplayer T-35, LIVE-PROVEN 2026-12-23, `2026-12-23_1831`, 1 / 0). Multiplayer R4-13, 2026-12-23. One FLIGHT cell, `WindowDrawsInFlight`: the same as `SpaceRace.WindowDrawsAtTheSpaceCenter`, in flight. Self-skips outside a race save. Bucket **B** until its first green flight | B |
| `SpawnActiveVesselBlocker` | 1 | 1 | 0 | 0 | 0 | 1 | SB-1-spawn-active-vessel-blocker (authored 2026-10-24 with the fix for GC9-SPAWN-IGNORES-ACTIVE-VESSEL and LIVE-PROVEN the same day: first flight `2026-10-24_1043` PASS attempt 1 measured `total=1 passed=1 failed=0 skipped=0`, pinned whole, over `miner-rover-landed`'s parked rover outside the KSC zones). One FLIGHT cell: a non-EVA Landed recording whose endpoint sits under the active vessel is blocked by it and walks back instead of spawning inside it. Self-skips off solid ground, inside a KSC exclusion zone, or when the endpoint is clear. Its own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `SpawnBehindPlane` | 1 | 1 | 0 | 0 | 0 | 1 | SB-2-spawn-behind-parked-plane (todo SPAWN-BOX-IGNORES-ROTATION; flown 2026-12-22, red on the old code, the flight on the fix owed). One FLIGHT cell on a landed or splashed plane (`mallard-splashed`): a parked and a recorded copy of it, both put into the world by the production end-of-recording spawn, the parked cockpit 16 m behind the recorded one; the end-point check must see it, no part pair may overlap and no part may be destroyed. Self-skips without a plane. Its own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `SpawnCollision` | 2 | 2 | 0 | 0 | 0 | 2 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips) | A |
| `SpawnHealth` | 3 | 3 | 3 | 3 | 0 | 0 | H16 | A |
| `SpawnRotation` | 10 | 10 | 0 | 0 | 0 | 0 | H8 | A |
| `SpawnTailPlacement` | 1 | 1 | 1 | 1 | 0 | 1 | SPW-12-late-spawns-on-the-flown-orbit (FLIGHT), live-proven 2026-12-26 (run 2026-12-26_1239), pinned whole (passed=1 failed=0 skipped=0). One scene-agnostic cell that runs every Orbiting recording's live spawned vessel back along its orbit to the recording's last coast frames and fails beyond 500 m (pure core `SpawnTailPlacement`, xUnit `SpawnTailPlacementTests`); it reads the recorded frames alone, never the stored terminal orbit `LeafVesselPlacement` judges by. Self-skips when no such vessel is there | B |
| `SpawnTerminalOrbit` | 5 | 5 | 0 | 0 | 0 | 5 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 3 of 3 - the whole category at FLIGHT with zero skips; the fourth cell, the surface-relative low-orbit tail seed of 2026-10-18, and the fifth, the late spawn of 2026-12-26, first flown 2026-12-26_1504, 5 of 5) | A |
| `Spawner` | 2 | 2 | 0 | 0 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 2; the residue wants autostrut parts in range) | B |
| `SplitMoments` | 14 | 0 | 0 | 0 | 14 | 14 | DKN-15-events-of-one-frame (ISOLATED, authored 2026-12-31, green `2027-01-01_0434`; todo SHIPS-LOST-UNPROVEN-SHAPES): stock's Couple, Undock, decouple and seat exit called in one frame on spawned parts, and a dock of a ship the first-change watch follows, alone, beside an undock and back into the ship that left, kerbals who leave an unrecorded or a background ship, alone or beside another piece (five cells added 2027-01-01, green `2027-01-01_1008`; todo SEAT-LEFT-UNRECORDED-KERBAL-TWICE); every ship must get its recording. Pin `total=14 passed=14 failed=0 skipped=0` | A |
| `StageBesideProbe` | 3 | 3 | 0 | 0 | 0 | 3 | SGH-4-stage-beside-its-probe (FLIGHT, operator tier, stock-minimal, host `mun-landing-recorded-v4`), authored 2026-12-26 and LIVE-PROVEN on its first flight `2026-12-26_1742`, pinned 2 / 0 (todos PROBE-JUMPS-300M-FROM-ITS-STAGE and STAGE-COASTS-ON-ITS-ORBIT-FROM-BEFORE-THE-PROBE-LEFT). The real engine and flight positioner play two made-up stages and their probes overhead: each stays within 2 m of where it was flown when its recording ends and its orbit, stored 300 m aside, takes over; and after a pause of days round the Sun it is where its next recording begins |. A third cell (2026-12-27, todo REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT) moved the pin to 3 of 3, flown 2026-12-27_2148: a ghost does not step where points and a recorded orbit near a body meet. Since 2026-12-31 (todo HULL-ASIDE-IN-MID-COAST, flown 2026-12-31_1502, 3 / 0) it checks that the centre of mass, 11 m from the root part, stays on the path however the ghost is turned | A |
| `StandaloneLoopMap` | 1 | 1 | 1 | 1 | 0 | 1 | SLM-1-standalone-loop-map-position, SLM-2-standalone-loop-map-pause and SLM-1T-standalone-loop-ts-position (authored 2026-10-31 with the fix for RECORDINGS-TAB-LOOP-NEVER-REPLAYS-ON-MAP, all three LIVE-PROVEN 2026-11-01 after a first flight red on a fixture defect, each pinned whole `passed=1 failed=0 skipped=0`). One AnyScene cell, so every scene column counts 1: over the `standalone-loop-map` preset (a 1500 s orbital run on its own Recordings-tab loop, period 4000 s) it derives the loop clock's sample UT from the recording's own fields and reads the map ghost's position against the RECORDED orbit at that UT in FLIGHT and TRACKSTATION, or requires no map ghost in the pause between runs. Self-skips outside FLIGHT / TRACKSTATION, without the preset, and in the first run. Its own category so no pinned `BATCH_COMPLETE` tally moves | A |
| `StartupNotices` | 3 | 3 | 3 | 3 | 0 | 1 | SN-1-startup-notices-clean-install (authored 2026-10-03, LIVE-PROVEN 2026-10-04: verdict run `2026-10-04_1830` PASS attempt 1, re-flown PASS on the final head `2026-10-04_1845`, `total=3 passed=3 failed=0 skipped=0` as predicted, pinned WHOLE). The live half of the startup notices (`StartupNotices.cs`, `ParsekHarmony.cs`) on the provisioned `fresh-career` host, a correct install: the install-location check over KSP's real `AssemblyLoader` paths answers null, this session's Harmony sweep applied every patch class, and stock `ScreenMessages` accepts a post in a settled scene; the spec forbids every startup-notice warn / post line. Three AnyScene cells, so every scene column counts 3. Its OWN category for the standing reason. The self-skip column is 1: the post cell skips when `ScreenMessages` has no instance | A |
| `StationParts` | 6 | 6 | 0 | 0 | 0 | 6 | PP-63-part-parity-stations-states (green 2026-12-25, `total=6 passed=6`; todo STATION-PACKS). Six FLIGHT cells over the loaded station and surface packs: every Universal Storage bay, instrument and decoupler on its event; every field Parsek reads is on its module; every Planetside turbine unfolds, turns, faces the saved way and breaks; every Universal Storage shape; the roll-out array mounts of HabTech2's trusses with and without the array; each further panel of the trusses | A |
| `SterlingParts` | 8 | 8 | 0 | 0 | 0 | 8 | PP-79-part-parity-sterling-states (green 2026-12-28, 7 of 7; todo STERLING-AND-SMALL-PACKS) and PP-109-part-parity-jade-looks (7 of 7 on 2026-12-29; the eighth cell, 2026-12-29, not flown yet; todo JADEOFMAAR-PACKS). Eight FLIGHT cells over every loaded part that carries their modules: launch pad arms; ReStock converters unfold, run and fold; fuel cells pulse; antennas show that they are on; two-way panels tilt; every field Parsek reads is on its module; heat and stored charge are no route cargo; every engine whose B9 choice names a flame of its own burns with it | A |
| `StockUiOverlay` | 14 | 0 | 14 | 0 | 0 | 14 | H45 (2026-12-20: a fourteenth cell, `RnDTreeRedrawLeavesSingleLinks`, flown `2026-12-20_1741`, 14 of 14, pin `total=14` whole. 2026-11-23, test-gap batch 4: a thirteenth cell, `FacilityRebuildRefusedWithTheMenusReason`, never flown, pin `total=13` interim: the facility Rebuild decoration and stock's `DowngradeFacility` click through `FacilityRebuildBlock` carry the same text, on a level-0 facility where stock changes nothing. 2026-09-25, stock-UI overlays PR 7: a twelfth cell, the KSC facility menu (`FacilityMenuUpgradeDisabledWithReasonAndRestored`: a committed future upgrade greys Upgrade with the reason in a stock tooltip through a stock refresh, another facility's menu stays stock, and Upgrade comes back when the row goes; it opens the menu with a no-op dismiss callback so nothing in the career changes), pin `total=12`, still interim. PR 4: an eleventh cell, the contract-slot block on Accept (`MissionControlSlotNeededByCommittedAcceptGreysAcceptWithReason`: committed-accept fixture rows fill the free slots, Accept greys with the slot reason and the backstop decision refuses; no stock contract state is changed), pin `total=11`, still interim. PR 3: a tenth cell, the Active-row label and Cancel block (`MissionControlActiveRowLabelAndCancelBlockedWithReason`), which needs an Active contract and skips on `career-earned-ksc` (nine Offered, zero Active); pin `total=10`, still interim. PR 2a: the four R&D / Astronaut Complex badge cells were replaced by six stock-mechanism cells - tinted node icon, stock tooltip and description text, disabled Research button, row labels, locked hire / dismiss buttons, no Parsek object on the stock screen. PR 2b: the two Mission Control badge cells rewritten for the stock mechanisms and a third added. Together 9 declarations, pin `total=9` with the split regexed and the id back in `INTERIM_PIN_IDS` until the new cells fly. EARLIER: RE-HOSTED to `career-earned-ksc` 2026-09-08 and now executes 6 of 6 - the whole category at SPACECENTER with zero skips, run `2026-09-08_1039`. PRIOR: flown 2026-08-28 on `career-contract-pad` at 4 of 6, with the 2 Mission Control cells skipping `rows=0, contractRows=0`, re-measured 2026-09-07 (census CEN-2, run `2026-09-07_2017`) on `career-earned-ksc` at the same 4 of 6 with `rows=9, contractRows=0`. THE SECOND READING - "the rows populate only with the Mission Control BUILDING UI open" - WAS WRONG, and the `rows=9` half was the refutation nobody followed through: nine rows were walked, so the building UI WAS open, and what failed was the row-to-contract lookup. Stock (`MissionControl.AddItem`, KSP 1.12.5) stores a `MissionControl.MissionSelection` wrapper in `UIListItem.Data`; Parsek's overlay and the test both cast it `as Contract`, got null, and disabled themselves, so the Mission Control contract overlays had never decorated a row on any install. `StockUiOverlayController.ExtractMissionControlRowContract` now unwraps the wrapper (a bare `Contract` payload still accepted) and the cells read rows through the same helper. Census CEN-11 (scratch, run `2026-09-08_1034`) on the fixed DLL: 6 of 6, with the production overlay logging `MissionControl decorated contractCount=1`. `career-contract-pad` stays L5's host; its one contract is Active, so it puts no Offered row in front of the screen and could not have shown this either way) | A |
| `StockWarpLimits` | 1 | 1 | 0 | 0 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at FLIGHT with zero skips) | A |
| `StoppedFx` | 2 | 2 | 0 | 0 | 0 | 2 | PP-173-stopped-flame-fades (todo GHOST-FLAME-GONE-AT-ENGINE-STOP; LIVE-PROVEN 2026-12-29 `2026-12-29_1812`, total=2 passed=2). Two FLIGHT cells: stock engines and an RCS block stopped beside their ghosts, the ghost's flame dying away as the real one does, burning on when restarted in the fade, cleared by a jump of the clock | A |
| `Storage` | 4 | 4 | 4 | 4 | 0 | 4 | ST-1-storage-timeline-ingame (MULTI, authored 2026-09-25 by coverage wave 4, LIVE-PROVEN the same day: armed `2026-09-25_2049` PASS attempt 1, executes 2 of 3 on `career-earned-pad` - recording-id validation on the live ids and the readable `.prec.txt` mirrors reconciled off and on and decoded back; the RP cell skips, the host has no rewind point) + ST-2-rewind-point-quicksave (single-category, armed `2026-09-25_2053` PASS attempt 1, executes 2 of 3 on `eva2-lko-crewed` after an EVA split authors an RP in-run - the RP quicksave read back and the RP id validated; the mirror cell skips, no committed recording). Union 3 of 3, both tallies pinned whole. On 2026-12-12 todo EVE2-LAUNCH-SAVE-GZIP-FNAME added a fourth cell, `RepackedRewindFileStillReads` (the live RP quicksave packed again with standard gzip headers and loaded), which runs on ST-2 and skips on ST-1 with the RP cell (ST-1 `total=4 passed=2 skipped=2`, ST-2 `total=4 passed=3 skipped=1`, union 4 of 4); neither lane drives the whole category at its own boot, so the promotion rule does NOT fire and the bucket stays **B**. Its own category for the standing reason - a cell added to `Serialization` would move a tally other specs pin | B |
| `StrategyLifecycle` | 10 | 0 | 10 | 0 | 0 | 10 | L3, NCF-2 | A |
| `Structure` | 2 | 2 | 2 | 2 | 0 | 2 | LT-4-long-tail-route-flight (MULTI, authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2036`, PASS attempt 1, 56 s wall, every verifier PASS or REPORT, all three per-category lines matched verbatim. Predicted on the 2026-09-07 second census (scratch CEN-4, run `2026-09-07_2010`) at 2 of 2 - the whole category with zero skips - over `depot-route-recorded`, and the flight measured that line exactly. MOVED OUT OF LT-1 in the same commit: LT-1's injected corpus carries no committed route, so its route structure-list cell skipped there and the category read 1 of 2. PROMOTED to bucket **A** (A3) by that flight, on the promotion rule below) | A |
| `SunkWorksDiver` | 1 | 1 | 0 | 0 | 0 | 1 | PP-192-sunkworks-divers-gear (`modded-sunkworks` instance profile, operator; measured 1 / 0, pinned whole), GREEN 2027-01-01_2251 (todo SUNK-WORKS-MARITIME). One FLIGHT cell on a kerbal outside: every wearable part put into the inventory in turn, without and with a jetpack, each piece on the same bone at the same place on the ghost. Skips without the mod or when the active vessel is no kerbal | A |
| `SunkWorksParts` | 4 | 4 | 0 | 0 | 0 | 4 | PP-191-part-parity-sunkworks-states (`modded-sunkworks` instance profile, operator; measured 4 / 0, pinned whole), GREEN 2027-01-01_2248 (todo SUNK-WORKS-MARITIME). Four FLIGHT cells beside real spawned parts: every colour of the boat hull, the supercavitation bubble against the mod's own mesh, every engine reversed and every ballast vent, the large thruster's screw. Each skips without its module | A |
| `SwingingPartStates` | 1 | 0 | 0 | 0 | 1 | 1 | WSP-1-swinging-parts-in-warp (ISOLATED, green 2027-01-01; todo WARP-FLICKER-FLOODS-RECORDING). One isolated-only FLIGHT cell on the flown ship: it is recorded while its lamp and a stock heat glow change at each of 200 physics steps of 1000x; each writes at most 20 events, the glow stands at medium and both end in their last state at the time it began. Self-skips without a ship on the ground that has a `ModuleLight` and a `ModuleAnimateHeat` | A |
| `SwitchIntentPatch` | 3 | 1 | 1 | 1 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 3 at FLIGHT - its KSC and TS cells scene-skip) + LT-2-long-tail-spacecenter (MULTI, flown 2026-09-07, executes 1 of 3 at SPACECENTER - the KSC marker patch cell; its FLIGHT and TS cells scene-skip there). Union 2 of 3: the TS cell needs a TRACKSTATION lane | B |
| `SwitchSegment` | 6 | 6 | 0 | 0 | 0 | 0 | H12 | A |
| `SystemBodies` | 1 | 1 | 0 | 0 | 0 | 0 | PP-135-rescaled-kerbin-duna-landing and PP-136-rescaled-pad-flag-commit (`modded-rescale` instance profile, operator, LIVE-PROVEN 2026-12-28 runs `2026-12-28_1927` and `_1931`, todo RESCALED-SYSTEMS-SUPPORT; pinned whole, 1 / 0), and since 2026-12-29 PP-165-jnsq-pad-and-commit and PP-166-jnsq-kerbin-edna-landing (`modded-jnsq`, 32 bodies, `2026-12-30_0017` and `2026-12-30_1157`). One FLIGHT cell, needs no mod: prints every body of the running system, checks that each stays inside its planet's sphere of influence and off its ground, and names the split rules new recordings get there | A |
| `TargetMarker` | 1 | 1 | 0 | 0 | 0 | 1 | CN-2-ghost-commnet-live-probe (MULTI since 2026-12-31, todo TARGET-MARKER-BESIDE-THE-HULL; flown 2026-12-31_1349 and _1507, 1 / 0) | A |
| `TerminalOrbit` | 2 | 2 | 2 | 2 | 0 | 2 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips over the injected corpus) | A |
| `TerrainClearance` | 7 | 7 | 0 | 0 | 0 | 7 | H43 (flown 2026-08-28, executed 6 of 6; a seventh cell since 2026-12-28, 7 of 7 in `2026-12-28_1527`) and PP-136-rescaled-pad-flag-commit (`modded-rescale`, planets 2.5 times larger, 7 of 7 in `2026-12-28_1931`); PP-165-jnsq-pad-and-commit (`modded-jnsq`, 7 of 7 in `2026-12-30_0017`) | A |
| `TestCommands` | 4 | 3 | 1 | 1 | 0 | 3 | LT-3-long-tail-career-flight (MULTI, authored 2026-09-07 and LIVE-PROVEN the same day: first flight `2026-09-07_2035`, PASS attempt 1, 64 s wall, every verifier PASS or REPORT, both per-category lines matched verbatim. Predicted on the 2026-09-07 second census (scratch CEN-1, run `2026-09-07_2007`) at 2 of 4 over the `career-earned-pad` career. MOVED OUT OF LT-1 in the same commit, where it read 1 of 4: the fourth cell is the research one, which wants a career R&D. The two remaining skips are MEASURED AND NAMED - the MAINMENU cell scene-skips in FLIGHT, and `FlightChannelRoundTrip_PendingOperator` is the file-channel round trip only an operator drives. A SLICE at 2 of 4, so the promotion rule below does NOT fire and the bucket stays **B**) | B |
| `TestRunner` | 2 | 2 | 2 | 2 | 0 | 0 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips) | A |
| `TestRunnerIsolation` | 2 | 1 | 2 | 1 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 1 of 2 at FLIGHT - the SPACECENTER cell scene-skips) + LT-2-long-tail-spacecenter (MULTI, flown 2026-09-07, executes 1 of 2 at SPACECENTER - the in-memory-restore gate cell self-skips pending its own green run) | B |
| `TiledShields` | 5 | 4 | 1 | 0 | 0 | 5 | PP-139-tiled-heat-shields (`modded-procedural`, without Textures Unlimited) and PP-140-tiled-heat-shields-textures-unlimited (`modded-usi`, with it), operator, green 2026-12-29 (`2026-12-29_0852`, `2026-12-29_0855`; todo TILED-HEAT-SHIELDS): both batches pinned whole, 4 passed and 1 skipped in flight, 1 passed and 4 skipped at the Space Center. Batched in FLIGHT and again at SPACECENTER. Five cells, skipped without the mod: a real tiled ship against its ghost, doors, a dropped stage and a destroyed shield, reentry glow and soot, five ghosts sharing one set with the cost measured, and a ghost at the Space Center | A |
| `Timeline` | 1 | 1 | 1 | 1 | 0 | 1 | ST-1-storage-timeline-ingame (MULTI, authored 2026-09-25 by coverage wave 4, LIVE-PROVEN the same day: reading `2026-09-25_2043`, armed `2026-09-25_2049` PASS attempt 1, executes 1 of 1 - the whole category at FLIGHT with zero skips, pinned whole. `TimelineProjectsEffectiveLedger` is the D15 `timeline-projection` cell. Its first flight, on the pre-fix DLL (`2026-09-25_2039`), FAILED on a real defect - KerbalExperience rows rendered as raw `KerbalExperience` LegacyEvent rows (todo TIMELINE-KERBAL-EXPERIENCE-RAW-ROW, fixed in the same PR). PROMOTED to bucket **A** (A3) by the armed flight, on the promotion rule below) | A |
| `TrackingStation` | 14 | 0 | 0 | 13 | 1 | 5 | H23 (2026-12-30, owner ruling: a list row click opens no popup, so two cells changed and are renamed: `TrackingStationGhostRowClick_NoPopup_IconClickOpensIt`, before `TrackingStationGhostRowAndIconClick_OpenPopup`, and `TrackingStationLandedGhostRowClick_FocusesIt`, before `TrackingStationLandedGhostRowClick_OpensPopup`; same total. Before it, 2026-12-23, todo LOOP-REPLAY-OFFERS-WARP-TO-SPAWN: a fourteenth cell, `TrackingStationLoopReplayPopup_WarpToSpawnIsGreyed`, flown green `2026-12-23_1431`, pinned whole `total=14 passed=13 failed=0 skipped=1`: the popup of a loop in its second run has Warp to Spawn greyed and a late press makes no vessel. Before it, 2026-12-08, map icons step 10: a thirteenth cell, `TrackingStationLoopGhostRow_LeavesTheListOutsideItsWindow`, never flown, pin `total=13` interim: a Recordings-tab loop of an 8 s orbit run has its row while it replays and, on the Tracking Station's own clock, keeps its map vessel but has no row in the pause between runs; it self-skips when the filter hides the ghost or the clock does not reach the pause; 2026-12-08, map icons step 9: a twelfth cell, `TrackingStationLandedGhostRowClick_OpensPopup`, never flown, pin `total=12` interim: a landed synthetic ghost has a Placed "Ghost: <name>" row whose click opens the ghost popup; 2026-12-05, map icons step 4: an eleventh cell, `TrackingStationGhostRowAndIconClick_OpenPopup`, flown 2026-12-07: an orbiting synthetic ghost's "Ghost: <name>" list row click, a second click on the same row, and its icon click each open the ghost popup; it self-skips when the Tracking Station filter hides the ghost's vessel type) | A |
| `TrackingStationEvolved` | 1 | 0 | 0 | 1 | 0 | 1 | PP-133-tracking-station-evolved-list (PASS 2026-12-28_2318). One TRACKSTATION cell, skipped without the mod: a looped replay is in the mod's own list only while it replays, a click on its row focuses it with no popup, and a real ship is selected with Fly live | A |
| `TrajectoriesTurnOn` | 1 | 1 | 0 | 0 | 0 | 1 | TRJ-1-trajectories-off-in-watch (todo TRAJECTORIES-OFF-IN-WATCH; LIVE-PROVEN `2026-12-25_0137`). One FLIGHT cell: with no watch the Trajectories mod, switched on, shows its line, window and live button; it stays on for `TrajectoriesWatch`. Skips without the mod | A |
| `TrajectoriesWatch` | 1 | 1 | 0 | 0 | 0 | 1 | TRJ-1-trajectories-off-in-watch (same todo and flight). One FLIGHT cell: the mod on, a watch of a ghost beside the ship, everything of it off in flight and on the map with the player's choices unwritten, on again after; it then gives back the choices from before `TrajectoriesTurnOn`. Skips without the mod | A |
| `TrajectoryMath` | 8 | 8 | 8 | 8 | 0 | 0 | H7 | A |
| `TreeIntegrity` | 4 | 4 | 4 | 4 | 0 | 3 | H49 (flown 2026-08-28, executes 4 of 4) | A |
| `TreeRestoreCoroutine` | 3 | 3 | 0 | 0 | 0 | 3 | LT-5-long-tail-playback-flight (MULTI, appended 2026-11-16 by test gap audit B11 and MEASURED the same day: reading run `2026-11-16_2036`, PASS attempt 1, 122 s, `total=3 passed=3 failed=0 skipped=0` - every cell ran and passed - pinned whole. PROMOTED to bucket **A** (A3) by that run, on the promotion rule below). Was NOT DRIVEN (wave-2 refactor W8b-2, 2026-11-10, branch `refactor-w8b2-restore-pending`). Three FLIGHT cells that drive the REAL `ParsekFlight.RestoreActiveTreeFromPending` coroutine over a synthetic pending tree and put the pending slot back afterwards: the no-pending-tree skip, the unresolvable active recording (tree left in Limbo) and the 3 s give-up over a recording that shares the active vessel's pid but carries another launch guid (each guid reject logged once across the polled frames). The characterization for the coroutine's extraction into decision units; the success and fresh-rollout paths change the live session and are left to the quickload lanes. Its own category so no pinned `BATCH_COMPLETE` tally moves. Self-skips with a real pending tree, a running restore, a pending rewind invocation or a live Re-Fly session. | A |
| `UiComplexityMode` | 4 | 4 | 0 | 0 | 0 | 4 | H22 | A |
| `UiScale` | 3 | 3 | 3 | 3 | 0 | 2 | UIS-1-ui-scale (LIVE-PROVEN 2026-11-04, `2026-11-04_1925`, whole pin `passed=3 skipped=0`). The live check for todo S10, Parsek windows following KSP's UI Scale: a probe window drawn in a 1.5x scope draws under the 1.5x matrix and GUIToScreenPoint / the popup-anchor conversion report its origin in the rect's own units; the scaled path's own input lock follows the window as drawn (OS pointer parked where only the scaled window is, then off it, then the sweep); the applied scale is the live stock setting. Two cells self-skip when no IMGUI repaint is seen or the OS pointer cannot be parked | A |
| `Unity` | 4 | 4 | 4 | 4 | 0 | 1 | LT-1-long-tail-flight (MULTI, flown 2026-09-07, executes 4 of 4 - the whole category at FLIGHT with zero skips) | A |
| `UsiMotion` | 4 | 4 | 0 | 0 | 0 | 4 | PP-148-usi-motion (todo USI-KONSTRUCTION-AND-MKS; authored 2026-12-28, first flight red, green 2026-12-29). Four FLIGHT cells, skipped without the mods: every Konstruction arm against the mod's own turns and slides, every orbital shipyard's frames, the MKS habitat ring, and a real ship with a crane, a shipyard being paid for and an inflating tank beside its recorded ghost | A |
| `UsiParts` | 5 | 5 | 0 | 0 | 0 | 5 | PP-67-part-parity-usi-states (todo USI-FOUNDRIES-PARTS; five of five green 2026-12-31) and PP-182-part-parity-wheel-packs-states (`modded-wheels`, todo KSPWHEEL-PACKS, green 2026-12-31; three cells run there, the USI clips and pulse engines skip). Five FLIGHT cells over EVERY loaded part that carries their modules: USITools' airbags, floats, life boat and landing frame on their events; KSPWheel's folding legs and landing gear on theirs; every KSPWheel wheel, belt and walking leg on the ground and off it; the frame time of a dozen of each KSPWheel part beside a dozen of each stock wheel, logged; and the blasts and the shock of the Orion and Medusa engines, dark with the sail in and after the shutdown (todo USI-PULSE-ENGINES-NO-BLASTS) | A |
| `VesselBudget` | 1 | 0 | 0 | 1 | 0 | 1 | NOT DRIVEN (KSP-SETTINGS-AUDIT S5, 2026-09-26, branch `kss-debris`). One TRACKSTATION cell that builds a REAL stock `new FlightState()` with `MAX_VESSELS_BUDGET` set to the scene's real-vessel count and asserts the ghost-exclusion patch (`Patches/FlightStateGhostBudgetPatch.cs`) reached the constructor (its exact `MAX_VESSELS_BUDGET <real> -> <real+ghosts>` line), that no real vessel was dropped, and that the budget is restored. Self-skips with no ghost map vessel in the scene. Its OWN category for the standing reason - a TRACKSTATION cell in `GhostMap` would move H44's derivable split and S1.6's flown `total=25` pin. The owner ruling (S6 / Q4) gave S5 unit and in-game cells and NO dedicated lane, so the row stays unclaimed; the natural host is H44's 274-recording corpus at TRACKSTATION. NEVER FLOWN | B |
| `VesselNames` | 4 | 4 | 0 | 0 | 0 | 4 | VN-1-stock-rename-staging-f9 (authored 2026-10-11, branch `vessel-names-links`; LIVE-PROVEN 2026-10-12, result `2026-10-12_0458` PASS attempt 1, `total=3 passed=3 failed=0 skipped=0`; INTERIM again since 2026-12-07 at `total=4` with the split regexed, predicted passed=3 skipped=1). On 2026-12-07 (ship type, ruling 11, branch `ship-type`) a fourth cell: a stock rename dialog accept on a ghost map ProtoVessel renames and retypes the ship the ghost replays, skips stock's body on the ghost, refreshes the ghost proto in place before it releases the `vesselRenameDialog` control lock; it self-skips without a ghost map ProtoVessel of a ship with a launch guid and no real vessel in the scene, which the pad host does not have. The first three cells run on GS-1's pad vessel right after StartRecording, before the flight. Vessel names Phase 2a, 2026-10-11, branch `vessel-names-stock`. Three FLIGHT cells against the active vessel the live tree records: a stock rename dialog accept (`Vessel.onVesselRenameAccept`, so the Harmony capture pair runs) renames every covered leg, its ghost protos and ghost CommNet nodes; a Parsek rename writes through to the live vessel, fires `onVesselRename` once and is not re-captured; the priority naming part keeps the name when stock re-derives it. Each restores the names and the decision store. Self-skips without a recorded active vessel. Its OWN category for the standing reason (a cell in an existing category moves a pinned tally). Its pad host has no ghost of the active vessel's earlier legs, so the ghost-proto and CommNet halves of the first cell assert over zero entries there | B |
| `WarpKeys` | 1 | 1 | 1 | 1 | 0 | 1 | KEY-4-warp-keys-window-block-ksc (SPACECENTER) and KEY-5-warp-keys-window-block-flight (FLIGHT), todo WARP-KEYS-OVER-PARSEK-WINDOWS; both LIVE-PROVEN 2026-12-30 (`2026-12-30_1827`, `2026-12-30_1829`). One cell that posts real keys to KSP's window: under a Parsek window's click block the stock warp keys work and the warp gauge stays blocked | A |
| `WarpToRealGround` | 1 | 1 | 0 | 0 | 0 | 1 | RSC-18-base-on-the-mun (authored 2026-12-31, NOT FLOWN YET; todo WARP-TO-REAL-LEFTOVERS; `total=1 passed=1` pinned whole). One FLIGHT cell on the ground of the Mun: a base of four parts and a rover are stood beside the lander, recorded and removed; the rover's Warp ends 15 s before it drives off, the base's Warp a day later makes it real where its replay stood. Skips without a landed active vessel on a body without an ocean | A |
| `WarpToRealLimits` | 1 | 1 | 0 | 0 | 0 | 1 | RSC-14-limits-of-warp-to-real (authored 2026-12-31, NOT FLOWN YET; todo WARP-TO-REAL-LEFTOVERS; `total=1 passed=1` pinned whole). One FLIGHT cell in orbit: the flown ship is put just inside and just outside each limit of Real Spawn Control (200 m and 20 m/s for the row, 100 m and 1 m/s for the Warp, 5 m/s of pushes for Ready), then the Warp at 99 m makes the ship real. Skips without the preset `stations-at-the-limits` | A |
| `WarpToTime` | 1 | 0 | 1 | 0 | 0 | 1 | LT-2-long-tail-spacecenter (MULTI, flown 2026-09-07, executes 1 of 1 - the whole category at SPACECENTER with zero skips; the census found its cell skipping AFTER taking its measurement, so the result was order-dependent, and it is now order-independent. HONEST LIMIT: on this empty-store host the cell's rewind-reachability half is inapplicable and is exercised by no committed lane; what LT-2 pins is the far-future ForwardOnly resolution and the defined UT-0 plan kind) | A |
| `Watch` | 3 | 3 | 0 | 0 | 0 | 1 | CN-2-ghost-commnet-live-probe (MULTI, its second constituent since 2026-11-29, first flown there `2026-11-29_1344` PASS attempt 1: executes 3 of 3, pinned whole). Was LT-1-long-tail-flight's (flown 2026-09-07, executes 2 of 2 - the whole category at FLIGHT with zero skips over the injected corpus). It moved when the third cell, `MapViewWhileWatching_FocusesWatchedGhostMapVessel` (todo WATCH-MAP-FOCUS-GHOST-LOOKUP), landed: it watches a live orbiting ghost near the active vessel that holds a ghost map vessel, opens the map and requires the planetarium camera to centre on that ghost's map object; LT-1's host has no such ghost, CN-2's preset puts two on DD1's own orbit, the nearer at 36 km since 2027-01-01 (54 km before). The other two cells build their own synthetic state and run on any FLIGHT host. The new cell self-skips without such a ghost, which CN-2 reds by requiring its post-assertion line. Bucket **A** on the interim standing | A |
| `WaterfallCompat` | 10 | 10 | 0 | 0 | 0 | 9 | MC-1-waterfall-compat (`modded-compat` instance profile; on 2026-12-23 todo GHOST-WATERFALL-PLUMES added two FLIGHT cells, every patched part's ghost plume lights and goes out and the frame cost of 100 lit engines, pin `total=10 passed=9 failed=0 skipped=1`. Before them LIVE-PROVEN 2026-08-04 run `2026-08-04_2008`, PASS attempt 1, tally pinned WHOLE at `total=8 passed=7 failed=0 skipped=1`; the one skip is `WaterfallGateClosedOnStockInstall`'s inverse gate, which the profile's real Waterfall install closes by design. This row read `-` until 2026-09-06 and was simply stale - the spec has driven the category since 2026-08-04) | B |
| `WildBlueChoices` | 2 | 2 | 0 | 0 | 0 | 2 | PP-160-part-parity-buffalo-states (`modded-buffalo` instance profile, operator; predicted 2 / 0, pinned whole), flown green 2026-12-29 (todo WILD-BLUE-MOTIONS). Two FLIGHT cells beside a real spawned part: every choice of doors, flags and truss filling, and the blades of a mirrored propeller. Each skips without its module | A |
| `WildBlueDecals` | 2 | 2 | 0 | 0 | 0 | 2 | PP-185-mk33-with-decals (`modded-wildblue` instance profile, operator; predicted 2 / 0, pinned whole), flown green 2026-12-31 (todo WILD-BLUE-LOOKS-ON-REPLAYS). Two FLIGHT cells: the members Parsek reads, and every tile set and decal of Mk-33 with the mod Decals beside a real spawned part. Each skips without its module | A |
| `WildBlueDishes` | 2 | 2 | 0 | 0 | 0 | 2 | PP-186-pathfinder-dishes-turn (`modded-wildblue` instance profile, operator; predicted 2 / 0, pinned whole), flown green 2026-12-31 (todo WILD-BLUE-LOOKS-ON-REPLAYS). Two FLIGHT cells: the members Parsek reads, and Pathfinder's ground station and observatory sent after a target in the sky, beside their ghosts. Each skips without its module | A |
| `WildBlueMotions` | 3 | 3 | 0 | 0 | 0 | 3 | PP-161-buffalo-parts-move (`modded-buffalo` instance profile, operator; predicted 3 / 0, pinned whole), flown green 2026-12-29 (todo WILD-BLUE-MOTIONS). Three FLIGHT cells over the loaded Buffalo 2, DSEV and Airships parts, beside a real spawned one: the members Parsek reads; every tilting engine, crane joint, boom and cargo lift driven out and back; every turning ring and the gas turbine. Each skips without its module | A |
| `WildBlueParts` | 4 | 4 | 0 | 0 | 0 | 4 | PP-153-part-parity-wild-blue-states (predicted 4 / 0) and PP-154-part-parity-mk33-alone (predicted 2 / 2, its two skips are the plugins that install lacks), authored 2026-12-28, not flown yet (todo WILD-BLUE-LOOKS-ON-REPLAYS). Four FLIGHT cells over the loaded MOLE, Pathfinder and Mk-33 parts, each beside a real spawned one: variants, logo panels, workshops and the mirrored solar panel before and after their button; every lamp with the light it casts, Mk-33's stock landing light included; the gear's brake light; the smoke pipe. Each skips without its module | A |

## Triage

The last column of a row is its bucket. The paragraph below is the history of the totals up to 2026-12-24 (then 189 categories, 882 declarations); nothing is
added to it, a new category is its table row and the entry in the branch's own file under
`docs/dev/autotest-status/`.

Buckets at that point: **A 151 categories (552 declarations)**, **B 32 categories (317 declarations)**,
**C 6 categories (13 declarations)**: on 2026-12-24 todo TRAJECTORIES-OFF-IN-WATCH
added the FLIGHT categories `TrajectoriesTurnOn` 1 and `TrajectoriesWatch` 1 (lane TRJ-1) in **A**.
Before it, the same day, todo HULLCAM-CAMERAS-IN-WATCH added the FLIGHT
category `HullcamCameras` 2 (lane HUL-1) in **A**, and `LiveGhostReentryFx` 1 (lane RFX-1) moved from **C** to **A**. Before it, on 2026-12-23 todo LOOP-REPLAY-OFFERS-WARP-TO-SPAWN added
`TrackingStation`'s fourteenth cell (lane H23), 877 -> 878 declarations. Before it, the same day,
todo SUN-ESCAPE-RUNS-TO-THE-HORIZON added
`IncompleteBallistic`'s twelfth cell, FLIGHT (lane H9), and todo REAIM-PARKING-APPROACH-GAPS a
SPACECENTER cell to `Periodicity` (lane M2), 875 -> 877 declarations. Before them, the same day,
todo NEXT-TESTS-TO-BUILD-2026-11-11 added the
SPACECENTER category `KscGhostPosition` 1 (lane AIR-2) in **A** (185 -> 186 categories, 874 -> 875
declarations). Before it, the same day, `RealChuteGhostVisual` 7 (lane PP-16, green since
2026-12-21) moved from **C** to **A**. Before it, the same day, todo PART-PACK-SUPPORT added the FLIGHT
category `PartPacks` 8 (lanes PP-31, PP-33 and PP-35) in **A** (A 145 -> 146 categories,
530 -> 538 declarations), 184 -> 185 categories, 866 -> 874 declarations. Before it, the same day, todos INFERNAL-ROBOTICS-REPLAY and
KAS-LINK-READS-AS-DOCK added the FLIGHT categories `InfernalRobotics` 1 and `KasLinks` 4 (lane
PP-47) in **A** (A 143 -> 145 categories, 525 -> 530 declarations), 182 -> 184 categories, 861 -> 866
declarations. Before it, the same day, todo ABANDONED-STAGE-ASTEROID-AND-MULTI-SOI-LOOP
added the FLIGHT category `LoopTailTurn` 2 (lane LT-4) in **A**, one cell new and one moved from
`Periodicity` (A 142 -> 143 categories, 523 -> 525 declarations; B 317 -> 316), 181 -> 182
categories, 860 -> 861 declarations. Before it, on 2026-12-22 todo REAIM-SOI-EDGE-DEPARTURE-JUMP added
`Periodicity`'s eighteenth cell, SPACECENTER (lane M2; B 316 -> 317 declarations), 859 -> 860
declarations. Before it, on 2026-12-23 todo RESEARCHBODIES-SUPPORT added the
SPACECENTER category `ResearchBodies` 5 (lane RBD-1) in **A** (A 141 -> 142 categories, 518 -> 523
declarations), 180 -> 181 categories, 854 -> 859 declarations. Before it, the same day,
todo GHOST-WATERFALL-PLUMES added two FLIGHT
cells to `WaterfallCompat` (lane MC-1; B 314 -> 316 declarations), 852 -> 854 declarations. Before it,
the same day, todo SCANSAT-SCANNERS-AND-MAPS added the
any-scene category `ScanSatMaps` 1 (lanes SCN-1 to SCN-3) and the FLIGHT category `ScanSatParts` 3 (lane
PP-46) in **A** (A 139 -> 141 categories, 514 -> 518 declarations), 178 -> 180 categories, 848 -> 852
declarations. Before it, on 2026-12-22 todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY added the
SPACECENTER category `ModdedLaunchSites` 3 (lanes KKS-1 and KSW-1) in **A** (A 138 -> 139
categories, 511 -> 514 declarations), 177 -> 178 categories, 845 -> 848 declarations. Before it, the
same day, todo KPBS-BASE-MODULES added the FLIGHT
category `PlanetaryBaseParts` 6 (lane PP-29) in **A** (A 137 -> 138 categories, 505 -> 511
declarations), 176 -> 177 categories, 839 -> 845 declarations. Before it, the same day, todo LOOP-RESET-KEEPS-OLD-COLOURS added
`PlaybackFidelity`'s twelfth cell, FLIGHT (lane H36; A 504 -> 505 declarations), 838 -> 839 declarations.
Before it, the same day, todo SPAWN-BOX-IGNORES-ROTATION added the FLIGHT
category `SpawnBehindPlane` 1 (lane SB-2) in **A** (A 136 -> 137 categories, 503 -> 504 declarations),
175 -> 176 categories, 837 -> 838 declarations. Before it, the same day, todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI added
the SPACECENTER categories `ClockJumpOtherShips` 6 (lane SOI-4) and `ClockJumpCrewLoss` 1 (lanes
SOI-4 and SOI-5) in **A** (A 134 -> 136 categories, 496 -> 503 declarations), 173 -> 175
categories, 830 -> 837 declarations. Before it, the same day, todos REFLY-DIALOG-ESC-LOCKS-CONTROLS and
MERGE-DIALOG-ESC-EMPTIES-VESSEL-IDS made `EscClose` 7, FLIGHT (lane ESC-1; A 492 -> 496
declarations, 826 -> 830). Before it, the same day, `ModPartModules` 8 (lane PP-23) and
`DMagicPartModules` 5 (lane PP-27) flew whole and moved from **C** to **A**. Before it, the same day, todo DMAGIC-SCIENCE-REPLAY added the FLIGHT
category `DMagicPartModules` 5 in **C** (C 8 -> 9 categories, 28 -> 33 declarations), 172 -> 173
categories, 821 -> 826 declarations. Before it, the same day, `ModPartModules` gained its eighth cell, two
clips on one part (C 27 -> 28, 820 -> 821 declarations). Before it, the same day, the category
`ModdedCalendar` 2 landed in **A** (lane OPM-1; A 131 -> 132 categories, 477 -> 479 declarations;
171 -> 172 categories, 818 -> 820 declarations), and `ModPartModules` gained its seventh cell, the
adjustable legs (C 26 -> 27, 817 -> 818 declarations). Before it, the same day, todo MOD-PART-MODULE-REPLAY added the FLIGHT
category `ModPartModules` 6 in **C** (C 7 -> 8 categories, 20 -> 26 declarations), 170 -> 171
categories, 811 -> 817 declarations. Before it, on 2026-12-21 todo PLANET-MOD-SUPPORT-PRIORITY added
the category `OuterPlanetsReplay` 2 in **A** (lane OPM-1; A 130 -> 131 categories,
475 -> 477 declarations), 169 -> 170 categories, 809 -> 811 declarations. Before it, on 2026-12-20 todo REALCHUTE-VAB-LOOKS added two cells
to `RealChuteGhostVisual` (5 -> 7, C 18 -> 20 declarations, 807 -> 809). Before it, todo REALCHUTE-SUPPORT added the FLIGHT
category `RealChuteGhostVisual` 5 in **C** (no lane yet; C 6 -> 7 categories, 13 -> 18
declarations), 168 -> 169 categories, 802 -> 807 declarations. Before it, on 2026-12-20 todo TECH-TREE-REFRESH-CONTRACT-FREEZE
added `StockUiOverlay`'s fourteenth cell, SPACECENTER (lane H45; A 474 -> 475 declarations),
801 -> 802 declarations. Before it, on 2026-12-20 todo REAIM-LANDING-DROPPED-STAGE-TURN added
`Periodicity`'s seventeenth cell, FLIGHT (lane M2 scene-skips it; B 313 -> 314 declarations),
800 -> 801 declarations. Before it, on 2026-12-20 todo GHOST-EVA-JETPACK-PUFFS-INVISIBLE
added `PartEventFidelity`'s seventh cell, FLIGHT (lane H37; A 473 -> 474 declarations), 799 ->
800 declarations. Before it, on 2026-12-19 todo COAST-CHECKPOINT-SINGLE-FRAME-HOLD added
the FLIGHT category `CheckpointPlacement` 6 in **A** (lane CKP-1; A 129 -> 130 categories, 467 -> 473
declarations), 167 -> 168 categories, 793 -> 799 declarations, landed after the next two. Before it, on 2026-12-20 the rewatch targeting and hover lock added
`MissionRewatch`'s third and fourth cells, FLIGHT (no lane yet; C 11 -> 13 declarations), 791 -> 793
declarations. Before it, the same day todo REAIM-LANDING-ARRIVAL-TURN added
`Periodicity`'s sixteenth cell, SPACECENTER (lane M2; B 312 -> 313 declarations), 790 -> 791
declarations. Before it, on 2026-12-19 todo REAIM-SOI-EDGE-ARRIVAL-JUMP added
`Periodicity`'s fifteenth cell, SPACECENTER (lane M2; B 311 -> 312 declarations), 789 -> 790
declarations. Before it, on 2026-12-18 todo REAIM-ECCENTRIC-FIXED-VINF-SEARCH added
`Periodicity`'s fourteenth cell, SPACECENTER (lane M2; B 310 -> 311 declarations), 788 -> 789
declarations. Before it, on 2026-12-16 todo REENTRY-FIRE-300M-REACH added the FLIGHT
category `GhostFireReach` 1 in **A** (lane GFR-1; A 128 -> 129 categories, 466 -> 467
declarations), 166 -> 167 categories, 787 -> 788 declarations. Before it, the same day todo SEAM-GHOST-HANDOVER added
`GhostSeamHandover` 4 in **A** (lanes SGH-1 / SGH-2; A 127 -> 128 categories, 462 -> 466
declarations), 165 -> 166 categories, 783 -> 787 declarations. Before it, the same day todo
GHOST-REMOVAL-LEAKS added `PlaybackFidelity`'s ninth to eleventh cells, FLIGHT only (lane H36; A 459 -> 462
declarations), 780 -> 783 declarations. Before it, later on 2026-12-13 todo GHOST-FLAG-DECAL-BLACK added
`GhostVisuals`' fifth cell, FLIGHT only (lane H15; A 458 -> 459 declarations), 779 -> 780
declarations. Before it, on 2026-12-13 todo GHOST-GROUNDED-LIFTED-BY-TERRAIN-FLOOR
added `GroundedGhostHeight` 1 in **A** (lanes GGH-1 / GGH-2; A 126 -> 127 categories, 457 -> 458
declarations), 164 -> 165 categories, 778 -> 779 declarations. Before it, on 2026-12-12 todo EVE2-LAUNCH-SAVE-GZIP-FNAME added
`Storage`'s fourth cell (B 309 -> 310 declarations), 777 -> 778 declarations. Before it, later on 2026-12-11 lane RLH-3 made `GroundScienceRestore`
batch-runnable and drives it (C 7 -> 6 categories, 12 -> 11 declarations; A 125 -> 126
categories, 456 -> 457 declarations; totals unchanged). Before it, on 2026-12-11 todo REWIND-RESTORED-WORLD-PHASE-3 opened
`GroundScienceRestore` 1 in **C** (single-run, no lane yet; C 6 -> 7 categories, 11 -> 12
declarations), 776 -> 777 declarations. Before it, on 2026-12-11 todo LOOPED-DOCK-LIVE-STATION (step 4) opened
`ForeignAnchor` 1 in **C** (no lane yet; C 5 -> 6 categories, 10 -> 11 declarations), 775 -> 776
declarations. Before it, on 2026-12-10 todo REWATCH-REAL-SHIPS-UNTOUCHABLE opened
`MissionRewatch` 2 in **C** (no lane yet; C 4 -> 5 categories, 8 -> 10 declarations), 773 -> 775
declarations. Before it, on 2026-12-09 todo TIMELINE-CHEAT-AND-EVA-ROWS made
`CheatMenuBlocks` 10 (the Timeline cheat row cell, lane CHEAT-1; B 308 -> 309), 772 -> 773
declarations. Before it, later on 2026-12-08 todo
TERMINAL-ORBIT-OLDER-THAN-LAST-BURN made `FinalizeBackfill` 8 (the burn-after-last-segment
cell, lane H10 flown and pinned; A 455 -> 456), 771 -> 772 declarations. Before it, the category
`CheatMenuFollowUps` 2 (wired
into `CHEATDB-1-database-reload-ksc-ghosts`, live-proven `2026-12-08_2155`, two SPACECENTER cells,
todos CHEAT-DATABASE-RELOAD-KSC-GHOSTS and CHEAT-PHYSICS-GRAVITY-UNDETECTED; A 124 -> 125,
453 -> 455; 160 -> 161 categories, 769 -> 771 declarations). Before it, the teleport test mode made
`CheatMenuBlocks` 9 (the hook binding and player scope cells, lane CHEAT-1; B 306 -> 308),
767 -> 769 declarations. Before it, the EVA construction pick-up scope cell
(todo SEALED-FATE-RULINGS-2026-11-30) made `FlightIntegration` 5 (lane H17, flown and pinned whole;
A 452 -> 453), 766 -> 767 declarations. Before that, the far watch's completion belt (todo
FAR-WATCH-MOD-CONTRACT-GOALS-ON-THE-DRONE) made `FarWatch` 11 (the mod-like parameter cell, lane
FW-20 on a predicted pin; A 451 -> 452), 765 -> 766 declarations. Before that, map icons step 10 (todo
MAP-ICON-LOOP-GROUPS) made `TrackingStation` 13 (the loop ghost row cell, lane H23 on an interim
split; A 450 -> 451), 764 -> 765 declarations. Before it, map icons step 9 (todo
MAP-ICON-GROUND-ENDINGS) made `MapRender` 27 (the FLIGHT end-spawn target cell, lane S1.7 on an
interim split; B 305 -> 306) and `TrackingStation` 12 (the landed ghost row cell, lane H23 on an
interim split; A 449 -> 450), 762 -> 764 declarations. Before it, the FLIGHT whole-life ghost vessel cell
made `MapRender` 26 (lane S1.7, still on its interim split, todo MAP-ICON-WHOLE-LIFE-GHOST-VESSELS;
B 304 -> 305, 761 -> 762 declarations). Before it, on 2026-12-08 the FLIGHT underground stock line cell made
`MapRender` 25 (lane S1.7, flown and pinned whole, todo MAP-ICON-STOCK-LINE-UNDERGROUND;
B 303 -> 304, 760 -> 761 declarations). Before it, on 2026-12-07 the FLIGHT ghost rename accept cell made
`VesselNames` 4 (lane VN-1, ship type ruling 11; B 302 -> 303, 759 -> 760 declarations).
Before it, later on 2026-12-07 the FLIGHT icon placement handoff cell
made `MapRender` 24 (lane S1.7, on an interim split, todo MAP-ICON-ONE-PLACEMENT-RECORD;
B 301 -> 302, 758 -> 759 declarations). Before it, on 2026-12-07 the category `CheatMenuBlocks` 7 (wired into the
never-flown `CHEAT-1-cheat-menu-blocks`, a SPACECENTER slice of 6 with one FLIGHT cell; B 31 -> 32, 294 -> 301;
159 -> 160 categories, 751 -> 758 declarations). Before it, on 2026-12-07 the FLIGHT polyline head publish cell made
`MapRender` 23 (lane S1.7, todo MAP-ICON-POLYLINE-HEAD-PUBLISH; B 293 -> 294, 750 -> 751
declarations). Before it, on 2026-12-05 the TRACKSTATION ghost row and icon popup cell made
`TrackingStation` 11 (lane H23; A 448 -> 449, 749 -> 750 declarations), and before that, on
2026-12-05 the FLIGHT category `GhostMapLoad` 2 (wired
into `GC-4-vessel-cycle-skips-ghost-marker`, todo GHOST-MAP-VESSEL-NEVER-LOADED; A 123 -> 124,
446 -> 448; 158 -> 159 categories, 747 -> 749 declarations). Before it, on 2026-12-04 the FLIGHT probe-lens cell made `GhostMap` 26
(lanes S1.6 and H44; B 292 -> 293, 746 -> 747 declarations). Before it, on 2026-12-02 the FLIGHT category `GhostWarpFx` 1 (wired into
`GWF-1-ghost-plume-under-warp`; A 122 -> 123, 445 -> 446; 157 -> 158 categories, 745 -> 746 declarations).
Before it, the same day, the FLIGHT Firefly sheath cell made `ReentryFx` 4
(lane H52; A 444 -> 445, 744 -> 745 declarations). On 2026-12-01 the FLIGHT dialog-order cell made `EscClose` 3
(lane ESC-1; A 443 -> 444, 743 -> 744 declarations). On 2026-11-30 the FLIGHT category `GhostLighting` 1 (wired
into `LGT-1-ghost-lighting-night` and `LGT-2-ghost-lighting-orbit-shadow`, A 121 -> 122, 442 -> 443; 156 -> 157
categories, 742 -> 743 declarations). Before it, the same day, the Esc-close category `EscClose` (2 cells,
lane ESC-1) landed (A 120 -> 121 categories, 440 -> 442; 155 -> 156 categories, 740 -> 742
declarations). On 2026-11-29 the ghost situation cell made `MapPresence` 5
and the watch map-focus cell made `Watch` 3 (A 438 -> 440, 738 -> 740; Watch's driver moved from
LT-1 to CN-2), and the FLIGHT category `ScienceDataLog` 1 (wired into
the operator lane `SDM-1-science-data-eva-moves`, live-proven 2026-11-29, A 119 -> 120,
437 -> 438; 154 -> 155 categories, 737 -> 738 declarations). On 2026-11-28 the far watch's `FarWatch` (10 FLIGHT cells) landed WITH its
never-flown operator lane `FW-20-far-watch-ingame-category` into **A** on the interim standing (A 118 -> 119,
427 -> 437; 153 -> 154 categories, 727 -> 737 declarations). Before that, on 2026-11-24 the reveal cell made `MapRender` 22 (B
291 -> 292). Before that, test-gap batch 4 (2026-11-23) added one never-flown cell each
to the A categories `Ledger` (4 -> 5) and `StockUiOverlay` (12 -> 13), interim pins on H48 and H45,
and two FLIGHT categories of one cell each, `SeatGhostKerbal` (wired into the never-flown operator
lane `SEAT-4-seat-replay-kerbal-visibility` on the interim standing, A 117 -> 118) and
`LiveGhostReentryFx` (undriven: no lane can place a FLIGHT viewer near a replayed descent yet,
C 3 -> 4, 6 -> 7); 721 -> 725 declarations, A 423 -> 426. Before that, the 2026-11-22 P6 S3 state
cell made `PartParity` 2 (C 5 -> 6);
on 2026-11-22 `OSC-1-orbit-spawn-clearance-lko` flew `OrbitSpawnClearance` 4 of 4
and moved it to **A** (A 116 -> 117 categories, 419 -> 423; C 4 -> 3, 9 -> 5). Before that, the 2026-11-21 orbit-route spawn clearance added the
undriven FLIGHT category `OrbitSpawnClearance` 3 to **C**, the 2026-11-21 ladder ghost fix
added the undriven FLIGHT category `LadderGhost` 1, and the same day P2 of the part ghost parity
tool added the single-run FLIGHT category `PartParity` 1 (the merge of `origin/main` into the
part ghost parity branch re-derived these totals by counting the table's rows per Bucket cell:
150 -> 151 categories, 718 -> 719 declarations, C 3 -> 4, 8 -> 9). The 2026-11-16 test gap audit B11 wiring moved six of the
seven categories no committed spec ran into **A**, first on the interim standing (`total=`
literal, split regexed) and the same evening as measured **A3** members: reading runs
`2026-11-16_2036` (LT-5) and `2026-11-16_2038` (AH-1), both PASS attempt 1, ran every cell of
all six with zero skips and both specs pinned every line whole. They are five FLIGHT categories
appended to
`LT-5-long-tail-playback-flight` (`ChainTipBlockedGhost` 2, `DeployedScienceGhost` 1,
`GhostReapplyFrame` 1, `JointBreakCheckCoroutine` 3, `TreeRestoreCoroutine` 3) and one
SPACECENTER category appended to `AH-1-auto-hire-reserved-applicant`, which became a
multi-category lane (`FreeTechUnlock` 1, which needs a career R&D singleton): A 104 -> 110
categories, 394 -> 405 declarations, B 37 -> 31 (300 -> 289), C stays 1 (4). The seventh,
`GuiMock` 4, the **C** row opened 2026-09-22 by P1 of the GUI state gallery (whose P2 gallery
lanes were never built), was appended to AH-1 too and taken out again on review the same day:
the Space Center draws no Parsek window while `ParsekKSC.showUI` is down, and its cells would
fail there rather than skip. The prose before this
re-derivation read A 103 / C 2 with `MoonArrivalHold` in **C**; its table row was already **A**
(the moon arrival lanes drive it).
The same day the new FLIGHT category `RouteGhostPlacement` 1 (todo NEXT-TESTS-TO-BUILD-2026-11-11
item 5) was wired into `H59-surface-route-map-lines` and
`V27M-rover-route-endpoint-substituted-map-lines` on the same interim standing: A 110 -> 111
categories, 405 -> 406 declarations.
The same day the new FLIGHT category `GhostFxIntegrity` 3 (todo NEXT-TESTS-TO-BUILD-2026-11-11
item 7, audit B8) was wired into the new operator lane `FXR-1-ghost-engine-fx-across-refly-and-retry`
on the same interim standing: A 111 -> 112 categories, 406 -> 409 declarations.
The same day H60 gained two `RouteEscrowContention` cells (todo
ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW): A stays 112 categories, 409 -> 411 declarations.
On 2026-11-20 the new FLIGHT category `ServoFollowers` 1 (todo GHOST-SERVO-CHILDREN-STATIC) opened
with no lane: C 1 -> 2 categories, 4 -> 5 declarations.
The new FLIGHT category `FlightGhostPosition` 3 (2026-11-20, test-gap Batch 3, todo
FLIGHT-GHOST-POSITION-LANES-2026-11-20) was wired into the new lane
`GPOS-1-kerbalx-ascent-ghost-position` and into `V23M-mun-landing-player-loop` on the interim
standing: A 112 -> 113 categories, 411 -> 414 declarations.
The same day `ServoFollowers` was wired into the new operator lane `SRV-1-hinge-followers-ghost` on the
interim standing: A 113 -> 114 categories, 414 -> 415 declarations; C 2 -> 1, 5 -> 4.
On 2026-11-20 the new FLIGHT category `BgSoiCrossingPlayback` 3 (test gap batch 3, a background
vessel crossing an SOI boundary on rails) was wired into the new operator lane
`SOI-3-bg-probe-mun-exit-on-rails` on the interim standing: A 114 -> 115 categories,
415 -> 418 declarations, so 147 categories / 711 declarations before the
2026-11-21 `OrbitSpawnClearance` 3 in **C** (C 1 -> 2 categories, 4 -> 7 declarations): 148 categories / 714 declarations.
On 2026-11-21 the new FLIGHT category `ServoMirroredPose` 1 (todo
GHOST-HINGE-POSE-MODEL-INITIAL-ANGLE, a mirrored Breaking Ground hinge pair read off the committed
recording's ghost) was wired into the new operator lane `SRV-3-mirrored-hinge-pair-ghost` on the
interim standing: A 115 -> 116 categories, 418 -> 419 declarations, so **149 categories / 715
declarations**.
`GhostCommNet`, opened 2026-09-26 by the ghost CommNet relay in C, gained four cells
the same day (5 -> 9) and moved to **B** (B7) when CN-1 / CN-1T drove it; both flew green the
same day and it stays **B** (each lane is a scene slice, 4 of 9).
The same day `MapPresence` lost one declaration (A 360 -> 359), and the two ghost CommNet
follow-on categories `GhostCommNetLive` (CN-2) and `GhostCommNetTimeline` (CN-3) landed WITH
their never-flown lanes, 3 FLIGHT cells each, straight into **A** (A1, `H36`'s standing: an
interim pin until the reading run measures the split), A 89 -> 91 categories, 359 -> 365
declarations. Both flew the same day (CN-2 `2026-09-26_2030`, CN-3 `2026-09-26_2053`, PASS
attempt 1, 3 of 3 each) and the pins are now WHOLE. The 2026-09-27 auto-hire live check's
`AutoHireReservation` (AH-1, one SPACECENTER cell) landed WITH its never-flown lane straight into
**A** on the same standing, A 91 -> 92 categories, 365 -> 366 declarations (after H72's B -> A move below). The
2026-10-16 mining live check's `HarvestCapScanLedger` (HV-2, three SPACECENTER cells) landed WITH its never-flown lane
into **A** on the same standing, A 93 -> 94 categories, 370 -> 373 declarations. The 2026-10-17 converter jump and
lab ledger check's `ConverterJumpLab` (LAB-1, five SPACECENTER cells) landed WITH its never-flown lane into **A** on the
same standing, A 94 -> 95 categories, 373 -> 378 declarations. The 2026-10-24 fix for
GC9-SPAWN-IGNORES-ACTIVE-VESSEL's `SpawnActiveVesselBlocker` (SB-1, one FLIGHT cell) landed WITH its lane (live-proven the same day)
into **A** on the same standing, A 95 -> 96 categories, 379 -> 380 declarations. The 2026-10-24 fix for
CONTRACT-FAIL-AFTER-REACHED-COMMITTED-OUTCOME's `ContractReachedOutcome` (L12, one FLIGHT cell) landed WITH its lane
into **A** on the same standing, A 96 -> 97 categories, 380 -> 381 declarations, and its stale-offer cell the same
day took it to 2 (381 -> 382). The 2026-10-24 live witness for TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES'
promotion seeds, `PromotionConverterSeed` (MINE-15, one FLIGHT cell), landed WITH its lane (live-proven the same day) into **A** on
the same standing, A 97 -> 98 categories, 382 -> 383 declarations. The 2026-10-25 fix for
CONTRACT-COMPLETED-BY-DEPLOYED-SCIENCE-TAGGED-TO-THE-FLIGHT's `ClockCauseScope` (CLK-1, one FLIGHT cell) landed WITH
its lane (live-proven the same day) into **A** on the same standing, A 98 -> 99 categories, 383 -> 384 declarations. The
2026-10-31 fix for RECORDINGS-TAB-LOOP-NEVER-REPLAYS-ON-MAP's `StandaloneLoopMap` (SLM-1 / SLM-2 / SLM-1T, one AnyScene
cell) landed WITH its lanes (live-proven 2026-11-01) into **A** on the same standing, A 99 -> 100 categories, 384 -> 385 declarations. The
2026-11-07 fairing snapshot lane's `FairingGhostVisual` (FGV-1, one FLIGHT cell) landed WITH its never-flown lane into **A**
on the same standing, A 102 -> 103 categories, 391 -> 392 declarations. The 2026-11-17 landed ghost map
vessel (multiplayer R3W-17) opened `RaceRivalLane` with one FLIGHT cell and no lane yet (its host RACE-10 is
T-35's), into **B**, B 37 -> 38 categories, 302 -> 303 declarations. The 2026-11-17 race mark (multiplayer
R1-03) opened `RaceMode` (one SPACECENTER cell) NOT DRIVEN in **B**, B 38 -> 39 categories, 303 -> 304
declarations. All re-derived
mechanically by counting the table's
rows per Bucket cell and summing their Decls column, which is also how the bucket
section headers below are derived. The 2026-09-08 reading was A 86 / 349 and B 27 / 275;
the one row that moved is `GuiTree`, promoted by its reading run `2026-09-11_0548`.
The bucket numbers in this line had once drifted further than any other count in the doc (they read A 36 / 240 and B 76 / 381 while
the table already said A 52 / 291 and B 60 / 330), for the standing reason: a
hand-maintained total beside a machine-derived table rots toward understatement.
The 107th is `AutoMergeCommit` (R4, the AUTOMERGE-ON-BY-DEFAULT
wave; the 106th is `DisabledHoverEcho`, landed the same week): the plan-§7
autoMerge=ON scene-exit cell, batch-disabled and restore-backed exactly like the two
`SceneExitMerge` cells it mirrors, and in bucket **B** because no committed spec
drives it yet - the cell exists and is the coverage that was missing; pointing a spec
at it is the next step, not this one.
The 108th is `PreParsekBackup` (PPB-1 / PPB-2), and unlike the two above it
ships DRIVEN and in bucket **A** from its first commit - both specs flew green
on 2026-08-29.
The 109th is `RouteLifecycle` (RVR-3, 2026-08-30): EIGHT scene-agnostic cells driving
the supply-route send-once / pause lifecycle against the PRODUCTION
`LiveRouteRuntimeEnvironment` inside a live session - the live gate for the
blocked-then-paused fix. Bucket **B**: the cells exist and are batch-safe, but the
scenario spec that pins their tally, `RVR-3-route-lifecycle`, has flown ONCE and not
green, so the category stays in **B** until a clean census (deliberately its OWN
category rather than `Logistics`, whose `total=47` is pinned by four flown committed
specs plus the authored RVR-1).

WHAT THE FIRST FLIGHT SETTLED, and why the row moved 6 -> 8. RVR-3 flew
2026-09-01 measuring `total=6 passed=4 failed=2 skipped=0`. Both failures were
CONTRACT DRIFT in the cells rather than a Parsek defect: the category was authored
before PR #1583 landed, and that PR made `SourcesStale` / `WaitingForPartner`
POSTPONEMENT holds that deliberately KEEP an armed pause
(`RouteOrchestrator.IsPostponementHold`). Every cell reached the ERS gate first - a
synthetic route's fresh-GUID source ids are in no ERS snapshot - so the flight
measured only the postponement half, and `blocked-then-paused`, the reason the
category exists, had no live gate at all. The two cells were rewritten to pin the
SHIPPED postponement contract (arm KEPT, no pause, no marker row, no toast) and TWO
new cells were added to reach a RESOLUTION kind on purpose: they point the synthetic
route's `SourceRefs` at a real id out of the live ERS snapshot and its stop at a real
live vessel pid, then hand it a delivery manifest no craft can hold, so the
destination-capacity gate answers `DestinationFull` - which is not a postponement, so
the arm is consumed. The lesson generalises past this category: a cell that reaches
its assertion through the FIRST gate that refuses is measuring that gate, not the
contract it was written for, and only naming the expected kind in a pre-flight guard
makes the difference visible.
The 110th is `RouteDockCapture` (H55, 2026-09-02): SIX self-provisioning cells that
spawn docking ports, tanks and cargo containers beside the active vessel, couple them
in, move real resources and real stored cargo across the docked window and undock -
producing the roadmap's Tier B supply-route subjects (delivery, pickup + mixed
direction, EVA-construction part-set drift, multi-stop, round-trip) in-session instead
of costing a manual flight each - plus the origin-proof INSTRUMENT that decides whether
Tier B item 4 is a flight or a bug fix. The docking-port sibling of `LogisticsGrapple`,
and its own category for the same reason that one is: `Logistics`' `total=47` is pinned
by five committed specs. Bucket **B**: the whole category is driven by one committed
spec, and that spec has flown ONCE and not green (`total=6 passed=1 failed=5`, 2026-09-01),
so it moves to **A** on its first clean census - `RouteLifecycle`'s standing exactly. The
five reds shared ONE cause and it was an authoring defect in the cells rather than a Parsek
defect: the self-provisioned partner rig carried no `ModuleCommand` part, so
`ParsekFlight.IsTrackableVessel` classified the undocked half as debris,
`DeferredUndockBranch` returned before `CreateSplitBranch`, and the route window could never
complete. Every rig is now rooted on a `probeCoreOcto2.v2`. THE LESSON GENERALISES past this
category and is worth carrying into any future self-provisioned undock subject: an undock
that produces debris produces no branch at all.

The 112th is `RouteEscrowContention` (H60, 2026-09-02): TWO cells for roadmap Tier C
item 10, the "two routes competing for one physical source" subject. What they add over
`LogisticsMultiOriginRuntimeTests.Escrow_CompetingRouteSeesReservation_Holds` - which
already runs green on three hosts - is the ORCHESTRATOR: that cell reserves by hand and
gates by hand and stores neither route, while these put BOTH routes in `RouteStore` at
`DispatchPriority` 0 and 1 and tick them, so the reservation comes from a real
`ReserveCycleEscrow` at a real multi-stop dispatch and the block comes from the
competitor's own crossing. A THIRD category in the route family for the family's
standing reason: `RouteDockCapture`'s `total=6` is pinned by two flown-green specs and
`Logistics`' `total=47` by five, so a cell added to either reds every one of them.
The derivation that shaped the pair is worth recording here because it REFUTED the
plan they were authored from: the reserve is the summed manifest, each window's release
is that window's own manifest, and the release fires together with a physical debit of
the SAME manifest - so a competitor's netted availability is invariant from dispatch to
cycle completion, and it CANNOT become eligible from the release at the holder's window.
What changes there is the hold CAUSE (`escrow` -> `physical`), which is cell 1; a
competitor is freed only by a release that takes no cargo, which is cell 2's
`RouteStore.RemoveRoute`. The identity is pinned headlessly by
`RouteCargoEscrowTests.NettedAvailable_IsInvariantAcrossEveryWindowSplitOfTheReservation`.

The 111th is `RouteStartDockedOrigin` (H57, 2026-09-02; a THIRD cell 2026-09-06): cells that share the
`RouteDockCapture` source file and its whole spawn / couple / undock rig, but nothing
else. Every `RouteDockCapture` cell docks AFTER the recorder is running and its product
is a route WINDOW; these three dock BEFORE it starts, and their product is the start-time
ORIGIN PROOF - a different producer on a different code path, whose only in-game evidence
is what `StartRecording` emits. They are a separate CATEGORY rather than two more cells
for exactly the reason the family's tally discipline predicts: `RouteDockCapture`'s
`total=6` is pinned by TWO flown-green specs, and a seventh declaration would red both.
Bucket **A**: its one committed spec flew GREEN again on 2026-09-06 (`2026-09-06_1650`,
PASS attempt 1, `total=3 passed=3 failed=0 skipped=0` pinned whole) with the third cell, the
predecessor-window pickup. PRIOR: green on 2026-09-02 (`2026-09-02_1044`, PASS
attempt 1, `total=2 passed=2 failed=0 skipped=0` pinned whole) after two red runs that each
bought something - flight 1 found ROUTE-ORIGIN-PROOF-NEVER-REACHES-A-TREE-RECORDING and
flight 2 found a rig leftover dereferencing that null read-back. What the pair is FOR is the
Tier B item-4 subject the roadmap wrote as a manual flight and H56's probe retired -
ROUTE-ORIGIN-PROOF-PRODUCER-UNREACHABLE, fixed in the same commit as these cells, so
nothing has ever exercised the fixed producer live.

Driven by a committed spec: **129 of 135 categories**, covering **674 of 684
declarations** (re-derived mechanically the same way: count the table rows whose
Driven-by cell is not `-` or NOT DRIVEN, and sum their Decls column - `hlib` reads 684 declarations in
135 categories over `Source/Parsek`. The 2026-10-31 standalone loop map fix opened a 135th row,
`StandaloneLoopMap` (one AnyScene cell, bucket **A**), driven by SLM-1 / SLM-2 / SLM-1T (authored 2026-10-31,
live-proven 2026-11-01). The 2026-10-28 free tech unlock fix opened a 134th row,
`FreeTechUnlock` (one SPACECENTER cell, bucket **B**), NOT DRIVEN. The 2026-10-25 ground-station contract fix opened a 133rd row,
`ClockCauseScope` (one FLIGHT cell, bucket **A**), driven by CLK-1-ground-station-contract-untagged (authored
2026-10-25, LIVE-PROVEN the same day). The 2026-10-24 promotion converter seed witness opened a 132nd row,
`PromotionConverterSeed` (one FLIGHT cell, bucket **A**), driven by MINE-15-promotion-converter-seed (authored
2026-10-24, LIVE-PROVEN the same day). The 2026-10-24 contract fail fix opened a 131st row, `ContractReachedOutcome`
(two FLIGHT cells, bucket **A**), driven by L12-contract-reached-outcome-blocks-fail (authored 2026-10-24, LIVE-PROVEN the same day). The 2026-10-24 spawn fix opened a 130th row, `SpawnActiveVesselBlocker`
(one FLIGHT cell, bucket **A**), driven by SB-1-spawn-active-vessel-blocker (authored 2026-10-24, LIVE-PROVEN the same day). The 2026-10-17 converter jump and lab ledger check opened a
129th row, `ConverterJumpLab` (five SPACECENTER cells, bucket **A**), driven by LAB-1-converter-jump-lab-ledger (authored
2026-10-17, LIVE-PROVEN the same day). The 2026-10-16 mining live check opened a 128th row,
`HarvestCapScanLedger` (three SPACECENTER cells, bucket **A**), driven by HV-2-scan-ledger-drill-rates
(authored 2026-10-16, LIVE-PROVEN the same day). The 2026-10-16 IR-10 cell took
`RouteEscrowContention` from 2 to 3 declarations, still driven by H60; the 2026-11-16 ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW cells took it to 5, the 2026-12-24 launch check cell to 6, the 2027-01-01 priority cell to 7. The 2026-10-11 vessel names Phase 2a opened a 127th row,
`VesselNames` (three FLIGHT cells, bucket **B**), driven by VN-1-stock-rename-staging-f9 (authored
2026-10-11, LIVE-PROVEN 2026-10-12). The 2026-10-03 startup notices opened a 126th
row, `StartupNotices` (three AnyScene cells, bucket **A**), driven by
SN-1-startup-notices-clean-install (LIVE-PROVEN 2026-10-04). The 2026-10-01 spawn-blocked chain tip ghost
(D18-CHAIN-SPAWN-BLOCKED-GHOST-6B4-NOOP) opened a 125th row, `ChainTipBlockedGhost` (two FLIGHT cells, bucket
**B**), UNCLAIMED. The 2026-09-28 ground-science cluster lanes opened a 124th row,
`DeployedScienceGhost` (one FLIGHT cell, bucket **B**), UNCLAIMED. The 2026-09-28 surface-ghost flicker fix
(GHOST-SURFACE-HEIGHT-FLICKER-ON-PORTRAIT-FRAMES) opened a 123rd row, `GhostReapplyFrame`, UNCLAIMED
(one FLIGHT cell, no lane yet). The 2026-09-27 auto-hire live check opened a 122nd row,
`AutoHireReservation`, already driven by AH-1 (not yet flown). The 2026-09-27 chain-state removal deleted
`ContinuationIntegrity` (2 cells, bucket A via LT-1) with the recording fields it checked. The 2026-09-27 crew inventory capture / restore
(KERBAL-INVENTORY-NOT-RESTORED-AT-SPAWN) opened a row, `KerbalInventorySpawn`, UNCLAIMED
(two self-skipping FLIGHT cells, no lane); `H72-kerbal-inventory-spawn` drove it the same day
(never flown, interim pin), moving it B -> A (A 90 / 363 -> 91 / 365, B 30 / 289 -> 29 / 287). The 2026-09-26 vessel-budget fix (KSP-SETTINGS-AUDIT S5) opened a 121st row,
`VesselBudget`, UNCLAIMED by the owner's ruling (unit and in-game cells, no dedicated lane). The 119th and 120th rows,
`GhostCommNetLive` and `GhostCommNetTimeline`, arrived 2026-09-26 already driven by CN-2 / CN-3. The 2026-09-26 ghost CommNet relay opened a 118th
row, `GhostCommNet`, UNCLAIMED like `GuiMock` until CN-1 / CN-1T drove it the same day. The 2026-09-08 reading was 112 of 112; the GUI-tree
dump spike opened a 113th row on 2026-09-10 and `GUI-1-census-ksc` claimed it on
2026-09-11; the GUI state gallery's P1 opened a 114th on 2026-09-22 and left it
UNCLAIMED, which is the honest state - P1 ships no lane, and claiming the row from an
unrelated census lane would be a tally nobody measured). DRIVEN IS NOT FLOWN, and the
`GuiTree` row spent a day as the cleanest illustration of that in the table: GUI-1 flew on
2026-09-10 and the cell EXECUTED AND PASSED (1 of 1, zero skips, run `2026-09-10_2255`),
yet the row stayed in **B** because the lane itself read INVALID on an unrelated seam step
and its tally pin was still interim - one of the promotion rule's two halves. THE READING
RUN CLOSED THE OTHER HALF the next day (`2026-09-11_0548`, PASS attempt 1, 96 s, the same
batch line under a verdict, pin taken whole), so the row is now bucket **A** and the
illustration has to be read in the past tense.

**THE AXIS CLOSED ON 2026-09-08.** The last two undriven categories were the two the
2026-09-07 wave had declared NOT host questions, and both readings were wrong in the
same way - each named a bound on the wrong layer. `CrewReservationLive` (2) went to
`LT-4-long-tail-route-flight` as a fourth constituent: the corpus writer still cannot
author a spawned endpoint, but 22 RECORDED fixtures already carry one (`depot-route-recorded` three, `bdock-recorded` five, `interbody-route-recorded` ten, every `*-orbit-recorded` one to three), and the
census had only ever asked injected and career hosts (CEN-9, run `2026-09-08_1029`, 2
of 2 on `depot-route-recorded`; CEN-10, `_1030`, the same on `bdock-recorded`).
`DisabledHoverEcho` (1) became `LT-1-long-tail-flight`'s 31st constituent: no seam
verb can move the OS pointer, but the test process runs inside the game window and
can, so its one cell now parks the pointer over its own probe button through
`user32.SetCursorPos` and restores it afterwards (CEN-12, `_1035`, 1 of 1). Neither
needed a new fixture and neither needed a harness change. THE LESSON IS THE ONE THE
`StockUiOverlay` fix below repeats: a residue row that says "nothing available" is a
claim about the layer someone looked at, and it survives only until someone asks a
different layer.

ONE NAMED CELL REMAINS UNREACHABLE ANYWHERE, and it is a cell rather than a category:
`RuntimeTests.EvaKerbalGhostHasVesselSnapshot` (`AutoRecord`) wants a crewed vessel
FLYING low over terrain - low enough that the EVA kerbal reaches the ground inside the
cell's 10 s settle wait - and no committed fixture is one, nor does any seam verb loft
one. It is tabulated in B5 as a bound on the H61 / H68-H70 union, not as a category to
wire.

**THE SECOND CENSUS OF 2026-09-07 TOOK THAT FROM 106 / 607, and it is the last
cheap move this axis has.** Four lanes authored off scratch censuses CEN-1..CEN-7
drive the four categories that had executed NOTHING ANYWHERE:
`LT-3-long-tail-career-flight` (`Contracts` 2 of 2, `TestCommands` 2 of 4, at FLIGHT
on `career-earned-pad`), `LT-4-long-tail-route-flight` (`RouteLiveAnchor` 1 of 1,
`Structure` 2 of 2, `Missions` 2 of 13, on `depot-route-recorded`),
`LT-5-long-tail-playback-flight` (`PartEventFX` 1 of 6, `GhostLifecycle` 4 of 17, over
the playing `part-showcase` corpus) and `H71-resource-topbar-ksc` (`ResourceTopBar`
1 of 2, at SPACECENTER on the new `career-earned-ksc` fixture). Three of the four
categories - `Contracts`, `RouteLiveAnchor`, `ResourceTopBar` - had never executed a
single cell on any host, and `PartEventFX` had never executed one either. Each lane
changes the HOST rather than the harness, which is what the first census predicted
would be needed. `LT-1-long-tail-flight` was re-pinned from 33 constituents to 30 in
the same commit: `GhostLifecycle`, `Structure` and `TestCommands` moved to the lanes
whose hosts actually feed them, and LT-1's aggregate is now `total=57 passed=50
failed=0 skipped=7 category=multi:30`. ALL FOUR LANES FLEW THE SAME EVENING AND PASSED
ON ATTEMPT 1 - LT-3 `2026-09-07_2035` (64 s), LT-4 `_2036` (56 s), LT-5 `_2037` (72 s),
H71 `_2038` (46 s), plus LT-1's re-pin `_2030` (292 s) - so THE BUCKET LETTERS MOVED,
on the same rule the R6 wave applied: a category driven WHOLE at a green boot promotes,
a slice does not. `Contracts`, `RouteLiveAnchor` and `Structure` are now **A**;
`TestCommands`, `Missions`, `PartEventFX`, `GhostLifecycle` and `ResourceTopBar` stay
**B** as measured slices with named residue.

~~**TWO CATEGORIES REMAIN UNDRIVEN - 3 declarations - and neither is a host question
any more.** `CrewReservationLive` (2) is the B1 corpus-writer gap: the second census
read 0 of 2 on three further hosts (the `career-earned-pad` FLIGHT career, the
`part-showcase` playback host and the vessel-less `career-earned-ksc` Space Center),
so no fixture choice moves it and only spawned-endpoint recordings will.
`DisabledHoverEcho` (1) needs the OS pointer inside the game window and is not
automatable at all.~~ BOTH CLOSED 2026-09-08 (LT-4 and LT-1 respectively); the
paragraph is kept struck because its second sentence is the exact reading the closure
refuted - "no fixture choice moves it" was true of every fixture the census had
ASKED, and false of the recorded ones it had not.

**THE 2026-09-07 MULTI-CATEGORY WAVE MOVED THAT NUMBER FURTHER THAN ANY WAVE BEFORE
IT: 70 -> 106 categories and 539 -> 607 declarations in two boots.**
`LT-1-long-tail-flight` drove 33 categories at FLIGHT over `gloops-airshow` plus the
injected corpus (run `2026-09-07_1511`, 297 s, `total=80 passed=54 failed=0
skipped=26 category=multi:33`; RE-PINNED to 30 constituents the same day, see below)
and `LT-2-long-tail-spacecenter` drives 6 at
SPACECENTER over an empty store (run `2026-09-07_1516`, 46 s, `total=10 passed=7
failed=0 skipped=3 category=multi:6`); `TestRunnerIsolation` and `SwitchIntentPatch`
are in both, so the distinct addition is 37 categories and 85 declarations. Both are
pinned WHOLE per constituent - the aggregate gates the run, but the anti-vacuity
probe is per category, so a constituent that executed nothing reds by name. Twenty-
eight of the 37 were driven WHOLE at their lane's boot and move to bucket **A**; the
other nine are slices and stay in **B** with their residue named in the row.

SIX CATEGORIES REMAINED UNDRIVEN AFTER THAT WAVE, and they were exactly the census
exclusions listed in the B5 note below: `Contracts` (2), `CrewReservationLive` (2),
`PartEventFX` (6), `RouteLiveAnchor` (1), `ResourceTopBar` (2) and
`DisabledHoverEcho` (1) - 14 declarations. None was a harness gap; each named a HOST
or an input surface the two lanes' fixtures did not carry. **FOUR OF THE SIX WERE
CLOSED THE SAME DAY BY THE SECOND CENSUS** (LT-3 / LT-4 / LT-5 / H71, see the
paragraph after the driven-count line above), which is the strongest evidence the
exclusion list was a fixture inventory rather than a limit: each was bought by
pointing the same batch mechanism at a host the repo already owned, save one - `H71`
needed `career-earned-ksc`, DERIVED from an xUnit fixture with no flight.

TWO CORRECTIONS ARE FOLDED INTO THOSE NUMBERS, and they are worth naming because the
prose below is a history that had drifted from its own table. (1) The sentence read
**47 of 111** before this pass while the table itself already carried 61 driven rows
out of 112 - it had not been re-derived across roughly a dozen waves, and the
narrative that follows enumerates only the waves someone remembered to append.
(2) `WaterfallCompat` (8) and `ReStockCompat` (9) had read `-` since 2026-08-04
despite being driven and LIVE-PROVEN by `MC-1-waterfall-compat` /
`MC-2-restock-compat` on that date; both rows are fixed in this commit. The R6
isolated wave (H61-H67) then adds the remaining seven - `AutoRecord` (10),
`Coalescer` (2), `MergeDialog` (2), `RevertFlow` (1), `QuickloadResume` (3),
`PlaybackControl` (1) and `AutoMergeCommit` (1) - all authored 2026-09-06, so they
move the DRIVEN numbers. SIX THEN FLEW GREEN THE SAME DAY, which moves the BUCKET
numbers but NOT the driven ones: `MergeDialog`, `RevertFlow`, `QuickloadResume`,
`PlaybackControl` and `AutoMergeCommit` each drove their category WHOLE at their boot
and are now **A** (bucket A 46 -> 52 categories, 281 -> 291 declarations; bucket B 66
-> 60 and 340 -> 330, both re-derived by counting rows per bucket letter and summing
their Decls column). `AutoRecord` executed 5 of 10 and stays **B** as a slice.

THE LESSON, since this is not the first doc-count drift the suite has recorded: a
hand-maintained running total sitting beside a machine-derived table is a second
copy, and it rots in the direction of understatement. Re-derive it from the table
rather than appending another clause to the sentence.

The history the number used to carry is kept below verbatim, because it records which
wave bought what. It was up from 35 across six waves - `ReFlyWorldPreservation` via
S4.2, `RecordedSignals` via H33,
`SnapshotBaseline` via H32, and `Logistics` via H34 all landed together in one merge
(the S1.8 SoiCrossingPlayback wave had taken it to 35 from 34, and 28 and 8 the waves
before), then `PlaybackFidelity` via H36 and `PartEventFidelity` via H37. Measured
against declarations rather than categories, that stood at 418 of 613 inside a driven
category (was 318 before these waves: 324 after S4.2, 327 after H33, 334 after H32,
381 once `Logistics` counted, 388 with `PlaybackFidelity`, 393 with
`PartEventFidelity`, and 401 once L3's capture matrix took `StrategyLifecycle` from 3
declarations to 7, then 403 when this inventory's `LedgerGroundTruth` row caught
up with L2 - driven and armed since 2026-08-17, the row had lagged the spec - then 405
when the `rewind-recovery-bundle` wave took `Rewind` from 37 to 38, and 407 when the
`rep-debit-capture` wave took `StrategyLifecycle` from 7 to 9, adding the
reputation-INPUT converter measurement cell and the high-reputation curve
corroboration cell to the same L3 pair, and 408 when the `funds-debit-capture`
wave took it from 9 to 10 with the funds-INPUT converter measurement cell, and 412
when the `preparsek-backup-lane` wave added `PreParsekBackup` with 4 declarations,
driven from birth by PPB-1). `H35-logistics-route-proof` (2026-08-11) moves NEITHER number -
it is the second spec on a category H34 already counted - which is exactly the
distortion the paragraph after next is about, and
`H38-logistics-isolated` (2026-08-28) moves neither for the same reason, being
the THIRD spec on that same already-counted category.

`PreParsekBackup` (4 declarations, PPB-1 / PPB-2) is the 106th category and the
first one that ships DRIVEN AND IN BUCKET A from its first commit. It exists because
the pre-Parsek safety backup's four runtime properties had a manual runbook nobody
ever ran (docs/dev/todo-and-known-bugs.md), and because the reason they could not be
automated was a FIXTURE gap, not a harness gap: the backup fires only on a save with
no Parsek footprint that is also not brand-new-empty, and no committed fixture was
both until `preparsek-untouched-career` was built. All four cells are `AnyScene` (the
lane drives them from a FLIGHT-routing career and a SPACECENTER-routing brand-new
one), all four are batch-allowed, and all four carry a run-time `InGameAssert.Skip`
naming the missing context - which is why PPB-2's honest pin is `passed=2 skipped=2`
while PPB-1's is `passed=4 skipped=0`.

`RenderComposition` (1 declaration, M-A7) is the 105th category. It shipped undriven
and in bucket B, waiting on the `renderCompose` verifier row's lanes (Phase 3+ of
`design-autotest-render-composition.md`); DRIVEN AND IN BUCKET A SINCE 2026-09-07, as
an `LT-1-long-tail-flight` constituent that executed its one cell. That does not
deliver the `renderCompose` lanes - LT-1 declares no render-composition expectations
block and claims no RC-* rule; what it proves is that the well-formedness gate
described below RUNS unattended on a corpus-backed FLIGHT boot. The one
cell is a WELL-FORMEDNESS gate - it force-arms the render-composition recorder, lets
the live flight scene drive the real capture path, exports, and asserts the manifest
parses with every section present and record counts matching the export payload. It
deliberately encodes no RC-* composition rule: those are evaluated in Python alone,
because a rule written in both languages is the second-copy drift that design
forbids for its own constant catalog. Scene = FLIGHT, batch-allowed, and it
self-skips with a named requirement when there is no active vessel or when the
session is already env-armed (running then would Reset the session's own
accumulation), so it is safe in any batch.

`ReFlyWorldPreservation` (6, driven by `S4.2-refly-world-preservation`) arrived with
its driver rather than as an undriven category: it was authored for the
REFLY-DELETES-NON-SLOT-WORLD fix, whose xUnit coverage is ConfigNode-level and
pure-predicate and therefore cannot observe the live post-load scene where the bug's
second deleting layer lived. All six members are Scene = FLIGHT and batch-allowed,
and all six self-skip with a named requirement when no Re-Fly session is live, so the
category is safe in any batch and vacuous in none.

`PlaybackFidelity` (7 declarations then, 12 since 2026-12-22, wired as `H36-playback-fidelity`) is the live
half of P5/P6 - plume magnitude, deployable interpolation and synthesized motion. It
arrived with its driver rather than as an undriven backlog row, on the same ground
`ReFlyWorldPreservation` did: the headless suite owns every pure decision these
features make, and what is left over is exactly what needs a scene - a captured FX
baseline on a CLONED `KSPParticleEmitter`, an interpolated pose on a real
`Transform`, and `Quaternion.AngleAxis`, a native call that throws in a headless
process. All seven are Scene = FLIGHT and batch-allowed, so its attribute-derived
skip floor is 0; all seven ALSO self-skip with a named requirement when the install
gives them no usable prefab, which is why `H36` ships with an interim (loose
`passed=` / `skipped=`) pin until a flight measures the split. Bucket A1 by
admission criterion 1 and A1's exception 2 - the same standing `H26` / `H28` / `H31`
have.

`RecordedSignals` (3 declarations, wired as `H33-recorded-signals`) exists for the
live half of the 2026-08-09 part-action recording audit - the one step of the
wheel-spin fix (Unity's `AngleAxis` handedness) that no headless cell can reach, the
parachute cap restore at transform level, and the ground-contact gate that keeps a
rover riding a launch vehicle from spinning its wheels at orbital speed. Two of its
three cells carry run-time self-skips (its row's "Members with self-skip" column
reads 2), which is why its spec was pinned interim when it landed; the 2026-08-11
flight measured `total=3 passed=3 failed=0 skipped=0` and the pin is now whole.

`SnapshotBaseline` (7, driven by `H32-snapshot-baseline`) likewise arrived ALREADY in
bucket A rather than as a bucket-B backlog row: the category was authored together
with its scenario, for the M1 ghost snapshot-baseline fix. Its spec was also pinned
interim on landing, on the expectation that the stock-minimal profile might carry
neither Breaking Ground robotics nor deployable prefabs whose clips separate stow
from deploy; the 2026-08-11 flight measured `total=7 passed=7 failed=0 skipped=0` and
disproved both, so that pin is whole too.

`PartEventFidelity` (9 declarations since 2026-12-29, wired as `H37-part-event-fidelity`) is the live
half of P8, and it arrived with its driver on the same ground as the two above. Four
of its cells cover the wave's new signals - a broken deployable's subtree hide plus
its repair un-hide and loop-cycle re-show, the converter running loop's motion and
cyclic wrap and stop, the empty-deploy-name (large ISRU) shape of that loop, and the
EVA jetpack plume's lazy build and three-flag gate. THE FIFTH IS DIFFERENT IN KIND and
worth naming: it pins a NEGATIVE decision. P8 deliberately records nothing for the
science timeline because the science-experiment deploy visual was ALREADY recorded
through the ModuleAnimateGeneric path, and the audit's §2 wording was imprecise enough
to make that verdict look wrong. The cell asserts both halves of the claim on a live
prefab, so if the verdict ever stops being true it REDS instead of a doc sentence
quietly rotting. All five are Scene = FLIGHT and batch-allowed (attribute-derived skip
floor 0) and all five self-skip with a named requirement when the install gives them
no usable prefab. `H37` shipped with an interim `passed=` pin and is now LIVE-PROVEN:
after a first flight that red 3/5, the 2026-08-12 re-fly measured `total=5 passed=5
failed=0 skipped=0`, all five guards satisfied on stock-minimal, so the pin is literal,
no `RUNTIME_SKIPS` entry is owed and `IngameBatchWiringGroupTests.INTERIM_PIN_IDS` is
EMPTY again. Bucket A1, same standing as `H36`. A sixth cell landed 2026-11-07 (a broken
wheel swaps to its busted mesh on the ghost and a repair swaps it back); the pin moved to
`total=6 passed=6` and its first flight is owed while PC flights are paused.

WHAT ITS FIRST FLIGHT COST AND BOUGHT, because it is the most useful thing this category
has produced so far: neither non-green cell was the install shortfall the interim pin was
hedging against. The RED was a PRODUCT defect (`ParticleSystem.Play()` on a ghost that is
not `activeInHierarchy` is a SILENT no-op, and a ghost is inactive throughout its
spawn-time prefix replay, so an EVA ghost spawning mid-burst stayed dark for the whole
burst while the log claimed it was emitting). The SKIP was a TEST defect - the Goo cell's
precondition tested POSITION only while a science canister's `Deploy` clip swings its
doors, and the re-fly's measured `span(pos=0 rot=29.99998deg)` is that diagnosis in one
number. The transferable lesson is about CELL STYLE rather than about either bug: the
other four cells passed on that first flight while the plume cell measured a lie, because
they read `activeSelf` flags and sampled poses, both of which are readable on an INACTIVE
hierarchy. Anything Unity silently refuses to do while inactive is invisible to that style
of cell, so a category whose claims depend on Unity ACTING should activate its fixture
through the production seam (`GhostPlaybackEngine.ActivateGhostVisualsIfNeededForTesting`),
as `H37` now does.

READ THAT 381 CAREFULLY - the last 47 of it are the largest single-spec jump in
this row's history and the least representative. `Logistics` contributes all 47 of its
declarations to "inside a driven category", and the honest execution count has moved
twice. WHEN TWO SPECS DROVE IT they EXECUTED **6 distinct declarations**: H34 runs 2 at
SPACECENTER (the inter-body builder-shape gate and the AnyScene tooltip cell) and H35
runs 5 at FLIGHT (the probe-admission cell, the prelaunch origin-proof cell, the
active-as-initiator route-proof cell, the mid-tree shuttle cell, and the same AnyScene
tooltip cell, which is why the union was 6 and not 7). The other 41 executed nowhere:
38 carried `AllowBatchExecution = false`, and 3 self-skipped on fixture shape.
**SINCE 2026-08-28 THAT NUMBER IS 42, AND IT IS NOW DERIVED MECHANICALLY** rather than
argued: `re.findall` over the `PASSED:` / `FAILED:` lines of the three isolated lanes'
green census logs (`2026-08-28_1833`, `_2119`, `_2122`), unioned with what H34 and H35
execute. The steps, because each one carries a reading:
`H38-logistics-isolated` executed **39 of the 47 in one batch**
(`total=47 passed=39 failed=0 skipped=8`) on a purpose-built pad rig with an empty
store. `H39-logistics-isolated-bdock` executed **34** and added **+2** -
`RouteProof_ActiveAsInitiatorDockWindow` and `RouteOriginProof_StartedOnRunway`, the
two that need recorded state a fresh pad fixture cannot carry.
`H40-logistics-isolated-depot-route` executed **35** and added **+0**: the same 2 over
H38, nothing over `H38 ∪ H39`. So the three isolated lanes union to **41**. H35's five
are all inside it; H34 adds the **+1** SPACECENTER inter-body cell that scene-skips at
FLIGHT. **41 + 1 = 42 of 47.**
TWO READINGS FALL OUT OF THAT and neither flatters a headline number. H40 adds no
declaration at all - its value is a new EXECUTION CONTEXT (the only committed Active
route) and the nine-cell defect family it found, not coverage. And the recorded hosts
COST as well as buy: H39 executes 5 fewer cells than H38 and H40 four fewer, because
both trade craft capability (a `BaseConverter`, a second inventory container, a stocked
container) for corpus.
ONLY FIVE DECLARATIONS NOW EXECUTE NOWHERE:
`RouteOriginProof_StartedDockedToNonKsc`, `RouteProof_ActiveAsTargetDockWindow`,
`RouteProof_CrossTreeCommittedPartner`, `HarvestCapture_CatchUpOnLoad` and
`HarvestRoute_AnalyzesEligible` - all five a missing recorded subject rather than a
rig defect. The first three are now a HARVEST requirement PROVEN on two independent
recorded hosts rather than predicted on one: every committed
`ROUTE_CONNECTION_WINDOWS` node in the suite is initiator-branch, because the docking
craft are `Kerbal X` descendants sharing one BAKED `persistentId`, so closing the
target and cross-tree cells needs a recorded dock between craft with DIFFERENT baked
pids and no existing bytes can supply it. The declaration
measure has always counted category membership rather than execution, so this is not
a new distortion, but at 47 declarations it is the first time the gap is big enough
to mislead on its own - and the additions moved the honest number 2 -> 6 -> 39 -> 42
while moving the headline number by zero. The bucket letters are
unchanged: `Logistics` stays **B**, on the same footing as `GhostMap` (S1.6),
`GhostPlayback` (S1.4) and `Missions` (M1) - driven, partially, without meeting
bucket A1's whole-category admission shape.

THE THIRD SPEC IS THE ONE THAT MOVED THAT HONEST NUMBER, and by a lot:
`H38-logistics-isolated` (authored AND FLOWN 2026-08-28) drives
the category through the ISOLATED entry point, where the admission filter is
`AllowBatchExecution || RestoreBatchFlightBaselineAfterExecution` and all 38 of
the batch-disabled declarations carry the restore flag, taking the admitted
population from 8 to 46.

ADMITTED IS NOT EXECUTED, so the number that matters is the MEASURED one, and the
authored form of this paragraph deliberately claimed nothing until a flight
produced it. It now has. Reading run 1 (`2026-08-28_1802`, PARSEK-FAIL) censused
`passed=36 failed=2 skipped=9` and produced three findings - one PRODUCT defect (the
D4 harvest poll not rails-gated for surface vessels, fixed at `f98d5477a`) and two
test defects, one of which was a reflection probe that resolved silently null and so
self-SKIPPED instead of failing. Run 2 (`2026-08-28_1833`, PASS attempt 1) over the
fixed DLL measured `total=47 passed=39 failed=0 skipped=8`, now pinned whole. So the
41 that executed nowhere is 5, not 3: the run-time self-skips are 7 rather than the
3 the ordinary path saw, because the isolated batch reaches cells whose preconditions
the ordinary one never even tried - and two of the seven are covered by H35's
recorded fixture, leaving 5 uncovered across all three slices. Both of the
assumptions only a Logistics batch could settle held on the first flight: A4
(inventory PROBE ORDER as KSP actually walks it) and A5 (the live resource floors).
Not one of the eight remaining skips is a rig property.

THE BUCKET LETTER IS STILL **B**, and this is worth stating explicitly now that the
number is 42 of 47. Bucket A1 is a WHOLE-CATEGORY admission shape, not a high
execution count: five declarations still execute nowhere, and three specs across two
scenes and two entry points is not one admitted category. `Logistics` leaves **B**
when the remaining five have a fixture, not when the count gets large.

The 2026-08-05 wave (`wire-wave-2`, H26-H31) wired exactly the list the previous
revision of this doc named as "the honest next wave": all five B6 members that
were still undriven (`LogContracts` 10 as H26, `Diagnostics` 6 as H27,
`MapPresence` 5 as H28, `LocalizedName` 3 as H29, `GhostAudio` 9 as H30) plus
`CrewReservation` (15, as H31) from B4. Every spec followed the per-test
skip-precondition read B4 demands; the two fixture substitutions that fell out of
it (H26 on career-pad-craft for the CAREER-gated resource cell, H31 on
b2-lko-craft as the ONLY committed fixture with both free crew seats and spare
Available kerbals) and the SHIP_VOLUME provision finding that would have
hard-failed H30 are recorded in the specs and in todo-and-known-bugs.md (the W2
entries). See the B6 and B4 sections below for what each wiring settled.

The 2026-08-04 wave (`wire-rewind-block`, roadmap R7 + two R8 stragglers) added
three: `Rewind` (37 declarations - the largest undriven category in the tree, and
the one two earlier waves skipped because 24 of its 37 carry run-time self-skips),
`KspApiSanity` (5) and `Serialization` (4). `Rewind` is driven by TWO specs, and
the reason is a property of the category rather than of the fixture: it is bimodal
on the live re-fly session, so no single boot can execute both halves. See bucket
B4 below, which is where it used to sit.

**BUCKET C IS EMPTY as of 2026-07-30.** Its last and only remaining member was
`TrackingStation`, held there by sub-reason C2 ("the scene is unreachable from the
command seam"). R12 shipped `LoadGame scene=trackstation`, `H23-tracking-station`
flew green the same day, and C2 is closed - see the C2 entry below. Bucket C existing
with nothing in it is worth keeping as a category, not deleting: it is the bucket a
future "we cannot reach this at all" finding belongs in.

R5 MOVED 6 CATEGORIES OUT OF BUCKET C (2026-07-27). Bucket C's C1 sub-reason held
that `AutoRecord`, `Coalescer`, `MergeDialog`, `SceneExitMerge`, `PlaybackControl`
and `RevertFlow` were not batch-runnable at all - that changing it "means
re-examining each test's reason for being isolated-only, which is a C# question, not
a harness one". That was true of the seam as it stood and false as a statement about
the runner: all 18 of those declarations already carried
`RestoreBatchFlightBaselineAfterExecution = true`, and the runner already had an
entry point that admits them. Only the unattended CALLERS were missing. R5 added the
`isolated` argument, so one of the six (`SceneExitMerge`, wired as `H21`) is now in
bucket A and the other five are in bucket B, needing a spec and a launchable fixture
rather than a C# redesign. C retains only C2, which R5 does not touch.

The 22-declaration gap between 207 and 185 is entirely in the eight PRE-EXISTING
driven categories - all 78 declarations these groups add execute. Decomposed, because
the one-line summary "the SPACECENTER categories scene-skip" is wrong on all three
counts (half the gap is at FLIGHT, one of the three SPACECENTER categories
contributes nothing, and 4 of the 22 are not scene skips at all):

| Category | Scene driven | Scene-skipped | Batch-disabled | Gap |
|---|---|---|---|---|
| `GhostMap` | FLIGHT | 9 | 0 | 9 |
| `Missions` | SPACECENTER | 7 | 0 | 7 |
| `Periodicity` | SPACECENTER | 1 | 3 | 4 |
| `GhostPlayback` | FLIGHT | 0 | 1 | 1 |
| `MapRender` | FLIGHT | 0 | 1 | 1 |
| `GameActionsHealth` | SPACECENTER | 0 | 0 | 0 |

The constraint that used to shape every decision below: `hlib.SINGLE_BATCH_SELECTOR_RULE`
made a batch-owning spec drive exactly ONE `RunTests` step naming exactly ONE
category, because the anti-vacuity probe was built for a single named category and a
`category=multi:<n>` aggregate cannot express "constituent B executed nothing". So
one wired category cost one KSP boot per cadence, and wiring all 74 undriven
categories then in the table would have meant 89 boots.

**AMENDED 2026-09-07.** A comma list is admitted when every constituent carries its
own whole `BATCH_COMPLETE` pin, probed against only that constituent's own patterns,
so the anti-vacuity guarantee is per CONSTITUENT and the sentence above no longer
prices the tail. One boot per SCENE now, not one per category: `LT-1` took 33
categories in 297 s and `LT-2` took 6 more in 46 s. The one-step rule stands, and
`"all"` stays an error because its constituent set is decided at run time. The
question is still "is what it executes worth a boot", but a boot now buys a whole
bucket rather than one row.

### Bucket A - wired now (168 categories, 600 declarations)

Three sub-classes, admitted on DIFFERENT grounds. Conflating them is how a spec would
end up pinned against the wrong derivation.

THE HEADER COUNT IS RE-DERIVED FROM THE TABLE; THE THREE SUB-CLASS PARENTHETICALS ARE
NOT AND DO NOT SUM TO IT. A1's and A2's are hand counts that predate several waves
(A2's own note says so at length), and re-deriving either needs an
ordinary-vs-isolated-vs-multi marker the table does not carry. A3's is exact because
its two lanes are the whole of it. Read the header for bucket A's size and the table
for any category's standing.

**A1 - the ordinary batch path (28 categories, 168 declarations).** Fourteen shipped
as one wave, `H7`-`H20`, tier `nightly`, over the committed `gloops-airshow`
fixture; `H22-ui-complexity-mode` joined afterward with the Basic/Advanced UI-mode
feature, tier `daily`, over the same fixture. The admission test each had to pass:

1. Every declaration survives both runner filters at FLIGHT (Exec FLIGHT == Decls),
   so the attribute-derived `skipped` floor is 0.
2. No member, and no helper any member calls, contains a reachable
   `InGameAssert.Skip` - checked directly and transitively, not by a per-file grep
   (`IncompleteBallisticRuntimeTests.cs` does contain `InGameAssert.Skip` calls - 4
   in `Ledger` members, 1 in `RouteLiveAnchor`, 1 in `TestRunnerIsolation` - so a
   per-file answer would have been wrong for both `IncompleteBallistic` and
   `SwitchSegment`, neither of which had any at the time the wave shipped).
   THREE MEMBERS OF BUCKET A DO NOT SATISFY THIS CRITERION AS WRITTEN, and saying so
   is cheaper than a footnote nobody reads. (a) `Pipeline-Smoothing`'s
   `Pipeline_Smoothing_StructuralEvent_HandlersRegistered` reaches an
   `InGameAssert.Skip` through its private `AssertHandlerRegistered` helper. That
   branch fires only if reflection cannot find `EventData<T>`'s internal `events`
   field, i.e. if a KSP version renamed it, which is unreachable on the pinned
   1.12.5. It is admitted on the narrower ground that the skip is a KSP-VERSION
   guard rather than a fixture-context guard, and `H18` documents it at length.
   (b) ALL THREE `UiComplexityMode` cells carry in-body `InGameAssert.Skip` guards
   (no live `ParsekUI`). Those ARE fixture-context
   guards, so `H22` is admitted on the same ground as `H20` rather than on this
   criterion: its `skipped=0` is a claim about `gloops-airshow` that a live run
   settles, and the 2026-07-28 flight settled it.
   (c) `IncompleteBallistic` STOPPED satisfying it on 2026-08-05, when the two
   `FrameCalibration_Site1_*` / `FrameCalibration_Site4_*` probes joined it - and a
   THIRD, `RecorderEncodedOrbitalFrameRotationResolvesToTheVesselAttitude`, joined
   later the same day with the fifth-frame-mismatch fix (branch
   `orbital-rotation-frame`). All three read the LIVE vessel and guard on it (no
   active vessel / no orbit / no main body / `FlightGlobals.Bodies` unavailable / a
   live orbit whose elements are not propagatable / a degenerate recorder encode),
   so `H9`'s `skipped=0` is now a fixture claim for those three cells in exactly the
   way `H20`'s and `H22`'s are, while staying a derivation for the original eight. Those two probes were also, briefly, the one place in bucket A
   where `failed=0` was EXPECTED TO BE VIOLATED: they were built to MEASURE the
   frame mismatch `docs/dev/todo-and-known-bugs.md` pins at sites 1 and 4, and
   `H9` red by design on runs `2026-08-04_2142` (`failed=2`) and `2026-08-04_2224`
   (`failed=1`) while that calibration was taken. The calibration landed on those
   numbers and the residual it exposed was fixed the same day, so as of confirm
   run `2026-08-04_2323` (PASS, both probes at 0.000) `H9` meets `failed=0` as a
   MEASUREMENT and the two cells are permanent frame-regression guards. What
   survives from this note is the `skipped=0` point above - that half is still a
   fixture claim, not a derivation. `H9` documents the arc at length.
3. The fixture already exists and its route is known.

That is what let 13 of the 14 pin their tally WHOLE (`total=N passed=N failed=0
skipped=0`) from a source derivation rather than a guess before any of them had flown.
`H20-eva-spawn-position` was the exception - both its cells carry run-time
`InGameAssert.Skip` guards and one is undecidable from source - so it shipped with the
honest interim form instead of an invented number.

**ALL 15 NOW PIN WHOLE, every one off a MEASURED line.** The wave of 14 flew
2026-07-27 and `H20` was re-flown alone afterwards so its log would survive to be read
(`total=2 passed=2 failed=0 skipped=0`; the endpoint-overlap probe fired and the
walkback path executed). `H22` arrived later with the Basic/Advanced UI-mode feature
and flew on its own on 2026-07-28 (`total=3 passed=3 failed=0 skipped=0`, 53 s, under
its pre-rename id `H7-ui-complexity-mode`). One asymmetry survives and is worth
carrying: for 13 of the 15, `skipped=0` is ALSO derivable from the attributes plus a
reachable-Skip scan, so the pin can be re-derived after a source change. For `H20` it
is measured only, and a fixture change that moves the host's collider geometry can
legitimately make its walkback cell skip. Read that as a fixture question, not a
walkback regression. `H22` is measured only for the same kind of reason - all three
of its cells carry run-time Skip guards that only the fixture rules out.

| Spec | Category | Tests | Why it is worth a boot |
|---|---|---|---|
| `H8-spawn-rotation` | SpawnRotation | 10 | The two-rotation-convention contract `.claude/CLAUDE.md` singles out as the easiest thing here to get silently wrong, resolved against live Kerbin AND Mun transforms |
| `H7-trajectory-math` | TrajectoryMath | 8 | Sampling predicate + quaternion helpers against live Unity arithmetic, and `ShouldRecordPoint` against the density preset the running game loaded |
| `H9-incomplete-ballistic` | IncompleteBallistic | 12 | Scene-exit tail extrapolation through atmosphere / terrain / SOI, patched-conic snapshot integration, extrapolated-segment map line, and the three live-vessel frame-calibration probes (two measurement cells that took their reading and now PASS as regression guards, plus the recorder attitude round trip added with the fifth-frame-mismatch fix, see (c) above) |
| `H10-finalize-backfill` | FinalizeBackfill | 8 | Terminal-orbit backfill, including the four stale-cached-tuple cases that otherwise park a ghost on last flight's orbit, and no pre-burn segment taken as the end orbit |
| `H11-pipeline-anchor` | Pipeline-Anchor | 7 | Anchor epsilon vs recorded geometric offset across all seven anchor situations, through live body transforms |
| `H12-switch-segment` | SwitchSegment | 6 | The Map Switch-To arming gate - a Harmony prefix, so only a running game exercises it |
| `H13-ksp-api-smoke` | KSP | 6 | The FIXTURE CANARY: `ActiveVesselExists` passing is the one positive proof that the save took the Focusable/FLIGHT route every other spec here infers |
| `H14-corpus-data-health` | DataHealth | 4 | Body names, OrbitSegment bodies, PartLoader resolution and time ranges across all 272 injected recordings |
| `H15-corpus-ghost-visuals` | GhostVisuals | 9 | A ghost mesh built from every recording in the corpus, every part name resolved through the live PartLoader; since 2026-12-13 also ghost flag decals drawing the recorded flag; on the `multiplayer` branch also the unknown EVA part substitute, the material override, the race look parts against stock and the rival kerbals in each look |
| `H17-flight-integration` | FlightIntegration | 5 | Recorded lat/lon/alt vs `GetWorldSurfacePosition`, plus ParsekFlight and Harmony liveness, and the EVA construction pick-up scope patch and its live evidence read |
| `H18-pipeline-smoothing` | Pipeline-Smoothing | 4 | The live GameEvents subscription contract - a dropped `GameEvents.X.Add(...)` compiles, unit-tests green, and silently stops recording docks |
| `H16-corpus-spawn-health` | SpawnHealth | 3 | Stuck `SpawnAbandoned` and out-of-bounds `SpawnDeathCount` across the corpus (one of its three cells is inert here, stated in the spec) |
| `H19-recording-finalization` | RecordingFinalization | 3 | BackgroundRecorder finalization-cache apply: destroyed-tail trim, stable-cache Orbiting, crash-tail append |
| `H20-eva-spawn-position` | EvaSpawnPosition | 2 | The category the 2026-07-25 EVA decision deferred to a dedicated batch-only spec; runs from the crewed landed pod host |
| `H22-ui-complexity-mode` | UiComplexityMode | 4 | The LIVE `InputLockManager`, which headless xUnit structurally cannot reach: entering Basic must force-close every gated window AND leave no Parsek control lock held, or the player's mouse soft-locks for the rest of the scene session |
| `H23-tracking-station` | TrackingStation | 14 | The TRACKSTATION scene itself, unreachable by any driven run until R12. The TS scene host, the span-clock TS seam, the synthetic-ghost ProtoVessel lifecycle and Fly-strip, the ghost row click (no popup) and icon click (popup), and the map/TS render tracer's LIVE Vectrosity line truth. Note it breaks A1's shape: its `LoadGame` carries `scene = "trackstation"`, so it is the only spec here whose batch runs outside FLIGHT |

PHASE-4 WAVE 1 (2026-08-29) MOVED FOURTEEN CATEGORIES OUT OF B, and the split is
worth reading because only TEN of them landed in A. A category joins A when a lane
drives it WHOLE at that lane's boot - zero scene-skips - which is true of `ClawCouple`
(H42), `TerrainClearance` (H43), `StockUiOverlay` (H45), `MapView` (H47), `Ledger`
(H48), `TreeIntegrity` (H49), `GhostChains` (H50), `SaveLoad` (H51), `ReentryFx` (H52)
and `LogisticsGrapple` (H41, on the ISOLATED path). The other four are driven as
SLICES and STAY IN B on `Logistics`' precedent - "driven, partially, without meeting
bucket A1's whole-category admission shape": `GhostMap` (H44 takes the 9 TRACKSTATION-
eligible of 25), `Missions` (H54 takes the 7 FLIGHT-eligible of 13), `SceneAndPatch`
(H53 takes 4 of 7) and `Settings` (H46 takes 4 of 5). Each of those four leaves a
NAMED residue that needs a sibling lane at another scene, not a change to the lane
that exists.

ALL FOURTEEN FLEW ON 2026-08-28, every one PASS attempt 1 with zero failed cells, and
the MEASURED executed counts are now in the table's "Driven by" column. TWELVE LANES
EXECUTED EXACTLY WHAT THE DERIVATION SAID THEY WOULD. **TWO DID NOT, and the shortfalls
are the useful part of the wave:**

- **`SceneAndPatch` executed 2 of its derived 4** (H53). Both residual skips are
  DRIVER-STATE requirements rather than fixture ones, which is the distinction that
  makes them actionable: `GhostPidsNotLoadedAsPhysicsVessels` ("No ghost map PIDs -
  patch not exercised") needs playback armed so `ghostMapVesselPids` is non-empty, and
  `OutsiderActiveTreeParsesAndRoutesToLimboVesselSwitch_Bug266` ("No live active tree
  to use as a synth source") needs a `StartRecording` before the batch. NO HARVEST
  CLOSES EITHER - a save file cannot contain a LIVE tree. Both are left standing
  because closing them costs H53's `count = 274` corpus-integrity assertion, so they
  belong to a lane that trades that away deliberately.
- **`Missions` executed 3 of its derived 7** (H54), and its finding BOUNDS EVERY FUTURE
  `Missions` LANE. `RealSaveMissionInGameTests.cs` holds FOUR mission ARCHETYPES -
  re-aim, station rendezvous, joint landing+station arrival, off-Kerbin pad launch -
  and **any one real save is at most one or two of them.** `duna-one-recorded` is a
  single Kerbin->Duna re-aim mission, so it satisfied exactly the re-aim archetype and
  skipped the other three by construction. THE DERIVED "7 EXECUTABLE" IS THEREFORE AN
  ATTRIBUTE-LEVEL CEILING NO SINGLE-MISSION FIXTURE CAN REACH, and quoting it as a
  lane's target overstates what a `Missions` lane can do. The fourth skip is a separate
  and sharper lesson: **a fixture named by a skip string need not satisfy it.** The
  descent-handoff cell FOUND this save's 'Duna One' mission, walked it, rejected it for
  carrying no descent trigger (it is not a looped LANDING arrival), and named `s15` - an
  OPERATOR save that is not a committed harness fixture at all. Two saves shared the
  mission NAME the lane was chosen on while differing in the property the cell needed.
  Reading a guard string as a fixture spec is a hypothesis, not a derivation.

TWO SMALLER MEASURED CORRECTIONS, both against the slice framing above. `Settings`'
fifth cell is SCENE-FILTERED (`GhostMarkerProtoVesselsHaveHardenedPartTolerances` is
declared `Scene = TRACKSTATION`), not runtime-guarded, so its residue is scope rather
than debt; and `GhostMap`'s TS slice executed ALL NINE admitted cells with zero
run-time skips, so `skipped=16` is the pure attribute floor - see the audit correction
below, which the flight overturned.

THE WAVE ALSO CORRECTED ITS OWN COMMISSIONING AUDIT, which is the durable lesson.
That audit proposed nine of the thirteen ordinary lanes as "zero self-skips, pin
exactly". Re-deriving each against the source says FIVE can. The error was counting
guards rather than asking whether a guard can FIRE at the lane's own boot, and it went
BOTH ways: `ClawCouple` and `ReentryFx` have guarded bodies and still pin exactly (a
`PartLoader not ready` check cannot fire in a loaded FLIGHT scene; an atmosphere check
cannot fire on Kerbin), while `TerrainClearance`, `GhostMap` and `StockUiOverlay` were
proposed exact and are not. The `GhostMap` case is the sharpest: its
`MarkerDrawDecision_DispatchesOnLiveGate_NoGap` cell guards on an ACTIVE PAD VESSEL
that stages, which cannot exist at TRACKSTATION, so an exact pin at the attribute
floor would have red on a correct run. The rule the wave leaves behind is written into
`IngameBatchWiringGroupTests.INTERIM_PIN_IDS`: an exact pin is earned by an enumerated
reachability argument in the spec header, one line per guard, or it is not earned.

**AND THE FLIGHT OVERTURNED THE `GhostMap` HALF OF THAT CORRECTION** - the paragraph
above is left standing on purpose, because the way it was wrong is the lesson. H44
measured `skipped=16`, the attribute floor the audit proposed, and
`MarkerDrawDecision_DispatchesOnLiveGate_NoGap` PASSED at TRACKSTATION in 0.9 ms. The
source says why: that cell (`RuntimeTests.cs:10820`) carries NO GUARDS AT ALL - it
seeds three synthetic pids through testing hooks and asserts the pure
`ShouldDrawNonProtoMarkerForGhost` decision. The "active pad vessel" strings belong to
`FlightIntegrationTests` (`RuntimeTests.cs:3197` and `:10934`), a DIFFERENT class in
the same 10,000-line file, whose cells are FLIGHT-scoped and scene-skip here anyway.
So the re-derivation made the same class of error as the audit it was correcting, in
the opposite direction: **a guard read by grepping near a method NAME inherits its
neighbours' guards.** Attribute a guard to the method BODY that contains it - the
"source-derived guards use AST" house rule, arrived at from a third direction.
`TerrainClearance` and `StockUiOverlay` were correctly re-derived as inexact (and both
measured a split the attributes could not give); `GhostMap` was inexact for the wrong
reason, and only the flight could say so.

**A2 - the ISOLATED batch path (3 categories, 53 declarations, 5 specs).** `SceneExitMerge`,
wired as `H21-scene-exit-merge-isolated`, tier `nightly`, over `b2-lko-craft`. It
satisfies NONE of A1's three criteria as written, which is exactly why it needs
stating separately rather than being appended to the table above:

1. Its `Exec FLIGHT` is **0**, not `Decls`. Both declarations are
   `AllowBatchExecution = false`, so the ORDINARY filter skips both. The derivation
   its `skipped=0` floor rests on is `derive_batch_tally(..., isolated=True)`, which
   models `PrepareBatchExecutionIncludingFlightRestore` and yields 2.
2. Both members DO carry reachable `InGameAssert.Skip` guards - seven in-body
   (active vessel present, non-EVA, `situation == PRELAUNCH`, not already recording,
   no existing pending tree, `FlightInputHandler.state`, merge-dialog reflection
   handles) plus two more reachable through `WaitForRecordingToLeavePrelaunch` /
   `WaitForRecordingToClearPad`. So `skipped=0` is a FIXTURE claim here, not an
   attribute claim, and the first live run is what settles it.
3. The fixture is deliberately NOT `gloops-airshow`. That save's active vessel is a
   1-part `mk1-capsule` with zero `ModuleEngines`; both tests stage and then wait to
   leave PRELAUNCH and clear 80 m, so on it they would both self-skip and print
   `total=2 passed=0 failed=0 skipped=2` - numerically identical to the
   non-isolated failure the spec exists to rule out. `b2-lko-craft` carries a
   73-part stock launcher (8 engines, PRELAUNCH) that 11 committed flight specs
   already fly.

`Logistics` JOINED A2 ON 2026-08-28, wired as `H38-logistics-isolated`, tier
`operator`, over the purpose-built `logi-cargo-pad`. It is a DIFFERENT SHAPE from H21
on two of the three counts above, and both are worth stating because the next isolated
spec will look more like H38 than like H21:

1. Its `Exec FLIGHT` is **8**, not 0. `Logistics` is only PARTLY batch-disabled - 38 of
   its 47 declarations are `AllowBatchExecution = false`, one more is scene-ineligible
   at FLIGHT, and the remaining 8 are batch-eligible on the ORDINARY path (exactly
   H35's slice). So the isolated arg earns its place by admitting 46 where the ordinary
   filter admits 8: STRICTLY MORE, rather than being the only way to run anything, and
   the id is declared in `IsolatedBatchWiringGroupTests.PARTLY_BATCH_DISABLED_IDS`
   alongside `R7a`. TWO CONSEQUENCES FOLLOW, both easy to get wrong. The baseline-slot
   literal is **38** - neither the category total nor the admitted count - because the
   runner logs `ordered.Count(t => t.RestoreBatchFlightBaselineAfterExecution)` over the
   ADMITTED batch. And the tally's open interim form has to be a floor ABOVE the
   ordinary path's executable ceiling: the usual `passed=[1-9][0-9]*` would accept
   `passed=8`, the exact line a run that silently lost the isolated arg prints, so the
   spec pins `passed=(?:9|[1-9][0-9]+)` and a group cell sweeps the whole 0..8 range to
   prove the rejection.
2. It is a READING RUN and has not flown, so its split is deliberately unpinned and the
   id sits in `IsolatedBatchWiringGroupTests.INTERIM_PIN_IDS` - the same convention the
   ordinary H-series group uses for a pre-measurement member. The obligation that
   carries: the first flight measures the split, the pin is replaced whole, a
   `MEASURED_SKIPPED` entry is added if the run-time guards push `skipped` above the
   attribute floor of 1, and the id leaves the set, in the same commit.

The FIXTURE point is the same as H21's, and it is the whole reason this lane needed a
forge before it could need a spec. `Logistics` self-skips on five preconditions that no
stock craft and no prior committed fixture meets at once (listed under B4 below);
`FORGE-logi-pad` stamped `logi-cargo-pad` to meet all five in a six-part rig. Note that
the group's static fixture predicate - PRELAUNCH plus at least one `ModuleEngines` on
the ACTIVE vessel - is a FLOOR that catches the H21 failure mode only; it says nothing
about the other four, which is why the spec's own fixture block enumerates them.

`Logistics` THEN GAINED TWO MORE ISOLATED SPECS ON 2026-08-28, and the reason is the
one A2 exists to make legible: an isolated batch's split is a FIXTURE property, so the
same 46 admitted cells measure a different thing on a different host.
`H39-logistics-isolated-bdock` boots `bdock-recorded` and
`H40-logistics-isolated-depot-route` boots `depot-route-recorded` - both RECORDED hosts,
where H38's is a purpose-built pad rig with an EMPTY store. All 39 of H38's passes were
therefore claims about a store with zero trees; these two re-run the identical
population where committed trees, dock windows and (H40 only) a live Active route exist.
BOTH FLEW THREE TIMES THE SAME DAY, the third census of each PASS attempt 1, and both
are now pinned whole (`47/34/0/13` and `47/35/0/12`) with their recordings counts pinned
EXACTLY (21 / 22); `INTERIM_PIN_IDS` is back to empty. The pair's SECOND censuses are
what found the tree-deletion data loss - see the executed-count paragraph above and the
status doc's H39+H40 section.

THE PRE-FLIGHT DERIVATION IS THE INTERESTING PART, because it REFUTED half the reason
they were commissioned and did so before either flew. H38's skip roster named five of its
seven run-time skips as one debt - a missing RECORDED subject - and named
`bdock-recorded` as the answer. Reading the predicates against the committed bytes says
the corpus pays TWO and **structurally cannot pay three**: all three `RouteProof_*` cells
are pure walks over committed windows and **none reads `FlightGlobals.ActiveVessel`**, so
which vessel a host makes active is irrelevant to them; the entire committed corpus holds
exactly TWO `ROUTE_CONNECTION_WINDOWS` nodes; and BOTH sit on the INITIATOR branch with
the SAME pid 3620499050, because `persistentId` is craft-baked and two `Kerbal X`
descendants therefore dock into their own pid. The target cell's predicate is the strict
complement, and the cross-tree cell short-circuits on the initiator case before its
committed-partner walk. `RouteOriginProof_StartedDockedToNonKsc_ProducerLandsProof` is
the same story from the other side: `grep -c ROUTE_ORIGIN_PROOF` reads 0 on both
fixtures. SO THE RESIDUE IS A HARVEST REQUIREMENT, NOT A LANE REQUIREMENT - closing those
three needs a recorded dock between craft with DIFFERENT baked pids, and a mission that
starts docked to a non-PRELAUNCH partner. This is exactly the "wiring them now produces
green-looking specs that execute nothing" hazard bucket B4 warns about, caught one layer
earlier than usual: at authoring time, by reading the predicate, rather than on a flight.

THE FIXTURE PREDICATE WAS GENERALISED FOR THEM, and it is the third GENERALISED-BY move
in that class. It required a PRELAUNCH active vessel with at least one `ModuleEngines` -
which is the STAGING requirement, written when `SceneExitMerge` was the only member. Both
new hosts are ORBITING. `Logistics` never stages: a grep for `ActivateNextStage`,
`Situations.PRELAUNCH`, `WaitForRecordingToLeavePrelaunch` and
`ClassifyLaunchWaitTimeout` across all 18 Logistics test files plus their shared helper
returns ONE hit, and it is a comment about a RECORDED `startSituation`. The check is now
a per-category capability table (fail-closed, no default), with `Logistics` held to what
`UnloadedFuelVesselFixture`'s own failure path names - a snapshottable active vessel
carrying LiquidFuel with positive capacity, or it returns
`reason = no-liquidfuel-resource` and every unloaded-depot cell skips. That is the exact
Logistics analogue of H21's engineless host, and a new positive control runs `staging`
over a recorded host and requires REJECTION so the PRELAUNCH check cannot be deleted to
make these lanes pass.

SIX MORE CATEGORIES JOINED A2 ON 2026-09-06, from the R6 isolated wave: `MergeDialog`
(H63), `RevertFlow` (H64), `QuickloadResume` (H65), `PlaybackControl` (H66),
`AutoMergeCommit` (H67) and, on its second flight over the derived `coalescer-pad`
host, `Coalescer` (H62) - each PASS on attempt 1, each driving its category WHOLE
with zero skips and each pinned whole in the same commit. Four are
H21's shape (wholly batch-disabled, ordinary ceiling 0); `QuickloadResume` is H38's
(ordinary 1, isolated 3) and is declared in `PARTLY_BATCH_DISABLED_IDS`. The sixth
member of that wave to fly, `AutoRecord` (H61), executed 5 of its 10 and stays in
bucket B as a SLICE on `Logistics`' precedent, so it is NOT an A2 member.
THE PARENTHETICAL IN THIS HEADING IS A HAND COUNT AND HAS NOT BEEN RE-DERIVED ACROSS
SEVERAL WAVES - it predates `Rewind` (R7a), `RouteEscrowContention` (H60) and
`RouteStartDockedOrigin` (H57) joining, and it still counts `Logistics`, which the
table buckets B. Read the table, per this doc's own rule; re-deriving A2 needs an
ordinary-vs-isolated marker the table does not carry, so it is left as a named debt
rather than replaced with a guess.

| Spec | Category | Tests | Why it is worth a boot |
|---|---|---|---|
| `H21-scene-exit-merge-isolated` | SceneExitMerge | 2 | The R5 shakedown, and the D1 `commit-scene-exit` / `discard-rollback` cells no other mechanism produces: a real recording, a real launch, a real stock save-and-exit out of FLIGHT, and both branches of the pre-transition merge dialog |
| `H38-logistics-isolated` | Logistics | 47 declared, 46 admitted, 38 of them restore-flagged | The 38 restore-after-run `Logistics` declarations no unattended path could execute before it: unloaded-depot origin debit, pickup, loaded and multi-module cargo delivery, harvest capture, multi-stop and multi-origin escrow, round-trip pairing. FLOWN 2026-08-28: reading run 1 found 1 product + 2 test defects (the D4 harvest rails funnel, fixed at `f98d5477a`), run 2 PASS attempt 1 measured `total=47 passed=39 failed=0 skipped=8`, now pinned WHOLE with two targeted cell tokens; confirm runs pending |
| `H39-logistics-isolated-bdock` | Logistics | 47 declared, 46 admitted | The same 46 cells over `bdock-recorded` - the FIRST time the restore-flagged Logistics declarations run against a non-empty recording store (two committed trees, 19 recordings, one dock window). Pays two of H38's five missing-recorded-subject skips, and is the fixture-axis negative control on H38: the census delta says which of its 39 passes were RIG properties rather than universal ones - measured, 5 of them. FLOWN 3x 2026-08-28, pinned whole `47/34/0/13` with count 21; its census-2 recordings-floor red is half of how the tree-deletion data loss was found |
| `H40-logistics-isolated-depot-route` | Logistics | 47 declared, 46 admitted | The same 46 cells over `depot-route-recorded`, the suite's ONLY committed Active GhostDriving route (four `SOURCE_REF` rows carrying `routeProofHash`, a Dock and an Undock branch point, 22 recordings). The axis it adds is ROUTE-PRESENT vs ROUTE-ABSENT: every route-reading cell in the category has until now executed only against state a test forged in-body. Carries the `RevalidateSources ... routes=1 transitioned=0` anti-vacuity token, tightened to `reason=OnLoad` by the census (the authored wildcard also matched on the route-less host). FLOWN 3x 2026-08-28, pinned whole `47/35/0/12` with count 22. It adds ZERO distinct declarations over `H38 ∪ H39` - its value is the execution context plus the nine-cell destination-headroom test-defect family its census 1 exposed against a 720/720 tank |
| `H73-logistics-isolated-career` | Logistics | 47 declared, 46 admitted | The same 46 cells over `logi-cargo-career`, H38's pad rig byte for byte in a CAREER save: the only Logistics host with a `Funding` singleton, so `RouteRewindRedeliveryInGameTest`'s funds-flat assertion runs instead of logging its Sandbox skip (required: its `funds unchanged net=` line; forbidden: the skip line). LIVE-PROVEN 2026-10-21, `2026-10-21_1739` PASS attempt 1: 39 passed / 0 failed / 8 skipped (H38's split and roster), `funds unchanged net=0`; tally pinned whole. The fixture gained three research nodes afterwards, so one confirming flight is owed. |
| `H76-logistics-isolated-depot-route-career` | Logistics | 47 declared, 46 admitted | H40's batch over `depot-route-recorded-career`, H40's host converted to CAREER by `harness/tools/build_route_career.py` (vessels, ParsekScenario and sidecars byte-identical): the redelivery cell's funds-flat assertion on the only committed Active route (required: its `funds unchanged net=` line, `Built route id=.* mode=CAREER`, the two career seed lines; forbidden: the Sandbox skip line). LIVE-PROVEN 2026-10-21, `2026-10-21_2019` PASS attempt 1: 35 passed / 0 failed / 12 skipped (H40's split and roster), `funds unchanged net=0`; tally pinned whole. |
| `H78-logistics-isolated-bdock-career` | Logistics | 47 declared, 46 admitted | H39's batch over `bdock-recorded-career`, H39's host converted to CAREER by the same builder, with H76's career tokens. LIVE-PROVEN 2026-10-21, `2026-10-21_2022` PASS attempt 1: 34 passed / 0 failed / 13 skipped (H39's split and roster), `funds unchanged net=0`; tally pinned whole. |

**A3 - the MULTI-CATEGORY batch path (38 categories, 6 specs), opened 2026-09-07.**
Neither of A1's derivation nor A2's isolated arg: these categories are admitted
because ONE boot drove each of them WHOLE, alongside three dozen siblings, through
the seam's comma-list `RunTests` selector. `LT-1-long-tail-flight` contributes 24
(`Bug289`, `DisabledHoverEcho`, `FinalizeLimbo`, `Flight`, `ForwardRender`,
`IdentityLoss`, `PartEventTiming`, the four small `Pipeline-*`, `RecordingStore`,
`RenderComposition`, `ResourceManifest`, `RevertVesselStrip`, `RewindSaves`,
`SpawnCollision`, `SpawnTerminalOrbit`, `StockWarpLimits`, `TerminalOrbit`,
`TestRunner`, `Unity`, `Watch`) and `LT-2-long-tail-spacecenter` contributes 4
(`Optimizer`, `Recording`, `ResourceReconciliation`, `WarpToTime`). THREE MORE JOINED
2026-09-07 on the second wave's first flights, all green on attempt 1:
`LT-3-long-tail-career-flight` contributes `Contracts` (run `2026-09-07_2035`) and
`LT-4-long-tail-route-flight` contributes `RouteLiveAnchor` and `Structure` (run
`2026-09-07_2036`). `LT-5-long-tail-playback-flight` flew green the same day (run
`2026-09-07_2037`) and contributes NOTHING to A3: both its constituents are slices,
which is what the rule below is for.

TWO MORE JOINED 2026-09-08, both from categories that had been driven NOWHERE and were
recorded in B5 as bounds rather than as work: `DisabledHoverEcho` (LT-1's 31st
constituent, 1 of 1) and `CrewReservationLive` (LT-4's fourth, 2 of 2), each pinned
whole and each flown on runs `2026-09-08_1038` (H71) and `2026-09-08_1039` (H45), both PASS attempt 1. Neither cost a fixture: the first moved
the OS pointer from inside the test process, the second asked a RECORDED store the
census had never asked. LT-1 now contributes 25 and LT-4 three.

SIX MORE JOINED 2026-11-16 (test gap audit B11), the first two lanes to contribute since:
`LT-5-long-tail-playback-flight` contributes `ChainTipBlockedGhost` (2 of 2),
`DeployedScienceGhost` (1 of 1), `GhostReapplyFrame` (1 of 1), `JointBreakCheckCoroutine`
(3 of 3) and `TreeRestoreCoroutine` (3 of 3), reading run `2026-11-16_2036` (PASS attempt 1,
122 s, aggregate `total=33 passed=15 failed=0 skipped=18 category=multi:7`; its two older
constituents are still the slices below), and `AH-1-auto-hire-reserved-applicant` contributes
`FreeTechUnlock` (1 of 1), reading run `2026-11-16_2038` (PASS attempt 1, 45 s, aggregate
`total=2 passed=2 failed=0 skipped=0 category=multi:2`; `AutoHireReservation` reached A on
A1's path as a single-category lane in 2026-09 and is not counted here). Each was appended to
an existing host, interim-pinned, and pinned whole off the first run.

ONE MOVED 2026-11-29: `Watch` left LT-1 for `CN-2-ghost-commnet-live-probe`, which became a
multi-category lane (`GhostCommNetLive,Watch`). The category's new third cell (the map focus
restore while watching, todo WATCH-MAP-FOCUS-GHOST-LOOKUP) needs a live orbiting ghost near the
active vessel holding a ghost map vessel, which CN-2's preset has and LT-1's corpus does not.
CN-2's Watch line is pinned whole off its first flight there, `2026-11-29_1344` (PASS, 3 of 3);
LT-1 now batches 29 constituents.

THE ADMISSION SHAPE IS THE SAME ONE A1 AND A2 USE, applied per constituent rather
than per spec: the lane pinned that category's whole `BATCH_COMPLETE` line off a
measured census, and the lane drove the category WHOLE at its own boot with zero
skips. The nine constituents that executed a SLICE stay in bucket **B** on
`Logistics`' standing precedent, with their residue named in the table row -
`BackgroundSeeder`, `GhostLifecycle`, `GhostMapOrbits`, `MissionPhasing`, `Spawner`,
`Structure`, `SwitchIntentPatch`, `TestCommands` and `TestRunnerIsolation`. THREE OF
THE NINE MOVED LANE (2026-09-07, the second census): `GhostLifecycle` to
LT-5, `Structure` to LT-4 and `TestCommands` to LT-3, each to a host that feeds the
cells LT-1's host starved. A slice that is a HOST property rather than a category
property belongs on the lane whose fixture pays it, and moving it costs LT-1 nothing
but a re-pin. THE MOVE PAID FOR ONE OF THE THREE AND THE RULE SAYS SO: on the new
lanes' first flights `Structure` came in WHOLE at 2 of 2 and promoted to A3, while
`GhostLifecycle` (4 of 17) and `TestCommands` (2 of 4) are still slices and stay in
**B** - a better host is not the same thing as a sufficient one.

WHAT A WHOLE-TALLY PIN OVER A CONSTITUENT DOES NOT BUY, stated because 33 pins in one
spec look like a lot of coverage: the pin asserts that the category's cells RAN and
that none failed. It asserts nothing about which product behaviour they proved, which
is why both lanes claim only D14 environment values and leave every behaviour cell to
the lane that drives the behaviour. The per-category rows above say what each covers.

| Spec | Scene | Constituents | Measured aggregate |
|---|---|---|---|
| `LT-1-long-tail-flight` | FLIGHT (`gloops-airshow` + `all-synthetic`, 274 pinned) | 29 since 2026-11-29 (`Watch` moved to CN-2; was 31, was 30, was 33) | `total=58 passed=51 failed=0 skipped=7 category=multi:31`, run `2026-09-08_1041` - `DisabledHoverEcho` added 2026-09-08 once its cell could park the OS pointer itself (1 of 1, census CEN-12 `2026-09-08_1035`). The 30-constituent pin `total=57 passed=50 failed=0 skipped=7 category=multi:30` (run `2026-09-07_2030`, 292 s) and the 33-constituent one `total=80 passed=54 failed=0 skipped=26 category=multi:33` (run `2026-09-07_1511`, 297 s) are both SUPERSEDED: `GhostLifecycle`, `Structure` and `TestCommands` moved to LT-5 / LT-4 / LT-3, which is where their cells' inputs are |
| `LT-2-long-tail-spacecenter` | SPACECENTER (`fresh-sandbox`, nothing injected) | 7 (was 6) | `total=10 passed=7 failed=0 skipped=3 category=multi:6`, run `2026-09-07_1516`, 46 s - the 6-constituent pin. `SceneAndPatch` appended 2026-09-10; the 7-constituent aggregate `total=17 passed=10 failed=0 skipped=7 category=multi:7` is pinned whole off reading `2026-09-10_1734` and re-read by armed re-flight `2026-09-10_1957` |
| `LT-3-long-tail-career-flight` | FLIGHT (`career-earned-pad`, nothing injected, 2 recordings pinned) | 2 | `total=6 passed=4 failed=0 skipped=2 category=multi:2`, run `2026-09-07_2035`, 64 s (PASS attempt 1; predicted by census CEN-1, run `2026-09-07_2007`) |
| `LT-4-long-tail-route-flight` | FLIGHT (`depot-route-recorded` + H40's StopRecording / DiscardTree kill pair, 22 recordings pinned) | 5 since 2026-12-23 (`LoopTailTurn` added, pin `total=20 passed=9 failed=0 skipped=11 category=multi:5`, flown green `2026-12-23_0332`; was 4, was 3) | `total=18 passed=7 failed=0 skipped=11 category=multi:4`, run `2026-09-08_1040` - `CrewReservationLive` added 2026-09-08 (2 of 2, census CEN-9 `2026-09-08_1029`). The 3-constituent pin `total=16 passed=5 failed=0 skipped=11 category=multi:3` (run `2026-09-07_2036`, 56 s; predicted by census CEN-4, run `2026-09-07_2010`) is SUPERSEDED |
| `LT-5-long-tail-playback-flight` | FLIGHT (`gloops-airshow` + `part-showcase`, 243 pinned, TimeJump to UT 55) | 7 (was 2) | `total=23 passed=5 failed=0 skipped=18 category=multi:2`, run `2026-09-07_2037`, 72 s (PASS attempt 1; predicted by census CEN-3, run `2026-09-07_2008`) - the 2-constituent pin, SUPERSEDED. Five FLIGHT categories appended 2026-11-16 (test gap audit B11: `ChainTipBlockedGhost`, `DeployedScienceGhost`, `GhostReapplyFrame`, `JointBreakCheckCoroutine`, `TreeRestoreCoroutine`); the 7-constituent aggregate `total=33 passed=15 failed=0 skipped=18 category=multi:7` is pinned whole off reading run `2026-11-16_2036` (PASS attempt 1, 122 s) |
| `CN-2-ghost-commnet-live-probe` | FLIGHT (`duna-park-probe` + `ghost-commnet-live`, 3 pinned, WarpToUT into the occlusion window) | 2 (was 1) | single-category until 2026-11-29 (`GhostCommNetLive` `total=3 passed=3`, reading run `2026-09-26_2030`, pinned whole); `Watch` moved in from LT-1 on 2026-11-29, first flown here `2026-11-29_1344` PASS attempt 1: the Watch line `total=3 passed=3` and the aggregate `total=6 passed=6 ... category=multi:2` pinned whole |
| `RACE-8-export-self-heal-offline` | SPACECENTER (a race save it makes from `fresh-career`, with one committed flight) | 1 | `RaceExchange`, LIVE-PROVEN `2026-12-24_0309`: `total=5 passed=5 failed=0 skipped=0`, pinned whole (multiplayer T-25, 2026-12-24) |
| `RACE-9-sc-batch` | SPACECENTER (a race save it makes from `fresh-career`, at slot 1) | 5 | LIVE-PROVEN with twenty cells, `2026-12-23_1006`, PASS attempt 1, 51 s (19 passed, 1 skipped); with twenty-one `2026-12-23_1931` (20 passed, 1 skipped); since then one cell more (R3E-24), not flown: predicted now `total=22 passed=21 failed=0 skipped=1 category=multi:5`, the split of `RaceExchange` and of the sum interim, the four other lines pinned whole (multiplayer T-29, 2026-12-23) |
| `RACE-62-planet-mod-game` | SPACECENTER (a race save it joins on `modded-planets`, at slot 1) | 2 (`RaceSites`, `SpaceRace`) | multiplayer R7-17, LIVE-PROVEN `2026-12-30_1202`: `total=4 passed=4` and `total=2 passed=1 skipped=1`, both pinned whole; the ladder cell skips because ProbesBeforeCrew changes stock's payments |
| `RACE-23-rival-cells-pad` | FLIGHT (`gloops-airshow-career` + `all-synthetic`, a career on the pad) | 2 (`RaceRivalLane`, `RaceRivalIsolation`) | LIVE-PROVEN (`2026-12-23_1743`): `total=23 passed=21 failed=0 skipped=2 category=multi:2` (multiplayer T-35, 2026-12-23) |
| `PRB-1-probes-released-one-by-one` | FLIGHT (`satellite-carrier-lko`, four probes released, the save loaded again) | 3 (`LeafVesselPlacement`, `LadderGhost`, `ForeignAnchor`) | `2026-12-27_0619`, 175 s: each constituent `total=1 passed=1 failed=0 skipped=0`, pinned whole |
| `ESC-1-esc-closes-windows` | FLIGHT (`gloops-airshow`) | 2 (was 1) | single-category until 2026-12-27 (`EscClose` `total=7 passed=7`, flown 2026-12-22, pinned whole); `MainWindow` added 2026-12-27; `2026-12-27_1418`: `total=1 passed=1` and `total=7 passed=7`, both pinned whole |
| `PP-136-rescaled-pad-flag-commit` | FLIGHT (`gloops-airshow` on `modded-rescale`) | 2 (`SystemBodies`, `TerrainClearance`) | LIVE-PROVEN `2026-12-28_1931`: `total=1 passed=1` and `total=7 passed=7`, both pinned whole |
| `AH-1-auto-hire-reserved-applicant` | SPACECENTER (`fresh-career`, nothing injected) | 2 (was 1) | single-category until 2026-11-16 (`AutoHireReservation` `total=1 passed=1`, run `2026-09-27_1341`, 54 s); `FreeTechUnlock` appended 2026-11-16 (test gap audit B11); the 2-constituent aggregate `total=2 passed=2 failed=0 skipped=0 category=multi:2` is pinned whole off reading run `2026-11-16_2038` (PASS attempt 1, 45 s; `GuiMock` was appended and removed the same day) |
| `CRM-1-crew-manifest-kerbal-holds` | FLIGHT (`lab-pad-career` on `modded-parts`, nothing injected) | 2 | LIVE-PROVEN 2026-12-29 (run 2026-12-29_0858 PASS): `total=2 passed=2 failed=0 skipped=0 category=multi:2`, pinned whole (`FreeIvaSeat`, `CrewManifest`, one cell each) |

THE LAST THREE ROWS BECAME A3 MEMBERS ON 2026-09-07, when all three lanes flew and
passed on attempt 1 (`2026-09-07_2035` / `_2036` / `_2037`, 64 / 56 / 72 s), every
per-constituent `BATCH_COMPLETE` line matching verbatim and every verifier PASS or
REPORT. The promotion rule the R6 wave wrote - the tally is pinned whole AND the lane
drove the category whole at its own boot - fires for the three categories those lanes
drive WHOLE: `Contracts` (2 of 2, LT-3), `RouteLiveAnchor` (1 of 1, LT-4) and
`Structure` (2 of 2, LT-4), so the parenthetical in this heading moved from 28 / 2 to
31 / 4, and to 33 / 4 on 2026-09-08 when `DisabledHoverEcho` (LT-1) and
`CrewReservationLive` (LT-4) joined at 1 of 1 and 2 of 2. It does NOT fire for the four slices the same flights drove - `TestCommands`
(2 of 4), `Missions` (2 of 13), `PartEventFX` (1 of 6) and `GhostLifecycle`
(4 of 17) - which stay in **B** with their residue named in the table rows, on
`Logistics`' standing precedent. The aggregates above are also what LT-1's re-pin has
to be read against, and LT-1 flew its own 30-constituent pin green the same evening
(`2026-09-07_2030`, 292 s).

### Bucket B - wireable, but needs something first (31 categories, 291 declarations)

Not one list but seven reasons, and the reason is what decides whether it is worth
doing. (Seven since 2026-09-10, when the GUI-tree dump spike added B7; B7 is RETIRED as of
2026-09-11 - its one category promoted to A on the reading run - and is kept for its
reasoning rather than its contents, the way bucket C's two sub-reasons are.)

**B1 - needs a corpus or fixture extension.** The FUTURE recommendation in
`todo-and-known-bugs.md` was to wire `EvaSpawnPosition` AND `CrewReservationLive`
over the injected corpus. Half of it shipped; the other half cannot, and the reason
is structural rather than a matter of effort. Both `CrewReservationLive` cells
short-circuit on `spawnedCount == 0`, and the injected corpus contains no recording
with a non-zero `SpawnedVesselPersistentId`. Driving it would emit exactly
`total=2 passed=0 failed=0 skipped=2` - the vacuous line the anti-vacuity gate exists
to reject.

THE INVARIANT THAT MAKES THAT TRUE IS NOT THE ONE THIS DOC FIRST NAMED, and the
correction matters because the wrong one is an active trap. The first draft credited
`SyntheticRecordingTests.CleanSaveStart` -> `RemoveSpawnedPidLines` with stripping
every `spawnedPid = ` line "by construction". That helper runs BEFORE the corpus
writer injects, so it can only ever clean pre-existing save content - and it does not
run on the harness path at all, because `run.py` invokes `inject-recordings.ps1`
without `-CleanStart`, leaving `PARSEK_INJECT_CLEAN_START=0` and the whole block
skipped. The real invariants are (1) `RecordingBuilder.WithSpawnedPid` has ZERO
callers, so every synthetic recording serializes `spawnedPid == 0` and the key is
never emitted, and (2) `AddRealCareerRecordings` injects `RECORDING_TREE` nodes only,
so the single `spawnedPid` that does exist in the frozen career fixture
(`Source/Parsek.Tests/Fixtures/DefaultCareer/persistent.sfs`) sits in a standalone
`RECORDING` node that is never injected. Both are one edit away from ceasing to hold,
which is exactly why the mechanism has to be stated correctly.

DO NOT "make the stated mechanism real" by adding `-CleanStart` to the harness
inject. `CleanSaveStart` also runs `RemoveVesselBlocksFromFlightState` and
`ResetActiveVessel`, producing `activeVessel = -1` with zero `VESSEL` nodes;
`DecideLoadRoute` would then return `NoVesselSpaceCenter`, the batch would run at
SPACECENTER, and all four corpus-backed specs plus every FLIGHT-scoped member would
red on `scene=FLIGHT`. The doc's original wording pointed at the one switch that
breaks the group.

Unlocking `CrewReservationLive` means teaching the corpus writer to author
spawned-endpoint recordings, which also makes `SpawnHealth`'s third cell
(`SpawnedPidConsistency`, wired but inert for the same reason) meaningful. That is a
C# fixture change, not a spec change, and it is the highest-value item in this
bucket because it unblocks three cells across two categories at once.

**RE-MEASURED 2026-09-07 ON THREE MORE HOSTS, and the reading is that no fixture
choice will close it.** The second census ran the category over the
`career-earned-pad` FLIGHT career (CEN-1), the playing `part-showcase` corpus (CEN-3)
and the vessel-less `career-earned-ksc` Space Center (CEN-2), and read 0 of 2 on all
three. Those hosts differ in scene, in game mode, in store contents and in whether
ghosts are playing; what none of them has is a recording carrying a non-zero
`SpawnedVesselPersistentId`, which is the one thing both cells short-circuit on. The
census therefore does for this category what a fixture sweep does: it converts "we
have not found a host" into "the state is not in the committed bytes at all".

**THAT LAST SENTENCE WAS WRONG, AND IT IS THE MOST INSTRUCTIVE ERROR IN THIS
DOCUMENT.** The state IS in the committed bytes: `depot-route-recorded` carries three
committed recordings whose `SpawnedVesselPersistentId` is non-zero and survives the
load-time spawn reconcile, and `bdock-recorded` carries the same shape. Both are
RECORDED fixtures - harvested from a real flight in which Parsek spawned a vessel -
and every one of the five hosts the two censuses asked was an INJECTED corpus or a
career. The sweep was over one population and the conclusion was written over all of
them. `CrewReservationLive` joined `LT-4-long-tail-route-flight` on 2026-09-08 and
executes 2 of 2 (census CEN-9, run `2026-09-08_1029`; CEN-10 `_1030` read the same on
`bdock-recorded`), so the category is bucket **A** and this B1 note now covers only
its other half. THAT HALF STANDS UNCHANGED: `RecordingBuilder.WithSpawnedPid` still
has zero callers, every SYNTHETIC recording still serializes `spawnedPid == 0`, and
`SpawnHealth`'s third cell (`SpawnedPidConsistency`) is still inert on every
corpus-backed lane - which is now the whole of what the corpus-writer item buys, and
it is worth less than it was when it was credited with two categories.

**B2 - CLOSED 2026-08-04 BY R14, and this note lagged it by a month.**
`ReStockCompat` (9) and `WaterfallCompat` (8) are batch-eligible and substantial, but
every cell gates on the mod being installed, so on `stock-minimal` all 17 would skip.
That was the whole blocker, and R14 removed it: the second provisioned instance
`automation/modded-compat` shipped on 2026-08-04 and `MC-1-waterfall-compat` /
`MC-2-restock-compat` both flew PASS on attempt 1 the same day, 15 of the 17 members
executing. The 2 remaining skips are the by-design inverse gates
(`WaterfallGateClosedOnStockInstall` and `ReStockAloneNormalScanNonEmpty`), each
closed by the other mod's presence on that profile, and both tallies are pinned WHOLE.

WHAT WAS STALE, corrected 2026-09-06: the table's Driven-by cells for both categories
still read `-`, and so did this note, so anyone planning the next wave would have
counted 17 declarations as undriven work that had been done for a month. The rows now
name their specs. The categories stay in bucket **B** by the rule the bucket column
follows - it tracks the STOCK-MINIMAL batch story, and these two are driven on a
DIFFERENT instance profile. `WaterfallCompat` in particular is where the pristine-FX
fallback lives; both runs are detailed in `docs/dev/autotest-status.md`,
"Modded-compat instance (D17), R14".

**B3 - reachable only at SPACECENTER, and thin.** `Ledger` (4), `StockUiOverlay` (11),
`ResourceTopBar` (2), `Optimizer` (2), `Recording` (1),
`ResourceReconciliation` (1), `WarpToTime` (1). `StrategyLifecycle` LEFT this bucket
2026-08-18: the strategy-currency-conversion lane gave it a third declaration with a
real subject and a driver (`L3-strategy-currency-conversion`, on the same
`fresh-career` fixture this bucket names), which is what "revisiting as a group"
looks like for one category at a time. The vessel-less fixture the rest need
already exists (`fresh-career` / `fresh-sandbox`, as `B10` / `L1` / `M2` use), so the
fixture is not the blocker - the yield is. Every one of them is either a single test
or heavily self-skip-guarded (`StockUiOverlay` has a self-skip in all 9 members,
`Ledger` in all 4), so a boot each buys very little. ~~Worth revisiting as a group if
a multi-category batch contract is ever designed; not worth eight boots now.~~

**REVISITED AS A GROUP 2026-09-07, WHICH IS EXACTLY WHAT THAT SENTENCE ASKED FOR.**
`LT-2-long-tail-spacecenter` takes four of the seven in ONE boot (`Optimizer` 2,
`Recording` 1, `ResourceReconciliation` 1, `WarpToTime` 1, all whole, 46 s), and
`Ledger` (H48) and `StockUiOverlay` (H45) had already been driven by the Phase-4
wave. `ResourceTopBar` is the one left, and its blocker is not the yield after all:
its cells are career-only and the currency bar is hidden in the sandbox host LT-2
boots, so it wants a `fresh-career` sibling lane rather than a boot of its own. The
prediction that the group would be cheap once a multi-category contract existed held
exactly: seven boots became one, and the residue is a fixture question.

**THAT LAST ONE CLOSED 2026-09-07 BY `H71-resource-topbar-ksc`, and the fixture
question had a sharper answer than "a `fresh-career` sibling".** `fresh-career` and
`strategy-career` are vessel-less and boot to the Space Center but carry no CONTRACT
nodes, and every EARNED career (`career-earned-pad`, `career-contract-pad`,
`career-science-pad`) carries a pad craft that routes `LoadGame` to FLIGHT, where the
currency widgets do not exist. The host that satisfies both halves was DERIVED rather
than flown: `harness/tools/build_career_earned_ksc.py` copies the xUnit fixture
`Source/Parsek.Tests/Fixtures/C2CareerPostFix/` - vessel-less, an earned ledger, two
committed recordings, nine `Offered` contracts - applying only the two hygiene edits
its pad sibling's builder applies (strip the `rewindSave` hints, do not copy
`Parsek/Saves/`), and `harness/lib/test_career_earned_ksc.py` gates the result byte
for byte. H71 measured 1 of 2 on it. ~~THE CATEGORY STAYS IN **B** as a slice: its
second cell, `TopBarReflectsLedgerAfterRecalc`, skips because on an earned career the
ledger reconstruction runs ABOVE the live pools and the drawdown guard uplift-clamps
the funds / science patch, so the bar cannot be asserted against a clamped patch -
a PRODUCT property of an earned career, not a host shortfall, and it is recorded in
B5 as residue rather than as a lane to author.~~

**PROMOTED TO A ON 2026-09-08 AT 2 OF 2, and the residue turned out to be a test that
had declined to assert its own subject.** "A product property of an earned career" was
the right diagnosis and the wrong conclusion. The clamp is the drawdown guard
refusing to uplift a live pool outside a time-travel context, which is a SHIPPED
contract with its own plan section, and it fires on every seeded career the suite owns
rather than on earned ones alone: seed == live by construction, so the cell's own
synthetic probe credit always pushes the reconstruction above live. Census CEN-8 read
the identical skip on `fresh-career`, which is what made "a different career subject"
an unbuildable requirement rather than an unbuilt one. The cell now asserts the guard
on that branch - live funds and science hold their pre-probe values and neither
`OnFundsChanged` nor `OnScienceChanged` fires - and keeps the original
delta-and-event contract for a host whose reconstruction lands at or below live. H71
is re-pinned to `total=2 passed=2 failed=0 skipped=0` and flew it on run
`2026-09-08_1038`; the ERROR-line carve-out for the probe's own reconcile dump is
unchanged, because that line is a property of the probe rather than of the branch.

**B4 - self-skip guards whose preconditions the committed fixtures do not obviously
meet.** The large categories live here: `Logistics` (47 declarations, of which
38 are `AllowBatchExecution = false` and one more is scene-ineligible, leaving 8
executable at FLIGHT; nearly every member carries a self-skip),
`GhostLifecycle` (17, every member self-skip-guarded), `CrewReservation` (15, 12
guarded), `TerrainClearance` (6, all 6), `PartEventFX` (6, all 6). These are exactly
where the "specs that all Skip" warning bites: wiring them now produces green-looking
specs that execute nothing. Each needs its guard preconditions read and a fixture
chosen to satisfy them - real work, one category at a time.

`PartEventFX` GOT THAT FIXTURE READ ON 2026-09-07 and it bought exactly one cell.
Its six guards want FX infos resolved on an ACTIVE ghost, so the host has to be
playing, not merely corpus-backed - which is why `LT-5-long-tail-playback-flight`
injects the `part-showcase` preset and TimeJumps to UT 55, five seconds into the
showcase recordings' own playback. The census read 1 of 6 (`LightInfosValid`): the
showcase ghosts are one part per family and only the light family resolves FX at the
batch UT, so the engine / chute / fairing / decoupler cells still want a ghost whose
FX those families actually build. That is the B4 pattern in miniature - the guard read
was right about WHAT the cells want and could not predict how much of it one host
carries, which only a census says.

`Logistics` IS NOW PARTLY WIRED, and the shape of that wiring is the worked example
this paragraph asks for. `H34-logistics-inter-body` (2026-08-11, flown under its
pre-rename id `H32-logistics-inter-body`) drives the category
at SPACECENTER rather than FLIGHT, which is where its two scene-eligible members
live: the `RouteInterBodyBuilderShapeInGameTest` inter-body builder-shape gate and
the AnyScene tooltip cell. Measured tally `total=47 passed=2 failed=0 skipped=45`
- so the 45 skips are entirely the ATTRIBUTE floor (FLIGHT-scoped or
batch-disabled declarations) and ZERO members self-skipped at run time, despite the
inter-body cell carrying three live guards. That is a narrow slice deliberately: the
FLIGHT bulk (38 batch-disabled, most of the self-skip-guarded remainder) is still
unwired and still needs the per-guard fixture read above. What the slice settles is
that the guards this paragraph warns about are readable and satisfiable one spec at
a time, and that a partial category can be wired honestly as long as the pin carries
the skip floor rather than hiding it.

`H35-logistics-route-proof` (2026-08-11, flown as `H33-logistics-route-proof`)
then wired the OTHER slice - the 8
FLIGHT-eligible declarations - and it is the sharper worked example, because it is
the case where the fixture, not the guard, was the whole problem. Its five
route-proof cells are pure READ-SIDE walkers: they inspect state a PRIOR recording
session wrote and Skip when the loaded save has nothing to walk, which is precisely
the "specs that all Skip" hazard in its purest form. The answer was not a guard read
but a RECORDED fixture - `bdock-recorded`, harvested `--keep-parsek` from a green
BDOCK-1 flight, carrying two committed trees and a real dock/undock
`ROUTE_CONNECTION_WINDOWS` node. Measured tally
`total=47 passed=5 failed=0 skipped=42`, i.e. the 39-declaration attribute floor
plus THREE run-time self-skips, and the three are the useful reading: two of the
five proof cells still cannot fire on this fixture (one because the single window's
target pid equals the recording's own, putting it on the initiator branch and out of
reach of both the target and the cross-tree predicates; one because no committed
mission profile STARTS docked to a non-PRELAUNCH partner, so the save carries zero
`ROUTE_ORIGIN_PROOF` nodes). Two lessons for the remaining B4 work. First, a
recorded fixture can un-skip read-side cells that no guard read would have fixed.
Second, "wired" is not "covered": going from a recording-free fixture to a recorded
one took this category's executed count from 2 to 6 of 47, and the residue is
FIXTURE SHAPE, which is a harvest problem rather than a spec problem.

AND THE 38 ARE NO LONGER UNWIRED - OR UNRUN. `H38-logistics-isolated` (authored and
FLOWN 2026-08-28; run 2 executed 39 of the 47) drives them through the R5 ISOLATED
entry point, which admits
`AllowBatchExecution || RestoreBatchFlightBaselineAfterExecution` - and all 38
batch-disabled Logistics declarations carry the restore flag. THE THIRD LESSON
FOR THE REMAINING B4 WORK, and the most transferable one: where H35 answered a
read-side skip with a harvested fixture, H38 answered a PRECONDITION skip with a
purpose-BUILT one. Reading the 38 guards produced five concrete craft
requirements - a PRELAUNCH pad rocket with a `ModuleEngines` (so
`UnloadedFuelVesselFixture` can snapshot the active vessel and re-spawn the copy
as an UNLOADED depot), at least one `LiquidFuel` RESOURCE node, a PARTIALLY
filled flow-enabled LF tank on the LIVE craft (the loaded-path delivery cell
pre-drains the first tank and asserts a +5.0 LF top-up, so it needs debitable
fuel AND headroom at once), a `BaseConverter`-derived module, and TWO
`ModuleInventoryPart` containers in probe order with the FIRST nearly full and a
LATER one free - none of which any stock craft or committed fixture met at once.
The answer was to AUTHOR a craft from those five requirements
(`harness/tools/build_logi_craft.py`, a derivation record with a byte-identity
drift gate) and forge a pad save from it (`FORGE-logi-pad` ->
`fixtures/saves/logi-cargo-pad`). For the remaining B4 categories that is the
cheaper road wherever the guards name capabilities rather than history: a guard
that wants a PART is a craft-building problem, and a guard that wants a PAST is a
harvest problem. THE FIRST FLIGHT SETTLED THAT SPLIT EMPIRICALLY: all five
craft-building requirements held on run 1, and every one of the SEVEN run-time skips
that remain after run 2 (the eighth is the SPACECENTER scene filter, H34's cell) is a
guard that wants a PAST - a docked-origin recording, a
PRELAUNCH-committed recording, three dock-window recordings, a drill rig landed on
ore, an injected synthetic tree. Not one is a part the rig could have carried.

An earlier revision of this paragraph opened the list with `Rewind` (37) and closed
"the payoff is high for `Rewind` and `GhostLifecycle` in particular". Half of that
resolved as predicted and half was measured WRONG, and the correction is the load-
bearing part:

- `Rewind` was wired 2026-08-04 (roadmap R7: `R7a` + `R7c`, 21 of 37 executing
  across the two, both live-proven) and left B4. The per-test read that sized it,
  the four flights of the abandoned session-live third spec, and the four test
  defects that surfaced are recorded in `todo-and-known-bugs.md`
  (R7-SESSION-BATCH-ISOLATION) and `done/todo-and-known-bugs-v11.md` (R7-FIXTURE-GAPS).
- **`GhostLifecycle` is NOT the high-payoff target the old sentence claimed, and
  should not be wired next.** A full-body read of all 17 members (2026-08-04, the
  same wave) measured ~11 of 17 UNREACHABLE on ANY committed fixture, for reasons
  no fixture choice moves: (a) no committed asset can produce an OVERLAP
  recording - the injector's `.WithLoopPlayback()` default derives the written
  loop period as the recording's full point span, so `intervalSeconds >= duration`
  always and `GhostPlaybackLogic.IsOverlapLoop` is false BY CONSTRUCTION, which
  kills the five boundary-overlap cells; (b) no committed asset authors a MISSION
  node with `LoopPlayback = true`, so `MissionLoopUnitBuilder.Build` returns empty
  and the mission-loop cells are dead; (c) `loopPhaseOffsets` has exactly one
  writer, reached only on watch-mode entry, which no unattended batch performs;
  (d) the batch-start `PerformBetweenRunCleanup` destroys all ghosts in the same
  frame the first cell runs, so the first cell in discovery order self-skips on an
  empty ghost set. Realistic yield is ~4 of 17 on `gloops-airshow` +
  `all-synthetic`. Unblocking the rest is generator/product work (an overlap-
  capable `WithLoopPlayback` interval, a mission-node author), not spec authoring.

  NOTE ADDED 2026-08-29 (Phase-4 Wave 1), and it is a FLAG rather than a revision:
  clause (b) above says "no committed asset authors a MISSION node with
  `LoopPlayback = true`". That is no longer true of the committed corpus -
  `fixtures/saves/duna-one-recorded` carries a MISSION node with
  `loopPlayback = True`, which is precisely the condition (b) says nothing
  satisfies, and `H54-missions` in this wave boots that very save. So the
  2026-08-04 unreachability read NEEDS RE-DERIVATION: at minimum the mission-loop
  clause, and possibly the ~11-of-17 headline that rests on it.
  DELIBERATELY NOT RE-MEASURED HERE. Re-deriving 17 bodies against a fixture that
  did not exist when the read was taken is its own piece of work with its own
  evidence, and quietly editing the verdict without doing it would be worse than
  leaving it flagged. What this note buys is that the next person to read "should
  not be wired next" knows the premise moved. The row above is marked accordingly.

  MEASURED 2026-09-07, and the 2026-08-04 verdict is confirmed on the number that
  mattered. `LT-1-long-tail-flight` carried `GhostLifecycle` as one of 33
  constituents on `gloops-airshow` + `all-synthetic` - the exact host pair the read
  was taken against - and measured `total=17 passed=2 failed=0 skipped=15`. The read
  predicted a realistic yield of ~4 of 17; the truth is 2, so the category is if
  anything LESS wireable than the paragraph claimed, and "should not be wired next"
  now stands on a measurement rather than on a body read. The clause (b) flag is
  UNTOUCHED by this: `duna-one-recorded` is a different host, and nothing here
  re-derives the mission-loop question. What the multi-category contract changes is
  only the COST of carrying the category - two executed cells no longer owe a boot of
  their own, which is why the row is driven and still bucket **B**.

  RE-MEASURED 2026-09-07 ON A PLAYING HOST, and the 2 was a HOST reading rather than a
  category one. The second census ran the same 17 cells over `gloops-airshow` + the
  `part-showcase` preset with a TimeJump to UT 55 - the same corpus shape, but with
  the showcase ghosts SPAWNED AND MID-PLAYBACK when the batch fires - and read 4 of
  17, which is the 2026-08-04 body read's "~4 of 17" exactly. The category moved to
  `LT-5-long-tail-playback-flight` in that commit. So both numbers stand and they
  measure different things: 2 is what a corpus-backed host with nothing playing gives,
  4 is what an active-ghost host gives, and the 13 that remain are the overlap and
  loop-unit populations clauses (a) to (d) above say no committed asset can produce.
  "Should not be wired next" is unchanged - what changed is that carrying it costs
  nothing, so it rides a lane whose host it shares.

~~The honest next wave is therefore bucket B6 below (`LogContracts` 10,
`GhostAudio` 9, `Diagnostics` 6, `MapPresence` 5, `LocalizedName` 3 - all
read 2026-08-04 with high predicted execution on committed fixtures), plus
`CrewReservation` from this bucket, ahead of anything else in B4.~~
**DONE 2026-08-05 (`wire-wave-2`): that exact list shipped as H26-H31.**
`CrewReservation` left this bucket via the read it demanded: the blocker was
never the guards themselves but the FIXTURE - measured across all twelve
committed saves, only `b2-lko-craft` has both a crew part with free seats
(mk1-3pod, 2 free) AND spare Available Crew kerbals (3); on the family's
gloops-airshow host five of the six seat-matching cells skip on a full 1-seat
pod. H31 executes 14 of 15 (the one skip is the SPACECENTER-scoped
auto-assign-patch cell, which is currently unreachable in ANY scene - at
SPACECENTER it would self-skip on the empty CrewReplacements dict no committed
asset can populate; see W2-VACUOUS-CELLS in todo-and-known-bugs.md). Four of
the 14 are honest vacuous passes for the same empty-dict reason - converting
them to Skips is filed product work, and doing it will move H31's pin
deliberately.

**B5 - ~~too small to justify a dedicated boot~~ CLOSED 2026-09-07 BY THE
MULTI-CATEGORY CONTRACT AND ITS FIRST TWO LANES.** This bucket held the long tail -
`Bug289` (2), `ContinuationIntegrity` (2), `MissionPhasing` (4), `PartEventTiming`
(2), the four small `Pipeline-*` (1 each), `ForwardRender` (1), `ResourceManifest`
(1), `StockWarpLimits` (1) and roughly thirty more like them - on the reasoning that
each was zero-self-skip and would pass immediately but was simply not worth a KSP
boot at one or two tests, and that the honest answer was "not worth wiring" rather
than "cannot be wired". The contract that paragraph called for exists
(`docs/dev/design-autotest-harness-core.md` -> "AMENDMENT 2026-09-07 -
Multi-category batch contract"), and the lanes have FLOWN: `LT-1-long-tail-flight`
(33 categories at FLIGHT, run `2026-09-07_1511`, 297 s) and
`LT-2-long-tail-spacecenter` (6 at SPACECENTER, run `2026-09-07_1516`, 46 s), both
PASS attempt 1 with every constituent pinned whole. Twenty-eight of the tail moved
to bucket **A3**; nine were driven as slices and stayed in **B** with a named
residue. THREE MORE JOINED A3 on 2026-09-07 when the second wave's lanes flew green
on attempt 1 - `Contracts` (LT-3, run `2026-09-07_2035`), `RouteLiveAnchor` and
`Structure` (both LT-4, run `2026-09-07_2036`) - taking A3 to 31 categories across
4 specs, and TWO MORE on 2026-09-08 (`DisabledHoverEcho` on LT-1, `CrewReservationLive`
on LT-4, run `2026-09-08_1040`), taking it to 33 across the same 4.

**WHAT REMAINS IN B5 IS THE CENSUS EXCLUSIONS, and every one names a HOST rather
than a harness gap.** They were candidates on the scratch censuses
(`2026-09-07_0840` at FLIGHT over 38 candidates, `_0847` / `_0854` at SPACECENTER)
and were left out because pinning a slice that executes nothing is exactly the
vacuous batch the contract refuses:

| Excluded category | Decls | Why no lane carries it | What would buy it |
|---|---|---|---|
| `DisabledHoverEcho` | 1 | Its one cell measures an IMGUI hover, which needs the OS pointer inside the game window. It PASSED on the census and SKIPPED on the first pinned flight - nothing in the seam can place the pointer, so its result is not reproducible unattended | Nothing available; it is an interactive-only cell |
| `Contracts` | 2 | Both cells are career-only and executed nothing on the sandbox hosts | A CAREER host, i.e. a career-fixture sibling lane |
| `ResourceTopBar` | 2 | Career-only: the currency bar is hidden in sandbox, so both cells skip at SPACECENTER | The same career-host lane as `Contracts` |
| `CrewReservationLive` | 2 | Both cells short-circuit on `spawnedCount == 0`, and no committed asset carries a non-zero `SpawnedVesselPersistentId` (see B1 - this is the same corpus-writer gap that keeps `SpawnHealth`'s third cell inert) | Spawned-endpoint recordings in the corpus writer |
| `PartEventFX` | 6 | No FX infos resolve on the corpus ghosts: they carry no engine / chute / light parts in this scene | A host whose ghosts have resolvable FX parts |
| `RouteLiveAnchor` | 1 | Needs a supply route at a LIVE station, which neither lane's fixture has | A recorded route host, i.e. the `Logistics` family's recorded fixtures |

Two of the six are one lane away, and they are the same lane: `Contracts` and
`ResourceTopBar` are both career-only and both SPACECENTER-shaped, so a
`fresh-career` sibling of LT-2 carries them together. The other four are fixture or
generator work already tracked elsewhere in this doc (B1 for `CrewReservationLive`,
B4 for `PartEventFX`, the Logistics harvest requirement for `RouteLiveAnchor`) and
`DisabledHoverEcho` is not automatable at all.

**FOUR OF THE SIX WERE BOUGHT ON 2026-09-07 BY A SECOND CENSUS (scratch CEN-1..CEN-7,
not committed), and the "what would buy it" column was right about every one of them
except its guess at which lane.** `Contracts` went to `LT-3-long-tail-career-flight`
at FLIGHT rather than SPACECENTER - both cells are career-only, not
SPACECENTER-scoped, so the career host was the requirement and the scene was not.
`ResourceTopBar` went to `H71-resource-topbar-ksc` on the DERIVED `career-earned-ksc`
fixture rather than to a `fresh-career` sibling, because a sandbox-shaped career with
no contracts and an earned career with a pad craft each fail one half of the want (see
B3 above). `PartEventFX` and `GhostLifecycle` went to `LT-5-long-tail-playback-flight`
- the `part-showcase` corpus playing from UT 50 with a TimeJump to UT 55, so the
ghosts are ACTIVE when the batch runs - and `RouteLiveAnchor` and `Structure` to
`LT-4-long-tail-route-flight` on `depot-route-recorded`, the committed Active-route
host, exactly as the Logistics family's fixtures predicted. Every count in those rows
was a census measurement when it was written, and ALL FOUR LANES HAVE SINCE FLOWN AND
CONFIRMED IT: LT-3 `2026-09-07_2035` (64 s), LT-4 `2026-09-07_2036` (56 s), LT-5
`2026-09-07_2037` (72 s) and H71 `2026-09-07_2038` (46 s), each PASS on attempt 1 with
every per-constituent `BATCH_COMPLETE` line matched verbatim and every verifier PASS
or REPORT. `Contracts`, `RouteLiveAnchor` and `Structure` are driven WHOLE and are now
bucket **A** (A3); `PartEventFX`, `GhostLifecycle`, `TestCommands` and `Missions` are
driven as slices and stay in **B**.

**THE OTHER TWO CLOSED ON 2026-09-08, and the "what would buy it" column was wrong
about both in the same direction: it named the layer it had looked at.**
`CrewReservationLive` did not need spawned-endpoint recordings in the corpus writer -
22 RECORDED fixtures already carry a surviving spawned pid (`depot-route-recorded` three of them), and the census had
asked only injected corpora and careers (CEN-9 `2026-09-08_1029`, CEN-10 `_1030`); it
is LT-4's fourth constituent at 2 of 2. `DisabledHoverEcho` did not need "nothing
available" - no HARNESS verb can move the OS pointer, but the test process runs inside
the game window and can, so the cell places the pointer itself (CEN-12 `_1035`); it is
LT-1's 31st constituent at 1 of 1. Both lanes flew the closure on runs `2026-09-08_1041` (LT-1) and `2026-09-08_1040` (LT-4), both PASS attempt 1,
and the axis read 112 of 112 categories.

**RE-OPENED BY ONE ROW ON 2026-09-10, POINTED AT ON 2026-09-11, FLOWN THE SAME DAY AND
CLOSED THE NEXT.** The 113th category, `GuiTree`, arrived with the GUI-tree dump spike and
read 112 of 113 / 623 of 624 for a day: it is not residue in the sense the table below
means, since its cell is scene-agnostic and batch-safe and needs no fixture and no
seam verb - what was missing was a `RunTests` step. `GUI-1-census-ksc` carries one, so
the axis reads **113 of 113 categories / 624 of 624 declarations by SPEC COVERAGE** -
and that number is no longer only a spec claim. The lane flew (`2026-09-10_2255`,
attempt 2 `_2256`) and the cell EXECUTED AND PASSED both times, `total=1 passed=1
failed=0 skipped=0` at SPACECENTER: the 240-frame self-skip did not fire
(`repaintPasses=5`), and the interception layer underneath - which had never run inside
KSP - read `patched=17/17` on every arm of both runs. What those flights did NOT buy is a
VERDICT: both census lanes read INVALID, each on one seam step unrelated to the dump. THE
READING RUNS BOUGHT IT ON 2026-09-11 - `2026-09-11_0548` (GUI-1, PASS attempt 1, 96 s) and
`2026-09-11_0551` (GUI-2, PASS attempt 1, 57 s), both green on the first attempt with the
two fixed steps reading as designed - so the batch line was taken WHOLE off `_0548` and
the row is in bucket **A**.

**WHAT REMAINS IS RESIDUE RATHER THAN UNDRIVEN CATEGORIES, and it is worth listing
because each item is a bound on a lane that already exists:**

| Residue | Where it sits | Why no lane reaches it | What would buy it |
|---|---|---|---|
| ~~`CrewReservationLive` (2 cells)~~ | CLOSED 2026-09-08: LT-4 drives 2 of 2 | ~~0 of 2 on every host tried~~ - and every host tried was an INJECTED corpus or a career. 22 RECORDED fixtures carry a surviving non-zero `SpawnedVesselPersistentId`; CEN-9 (`2026-09-08_1029`) read 2 of 2 on `depot-route-recorded` and CEN-10 (`_1030`) the same on `bdock-recorded` | Bought by asking a recorded store, not by the corpus writer (B1) |
| ~~`DisabledHoverEcho` (1 cell)~~ | CLOSED 2026-09-08: LT-1 drives 1 of 1 | ~~Needs the OS pointer inside the game window; unattended it skips~~ - true of the SEAM and false of the test process, which runs inside that window. The cell now parks the pointer over its own probe button (`user32.SetCursorPos`, restored afterwards) and degrades to the old skip on any non-Windows or no-window path. CEN-12 (`2026-09-08_1035`) read 1 of 1 | Bought by the cell placing the pointer itself |
| ~~The two `StockUiOverlay` Mission Control cells~~ | CLOSED 2026-09-08: H45 drives 6 of 6 | ~~The offered rows populate only with the Mission Control BUILDING UI open~~ - a PRODUCT DEFECT read as a UI state. `rows=9` said the building UI was open and nine rows were walked; what failed was the lookup. Stock stores a `MissionControl.MissionSelection` in `UIListItem.Data` and Parsek cast it `as Contract`, so the contract overlays had never decorated a row on KSP 1.12.5. Fixed in `StockUiOverlayController.ExtractMissionControlRowContract`; CEN-11 (`2026-09-08_1034`) read 6 of 6 with `MissionControl decorated contractCount=1` | Bought by the fix; the lane moved to `career-earned-ksc` for the Offered rows |
| ~~`TopBarReflectsLedgerAfterRecalc`~~ | CLOSED 2026-09-08: H71 drives 2 of 2 | ~~Needs a career whose ledger reconstruction lands at or below the live pools~~ - unbuildable, not unbuilt: seed == live on every seeded career, so the cell's own probe credit always runs above live and CEN-8 measured the identical skip on `fresh-career`. The clamped branch is the shipped drawdown guard, and the cell now ASSERTS it (live pools hold, zero change events) instead of skipping past it. Its ERROR carve-out for the probe's own `Science reconcile dump (post-walk)` line is unchanged | Bought by asserting the guard rather than by a fixture |
| `RuntimeTests.EvaKerbalGhostHasVesselSnapshot` (`AutoRecord`) | H61 / H68-H70 union 8 of 10 | Needs a crewed vessel FLYING low over terrain: an EVA from LANDED auto-seals the kerbal recording, and a cruise-altitude host leaves the kerbal airborne past the cell's settle wait | A forge or a derived in-flight save sized to that bound (unchanged from the H68-H70 wave) |
| `AutoRecord` on a committed-tree-restore host | H69 covers the LANDED cells elsewhere | Every cell skipped `recording already active` on `mun-landing-recorded` (CEN-5, and CEN-7 with a 12-step `RecordingState` dwell): ~7 ms after DiscardTree the committed-tree restore re-arms and promotes the recorder again. No dwell closes that window | Nothing needed - `rover-route-recorded` (H69) already runs the LANDED cells. Filed as a known trap, not a defect to fix |
| `Missions` archetype residue | M1, H54 (3 of 13), LT-4 (2 of 13) | The census read 1 of 13 on `career-earned-pad` and 2 of 13 on `depot-route-recorded` against H54's 3 of 13, which is the archetype bound restated: one real save is at most one or two of the four archetypes | More recorded mission subjects, one archetype at a time |

**B6 - ~~THE NEXT WAVE~~ CLOSED 2026-08-05: all seven wired.** `KspApiSanity` /
`Serialization` shipped 2026-08-04 as H24 / H25; the remaining five shipped
2026-08-05 (`wire-wave-2`) as H26 (`LogContracts`), H27 (`Diagnostics`), H28
(`MapPresence`), H29 (`LocalizedName`), H30 (`GhostAudio`). Two of the five
needed more than the "share the family boot" default the table below predicted:
H26 moved to career-pad-craft (its resource cell is assertion-gated on CAREER
mode and passes VACUOUSLY on any sandbox host - the fourth-trap shape), and H30
was unflyable on any instance provisioned before 2026-08-05 (the profiles pinned
SHIP_VOLUME = "0", which zeroes ComputeGhostAudioVolume and makes the looped
audio START path unreachable - the W2-SHIP-VOLUME-ZERO finding; both profiles
now pin "1" with silence owned by MASTER_VOLUME alone). H28 injects the corpus
deliberately: two of its cells bail through a SILENT return on an empty
ghost-map pid set, so under "none" its green would mean less than the tally
suggests. The section is kept for the record of what B6 was; the table below is
the pre-wiring read.
B1-B5 were written as if they partitioned the bucket. They do not, and the omission
matters because these are the categories a reader would reach for first:

| Category | Decls | Exec FLIGHT | Members with self-skip | Note |
|---|---|---|---|---|
| `LogContracts` | 10 | 10 | 2 | Ties `SpawnRotation` as the largest wireable category left. The 2 guarded members are the FLIGHT-scoped store / career pair; the other 8 are unconditional |
| `GhostAudio` | 9 | 8 | 1 | One member is SPACECENTER-scoped, so it scene-skips at FLIGHT and the pin carries `skipped=1` |
| `Diagnostics` | 6 | 6 | 1 | |
| `MapPresence` | 5 | 5 | 2 | |
| `KspApiSanity` | 5 | 5 | 3 | |
| `Serialization` | 4 | 4 | 1 | |
| `LocalizedName` | 3 | 3 | 0 | **Meets bucket A's admission test verbatim** - identical on all three criteria to `RecordingFinalization` (3/3/0) and `SpawnHealth` (3/3/0), both of which WERE wired. It was omitted by oversight, not by judgment |

None of these is blocked by a fixture, a profile or a scene. They were left out
of the H7-H20 wave to keep it at 14 boots and because each carries at least one
self-skip whose fixture precondition wants reading first - except
`LocalizedName`, which carries none and should simply have been wired. (All
seven now are; the "one self-skip wants reading first" caution earned its keep
twice - see the header note's H26 and H30 corrections, both invisible to the
attribute columns above.)

**B6-ISO - SEVEN AUTHORED 2026-09-06; SIX PROMOTED TO BUCKET A THE SAME DAY, so 1
category and 10 declarations remain here (was 7 and 20).** `AutoRecord` (10) ->
`H61-autorecord-isolated`; `Coalescer` (2) ->
`H62-coalescer-isolated`; `MergeDialog` (2) -> `H63-merge-dialog-isolated`;
`RevertFlow` (1) -> `H64-revert-flow-isolated`; `QuickloadResume` (3) ->
`H65-quickload-resume-isolated`; `PlaybackControl` (1) ->
`H66-playback-control-isolated`; `AutoMergeCommit` (1) ->
`H67-automerge-commit-isolated`.

THIS NOTE USED TO NAME FIVE CATEGORIES AND 16 DECLARATIONS. It is seven and 20, and
the two it missed are worth naming because neither is an edge case. `AutoMergeCommit`
arrived after the note was written (R4's plan-section-7 autoMerge scene-exit cell).
`QuickloadResume` never appeared here at all, because it is only PARTLY
batch-disabled: two of its three declarations are isolated-only and one is an ordinary
batch cell, so it did not match the "every one of their declarations" phrasing this
note opens with and fell between the buckets. The isolated arg buys it two real cells
all the same, which is the same argument R7a and the Logistics family already carry.

These arrived in bucket B from the retired C1 when R5 shipped: their declarations are
`AllowBatchExecution = false` AND `RestoreBatchFlightBaselineAfterExecution = true`
(all of them, save `QuickloadResume`'s one ordinary cell), so the ordinary filter
executes none of them and the isolated filter executes them. What each needed was
ordinary spec-authoring work, not a capability - and the three things this note
predicted that work would take are exactly what the wave paid:

1. A spec whose `RunTests` step carries `isolated = "true"`. Template:
   `harness/scenarios/H21-scene-exit-merge-isolated.toml`. Done, seven times.
2. A fixture whose ACTIVE vessel can do what the tests do. THIS WAS THE PART THAT
   BIT, as predicted, and the answer is three hosts rather than one.
   `gs1-two-stage-pad` (crewed, PRELAUNCH, one engine, TWO command modules and a
   decoupler) carries H61 / H64 / H65 - the staging lanes - and H62 flies
   `coalescer-pad`, the same save with the decoupler moved into the FIRST stage,
   because H62's first census on gs1 itself read `passed=0 skipped=2`: a decoupler's
   PRESENCE is what the guards check, a decoupler in the NEXT stage is what one
   `ActivateNextStage()` needs, and only a flight can tell the two apart.
   `gloops-airshow` carries H63 and H66, whose cells never stage and need only a real
   vessel to exist. `gs2-orbital-stack` carries H67, whose cell states an ORBITING
   host as a PRODUCT requirement: only that situation produces the stable-terminal
   recording `CommitTreeSceneExit` preserves a `VesselSnapshot` for, so a PRELAUNCH
   host would not merely skip the cell, it would make the assertion unreachable. That
   forced a FOURTH fixture-requirement class, `orbiting`, into
   `IsolatedBatchWiringGroupTests` alongside `staging` / `logistics` /
   `loaded-vessel`.
3. A budget sized for real quickloads. All seven declare 1400 s, which clears the
   1320 s deferred worst case. H61 was the one to watch: ten launch-and-restore cycles
   at H21's measured ~15 s per cycle projected to ~150 s of batch, and the plan was to
   SPLIT THE LANE BY SITUATION rather than raise the budget if the first census landed
   near the 540 s `RunTests` cap. MEASURED and closed: the six flown walls are 80 / 56
   / 60 / 63 / 73 / 55 s for H61 / H63 / H64 / H65 / H66 / H67, an order of magnitude
   under the cap, so no lane needs splitting on cost.

WHAT THE AUTHORING PASS REFUTED, before any of them flew. This section used to close
with "`AutoRecord` (10) is the largest and closes D1 `auto-record-first-mod-switch`;
`Coalescer` closes D5 `crash-coalescing` / `controlled-decoupled-child`; `RevertFlow`
closes D1 `commit-revert-merge`" - and reading the cell bodies knocked out two of
those four claims:

- `AutoRecord` does NOT close `auto-record-first-mod-switch` on a PRELAUNCH host. All
  three POSITIVE post-switch cells demand LANDED or ORBITING, so the only one that
  executes is the negative `AutoRecordOnPostSwitch_NoOp_DoesNotStart`, and a negative
  case is not the token. Closing it needs a LANDED host and an ORBITING host, i.e. two
  more lanes.
- `Coalescer` does NOT close `crash-coalescing`. Both its cells stage a decoupler and
  assert on the resulting CONTROLLED child; neither crashes anything, and nothing in
  either body reaches the crash-coalescing path.
- `controlled-decoupled-child` and `commit-revert-merge` stand, the latter with a
  stated honest limit: H64 executes the REVERT half (a real stock Revert to Launch
  over a live recording, asserting the soft-unstash and the ABSENCE of the dialog),
  while the merge half belongs to H63 and H21.

Tracked as R6 in `docs/dev/autotest-roadmap.md`.

WHAT THE BUCKET COLUMN SAYS, AND THE CLAUSE THE WAVE HAD TO ADD. The rule written
here was: a row stays **B** until a census, because the column tracks live-proven
status and an authored-but-never-flown spec has proved nothing, and it moves to **A**
in the commit that pins its measured tally whole and removes its id from
`IsolatedBatchWiringGroupTests.INTERIM_PIN_IDS`. THAT IS NECESSARY BUT NOT
SUFFICIENT, and H61 is the case that shows it: a green census that executes a SLICE
of the category buys bucket A for nothing, on `Logistics`' standing precedent -
"driven, partially, without meeting bucket A1's whole-category admission shape". So
the promotion test is BOTH halves: the tally is pinned whole AND the lane drove the
category WHOLE at its own boot.

APPLIED 2026-09-06 to the six that flew: `MergeDialog` (2 of 2), `RevertFlow`
(1 of 1), `QuickloadResume` (3 of 3), `PlaybackControl` (1 of 1) and
`AutoMergeCommit` (1 of 1) each drove their category whole with zero skips and move
to **A**; `AutoRecord` executed 5 of 10 and STAYS IN **B** as a slice, with its
residue named in the table row - the two LANDED cells and the ORBITING cell want a
landed / orbital host, `EvaKerbalGhostHasVesselSnapshot` a mid-flight crewed host,
and `EvaTwiceFromSameCapsuleProducesTwoBranches` a host with 2+ crew. Note the last
is not a free swap: `eva3-pad-3crew` would buy it, but its launch clamps trip
`RealSpawnControl_WarpToRecordingEnd_OnPad_*`'s own skip, so it trades one cell for
another rather than closing the lane.

**B7 - spec landed and flown, a scene slice per lane: `GhostCommNet` (9 declarations,
2026-09-26).** Driven by `CN-1-ghost-commnet-relay` (FLIGHT) and
`CN-1T-ghost-commnet-relay-ts` (TRACKSTATION) over the `ghost-commnet-relay` preset. Both
reading runs (`2026-09-26_1130` / `_1131`) measured `total=9 passed=4 failed=0 skipped=5`
and both specs pin it whole (the ids left `IngameBatchWiringGroupTests.INTERIM_PIN_IDS`).
The promotion rule's second half does not fire: each lane drives 4 of 9 (the other scene's
four cells scene-skip, and `ActiveVesselControlPathUsesGhostRelay` needs a vessel out of KSC
range with only a ghost relay in reach, which neither pad host has). It stays in **B** on
`Logistics`' standing precedent for slices. The sub-reason had been RETIRED since 2026-09-11 with the entry
below, kept for its reasoning.

**B7 (earlier) - RETIRED 2026-09-11: spec landed, first flight measured everything except
a verdict, and the reading run bought the verdict. Kept for the reasoning.**
`GuiTree` (1 declaration, added 2026-09-10 with the GUI-tree dump spike). Its cell
arms `GuiTreeRecorder.ArmForNextRepaint` for one frame over a probe window it draws
itself and asserts the captured tree, so it needs no fixture and no seam verb -
only a lane that runs the category. `GUI-1-census-ksc` now runs it, LAST in that
lane and deliberately so: the batch captures and restores a `persistent.sfs`
baseline around itself, which on a 42 MB career is real disk work and which would
also undo the window state the census walk arranged. It was undriven for a day
because the spike could not be flown by its author, not because anything blocked
it; the reason it is its OWN category is the standing one - adding a cell to an
existing category moves a `BATCH_COMPLETE` tally committed specs pin.

TWO THINGS WERE TO BE EXPECTED ON THAT FIRST FLIGHT, and NEITHER happened.
(1) The cell can SELF-SKIP - it gives its probe window 240 frames to see an IMGUI
Repaint pass and skips with a stated reason if none arrives, which is why its
self-skip column still reads 1 - and it did not: `repaintPasses=5`, so the probe
drew almost at once, and the batch line read `total=1 passed=1 failed=0 skipped=0`
on both attempts of run `2026-09-10_2255` / `_2256`, and a third time on the reading
run `2026-09-11_0548`. "Any host executes it" is still a prediction for hosts other
than this one, but it is no longer a prediction for all of them. (2) Its exact per-kind pins - 14 labels, 1 button, 1 toggle, 1
text field, 1 scroll view, 1 layout group, 0 boxes, `maxDepth=4`, 2 repeat buttons
and 1 slider - were predictions derived from the decompiled IMGUI source, and the
flight measured EVERY ONE of them exactly (`kinds=scrollview=1 layoutgroup=1
label=14 button=1 repeatbutton=2 toggle=1 textfield=1 slider=1 maxDepth=4` on the
PASS line), so nothing needed correcting. The interception layer underneath, which
had never run inside KSP, read `patched=17/17` on all 56 arms across the four
2026-09-10 census runs with every anomaly counter zero, and on all 27 arms of the two
PASS reading runs of 2026-09-11; the readings premise by premise are in
`design-gui-tree-dump.md` -> "What the first flight measured", and
GUITREE-INTERCEPTION-LAYER-NEVER-RUN in `todo-and-known-bugs.md` is ~~done~~. WHAT
KEPT THE ROW IN **B** for a day was the lane's verdict, not the cell: both census lanes
read INVALID on one seam step each (a rect width read-back and a self-closing window,
both fixed in the same PR), so the tally pin was still interim where the promotion rule
wants it pinned whole. THE READING RUNS PAID THAT: `2026-09-11_0548` (GUI-1) and
`2026-09-11_0551` (GUI-2) were both PASS on attempt 1, the batch line came back a third
time verbatim and was taken WHOLE, `GUI-1-census-ksc` left
`IngameBatchWiringGroupTests.INTERIM_PIN_IDS`, and the row moved to bucket **A** - which
empties this sub-reason.

### Bucket C - not batch-runnable (1 category, 2 declarations)

On 2026-12-27 `ForeignAnchor`, `LadderGhost` (PRB-1), `GuiMock` (IR-19) and `MissionRewatch` (MRW-21, a batch inside the visit) went to **A**, each driven whole by a green lane; the text below is from before that, and only `PartParity` is left.

The rows here are not batch-UNRUNNABLE; they are the categories that no green lane runs yet: `ForeignAnchor` (1, the foreign-anchor section of looped station dock step 4, 2026-12-11), `MissionRewatch` (4, the Mission Rewatch interaction lock, 2026-12-10, two more cells 2026-12-20; all four cells need a rewatch visit's flight), `PartParity` (1, the part ghost parity Ctrl+Shift+T entry, 2026-11-21; single-run, its lanes use the `PartParitySweep` seam verb instead), `LadderGhost` (1, the 2026-11-21 ladder ghost fix, todo GHOST-LADDER-SPAWNS-DEPLOYED; any FLIGHT host runs it, so the first lane that carries it promotes it), `GuiMock` (4, P1 of the GUI state gallery; the test gap audit B11 appended it to AH-1 on 2026-11-16 and took it out the same day, because the Space Center draws no Parsek window unless `ParsekKSC.showUI` is raised and its cells would fail there), and, until the moon lanes, `MoonArrivalHold` (1, the lone-moon arrival hold, 2026-11-07), whose table row the moon arrival lanes had already moved to **A**, and `ServoFollowers` (1, 2026-11-20) until SRV-1 wired it the same day. `GroundScienceRestore` (1, the ground-science cluster restore after a rewind replay) sat here from its opening on 2026-12-11 until RLH-3 made it batch-runnable and wired it the same day (now A). `GhostCommNet` sat here from its opening on 2026-09-26 until CN-1 / CN-1T drove it the same day (now B7). The header read 0 / 0 while `GuiMock` sat in C; re-derived here by counting the table's C rows.

The sub-reasons below were EMPTY since R12 closed C2 on 2026-07-30 - the header said
"1 category, 10 declarations" until 2026-09-06 because it was never re-derived after
that closure moved `TrackingStation` to bucket A. Both sub-reasons below are retired
and are kept for their reasoning rather than their contents. All three bucket headers
were re-derived mechanically in the same pass (count the table's rows by Bucket cell,
sum their Decls column); the same drift the triage section's own "Driven by a
committed spec" sentence had, for the same reason.

**C1 - RETIRED BY R5 (2026-07-27).** This sub-reason used to hold six categories -
`AutoRecord` (10), `Coalescer` (2), `MergeDialog` (2), `SceneExitMerge` (2),
`PlaybackControl` (1), `RevertFlow` (1), 18 declarations - on the grounds that every
declaration is `AllowBatchExecution = false`, so "a `RunTests` batch over any of
these categories runs zero tests, by design", and that changing it "means
re-examining each test's reason for being isolated-only, which is a C# question, not
a harness one".

The first half was an accurate description of the seam as it stood. The second half
was wrong, and the correction is worth writing down because the reasoning error is
reusable. The claim treated `AllowBatchExecution = false` as the whole admission
contract. It is not: the runner has always had a SECOND admission filter,
`PrepareBatchExecutionIncludingFlightRestore`, which reads
`AllowBatchExecution || RestoreBatchFlightBaselineAfterExecution` and restores a
quickloaded flight baseline after each test. Every one of those 18 declarations
already carried `RestoreBatchFlightBaselineAfterExecution = true` - their authors
had already done the "re-examining each test's reason" the paragraph called for, and
recorded the answer in the attribute. What was missing was not a C# redesign but an
unattended CALLER: `RunAllIncludingFlightRestore` and
`RunCategoryIncludingFlightRestore` were reachable only from the Ctrl+Shift+T window
and the Settings test-runner window. R5 added the seam's `isolated` argument and the
autorun `PARSEK_AUTORUN_ISOLATED` mirror, so all six are now drivable.

Where they went: `SceneExitMerge` to bucket A2 (wired as `H21`). `AutoRecord`,
`Coalescer`, `MergeDialog`, `PlaybackControl`, `RevertFlow` to bucket B, sub-reason
B6-ISO below - they need a spec and a fixture whose craft can actually fly, not a
capability. The one genuinely-manual population that survives the correction is
smaller and elsewhere: 3 `Periodicity` declarations carry
`AllowBatchExecution = false` with NO restore flag, and no batch path admits those.

The lesson generalizes past this table: a capability that is implemented, public and
called only from an interactive surface reads exactly like a capability that does
not exist. Before recording something as structurally impossible, check whether the
gap is the mechanism or only its callers.

**C2 - the scene is unreachable from the command seam**: ~~`TrackingStation` (10
declarations, 9 batch-eligible at TRACKSTATION, 0 anywhere else).~~
**CLOSED 2026-07-30 by roadmap R12.** The reasoning stood exactly as written:
`TestCommandLoadGame.DecideLoadRoute` had exactly two routes - `Focusable` (FLIGHT)
and `NoVesselSpaceCenter` (SPACECENTER) - and no implemented seam verb transitioned
scenes (`KscAction` applies stock actions in place), so no driven run could put the
game in the tracking station and 9 ready-to-run tests were stranded. It also proved
to be exactly the cheap unlock this entry predicted: the fix was the SECOND of the
two options named here, a third `LoadGame` route selected by an additive optional
`scene=` argument, and it bought all 9 on its first flight
(`H23-tracking-station`, `BATCH_COMPLETE v1 total=10 passed=9 failed=0 skipped=1
category=TrackingStation scene=TRACKSTATION`, 44 s).

Two things the closure is worth remembering for:

- **The `scene=TRACKSTATION` token inside the tally is not cosmetic.** Every member of
  this category is TRACKSTATION-scoped, which makes it the perfect B10 shape: a
  silently-wrong-scene boot scene-skips all ten, reports `passed=0 skipped=10`, and
  satisfies a bare `failed=0`. That is why the `scene=` parse is fail-closed and why
  the spec pins the landing scene on the tally line.
- **The 6 stranded MAINMENU / other-scene categories are NOT closed by this.** C2 was
  written about the tracking station specifically; a MAINMENU batch still has no
  route, and `scene=flight` is deliberately not an accepted value (see the M-A2
  R12 update block for why).

## The fourth trap: a vacuous PASS the tally cannot see

The 2026-07-25 EVA decision named three traps (`AllowBatchExecution = false`, tests
that Skip without a mid-flight crewed vessel, batch-isolation teardown coupling).
Enumerating the tree surfaced a fourth, and it is worse than the others because every
existing defence is blind to it.

`hlib.batch_contract_vacuity_gap` catches `passed == 0`. It cannot catch a test that
RUNS, PASSES, and asserts over nothing. The shape is a store walk that counts
violations:

```
foreach (var rec in RecordingStore.CommittedRecordings) { if (bad(rec)) violations++; }
InGameAssert.AreEqual(0, violations, ...);
```

Over an empty store the loop body never executes and the assertion passes on zero
items. The tally reads `total=N passed=N failed=0 skipped=0` - indistinguishable from
a real pass. Some tests make it worse by bailing early with a silent `return` /
`yield break` and a Verbose log INSTEAD of an `InGameAssert.Skip`, so they are
reported PASSED rather than Skipped:
`FlightIntegration.GhostPositionMatchesGeographic`,
`FlightIntegration.ActiveVesselBodySurfaceApi` (a bare `if (vessel == null) return;`),
`GhostVisuals.GhostHasRenderers` and
`GhostVisuals.IncrementalSnapshotBuild_YieldsThenCompletes` all do this - note three
of the four are in categories THIS WAVE WIRES - and a scan for the pattern across the
tree finds around a dozen more.

The only defence is the FIXTURE. That is why `H14` / `H15` / `H16` / `H17` inject the
272-recording corpus and pin `recordings.count = {min = 272, max = 272}`: the count
pin is what proves the store walks had something to walk, and it is asserted by
`IngameBatchWiringGroupTests.test_corpus_backed_members_inject_and_pin_the_corpus`.

Worth fixing at the source over time: a silent `yield break` in an in-game test
should be an `InGameAssert.Skip` naming the missing context, per the house rule
already stated in `.claude/CLAUDE.md`. Then the skip is visible in the tally and a
pinned `skipped=0` catches it.

## Measuring the pinned tallies - CLOSED 2026-07-27

ALL 14 FLOWN 2026-07-27 (`python run.py --tag ingame-batch`), against a DLL built and
provisioned from this branch. **All 14 PASS on attempt 1**, every verifier PASS or
SKIPPED, `batchComplete found=True failed=0 perCategory=1` on each.

WHAT THAT SETTLED, precisely. The `total=` values were already derivable statically
from the `[InGameTest]` attributes - that is what the source-sync gate does, and it
needs no flight. What the flights measured is the **passed / skipped SPLITS**, which
no static analysis predicts, because a run-time `InGameAssert.Skip` can move them at
any moment. Thirteen specs pin those splits as LITERALS, and `evaluate_expectations`
requires a required pattern to match, so a PASS means the runner printed the pinned
line token for token. Those thirteen derivations were all correct.

`H20` was the exception and is now CLOSED. Its pin was the loose interim form, so the
sweep's PASS proved only `total=2`, `failed=0` and `passed >= 1`, and its exact split
was in no artifact (collect-logs fires only on non-PASS, and the instance KSP.log was
overwritten by later scenarios in the same sweep). It was re-flown ALONE (59 s) so its
log survived to be read: `total=2 passed=2 failed=0 skipped=0`. The endpoint-overlap
probe fired, so the walkback path really executed. All 14 now pin whole off measured
lines. `H20`'s `skipped=0` is MEASURED rather than derivable - a fixture change to a
taller or elevated host can move the collider geometry the overlap probe depends on
and legitimately make it skip.

MEASURED COST, and it is far cheaper than this runbook estimated. **805 s (~13.4 min)
for all 14**, 49-71 s each. The per-scenario estimates below were 4-10 min, i.e. 5-8x
too high - they were extrapolated from the mission-flying scenarios rather than from
seam-only ones, and a batch-only scenario is dominated by KSP boot plus save load,
not by the batch. For scale: `B13` alone is a measured 2,825 s. Kept here rather than
corrected in place, as the record of how badly a boot-cost guess can miss.

The ORDER below is retained because it is still the right order to re-fly in after a
change, for the reasons given.

| # | Scenario | Why this position | Rough wall time |
|---|---|---|---|
| 1 | `H13-ksp-api-smoke` | FIRST, always. It is the fixture canary: if `scene=FLIGHT` is wrong for `gloops-airshow`, all 14 pins are wrong the same way and every later run is wasted. A red here reads `passed=4 skipped=2` and names the real scene | est ~4 min, MEASURED 50 s |
| 2 | `H7-trajectory-math` | Cheapest real category and fully scene-agnostic, so it isolates "the batch mechanism works" from "the scene is right" | ~4 min |
| 3 | `H14-corpus-data-health` | FIRST corpus-injecting run. Confirms the 272 count still holds on the current profile before three more specs depend on it | ~6 min |
| 4 | `H8-spawn-rotation` | Largest whole-tally pin (10) and a FLIGHT-scoped-only category, so it is the real test of the scene inference | ~5 min |
| 5 | `H9-incomplete-ballistic` | 8 tests, self-contained | ~5 min |
| 6 | `H10-finalize-backfill` | 7 tests, self-contained | ~5 min |
| 7 | `H11-pipeline-anchor` | 7 coroutine tests that yield across frames - the first one where the batch itself takes real time. Re-time the budget against this run | ~7 min |
| 8 | `H12-switch-segment` | 6 tests, Harmony prefix gate | ~5 min |
| 9 | `H18-pipeline-smoothing` | 4 tests plus the `asserted=5 of 5` GameEvents line, a second pinned contract to confirm | ~5 min |
| 10 | `H19-recording-finalization` | 3 tests, self-contained | ~5 min |
| 11 | `H17-flight-integration` | Corpus-backed; confirm from the log that `GhostPositionMatchesGeographic` actually found a surface recording rather than silently bailing | ~6 min |
| 12 | `H15-corpus-ghost-visuals` | Heaviest batch in the group (a mesh per recording across 272). Most likely of the 14 to need a budget bump; re-time it | ~10 min |
| 13 | `H16-corpus-spawn-health` | Corpus-backed, 3 tests | ~6 min |
| 14 | `H20-eva-spawn-position` | ~~LAST, and the only one whose pin was expected to change~~ DONE: re-flown alone 2026-07-27 and pinned whole at `total=2 passed=2 failed=0 skipped=0`. Nothing to hand-edit here any more. If a re-fly ever reds this as `passed=1 skipped=1`, do NOT re-pin to match - that is the endpoint-overlap probe not firing, i.e. the HOST's collider geometry changed; fix the fixture or explain the change, because absorbing it into the pin silently retires the walkback assertion | est ~8 min, MEASURED 59 s |

Estimated at roughly 80 minutes for all 14; the 2026-07-27 sweep did it in **805 s
(13.4 min)** in one pass via `python harness/run.py --tag ingame-batch`. At that cost
the ordering matters much less than it would have at 80 minutes, and flying the whole
tag in one go is now the sensible default. Individual runs
(`python harness/run.py --id H13-ksp-api-smoke`, ~50 s) remain the right move when
re-confirming a single pin after a source change.

What to do with each result:

- **PASS** - the derivation held. Change the spec's "EVIDENCE STANDING - DERIVED FROM
  SOURCE, NEVER MEASURED" paragraph to say MEASURED, cite the run id, and record the
  measurement in `docs/dev/autotest-status.md`.
- **RED on the tally with a different `skipped=`** - a run-time `InGameAssert.Skip`
  fired that the source scan said was unreachable, or a helper grew one. Read the log
  for the skip message, then either fix the fixture so the precondition is met or
  re-pin with the derivation updated to explain the skip. Do NOT widen the pattern.
- **RED on `scene=`** - the fixture's LoadGame route is not what every spec here
  assumes. Fix it once, in all 14, in one commit.
- **RED on `recordings.count`** - for a corpus spec, the corpus size moved (re-derive
  and update `H5` / `S1.4` too). For a non-corpus spec, a test LEAKED a recording into
  the save, which is a genuine campaign-isolation finding: file it in
  `todo-and-known-bugs.md` rather than widening the bound.
