# Plan: put back the switch link 1.0.5 dropped (old saves)

> Archived 2026-12-23: the repair is on main; step 3 was closed as not to be built on 2026-12-22 (section 8).

Status: PLAN rev 2, 2026-12-18. Rev 1 (read on main adf18b5) went to the owner; his decision card of
2026-12-18 17:23Z ("Build the safe repair for games saved by 1.0.5?", answer "Build the safe repair")
is recorded in section 11 and binds rev 2. Rev 2 rewrites sections 4, 5, 6 and 7 for the safe form
(a ship whose repair could change a kerbal is skipped on stored data, a Re-Fly offer gate, a save
backup before the first repair, whole-load gates), marks Q2 option B as broken and section 8 / step 3
as not decided. Steps 1 and 2 are built on branch `claude/project-thread-5g96ul-switch-link-repair`.
Review follow-up (2026-12-18): the offer gate compares the classifier's offers before and after
(section 7), an active copy with its own link is kept and logged (rule 6), an in-session copy without
a committed copy waits for final rewind points (rule 4), the backup leaves Parsek's temp saves (7.1),
and a whole-load skip writes one line per tree (rule 4).
Todo `SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES` (from the struck `SWITCH-LINK-LOST-AT-COMMIT`); also
answers `HEAD-KEEPS-SWITCH-LINK-OF-LATER-PIECE` (section 8).
Starting point: the dropped load repair of PR 3284. Branch `switch-link-at-commit` is deleted; its
commits are still on GitHub by sha. The repair as first written is bdc4774aa6; the last state before
the drop, with the review follow-ups (supersede-row exclusion, Re-Fly start gate, step-order test),
is 1a6272339c3d5bbdb4e24bfd7c2ccddf83a1a052, and c6bcf8bc0a is the commit that removed it. Fetch:
`git fetch origin 1a6272339c3d5bbdb4e24bfd7c2ccddf83a1a052`, then `git show 1a6272339c:<path>`.
Files there: `Source/Parsek/Rewind/SplitParentLinks.cs` (`RestoreLostSwitchLinks`,
`LinkLostToNothing`, `LinkLostToAStaging`, `HasChildIn`), the three call sites in
`ParsekScenario.TreeLoad.cs` / `ParsekScenario.TreeRestore.cs`,
`Source/Parsek.Tests/SplitRuleV4JudgmentTests.SwitchLinkLoad.cs` (16 tests), the cut 1.0.5 save
`Source/Parsek.Tests/Fixtures/SwitchLink105/fw24/` (FW-24's red run `2026-12-16_2332`) with its
split rule pin rows and layout sweep entry, and the step-order cell
`EveryTreeLoadingKind_HasTheSupersedeRowsBeforeItsFirstTree`.

## 0. Problem

In Parsek 1.0.5, when the player flew on a ship from a saved mission (Tracking Station Fly, or a
switch to it) and that flight was saved, the ship's old recording lost its note saying "this ship
went on in that next flight" (`Recording.ChildBranchPointId`). 1.0.6 keeps the note for every new
flight (`TreeCommitService.KeepLiveChildLinks`, PR 3284). A game saved by 1.0.5 still has the lost
notes, and the player sees:

- A dropped probe that was later flown on and landed still offers a Re-Fly. Using it and merging
  also replaces the landing flight.
- The Missions row of a ship whose saved recording is a later piece of a chain ends at the end of
  its first flight (27..387 instead of 27..10887 on `bdock-relative-recorded`).
- A kerbal who died when a flown-on ship crashed, in a game with stock respawn on, is lost for
  good instead of coming back after the respawn time.
- Watching the ship's ghost does not go on into its next flight; the timeline and the tree-leaf
  spawn pass read the old recording as an end of the ship (todo `TREE-LEAF-SPAWN-RECOVERS-OWN-SHIP`
  met it as "a second leaf").
- Expected from code reading, pinned by step 1 before anything changes: flying the same ship on
  AGAIN in 1.0.6 can hang the new flight under the old recording once more, because the restore
  pick (`SwitchSegmentBuilder.WalkToTerminalLeaves`, `ParsekFlight.IsCommittedSpawnedRecordingRestorable`)
  still reads the old recording as the ship's last one. Then two flights name the old recording,
  which no rule can untangle (section 4, rule 5). An unrepaired save gets worse the more it is played.

## 1. What the commit fix already decided (binding for the repair)

From `SWITCH-LINK-LOST-AT-COMMIT` and `TreeCommitService.KeepLiveChildLinks`:

- Only the link is written. Nothing is inferred, no other field changes, no file is marked dirty.
- A row with a later chain piece is skipped (its line ends at that piece; `SplitRuleV4.HasChainSuccessor`).
- A row a supersede row names as replaced takes no link: its Re-Fly slot goes on in the recording
  that replaced it, and a link would lead the slot past it, close it and reap its rewind point.
- A ship Parsek put back has a new pid; every reader that looked for a same-pid child now takes the
  child of a switch continuation as the same vessel (`RecordingTree.ChildFliesVesselOn`). So a
  repaired row reads exactly as a 1.0.6 row after the same flight; the target of the repair is
  "the answer a 1.0.6 commit would have stored", not a new behaviour.

## 2. Affected saves and how to recognise the rows

A save is affected when 1.0.5 (the only release with split rule version 4 and without the commit
fix) committed a flight that flew on a ship whose saved recording was kept whole by
`AppendLaterFlightsOfVersion4Rows`. The row shapes:

- EMPTY: the row had no separation of its own; its link is now none.
- STALE: the row's link still names a staging inside the row (a `JointBreak`, `Breakup` or `Launch`
  branch point the ship flew on past, `RecordingTree.BranchTypeCanLeaveParentRecording`), which the
  live writer would have replaced.

