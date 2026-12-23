# Uninstall gap takeover: progress made while Parsek was uninstalled

Status: built (todo MID-CAREER-REINSTALL-GAP closed; Q1 closed by owner ruling 7, section 3; Q2 and R1
closed by owner ruling 8, section 2.1, narrowed by owner ruling 9 for results the timeline repeats after
the reinstall; the leftovers in section 4 are filed as their own todo items).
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
same probes the install seeds use; Verbose `deferring <category>: <reason>`). A takeover the cold
load's deferred walk leaves open is retried by one ledger walk a second, at most
`UninstallGapTakeover.RetryMaxAttempts` (10) times (`ParsekScenario.RetryOpenUninstallGapTakeover`,
pure `UninstallGapTakeover.DecideRetry`); still open after that, one Warn `takeover <id> still open
after N retry walk(s) (open=[...])` and the next load runs it again. While a category is pending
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
  target set at ResumeUT lacks, that set taken with every effective research row at or before
  ResumeUT whether or not a walk has marked it affordable (the takeover runs at the walk's top, so on a
  cold load no row is walked yet) (no tech baseline: nothing to take over, the patch never re-locks).
- **Facilities.** One `FacilityUpgrade` row, cost 0, per facility stock holds above the ledger's level
  at ResumeUT (its latest upgrade row, else its install level, else 1). A facility below it: one Warn,
  no row (stock has no downgrade). Stock's level is its registered building's; a facility with no
  building registered (the Space Center registers them only once its facility objects start, after
  the load's walks; the flight scene has none) reads the `lvl` its `ProtoUpgradeable` keeps from the
  save's `ScenarioUpgradeableFacilities` node, stock's own `ProtoUpgradeable.GetLevel` fallback
  (`StockFacilityLevels.ResolveLedgerLevels`, which the install baseline's capture also reads
  through). No facility at all, or one with neither, defers.
- **Buildings** (part of the facilities category). For a building whose last ledger destruction or
  repair row at or before ResumeUT is dated at or before the last Parsek save and contradicts stock:
  one `FacilityRepair` row, cost 0 (repaired in the gap; the price is in the funds change), or one
  `FacilityDestruction` row (destroyed in the gap). Otherwise the live building patch would knock the
  first down again and repair the second for free. A committed row inside the gap counts as it is
  (ruling 8); a building with no row is never patched and gets none. Stock's state is read like
  `ProtoDestructible.GetDamage`: the registered building's flag, else the `intact` value of the save's
  `ScenarioDestructibles` node (`StockBuildingStates`); while that scenario holds nothing, and only
  when a ledger row needs the answer, the category defers. Tests: `GapBuildingTakeoverTests`.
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

### 2.1 Results the gap repeated (owner rulings 8 and 9, 2026-12-18, close Q2 and R1)

When the gap reached a result a committed row dated after the last Parsek save also has (the save
was behind its committed timeline when Parsek was removed), the timeline's version counts: the gap's
copy is not taken over, the reward stock paid for it is removed where Parsek can tell its amount, and
what stock charged for it (tech, facility, strategy setup, hire) stays spent. "A later committed row"
is any row dated after `LastParsekSaveUT` that is not a takeover row
(`UninstallGapTakeover.IsLaterCommittedRow`), inside the gap or after the reinstall.

What the pools did without it (`GapDuplicateRewardPoolTests`, the real walk and the real
`StockPoolReference` measure and commit the way `KspStatePatcher.PatchFunds` composes them, through
the gap load's non-authoritative first measure):

- (a) committed row dated inside the gap (after the last save, before the reinstall), the gap earned
  the same reward: the last patch before the gap counted the row as a committed future (not stepped),
  so the reinstall walk pays it through the write while the gap's copy, which stock did pay, is the
  kept leak. **It is paid twice**: the expectation that it nets out does not hold.
- (b) committed row dated after the reinstall (say 800, gap earned it at 400, reinstall at 500): the
  gap's copy is kept as the leak at 500 and the row pays again when the clock crosses 800. Paid twice.

The fix files, at `ResumeUT`, one negative `StockPoolAdjustment` per pool carrying the takeover id and
written `LedgerRowWriter.ParsekAuthored` (`UninstallGapTakeover.BuildDuplicateRemovalRows`,
`LedgerOrchestrator.FileGapDuplicateRemovals`): the pool reference never steps a Parsek-authored row
as a stock payment, so the removal reaches the pool through the write. Both cases then pay once, and
it holds whether the removal is filed before or after the pool's first measure. In (b) the pool
drops by the reward at the reinstall and the committed row pays it at its own UT. Reputation is
removed through stock's curve at the live reputation (`GapReputationCurveAt`; nominal when unread).
One Info line per category with the amounts and a bounded id sample (`<category>: removed the
reward stock paid in the gap for N result(s) the timeline pays (owner ruling 8) ...`), and one Info
line per category counting the duplicates (`... the timeline's version counts, the gap's copy is not
taken over [and what stock charged for it stays spent]`), which replaced the old Verbose Q2 count.

The same removal covers a contract stock accepted in the gap (todo GAP-DUP-CONTRACT-ADVANCE). Stock
pays the advance at the accept (`Contract.AwardAdvance`, the amount stays in `FundsAdvance`) and a
parameter's reward at its completion (`ContractParameter.AwardCompletion`, which zeroes the amounts
after paying). When a committed row dated after the last Parsek save accepts the same contract with a
nonzero advance and stock's accept date is after that save (or unknown), stock's `FundsAdvance` is
removed (`<guid>/advance`); when a committed parameter row dated after the last Parsek save completes a
parameter stock completed in the gap, that row's own funds, science and reputation are removed
(`<guid>/<parameter id>`), unless the takeover files the contract's outcome at ResumeUT and the row is
dated after it: the walk counts no parameter row after a contract's first outcome (ruling 9), so that
row pays nothing and nothing is removed for it. Nothing is removed either for a parameter an effective
row at or before the last Parsek save already credits (stock paid it before the gap) or when an
outcome row of the contract is dated before the committed parameter row (the walk does not pay that
row). `UninstallGapTakeover.SelectContractAcceptDuplicateRewards`
over stock's accepted contracts (Active and finished, `ContractSystem.Contracts` and
`ContractsFinished`); an unreadable list removes nothing and holds nothing back. The amounts join the
contracts category's removal line above.

