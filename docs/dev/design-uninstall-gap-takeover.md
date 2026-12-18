# Uninstall gap takeover: progress made while Parsek was uninstalled

Status: built (todo MID-CAREER-REINSTALL-GAP, still open for Q2 / R1 in section 4; Q1 closed by owner
ruling 7, section 3).
Owner rulings (2026-12-18): progress made while Parsek was uninstalled is taken over at the reinstall,
the same rule as a first install; it is adopted at the reinstall moment (ResumeUT) and nothing before
it is rewritten; earned value is never reduced after the fact; no time-travel paradoxes; a spending
is charged once per identity.

A save that already holds Parsek data is not a first install, so the install-time takeovers
(`PRE_LEDGER_*` seeds, `CONTRACT_ADOPTION`, the install levels) never run again for it. Without this
feature, the first cold load after a reinstall wrote stock back to what the ledger knew: a contract
accepted in the gap was removed, an upgrade bought in the gap could fall back, gap milestones were
un-achieved and the pools could be written down. This document describes what runs instead.

Code: `Controllers/UninstallGapDetector.cs` (detection, arming), `Controllers/ParsekScenario.UninstallGap.cs`
(the cold OnLoad phase and the restored-tree hold), `GameActions/SavedAtUTStamp.cs` (the stamp),
`GameActions/UninstallGapTakeover.cs` (the record, `GapTakeoverRecord`, and the patch gates),
`GameActions/UninstallGapTakeover.Select.cs` (pure per-category selections),
`GameActions/LedgerOrchestrator.UninstallGapTakeover.cs` (the runner and its live readers).

## 1. Detection

Every `ParsekScenario.OnSave` writes `savedAtUT` on the PARSEK node (save phase `saved-at-ut`): the
UT of the flightState the save holds (`Game.Updated` builds the flightState before the scenario
modules save), `"R"` invariant, skipped when not finite. A save written by plain KSP after Parsek was
removed carries the PARSEK node verbatim, so its `savedAtUT` is the last save Parsek wrote while the
save's own UT moved on.

The cold OnLoad phase `uninstall-gap-detect` (`ParsekScenario.OnLoadPhaseUninstallGapDetect`) runs in
the Cold branch after the ledger, the stock pool reference and the mission reconcile have loaded and
before the cold active-tree restore (it must be armed before that restore, see R3, and before any walk
can measure a pool). `UninstallGapDetector.Decide` is pure: a gap exists only on a Cold load, not
inert, not a fresh start, ledger not held unreadable, with a parseable `savedAtUT` stamp and the
loaded save's UT more than 1 s after it. Every other case is "no gap" with a grep-stable reason
(`not-cold`, `inert`, `fresh-start`, `ledger-held`, `no-stamp`, `stamp-unparseable`,
`saveUT-not-after-stamp`), logged Verbose. `LoadReconcilePolicy` carries the category
`UninstallGapDetection` (Cold: run; every in-session kind: skip). A save with no stamp (written before
this feature) gets no takeover (R4).

Writers that move a save's UT without OnSave restamp it, so they are not read as a gap:
- the plain rewind's wind-back (`RewindLauncher`, after `WindBackFlightStateUT`: `SavedAtUTStamp.Restamp`
  to the adjusted UT, only when the key is present);
- the Discard Re-fly splice (`RevertInterceptor.SpliceLiveParsekScenarioNode`) keeps the landed file's
  own `savedAtUT` instead of the live node's;
- the harness fixture builders that move a save's UT (`harness/tools/build_career_same_name_pad.py`,
  `build_far_watch_pod_fixtures.py`), with harness/lib cells.

A save editor that raises UT without Parsek is read as a gap and taken over, which is the right
answer for it (R5).

## 2. The takeover record and the categories