Recognised by the row alone, never by the save's `parsekWrittenBy` stamp (it names only the last
writer, so a 1.0.5 save saved once by 1.0.6 before the repair ships would be missed): split rule
version 4, plus exactly one `VesselSwitchContinuation` branch point at or after the row's recorded
end (`PredictedEndingTakeover.ResolveRecordedEndUT`, 1 s tolerance) that names the row as a parent
and has a child in the tree, plus the link is EMPTY or STALE. The dropped repair found this shape in
the FW-24 save and in none of the 56 committed recording fixtures (`SplitParentLinksTests.RecordedFixtures`).

Not recognisable, so not repaired: the third flight of "ship, probe, ship" that 1.0.5 hung under the
ship's first recording (two flights name one row; section 4 rule 5 and Q4); a Re-Fly already merged
from a stale offer (its supersede rows are real history now); anything 1.0.5 deleted.

## 3. Readers of `Recording.ChildBranchPointId`

Grep of `Source/Parsek` on adf18b5: 71 files in 11 module folders (Controllers 20, Recording 18,
Rewind 9, Missions 7, InGameTests 5, Ghost 4, SwitchIntent 3, Crew 2, Core 1, Logistics 1,
Timeline 1). Answers are from code reading; step 1 pins every row marked "yes" in the last column
on the real saves before the repair exists, and step 2 flips exactly those pins.

"Now" is a 1.0.5 row today, EMPTY / STALE. "Repaired" is the same row with the link set to its
switch continuation, which is also what a 1.0.6 commit stores. "Later flight" is the child of that
switch continuation.

### 3.1 Readers whose answer changes

| Module | Reader | Asks | Now (EMPTY / STALE) | Repaired | Player sees |
|---|---|---|---|---|---|
| Rewind | `EffectiveState.WalkSlotVessel`, `EffectiveTipRecordingId`, `IsInSupersedeForwardTrail` | Re-Fly slot tip of the vessel | tip = old row / tip = old row | tip = later flight | yes: Re-Fly offer |
| Rewind | `UnfinishedFlightClassifier.TryQualify`, `HasBlockingDownstreamBranch`, candidate shapes | is the row an open Unfinished Flight | qualifies (stale offer) / blocked or qualifies by staging type | judged on the later flight: a landed or orbiting later flight closes it | yes: offer closes, reaper deletes the point and its file (Q3) |
| Rewind | `EffectiveState.BuildSubtreeClosureUncached`, `SupersedeCommit.AddSlotVesselWalkRecordingIds` | what a Re-Fly merge replaces | same-pid pass adds the later flight; a put-back ship (new pid) is missed / same | later flight always in | only on a merge; merge journal risk (section 6) |
| Rewind | `EffectiveState.CollectOwnVesselStretchBackward` | walk back from the later flight to the vessel's earlier rows | stops at the later flight | goes back into the old row | Re-Fly stretch; pinned |
| Rewind | `RewindSpawnScope.HasSamePidContinuationIn` | rewind refuses the old end's spawn | false / false | true | spawn after rewind refused by the link (today only by the superseded mark) |
| Crew | `KerbalsModule.ProcessAction` via `ResolveSplitHandoffUT` (`CollectSplitHandoffs` keys by the child's parent branch point) | does the old row's Aboard / Unknown hold end where the ship flew on | no handoff: open-ended hold; a later death with respawn on becomes permanent (`ResolveOpenEndedRespawnDeaths`) / same (the staging child does not carry him) | hold ends at the switch; the later death keeps its respawn (review probe: permanent=True -> False, until=1300) | yes: Kerbals window Lost -> back after respawn (Q2) |
| Ghost | `GhostPlaybackLogic.FindNextWatchTarget`, `FindChildBranchPoint`, `TryGetPendingWatchActivationUT` | where the watch goes at the row's end | no tree hop / hop into the staging's children (skipped: no same-pid child) | hands over to the later flight | yes: watch continues |
| Ghost | `GhostChainWalker.WalkToLeaf`, `TraceLineagePids` | the ghost chain's leaf and the lineage pids | leaf = old row / leaf = old row (continued past the staging) | leaf = later flight; a put-back ship's new pid joins the lineage | yes: which ghost stands for the ship |
| Ghost | `GhostPlaybackLogic.TryRejectSpawnForTreeShape`, `IsFinalSpawnSegment`, `IsEffectiveLeafForVessel`, `IsSwitchContinuationParentOfSameLaunch`, `TryGetContinuedPastChildBranch` | does the old end spawn a ship | refused by the safety net `IsNonLeafInTree` / effective leaf: refused only by `TerminalSpawnSupersededByRecordingId` | refused as a non-leaf | no change when the mark is set; STALE without the mark spawned a second ship (`SwitchLink_RealSave_TheOldEndDoesNotSpawn_OnTheLinkAlone`) |
| Controllers | `ParsekFlightPlaybackHost.FindChainPathRecordingAtUT` / `FindPreferredChildRecording` | which recording of the path plays at a UT | path ends at the row | goes on to the later flight | ghost path after the row's end |
| Controllers | `ParsekFlight.IsCommittedSpawnedRecordingRestorable`, `ParsekFlight.StashActiveTreeAsPendingLimbo` | restore and limbo targets for a Fly | old row is a candidate / candidate (effective leaf) | not a candidate, the later flight is | yes: where the next Fly hangs |
| SwitchIntent | `SwitchSegmentBuilder.WalkToTerminalLeaves`, `CreateSwitchContinuationSegment` | parent for a new switch segment | old row is a terminal leaf / walk enters the staging and finds no same-pid child | walk goes on to the later flight | yes: the mis-hang of section 0 |
| SwitchIntent | `SwitchSegmentAttempts.CollectSwitchSegmentSubtreeRecordingIds`, `SwitchSegmentBuilder.Relink.CollectRelinkForwardClosure` | scoped Discard set, relink closure | stops at the row | includes the later flight | scoped Discard of a 1.0.6 segment |
| SwitchIntent | `SwitchSegmentBuilder.Relink.TryRelink` | may an orphan segment take this row as parent | yes / no (`parent-has-branch`) | no | orphan relink at cold load; repair must run before it |
| Recording | `RecordingTree.IsVesselLineEnd`, `IsLeafForLeafQueries`, `IsSpawnableLeaf`, `GetSpawnableLeaves`, `IsLeafForDestructionGate`, `ChildFliesVesselOn` (flat) | is the row an end of its vessel line | yes / yes (line left open at the staging) | no | yes: tree-leaf spawn pass, destruction gate |
| Recording | `SplitRuleV4.PathSuccessors`, `LineEndIsNotABranchPoint`, `PieceEndReadsAsLineEnd`, `Successor` | vessel lines and fences | line ends at the row | line goes on into the later flight | yes: Missions row span; a v4 row is never re-cut (`SplitRuleV4.MergeRefusal`) |
| Recording | `PredictedTakeoverLeaf.ResolveInTree` | which row a live ship's predicted ending reads from | old row is a candidate | skipped | possible, pinned |
| Recording | `TreeCommitService.FindCommittedPredictedMergePartner` | other-tree merge partner candidates | old row is a candidate (no link) | skipped | rare, pinned |
| Recording | `RecordingVisualClassifier.IsLeafRecordingForClassification` | leaf for the visual class | leaf / leaf | not a leaf | icon class of the row, pinned |
| Recording | `AnchorDetector.SharesReplayPoint` | do two rows share a branch point | row and later flight share only through the later flight's parent link | also through the row's link | none expected (recording-time anchor choice) |
| Missions | `MissionEventDigest.AddTerminalRows` | terminal event at the row's end | yes (e.g. "Orbiting" at the first flight's end) / no (line open) | no | yes: Missions event list |
| Missions | `MissionStructureList.ScienceData.AddDataAboardSteps` | "data aboard" step at the leg's end | listed / not listed | not listed | yes, EMPTY only |
| Missions | `StationApproachPlanBuilder.CollectAfterDockMembers` | members after a dock | stops at the row | includes the later flight | station approach plan |
| Missions | `MissionCrossTreeDock.FindBranchSuccessor` | successor for a cross-tree dock link | none / staging child | later flight | cross-tree dock rows |
| Logistics | `RouteBackingMission.FindChildBranchPoint` | branch point the row ends at | the switch continuation by its parent list / the staging | the switch continuation | STALE only: route built from such a mission |
| Controllers | `ParsekScenario.IsTerminalEventTarget` | which row a ship's later recovery or destruction is booked on | old row is a target | not a target, the later flight is | yes when the ship is recovered or lost |
| Controllers | `CoexistingTreeSiblingSpawn.PersistsPastEnd` | does the row's ship stay in the world past its end | yes / no | no | spawn overlap exemption, minor |
| Controllers | `WatchWarpCapController.CollectMoments` | warp-cap moments of a watched row | none from the link / the staging's moment | the switch has no moment; the STALE staging moment is gone, as for a 1.0.6 row | warp cap while watching, minor |
| Controllers | `ParsekScenario.CaptureQuicksaveTreeFacts` (`EndBranchUT`) | quickload resume facts | no end branch / staging UT | switch UT | quickload resume trim, pinned |
| Timeline | `TimelineBuilder.CollectRecordingEntries`, `HasSamePidTreeContinuation` | spawn row of a tree leaf | leaf: spawn row at the old end / effective leaf: same | continuation found: no spawn row | yes: timeline |