**Owner ruling 9 (V, 2026-12-18 17:30Z, final): the gap's state is kept now.** When the gap
researched a tech node, upgraded a facility, completed, failed or cancelled a contract, or changed a
strategy that a committed row dated AFTER the reinstall (after ResumeUT) also does, the takeover files
the gap's result at ResumeUT as it would without the duplicate: the node stays researched, the facility
stays at the gap's level, the contract stays finished as stock has it, the strategy stays as stock has
it. The timeline's later row then costs nothing and changes nothing, through the walk's own
once-per-identity rules (earliest charge wins): the takeover row is captured at the reinstall, after
every committed row, so the purchase state rule (`PurchaseStateRule`, design 3.15 step 6) leaves the
later tech or facility row not counted (`PurchaseAlreadyOwned`, no cost, no level change); the contract
module counts a contract's first outcome only (a later completion `ContractAlreadyCompleted`, a later
fail or cancel `ContractOutcomeAfterEnd`, its parameter rows after the kept completion not counted);
and `StrategiesModule.MarkTakeoverRepeats` (the strategy pre-pass, before any module dispatches a row)
marks a later activation of a strategy whose activation in force is a takeover row captured after it
`PurchaseAlreadyOwned`, so the funds, science and reputation setup costs are not charged and the
takeover's activation (stock's commitment) stays; a later deactivation of a strategy a takeover row
ended changes nothing (Verbose, no Warn). Rewards: the gap's completion is now the earliest, so stock's
completion reward stays paid and the timeline's later completion pays nothing; no removal row is filed
for a contract the takeover finishes (every reward paid once, `GapKeptNowTests` through the real walk
and pool reference). Kept now, the timeline's later cost is no longer held back in advance either. One
Info line per category (`<category>: kept the gap's result now for N result(s) a committed row dated
after the reinstall also has (owner ruling 9) ... ids=[...]`; `SelectStats.KeptNowIds`). This replaced
the ruling 8 hold, under which such a contract was put back Active, and such a node or facility level
taken back, until the timeline's row (todo GAP-DUP-STOCK-HOLDS-UNTIL-ROW). A committed row dated at or
before ResumeUT keeps ruling 8 (the walk at ResumeUT already holds its result). No reorder case exists:
going back to before the reinstall is refused (ruling 7, section 3), so no walk sees the timeline's row
before the kept one.

Per category:

- **Contracts.** A ledger-Active contract the committed timeline ends after the reinstall (complete,
  fail or cancel row) gets the gap's outcome row at ResumeUT (ruling 9 above). The reward removed is
  stock's own completion reward (`FundsCompletion`, `ScienceCompletion`, `ReputationCompletion` of the
  finished contract) for every contract stock holds Completed whose later committed row ends it, unless
  stock dates the finish at or before the last Parsek save, or the ledger holds it Active at ResumeUT
  (its gap completion is kept and is the earliest, ruling 9) (`SelectContractDuplicateRewards`). So the
  removal stays for a contract the timeline ends inside the gap, or accepts and ends after the reinstall.
  A gap failure's penalty is a cost and stays spent.
- **Milestones.** The reward removed is the earliest later committed row's credited amounts for each
  one-shot node complete in stock that no row at or before the last save credits and the progress
  seed does not hold (`SelectMilestoneDuplicateRewards`). While the milestones (or subjects) category
  is pending, `CommittedMilestoneReach.Apply` marks nothing (`SkipPatchWhilePending`), so the
  takeover reads only what stock itself completed.
- **Science subjects.** The gap's gain per subject is measured against the rows up to the last save
  only; the part later committed rows also credit, `min(gain, their science)`, is removed from the
  science pool (`SelectSubjectDuplicateRewards`). The subject takeover row keeps carrying the rest.
