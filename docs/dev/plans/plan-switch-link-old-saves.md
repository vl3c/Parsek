# Plan: put back the switch link 1.0.5 dropped (old saves)

Status: PLAN rev 1, 2026-12-18, read on main adf18b5. NOT BUILT. Nothing here is built before the
owner answers section 11: his card of 2026-12-17 "Fix new saves only" stands until then.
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

## 4. The repair rule

`SplitParentLinks.RestoreLostSwitchLinks(tree, context, supersedes)`, ported from 1a6272339c with the
changes marked NEW:

1. Where: inside each of the three tree loads (`ParsekScenario.LoadRecordingTrees`,
   `TryRestorePendingTreeNode`, `TryRestoreActiveTreeNode`), right after
   `SplitParentLinks.RepairStaleParents` (it needs the hydrated ends and the repaired parent lists)
   and before anything reads the tree: the optimizer pass, `SwitchSegmentBuilder.RelinkOrphanSegments`,
   the merge journal finisher, `LoadTimeSweep`, the reaper, the ledger recalculation. All three paths,
   so a committed tree and its active or pending copy never disagree (R7). An in-session load keeps
   the committed trees in memory and does not re-read them; it needs nothing.
2. Which rows: split rule version 4 only (rows of versions 1 to 3 were never affected; their commit
   took the live copy), no later chain piece, link EMPTY or STALE, exactly one switch continuation at
   or after the recorded end naming the row as a parent with a child in the tree.
3. Left alone, with one Info line each (NEW: Info, not the dropped Warn; a refused shape is a designed
   refusal that repeats on every load, and the log validator reads the WRN surface): a row a supersede
   row names as replaced (`reason=replaced-by-a-re-fly`); a link that names anything else
   (`link-names-another-ending`); more than one candidate (`more-than-one`).
4. Skipped for the whole load, one Verbose line: the load that starts a Re-Fly
   (`RewindInvokeContext.Pending`: its real supersede rows arrive after the trees); NEW: a tree that
   an active merge journal names (`ParsekScenario.ActiveMergeJournal` with its marker's tree id, read
   by `LoadRewindStagingState` before the trees, `ParsekScenario.cs` order 1482 < 2437 < 2706). The
   finisher completes the merge as 1.0.5 began it; the next load repairs (section 6).
5. Writes only `ChildBranchPointId`, in memory. No file is marked dirty; the next ordinary save
   writes it. A second load finds nothing. One Info line per repaired row with tree, row, old and new
   link and the branch point UT (InvariantCulture).
6. Depending on the owner's answers: Q2 option B adds a crew rule (section 5); Q4 option B adds a
   move of a mis-hung flight (not recommended).

No save format change: the key exists in every format; only a wrong value in a 1.0.5-written row is
corrected. `docs/dev/design-save-format-policy.md` deletes repairs of pre-1.0 shapes only; this is a
1.0.5 shape. No `SaveFormat` step, no golden folder. No player-facing message (no new UI rule): the
changed Missions row, the closed offer and the Kerbals window status are what the player meets.

## 5. Kerbal deaths (owner question Q2)

`KerbalsModule.ResolveOpenEndedRespawnDeaths` turns a death recorded with stock respawn on into a
permanent loss when an open-ended hold of the same kerbal starts before the respawn. The lost link
leaves exactly such a hold on the old row (Aboard, no split handoff), so the crash of the later
flight reads as permanent today. With the link back the old row's hold ends at the switch, and the
death is the temporary hold owner ruling S8 gives every respawn-on death: Lost until the respawn,
then released. The walk is derived on every recalculation, so the change shows on the first load.
What the roster then does is the existing release rule (`KerbalsModule.PostWalk`, "ApplyToRoster's
displacement pass deletes the unused stand-in / retires a used one"): the kerbal is Available
again, a stand-in Parsek hired for his seat is deleted if never flown or shown Retired if flown,
and kerbals the player hired himself are untouched. Step 1 pins this on a real save; if the walk or
the roster does anything else, the plan comes back to the owner before step 2.

Option B of Q2 (he stays lost) is buildable: the repair records which rows it repaired (in memory
only, set at load), and the walk keeps the 1.0.5 answer for a death whose old row is in that set.
It costs a second state the walk must carry for ever, and the save then reads differently from the
same flight flown in 1.0.6.

## 6. A merge journal 1.0.5 left mid-merge

`MergeJournalOrchestrator.RunFinisher` (OnLoad, after the trees) drives an interrupted Re-Fly merge
forward and re-runs `SupersedeCommit.AppendRelations` at phase Supersede and `RebuildSubtree` at
Tombstone; both recompute the closure, which follows the link (section 3.1). With the link back a
merge begun by 1.0.5 would supersede the later flight too, which the player's merge never included.
Rule 4 skips the repair in the journal's tree for that load; the finisher completes the merge as it
began; the next load repairs, and the supersede rows the merge wrote then exclude the replaced row
(rule 3). Reachable only when 1.0.5 crashed or was killed inside a merge and the save was loaded by
the repaired build; pinned by a test per phase.

## 7. Rewind points (owner question Q3)

With the link back a stale offer's slot closes, and on the same load `LoadTimeSweep` and
`RewindPointReaper.ReapOrphanedRPs` delete the rewind point and its quicksave file, as after the
same flight in 1.0.6. The dropped test `SwitchLinkLoad_RealPoints_OnlyTheStaleOneGoes` showed only
that point, its slot and its file go on `bdock-relative-recorded` with three real points.

## 8. HEAD-KEEPS-SWITCH-LINK-OF-LATER-PIECE (rows before version 4)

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
| R7 | Committed tree and its active or pending copy disagree (spurious replace, `HydrationRepair` mismatch) | NEW: restore the active tree from a 1.0.5 quicksave; `TreeReplaceDiff.HasRecordingTopologyDifference` false; source characterization tokens for `LoadRecordingTrees` / `TryRestoreActiveTreeNode` (regenerated, as 1a6272339c did) |
| R8 | A sidecar written or a second load repairing again | `_SaveWrittenBy105_LinkIsBack_FilesUntouched` (file hashes, second pass returns 0) |
| R9 | A guess between two flights, or a flight moved | `_ThirdFlightUnderTheFirstRow_StaysThere` (ported, Info not Warn) |
| R10 | Split rule lines or optimizer rows move | split rule pins `rows-v1..v4.txt` and `alignment-v4.txt` gain only the fw24 rows (as 1a6272339c) |
| R11 | The old end spawns, or the later flight stops spawning | `SwitchLink_RealSave_TheOldEndDoesNotSpawn_OnTheLinkAlone` (main) plus a cell for the later flight's spawn decision after the repair |
| R12 | A reader of section 3 changes answer that the table does not list | the step 1 reader digest: step 2 may flip only the listed lines |
| R13 | Orphan relink adopts differently | step 1 records `RelinkOrphanSegments` output over all fixtures; step 2 must match except fw24 |
| R14 | The fix ships while the mis-hang keeps adding ambiguous rows | step 1 pins the mis-hang on an unrepaired save; step 2 shows a fly-on after the repair hangs under the later flight |
| R15 | Log noise | one Info per row per load; `RepairsLogOnceAndAtInfo` asserts the level and count |

## 10. Steps (one PR each)

### Step 1: pin today's answers (test-only, no behaviour change)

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