### 3.2 Readers whose answer does not change for these rows

- Writers and cleaners (they set, copy, move or clear the link; the repaired value goes through them
  like any 1.0.6 value): `ParsekFlightSplitBrancher` (`CreateSplitBranch`,
  `CreateSplitBranchFromBackgroundParent`, `CreateMergeBranch`), `ParsekFlight.SplitBranching`,
  `ParsekFlightPostSwitchAutoRecord`, `ParsekFlight.TerminalOrbit.PruneLeafRecordings`,
  `ParsekScenario.Trim.RemoveEmptyBranchPoints`, `BackgroundRecorder.SplitDetection.CloseParentRecording`,
  `CommittedListOptimizer.AssignSplitChildBranchPoint` / `SplitLaterFlightOffLiveCopy`,
  `RecordingOptimizer.MergeInto`, `Recording.ApplyPersistenceArtifactsFrom`,
  `RecordingTree.ClearRejectedRecordingReferences`, `RecordingTreeRecordCodec`, `SessionMerger`,
  `TreeCommitService.LaterFlightAppend` (`KeepLiveChildLinks` finds the link already set and skips),
  `TreeDiscardService.ClearRecordingBranchPointRefs`, `RecordingTreeSplitter.SplitOriginAtRewindUT`
  (moves a repaired link from HEAD to TIP like any), `MergeDialog.ReFlyDiscard.PruneSessionCreatedBranchPoints`,
  `SwitchSegmentAttempts.RepairBranchPointLinksAfterSegmentDiscard`, `SwitchSegmentBuilder`
  (segment write), `KerbalsModule.PrePass` (copies it into `RecordingMeta`).
- Live-recording only (the active recording or a split being recorded; a committed, closed row is
  never that recording): `ParsekFlight.Finalization` (both readers), `ParsekFlight.MergeFlow`
  (both), `ParsekFlight.TerminalOrbit.IsZeroPointLeaf` / `IsSinglePointDebrisLeafForState`,
  `BackgroundRecorder.SplitDetection.LogDebrisTtlEnd` (log), `DebrisParentStateGate` (comments).