- **Tech, facilities, strategies.** A node an effective row researches after the reinstall, a
  facility level an effective row upgrades to after it (above the ledger's level at ResumeUT, up to the
  gap's level), and a strategy change an effective row makes after it are taken over at ResumeUT and
  kept now (ruling 9): what stock charged in the gap stays spent and the timeline's row charges
  nothing. A node, level or change the timeline reaches inside the gap is already in the walk at
  ResumeUT and is not taken over again (ruling 8).
- **Kerbals.** A crew kerbal stock holds Dead or Missing at the reinstall whom a later committed
  flight uses (an effective `KerbalAssignment` row of a recording dated after the last save) died in
  the gap and stays dead from it on: the record lists him (`deadInGap`, `SelectKerbalsDeadInGap`, one
  Info line each), and every spawn of a snapshot carrying him, his EVA recording included, is refused
  (`VesselSpawner.IsSpawnRefusedForGapDeadCrew` in `ShouldBlockSpawnForDeadCrewInSnapshot`, settled
  as an abandoned spawn; one Info `Spawn refused (...)` line), so that flight only replays; the
  spawn's Missing rescue skips him.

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
  `<category>Count`, repeated `deadInGap` (ruling 8); sparse GameAction key `takeover`. An older build ignores all three (R7).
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
- **A vessel already flying when Parsek is installed (owner ruling 2026-12-18).** Its first recorded
  flight has no launch to go back to, so it gets no Rewind to Launch and no Mission Rewatch. The
  reason shown is "This ship was already flying before Parsek recorded it, so there is no launch to
  go back to" (`RewindLauncher.FlewBeforeRecordingReason`).

Tests: `ReinstallGoBackGateTests` (ruling 7: every way back), `GapDuplicateRewardPoolTests` (ruling 8:
cases (a) and (b) through the real walk and pool reference, with and without the removal),
`GapKeptNowTests` (ruling 9 per category: the selections, the walk and the funds pool for a contract
completion, a contract fail, a facility, tech and a strategy activation and deactivation, the log line,
and the ruling 7 refusal that rules out a reorder case),
`GapDuplicateSelectTests` (ruling 8 per category, the removal rows, dead-in-gap kerbals and their
spawn refusal), `UninstallGapDetectorTests` (decisions, stamp writer and restamps under de-DE, arming, record
round trip, patch gates, PrePass hold, R3 classifier), `UninstallGapTakeoverSelectTests` (every
category's selection, duplicates, the Timeline text and folding), the OnLoad / OnSave step and
characterization pins, `LoadReconcilePolicyTests`, `GameActionSaveRoundTripTests` (the `takeover`
key), and the harness builder cells.

## 4. Risks, open questions and limits

- **Q1 (closed, owner ruling 7):** going back to before the latest reinstall is refused (section 3).
- **Q2 (closed, owner rulings 8 and 9):** the timeline's version counts, except that a tech node,
  facility level, contract ending or strategy change the timeline repeats after the reinstall keeps
  the gap's state now (section 2.1).
- **R1 (closed, owner ruling 8):** the double pay is real in both cases (a) and (b) and is removed
  where the amount is known (section 2.1).
- Ruling 8 leftovers (each filed as a small todo item): a contract's advance stock paid at a gap
  accept of the same contract a committed row accepts, and its parameter rewards, are removed since
  todo GAP-DUP-CONTRACT-ADVANCE (section 2.1); the hold of a contract, tech node or facility level until the timeline's row (todo
  GAP-DUP-STOCK-HOLDS-UNTIL-ROW) is gone with ruling 9, except for a contract stock accepted and
  finished inside the gap that the timeline accepts after the reinstall (no gap outcome is filed for
  it, the timeline's accept and ending count, its gap reward removed); the reputation removal reads the curve at the live reputation, an
  approximation of where stock applied it; a gap-dead kerbal stock later respawns (Missing with
  respawn on) is not made dead again, only kept off the committed flight's spawn. (The chain tip and
  Space Center spawn of an EVA recording of a gap-dead kerbal are refused since todo
  GAP-DUP-EVA-SPAWN-PATHS.)
- R2 (built as recommended): a gap load never writes a pool down, even with a Re-Fly marker, merge
  journal or zombie attempt in the save.
- R4: a save written before the stamp existed gets no takeover (the pre-W11 losses remain for it).
- R6: a session whose cold load faulted writes the node verbatim, so the next good cold load reads a
  gap and takes it over. Accepted.
- R8: an in-session F9 into a quicksave written during the gap is not detected. Accepted.
- Not built (todo GAP-TAKEOVER-REMAINING): world-record milestone thresholds paid in the gap (only
  one-shot nodes are taken over); a Warn for a ledger-named kerbal found dead whom no later
  committed flight uses; the kerbal patch is not held while the kerbals category is pending; a Mission Rewatch is not restamped (its
  load is in-session). Every adjustment filed while any takeover is open carries the id, not only the
  first per pool.