`UninstallGapDetector.Arm` builds one `GapTakeoverRecord` per detected gap: `Id`, `ResumeUT` (the loaded
save's UT), `LastParsekSaveUT` (the stamp) and a captured flag and row count per category. A category
the game mode does not have (contracts, tech, facilities, strategies and the pools outside Career, for
example) is marked captured at arming. The phase adds the record to the ledger
(`Ledger.AddGapTakeover`); a new gap first closes an older record's remaining categories. The record
is saved in the ledger file (section 3), so a takeover a load could not finish resumes at the next load.

Every row the takeover files is dated `ResumeUT`, untagged (Space Center, no recording), carries the
sparse key `takeover = <Id>` (`GameAction.TakeoverId`), and is added with `LedgerRowWriter.StockApplied`.
Rows carry no pool value except subject science: whatever stock paid or charged in the gap is in the
pools' change (below), so nothing is paid twice. A rewind to before ResumeUT sees the rows as a
committed future, and the clock reaching ResumeUT applies them again.

Runner: `LedgerOrchestrator.EnsureUninstallGapTakeover`, called from `PrepareRecalculationWalk` after
the pre-ledger seeds, from the contract patch (stock's contracts are loaded there) and from the
`StrategySystem.LoadStrategies` postfix. Each category defers on its own stock readiness probe (the
same probes the install seeds use; Verbose `deferring <category>: <reason>`), and while it is pending
its patch writes nothing (`UninstallGapTakeover.SkipPatchWhilePending`: tech, per-subject science,
facilities, milestones, strategies; the contract patch returns early). "What the ledger holds at
ResumeUT" is the effective ledger at or before ResumeUT; "named by the ledger" is any row in any state.

- **Contracts.** Accepted in the gap: the install adoption's own selection (`SelectContractAdoptions`)
  dated `ResumeUT`, with its snapshot. Ledger-Active at ResumeUT and finished in stock: Completed ->
  `ContractComplete`, Failed / DeadlineExpired -> `ContractFail`, Cancelled -> `ContractCancel`, every
  reward and penalty 0. Ledger-Active and in neither stock list: `ContractCancel`, unless its contract
  type is no longer registered (a removed mod keeps today's skip). `ContractsModule` untracks a
  contract on a takeover terminal row whatever the deadline and never runs a reward take-back on it.
  Contracts accepted and finished inside the gap file nothing.
- **Tech.** One `ScienceSpending` row, cost 0, per node stock holds researched that the tech patch's
  target set at ResumeUT lacks (no tech baseline: nothing to take over, the patch never re-locks).
- **Facilities.** One `FacilityUpgrade` row, cost 0, per facility stock holds above the ledger's level
  at ResumeUT (its latest upgrade row, else its install level, else 1). A facility below it: one Warn,
  no row (stock has no downgrade).
- **Milestones.** One `MilestoneAchievement` row, rewards 0, per one-shot progress node complete in
  stock that neither the progress seed nor any row or captured event knows.
- **Science subjects.** One `ScienceEarning` row per subject whose live science exceeds the subject
  seed plus every row and pending capture by more than `PreLedgerSubjectSeed.MinSeedScience`, carrying
  that amount. It is stock-applied at or before the patch's now, so the pool reference steps it and the
  science pool change shrinks by the same amount.
- **Strategies.** For a strategy the ledger manages (a row names it), stock-active and ledger-inactive
  at ResumeUT -> `StrategyActivate` with stock's commitment and no setup cost; the reverse ->
  `StrategyDeactivate`. Unmanaged strategies stay stock's. Captured only once stock's list is loaded.
- **Kerbals.** One `KerbalHire` row, hire cost 0, with his stats, per Available or Assigned crew kerbal
  no row, baseline or known name holds (hired in the gap).
- **Funds, science, reputation.** No new rows of their own. The first measured patch of each pool
  after arming files the pool's change as its `StockPoolAdjustment` (a leak kept), and that measurement
  is never authoritative (R2), so the gap is never written down. Every adjustment filed while a
  takeover is open carries its id and draws no drawdown toast. The pool is captured at that measure.

Transient write-down hold: while the contracts category is pending, `ContractsModule.PrePass` holds a
synthetic `ContractFail` whose deadline lies after `LastParsekSaveUT` (stock settled it in the gap;
`IsDeadlineHeldForGapTakeover`), with one Info line counting the held fails.

One Info line per category (`took over <category> for <id> at ut=...: <counters> ids=[...]`, a bounded
sample), and one Info `takeover <id> complete` once every category is captured.

## 3. Re-Fly, recording, Timeline, save format

- **Re-Fly session (R2).** A gap load closes an open Re-Fly session marker (`uninstall-gap`); a merge
  journal still drives forward through its finisher (logged).
- **Active tree (R3).** When the cold load restores an active tree that was recording before the gap,
  it is not resumed: the restored tree is committed through the outside-flight auto-commit, ghost-only
  (reason `uninstall-gap`, in FLIGHT as well), so nothing after the gap is attributed to it.
- **Timeline.** One row at ResumeUT per takeover, built from the rows carrying its id (those rows are
  folded into it): `Parsek resumed: +48.2k funds, +120 science, -3 reputation; took over 3 contracts,
  2 tech, 1 upgrade` (`TimelineEntryDisplay.GetGapTakeoverText`; zero amounts and empty counts left
  out; no row when nothing changed). No screen message.
- **Save format (additive, no version bump).** PARSEK node key `savedAtUT`; ledger-file child
  `GAP_TAKEOVER` (0..n): `id`, `resumeUT`, `lastParsekSaveUT`, `captured`, `<category>Captured`,
  `<category>Count`; sparse GameAction key `takeover`. An older build ignores all three (R7).
- **Going back to before a reinstall (owner ruling 7, 2026-12-18, closes Q1).** Blocked like going
  back to before a first install. Every way of returning the world to a UT before the latest
  reinstall (`Ledger.LatestReinstallUT`, the latest takeover's ResumeUT, NaN when none; pure test
  `UninstallGapTakeover.IsBeforeReinstall`, 1 ms slack) is refused with one reason, "Parsek was
  removed and reinstalled after this point, so you can't go back to before the reinstall"
  (`UninstallGapTakeover.BeforeReinstallReason`), in the slot that already shows that control's
  refusal: Rewind to Launch whose launch save (its owner's start) is dated before it
  (`RewindLauncher.CanRewind` / `CanRewindPreFileCheck`, after the no-save check, before the
  reasons the player can clear; `InitiateRewind` refuses again before anything is touched), the
  career start (`InitiateRewindToCareerStart`, and `WarpToTimeController.ResolveRewindTarget` leaves
  it and every launch save before the reinstall out), Re-Fly points dated before it
  (`RewindInvoker.CanInvoke`, so the Recordings / Missions / Timeline Fly buttons and the test seam),
  the Re-Fly Retry (`RevertInterceptor.RetryHandler`), and Warp to time to a date before it
  (`WarpToTimeMath.DecideWarpPlan` -> Unreachable, the Timeline and the seam). A launch save written
  just after the reinstall winds back its lead time no further than ResumeUT
  (`UninstallGapTakeover.ClampWindBackToReinstall`). Each refusal logs one rate-limited Info line
  (`refused going back to ut=... (<what>): before the latest reinstall at ut=...`). Playback is
  untouched. A Mission Rewatch stays allowed (`allowBeforeReinstall`): it is a visit that restores the
  save afterwards. Not covered: stock's own Load Game or F9 of a save made before the gap (not a
  Parsek control; R8 below). With this rule the review's B1 (a ledger cut before ResumeUT failing a
  gap-completed contract again) and B2 (zero-value takeover rows and the anonymous leak defeating
  once-per-identity after a rewind across ResumeUT) are unreachable: both need the clock moved back
  past the reinstall (`ReinstallGoBackGateTests`, including a defensive cell over every way back).

Tests: `ReinstallGoBackGateTests` (ruling 7: every way back), `UninstallGapDetectorTests` (decisions, stamp writer and restamps under de-DE, arming, record
round trip, patch gates, PrePass hold, R3 classifier), `UninstallGapTakeoverSelectTests` (every
category's selection, duplicates, the Timeline text and folding), the OnLoad / OnSave step and
characterization pins, `LoadReconcilePolicyTests`, `GameActionSaveRoundTripTests` (the `takeover`
key), and the harness builder cells.

## 4. Risks, open questions and limits

- **Q1 (closed, owner ruling 7):** going back to before the latest reinstall is refused (section 3).
- **Q2 (owner):** a committed future row dated inside the gap that names what the gap also gained (the
  save was behind its committed timeline when Parsek was removed). Today the committed row stands, the
  gap's copy is not taken over, and each category logs one Verbose line counting such duplicates.
- **R1 (owner):** in that same case a committed row inside the gap pays its reward when the clock
  crosses it, on top of what stock paid for the gap's copy (in the pool change), so a reward can be
  paid twice. Not handled.
- R2 (built as recommended): a gap load never writes a pool down, even with a Re-Fly marker, merge
  journal or zombie attempt in the save.
- R4: a save written before the stamp existed gets no takeover (the pre-W11 losses remain for it).
- R6: a session whose cold load faulted writes the node verbatim, so the next good cold load reads a
  gap and takes it over. Accepted.
- R8: an in-session F9 into a quicksave written during the gap is not detected. Accepted.
- Not built: building destruction and repair; world-record milestone thresholds paid in the gap (only
  one-shot nodes are taken over); a Warn for a ledger-named kerbal found dead or missing; the kerbal
  patch is not held while the kerbals category is pending; a Mission Rewatch is not restamped (its
  load is in-session). Every adjustment filed while any takeover is open carries the id, not only the
  first per pool.