- Answer already the same through another path: `RecordingTree.ChildFliesVesselOn` (branch-point
  form), `VesselIdentity.SwitchContinuationPairs` (also reads the branch point's parent list),
  `VesselIdentity.IsOpenLiveLeg` (the row has a terminal state), `SlotInteractionSeal.BuildOwnClosure`
  and `EffectiveState.CollectActiveSessionOwnedRecordingIds` (also by parent list),
  `GhostPlaybackLogic.IsNonLeafInTree` (by parent list), `IsContinuationOwnershipLeaf` (true both),
  `GhostChainWalker.IsTreeFullyTerminated` (the later flight is checked either way),
  `ParsekScenario.Trim.IsClosedBeforeCutoff` (terminal set), `ParsekScenario.HydrationRepair`
  (compares loaded with committed; both repaired, risk R7), `TreeCommitService.TreeReplaceDiff`
  (same, R7).
- Only when the end spawn runs, which the gate refuses for a repaired row: the
  breakup-continuous tests in `ParsekKSC.SpawnAtKscEnd`, `VesselSpawner.EndOfRecording`
  (`SpawnOrRecoverIfTooClose`, `SelectSpawnCoordinates`), `VesselSpawner.TerminalOrbit`.
- No effect for these shapes: `GhostPlaybackLogic.SeatDismount` (EVA only),
  `MissionProfileLines` (Boarded only), `RewatchJumpRows` (Docked / Boarded only),
  `RecordingOptimizer.CanAutoMerge` and `RecordingOptimizer.TailTrim` (an organized version-4 row is
  never merged or trimmed again), `CommittedListOptimizer.RunOptimizationSplitPass` (never re-cut),
  `SplitParentLinks.IsFlownPastOnLaterSegment` (chain pieces), `EffectiveState.AddOwnEvaKerbals` and
  `NamesLaterSplitSegmentOf` (kerbal and chain rows), `SupersedeCommit.TryResolveSlotByMarkerTarget`
  (the provisional), `MergeDialog.Commit` (`IsTerminalLinkedToParentBranch` also checks the parent
  list; `BuildDefaultVesselDecisions` logs it).
- Log text or comments only: `WatchModeController.FindNextWatchTarget`, `EffectiveState.TryResolveUnfinishedFlightRaw`,
  `TreeCommitService.ApplyRewindProvisionalMergeStates`, `Core/BranchPoint.cs`,
  `ForeignInventoryTransfer`, `GroundPartPlacement`, `ParsekScenario.TreeRestore` (comment),
  `KerbalsModule.cs` (field).
- InGameTests (5 files): test setup writes only.

## 4. The repair rule (rev 2, the safe form)

`LostSwitchLinkRepair.Run(tree, context)` (new file `Source/Parsek/Rewind/LostSwitchLinkRepair.cs`),
ported from `SplitParentLinks.RestoreLostSwitchLinks` of 1a6272339c with the owner's changes. It is a
type of its own, called only from `ParsekScenario`, so its references cannot close a cycle in the
architecture knot (section 9, R16: the dropped version, inside `SplitParentLinks`, raised the semantic
residue from 123 to 206).

1. Where: inside each of the three tree loads (`ParsekScenario.LoadRecordingTrees`,
   `TryRestorePendingTreeNode`, `TryRestoreActiveTreeNode`), right after
   `SplitParentLinks.RepairStaleParents` and before anything reads the tree, as in rev 1. The caller
   (`ParsekScenario.RestoreLostSwitchLinksOnLoad`) builds the context: the supersede rows, the
   load-level skip reason (rule 4), the committed copy of the tree for an active or pending copy
   (rule 6) and the backup (rule 7). An in-session load keeps the committed trees in memory and
   re-reads none of them.
2. Which rows: split rule version 4, no later chain piece, link EMPTY or STALE, and exactly one
   switch continuation at or after the recorded end that names the row as a parent and has a child
   in the tree (rev 1 section 2).
3. Left alone, one Info line each with the reason, decided again on every load from stored data
   only (nothing remembered between loads):
   - `replaced-by-a-re-fly`: a supersede row names the row as replaced.
   - `more-than-one`: more than one candidate switch continuation (owner Q4 = A).
   - `link-names-another-ending`: the link names anything else.
   - `crew-aboard`: the row or a child of its switch continuation carries a kerbal (section 5).
   - `crew-unknown`: neither snapshot of the row or of that child could be read.
   - `later-flight-replaced-by-a-re-fly`: a supersede row names the later flight or its tip.
   - `would-open-a-re-fly`, `re-fly-offer-stays-open`: the offer gate (section 7).
   - `committed-copy-keeps-it`: an active or pending copy whose committed copy is not linked (rule 6).
   - `copy-keeps-its-own-link`: an active or pending copy whose own writer already linked the row to
     a later flight while its committed copy names another one (rule 6); nothing is written.
4. Skipped for the whole load, one Info line per tree naming its rows
   (`lost switch links left tree=<id> rows=N reason=<r> recs=<ids>`, counted in the load summary):
   the load that starts a Re-Fly (`re-fly-starting`, `RewindInvokeContext.Pending`: its real
   supersede rows arrive after the trees), a load that carries an active Re-Fly session marker
   (`re-fly-session`), and a load that carries a merge journal (`merge-journal`, section 6). Rev 1
   scoped the journal to its tree; rev 2 skips the whole load, which is simpler and a superset. The
   next load after the session or the merge ends repairs. The same one line per tree skips an active
   or pending copy with no committed copy on an in-session load while step B of the in-session
   handoff has not yet merged memory's rewind points (`rewind-points-not-final`): such a copy runs
   the rule itself and its offer gate reads the rewind points, which are the save's list until step B
   runs after the tree restores. A copy with a committed copy only mirrors it and reads no point, so
   it goes on. A cold load has no step B. The next cold load repairs the copy.
5. Writes only `ChildBranchPointId`, in memory. No file is marked dirty; the next ordinary save
   writes it. A second load finds nothing. One Info line per repaired row with tree, row, old and new
   link and the branch point UT (InvariantCulture), and one summary line per tree load
   (`lost switch links: restored=N left=M`, the reasons counted).
6. An active or pending copy of a committed tree (the committed trees load first) takes the
   committed copy's answer: a row the committed copy links to the same switch continuation is linked,
   any other row is left (`committed-copy-keeps-it`). So the repair never makes a copy disagree with
   its committed tree (R7). They can still differ, as they did before the repair, where the copy's own
   writer set the link: a 1.0.5 save written while a restore attempt flew the ship on again (1.0.5 hung
   that flight under the same row) holds the committed row with no link and the attempt's copy linked
   to the second later flight; the load repairs the committed row to the first later flight, and the
   copy keeps its live link (the repair never changes a link it did not lose). They differ until the
   attempt merges (its copy replaces the committed tree) or is discarded (the committed tree stays);
   before the repair they differed too (none against the second flight). One Info line names the row
   (`copy-keeps-its-own-link`). A copy with no committed tree runs the rule itself (on an in-session
   load only once the rewind points are final, rule 4).
7. The save is backed up before the first write of a load (section 7.1). A backup that fails stops
   the repair of that tree with one Warn; nothing is written.

No save format change, no `SaveFormat` step, no golden folder (rev 1). No player-facing message.

### 4.1 The owner's exception to committed-row immutability

Owner rule 2026-12-03: a committed row is organized at its commit and later flying only appends.
The owner card of 2026-12-18 approves one exception: the load writes the lost link into old committed
rows once. Recorded in `docs/parsek-flight-recorder-design.md` 14.1 ("What a commit fixes").

## 5. Kerbals (owner Q2 = C)

The owner chose C: a ship whose repair would change any kerbal is not repaired and keeps every
symptom. No death, roster, ledger or contract change.

What the link changes for a kerbal: `KerbalsModule`'s only reader of the link is
`ResolveSplitHandoffUT` (`KerbalsModule.Walk.cs`), which ends the row's Aboard / Unknown hold at the
switch when a child of that switch continuation has a `KerbalAssignment` row for the same kerbal
(`CollectSplitHandoffs`, keyed by the child's parent branch point). Those rows come from the crew in
the recording's snapshots (`LedgerOrchestrator.ExtractCrewFromRecording`: ghost snapshot, else vessel
snapshot, else the EVA kerbal, names reverse-mapped through the crew replacements). So a handoff can
appear only when the row AND a child of its switch continuation both carry crew.

Built: the conservative form the second opinion recommended. A row is skipped when the row or any
child of its switch continuation carries crew on stored data (`crew-aboard`: a part `crew` value in
the vessel or ghost snapshot, an EVA kerbal, a positive start or end crew count, a crew end state),
or when neither snapshot of one of them was read (`crew-unknown`). The precise form (skip only when
both sides carry crew, or only when a shared kerbal's later row is Dead or Recovered) is not built:
it needs the stand-in reverse mapping to match names, and the cost of a miss is a paradox. In
practice every crewed ship is skipped and uncrewed ships (probes, uncrewed stations) are repaired;
lane FW-24's Kerbal X (Valentina and Bob aboard) is a skipped ship.

The decision reads stored data only and is made again on every load, so it holds across any number of
loads: the row keeps its lost link, the walk derives the same holds, a death recorded permanent stays
permanent.

Q2 option B (repair, but keep the death permanent through an in-memory set of repaired rows) is
broken and not built: the kerbal walk is re-derived on every recalculation, and after the first save
the link is stored in the row while the in-memory set is empty on the next load, so the second load
would bring the kerbal back. A permanent death must never come back (owner safety rule).

## 6. A merge journal 1.0.5 left mid-merge

Unchanged reason (rev 1): the finisher recomputes the supersede closure, which follows the link. Rev 2
skips the whole load while a merge journal is present (rule 4); the finisher completes the merge as
1.0.5 began it, its supersede rows then exclude the replaced row (rule 3), and the next load repairs
the rest.

## 7. Rewind points and the Re-Fly offer (owner Q3)

Owner: the stale offer closes, exactly as after the same flight in 1.0.6; the offer stays open if the
later flight really did crash. Second opinion: the repair must not open an offer that is not open
today, and must not change an offer other than closing the stale one.

How an offer is open: `EffectiveState.IsUnfinishedFlight` needs the classifier AND the slot's tip
`MergeState == CommittedProvisional`; the reaper reaps a point when every slot tip is `Immutable`. The
link moves the tip of every slot that reaches the row from the row (H) to the tip of the later flight
(T, `EffectiveState.WalkSlotVessel` over the tree with the link set). The gate has two halves, both
must pass:

1. The classifier comparison (the owner rule itself): the offers the tree shows with the link set
   must be a subset of the offers it shows with the row's current link. An offer never opens; an
   offer may only close. Each side is decided the way `EffectiveState.IsUnfinishedFlight` decides it,
   over the tree being loaded (`LostSwitchLinkRepair.ShownOffers`: a slot whose origin is in the tree
   shows when its anchor, the origin when visible, else the slot's tip, resolves to that slot, the
   classifier qualifies it with the tree as context, and the slot's tip is `CommittedProvisional`).
   Otherwise `would-open-a-re-fly`. The merge states alone cannot answer this: a
   `CommittedProvisional` row whose STALE link names a staging is hidden by the classifier today
   (the switch it was flown on at blocks it as `downstreamBp`, `HasBlockingDownstreamBranch`), and
   with the link set the slot reads the later flight, which opens the offer when that flight is
   itself open and crashed (`SwitchLinkLoad_ReFlyOffer_ShownAfterIsShownBefore`, review finding of
   2026-12-18; with the comparison removed the repair opens it).
2. The merge-state table below, which keeps an offer open that 1.0.6 would keep open, and lets close
   only the stale one: A 1.0.6 commit of the later
flight marks T open (`TreeCommitService.ApplyRewindProvisionalMergeStates`, tip promotion) when the
classifier qualifies the slot with T's ending; 1.0.5 ran that promotion on the tree without the link,
so in a 1.0.5 save T is never open. The gate, on stored data:

| H (today) | T | Answer |
|---|---|---|
| not open | not open | repair: no offer either side |
| not open | open | skip, `would-open-a-re-fly` |
| open | open | repair: the offer stays open and reads the later flight (1.0.6) |
| open | not open, T ended Landed / Splashed / Recovered / Docked, not a predicted touchdown, no stashed slot in the tree | repair: the stale offer closes (1.0.6's classifier refuses those endings, `stableTerminal`, so its commit left T not open too) |
| open | not open, any other ending (crashed, orbiting, suborbital, predicted touchdown, none), or a stashed slot in the tree | skip, `re-fly-offer-stays-open`: 1.0.6 would have kept the offer open on T by marking T open at its commit; the repair writes only the link, so the ship keeps today's offer, open on the old row |

So the offer stays open when the later flight crashed (today's offer, on the old row), and closes when
it landed. Making a crashed later flight's offer read the later flight would need the repair to also
mark T open (`MergeState`), a write the owner's exception does not cover; it stays an owner question.

When the offer closes, the load-time sweep and `RewindPointReaper.ReapOrphanedRPs` unlist the rewind
point on the same load (the reaper only removes the point from `REWIND_POINTS` and the slot list).
Its quicksave file is deleted later by `ParsekFileCollector`, and only once no save file in the save
folder (`*.sfs`, `Backup/*.sfs`, `Parsek/Backups/pre-switch-link-repair/*.sfs`) names the point; the
backup of section 7.1 names it, so the file stays as long as the backup does.

### 7.1 The backup (owner: "Save backed up first")

Before the first link of a load is written, every top-level `*.sfs` of the save folder (persistent.sfs
and any quicksave or named save: Parsek cannot tell which file the load read) except Parsek's own
temp saves (`parsek_rw_*`, `Parsek_Rewind_*`, `Parsek_TempRP_*`, the names the cold-load sweep
deletes, `ParsekScenario.IsStaleParsekTempSaveFileName`; a copy would outlive them in the Load menu)
is copied to
`Parsek/Backups/pre-switch-link-repair/<name>.sfs` (`RecordingPaths.SwitchLinkRepairBackupsSubdir`),
with `FileIOUtils.SafeWriteBytes` (temp file and rename). An existing backup is never overwritten, a
backup file is never itself backed up, and a load that repairs nothing copies nothing. One Info line
names each file written and the folder.

Where the copies live (owner ruling 2026-12-19, todo SWITCH-LINK-REPAIR-BACKUPS-IN-LOAD-LIST): the
first build wrote them beside the saves as `<name>.pre-switch-link-repair.sfs`, so stock's Load list
showed one extra row per save (37 in the owner's Steam career) and stock wrote a `.loadmeta` for each.
The owner, asked whether to move them into a subfolder: "yes, i don't think i will actually use them".
The folder is under `Parsek/`, which the Load list does not show (it lists the top-level saves only).
Every cold load (`ParsekScenario.LoadExternalFiles`) moves such old backups and their `.loadmeta` into
the folder under the save's own name (`LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder`): by
rename only, never a delete and never over an existing file; a name already taken keeps both, the
`.sfs` and its `.loadmeta` taking one free name `<name> (2)` together; one summary line.

The file collector still reads the folder's `*.sfs` as referrers (`ParsekFileCollector.ListReferrers`),
so it keeps every recording, version and rewind point file a backup names, and a backup copied back
into the save folder loads whole. Not counting them would let the next collection quarantine and then
delete the files only a backup names, which empties the backup of what it exists to restore; the cost
is that those files stay while the backup does, as they did when the backups sat beside the saves.
Deleting the folder lets them go.

## 8. HEAD-KEEPS-SWITCH-LINK-OF-LATER-PIECE (rows before version 4)

CLOSED 2026-12-22 (todo close-out): step 3 is not built. The save was flown before the 1.0 save
format, whose repair is out, and no other fixture shows the shape.

On `interbody-route-recorded` (committed 2026-09-02, split rules 1 to 3) a switch continuation names
the chain head ffffab0a; `RepairStaleParents` re-points it to the tail cc8ec5e4 on load, but the
link stays on the head and the tail's own link names a decouple inside it (9aded5be, UT 42875328).
The ship's Missions row ends at UT 49217516 instead of 52566569. `SplitRuleV4.PathSuccessors`
already reads around it; the other readers of section 3.1 do not.

Answer: the same load pass, as a second rule with its own step, not the same rule. Same place
(right after `RepairStaleParents`, which produces the evidence), same exclusions (rules 3 and 4),
same fixture sweep. Different because it writes two rows (the tail takes the link, the head's is
cleared, which is what an optimizer split writes, `CommittedListOptimizer.AssignSplitChildBranchPoint`),
covers rows of versions 1 to 3, and its cause ("an older split moved the pieces and not the link")
is not pinned to one release, so it needs its own owner yes (Q5) and its own review. Rule: a chain
head H whose link names a `VesselSwitchContinuation` that, after `RepairStaleParents`, no longer
names H but names the last piece T of H's chain, with T's link EMPTY or STALE: set T's link to it,
clear H's. Only `interbody-route-recorded` of the 56 fixtures may change.

## 9. Risks, each with the test that pins it

| # | Risk | Pin |
|---|---|---|
| R1 | A row a correct build wrote is changed | every committed recording fixture loads with nothing repaired and no Info refusal (`SwitchLinkLoad_EveryRecordedFixture_NothingToRepair`, ported) |
| R2 | A row a Re-Fly replaced gets a link, closes its slot and deletes a point still needed | `SwitchLinkLoad_RowReplacedByAReFly_KeepsItsPointAndFile` (v4, v3 control), `_DuringAReFly_KeepsItsPointAndFile` |
| R3 | The load that starts a Re-Fly decides on supersede rows not yet installed | `_WhileAReFlyStarts_NothingIsRepaired` and the step-order cell `EveryTreeLoadingKind_HasTheSupersedeRowsBeforeItsFirstTree` (both ported) |
| R4 | A half-done 1.0.5 merge supersedes the later flight | NEW: journal left at Begin, Split, Supersede and Tombstone over the fw24 save with a marker in its tree: the finisher's supersede rows equal those of a run without the repair, and the next load repairs |
| R5 | A kerbal's fate changes other than as the owner rules | NEW: walk probe on a crash-after-fly-on save (permanent before, the Q2 answer after) and an `ApplyToRoster` test (stand-in deleted if unused, Retired if used, player hires untouched) |
| R6 | Other rewind points or files go with the stale one | `_RealPoints_OnlyTheStaleOneGoes`, `_SaveWrittenBy105_NoPointNoOpenSlot` (ported) |
| R7 | The repair makes a committed tree and its active or pending copy disagree (spurious replace, `HydrationRepair` mismatch) | `SwitchLinkLoad_ActiveOrPendingCopy_MirrorsTheCommittedCopy`; where the copy's own writer already linked the row (a live restore attempt in a 1.0.5 save) the two differ as before the repair, the copy's link is kept and one line says so (`SwitchLinkLoad_ActiveCopyWithItsOwnLink_IsLeft_AndLogged`); source characterization tokens for `LoadRecordingTrees` / `TryRestoreActiveTreeNode` |
| R8 | A sidecar written or a second load repairing again | `_SaveWrittenBy105_LinkIsBack_FilesUntouched` (file hashes, second pass returns 0) |
| R9 | A guess between two flights, or a flight moved | `_ThirdFlightUnderTheFirstRow_StaysThere` (ported, Info not Warn) |
| R10 | Split rule lines or optimizer rows move | split rule pins `rows-v1..v4.txt` and `alignment-v4.txt` gain only the fw24 rows (as 1a6272339c) |
| R11 | The old end spawns, or the later flight stops spawning | `SwitchLink_RealSave_TheOldEndDoesNotSpawn_OnTheLinkAlone` (main) plus a cell for the later flight's spawn decision after the repair |
| R12 | A reader of section 3 changes answer that the table does not list | the step 1 reader digest: step 2 may flip only the listed lines |
| R13 | Orphan relink adopts differently | step 1 records `RelinkOrphanSegments` output over all fixtures; step 2 must match except fw24 |
| R14 | The fix ships while the mis-hang keeps adding ambiguous rows | step 1 pins the mis-hang on an unrepaired save; step 2 shows a fly-on after the repair hangs under the later flight |
| R15 | Log noise | one Info per row per load for a row judged, one Info per tree for a whole-load skip, one summary per load; the skip tests assert the one line |

| R16 | The repair's references raise the architecture knot's residue (the dropped version, inside `SplitParentLinks`, gave 206 against the bound 123 on 1a6272339c, CI run 50121599914: `SplitParentLinks` sits in the knot and is not a cut type, so its new outgoing references, unlike a cut type's, stay in the replayed residue graph and can join two of its components) | the rule lives in its own type that only `ParsekScenario` (a cut type) calls; `test_semantic.test_the_semantic_residue_ratchet` on the built DLL |
| R17 | A kerbal's fate changes, now or on a later load | crewed row skipped on the fw24 save on two loads in a row, the link and the kerbal walk's answer unchanged |
| R18 | An offer opens, or one closes that 1.0.6 would keep open | `SwitchLinkLoad_ReFlyOffer_ShownAfterIsShownBefore` (the game's own Unfinished Flights answer before and after, a hidden offer behind a STALE link included) and `_HiddenOffer_MergeStatesAloneWouldRepair_TheClassifierRefuses`; the section 7 table, one cell per row; the bdock probe landed (closes, point unlisted) and crashed (stays open) |
| R20 | An in-session copy judged against rewind points the load has not finished merging | `InSessionStagedListsCarryTests.LostSwitchLinkRepair_InSessionCopyWithoutCommittedTree_WaitsUntilThePointsAreFinal` |
| R21 | A Parsek temp save backed up (it would outlive the sweep in the Load menu) | `BackUpSaveFolder_CopiesEveryTopLevelSave_NeverABackup_NeverOverwrites`, `SwitchLinkLoad_SaveBackedUpOnce_BeforeTheFirstLink` |
| R19 | The save is not backed up, backed up twice, or a backup overwritten | backup written once before the first repair, not on a second load, not when nothing is repaired, an existing backup kept |

## 10. Steps (one PR each)

### Step 1: pin today's answers (test-only, no behaviour change)

Rev 2: built in the same branch as step 2, as characterization tests that run first on the
unrepaired shapes (the reader digest is narrowed to the readers the owner's answers name: the
Re-Fly offer and the rewind point, the Missions row, the watch hand-over, the leaf and spawn gates).

- Bring back `Fixtures/SwitchLink105/fw24` from 1a6272339c with its split rule pin rows and layout
  sweep entry.
- `SwitchLinkOldSaveReaderTests`: a digest of every "yes" reader of section 3.1 over fw24 (EMPTY)
  and over `bdock-relative-recorded` with the 1.0.5 STALE value written back (the dropped test's
  text edit), each loaded through the production cold load (`RsLoad`), and the same with the link
  set by hand. The "now" digest is pinned; the hand-set digest must equal what a 1.0.6 commit of the
  same flight gives (`RsReadersAfterTheShipFliesOn`).
- The crew walk probe (permanent today) and the roster apply probe.
- The mis-hang: fly the ship on again through `RsFly` over the unrepaired fw24 save; pin the parent.
- The journal probe of R4 without the repair (what the finisher supersedes today).
- Run: `scripts/cloud-test.sh -class Parsek.Tests.SwitchLinkOldSaveReaderTests` plus
  `RecordingLayoutFixtureSweepTests` and the split rule pin classes.

### Step 2: the repair

- Port `RestoreLostSwitchLinks` and its helpers into `Source/Parsek/Rewind/SplitParentLinks.cs`
  with section 4's changes and the Q2 / Q3 / Q4 answers; the three call sites; the journal gate.
- Port `SplitRuleV4JudgmentTests.SwitchLinkLoad.cs` (16 tests) and the step-order cell; add R4,
  R5, R7, R11, R14, R15 cells; flip exactly the listed step 1 pins.
- Gates: `python3 -m unittest discover -s scripts/arch -q`; the C# IL graph job (layers: the
  function stays in Rewind, called from Controllers, as before).
- Docs in the same commit: CHANGELOG `## 1.0.6` (or the then-unreleased section), one entry, e.g.
  "Games saved by 1.0.5 get back the link from a flown-on ship's old recording to its next flight.";
  strike the todo entry; `design-split-rule-v4.md` 5.4 (the line 1a6272339c added); the crew
  sentence in the kerbals design if Q2 is B.

### Step 3: the head link of pre-version-4 chains (only if Q5 is A)

Rev 2: not decided (Q5 not asked); not built.

- `SplitParentLinks.MoveHeadSwitchLinkToTail` per section 8, called right after `RepairStaleParents`.
- Tests: `interbody-route-recorded` (Missions row ends at 52566569, readers digest as section 3.1);
  the fixture sweep changes only that fixture; the rule leaves a head whose tail has its own later
  flight alone. Strike `HEAD-KEEPS-SWITCH-LINK-OF-LATER-PIECE`.

### Flights

Not needed to prove the rule (the real 1.0.5 save is in the xUnit fixtures). Owed anyway: FW-24
and SWL-1 from PR 3284. Optional new lane after step 2: stage FW-24's 1.0.5 save from run
`2026-12-16_2332` (on the owner's PC) as a fixture, load it, assert one
`lost switch link restored` line, no WRN line, and the probe absent from Unfinished Flights.

## 11. Owner questions

### Answers (owner decision card 2026-12-18 17:23Z, "Build the safe repair", binding)

- Q1 = B: repair games saved by 1.0.5, once, on load, with the save backed up first.
- Q2 = C: a ship whose repair would change any kerbal is skipped (one Info line) and keeps today's
  symptoms. No death, roster, ledger or contract change. Built in the conservative form (section 5).
  Option B is broken (section 5) and was not offered.
- Q3: the stale offer closes as in 1.0.6 and the reaper handles the rewind point as after the same
  flight in 1.0.6; the offer stays open if the later flight crashed (section 7).
- Q4 = A: more than one candidate: repair nothing on that ship, one line.
- Q5: not asked. Step 3 / section 8 not decided, not built.
- "Writes the link into old committed rows once, on load": approved as an exception to the owner rule
  of 2026-12-03 (section 4.1).
- Owner safety rules that always bind: no time-travel paradox (a kerbal recorded permanently dead
  never comes back), never retroactively reduce earned value, Re-Fly is the only place past events
  get rewritten.

### The questions as asked (rev 1)

Q1. Repair games saved by 1.0.5 at all?
In a game saved by Parsek 1.0.5, a ship from a saved mission that you flew on again (Tracking
Station Fly, or switching to it) lost the note that ties its old recording to the next flight.
You see: a probe you flew on and landed still offers a Re-Fly; a ship's Missions row ends at its
first flight; watching the ship's ghost stops at the old end; a kerbal who died later in that ship
with respawn on is lost for good. 1.0.6 no longer loses the note for new flights. Flying such a ship
on again in 1.0.6 may hang the new flight under the old recording again, so the mess grows.
- A: Leave old games as they are (your card of 2026-12-17). The symptoms stay and can grow.
- B: Put the note back when such a game is loaded. Everything above is fixed at once, silently;
  the next save keeps it.
- C: Put it back, but keep anything that already happened to the career (kerbal deaths) as it was
  (this is Q2 option B).
Recommendation: B, with Q2 as recommended.

Q2. May a kerbal whose death the old game recorded as permanent come back after the repair?
He died when the flown-on ship crashed, in a game with stock's respawn on. Because the note was
lost, Parsek counted him lost for good; with the note back he counts as stock and 1.0.6 count him:
missing until the respawn time, then back at the Astronaut Complex (at once on load if that time
has passed). A stand-in Parsek hired to fly in his seat is removed if you never flew him, or shown
Retired if you did. Kerbals you hired yourself are not touched.
- A: He comes back, with the stand-in rule above (the same answer as the same flight in 1.0.6).
- B: He stays lost for good; everything else is repaired. The game then differs from the same
  flight flown in 1.0.6, and Parsek carries an extra rule for it for ever.
- C: Do not repair any ship whose repair would change a kerbal; that ship keeps every other
  symptom too.
Recommendation: A. It is the respawn you chose for that game; a returning kerbal is good news, and a
used stand-in stays in the roster as Retired rather than vanishing.

Q3. The stale Re-Fly offer: may the repair delete its saved launch point?
With the note back the probe's offer closes, and on the same load Parsek deletes the offer's saved
launch point file, as it does after the same flight in 1.0.6. Deleting cannot be undone.
- A: Close the offer and delete the file.
- B: Close the offer, keep the file (nothing in the game can use it any more; it only takes disk).
- C: Keep the offer open (re-flying it also wipes out the landing flight).
Recommendation: A.

Q4. A ship flown three times with the probe flown in between, all in 1.0.5
1.0.5 hung the third flight under the ship's first recording instead of its second, so two flights
claim the first recording, and which one the lost note meant cannot be told.
- A: Leave both flights where they are and repair nothing on that ship (one line in the log); its
  Missions row and watch stay as they are.
- B: Move the third flight under the second recording (a guess that rewrites the mission's shape).
Recommendation: A.

Q5. The same kind of slip in games from before 1.0.5 (todo HEAD-KEEPS-SWITCH-LINK-OF-LATER-PIECE)
In some older games a ship whose saved mission was later cut into pieces, then flown on, keeps the
note on its first piece instead of its last, so its Missions row ends early (seen in one test save
from September).
- A: Repair it on load too, as its own later step (step 3), after the main repair has been played.
- B: Leave it.
Recommendation: A, low priority.
