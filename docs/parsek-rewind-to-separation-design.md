# Parsek — Rewind to Separation

*Post-implementation design specification for the mid-mission rewind system. Covers Rewind Points captured at multi-controllable vessel separations (staging, decoupling, undocking; never an EVA, see §1.5), the Unfinished Flights virtual group, the append-only supersede relation, broad reviewed-career tombstone scope, the journaled staged commit, and the load-time sweep that keeps half-finished state bounded — together with the v0.9.1 stable-leaf extension that broadens the Unfinished Flights membership predicate to include orbiting / sub-orbital non-focus siblings, adds per-slot Seal and Stash actions, and tightens Re-Fly merge classification with a focus-override auto-seal contract.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to an immutable timeline, and see previously recorded missions play back as ghost vessels alongside new ones. This document extends the flight recorder, timeline, and ledger systems with Rewind-to-Separation. It assumes familiarity with the recording DAG, BranchPoint model, controller identity, ghost chains, and the additive-only invariant (see `parsek-flight-recorder-design.md`) and with the ledger model, immutable ActionId, reservations, and career-state replay (see `parsek-game-actions-and-resources-recorder-design.md`).*

**Status:** shipped. Core feature in v0.9.0; stable-leaf extension (broadened Unfinished Flights predicate, per-slot Seal / Stash actions, Re-Fly merge auto-seal contract, invocation linearization) in v0.9.1. Kept current through 1.0.6 (2026-12-23), including the 2026-09-27 rulings that Re-Fly is for vessel separations only (section 1.5) and that a slot follows its vessel through its own crew's EVA / Board (section 1.6), and the Rewind-to-Launch interaction rules in section 8. The 2026-11-30 rulings that a committed interaction seals a vessel's or kerbal's fate (section 1.8) are built for vessels, and since 2026-12-29 a kerbal who only flies again seals the flight he was saved from or died in too (rule 10).
**Pre-implementation specs (archived):**
- `docs/dev/done/parsek-rewind-separation-design.md` — pre-v0.9.0 spec, archived as-is alongside the v0.9 rollout.
- `docs/dev/done/parsek-unfinished-flights-stable-leaves-design.md` — pre-v0.9.1 spec for the stable-leaf extension, archived alongside the v0.9.1 rollout. Promoted from research note `docs/dev/research/extending-rewind-to-stable-leaves.md` (R17, merged in PR #634).

This document supersedes both pre-impl specs as the source of truth for what shipped.
**Related docs:** `parsek-flight-recorder-design.md`, `parsek-recording-finalization-design.md`, `parsek-timeline-design.md`, `parsek-game-actions-and-resources-recorder-design.md`, `parsek-logistics-supply-routes-design.md`.

---

## 1. Introduction

A Parsek career is a committed timeline of missions. The player flies, commits, the ghost plays back, and the next mission begins on top. Before v0.9 the timeline had a sharp edge: once a multi-controllable split happened — a stage decoupled with a probe core on each side, a lander undocked from a station — whichever half the player did not personally fly was recorded in the background and, if things went badly, committed as a crashed or destroyed sibling. There was no in-game path back to re-fly that half. The successful side was locked in with the failed side, and the only "fix" was to discard the entire tree and re-fly the whole mission.

Rewind to Separation is the feature that unsticks that edge. At every vessel separation that produces two or more controllable vessels, Parsek writes a transient KSP quicksave - a **Rewind Point** - plus a compact persistent-id-to-slot table captured at save time. If any sibling ends as an **unfinished flight** - a crashed booster, a destroyed lander, an upper stage left falling back down - the recording appears in a read-only **Unfinished Flights** group in the Recordings tab. Clicking Fly on an Unfinished-Flight row, either in that virtual group or on the same recording's normal table row, reloads the quicksave, strips the non-selected siblings (they play back as ghosts from their committed recordings), and hands the player the other half at the exact split moment. When the re-fly ends and the player merges, the new recording supersedes the old one via an **append-only relation** - the original recording is never mutated or deleted, the ghost/claim subsystems just filter it out.

**Two membership tiers, one feature.** The v0.9.0 release shipped the narrow "rescue from destruction" predicate: only `TerminalKind.Crashed` siblings of multi-controllable splits qualified. The v0.9.1 stable-leaf extension broadens the predicate to also include orbiting / sub-orbital non-focus siblings (the 4-probe deploy case, the upper-stage-left-coasting case), while preserving the focus-continuation exclusion so a routine upper stage that the player flew to orbit does not keep a slot open. Since 1.0.7 (owner ruling 2026-12-29, section 1.9) that predicate says which slots stay OPEN, and the list holds only the open ones that need something: crashed, falling, or a landing Parsek only predicted. A per-row **Seal** button lets the player close any slot permanently when they have decided the recording is canonical, and since 1.0.6 (owner ruling 2026-12-26) the row of a default-excluded stable leaf shows the same **Fly** and **Seal** while its rewind point exists; until then it showed a **Stash** button that first put the leaf into Unfinished Flights. Re-Fly merges of player-chosen slots that reach a stable terminal auto-seal the slot — the player explicitly engaged the slot to fly it, and the merge concludes that engagement. Terminal-failure outcomes (Destroyed) that earned nothing stay open so the player can retry the failure. Since the 2026-10-19 ledger-safety rulings (section 2.12) a flight that holds any gain, contract outcome or flight-tagged spend after its separation is never offered for a Re-Fly, so a merge can only raise the career's balances. Crashed sibling rows from v0.9.0 keep their behaviour otherwise.

### 1.1 Scope

The shipped feature covers:

**v0.9.0 core (rescue from destruction):**

- **Split detection** at joint-break and undock boundaries. `SegmentBoundaryLogic.IsMultiControllableSplit` (`Source/Parsek/SegmentBoundaryLogic.cs`) is the gate; debris-only splits and single-controllable splits do not receive a Rewind Point, and neither does an EVA split (`RewindPointAuthor.IsReFlySplitType`, §1.5).
- **Rewind Point capture.** `RewindPointAuthor.Begin` (`Source/Parsek/RewindPointAuthor.cs:52`) synchronously attaches the RP to its `BranchPoint` and to `ParsekScenario.RewindPoints`, then a one-frame-deferred coroutine drops warp to zero, populates both PID-to-slot maps from live vessels, writes a stock KSP save, and atomically moves the result into `saves/<save>/Parsek/RewindPoints/<rpId>.sfs`. The author also captures `RewindPoint.FocusSlotIndex` (the slot index of the active vessel at split time, or `-1` when no live slot matches the active focus) for the v0.9.1 predicate to consume.
- **Unfinished Flights UI group.** A virtual, read-only group in the Recordings tab (`Source/Parsek/UI/UnfinishedFlightsGroup.cs`) computed per-frame from ERS filtered by `EffectiveState.IsListedUnfinishedFlight` (section 1.9). Membership updates automatically as flights are flown, sealed, stashed, and merged.
- **Invocation.** `RewindInvoker` (`Source/Parsek/RewindInvoker.cs`) runs a twelve-precondition gate (section 6.8), captures a pre-load reconciliation bundle, copies the RP quicksave to the save-root (KSP's `LoadGame` does not accept subdirectory paths), triggers `GamePersistence.LoadGame` + `HighLogic.LoadScene(FLIGHT)`, then on the reloaded scene atomically runs Restore → Strip → Activate → provisional + `ReFlySessionMarker` write.
- **Append-only supersede.** On merge, `SupersedeCommit.AppendRelations` (`Source/Parsek/SupersedeCommit.cs:108`) appends one `RecordingSupersedeRelation` per recording in the forward-only merge-guarded subtree closure of the retired sibling. No field on a committed Recording is mutated post-commit.
- **Broad reviewed-career tombstone scope, value-gated.** Merge tombstones retire reviewed, non-seed, recording-scoped career actions from the superseded subtree, including contracts, milestones, science, funds/reputation, facilities, strategies, and kerbal consequences. Null-scoped KSC/system rows, initial seeds, already-paid rollout costs, and unknown future action types are preserved until reviewed. Tombstone refreshes immediately recalculate and patch KSP state so removed science, contract, facility, and roster consequences are actively reconciled where safe. Since the 2026-10-19 rulings (section 2.12) a slot whose retire set holds anything but losses (crew deaths, crew bookkeeping, vessel-loss reputation, building damage) cannot be re-flown, so in practice the tombstones retire only those losses, and a pre-merge dominance check refuses any merge that would still lower a balance.
- **Crashed re-fly stays rewindable.** `TerminalKindClassifier.Classify` (`Source/Parsek/TerminalKindClassifier.cs`) maps the provisional's terminal state to `Landed` (commits `Immutable`), `Crashed` (commits `CommittedProvisional` so the slot stays an Unfinished Flight), or `InFlight` (same as Landed). The v0.9.1 Re-Fly auto-seal contract (§4.9) tightens this for player-chosen slots reaching stable terminals.
- **Journaled staged commit.** `MergeJournalOrchestrator.RunMerge` (`Source/Parsek/MergeJournalOrchestrator.cs:149`) drives the merge through eleven phase checkpoints, all reflected in `MergeJournal.Phase` (`Source/Parsek/MergeJournal.cs:53`). A load-time finisher drives every phase to completion via idempotent re-run, `Begin` included: the attempt's tree is already committed when the journal is first written, so no phase on disk is a pre-merge snapshot to roll back to. The `Begin` save runs after the in-place-continuation fork migrates into the committed tree (`TreeMerge`), and `Split` (cuts the origin recording at the rewind UT) carries its own DurableSave barrier.
- **Load-time sweep.** `LoadTimeSweep.Run` (`Source/Parsek/LoadTimeSweep.cs:51`) validates the re-fly marker's six durable fields via `MarkerValidator.Validate` (`Source/Parsek/MarkerValidator.cs:86`), discards zombie NotCommitted provisionals and session-scoped RPs not referenced by a valid marker, removes supersede rows with both ends missing, warn-logs one-sided orphan supersede rows and orphan tombstones, and clears stray `SupersedeTargetId` fields. Normal staging RPs with `CreatingSessionId == null` are retained across merge-dialog scene loads.
- **Revert-during-re-fly dialog.** `RevertInterceptor` (`Source/Parsek/RevertInterceptor.cs`) prefixes `FlightDriver.RevertToLaunch` via Harmony and routes the player to `ReFlyRevertDialog` (`Source/Parsek/ReFlyRevertDialog.cs`) with three options: Retry from Rewind Point, Discard Re-fly, Continue Flying.
- **Difficulty flags (owner ruling S7, 2026-09-26).** Rewind and Re-Fly ignore `Flight.CanQuickLoad` / `Flight.CanRestart`: no Parsek path reads them. Stock builds the Esc-menu Revert Flight button, its Revert to Launch entry and the flight-results Revert to Launch button only when `Flight.CanRestart` is true, so on the Hard preset the re-fly Retry choice (this dialog) is not offered (owner decision 2026-09-26; Parsek does not flip the flag). Merge and Discard stay reachable through scene exit (`SceneExitInterceptor`'s Re-Fly merge dialog). `ReFlyRevertButtonGate.Apply` logs an Info line naming the case.

**v0.9.1 stable-leaf extension:**

- **Broadened predicate.** `EffectiveState.IsUnfinishedFlight` is rewritten to include stable-terminal non-focus controllable leaves (`Orbiting`, `SubOrbital`) alongside the v0.9.0 `Destroyed` qualification. (v0.9.1 also admitted stranded EVA kerbals; that branch was removed by the 2026-09-27 ruling, section 1.5: an EVA kerbal never qualifies.) The structural-leaf gate, controllable-subject gate, and slot-still-open gate are all preserved or tightened. A focus slot that ended `Orbiting` or landed stays excluded so routine upper stages do not keep a slot open; one that ended `SubOrbital` qualifies. Since 1.0.7 this predicate decides which slots are open, not which are listed (section 1.9).
- **One Unfinished Flights group.** No new virtual group. v0.9.1 listed every open slot in it; since 1.0.7 it lists the open slots that need something (section 1.9).
- **Per-row Seal action.** A new in-table action that permanently closes a slot by flipping its effective chain+supersede tip recording from `CommittedProvisional` to `Immutable`, so the player can close a flight they are done with and let the reaper free disk space. Open/closed is read solely from the tip `MergeState`, the single source of truth (the old separate `ChildSlot.Sealed` bit was collapsed into `MergeState`). See §6.24.
- **Fly on a safely ended ship (1.0.6, owner ruling 2026-12-26; it replaces the per-row Stash action of v0.9.1).** The row of a default-excluded stable terminal leaf shows `Fly` + `Seal` while the backing Rewind Point still exists. The slot stays closed, so the leaf does not enter Unfinished Flights and does not hold its Rewind Point: the offer ends when the other slots are closed. The offer is conservative: only spawnable stable terminals (`Landed`, `Splashed`, `Orbiting`, `SubOrbital`) qualify; `Recovered`, `Docked`, `Boarded`, and recordings whose retire set holds a sealing row (section 2.12; before 2026-10-19 only a credited `ScienceEarning`) show nothing. The Re-Fly dialog says that a merge replaces the good ending, even with a crash (section 6.25.3).
- **Re-Fly merge auto-seal (section 4.9).** When the player Re-Flies a slot and the merge commits the chain tip at a stable terminal (`Orbiting`, `Landed`, `Splashed`, plus the existing hard-safety set `Recovered` / `Docked` / `Boarded`), or the session authors a structural mutation (decouple / stage / undock / joint break / EVA) and did not crash, or the re-fly filed a sealing row (any gain, contract outcome or flight-tagged spend, section 2.12), the slot seals (its tip commits `Immutable`). Terminal-failure outcomes (Destroyed) that filed no sealing row stay `CommittedProvisional` so the player can retry the failure. `SubOrbital` is NOT auto-sealed: a suborbital arc is still in flight (the vessel will crash, land, splash, or with a burn reach orbit), so the slot stays open and the recording commits as `CommittedProvisional`. The player can manually Seal a SubOrbital row if they want to close the engagement, or Re-Fly the slot again to let the arc resolve.
- **New persistent fields.** `ChildSlot.Stashed` (+ `StashedRealTime`), `RewindPoint.FocusSlotIndex`, `ReFlySessionMarker.SupersedeTargetId`, and `ReFlySessionMarker.PreSessionBranchPointIds`. (The original `ChildSlot.Sealed` / `SealedRealTime` fields were later removed when Seal collapsed into `MergeState`; see §6.24.) Legacy ConfigNodes load with safe defaults.
- **Helper extraction.** `TryResolveRewindPointForRecording` and friends move from `UI/RecordingsTableUI.cs` into a new `UnfinishedFlightClassifier` static class so non-UI consumers (`RecordingStore`, `SupersedeCommit`) can call them without a layering inversion.
- **Closure-helper split + invocation linearization.** `EffectiveState.ComputeSessionSuppressedSubtree(marker)` becomes a thin wrapper around `ComputeSubtreeClosureInternal(marker, rootOverride)`. `RewindInvoker.AtomicMarkerWrite` stamps `marker.SupersedeTargetId = priorTip` so chain extension produces a linear graph instead of a star. Required prerequisite for the v0.9.1 Site B-1 merge classifier (see §6.22 and §10.10).

### 1.2 Out of scope

The shipped feature deliberately does NOT attempt:

- Re-emitting retired contract completions, milestone flags, tech research, facility upgrades, strategies, or the KSP subsystems that own them (`ContractSystem`, `ProgressTracking`, `ScenarioUpgradeableFacilities`, `StrategySystem`, `ResearchAndDevelopment`) without a ledger replay. These stock systems are "sticky", so broad tombstones must be followed by a recalculation and KSP patch pass rather than relying on stock events to fire again.
- Nested re-fly sessions. The precondition gate rejects a rewind invocation while another session is active (`RewindInvoker.cs:108`).
- Cross-tree supersedes. The feature does not produce them; `EffectiveState.EffectiveRecordingId` does not yet halt at cross-tree boundaries but has a TODO marker for when cross-tree supersedes become producible (see Known Limitations).
- Auto-purge policies for long-lived reap-eligible RPs. Monitoring via the disk-usage diagnostic (with a split into live-crashed / stable-open / concluded buckets) is the answer; a TTL-based reaper or "Wipe All Sealed RPs" button is deferred.
- A recovery-snapshot mechanism for corrupt quicksaves. The pre-impl `SplitTimeSnapshot` concept was dropped before v0.9.0 shipped; the KSP quicksave is the sole source of truth.
- Voluntary-action heuristics for stable-leaf surfacing (orbit-shift, mid-chain-surface, body-change classifiers). The R1-R3 exploration in the stable-leaves research note explicitly rejected this. What is listed reads how the flight ended (section 1.9), never what the player meant; a slot the player is done with is closed by the per-row Seal button.
- Migration sweep for legacy star-shaped supersede graphs. The v0.9.1 closure-helper split (§6.22) tolerates legacy stars and grows linearly off whichever leaf the walker reaches; the existing star portions in pre-v0.9.1 saves are not flattened.
- An in-game un-Seal path. The Seal action is permanent and intentionally one-way: it flips the tip to `Immutable`, which is never demoted back. The only way back is to load a save made before the seal. There is no Un-Seal affordance (the earlier "deferred unless playtest demands it" hedge is retired).

### 1.3 Who benefits

- Players who launch rockets with recoverable boosters or stages and whose booster crashed instead of landing — they want to re-fly the booster back to the pad while the upper stage's ascent to orbit continues to play back as a ghost.
- Players who lost a lander on descent while the orbiting mothership survived — they want to re-fly the lander.
- (v0.9.1) Players running constellation-deploy missions (probes, satellites, ground stations) who want to come back and fly individual deployed objects later. The 4-probe mothership is the canonical case (§4.4): the player flies the mothership home, and any of the four probes can be flown to a real mission later, from its own row; the ones that crashed are listed in Unfinished Flights.
- (v0.9.1) Players who left an upper stage in a sub-orbital arc they intended to circularize but never got around to. It is falling, so it is listed.
- (v0.9.1) Players who want a cleanup tool: the per-row Seal button closes any UF slot permanently when the player has decided the recording is canonical, freeing the rewind point's quicksave on the next reaper sweep.

What this feature is **not** for: ships that ended safely, whoever flew them (an upper stage or a satellite in orbit, a station and its visitor, a ship on its way out of a planet's pull) and safe returns do not appear in Unfinished Flights (section 1.9). `Fly` on the ship's own row is the way back for a safe ending while the backing Rewind Point exists. A ship left in orbit while the player flew the other piece keeps that Rewind Point until its slot is closed; the ship the player flew, and one that landed, does not, so there the chance cannot be kept for later (accepted by the owner, 2026-12-26).

### 1.4 Relationship to prior features

Rewind to Separation is layered on top of, not inside, the existing subsystems:

- **Flight recorder:** the recording DAG, segment boundary rule, controller identity, ghost chains, background recording, terminal kinds. Rewind to Separation does not change any of these. It adds new persistent state — Rewind Points, supersede relations, tombstones, a session marker, a journal — stored alongside the existing recording tree in `ParsekScenario`.
- **Recording finalization:** Rewind-to-Separation assumes each sibling recording has a trustworthy terminal state and endpoint. The finalization reliability contract in `parsek-recording-finalization-design.md` is the upstream dependency that prevents Unfinished Flights from depending on stale last-sample inference when KSP unloads, deletes, or destroys a vessel before scene exit.
- **Timeline / ledger:** the immutable `ActionId`, the recalculation engine, the resource modules. The feature adds `GameAction.ActionId` as a hard precondition (written with every row) and introduces `LedgerTombstone` as an append-only retirement filter, but the recalculation walk itself is unchanged — `LedgerOrchestrator.Recalculate*` now feeds from `EffectiveState.ComputeELS()` (the tombstone-filtered view) instead of raw `Ledger.Actions`.
- **Game actions & resources:** contracts, milestones, facilities, strategies, tech, science, funds, kerbals. Merge tombstones now cover reviewed recording-scoped career actions, while seeds, null-scoped KSC/system rows, rollout costs, and unknown future types remain preserved. The post-tombstone recalc/patch path owns live KSP reconciliation for removed consequences; see §2 and §10.

---

### 1.5 Separations only: an EVA is not a rewind split (owner ruling 2026-09-27)

> Re-Fly is for vessel separations only (staging, decoupling, undocking). An EVA is not a separation event and never gets a Re-Fly. We are not responsible for every player mistake: they can F9 or Discard if something happens. The point of Re-Fly was to be able to return-land boosters etc., not to prevent mistakes.

What that means in code:

- **No Rewind Point at an EVA split.** An EVA is still a split in the recording DAG (an `EVA` BranchPoint with the vessel continuation and the kerbal as children, `parsek-flight-recorder-design.md` section 4.6), but `RewindPointAuthor.Begin` refuses it before anything is written (`RewindPointAuthor.IsReFlySplitType`; every authoring path funnels through `Begin`, so this is the one gate) and logs `[Rewind] Split type=EVA: no Rewind Point (Re-Fly is for vessel separations only) bp=<id>`. Undock, JointBreak and Breakup authoring is unchanged.
- **Leaving an external seat is an EVA, not an undock (owner ruling 2026-10-24).** V: "a kerbal leaving an external seat is an EVA, as we get a vehicle and a kerbal; undock is between vehicles, as we get two vehicles at the end". A seat dismount and a claw releasing a kerbal reach Parsek through stock's `Part.Undock` with no EVA event, so `ParsekFlight.OnVesselsUndocking` checks the shape first: a split that leaves a vehicle and an EVA kerbal is recorded as an EVA branch (the kerbal's name on the child, no Rewind Point, never a Re-Fly slot), and only a split that leaves two vehicles is an Undock. Taking a seat stays a Dock merge that stamps the seat's vessel. Lane SEAT-1 (todo GC11-SEAT-DISMOUNT-RECORDED-AS-UNDOCK).
- **An EVA kerbal is never an Unfinished Flight.** `UnfinishedFlightClassifier` rejects a chain tip or subject carrying `EvaCrewName` with `evaNotSeparation`, whatever its terminal (`Destroyed` included), before the terminal is read; the candidate-shape and stash-shape helpers refuse the same recordings. A slot of a legacy RP authored at an EVA BranchPoint is refused with the same reason on the VESSEL side too: rewinding to the EVA moment to fly the vessel is still an EVA Re-Fly.
- **A released asteroid or comet is never a slot (owner ruling 2026-11-15, "No Re-Fly for rocks").** The rock records as its own branch and spawns real at its tip, but `ParsekFlight.IsReFlyControllableVessel` (the predicate behind `SegmentBoundaryLogic.IdentifyControllableChildren` and the background split RP hook) never counts a SpaceObject or a rock-only vessel, so releasing a rock alone authors no Rewind Point; a ship that carries a grabbed rock keeps its command module and still counts. A slot of a legacy RP held by a rock's own recording is refused by `UnfinishedFlightClassifier` with `spaceObjectNotFlyable`.
- **A shot fired by a mod's gun is never a slot** (Impact!, 2026-12-28, todo IMPACT-GUN-SHOTS). The shot records as its own branch, but it has nothing to steer with, so a part with the module `KineticImpactor` does not count as a command part in `ParsekFlight.IsReFlyControllableVessel`: firing a gun authors no Rewind Point. A ship that carries such a part keeps its own command module and still counts.
- **Legacy EVA Rewind Points get no load-time reap.** An RP an older build authored at an EVA BranchPoint loads best effort (1.0 save-format ruling, 2026-11-04): it never surfaces in UF (`evaNotSeparation`) and is subject only to the ordinary reaper.
- **A separation slot follows its own vessel through the crew's EVA** (section 1.6): an EVA from the separated vessel no longer ends that slot's flight; a crew member who steps out and climbs back in is part of the vessel's history, and re-flying the vessel from its separation rewrites that EVA.
- **Unchanged:** an EVA taken DURING a Re-Fly of a vessel is still a structural mutation that auto-seals the slot on merge (section 4.9). A kerbal who goes EVA from the re-flown vessel during the session keeps its own recording: the session's own new recordings are never supersede sources, so the merge closure does not reach them (section 6.3; enforced by `EffectiveState.CollectActiveSessionOwnedRecordingIds`, section 6.12 step 4). How such a session merges is section 6.12's "A session that went EVA".

### 1.6 A separation slot follows its own vessel through the crew's EVA (owner ruling 2026-09-27)

> Re-Fly is available from the point of separation, respecting the sealing rules defined in the design docs.

section 1.5 removed the EVA Rewind Point that used to cover a crewed vessel whose flight continued after an EVA. Before this section the separation slot's walk stopped at the vessel's first EVA branch point, so a stage that staged, put Jeb out for an EVA report, took him back and then crashed was refused `downstreamBp`, while the same crash with no EVA was offered. The owner decisions of 2026-09-27:

1. **The walk.** `EffectiveState.WalkSlotVessel` (behind `ResolveTerminalRecordingAcrossSwitchContinuations`, and therefore behind `EffectiveTipRecordingId`, `ChildSlot.EffectiveRecordingId`, the reaper, Seal, Stash, `IsVisibleUnfinishedFlight`, Site A / B-1 / B-2, RP slot resolution and `LoadTimeSweep`) follows, in addition to chain hops and `VesselSwitchContinuation` points: an `EVA` branch point the vessel authored, to the child with the vessel's own `VesselPersistentId` and no `EvaCrewName`; and a `Board` branch point whose merged child carries the vessel's pid and whose every other parent is one of the vessel's OWN EVA crew recordings (the kerbal's recording, its chain siblings and its switch-continuation segments, registered when the walk crossed the EVA). A walk that starts mid-stretch (the vessel continuation after an EVA is a slot member too) first registers the crew of every own EVA behind its start, so it reaches the same tip as the walk from the origin. The chain tip, terminal, stable-leaf / focus rules and the rule-4 downstream check are then read at the vessel's real tip. Every other branch point still stops the walk: `Dock`, `Undock`, `JointBreak`, `Breakup`, and a `Board` by a kerbal from ANY other vessel (`boardForeignParent`: the vessel merged with a foreign vessel's crew, the same kind of world interaction as a dock). Every hop logs `[Supersede] SwitchContinuationWalk: hop ... kind=switch|eva|board`; a stop logs its reason (`evaNoVesselContinuation`, `boardNotSameVessel`, `boardForeignParent`, `notSwitchBranchPoint`, ...). The one reader that keeps the switch-only walk is the map-presence chain-tip segment borrow in `GhostMapPresence`, a rendering read that is not a slot question.
2. **A kerbal who left for another vessel blocks the slot.** When a kerbal who went EVA from the vessel after the separation did NOT come back to it - his history ends in a `Board` or `Dock` the vessel walk did not pass through - the slot is not re-flyable: `UnfinishedFlightClassifier` rejects it with the grep-stable reason `evaCrewJoinedForeignVessel` (logged with `kerbalRec=`, `joinBp=`, `joinType=`), right after the `downstreamBp` check and before the terminal is read, and Site B-1 auto-seals on it like `downstreamBp`. A kerbal left standing on EVA at the end, or who died on the EVA, does not block. With several EVAs, one kerbal who left for a foreign vessel is enough to block the slot.
3. **The re-fly rewrites the EVA.** The kerbal was aboard at the rewind point, so the Re-Fly closure (section 6.3) admits the vessel's own EVA crew recordings hanging off its EVA branch points after the rewind UT, everything they produced (their `GroundPartPlaced` members, found by parent id; their flags live on the kerbal recording), and the vessel segment after a same-vessel Board. At merge time the closure root is the walked tip, so the closure is seeded with the own-vessel stretch walked BACKWARD from the root to the slot origin (stopping before any recording whose sampled content starts before the rewind UT, and at a re-fly fork). When that stretch starts with the tree-branching parent that spans the rewind point (section 4.8), `RecordingTreeSplitter` splits THAT recording (not only the marker's `SupersedeTargetId`) and the forward closure from its TIP reaches the whole walked history. A kerbal DEATH on such an EVA is undone by the re-fly: its `KerbalAssignment`+Dead row (and bundled death penalty) is tagged to the kerbal's EVA recording, which is in the supersede write-set, so the ordinary tombstone path (section 6.13) retires it exactly like a crash death. The mixed-parent halt stays for anything that merges with a foreign vessel (decision 2 makes that slot non-re-flyable anyway).
4. **Sealing rules across the walked history.** A sealing row (section 2.12: any gain, contract outcome or flight-tagged spend) filed on any recording of the walked stretch - the vessel's later segments, the EVA crew's recordings, the parts they placed - seals the slot (the retire set walks the full merge closure of the slot's tip, `SupersedeCommit.ComputeRetireClosure`, plus the forward closure of the spanning stretch ancestor the merge's splitter would cut, `RecordingTreeSplitter.FindSpanningOwnVesselStretchAncestor`, whose rows after the rewind point move onto its TIP and are retired), the same as one filed aboard. Before 2026-10-19 only credited science (`ScienceEarning`) sealed and automatic consequence rows stayed non-blocking; only loss rows stay non-blocking now. Every member of the stretch reaches the same verdict as the origin: the classifier walks from the stretch HEAD (`UnfinishedFlightClassifier.ResolveSlotStretchHead`) and the value gate reads the retire set of the slot's tip, which is the same for every member. An EVA taken during a Re-Fly still auto-seals on merge (section 4.9); the hard-safety terminals `Recovered` / `Docked` / `Boarded` are read on the vessel's real tip.
5. **The Kerbals window's Lost hover** ("If that mission has a rewind point, re-flying it can undo the loss.") and the stock-screen Lost explanation name that way back only when an open Unfinished Flight exists whose re-fly would actually reach the loss: the kerbal's death recording lies in the stretch the re-fly of an OPEN slot (tip `CommittedProvisional`) rewrites - he died aboard that slot's vessel, or on an EVA from it (`EffectiveState.ComputeOpenSlotReFlyReachRecordingIds`, pure predicate `KerbalsPresentation.ShouldOfferLostReFlyRemedy`). Otherwise the sentence is omitted.

Rewind and strip need nothing special: at the rewind point the kerbal is aboard the vessel in the quicksave, the strip keeps the selected vessel with its crew, and the kerbal's old EVA recording is session-suppressed, so it plays no ghost during the re-fly.

A kerbal-free probe slot (no EVA possible) walks exactly as before. A kerbal who re-boards the vessel AFTER it docked with something cannot be reached: the walk already stopped at the `Dock` (`downstreamBp`).

### 1.7 Debris-only staging and a switch-away do not end a slot (owner ruling 2026-09-28)

The walk still stops at every `JointBreak` / `Breakup` / `Launch` branch point, but `UnfinishedFlightClassifier.HasBlockingDownstreamBranch` no longer reads each of them as `downstreamBp`. Two branch points leave nothing re-flyable downstream and do not block:

1. A `Breakup` / `JointBreak` with at least one recorded child, ALL of them debris with another pid, and no Rewind Point of its own: a spent stage dropped by a vessel that kept flying (the crash coalescer's breakup-continuous shape, where the parent keeps recording past the split). A branch with no recorded child, or a child missing from the tree, still blocks.
2. A post-switch `Launch` branch point: the stamp the recorder leaves on a vessel the player switched away from while idle.

Every branch point the walked TIP is a parent of, at or after the Rewind Point's own branch point, is checked by parent id, not only the tip's `ChildBranchPointId`: a later staging overwrites that link, so an earlier controllable split on the tip segment (a probe core dropped before the debris) still blocks. An earlier segment of the walk is not re-scanned (CHILD-BRANCH-SINGLE-SLOT-OVERWRITE). A controllable child, a same-vessel child, any other branch type, a resolved downstream Rewind Point, or an unresolvable branch point still blocks, as before. A non-blocking downstream branch logs `[UnfinishedFlights] ... downstream bp=<id> ignored`; a blocking one names itself as `blockingBp=` on the `downstreamBp` verdict.

The ruling covers the Re-Fly session too: at merge, Site B-1 reads the same verdict (no `classifierClosed:downstreamBp`), and the structural-mutation gate (`SupersedeCommit.HasReFlySessionStructuralMutation`, section 4.9) skips a debris-only session staging through the same `UnfinishedFlightClassifier.IsNonBlockingDownstreamBranch` test (Verbose `[Supersede] StructuralMutation scan: ... ignored N debris-only staging branch point(s)`). A Re-Fly that only drops debris therefore does not seal its slot; one that drops a probe core or crew, goes EVA or undocks still does.

### 1.8 A committed interaction seals a vessel's or kerbal's fate (owner rulings 2026-11-30)

> "the moment mission B interacts with mission A, the station re-fly recording of A gets sealed (the other half might stay re-flyable if nothing sealed it), because an external event fixed the timeline; A and B recording tips would be pushed to after they interacted, so they would be ghosts up to that point" (19:16Z)
>
> "if I interact with a mission vessel or kerbal, then mission gets committed, then I rewind - the mission vessel and kerbal are ghosts, because they're fate is sealed on the timeline" (19:21Z)
>
> Other objects a committed mission interacts with follow the same rule: the rewind / Re-Fly save is edited so it does not create a real object for them (19:24Z).

Ruled while fixing todo REFLY-ACTIVE-VESSEL-DESPAWNED-BY-GHOSTER (re-flying a station that a later committed mission docks to despawned the station the player was flying). Second-opinion analysis: `/mnt/project-files/bugfix-2026-11-30/sealed-fate-analysis-fable.md` in the project files (not in the repo).

**The game rules, as a player sees them.**

1. **An interaction seals.** When a committed mission B interacts with a vessel or a kerbal that belongs to an earlier mission A (docks to it, grabs it with a claw, boards it, transfers crew, parts or inventory to or from it, takes a kerbal out of it, or a supply route delivers to it), the fate of that vessel or kerbal is fixed by B. Its Re-Fly slot in mission A is sealed: it is no longer offered, Stash cannot reopen it, and every way of starting a Re-Fly (the Unfinished Flights list, Retry, the automation seam) refuses it with the reason. A rendezvous with no contact does not seal.
2. **Only the touched half is sealed.** The other slots of the same Rewind Point stay re-flyable unless something else sealed them (the booster of the docked-to station can still be re-flown).
3. **A seal is permanent.** It does not lift later. A mission that commits after the Rewind Point was made seals the slots it touches at its own commit, and saves made before this rule are sealed on their next load. A Re-Fly session already running on a slot that becomes sealed is not cut off: its Discard always works, and its Merge is refused.
4. **After a rewind, sealed things are ghosts until the interaction.** Rewinding to before B's interaction does not hand the player a real copy of the touched vessel or kerbal: the vessel plays as a ghost (its recorded flight, then a hold ghost) and becomes real only at the end of the committed history that touched it (the chain tip, which is pushed past the interaction); the kerbal cannot be assigned, hired as a stand-in or flown until then. The load does this by editing the loaded game (the rewind hold pass), never the Rewind Point's quicksave on disk.
5. **Sealed vessels cannot be flown or disposed of early.** In the Tracking Station and at the Space Center vessel markers, Fly is greyed for such a vessel with the reason on its stock tooltip, the same way Recover and Delete already are (GC-2); the stock handlers refuse the click. Flying it early would let the player change or recover it (and be paid) while the committed history still spawns its recorded copy later.
6. **Supply routes.** A vessel a supply route delivers to is sealed like a docked-to vessel; to re-fly it, delete the route first (the same wording as the existing refusal for the part of a flight a route is built from).
7. **Rescued kerbals.** A kerbal a committed mission rescued (taken out of a stranded vessel) is a ghost until that rescue flight ends: after a rewind he is not usable crew and gets no stand-in. When the rescue flight ends he becomes crew where the flight left him (aboard its end vessel, or at the Astronaut Complex when it was recovered). If he does not exist in the loaded save (the rescue contract appeared after the rewind point), he is created as crew at that moment, under his name.
8. **The stranded vessel after a rescue.** The vessel he was taken from is a ghost until the rescue, then becomes a real empty derelict where the committed history left it.
9. **Contracts tied to a touched object.** A rescue or part-recovery contract whose completion is committed cannot be completed earlier after a rewind (its object is a sealed ghost). Other contracts can still be completed earlier, as before.

10. **A kerbal who flies again (owner, 2026-12-29, "A. He comes back", "good idea").** A kerbal who dies in a crash that can still be re-flown comes back as the game's respawn setting says, like any other. Once a new flight with him is saved, that crash is closed for good: he cannot be saved from it any more, or he would be in two places. The same holds for a kerbal who left the piece alive (a crew mod, a terminated ship) and has flown since. His row in the crew list says so before he is seated, and Parsek never seats him by itself while another kerbal is free. Only a kerbal who really sat in the ship counts: a stand-in who flies closes no flight of the kerbal he stands in for. The game's own rule stays: a kerbal the player left seated in the editor is still seated the next time it opens, with the note on his row.

**How it is built (for the implementer).** There is one predicate for "the committed future uses this vessel": the rewind hold classifier (`ReFlyInvokeHold`, `ParsekScenario.RewindVesselHold`), which already counts chain claims, a committed recording flying or recovering the vessel, and docks / boards that change it. The slot seal reads it at the Rewind Point's UT, counting only claims after that UT and ignoring claims from recordings inside the slot's own re-fly closure (so section 1.6, the vessel's own EVA, keeps working). Identity is launch-guid aware: a pid match seals unless the launch guids conclusively differ (section 2.12, "every doubt seals"). The refusal lives in the one Re-Fly gate (`RewindInvoker.EvaluateCanInvoke`) and in the classifier (`UnfinishedFlightClassifier`, Stash, Site B-1, the auto-seal preview); GC-2 and the Fly greying read the same predicate. No new save key: the seal is the existing `MergeState` flip to Immutable.

**Status.** Ruled 2026-11-30, built for vessels in separate PRs (a kerbal who only flies again, with no contact, seals too since the ruling of 2026-12-29, rule 10, built the same day, below): the seal predicate and gate (todo REFLY-ACTIVE-VESSEL-DESPAWNED-BY-GHOSTER, PR #2929, as built below), writing the seal into `MergeState` at commit and on load and refusing the Merge of a session whose slot became sealed (todo REFLY-INTERACTION-SEAL-PERSIST, built 2026-12-02, below), Fly greying (todo FLY-GATE-CLAIMED-VESSEL, PR #2939), rescued kerbals (todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER), the stranded vessel and rule 9 for rescue and part-recovery contracts (todo REWOUND-RESCUE-POD-STAYS-LIVE, section 10.13; the plain rewind and Discard Re-fly holds only so far). A deployed ground part a later flight's kerbal retrieves is adopted into that flight like the construction pick-up, so the rewind hold takes it, and a Klaw grab of an asteroid holds the rock even when the grab's branch point carries no launch guid (2026-12-02); an old dock or board claim with no launch guid holds an ordinary vessel only when that vessel's root part flightID is in the claimer's merged-vessel snapshot, so a ship an older recorded flight docked to is held even when that flight later ended recovered or lost (2026-12-10, PR #3141, as built below). Rule 5 beyond the chain: a vessel the committed future flies, recovers, changes or rescues from is held on a stock revert too, and GC-2 / the Fly greying read the hold classifier's own arm (2026-12-02, as built below). Tracked as todo SEALED-FATE-RULINGS-2026-11-30.

**Rule 10, the arguments.** With respawn on, the default in Easy and Normal (2 hours), a crewed crash closes as soon as its pilot flies the next saved flight, also in saves of today; that is why the row says it first. His own idea of 2026-12-29 17:30, "analyze if we can block the respawn until that re-fly is sealed", works too and was the other option (B): not taken, because a lost kerbal has no stand-in and still counts toward the crew limit (5 at the first level), so a beginner who loses three of four has one pilot and one hire left until he finds Seal, and the rule above would still be needed for kerbals who left alive and for the saves of today. Also not taken: the Re-Fly stays open and only its merge is refused while a kerbal is missing for a later flight; that refusal can come after an hour of flying. As built: below.

**As built: the Re-Fly slot seal (PR #2929, rules 1-3 and 6 for vessels).**

- **One derived predicate, `SlotInteractionSeal`.** A slot is sealed by either of these, in any committed tree, after the Rewind Point's UT, unless it lies inside the slot's own re-fly closure (below):
  - a claiming branch point whose target is the slot vessel. This is the ghost chain walker's `GhostingTriggerClassifier.IsClaimingBranchPoint`: dock, klaw grab (a `Dock`), foreign board, undock, with the parent of a merge and the child of a split as claimant;
  - a recording of the slot vessel, which is `ReFlyInvokeHold.TryFirstFutureUse` evidence `flies` / `recovery`. This covers a foreign inventory or construction adoption, which records the vessel in the adopting tree, and background-event claims (C7).

  Identity is the slot vessel's launch (the pid, unless the launch guids conclusively differ) or a Parsek spawn of it: a tip spawn regenerates the pid and stores it as `SpawnedVesselPersistentId`, so a later mission that docks to the spawned copy names that pid (`VesselLaunchIdentity.CandidateMatchesRecording` with `matchSpawn`). The same identity serves route stops.
- **Supply routes (rule 6, Q2).** A committed or dormant supply route also seals the slot when one of its stops delivers resources or stored parts to the vessel. A pickup-only stop does not.
- **What does not seal.** A rendezvous with no contact (no claiming branch point, no recording of the vessel) leaves no trace and does not seal.
- **Permanent (C2).** The seal is derived on every read from the committed trees and routes, and that derivation is the authority every gate reads. A claim stays a claim when a Re-Fly later superseded the claiming recording, and a committed tree is never removed, so the seal never lifts. A route seal lasts while the route exists. The per-slot committed-tree verdict is cached on everything it reads (the committed recordings and tree count, the supersede rows, the ledger and its tombstones, the launch-identity links); the route half is read live (todo SLOT-SEAL-CLOSURE-BUILT-PER-FRAME).
- **Retroactive.** Because the seal is derived, it already covers saves made before it shipped. The `bdock-recorded` station slot (slot 0 of `rp_72eb`, docked to at UT 8949.3) is sealed on load; its slot 1 stays open.
- **Written into `MergeState` (rule 3; todo REFLY-INTERACTION-SEAL-PERSIST).** `SupersedeCommit.PersistInteractionSeals` flips the effective tip of every slot a committed tree claims from `CommittedProvisional` to `Immutable`, the flip the player's Seal and the merge auto-seal make, then bumps the supersede version and runs the rewind point reaper. It runs at every tree commit, after a Re-Fly merge clears its marker, and on load (the load sweep, which covers saves made before it). It is skipped whole while a Re-Fly marker is live (the session owns its rewind point's slots until it merges or is discarded); the marker clear or the next load writes it. The flip cannot be undone, so only a claim whose identity is positive is written: both launch guids known and equal (link rows followed), or the pid of a genuine Parsek spawn of the vessel. A pid-only match the guids merely fail to contradict still seals the slot through the derived gate ("every doubt seals") but stays derived only, logged once as `Interaction seal not written: ... identity=pid-only`. A route seal is never written, because it lifts when the route is deleted. No new key and no format bump; a build that predates the seal reads the slot as closed.
- **A session already running on a slot that becomes sealed (rule 3).** Its Merge is refused through the merge dominance check's own refusal (`ReFlyMergeDominance.EvaluateForMerge`, pool `interactionSeal`): the merge dialog offers Discard only and says why, and a Merge click re-shows it. The check reads the same derived seal with the attempt's own recordings left out. The start gate already refuses a sealed slot and vessel switching is blocked during a Re-Fly, so the case that reaches it is a supply route created during the session.
- **A kerbal who has flown since (rule 10, 2026-12-29).** `SlotInteractionSeal.TryFindCrewClaim`, asked after the vessel claim and before the routes, reason `crewFlewAgain`, player text `<name> has flown again since - this flight is sealed`.
  - The slot's crew is the start crew of its origin recording, less everyone a separation or an EVA at or before the Rewind Point took off it (`ReadSlotCrew`), whichever piece of its own chain that separation hangs on after an optimizer cut. Who sat there is the seat record (`EffectiveState.WhoFlew`), so a stand-in counts as himself. A recording from before the seat record names the owner when his stand-in flew, so such an old flight closes the owner's crash ("every doubt seals").
  - A flight counts when it starts after the Rewind Point, is saved, is not debris and lies outside the slot's own re-fly closure. A superseded flight does not count: a Re-Fly's fork carries the kerbal's part of it. A later segment of a chain he was aboard before the Rewind Point does not count either (it repeats the first segment's crew).
  - It is computed on every read and no pass writes it into `MergeState` (a commit or merge that already finds the claim leaves the slot closed, as with any seal), so it covers the saves of today and needs no save key. A plain rewind does not lift it: the saved flight is still on the timeline.
  - The note beforehand: `ReFlyClosingCrew` works out, whenever a crew list is built or a crew is picked, whose next flight closes a Re-Fly that a row offers now. The crew dialog's row reads `Pilot, closes a Re-Fly` and its stock tooltip says which ship and separation (text only, the row stays live; `docs/dev/design-gui-inventory.md`).
  - Nobody seats him while another is free: stock's own default crew (`CrewDefaultManifestPatch`, on `KerbalRoster.DefaultCrewForVessel`), the dialog's Fill button, the seat a reserved kerbal had to leave (`CrewAutoAssignPatch.PickNextFree`) and the kerbal a crew mod asks the game for (`KerbalModPickPatch`) all take him last. Stock's editor reuses the crew of the ship it had open while they are all free (`ShipConstruction.ShipManifest`, KSP 1.12.5 `EditorLogic`), and a kerbal the player had seated there stays.
  - Lanes RF-46 (his flight closes the crash) and RF-47 (a stand-in's does not).
- **Who reads it.**
  - `UnfinishedFlightClassifier.TryQualify` reads it with reasons `claimedByCommittedFlight` / `crewFlewAgain` / `routeDeliversToVessel`. Through it, the Unfinished Flights list, Stash (which overrides only the `stableTerminal*` reasons), Site B-1 and the auto-seal preview all see the seal.
  - `RewindInvoker.CanInvoke` reads it as precondition 8 (section 6.8). The Fly buttons, a stale confirm click, Retry and the test seam all go through that gate, which logs `CanInvoke: refused ... reason=<code>`.
- **Gate order.** The seal is checked after the value gate (precondition 7), so a slot the value gate already sealed keeps naming its `recordingAction:` row.
- **The gate refuses only a sealed slot.** It does not demand an open tip, so a closed focus slot nothing used stays re-flyable through the seam (lane S1.5).
- **The slot's own re-fly closure is exempt, not its whole tree.** Inside the slot's own tree, the closure (`SlotInteractionSeal.BuildOwnClosure`) is the slot recordings, their chain segments, every child of a branch point one of them is a parent of (its own EVA crew, switch continuations, its own docks and undocks, a staging's halves; never the Rewind Point's own branch point or one at or before its UT, so a slot whose origin flew on through the separation does not take in the other halves), and the Re-Fly fork a supersede row replaces one with, to a fixed point. A claiming branch point whose claimant or any parent is in the closure is the vessel's own branch (the classifier's `downstreamBp` and the section 1.6 rules decide it), and a recording in the closure, or one starting before the Rewind Point's UT, is the vessel itself. Anything else in the own tree seals: a sibling of the same mission, flown later from the Tracking Station, that docks to the slot vessel while it is a finished leaf makes a one-parent dock the slot vessel's tip never links to, and the chain walker claims the vessel through it, so the slot is sealed. A tree being committed stands in for the committed copy of its id.
- **Backstop.** A Re-Fly that still reaches a claimed vessel keeps it live. The chain ghoster never ghosts the live Re-Fly session's vessel and logs a Warn when it has to (flight-recorder design 12.5). No other claimed vessel is exempt: a Tracking Station or KSC-marker Fly to a claimed vessel is refused before the load (FLY-GATE-CLAIMED-VESSEL, PR #2939). A live vessel that only shares the claimed pid (a fresh launch of the same craft after a rewind took the claimed vessel out of the world) is another launch and stays live; launch identity decides, and an unknown guid seals. A flight load outside Re-Fly onto the claimed vessel itself (an F9 to a quicksave flying it) ghosts it and then leaves for the Space Center with one screen message naming the vessel and the date it becomes flyable (CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY, the recommended option; flight-recorder design 12.5).

**As built: rule 5 beyond the chain (2026-12-02, todo SEALED-FATE-RULINGS-2026-11-30).**

- **One scan.** `ParsekScenario.ScanCommittedFutureUses` is the hold classifier's predicate for a world of vessels (pid, launch guid, crew) after a cutoff UT: the chain arm (`RewindVesselHold.CollectChainHolds`, optional) and the future-use arm (`ReFlyInvokeHold.Classify` over ERS / ELS: a committed recording of the vessel's launch flies or recovers it, a committed dock or board changes it, a committed rescue takes a kerbal out of it; a claim by a superseded or non-replaying recording skipped; a space object's unstamped claim takes the object's guid; any other unstamped claim takes the guid of the world's vessel with its pid only when that vessel's root part, by flightID, is a part of the vessel the claiming tree recorded right after the dock or board, `ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches`). A use counts only by positive launch identity (pid equal and both launch guids known and equal). A part's flightID (`uid`) is drawn at random per part at launch (`ShipConstruction.AssembleForLaunch` -> `GetUniqueFlightID(flightState)`, KSP 1.12.5) and survives a dock, so unlike the craft-baked pid it tells two launches of one craft apart; the root part and not any part, because the merged vessel also holds the claimer's own parts, which a vessel it undocked from earlier may still carry. An unstamped claim with no snapshot, or whose same-pid vessel's root is not in it, still holds nothing. The plain rewind hold, the Discard Re-fly hold, the stock revert hold and GC-2 all read it.
- **The stock revert hold.** A stock revert is an in-session load: the committed trees stay in memory, and a tree committed during the reverted flight (the pre-switch Merge to a loaded vessel) can use a vessel of the reverted world later. `OnLoad` runs `ApplyStockRevertVesselHolds` on `LoadKind.StockRevert` (phase `revert-vessel-holds`, after the tree state restore): cutoff the loaded save's clock, the scan's future uses minus three groups, then each remaining vessel gets a hold with a copy of it as its hold ghost's shape (`HoldWorldVessels`, which releases the end spawn claim of every recording that flies it), ADDED to memory's holds (`RewindVesselHold.AddHolds`; replacing them would drop holds of the last rewind whose vessels the reverted world no longer carries). Left out: the reverted flight's launch vessel (the scene-entry vessel, `SceneEntryVesselScope`, pid and launch guid: after a Revert to Launch the pad vessel shares pid and guid with the reverted flight's committed launch and stays the player's; a relaunch of the same craft has a fresh guid and is not it), a vessel a chain claims (the flight load's chain feed holds it, as before), and a vessel already held (pid, and the launch guid where both are known). An earlier revert's own claims on its launch vessel were already dropped by the scan (below). Log: `Stock revert vessel hold: world=... futureUses=... held=... added=... launchVesselSkipped=... chainHeldSkipped=... alreadyHeld=... scene=... worldEdit=... earlierRevertClaimsSkipped=... revertTreesRecorded=...`.
  - **Into FLIGHT the vessel list is left alone** (`ParsekScenario.StockRevertStripsWorld`). Stock runs the scenario OnLoad inside `Game.Load`, before `FlightState.Load` builds the vessels, then focuses `FlightGlobals.Vessels[FocusVesselAfterLoad]`, the post-init active vessel's INDEX, and keeps Revert available only when `protoVessels[FocusVesselAfterLoad].vesselID` is the post-init active vessel's (decompiled `FlightDriver.RevertToLaunch` / `Start`, KSP 1.12.5). Taking out a vessel listed before the pad vessel would shift that index: the player would land on another vessel and lose Revert. The held vessel loads, and the flight load's hold restore (`RestoreRewindVesselHolds`, hold-live, the path a plain rewind's stale world takes) despawns it in `OnFlightReady`, once the focus is settled, and draws its hold ghost. A Revert to the editor has no focus index: the vessel leaves the list there, with the spawn-state reconcile and the orphaned-crew rescue after it, as a plain rewind does.
  - **The launch vessel is recorded with the reverted flight's own recordings** (`RewindVesselHold.AddRevertLaunch`: pid, launch guid, the recording of every use the scan counted for it at the revert, `ParsekScenario.CollectRevertLaunchClaimants`, and the tree + chain of each one on a chain), only on a real scene-entry match in the reverted world (a Revert to the editor has none). The vessel was launched at the reverted-to clock, so every committed claim on it then is the reverted session's own. The record is saved beside the holds (`REVERT_LAUNCH` children of `REWIND_VESSEL_HOLDS` with `pid`, `guid` and `rec` values and `CHAIN` children with `tree` and `chain`, additive), installed by every load that installs the save's holds and dropped by a load that clears them (a plain rewind, a Discard Re-fly, a Re-Fly start: those worlds are rebuilt from their own save). The scene-entry value is memory only and moves with the next flight, so without the record the pad vessel would read as held after a scene change or a cold load (Recover greyed, `LaunchSiteClear` blocking the pad until the reverted flight's end).
  - **The exemption is per claim.** The scan drops a use of a recorded revert launch vessel only when its claiming recording is one of the record's recordings or an optimizer piece of one: its tree + chain is a stored chain, or the chain a recorded recording is on now (a split keeps the head's id and puts both halves on one chain; a merge keeps the earlier piece) (`RewindVesselHold.IsRevertLaunchClaim`, inside `ReFlyInvokeHold.Classify`, before the vessel's uses merge into one entry, so an exempt earlier "flies" use never hides a later dock). Every other claim still holds and greys it: a later mission that docks to, boards or rescues from the handed-back vessel, and a later flight of it in the reverted flight's own tree. The scope is not the tree because flying the handed-back vessel can continue that tree: the switch consume picks the committed tree whose restorable recording of the launch ends latest (`ParsekFlight.TryFindCommittedTreeForSpawnedVessel`), which is the reverted flight's when no other tree recorded the vessel later, and attaches a switch continuation, a new recording on no chain, under its leaf. It is recorded, not derived from the committed data: the flight's own recordings flying that launch later are a genuine future use of any other copy of it (a later continuation flight of a station still holds and greys it, rule 5), and only the revert event says this copy was handed back to the player.
  - **A chain-claimed vessel stays a ghost after that flight too (2026-12-30, todo REVERT-LOSES-CHAIN-SHIPS-AFTER-THE-FLIGHT).** The revert still leaves it to the flight load's chain feed, which takes it out of the world. The feed now leaves a hold with a copy of it (section 10.13), so the Tracking Station and every later flight show it until its flight takes it over. When the revert lands between two uses of the ship, that hold takes the use still ahead and not the first one, by the rewind's own scan (2027-01-01, `ParsekFlightSpawnHost.NextUseOfChainShip`; "A ship used twice" in section 10.13).
  - F9 is a cold load and restores the quicksave's own committed set, so it needs no such pass.
- **GC-2 and the Fly greying.** `ClaimedVesselDisposalGate.IsHeldLive` (Tracking Station Recover / Delete / Fly, the Space Center markers, Alarm Jump outside flight) and `FindHeldLive` (the launch-site check) run the chain arm first and then the scan's future-use arm for the vessel at the current UT; the only exemption is the scan's per-claim one for a recorded revert launch vessel (no scene-entry exemption of its own, which would cover every later claim too). With no committed recording neither arm reads the clock or the vessels, as before. A future-use hold logs `Claimed vessel held by a committed future use: pid=... evidence=... rec=... firstClaimUT=... site=...` (rate-limited) and the refusal line ends `a committed future flight flies, recovers or changes this vessel later`; the tooltip is the reservation sentence with no date (the chain's spawn UT is the only date the gate knows). The gate is event-driven (a selection, a click, a dialog), so the scan is not cached.
- **Not covered.** A save written before holds existed and cold-loaded with such a vessel still real: no hold pass runs on a cold load, though GC-2 now greys the vessel's Fly, Recover and Delete.

### 1.9 Unfinished Flights lists only ships that need something (owner ruling 2026-12-29)

His words: "the flights get auto sealed if they are flown and interact with the universe" and "if i undock some probes from a mothership and some of them stay in orbit while others crash, am I able to continue the flights of all of them? because we need the system to allow for that". Then his pick: "A. Only crashed or falling ships".

**The player's rules.**
1. After a separation every ship that survived is a real ship and can be flown on from where it is. Every one, crashed or safe, can be flown again from the separation until its flight is closed. One does not block the others.
2. Unfinished Flights lists only the pieces that crashed, are still falling back down, or whose landing Parsek only predicted, whoever launched them.
3. A ship left safely in orbit, landed or on its way out of a planet's pull is not listed. Fly (back to the separation) and Seal stay on its own row.
4. A flight closes when the player seals it, when the ship docks, lands or earns something, when another mission uses it, or when a kerbal who was aboard at the separation flies again (1.8). Flying it to another orbit does not close it.
5. A ship that is flown on and then crashes while its flight is open is listed from then on.

Example: a mothership drops four probes near the Mun; 1 and 2 stay in orbit, 3 and 4 crash. Listed before: all four. Listed by the rule: 3 and 4. Probes 1 and 2 can be flown on, or released again from their own rows.

**Why.** The list filled up with ships that need nothing: a tanker that visited a station, the station itself, every satellite of a carrier. After ten visits the one crashed lander hid among them. In the committed test saves 26 of 33 open slots began as ships parked in orbit and 5 as crashes.

**What was weighed.** *Every ship left behind, with Seal as the cleanup* is the rule of v0.9.1 (section 11); it loses nothing but asks for a click per healthy ship. *Leaving out only ships that came up on another launch* was the first proposal and was withdrawn: the satellites of one carrier still fill the list, and a satellite brought up separately could no longer be released again. The rule taken is no voluntary-action heuristic (2.3, 11): it reads how the flight ended, nothing about what the player meant. The price: to release a healthy satellite again the player looks for its row in its mission.

**As built (1.0.7).** Open and listed are two questions:

- **Open**: `EffectiveState.IsUnfinishedFlight` (section 6.19), unchanged. It decides the rewind point, `Fly`, `Seal` and the reaper.
- **Listed**: `EffectiveState.IsListedUnfinishedFlight` = open AND `UnfinishedFlightClassifier.NeedsAttention`. The ending is the one the open test judged (the same walk over the slot's vessel, or the merged Re-Fly that replaced it): `Destroyed`, a predicted touchdown, or `SubOrbital` on a path that is no escape (`EscapingEnding.Is`). A slot stashed in an older save stays listed, because the player put it there; so does an ending that cannot be read.

Listed is what the folder and its counts, both Archive refusals, the hiding of `Rewind` on the row and the Timeline's `Unfinished Flight:` wording read. A safe ship whose slot is open therefore may be archived (if it is lost later, the folder and the Timeline list it all the same, while its own row stays archived), shows `Rewind` as any other row, and keeps `Fly` + `Seal` with the hover of a safely ended ship (section 6.25.3); the Re-Fly dialog says that a merge replaces the good ending, an escape path included (`it was on an escape path`). On the Timeline it is a plain `Separation:` row with `Fly` + `Seal`, and the `Re-Fly` view shows it, so every ship of a separation can be found in one place.

`RecordingTree.DetermineTerminalState` stores an escape as `SubOrbital`, so before 1.0.7 even the ship the player flew himself was listed as if it were falling; the stored state is unchanged, only the list reads the path. No save key is new. Tests: `UnfinishedFlightsListRuleTests`; lanes RF-37 to RF-40.

## 2. Design Philosophy

These principles governed every design and implementation decision. They are listed up front because they inform every section that follows.

### 2.1 Correct visually, minimal, efficient

Borrowed from the project-wide recording-design principle. A Rewind Point is 1–2 MB of quicksave. Many splits do not end in regret. Therefore: RP creation is cheap, deferred, and speculative; reap is eager (as soon as no slot can be re-flown, the file is deleted); cached ERS/ELS views rebuild only when source state changes; supersede filtering is a derived lookup, not a stored field. The v0.9.1 Unfinished Flight predicate runs per-frame on every committed recording in ERS; it is structured as cheap structural gates first, expensive terminal-state-and-focus checks last, with single-line shortcut returns. The closure helper is cached.

### 2.2 Append-only history; slot-level close signal

The recording tree never shrinks. Supersede is a relation stored in a separate list, not a mutation on a recording. Tombstones are append-only. Once a committed Recording's `MergeState` leaves `NotCommitted`, the only field that subsequently changes is `MergeState` itself: it transitions between `CommittedProvisional` (slot open / re-flyable) and `Immutable` (slot sealed / closed) as the slot is sealed (Seal or auto-seal) or re-opened (Stash). No other Re-Fly bookkeeping field on a committed Recording is rewritten; the exceptions to "committed content is never rewritten" are the origin split at merge (section 6.12 step 3, which cuts the recording spanning the rewind point into HEAD and TIP) and the committed-list optimizer, which runs after every commit and on a cold load: it organizes a recording at its commit and is an idempotent catch-up afterwards (flight recorder design section 14.1, "What a commit fixes", lists the cases where it or a resume still changes a committed row under split rule versions 1 to 3). `EffectiveState.IsVisible` (`Source/Parsek/Rewind/EffectiveState.cs`) is computed by walking `RecordingSupersedeRelation` entries; the Recording itself carries no `SupersededByRecordingId` field. Tree-scoped rewind-state purge (triggered by merge-dialog Discard or any other whole-tree discard path, §6.17) removes supersede relations and tombstones for the tree atomically. Two narrower paths remove rows too: the load-time sweep drops a supersede row neither of whose endpoints exists any more (section 6.16), and a merge the load-time finisher gives up removes only the rows and tombstones that merge wrote (section 6.12, owner ruling RULE 4). Phase 3 of the load design deleted the in-session OQ-1 prune and the resumed-tree row hand-back this paragraph used to name. A plain Rewind-to-Launch removes nothing, a dangling row included (section 8). A load of a save file (F9, the Load menu) removes nothing either: it is a cold load that replaces memory with the save's own lists, so the rows of a merge made after that save are simply not loaded (section 6.16, `docs/dev/design-load-restores-the-save.md`). The Revert-during-re-fly dialog's Discard Re-fly option is NOT a tree purge — it is session-scoped (§6.14) and preserves the tree's supersede / tombstone / RP state. Apart from the origin split and the optimizer above, the tree's committed recordings are not rewritten: separate pending-tree discard handles removal of pre-commit recordings, and committed recordings stay in the timeline indefinitely.

A slot's open/closed state is the slot's effective chain+supersede tip recording's `MergeState`: `CommittedProvisional` is open (re-flyable Unfinished Flight or stashed stable leaf), `Immutable` is closed (sealed / concluded / canon). This is the single source of truth. Seal (player invocation) and auto-seal (the merge-time contract, §4.9) both flip the tip `CommittedProvisional -> Immutable`; the transition is permanent and never reversed in-game. (An earlier design used a separate `ChildSlot.Sealed` bit decoupled from `MergeState`; that bit was removed and its meaning folded into `MergeState`.) `ChildSlot.Stashed` remains a separate, monotonic intent signal: it lets a default-excluded stable leaf appear in Unfinished Flights (Stash opens the slot by demoting its tip `Immutable -> CommittedProvisional`) and, once set, blocks any re-stash so a stash-then-seal cannot reopen a closed slot. A Seal or Stash the player makes on another slot of the tree while a Re-Fly of that tree is live survives the merge (owner RULE 1, 2026-11-18): the live Re-Fly tree is a copy taken before the click, so the commit's union / replace keeps the committed copy's `MergeState`, hide, ghost on / off, loop and group settings (`TreeCommitService.PreservePlayerOwnedFieldsOnReplace`); only the re-flown slot's own recordings (the marker's provisional, origin and supersede target) take the merge state the commit gives them.

### 2.3 Broad tombstone semantics behind a value gate; Seal as the player override

Supersede is both a physical-visibility/claim-tracker mechanism and, for reviewed recording-scoped career actions, an Effective Ledger Set retirement mechanism. The tombstone-eligible type list includes contracts, milestones, facilities, strategies, science, funds/reputation, and kerbal consequences whose source recording lies in the superseded subtree. Initial seeds, null-scoped KSC/system rows, already-paid rollout costs, and unknown future action types stay preserved until explicitly reviewed. Because stock KSP systems do not reliably re-emit retired career events, `CommitTombstones` immediately runs a full post-tombstone recalculation and KSP patch pass to reconcile removed active contracts, tombstoned Parsek-managed terminal contracts, science subjects, facility levels, and safe roster-created kerbals while preserving unrelated finished contract history.

The eligible type list stays broad so that the two flights can never both count. What changed on 2026-10-19 (section 2.12) is which flights can be retired at all: a slot whose retire set holds a sealing row (any gain, contract outcome or flight-tagged spend) is not re-flyable, so a merge only ever retires loss rows (crew deaths and bookkeeping, vessel-loss reputation, building damage) and can only raise the career's balances. The broad list and the value gate are one design: narrowing the list would bring back double credit, and dropping the gate would bring back retired credit that later purchases relied on.

The same narrowness governs the v0.9.1 broadened predicate. The classifier auto-includes obvious-feeling cases (Crashed, Orbiting non-focus, SubOrbital, a predicted touchdown). Over-inclusion is handled by the player Sealing the row. Under-inclusion (rover drove 20m and the player wants it re-flyable) is handled by the `Fly` that its row shows while its backing Rewind Point still exists. **No heuristic predicates** beyond the simple terminal-state-plus-focus rule. The R1-R3 voluntary-action heuristic exploration was explicitly rejected.

### 2.4 Crash-recoverable merge

Every staged-commit merge step is journaled through `MergeJournal.Phase` (`Source/Parsek/MergeJournal.cs:53`). Eleven phase strings mark the merge's progress; on load, the finisher reads the phase and drives the merge to completion via idempotent re-run (in-memory mutations of `TreeMerge` / `Split` / `Supersede` / `Tombstone` / `Finalize` are recovered by re-running the same helpers, since each step is value-write idempotent or has its own dedup guard). No phase rolls back: `MergeDialog.MergeCommit` commits the attempt's tree (fork, EVA kerbals, payloads, their ledger rows) before `RunMerge` writes the journal, so the `Begin` save already holds the committed attempt (todo MERGE-BEGIN-ROLLBACK-LEAKS-ATTEMPT). The `Begin` save runs after the in-place-continuation fork migrates into the committed tree (`TreeMerge`), and `Split` (cuts the origin recording at the rewind UT) carries its own DurableSave barrier. The forward-completion path therefore starts at `Begin` (resumed as `TreeMerge`), not `Durable1Done`. The journal IS the durability barrier; the next natural `ScenarioModule.OnSave` flushes each phase's in-memory state to disk. Tests inject a synchronous save stub to exercise every window (see `MergeCrashRecoveryMatrixTests.cs`).

### 2.5 Atomic provisional + marker write

The provisional re-fly Recording and its `ReFlySessionMarker` must land in the scenario in the same synchronous block; no KSP `OnSave` may capture the first without the second. `RewindInvoker.AtomicMarkerWrite` (`RewindInvoker.cs:463`) enforces this: the provisional is added, the marker is constructed and assigned, and a `try/catch` rolls back both if anything throws. There is no coroutine yield, no deferred save, and no frame gap between `CheckpointA:BeforeProvisional` and `CheckpointB:AfterMarker` — the `CheckpointHookForTesting` observer (`RewindInvoker.cs:47`) is the only thing that can see in between.

### 2.6 Player-visible opt-in

A re-fly never happens behind the player's back. It requires an explicit click on the `Fly` button of an Unfinished Flight row; both the virtual group copy and the normal recordings-table copy route through `RewindInvoker` instead of the legacy tree-root launch rewind. The confirmation dialog says what goes back with the clock and what stays (`RewindInvoker.ShowDialog`, section 6.8). Rewind Points are written automatically on every multi-controllable split, but they are invisible until a sibling ends up Unfinished - the player sees the UI entry only when it is actionable.

### 2.7 Observable from logs alone

Every decision point in section 6 and every RP / marker / journal / sweep / reap state transition emits a log line. The tag catalog in section 12 is what a KSP.log reader needs to reconstruct a session's history: the `[Rewind]`, `[RewindSave]`, `[RewindUI]`, `[ReFlySession]`, `[Supersede]`, `[LedgerSwap]`, `[MergeJournal]`, `[LoadSweep]`, `[UnfinishedFlights]`, `[CrewReservations]`, `[RevertInterceptor]`, `[Recording]`, `[ReconciliationBundle]`, `[ERS]`, `[ELS]` tags appear exactly where section 6 and section 12 say they do. The predicate gates emit `[UnfinishedFlights] Verbose` lines with structured reasons (`crashed`, `stableLeafUnconcluded`, `predictedTouchdown`, `evaNotSeparation`, `evaCrewJoinedForeignVessel`, `sealedTipClosed`, `downstreamBp`, `noFocusSignalOrbiting`, `stableTerminalFocusSlot`, `recordingAction:*`; a verdict read through the vessel's own EVA carries `walkedEva=N walkedBoard=M` after its `side=` token); Site A and Site B-1 emit `[UnfinishedFlights] Info` on promotion with the resolved slot+RP; Seal accept/cancel logs the slot's tip `mergeState=<old>-><new>`. A KSP.log reader can reconstruct why every row appeared or didn't, and what the Seal action did to each slot.

### 2.8 Predicate is shared; safety gates cap retry intent

The Unfinished-Flight membership predicate is shared between Site A (original tree commit) and Site B-1 (re-fly merge classification) for diagnostics and crash detection. Manual Stash is the player's intent signal for a stable leaf, but retry intent is capped by hard safety gates: no recovered/docked/boarded terminal, no downstream structural/world interaction, and no sealing row in the slot's retire set (section 2.12; before 2026-10-19 only a credited `ScienceEarning` counted). The gates read the slot's whole walked history (section 1.6): the vessel's real tip past its own EVA and re-board, a crew member who left for a foreign vessel (`evaCrewJoinedForeignVessel`), and science earned on the crew's EVA recordings. Site A keeps `stableLeafUnconcluded` and `stashedStableLeaf` rows open so the player can come back to them - the original-tree commit does not represent player intent to conclude a slot. **Site B-1 (re-fly merge) is stricter:** the slot the player chose to Re-Fly is treated as the merge-time focus regardless of `RewindPoint.FocusSlotIndex`, and reaching a stable terminal on that slot now seals it, because the player explicitly engaged the slot to fly it themselves and the merge concludes that engagement. A Re-Fly that authors a structural branch point during the session (decouple / stage / undock / joint break / EVA) also seals on merge unless the attempt crashed, since those are explicit player-driven shape mutations the player wants preserved. A crashed attempt (`Destroyed`) remains retryable only while the slot's retire set holds loss rows alone (crew deaths and bookkeeping, vessel-loss reputation, building damage), because retiring a loss can only raise the timeline (section 2.12). Any other row seals: an automatic consequence (milestone, contract result, funds or reputation earning, recovery, rescue) and a flight-tagged spend are value the timeline may already have spent at the Space Center, so retiring it could leave a later purchase unpaid. KSC-scene player decisions carry no flight tag and never reach the retire set; the rollout vessel-build cost is never eligible. Background protection still applies for vessels the player merely controlled and then switched away from at scene exit (handled by Site A's natural-promotion path, which does not flow through the focus override). See section 4.9 for the full Re-Fly auto-seal contract and section 6.21 for the algorithm.

### 2.9 Layering: classifier owns the helpers, UI consumes

`TryResolveRewindPointForRecording`, `IsUnfinishedFlightCandidateShape`, `IsVisibleUnfinishedFlight` live in `UnfinishedFlightClassifier` (extracted in v0.9.1 from `UI/RecordingsTableUI.cs`). `RecordingStore`, `SupersedeCommit`, and the Seal handler all call them from a non-UI namespace. UI continues to consume the classifier; the classifier never reaches into UI.

### 2.10 Forward-only for vessels

Pre-feature saves with legacy live RPs whose Orbiting siblings are Immutable do NOT retroactively populate UF — the `FocusSlotIndex == -1` short-circuit suppresses Orbiting/SubOrbital qualification on legacy RPs (no focus signal to discriminate routine upper stages from probe deploys). v0.9.1 also surfaced stranded EVA kerbals retroactively; the 2026-09-27 ruling removed that exception (§1.5), so no legacy row surfaces retroactively.

### 2.11 Seal is slot-only; supersede can retire reviewed career actions

Unfinished Flights is a recording/slot affordance. Seal closes only the `ChildSlot` (see §4.7); it must not prune ledger actions, stored game-state events, or Effective Ledger Set (`EffectiveState.ComputeELS`) input. Re-fly merge is different: it appends supersede relations for ERS/ghost visibility and may append broad reviewed-career tombstones via `SupersedeCommit.CommitTombstones`. A post-tombstone recalculation and KSP patch pass then decides effective credit from the surviving ledger and reconciles stock state. A later re-fly may append new actions, but duplicate or once-ever credit is resolved by the recalculation modules over the post-tombstone ELS, not by mutating historical `Ledger.Actions`. Since the 2026-10-19 ledger-safety rulings (section 2.12) a flight a merge can retire holds no gain by construction, so the tombstones retire losses and crew bookkeeping only.

### 2.12 Ledger safety: a Re-Fly can only raise the timeline (owner rulings 2026-10-19)

**Status:** designed 2026-10-19, Option 1 confirmed by the owner the same day, built (the plan below is archived); the seal reads the replay's credit since resources design 3.15 build order step 8 (owner ruling 2026-10-26). Analysis: `docs/dev/done/research/refly-ledger-paradox-2026-10-19.md`. Implementation plan: `docs/dev/done/plans/refly-ledger-safety-implementation.md`. Todo: `REFLY-MERGE-RETIRES-VALUE-LATER-SPENDING-USED`. Where this section and an older paragraph of this document disagree, this section wins, and the older paragraph is stale until it is rewritten.

**Why.** Re-Fly is the only operation in Parsek that rewrites past events. Its purpose is narrow: let the player fly both halves of one separation (the upper stage to orbit, the booster back to a landing). The 2026-05-06 broadening of the tombstone scope (`f4763de1`, `d66626ba`) fixed double credit (both flights paying out) by retiring every career row of the replaced flight. That broke the game-actions Layer 1 promise ("existing spendings that were valid when committed cannot become invalid", `parsek-game-actions-and-resources-recorder-design.md` section 1.4): the replaced flight's earnings could already have paid for a Space Center purchase later in the timeline, so the merge left that purchase unpaid (funds below zero, a tech node never unlocked, a milestone reward lost). Owner rulings (V, 2026-10-19):

> We absolutely never change past behavior that could affect the ledger in a negative value way.

> We have to find a solution to NEVER introduce ANY time travel paradoxes.

> If F2 gained anything and the player merges, then it gets sealed.

> During a re-fly the player can fly only the re-flown vessel and its own crew on EVA; switching to any other vessel is blocked. File each award under the vessel that caused it.

> Discard should never be refused; it's all a temporary unmerged flight until it's merged. Quickloading takes the whole game state back to what it was during that specific moment and flight, so there should not be any related paradoxes.

> A quickload also undoes Space Center purchases made after the quicksave.

Neither scope on its own is safe: the narrow scope double-counts, the broad scope takes credit back. The rules below make the two flights never both count AND never take a credit back, by allowing a Re-Fly only of a flight that has nothing to give back.

**Invariant LS (ledger safety).** Let `L` be the Effective Ledger Set just before a Re-Fly merge with the attempt's rows left out, and `L'` the Effective Ledger Set just after the merge. For funds, science and reputation, at every UT, the balance computed over `L'` is at least the balance computed over `L`; every spending row that is affordable in `L` is affordable in `L'`; and no committed row or recording after the rewind UT uses a kerbal or a facility that `L'` leaves dead (past any stock respawn `KerbalsModule` models) or destroyed at that UT where `L` did not. Invocation, the live session, Retry and every Discard leave `L` exactly as it was before the invocation, and no Discard is ever refused (Rule 3). One consequence the rules rely on: a Re-Fly can move a once-ever credit (a first-time milestone, a capped science subject, a contract completion) only EARLIER, because the recalculation credits the earliest effective row and a merge only removes losses and adds the new flight's rows.

**Terms.**

- **Retire set** of a slot: the ledger rows a merge into that slot would tombstone if it ran now. It is the rows tagged to a recording of the merge closure rooted at the slot's current tip (section 6.3, including the walked own-vessel stretch of section 1.6 and its descendants), that pass `TombstoneEligibility.IsSupersedeTombstoneEligible`, and that `TombstoneAttributionHelper.IsPreRewindAttributedAction` does not keep as earned before the rewind point. It is exactly the set `SupersedeCommit.CommitTombstones` writes (section 6.13); one helper computes both, so the gate and the merge can never disagree.
- **Loss row**: a row in the retire set that only takes value from the player and that the replacement flight re-records by itself if it repeats the event, because the row is captured from the flight's own events rather than gated by stock state. The complete list: `KerbalAssignment` with end state `Dead`, `Aboard` or `Unknown` (crew bookkeeping and deaths), `ReputationPenalty` with source `KerbalDeath` or `Other` (crew death and vessel loss), `FacilityDestruction`, and `VesselDestroyed` and `VesselDamaged` (a ship of another recording the flight destroyed, 2026-12-23, or broke parts off, 2026-12-30; it is tagged to the ship that hit it, debris counting as the ship it broke off, so only a Re-Fly of that ship retires it: `parsek-flight-recorder-design.md` section 12.9.6).
- **Sealing row**: every other row in the retire set that the ledger replay counts (a row the replay leaves out as a duplicate does not seal, see below). That covers every gain (`ScienceEarning`, `ScienceLabEarning`, `StrategyScienceCredit`, `FundsEarning`, `ReputationEarning`, `MilestoneAchievement`, `ContractComplete`, `KerbalRescue`, `KerbalHire`, `KerbalStandIn`, `KerbalExperience`, `KerbalRecovered`, `VesselRecovered`, `ResourceScanUnlocked`, `KerbalAssignment` with end state `Recovered`), every contract outcome (`ContractAccept`, `ContractFail`, `ContractCancel`, and `ReputationPenalty` with source `ContractFail` or `ContractDecline`), every flight-tagged spend or exchange (`ScienceSpending`, `FundsSpending` other than `VesselBuild`, `StrategyScienceDebit`, `ReputationPenalty` with source `Strategy` or `StrategyConverter`), facility and strategy rows (`FacilityUpgrade`, `FacilityRepair`, `StrategyActivate`, `StrategyDeactivate`), and any type added later until it is reviewed into the loss list. A contract failure is a sealing row although it costs the player: during a session stock already holds the contract as failed, so the replacement can never fail it again, and retiring the old failure would erase the penalty for good. The seal covers the failing flight's own slot only: another open slot whose rewind point is earlier may complete the same contract before the failure, and then the walk credits the completion and leaves the later failure out as `ContractOutcomeAfterEnd` (owner ruling 2026-10-27: the earliest outcome wins, as for every repeated event after a rewind).

**A sealing row seals only when the replay counts it (resources design section 3.15 item 10, build order step 8; owner ruling 2026-10-26). Built.**
- A non-loss row in the retire set seals only when the ledger replay counts it, even at zero value, so a first-reached milestone with no award still seals.
- A duplicate the replay does not count does not seal: a world-first, a record threshold, a contract outcome or parameter the timeline already credited or ended, a purchase the walk already owns, science of a subject whose cap is already credited. The player sees it as more crashed flights offered for Re-Fly: a flight whose only gains after its separation were repeats of credit the timeline already holds.
- Only when stock's payment of the duplicate cannot be kept: stock paid it nothing, or the replay takes the payment back (resources design 3.15 step 5), or it is a purchase already owned (a kept charge is the player's loss). A payment stock kept stays as an untagged pool adjustment in no retire set, so a re-fly could be paid again. These not-counted rows therefore seal: a completion past the walk's deadline (a deadline expiry is no holder), a completion the same-tick failure resolved, and a paid repeat below the take-back era or with no timeline break between it and its holder.
- Why: reading only whether a row exists gave two slot states for the same play. When the live mirror stopped stock's payment no row existed and the slot stayed open; when the replay took the payment back afterwards the row existed and the slot sealed. Reading the replay's credit gives one state for both.
- The losses-only rule is unchanged. A not-counted row is still in the retire set and the merge still retires it, which retires nothing the replay counts: the credit stays with the row that holds it, and that row seals its own slot. Rule 5's balance check still runs on `L` and `L'`.
- The verdict comes from a fresh full walk of the ELS on clones (plus the rows a commit is about to file, when the gate reads them), never from `Effective` flags an earlier walk left on the shared rows: a stale flag must not open a slot that holds a real counted gain. Every doubt seals (a walk that throws, no walk modules, a row the walk did not see, a not-counted reason nobody has reviewed, a not-counted row with no counted holder or a kept payment). One filter, `SupersedeCommit.SelectSealingRows`, serves `RetireSetHoldsSealingRow` (every site of Rule 1 below) and the merge's own Rule 1 re-check in `ReFlyMergeDominance.Evaluate`, which reads its own walk of `L`. Details: resources design section 3.15 item 10.

**Rule 1: value gate.** A slot whose retire set holds a sealing row (a counted non-loss row) cannot be re-flown. One predicate, `SupersedeCommit.RetireSetHoldsSealingRow(slot, out summary)`, replaces the `ScienceEarning`-only `IsRetryBlockingRecordingAction` at every site that read it:

- **Site A** (Unfinished Flights membership, every `UnfinishedFlightClassifier` arm that runs the recording-action check: `crashed`, `stashedStableLeaf`, `stableLeafUnconcluded`, the focus override): a slot whose retire set holds a sealing row does not qualify, reason `recordingAction:<Type>:<ActionId>` (the existing prefix, so existing greps and the auto-seal reason catalog keep working). On the original tree's commit Site A runs inside `CommitTree`, before `NotifyLedgerTreeCommitted` files the tree's rows, so promotion reads the rows the commit is about to file (`LedgerOrchestrator.BuildTreeCommitRowsPreview`, scoped by `SupersedeCommit.UsePendingCommitRows`); a slot its own new rows seal is never promoted. When several sealing rows are present the reason names the first one that is not a progress row that pays nothing (a zero-award milestone, the crew kind of a milestone, an unpaid record reach) (`SupersedeCommit.PickNamedSealingRow`), so a first-reached milestone with no award does not hide the earning the player recognises; every sealing row seals the same, and a zero-award milestone alone still seals (no milestone exception, owner ruling 2026-10-20).
- **The Stash resolver** refuses such a slot with the same reason.
- **`RewindInvoker.CanInvoke`** re-checks it (precondition 7, section 6.8), so a ledger that changed after the row was drawn cannot slip through.
- **Site B-1**: after the merge the re-fly is the slot's tip, so its own retire set (the rows the attempt filed, minus anything Rule 2 tombstoned) decides whether the slot stays open. A re-fly that gained anything seals the slot, whatever its terminal; a re-fly that only crashed again, earning nothing, keeps it open.
- **`ReFlyAutoSealPreview`** and every other mirror of the old gate read the same predicate.

**Supply route sources (owner ruling Q17, 2026-11-18, narrowed 2026-12-27).** The part of a flight a supply route uses, launch to its last undock, is not re-flyable while the route exists; the part after it is ("this part of the mission stays re-fly-able, but it does not affect the supply route, its not part of it"). `RewindInvoker.CanInvoke` refuses a slot of a flight whose recordings a committed or dormant route names in `SourceRefs` when the rewind point lies before that route's last undock (`RouteLastUndock`, `RewindInvoker.SlotChangesRouteSource`; with no slot, any slot of the rewind point), or when a source recording of the slot's own vessel goes on past the rewind point; reason `RouteSourceReFlyReason` ("A supply route is built from this flight - delete the route to re-fly it"). The merge's cut and supersede would otherwise take the route's source away (the optimizer holds route sources whole for the same reason, logistics design section 4.7). A rewind point made at the last undock itself is free: the merge puts the new flight beside the sources and supersedes only what followed the undock. Nor does its load rewrite them: a committed recording copied into the rewind point's tree stays clean when its files on disk are what memory holds (`ParsekScenario.CommittedCopyIsOnDisk`), so the route's source epochs do not move. A route is offered from a flight that still has open slots (logistics design 5.3), so this gate is met in ordinary play. The Unfinished Flights row and the timeline row grey Fly with that reason as its tooltip, and `StartInvoke` reads the same gate on the confirm click (Verbose `[Rewind] CanInvoke: refused rp=... slot=... tree=... routeSourceRec=... reason=route-source`, rate-limited per slot).

Rule 1 is what makes a merge raise the timeline: the replaced flight's retire set holds only loss rows, so retiring it can only return value, and nothing on the old side can double-count with the new flight. It also closes the bank-then-retire exploit (a flight earns, the player spends the money at the Space Center, then re-flies the earning away), because the earning seals the slot before the player can come back to it.

The purpose of Re-Fly survives: a booster that crashed in the background earned nothing, so it stays re-flyable, and landing it adds its recovery as a new earning. The cost is accepted: a crashed flight that earned science, funds, reputation, a milestone or a contract result after its separation is no longer offered.

**Rule 2: the loss swap.** At merge the replaced flight's loss rows are retired and the re-fly's own rows count. That can still lower reputation when the re-fly loses more than the replaced flight did (it kills more crew, or loses a vessel the replaced flight did not lose). The merge therefore evaluates two variants on cloned modules before the journal begins (Rule 5):

- **Variant A**: the replaced flight's loss rows are retired; the re-fly's rows count. Taken when reputation over `L'` is at least reputation over `L` at every UT.
- **Variant B**: as A, except that the replaced flight's `ReputationPenalty` loss rows are kept and the re-fly's `ReputationPenalty` loss rows are tombstoned by the same merge, with `RetiringRecordingId` set to the re-fly's own recording (so the writer-side rules of sections 6.14 and 6.16 treat them as the attempt's rows). Taken otherwise.

Deaths themselves always follow the re-fly (a kerbal who died in the replaced flight and lived in the re-fly is alive; one who died only in the re-fly is dead), because the roster must match the world the player flew. A facility the re-fly destroys that the replaced flight did not is checked by Rule 5's world-object clause. The chosen variant is logged (`[LedgerSwap] Info: Loss swap sess=<s> variant=<A|B> repLossOld=<x> repLossNew=<y>`).

**Rule 3: session isolation.** The session must not change `L`, and the attempt must own exactly the rows it caused:

- **Switching is blocked.** While a session is live the player can fly only the re-flown vessel (its own walked stretch, section 1.6, as it continues through the session) and its own crew on EVA. Every player-initiated switch to any other vessel is refused: `[` / `]`, map Switch-To and map focus Fly, Tracking Station Fly, the KSC marker Fly and the Jump button of a fired stock alarm. This includes a vessel the re-fly itself split off by a separation (it keeps a session rewind point and can be re-flown after the merge). Changes of the active vessel that stock makes as part of an EVA, a board, a dock or an undock are not switches and stay allowed. The pre-switch Merge / Discard dialog of `MergeDialog.ShowPreSwitchDecisionDialog` (Cases A to C) is therefore never reached during a session. Refusals log `[ReFlySession] Info: Switch refused sess=<s> path=<p> target=<pid> reason=<r>`.
- **Awards are filed by cause.** A ledger row is tagged to the recording of the vessel whose event caused it (the vessel a contract parameter, a recovery, a destruction or a science subject names). An event that names no vessel, or names a vessel with no recording in the session (an unrelated live vessel the strip left alone), goes to the live recording, so it is always the attempt's row: it can seal the slot and a Discard removes it. No session row is filed untagged, except an event the clock causes whatever the flight does (a contract deadline expiry, a contract stock ends for lost requirements, a strategy reaching its duration; owner ruling 2026-10-24): it is filed untagged and written to the ledger at once. Today every award is tagged to the live active recording (`ParsekFlight` / `GameStateRecorder`) and an empty tag falls back to the provisional (`ReFlyAwardTagging.Resolve`), which can file a background vessel's gain under the re-fly and wrongly seal it, or a re-fly gain under a background vessel and miss it.
- **The session's contract deadline is the session's clock.** The invoke-time recalculation walks the whole ledger (horizon `double.MaxValue`, so the session shows the committed career, section 6.8 step 5), but `ContractsModule.PrePass` must judge a contract's deadline against the current UT, not against the walk horizon. Today the horizon is passed as the deadline clock and every deadline contract reads as expired during the session. The clock never judges earlier than the last committed row the walk reads: a deadline a committed row walks past has expired in the committed timeline, and the walk fails it there, exactly as every clock-less walk of the same ledger does (an injected fail moves contract state only; its penalty reaches a pool when stock itself fails the contract, game-actions design 3.13) (judged at the clock alone, the contract left the walk's active set at that row with no penalty, todo `REFLY-WALK-DEADLINE-EXPIRES-CONTRACT-WITHOUT-PENALTY`). The dominance check's two walks share one such instant. A stock deadline expiry during the attempt is the clock's event, not the attempt's (owner ruling 2026-10-24): it is filed untagged and written to the ledger at once, so both walks carry it and a Discard keeps it; a fail before the deadline still counts as the attempt's loss (todo `REFLY-DEADLINE-EXPIRY-REFUSES-THE-MERGE`).
- **A contract accepted after the session's clock stays out of stock.** The whole-ledger walk ends with a contract accepted at the Space Center after the rewind point active, and the state patch would restore it Active at the session's earlier clock, so the re-fly could complete or fail it before it was accepted. `KspStatePatcher.PatchContracts` keeps a walk-active contract out of stock's active list until the clock reaches its committed accept (`SelectContractsAcceptedByNow`; todo `REFLY-SESSION-SHOWS-CONTRACT-ACCEPTED-LATER`).
- **A vessel the committed future uses is held back at invoke.** When the rewind point brings back a vessel that a committed recording flies, changes or recovers after the rewind UT (matched by launch, `VesselLaunchIdentity`), the post-load strip hands it to the existing claimed-vessel hold (`VesselGhoster` plus `ParsekFlight.UpdateClaimedVesselHoldGhosts`, which already holds chain-claimed vessels after a rewind): it is despawned, drawn as a hold ghost in its rewind-save shape until its first committed recording starts, and from then on that recording's ghost plays it. Between two recordings the ghost of the one that ended draws it, coasting or standing where it ended, and the hold ghost stays away while that one is up (todo LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT). Nothing in the session can dock with it, board it, bump it or recover it, and its committed rows (a later recovery included) stay. This replaces today's invoke-time retirement of the recovery rows of such a vessel (`RewindInvoker.RetireResurrectedVesselRecoveryRows`, the "Step 3b" of `ConsumePostLoad`), which ran outside any merge, bypassed the drawdown guard and outlived a Discard. A dock or board onto the vessel by a committed recording after the rewind UT counts as a use of it, whether or not the docking flight's ghost chain is still active (the chain feed drops a chain whose flight ended destroyed or recovered); a dock by a recording that no longer plays (superseded, or the session's own replaced flight) does not. The held vessels are saved with the session marker, so a reload during the session (F9, a scene reload) holds them again and redraws their hold ghosts from the rewind point's save; the hold despawned them, so no save written during the session contains them. The start also leaves each of them a hold of the kind a plain rewind makes, with a copy of the ship, so it stays a ghost in every scene after the merge until its flight takes it over (2026-12-30, section 10.13). Unrelated live vessels with no committed future after the rewind UT stay live; the player cannot switch to them, and what the re-fly does to them is filed under the re-fly (awards bullet below).
- **The session shows the replaced flight's losses until the merge** (owner ruling 2026-10-21; todo REFLY-SESSION-CAREER-SHOWS-THE-REPLACED-FLIGHTS-FUTURE closed). Under Rule 1 the replaced flight holds only losses after its split, and the session's whole-ledger walk keeps showing them until the merge retires them. Hiding them for the session was rejected: a Discard would bring them back, a transient drop, and the session never shows more than its outcome would. Known exception: the Re-Fly start walks the whole ledger, so during the attempt the funds pool also includes the committed future's earnings (RW-5: 150632 -> 191064) until the merge or the discard takes them back out (open archived todo REFLY-ATTEMPT-LIVE-POOL-SHOWS-COMMITTED-FUTURE).
- **Discard and Retry restore `L` exactly.** Every discard path (the Esc-menu Discard Re-fly, the scene-exit merge dialog Discard, the rewind end, Retry and the load-time sweep's zombie discard) removes the ledger rows tagged to the attempt's recordings instead of untagging them (`Ledger.ClearRecordingTagForRecordings` keeps the row and its career effect today), and (until Phase 3 of the load design deleted it with the in-session resume that needed it) removed the tombstones and rewind retirements a resumed merged attempt wrote. The attempt was never committed, so removing its rows is consistent with the append-only rule (section 2.2), the same way a pending-tree discard removes uncommitted recordings; the Re-Fly discard paths already revert stock state through the rewind point's quicksave or the post-discard recalculation, so no row needs re-homing (the non-rewind `PreserveIrreversibleLiveGameplayOnDiscard` does not apply). Untagged rows written during the session (section 7.42) stay. Discard is never refused, on any path: the attempt is a temporary, unmerged flight until it merges. **An attempt a load resumed after its merge** (section 6.14, owner ruling OQ-1) is unmerged again: a load of a save file is a cold load that reads the save, taken during the session before the merge, so neither the merge's rows nor anything committed after the save is in memory (owner ruling 2026-10-19). Its Discard and Retry follow the same rule as any other. Rewinds keep ruling D2: a rewind frees nothing.

**Rule 4: once-ever credit only moves earlier.** The replaced flight holds no once-ever credit to retire (Rule 1), and the recalculation credits the earliest effective row, so the re-fly's gains can only move a credit earlier. The re-fly can still REMOVE one with its own rows (it fails a contract a later committed flight completes, so the completion pays nothing); Rule 5 refuses that merge. Tests pin both.

**Rule 5: dominance check before the merge.** The attempt's own rows reach `Ledger.Actions` only at tree commit (`MergeDialog.MergeCommit` runs `CommitPendingTree`, then `LedgerOrchestrator.NotifyLedgerTreeCommitted`, whose `FileRecordingCommitRows` files them and runs a live recalc and patch, and only then `TryCommitReFlySupersede` and `RunMerge`). A check placed before the journal's `Begin` would run after the tree is already committed, so a refusal there would leave a committed Re-Fly tree with no supersede rows and the marker set. The check therefore runs in `MergeDialog` BEFORE `CommitPendingTree`: when the merge dialog opens (to decide what it offers) and again when Merge is clicked. It needs the attempt's rows without committing them, so the implementation splits the row filing into a pure build step (the pending tree's events and crew end states to a scratch list of rows, on copies; no `Ledger.Actions` write, no seed write, no patch) and the existing append-and-recalc step, and the check consumes the build step's output. The optimizer pass that runs after `CommitPendingTree` only splits recordings and moves row tags between the halves; it changes no amount and no UT, so it cannot change a balance. With those rows the check re-checks Rule 1 on the retire set, picks the Rule 2 variant, computes `L` and the chosen `L'` on cloned resource modules (no live state touched) and checks Invariant LS. Rules 1 to 3 cover the replaced flight's side; the re-fly's own rows are what the check exists for: a re-fly that fails a contract still active in the committed timeline (the penalty lands earlier than anything in `L`, and a later committed completion would pay nothing), or that kills a kerbal a later committed recording flies before stock's respawn returns him, or destroys a facility a later committed row uses. When the check fails the merge is not offered: the existing merge dialog shows why in its body text and keeps Discard and, where stock offers it, Retry. Log `[LedgerSwap] Info: Merge dominance check sess=<s> result=<pass|refuse> pool=<p> ut=<u> before=<b> after=<a>` (one line; on refuse it names the first failing pool and UT, or `world=<kerbal|facility>:<id>` for the world-object clause).

**What the player sees.** No new UI. Fewer crashed flights appear in Unfinished Flights (only those that earned nothing after their separation); the group's existing hover gains one sentence saying so; the existing Re-Fly confirmation dialog's career paragraph is rewritten to match; a refused switch does nothing; a refused merge is explained in the existing merge dialog.

**Migration.** Forward-only. On load, `LoadTimeSweep` concludes (flips `Immutable`) the open tip of every slot whose retire set holds a sealing row, stashed slots included, so its rewind point can be reaped; one summary line `[LoadSweep] Value-sealed slots (section 2.12): found=<n> sealed=<m>`. Tombstones already written and deficits already in a save are not repaired: repairing them would itself rewrite past events.

**Outside Re-Fly.** Quickload trims, revert-to-launch pruning, recordings that fail to load, route credits after a rewind, and post-rewind flights that insert a loss before a committed spend break the same property without Re-Fly. They are filed separately (todo `LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY`) and are not changed by this section. The owner ruled every one of them on 2026-10-21; the general rule (committed outcomes do not move earlier, known obligations are reserved, a click that digs into a reservation is greyed, any other loss stops at the reserved floor with the rest carried as a debt) is game-actions design section 3.13.

---

## 3. Terminology

This section fixes the vocabulary. Throughout the doc, "recording" (lowercase) is the general concept; **Recording** (capitalized, code-font) is the class (`Source/Parsek/Recording.cs`). "Session" always means a Rewind-to-Separation re-fly session unless qualified.

- **Split event** — a `BranchPoint` whose type is `JointBreak`, `Breakup` or `Undock`: a vessel separation. The common case is staging (joint break on the decoupler); a lander undock is the same shape. An `EVA` BranchPoint is still a split in the recording DAG (`parsek-flight-recorder-design.md` section 4.6) but it is NOT a rewind split: it never gets a Rewind Point (§1.5).
- **Controllable entity** — a vessel with at least one `ModuleCommand` part (the classifier also counts an EVA kerbal, but an EVA split never reaches RP creation, §1.5). The classifier `SegmentBoundaryLogic.IsMultiControllableSplit` gates RP creation on `count >= 2`. A crewed part with no command module (a decoupled Hitchhiker with a kerbal inside) is recorded as its own branch but is NOT a controllable entity: it is never a slot and never counts toward the two (2026-10-22).
- **Multi-controllable split** — a split event that produces two or more controllable entities. Only these get a Rewind Point.
- **Rewind Point (RP)** — the durable object at a multi-controllable split. Holds the quicksave filename, the save UT, the ChildSlots, the PidSlotMap, the RootPartPidMap, plus bookkeeping fields. Defined in `Source/Parsek/RewindPoint.cs`. "Session-provisional" during re-fly; "persistent" after session merge.
- **Child slot** — a stable, ordered entry on an RP identifying one controllable output of the split. Carries `OriginChildRecordingId` (immutable) and derives `EffectiveRecordingId` via a forward walk through `RecordingSupersedeRelation`. Defined in `Source/Parsek/ChildSlot.cs`.
- **PidSlotMap** — `Dictionary<uint, int>` mapping `Vessel.persistentId` to `ChildSlot.SlotIndex`. Populated at quicksave-write time by `RewindPointAuthor.ExecuteDeferredBody` (`Source/Parsek/RewindPointAuthor.cs:202`). The authoritative primary match for the post-load strip.
- **RootPartPidMap** — `Dictionary<uint, int>` mapping root-part `Part.persistentId` to `ChildSlot.SlotIndex`. Populated at the same time as PidSlotMap. Fallback match when KSP has reassigned a vessel-level persistentId between save and load. `Part.persistentId` is the stable cross-save/load identity for a physical part; `Part.flightID` is session-scoped and unstable.
- **Finished recording** — a Recording with `MergeState == Immutable`.
- **Unfinished Flight** - a Recording matching `EffectiveState.IsUnfinishedFlight` (see section 5). Visible in the ERS with a live RewindPoint entry on the parent BranchPoint (non-null `RewindPointId`), and a qualifying terminal state: Crashed, SubOrbital, a non-focus Orbiting leaf, or a landing Parsek only predicted. An EVA kerbal never qualifies (section 1.5). See section 5 for the full `EffectiveState.IsUnfinishedFlight` predicate.
- **Re-fly session** - the period between a Rewind Point invocation and its merge / discard. Identified by a `SessionId` GUID generated at invocation (`RewindInvoker.cs:230`). Ends on merge, discard, retry (new SessionId), or load-time validation failure.
- **Session-provisional RP** — an RP whose `SessionProvisional` flag is `true`. Newly created RPs are session-provisional; the flag flips to `false` during the merge's `TagRpsForReap` step (`MergeJournalOrchestrator.cs:441`) for RPs whose `CreatingSessionId` matches the merging session. Load-time sweep discards session-provisional RPs only when they are session-scoped (`CreatingSessionId` non-empty) and not referenced by a valid marker; normal staging RPs created outside a re-fly session have `CreatingSessionId == null`, survive merge-dialog scene loads, and are promoted to persistent when the owning tree commits.
- **Supersede** — an append-only relation `RecordingSupersedeRelation { RelationId, OldRecordingId, NewRecordingId, UT, CreatedRealTime }` stored in `ParsekScenario.RecordingSupersedes`. No Recording is mutated; `EffectiveState.IsVisible` filters via the list.
- **Supersede chain** — the forward walk through `RecordingSupersedes` from a `ChildSlot.OriginChildRecordingId`. Chains can extend through multiple re-fly attempts (AB → AB' → AB'' if AB' was merged as a crashed `CommittedProvisional`).
- **Session-suppressed subtree** — during an active re-fly, a second narrow carve-out applied to physical-visibility subsystems only (ghost walker, chain tip, map presence, watch mode). Forward-only closure from the marker's `OriginChildRecordingId`, halting at mixed-parent BranchPoints. Each member also expands to its chain siblings (same `ChainId` AND same `ChainBranch`) so a `RecordingOptimizer.SplitAtSection` env split between HEAD and TIP is suppressed atomically — without this, the merge-time supersede would only retire the BP-linked HEAD and leave the terminal-Destroyed TIP visible. Different `ChainBranch` values stay independent (parallel ghost-only continuations). Computed by `EffectiveState.ComputeSessionSuppressedSubtree` (called from `Source/Parsek/SessionSuppressionState.cs`). Career and ledger subsystems do NOT consume this view — they read ERS / ELS directly.
- **Tombstone** — an append-only `LedgerTombstone { TombstoneId, ActionId, RetiringRecordingId, UT, CreatedRealTime }` in `ParsekScenario.LedgerTombstones`. Keyed by the retired `GameAction.ActionId`. Multiple tombstones for the same ActionId are tolerated; the ELS filter is "at least one tombstone exists." Defined in `Source/Parsek/GameActions/LedgerTombstone.cs`.
- **ReFlySessionMarker** - the singleton marker persisted while a session is live. Six fields are validated on load (`MarkerValidator.Validate`); the others are informational or carry session state and never fail a load (section 5.9). Defined in `Source/Parsek/ReFlySessionMarker.cs`.
- **Provisional re-fly Recording** — the live Recording created at invocation with `MergeState == NotCommitted`, `CreatingSessionId` set to the session GUID, `SupersedeTargetId` set to the retired sibling's id, `ProvisionalForRpId` set to the invoked RP's id. Becomes `Immutable` or `CommittedProvisional` at merge.
- **MergeJournal** — the singleton journal that carries the merge through eleven phase strings (`Begin`, `TreeMerge`, `Split`, `Supersede`, `Tombstone`, `Finalize`, `Durable1Done`, `RpReap`, `MarkerCleared`, `Durable2Done`, `Complete`). Its presence on load triggers the finisher. Defined in `Source/Parsek/MergeJournal.cs`.
- **Effective Recording Set (ERS)** — the derived, read-only view of committed recordings that count right now. Computed by `EffectiveState.ComputeERS` (`Source/Parsek/EffectiveState.cs:236`). Filters out `NotCommitted`, superseded, and (during an active session) session-suppressed recordings.
- **Effective Ledger Set (ELS)** — the derived, read-only view of ledger actions that count right now. Computed by `EffectiveState.ComputeELS` (`EffectiveState.cs:310`). Filters out actions whose `ActionId` appears in any `LedgerTombstone`. **The ONLY filter on ELS is the tombstone check.** Supersede affects ELS only through explicit tombstones; preserved rows are the ones the reviewed tombstone classifier leaves untouched, such as seeds, null-scoped KSC/system actions, rollout vessel-build costs, and unknown future action types.
- **UF** — Unfinished Flight. A recording that satisfies `IsUnfinishedFlight(rec)` and is therefore visible in the Unfinished Flights virtual group.
- **Stable terminal** — a terminal state in `{ Orbiting, SubOrbital, Landed, Splashed, Recovered, Docked, Boarded }`. The opposite is `Destroyed` (Crashed) and the absent terminal (no `TerminalStateValue` set). Note: `SubOrbital` is included here because manual Stash treats it as a spawnable stable terminal, but it is NOT auto-sealed by the Re-Fly merge contract (§4.9): a suborbital arc is still in flight (the vessel will crash, land, splash, or with a burn reach orbit), so the slot stays open until the arc resolves. Only manual Stash + Seal closes a SubOrbital row.
- **Stable leaf** — a recording whose chain TIP has a stable terminal AND whose `ChildBranchPointId` is null OR equals the matched RP's `BranchPointId` (the breakup-survivor case).
- **Focus slot** — the `ChildSlot` in a `RewindPoint` whose vessel was the active focus at the moment the multi-controllable split fired. Identified by `RewindPoint.FocusSlotIndex` (default `-1` = no focus signal).
- **Non-focus slot** — any slot other than the focus slot. `slot.SlotIndex != RP.FocusSlotIndex AND RP.FocusSlotIndex >= 0`.
- **No-focus-signal RP** — a RewindPoint with `FocusSlotIndex == -1`. Either a legacy RP that predates the v0.9.1 field, OR a new RP where no slot was focused at split time (rare: e.g. the player was focused on an unrelated vessel outside the split).
- **Sealed slot** - a slot whose effective chain+supersede tip recording is `MergeState.Immutable` (closed / concluded). Either the player explicitly closed this slot via the Seal button (flipping the tip `CommittedProvisional -> Immutable`), or the Re-Fly merge auto-seal gate (section 4.9) committed the provisional tip `Immutable` after a hard-close signal: a stable terminal on the player-chosen slot (`Orbiting` / `Landed` / `Splashed`, NOT `SubOrbital` which stays open as still-in-flight), a sealing row filed by the re-fly (any gain, contract outcome or flight-tagged spend, section 2.12), a structural mutation (decouple / stage / undock / EVA / joint break) by an attempt that did not crash, or a hard safety terminal (Recovered / Docked / Boarded). The row drops from UF and the reaper treats an Immutable tip as closed for reap eligibility. There is no separate persisted seal flag; open/closed is the recording's `MergeState`. The auto-seal reason is logged at merge time; persisted `SealedBy` / `SealedReason` metadata remains a deferred follow-up.
- **Stashed slot** — a `ChildSlot` with `Stashed == true`. A default-excluded stable terminal leaf that was promoted into Unfinished Flights, by the Stash button of 1.0.5 and older or by the `StashSlot` test command. No player control sets it any more (section 6.25.3); a slot stashed in an older save keeps its place in the list and its `Fly` + `Seal`. Only spawnable stable terminals (`Landed`, `Splashed`, `Orbiting`, `SubOrbital`) qualify; `Recovered`, `Docked`, `Boarded`, and rows whose retire set holds a sealing row (section 2.12) are rejected by the resolver. Stash does not resurrect already-reaped RP quicksaves.
- **Retire set** — the ledger rows a merge into a slot would tombstone if it ran now: rows tagged to the merge closure of the slot's current tip, tombstone-eligible, and not kept as earned before the rewind point. The same helper feeds the value gate and `CommitTombstones` (section 2.12).
- **Loss row / sealing row** — the two classes of the retire set (section 2.12). Loss rows (crew deaths and bookkeeping, vessel-loss and crew-death reputation, building damage) can be retired; any sealing row (every gain, contract outcome and flight-tagged spend) makes the slot not re-flyable.
- **Stranded EVA** — (retired 2026-09-27) formerly an EVA kerbal recording with a non-`Boarded` terminal, which qualified as an Unfinished Flight. An EVA kerbal now never qualifies, whatever its terminal (`evaNotSeparation`, §1.5).
- **Prior tip** — the slot's current effective recording id at re-fly invocation time, before any new supersede relation has been appended for the current re-fly. Equals `slot.OriginChildRecordingId` on the first re-fly into a slot; equals the previous re-fly's recording id on chain extension. Stamped into `ReFlySessionMarker.SupersedeTargetId` by `RewindInvoker.AtomicMarkerWrite` (v0.9.1, see §6.22).
- **Site A** — `TreeCommitService.ApplyRewindProvisionalMergeStates`. The MergeState-promotion call site that runs at original tree commit. Reads the broadened predicate; promotes stable-leaf siblings to `CommittedProvisional` so they appear in Unfinished Flights.
- **Site B-1** — `SupersedeCommit.FlipMergeStateAndClearTransient`. The MergeState-promotion call site that runs at re-fly merge. Applies the v0.9.1 auto-seal contract using the merge-time slot as `focusSlotOverride`.
- **Site B-2** — `MergeDialog.TryCommitReFlySupersede`'s in-place continuation path. Consumes Site B-1's verdict; clean stable Re-Fly outcomes commit `Immutable` + auto-seal at Site B-1 and Site B-2 lets the reaper remove the RP. Safety-closed outcomes follow the same path. Terminal-failure outcomes (`Destroyed`) whose retire set holds no sealing row (section 2.12 Rule 1) stay `CommittedProvisional` so the player can retry the failure.

---

## 4. Mental Model

The tree diagrams below use `(V)` for "visible in ERS" and `(H)` for "hidden (superseded)". `Immutable` is abbreviated `I`; `CommittedProvisional` is `CP`; `NotCommitted` is `NC`.

### 4.1 A mission with one staging split, one side crashes, player re-flies and lands

**Launch:** one vessel, `NotCommitted`, recording live.

```
ABC (NC, live)   (V)
```

**Staging:** `ABC` splits into upper stage `AB` (continues to orbit) and booster `A` (falls back). Both are controllable (probe cores on both). `SegmentBoundaryLogic.IsMultiControllableSplit` returns true; `RewindPointAuthor.Begin` creates RP-1 with two ChildSlots and schedules the deferred quicksave. On the next frame the quicksave is written and atomically moved into `Parsek/RewindPoints/rp_<guid>.sfs`; `PidSlotMap` and `RootPartPidMap` are populated from live vessels.

```
ABC (NC, terminates at split-1)   (V)
 |
 +-- [slot-0: AB]  (NC, live, focus)        (V)
 +-- [slot-1: A]   (NC, BG-recording)       (V)
     RP-1 (SessionProvisional, maps captured)
```

**Orbit + merge:** player flies AB to orbit, then returns to Space Center. Merge dialog appears. Booster A crashed in the background. On "Merge to Timeline" the recorder commits ABC and AB as `Immutable`; A's terminal kind classifies as `Crashed`, so its `MergeState` becomes `CommittedProvisional`. RP-1's slots: slot-0's effective recording is AB (`Immutable`), slot-1's effective recording is A (`CommittedProvisional`). RP-1 is NOT reap-eligible (slot-1 is still open), so the quicksave and scenario entry persist.

```
ABC (I)                                     (V)
 |
 +-- AB  (I, Orbited)                       (V)
 +-- A   (CP, Crashed)                      (V)  <- Unfinished Flight
     RP-1 persistent
     Unfinished Flights = {A}
```

`A` now satisfies `IsUnfinishedFlight`: visible, terminal kind classified as Crashed, parent BranchPoint has a live RP. The Recordings tab shows it in the Unfinished Flights virtual group with `Fly` + `Seal` buttons.

**Invocation:** player clicks `Fly` on row A. `RewindInvoker` runs through preconditions, captures the reconciliation bundle, copies the RP quicksave to the save-root as `Parsek_Rewind_<sessionId>.sfs`, triggers `GamePersistence.LoadGame` + `HighLogic.LoadScene(FLIGHT)`. On the reloaded scene, `ParsekScenario.OnLoad` calls `RewindInvoker.ConsumePostLoad`, which atomically:
1. Restores the pre-load reconciliation bundle over the quicksave-loaded state (recordings, supersedes, tombstones, reservations, etc. preserved).
2. Runs `PostLoadStripper.Strip(rp, slotIdx=1)` — AB is matched via `PidSlotMap` and stripped (`Vessel.Die()`); A is matched and kept; unrelated vessels are left alone; ghost ProtoVessels are skipped.
3. Calls `FlightGlobals.SetActiveVessel(A)`.
4. Creates the provisional re-fly Recording `A'` with `MergeState = NotCommitted`, `CreatingSessionId = sessionId`, `SupersedeTargetId = A.Id`, `ProvisionalForRpId = rp.Id`, and writes the `ReFlySessionMarker` — same synchronous block, no yield.
5. Recalculates the ledger via `LedgerOrchestrator.RecalculateAndPatch()`.

During the re-fly: ERS = `{ABC, AB, A}`. A' is `NotCommitted` so it is not in ERS. The ghost walker further filters ERS by `SessionSuppressedSubtree(marker)`, which contains `{A}` — so A does not render as a ghost. AB and ABC play back as ghosts. A' is the live active vessel, handled by the normal active-vessel path.

```
ABC (I)                                     (V)
 |
 +-- AB  (I)                                (V)  <- ghost playback
 +-- A   (CP, Crashed)                      (V)  <- in SessionSuppressedSubtree (invisible)
 +-- A'  (NC, live, CSId=sess1,             (V)  <- active vessel
          SupersedeTargetId=A)
     ReFlySessionMarker active
```

**Successful re-fly + merge:** player lands A' on the launch pad. Recording terminates with `TerminalKind = Landed` (via `TerminalKindClassifier`). Merge dialog fires `MergeJournalOrchestrator.RunMerge`. The orchestrator:
1. Writes the journal at `Phase = Begin`.
2. `SupersedeCommit.AppendRelations`: subtree closure for A is `{A}`; one `RecordingSupersedeRelation { OldRecordingId = A.Id, NewRecordingId = A'.Id, UT = now }` appended.
3. `SupersedeCommit.CommitTombstones`: scans ledger actions in-scope and tombstones any reviewed recording-scoped career actions owned by A. This example has no such A-scoped career action rows, so it writes zero tombstones.
4. `SupersedeCommit.FlipMergeStateAndClearTransient`: A' becomes `Immutable` (Landed). `SupersedeTargetId` cleared. Supersede state version bumped. Marker preserved for step 7.
5. Durable Save #1 (deferred — journal phase string is the durable barrier).
6. `TagRpsForReap`: RP-1's `SessionProvisional` was already false (from merge-1); its `CreatingSessionId` does not match sess1 (it was `null` when A's tree committed), so nothing is tagged here. `RewindPointReaper.ReapOrphanedRPs`: RP-1's slot-0 effective is AB (`Immutable`), slot-1's effective is A' (`Immutable`). Both slots are `Immutable` -> RP-1 is reap-eligible. Quicksave file released, scenario entry removed, BranchPoint.RewindPointId cleared.
7. Marker cleared. Supersede state version bumped again.
8. Durable Save #2 (deferred).
9. Journal set to `Complete`, then cleared. Durable Save #3 (deferred).

After merge: A is hidden (superseded), A' is the effective representative of slot-1. Unfinished Flights is empty.

```
ABC (I)                                     (V)
 |
 +-- AB  (I)                                (V)
 +-- A   (CP, Crashed, SUPERSEDED)          (H)
 +-- A'  (I, Landed)                        (V)  effective slot-1
     RP-1 reaped (quicksave released)
     RecordingSupersedes: {A -> A'}
     Unfinished Flights = {}
```

### 4.2 Crashed re-fly stays rewindable (chain extension)

Same setup as §4.1 except A' also crashes. The player wants to try again.

On merge: `TerminalKindClassifier.Classify(A')` returns `Crashed`. `SupersedeCommit.FlipMergeStateAndClearTransient` assigns `A'.MergeState = CommittedProvisional`. Supersede relation `{A -> A'}` still appends. A is hidden; A' is the new effective slot-1 representative AND a new Unfinished Flight (it satisfies the predicate: visible, CP, Crashed, parent BP has RP-1).

```
ABC (I)                                     (V)
 |
 +-- AB  (I)                                (V)
 +-- A   (CP, Crashed, SUPERSEDED)          (H)
 +-- A'  (CP, Crashed)                      (V)  <- NEW Unfinished Flight
     RP-1 still persistent (slot-1 still open)
     RecordingSupersedes: {A -> A'}
     Unfinished Flights = {A'}
```

The player invokes RP-1 again. `PidSlotMap` still carries the original vessels' PIDs from the quicksave — that's the same quicksave, nothing about it changed. After strip + activate, a new provisional `A''` is created with `SupersedeTargetId = A'.Id` (note: targets `A'`, not `A`; the UI's "effective recording for slot-1" is A' now).

A'' lands safely. Merge. `TerminalKind = Landed`, so `A''.MergeState = Immutable`. Supersede relation `{A' -> A''}` appends. The chain is now `A -> A' -> A''`; `ChildSlot.EffectiveRecordingId(supersedes)` walks forward: start at A, find `{A -> A'}`, step to A', find `{A' -> A''}`, step to A'', no further relation -> return A''. Slot-1's effective recording is A''. Both slots immutable -> RP-1 reap-eligible -> quicksave released, scenario entry removed.

```
ABC (I)                                     (V)
 |
 +-- AB  (I)                                (V)
 +-- A   (CP, H)                            (H)
 +-- A'  (CP, H)                            (H)
 +-- A'' (I, Landed)                        (V)  effective slot-1
     RP-1 reaped
     RecordingSupersedes: {A -> A'}, {A' -> A''}
     Unfinished Flights = {}
```

Key invariants shown:

1. The tree never shrinks. Every provisional stays around; only relations accumulate.
2. Supersede chains can extend arbitrarily through crashed re-flies.
3. Only `Immutable` closes the rewind opportunity; `CommittedProvisional` keeps the slot rewindable.
4. Career state reads ELS, which is unchanged in this example only because A had no reviewed recording-scoped career actions to tombstone.

### 4.3 Session-suppressed subtree with mixed-parent halt

The session-suppressed subtree is the physical-visibility carve-out applied during an active re-fly. It is a **forward-only** walk from the marker's `OriginChildRecordingId`, stopping at any descendant whose parents include a recording outside the subtree.

Suppose mission `ABC` decouples into `AB` and `C` (split-1). `AB` then decouples into `A` and `B` (split-2). Later, `B` docks with a station `S` from an unrelated tree; the dock merges B with S into a new recording `BS`.

```
ABC
 |
 +-- AB
 |    |
 |    +-- A
 |    +-- B ----+
 |              |
 +-- C          v
               BS  (parents = {B, S-tree-tip})
 S-tree:
   S (own lineage)
```

Player invokes RP at split-1 targeting C (C crashed). SessionSuppressedSubtree is the forward closure of `OriginChildRecordingId = C.Id`, which is just `{C}` because C has no descendants — that's fine.

Now suppose the player invokes RP at split-1 targeting AB (AB crashed — hypothetical). The closure starts at AB, walks to its descendants {A, B}, and would then consider BS. But BS has parents `{B, S-tree-tip}`, and `S-tree-tip` is NOT in the subtree — the closure halts here. `BS` stays visible in ERS during the session; the mixed-parent constraint means a descendant that has any outside parent is not session-suppressed. Without this halt, suppressing BS would also suppress S-tree activity that the player may be relying on.

**Chain-sibling expansion.** Each member added to the closure also expands to its chain siblings — committed recordings sharing both `ChainId` and `ChainBranch`. Merge-time `RecordingOptimizer.SplitAtSection` splits a single live recording at env boundaries (atmo↔exo) into a `ChainId`-linked HEAD + TIP where the HEAD keeps the parent-branch-point link and the TIP carries the terminal state. Without this expansion, walking by `ChildBranchPointId` alone would dequeue the HEAD, find no BP descendant (its `ChildBranchPointId` was moved to the TIP at split time), and stop — leaving the terminal-Destroyed TIP visible alongside the new "kerbal lived" provisional after merge. Different `ChainBranch` values stay independent (parallel ghost-only continuations are not auto-suppressed together). Same dual-key contract as `EffectiveState.IsChainMemberOfUnfinishedFlight` and `ResolveChainTerminalRecording`.

### 4.4 The 4-probe canonical example (v0.9.1 stable-leaf extension)

The motivating gameplay for the v0.9.1 broadened predicate:

```
Mun orbit, mothership M with 4 attached probes P1-P4.
Player triggers staging; all 4 decouplers fire simultaneously.
Multi-controllable split: M + P1 + P2 + P3 + P4 = 5 controllables.
RewindPointAuthor.Begin captures RP-1 with 5 ChildSlots.
RP-1.FocusSlotIndex = (slot index for M)  // the player's active vessel.

Player flies M back to Kerbin. P1-P4 background-record their parking coast.
Tree commits.
```

Under v0.9.0 alone: all 5 recordings commit `Immutable` (none crashed). `RewindPointReaper.IsReapEligible` sees all-slots-Immutable -> reap RP-1. Quicksave released, BranchPoint.RewindPointId cleared. P1-P4 are inert rows in the Recordings table forever.

Under the v0.9.1 extension:

```
Site A (ApplyRewindProvisionalMergeStates) walks tree.Recordings:
  M:   focus slot, terminal Orbiting (Kerbin) -> not UF -> Immutable
  P1:  non-focus, terminal Orbiting (Mun)     -> UF        -> CommittedProvisional
  P2:  non-focus, terminal Orbiting (Mun)     -> UF        -> CommittedProvisional
  P3:  non-focus, terminal Orbiting (Mun)     -> UF        -> CommittedProvisional
  P4:  non-focus, terminal Orbiting (Mun)     -> UF        -> CommittedProvisional

RewindPointReaper.IsReapEligible: 4 slots are CP (open) -> RP-1 stays alive.
P1, P2, P3, P4 show Fly + Seal on their own rows. None is listed in Unfinished
Flights: they are safe (section 1.9). Had P3 and P4 crashed, those two would be.
```

(v0.9.1 to 1.0.6 listed all four.)

Player can pick any probe individually, hit Fly, rewind to the staging UT, and fly that probe to a real mission (land it, transfer it elsewhere, etc.). The other three probes ghost-play-back from their committed coast. Merge produces a re-fly that supersedes the original probe. Per the v0.9.1 auto-seal contract (§4.9): if the re-fly reaches a stable terminal (`Orbiting`, `Landed`, `Splashed`) on the chosen slot, OR authors a structural branch point during the session (decouple / stage / undock / joint break / EVA), the merge commits `Immutable` and auto-seals the slot — the player engaged this slot to fly it themselves and the merge concludes that engagement. `SubOrbital` is excluded: a suborbital arc is still in flight, so the slot stays open (`CommittedProvisional`) until the arc resolves. Recovers, docks, boards, downstream structural/world interaction, and sealing rows (any gain, contract outcome or flight-tagged spend, section 2.12) all still trigger the existing safety-close path. Destroyed outcomes stay `CommittedProvisional` for another retry unless the re-fly filed a sealing row. A probe whose original flight already earned something after the split (it transmitted science, completed a contract) is not offered at all (section 2.12 Rule 1). If the player decides one probe is "done" before re-flying it, they hit Seal and the row drops.

### 4.5 Focus exclusion: routine upper stages don't keep a slot open

```
Two-stage rocket: booster B (probe core, parachutes) + upper stage U (player's mission).
Player flies U to orbit. B BG-records, parachutes auto-deploy, B lands safely.
Tree commits.

RP-1.FocusSlotIndex = (slot index for U)
B:  non-focus, terminal Landed   -> not UF (Landed is "stable conclusion")
U:  focus, terminal Orbiting     -> not UF (focus exclusion)

All slots Immutable -> RP reaps. Same as v0.9.0 behavior.
```

Inversely (the "spaceplane that recovers a strap-on booster" case):

```
Player flies B (the booster) to recover it. U (upper stage) BG-records, ends Orbiting.

RP-1.FocusSlotIndex = (slot index for B)
B:  focus, terminal Landed       -> not UF (focus exclusion + Landed)
U:  non-focus, terminal Orbiting -> UF -> CommittedProvisional
```

The booster is excluded as the focus mission; the upper stage is the off-mission sibling. RP stays alive while U's slot is open. In this diagram UF means open: U is safe in orbit, so it is not listed and shows `Fly` + `Seal` on its own row (section 1.9).

### 4.6 EVA carve-out (retired 2026-09-27)

This section used to describe the stranded-EVA carve-out: a kerbal branch in `TerminalOutcomeQualifies`, ahead of the focus short-circuit, that surfaced a non-boarded EVA kerbal as an Unfinished Flight even from legacy RPs. The owner ruling of 2026-09-27 retired it (§1.5). The kerbal gate still runs first, before the terminal is read, but it now rejects: an EVA kerbal (the chain tip or the subject carries `EvaCrewName`) returns `evaNotSeparation` whatever its terminal, `Destroyed` included, and a slot of a legacy RP authored at an EVA BranchPoint returns the same reason on either side. A player who regrets an EVA uses F9 or Discard.

### 4.7 Seal closes a slot by sealing its tip

The player Seals a slot via the per-row Seal button. The seal flips the slot's effective chain+supersede tip recording `CommittedProvisional -> Immutable` (open/closed is read from the tip `MergeState`, the single source of truth; the old separate `ChildSlot.Sealed` bit was collapsed into `MergeState`, see §2.2). Sealing only changes the tip's `MergeState`; the recording's trajectory data is untouched and it continues to play back as a ghost on any future rewind exactly as before. Only the re-fly opportunity for that slot is closed.

The reaper (§6.23) treats a slot as closed iff its effective tip is `Immutable` (or unresolved). A tip in `CommittedProvisional` (open) or `NotCommitted` (live recorder) keeps the RP alive; keeping `NotCommitted` open is the live-recorder guard so the quicksave is never deleted while a re-fly is still recording.

### 4.8 Tree-branching parent that ends Destroyed

A tree-branching split can capture a RewindPoint with both the continuing parent vessel and the new side-off child as controllable slots without closing the parent's Recording row. In that model, the parent keeps flying under the same `RecordingId` after the BranchPoint, so `Recording.ParentBranchPointId` and `Recording.ChildBranchPointId` can both stay empty even though the RP slot's `OriginChildRecordingId` points at the parent. If the parent later ends `Destroyed`, it is still an unfinished flight when its retire set holds no sealing row (section 2.12 Rule 1): destruction is conclusive and focus exclusion does not apply, but a sealing row still closes the retry row. The same origin-only route can surface a non-focus tree-branching parent that later ends `Orbiting` or `SubOrbital`, matching the stable-leaf focus-exclusion rules from §4.4-§4.5.

Resolution order is part of the contract. `UnfinishedFlightClassifier.TryResolveRewindPointForRecording` first walks the legacy child/parent BranchPoint links so chain-continuation recordings keep their existing precedence. Only after those walks fail does it scan live RewindPoints and call `EffectiveState.ResolveRewindPointSlotIndexForRecording` to match by slot origin id, choosing the latest matching RP by UT when the same parent recording appears in multiple origin slots. `TryQualify` labels this fallback `side=origin-only` when the matched RP is justified by the slot origin rather than by a parent/child BranchPoint match. The log line therefore distinguishes the new tree-branching-parent path from the existing `side=active-parent-child` chain-continuation parent and regular `side=child` branches.

The downstream-BranchPoint guard is naturally a no-op for this shape because the still-open parent is its own chain tip and has no `ChildBranchPointId`. The controllable gate still applies through the RP slot and `rec.IsDebris`, so debris breakup rows do not become Re-Fly candidates merely because they share a parent id. Site B-1 merge classification uses the same origin-slot idea against the marker's supersede target for separate provisional re-flights; in-place continuations keep their existing terminal-kind fallback policy.

### 4.9 Re-Fly auto-seal contract (v0.9.1)

The original v0.9.0 design held that a clean stable Re-Fly outcome stayed `CommittedProvisional` so the player could keep synchronizing the slot against other recordings. v0.9.1 playtesting showed this conflicts with the player's mental model: when the player explicitly *picks a slot to Re-Fly* and *flies it themselves*, the merge concludes their engagement with that slot. Leaving the slot open meant a successful re-fly to orbit still showed up as Unfinished and offered a "Fly" button the player did not want. Worse, it caused confusion about whether the original or the re-flown timeline was authoritative.

**Revised contract.** Site B-1 (re-fly merge) seals the slot (commits its tip `Immutable`) when ANY of these is true:

1. **Player-chosen slot reached a stable terminal** (`Orbiting`, `Landed`, `Splashed`, plus the existing hard-safety set `Recovered` / `Docked` / `Boarded`). The player engaged the slot to fly it; the merge concludes the engagement. `SubOrbital` is NOT in this set — a suborbital arc is still in flight (the vessel will crash, land, splash, or with a burn reach orbit), so the slot stays open until the arc resolves. The player can manually Seal a SubOrbital row.
2. **Structural mutation during the session** - the Re-Fly authored a new `BranchPoint` of type `Breakup`, `Undock`, `EVA`, or `JointBreak` in the provisional's tree. Decouple, stage, undock, joint break, kerbal EVA - these are explicit player-driven shape mutations the player wants preserved. A crashed attempt is the exception: the crash is checked first, so the slot stays retryable. When the split it made has its own Rewind Point, the old slot closes as `downstreamBp` and the vessel is re-flown from the later split.
3. **Sealing row in the re-fly's retire set** (section 2.12 Rule 1, replacing the earlier `ScienceEarning`-only gate). After the merge the re-fly is the slot's tip, so the rows it filed are what a later re-fly of the slot would retire. Any sealing row among them (every gain, including credited science, lab science, funds and reputation earnings, milestones, recoveries and rescues; every contract outcome; every flight-tagged spend) seals the slot, on any recording of the walked history (the vessel's segments, its own EVA crew's recordings and the parts they placed, section 1.6, and the rest of the merge closure). Only loss rows (crew deaths and bookkeeping, crew-death and vessel-loss reputation, building damage) leave the slot open. KSC-scene player decisions (`ContractAccept` / `Cancel`, `KerbalHire`, `FacilityUpgrade` / `Repair`, `StrategyActivate` / `Deactivate`, `ScienceSpending`) emit with no flight-recording tag and never reach the retire set; the rollout `FundsSpending(VesselBuild)` adopted by `TryAdoptRolloutAction` is never tombstone-eligible, so it is not in the retire set either. The reason keeps the existing prefix: `recordingAction:<Type>:<ActionId>`.
4. **Downstream structural/world interaction** — the chain tip's `ChildBranchPointId` resolves to a deeper RP, or (section 1.6) a crew member who went EVA from the vessel joined a foreign vessel (`evaCrewJoinedForeignVessel`). The chain tip is the vessel's real tip, read through its own EVA and re-board.

The slot **stays open** (tip `CommittedProvisional`) only when nothing but loss rows were filed and the attempt either crashed (`Destroyed`), or, without a structural mutation, ended sub-orbital or in a touchdown Parsek only predicted (`predictedTouchdown`, owner ruling Q4c). Before 2026-10-19 automatic consequence rows also kept the slot open, on the reasoning that a later retry would retire them through the broad tombstone path; section 2.12 removed that, because the retired value could already have paid for a later Space Center purchase.

**Site A is unaffected by this contract** (it reads the section 2.12 value gate like every other arm, but not the focus override). The original-tree-commit predicate that surfaces stable-leaf siblings into Unfinished Flights does not know about Re-Fly intent; it continues to promote `stableLeafUnconcluded` and `stashedStableLeaf` rows so the player can come back to them. The auto-seal revision lives entirely in the Re-Fly merge call site (Site B-1 / Site B-2). Background vessels the player merely controlled and then switched away from at scene exit still take the Site A path and stay re-flyable.

**Mechanics.**

- *Focus override.* `UnfinishedFlightClassifier.TryQualify` accepts an optional `int? focusSlotOverride`. `SupersedeCommit.ClassifyMergeStateOrThrow` populates it with the merge-time `slotListIndex`. The override path runs **early** in `TerminalOutcomeQualifiesInternal` — after the Destroyed and EVA branches (so terminal-failure outcomes still take their existing retry-keep-open path) but **before** the stashed-keep-open branch and **before** the static-focus / `noFocusSignalOrbiting` checks. When the override matches the resolved slot AND the chain tip is in `{Orbiting, Landed, Splashed}`, the classifier runs the section 2.12 value gate first (so a sealing row's `recordingAction:*` reason still wins; loss rows are ignored) and otherwise returns `reason=stableTerminalFocusSlot`. `SubOrbital` is excluded from the override set: a suborbital arc falls through to `stableLeafUnconcluded` (qualifies as Unfinished Flight, slot kept open). Recovered/Docked/Boarded fall through to the existing `stableTerminal` close + `IsHardSafetyTerminal` auto-seal path because they are already correctly handled there. The verdict log emits `focusSlot=N focusSlotOverride=M` (separate fields) so the source of the focus decision is greppable in both `[Supersede]` and `[UnfinishedFlights]` lines.
- *Override-before-stashed.* The override precedes the stashed-keep-open branch by design: a player who Re-Flies a stashed slot to a stable conclusion is concluding the stash, not extending it. Otherwise stashed slots would always escape the override and remain re-flyable indefinitely.
- *Override-before-noFocusSignal.* The override precedes the `rp.FocusSlotIndex < 0` early return because the override IS the focus signal for this merge. Without this ordering, a Re-Fly merge from an RP captured with no static focus (player was controlling an unrelated vessel at split time) would log `noFocusSignalOrbiting` and never reach the override seal.
- *`stableTerminalFocusSlot` auto-seals slot.* `SupersedeCommit.ShouldAutoSealReFlySlotAfterMerge` commits the provisional tip `Immutable` for `closeReason.Detail == "stableTerminalFocusSlot"` on both the static-focus and override paths.
- *Structural-mutation gate.* `SupersedeCommit.HasReFlySessionStructuralMutation(provisional, marker)` walks the provisional's tree (resolved via `marker.TreeId`) for any `BranchPoint` with `Type ∈ {Breakup, Undock, EVA, JointBreak}` (a debris-only `Breakup` / `JointBreak` excepted, section 1.7) whose `UT > rp.UT` (the resolved rewind-point UT, NOT `marker.InvokedUT` — the latter is the live UT at click time, typically much greater than rp.UT and would reject normal post-rewind decouples as if pre-rewind). The gate excludes any BP whose id is in the marker's new `PreSessionBranchPointIds` baseline (snapshot at marker creation, prevents `SpliceMissingCommittedRecordingsIntoLoadedTree` false positives from re-grafted pre-RP BPs). The gate also scopes detection to BPs whose `ParentRecordingIds` intersects the **Re-Fly target's lineage set** — the provisional's recording id plus every committed recording sharing `(TreeId, ChainId, ChainBranch)` with the provisional. Without this lineage scope, a background sibling vessel in the same tree that staged / undocked during the session would author a structural BP whose parent is the sibling, not the player-chosen slot, and the gate would auto-seal a slot the player never mutated. Legacy markers with `PreSessionBranchPointIds=null` skip the gate conservatively. Detection fires inside `ShouldKeepReFlySlotOpenAfterMerge` after the existing `IsTerminalFailureReFlyOutcome` keep-open branch, so crashed retries are unaffected.
- *Reachability under the focus override.* The override path closes every stable-terminal Re-Fly outcome on the player-chosen slot (Orbiting / Landed / Splashed) before the structural gate runs, so the structural-mutation gate is a defensive backstop for those terminals. For `SubOrbital` the override does not fire (suborbital arc is still in flight), so the structural gate is the PRIMARY (and only) seal trigger: a SubOrbital re-fly that decoupled / staged / undocked / EVA'd seals via `structuralMutation:*` rather than `stableTerminalFocusSlot`. The structural gate remains testable at the helper level and would still fire if a future call site ever invoked `ShouldKeepReFlySlotOpenAfterMerge` from a path that does not pass the override.

**What does NOT count as structural mutation.** Detection is on `BranchPointType`, not on `Recording.PartEvents`. Solar panel deploy, ladder extend, landing leg toggle, cargo bay open/close, control surface deflect, animation toggle, gear lower/raise — none of those author a `BranchPoint` and none of them auto-seal. Branch points are only authored when KSP changes vessel topology (decouple / stage / undock / joint break / EVA / dock / board / launch / terminal); only the structural-split subset closes the slot.

**Reap consequence.** An auto-sealed slot may make its rewind point reap-eligible. `MergeDialog.TryCommitReFlySupersede`'s post-merge reap call removes the RP when all its slots are closed. Its quicksave file is only released: `ParsekFileCollector` deletes it once no save lists the point. A successful Re-Fly to stable orbit, or a Re-Fly that decoupled a vessel, cannot be re-flown again from this save. This is the intended outcome ("player is done with that line of flight"). Loading a save made before the merge brings the point back.

---

## 5. Data Model

Every class in this section lives in `Source/Parsek/`. ConfigNode VALUE keys are listed alongside the node name so the save-file layout is self-documenting.

### 5.1 MergeState

File: `Source/Parsek/MergeState.cs`.

```csharp
public enum MergeState
{
    NotCommitted = 0,
    CommittedProvisional = 1,
    Immutable = 2
}
```

Tri-state replacement of the legacy binary `committed` flag, which is no longer read. An absent `mergeState` reads as `Immutable` (the pre-feature invariant — every recording reachable from a committed tree was already sealed). Serialized as `mergeState = <value>` on the RECORDING node.

- `NotCommitted`: recording is still being produced (recorder live, or re-fly provisional with `SupersedeTargetId` set).
- `CommittedProvisional`: session merge has stamped the recording but the rewind slot remains available (BG-recorded children under an RP; re-fly that ended in a crash and is still re-rewindable).
- `Immutable`: recording is sealed. Never mutated after this point; the rewind slot is closed.

### 5.2 Recording additions

File: `Source/Parsek/Recording.cs:193–208`.

| Field | Type | Purpose |
|---|---|---|
| `MergeState` | `MergeState` | Tri-state commit state (§5.1). |
| `CreatingSessionId` | `string` | Session GUID for recordings produced during an active re-fly. `null` outside sessions. Used by the load-time spare-set logic (§6.16) when a session crashed. |
| `SupersedeTargetId` | `string` | Transient — set only on `NotCommitted` provisional re-fly recordings to signal the intended supersede target. Cleared at merge when a concrete `RecordingSupersedeRelation` is appended. A non-empty value on `Immutable` / `CommittedProvisional` recordings triggers a Warn log and is treated as cleared (load-path legacy safety; see §6.16 step 5 and `LoadTimeSweep.ClearStraySupersedeTargets`). |
| `ProvisionalForRpId` | `string` | Back-pointer to the invoked RP's id. Set at invocation by `RewindInvoker.BuildProvisionalRecording` (`RewindInvoker.cs:527`). Null outside sessions. |

`SupersededByRecordingId` is **NOT** a field on Recording. Visibility is a derived lookup through `RecordingSupersedeRelation`.

### 5.3 BranchPoint additions

File: `Source/Parsek/BranchPoint.cs:47`.

| Field | Type | Purpose |
|---|---|---|
| `RewindPointId` | `string` | The id of the RP attached to this BranchPoint, or `null` if no RP was written (fewer than two controllable children, scene-guard abort, save failure). Stamped synchronously by `RewindPointAuthor.Begin` (`RewindPointAuthor.cs:138`). |

Serialized as `rewindPointId = <value>` on the BRANCH_POINT node when non-null.

### 5.4 GameAction additions

File: `Source/Parsek/GameActions/GameAction.cs`.

| Field | Type | Purpose |
|---|---|---|
| `ActionId` | `string` | Stable, immutable `act_<Guid-N>` id, written with every row. Precondition for tombstoning. |

### 5.5 RewindPoint

File: `Source/Parsek/RewindPoint.cs`.

| Field | Type | Purpose |
|---|---|---|
| `RewindPointId` | `string` | Stable id in the format `rp_<Guid-N>`. Must satisfy `RecordingPaths.ValidateRecordingId`. |
| `BranchPointId` | `string` | Weak link back to the `BranchPoint`. |
| `UT` | `double` | `Planetarium.UT` at quicksave write. |
| `QuicksaveFilename` | `string` | Relative path under the save dir; format `Parsek/RewindPoints/<rpId>.sfs`. The record keeps this logical name when the file on disk is the compressed `<rpId>.sfs.gz`; every reader resolves the stored file through `RewindFileContainer.ResolveExisting` (`docs/dev/design-recorder-format-step.md` 8.6.2). |
| `ChildSlots` | `List<ChildSlot>` | One entry per controllable sibling at split time. |
| `PidSlotMap` | `Dictionary<uint, int>` | `Vessel.persistentId` → `ChildSlot.SlotIndex`. Primary match for post-load strip. |
| `RootPartPidMap` | `Dictionary<uint, int>` | Root `Part.persistentId` → `ChildSlot.SlotIndex`. Fallback when KSP reassigned a vessel persistentId between save and load. |
| `SessionProvisional` | `bool` | `true` while the creating session still owns the RP. Normal split RPs created outside a re-fly session remain `true` with `CreatingSessionId == null` only until their owning tree is accepted; load-time sweep retains them during merge-dialog scene loads, and the tree-commit path promotes them to persistent. Session-scoped RPs flip `false` at `TagRpsForReap` during merge. |
| `Corrupted` | `bool` | `true` when quicksave validation failed (file missing at deferred save, all slots undetectable, quicksave damaged or unparsable; not for missing parts, 7.29). RP kept for diagnostic visibility; the `Fly` button is disabled. |
| `CreatingSessionId` | `string` | Session GUID when the RP was created inside an active session; `null` otherwise. |
| `CreatedRealTime` | `string` | Wall-clock ISO-8601 UTC timestamp. |
| `FocusSlotIndex` | `int` | (v0.9.1) Slot index (0-based, into `ChildSlots`) of the vessel that was the active focus at split time. `-1` means "no focus signal available" - either a legacy RP that predates this field, OR a new RP where no slot was focused at split time (rare: e.g. background joint break, or a split where the player was focused on an unrelated vessel outside the split). Used by `IsUnfinishedFlight`'s `TerminalOutcomeQualifies` to gate stable-terminal qualification: a focus-continuation slot is excluded from auto-UF for `Orbiting` (a `SubOrbital` end qualifies on any slot). `Crashed` terminals qualify regardless of focus (an EVA kerbal never qualifies, section 1.5). `FocusSlotIndex == -1` short-circuits Orbiting/SubOrbital to false (the conservative choice when no focus signal is available), preserving v0.9.0 Crashed-only behavior for legacy RPs and avoiding retroactive flooding from background-only splits. The Re-Fly merge auto-seal contract (section 4.9) treats the merge-time slot as `focusSlotOverride`, which routes around this static field. |

Node layout (emitted by `RewindPoint.SaveInto`, `RewindPoint.cs:75`):

```
POINT
{
    rewindPointId = rp_...
    branchPointId = bp_...
    ut = 1742538.43
    quicksaveFilename = Parsek/RewindPoints/rp_...sfs
    sessionProvisional = True|False
    corrupted = True             # omitted when False
    creatingSessionId = sess_... # omitted when empty
    createdRealTime = 2026-04-17T21:35:12Z
    focusSlotIndex = 2           # (v0.9.1) omitted when -1

    CHILD_SLOT { slotIndex = 0  originChildRecordingId = rec_... controllable = True }
    CHILD_SLOT { slotIndex = 1  originChildRecordingId = rec_... controllable = True }

    PID_SLOT_MAP      { pid = 12345678  slot = 0 }
    PID_SLOT_MAP      { pid = 87654321  slot = 1 }

    ROOT_PART_PID_MAP { pid = 11223344  slot = 0 }
    ROOT_PART_PID_MAP { pid = 99887766  slot = 1 }
}
```

### 5.6 ChildSlot

File: `Source/Parsek/ChildSlot.cs`.

| Field | Type | Purpose |
|---|---|---|
| `SlotIndex` | `int` | Zero-based position within `RewindPoint.ChildSlots`. |
| `OriginChildRecordingId` | `string` | Immutable id of the recording originally created for this slot at split time. |
| `Controllable` | `bool` | Reserved for future classifier churn; currently always `true` (only controllable entities produce slots). |
| `Disabled` | `bool` | `true` if the `Fly` button for this slot must be grayed out (PidSlotMap lookup failed for this slot at split time, or a loader sanity check failed). |
| `DisabledReason` | `string` | Human-readable reason shown in the UI tooltip. Current reasons: `no-live-vessel`. |
| ~~`Sealed`~~ / ~~`SealedRealTime`~~ | (removed) | The original v0.9.1 per-slot seal bit + timestamp were removed by collapse-seal-into-mergestate. Open/closed is now read from the slot's effective tip `MergeState` (open iff `CommittedProvisional`, sealed iff `Immutable`). Seal flips the tip to `Immutable`; there is no in-game un-seal path (only loading a save made before the seal brings the open slot back). See section 2.2 / section 6.24. |
| `Stashed` | `bool` | (v0.9.1) `true` when this slot was stashed (by the Stash button of 1.0.5 and older, or the `StashSlot` test command), promoting a default-excluded stable terminal leaf into Unfinished Flights. Only spawnable stable terminals (`Landed`, `Splashed`, `Orbiting`, `SubOrbital`) qualify; `Recovered`, `Docked`, `Boarded`, and rows whose retire set holds a sealing row (section 2.12) are rejected by the resolver. Default `false`; legacy saves load with `false`. Stash is only possible while the backing RewindPoint still exists; it does not resurrect already-reaped RP quicksaves. |
| `StashedRealTime` | `string` | (v0.9.1) Wall-clock ISO-8601 UTC timestamp the Stash was applied. Diagnostic only; null when `Stashed` is false. |
| `SealedForGood` | `bool` | (1.0.6) `true` once this slot was sealed, by the player or by a Re-Fly merge that sealed it itself. It only ends the offer of `Fly` (section 6.24); open/closed is still the tip's `MergeState`. Default `false`; a slot sealed by an older build has no key. |

Derived:
- `EffectiveRecordingId(IReadOnlyList<RecordingSupersedeRelation>)` delegates to `EffectiveState.EffectiveRecordingId` (`EffectiveState.cs:78`). Forward walk from `OriginChildRecordingId`, cycle-guarded via visited set, returns the last-reached id when no further relation matches.

Node layout:

```
CHILD_SLOT
{
    slotIndex = 0
    originChildRecordingId = rec_...
    controllable = True
    disabled = True              # omitted when False
    disabledReason = no-live-vessel  # omitted when null
    stashed = True               # (v0.9.1) omitted when False
    stashedRealTime = 2026-...   # (v0.9.1) omitted when null
    sealedForGood = True        # (1.0.6) omitted when False
}
```

### 5.7 RecordingSupersedeRelation

File: `Source/Parsek/RecordingSupersedeRelation.cs`.

| Field | Type | Purpose |
|---|---|---|
| `RelationId` | `string` | Stable id in the format `rsr_<Guid-N>`. |
| `OldRecordingId` | `string` | The superseded recording (stays in `RecordingStore`, hidden from ERS). |
| `NewRecordingId` | `string` | The superseding recording (the re-fly provisional promoted on merge). |
| `UT` | `double` | `Planetarium.UT` at which the merge occurred. |
| `CreatedRealTime` | `string` | Wall-clock ISO-8601 UTC. |

Stored in `ParsekScenario.RecordingSupersedes`. Append-only during normal play. Removed by whole-tree discard (`TreeDiscardPurge.PurgeTree`, §6.17), and by load-time cleanup when a row is fully orphaned (both endpoint ids are missing from `RecordingStore`). One-sided orphan relations stay in place with a Warn log on every load (`LoadTimeSweep.cs`) because an old-present/new-missing row still suppresses the retired old recording; the forward walk in `EffectiveState.EffectiveRecordingId` handles an unresolved `NewRecordingId` as a chain terminator.

Node layout (emitted as `ENTRY` children of the `RECORDING_SUPERSEDES` parent node):

```
ENTRY
{
    relationId = rsr_...
    oldRecordingId = rec_...
    newRecordingId = rec_...
    ut = 1742800.00
    createdRealTime = 2026-04-17T22:10:00Z
}
```

### 5.8 LedgerTombstone

File: `Source/Parsek/GameActions/LedgerTombstone.cs`.

| Field | Type | Purpose |
|---|---|---|
| `TombstoneId` | `string` | Stable id in the format `tomb_<Guid-N>`. |
| `ActionId` | `string` | The superseded action's immutable `GameAction.ActionId`. Aliases the design-spec's `SupersededActionId`; the code uses `ActionId` to match the field it refers to. |
| `RetiringRecordingId` | `string` | The new recording whose merge caused this tombstone to be written. Under section 2.12 Rule 2 (variant B) a merge also tombstones some of the re-fly's OWN reputation-penalty rows; those carry the re-fly's recording id here too, so every writer-side rule (sections 6.14, 6.16) treats them as the attempt's rows. |
| `UT` | `double` | `Planetarium.UT` at which the merge occurred. |
| `CreatedRealTime` | `string` | Wall-clock ISO-8601 UTC. |

Stored in `ParsekScenario.LedgerTombstones`. Append-only. Multiple tombstones for the same `ActionId` are tolerated — the ELS filter is "at least one tombstone exists." Removed only by whole-tree discard when the underlying action's recording is in the discarded tree.

Node layout (emitted as `ENTRY` children of `LEDGER_TOMBSTONES`):

```
ENTRY
{
    tombstoneId = tomb_...
    actionId = act_...
    retiringRecordingId = rec_...
    ut = 1742800.00
    createdRealTime = 2026-04-17T22:10:00Z
}
```

### 5.9 ReFlySessionMarker

File: `Source/Parsek/ReFlySessionMarker.cs`.

Singleton marker present in `ParsekScenario` iff a re-fly session is live. The v0.9.0 release defined seven fields (six validated, one informational); v0.9.1 adds `SupersedeTargetId` (weakly validated) and `PreSessionBranchPointIds` (informational baseline for the structural-mutation gate); the last rows below came later and are never validated.

| Field | Validated? | Purpose |
|---|---|---|
| `SessionId` | yes | Unique GUID per invocation / retry. |
| `TreeId` | yes | RecordingTree this re-fly belongs to. Must exist in `RecordingStore.CommittedTrees`. |
| `ActiveReFlyRecordingId` | yes | The `NotCommitted` provisional re-fly recording. Must resolve in `CommittedRecordings` with `MergeState == NotCommitted`. It keeps naming the fork the recorder started on at the rewind point for the whole session, even after an EVA or a Switch-To ends that fork at a branch point and the vessel flies on as a continuation: the continuation is ordinary `Immutable` data, so a re-pointed marker would fail this check on the next load. The merge resolves the vessel's real tip itself (section 6.12). |
| `OriginChildRecordingId` | yes | The slot's IMMUTABLE origin id. Must resolve in `CommittedRecordings`. Existing consumers (`RevertInterceptor.FindSlotForMarker`, in-place continuation, ghost suppression) key off this immutable origin. |
| `SupersedeTargetId` | weak (v0.9.1) | The slot's CURRENT EFFECTIVE recording id at invocation time — equals `slot.EffectiveRecordingId(supersedes)` (= prior tip on chain extension; = slot origin on first re-fly). Used by `SupersedeCommit.AppendRelations` as the root of the subtree closure walk so chain extension produces a linear graph instead of a star. Always written by post-feature invocations; legacy markers load with null and `AppendRelations` falls back to `OriginChildRecordingId`. `MarkerValidator.Validate`: when non-null, must resolve in `CommittedRecordings` or the matching pending tree; failure logs `[ReFlySession] Warn: Marker invalid field=SupersedeTargetId; clearing` and clears the field. Null is always valid. See §6.22. |
| `RewindPointId` | yes | The invoked RP's id. Must resolve in `ParsekScenario.RewindPoints`. |
| `InvokedUT` | yes | `Planetarium.UT` at invocation. Must not be strictly greater than the current UT. |
| `InvokedRealTime` | **no** | Wall-clock ISO-8601 UTC. Informational; purely for human-readable logs and diagnostics. |
| `PreSessionBranchPointIds` | **no** (v0.9.1) | Snapshot of every `BranchPoint.Id` present in the marker's tree at the moment the marker was created. Consumed by `SupersedeCommit.HasReFlySessionStructuralMutation` as a session-local baseline so post-RP structural BPs that the load-time `SpliceMissingCommittedRecordingsIntoLoadedTree` path re-grafts back into the loaded tree are excluded from the gate. Without it, any old structural BP from the original future would auto-seal a stashed slot the player never mutated. Populated by `RewindInvoker.SnapshotTreeBranchPointIds(treeId)` called inline in `AtomicMarkerWrite`. Legacy markers persisted before this field shipped load with `null`; the structural-mutation gate skips on those markers so in-flight sessions at upgrade time preserve the pre-fix keep-open behavior on merge. |
| `SelectedRootPartPersistentId` | **no** | Root part id of the chosen craft at the invocation. |
| `RewindPointUT` | **no** | UT of the invoked point. Unlike `InvokedUT` it does not move with the load; the playback engine reads it to keep the debris drawn before the rewind moment. |
| `InPlaceContinuation` | **no** | True when the player flies the slot's own vessel on. The attempt is still its own recording (`ActiveReFlyRecordingId`). |
| `InvokeHolds` | **no** | The vessels held as ghosts for this session because the committed future still uses them (section 2.12 Rule 3). The flight scene redraws them from this list after every reload. |
| `SkippedRecoveries` | **no** | Recoveries of real vessels made while the session ran, the earliest per launch. Written to the ledger on Merge, dropped on Discard. |

Persisted as a single `REFLY_SESSION_MARKER` ConfigNode on `ParsekScenario`:

```
REFLY_SESSION_MARKER
{
    sessionId = sess_...
    treeId = tree_...
    activeReFlyRecordingId = rec_...
    originChildRecordingId = rec_...
    supersedeTargetId = rec_...                 # (v0.9.1) always written post-feature
    rewindPointId = rp_...
    invokedUT = 1742800.00
    invokedRealTime = 2026-04-17T22:10:00Z
    preSessionBranchPointIdsPresent = true      # (v0.9.1) presence sentinel
    preSessionBranchPointId = bp_...            # (v0.9.1) repeated value entries
    preSessionBranchPointId = bp_...
    selectedRootPartPersistentId = ...          # omitted when 0
    rewindPointUT = ...                         # omitted when unset
    inPlaceContinuation = true                  # omitted when false
    INVOKE_HOLD { ... }                         # one per held vessel
    SKIPPED_RECOVERY { ... }                    # one per recovered launch
}
```

The `preSessionBranchPointIdsPresent` sentinel distinguishes "post-fix marker on a tree that had no BPs at invocation" (sentinel set, list empty — gate runs and treats every current BP as session-authored) from "legacy marker from before this field shipped" (sentinel absent — gate conservatively skips). The reader populates the list only when the sentinel is set.

Cleared on: re-fly merge (after Durable Save #1), re-fly discard (return-to-Space-Center), retry (a fresh marker with a new `SessionId` replaces the old one), the discard of the pending tree the marker belongs to, load-time validation failure (cleared + Warn-logged).

### 5.10 MergeJournal

File: `Source/Parsek/MergeJournal.cs`.

Singleton journal present on `ParsekScenario` only during a staged-commit merge.

| Field | Type | Purpose |
|---|---|---|
| `JournalId` | `string` | Per-run id `mj_<Guid-N>`. Addition to the pre-impl design spec for log readability. |
| `SessionId` | `string` | Merge session GUID (matches the retiring marker's `SessionId`). |
| `Phase` | `string` | One of the `Phases` constants (below). |
| `StartedUT` | `double` | `Planetarium.UT` at merge start. |
| `StartedRealTime` | `string` | Wall-clock ISO-8601 UTC. |
| `LossSwapVariant` | `string` | (Section 2.12 Rule 2.) `A` or `B`, chosen by the pre-Begin dominance check (section 6.12 step 0) and read by the Tombstone step and its crash-recovery re-run so both write the same set. Optional; absent reads as `A`, the only behaviour before the rule. Persisted as `lossSwapVariant` (omitted when `A`). Not a recording-schema change. |

The `Phases` vocabulary (`MergeJournal.cs:53`):

| Phase string | What has happened on disk | Recovery on load |
|---|---|---|
| `Begin` | Journal written, together with everything `MergeCommit` did before `RunMerge`: the attempt's tree committed (fork, EVA kerbals, payloads, debris), its ledger rows filed, and the in-place fork migrated into the committed tree. | Forward-completion, resumed as `TreeMerge`. |
| `TreeMerge` | `MigrateActiveReFlyForkIntoCommittedTree` ran + durably persisted: the in-place-continuation fork's RECORDING node migrated from the active tree into the committed tree; `tree.ActiveRecordingId` promoted to the fork id. Gated on `marker.InPlaceContinuation`. | Forward-completion (idempotent re-run via `MigrateActiveReFlyForkIntoCommittedTree`; `AddOrReplaceRecording` overwrites by id, `ActiveRecordingId` swap is value-write idempotent). |
| `Split` | `SplitOriginAtRewindUT` ran + durably persisted: origin split into HEAD + TIP if it spanned the rewind UT, `marker.SupersedeTargetId` rewritten to TIP, `tree.ActiveRecordingId` promoted from HEAD to TIP. | Forward-completion (idempotent re-run via `SplitOriginAtRewindUT`; existing TIP is detected and skipped). |
| `Supersede` | Supersede relations half-written or fully written in memory. | Forward-completion (`AppendRelations` skips existing rows). |
| `Tombstone` | Tombstones half-written or fully written in memory. | Forward-completion (`CommitTombstones` dedups via `alreadyTombstoned`). |
| `Finalize` | MergeState flipped + transient cleared in memory. | Forward-completion (`FlipMergeStateAndClearTransient` is value-write idempotent). |
| `Durable1Done` | First durable save flushed: supersedes + tombstones + MergeState on disk. Marker + RPs still live. | Complete from here (tag RPs → reap → clear marker → …). |
| `RpReap` | Session-prov RPs tagged + reaped. Marker still live. | Complete (clear marker → …). |
| `MarkerCleared` | Marker cleared in memory. | Complete (Durable Save #2). |
| `Durable2Done` | Second durable save flushed. | Complete (clear journal → Durable Save #3). |
| `Complete` | Journal set to `Complete`; Durable Save #3 interrupted before clear. | Idempotent clear. |

Every phase drives forward. `MergeJournal.IsKnownPostBeginPhase` returns true for every phase but `Begin` (`TreeMerge` / `Split` / `Supersede` / `Tombstone` / `Finalize` / `Durable1Done` / `RpReap` / `MarkerCleared` / `Durable2Done` / `Complete`). Each post-Begin step is idempotent (`MigrateActiveReFlyForkIntoCommittedTree`'s `AddOrReplaceRecording`+`ActiveRecordingId` writes are value-write idempotent, `SplitOriginAtRewindUT`'s idempotency check detects an existing TIP and skips re-creation, `AppendRelations` skips existing rows, `CommitTombstones` dedups, `FlipMergeStateAndClearTransient` is value-write idempotent), so forward-completion via re-run is safer than rollback (which would otherwise have to undo serialized state mutations after the durable barrier). The `TreeMerge` migration (shipped in `fix-refly-abandon-and-fork-persist`) runs before the `Begin` durable save, so the fork's RECORDING node persists into the committed tree with the journal and before the splitter runs; the `TreeMerge` phase string stays for the finisher's dispatch. The `Split` phase (shipped in Task A4 + A5) sits between `TreeMerge` and `Supersede` with its own `DurableSave("split", persistSynchronously: true)` barrier, isolating the in-memory split's transactional snapshot rollback (handled internally by `RecordingTreeSplitter`) from the post-durable forward-completion path. Phase count 11; durable-save barrier count 5 (`begin`, `split`, `durable1`, `durable2`, `durable3`). An unknown phase string (a newer build's) re-runs the whole tail from `TreeMerge`, every step being idempotent and safe on a cleared marker.

Persisted as a single `MERGE_JOURNAL` ConfigNode on `ParsekScenario`:

```
MERGE_JOURNAL
{
    journalId = mj_...
    sessionId = sess_...
    phase = Begin
    startedUT = 1742800.00
    startedRealTime = 2026-04-17T22:10:00Z
}
```

### 5.11 ParsekScenario additions

The scenario module owns five new persistent collections, each wrapped in its own parent node on save (`ParsekScenario.OnSave`; verified at `Source/Parsek/ParsekScenario.cs:716–825`):

```
PARSEK
{
    ...
    REWIND_POINTS        { POINT { ... } POINT { ... } ... }
    RECORDING_SUPERSEDES { ENTRY { ... } ENTRY { ... } ... }
    LEDGER_TOMBSTONES    { ENTRY { ... } ENTRY { ... } ... }
    REFLY_SESSION_MARKER { ... }  # present only during active session
    MERGE_JOURNAL        { ... }  # present only during staged-commit merge
    ...
}
```

All five sections are additive — a save written before v0.9 simply has none of them, and `OnLoad` treats the absence as empty lists / null singletons. Saves written by v0.9 and loaded on v0.8.x would fail cleanly because the pre-v0.9 scenario does not know these keys; no downgrade path is provided.

Runtime-only state counters on the scenario drive the ERS / ELS cache invalidation:

| Counter | Bumped by |
|---|---|
| `SupersedeStateVersion` | Every mutation to `RecordingSupersedes`, marker identity change, MergeState flip. |
| `TombstoneStateVersion` | Every mutation to `LedgerTombstones`. |
| `RecordingStore.StateVersion` | Every mutation to `CommittedRecordings`. |
| `Ledger.StateVersion` | Every mutation to `Actions`. |

### 5.12 Directory layout

```
saves/<save>/
    persistent.sfs                             (KSP standard)
    Parsek/
        Recordings/
            <recordingId>.prec                 (existing, unchanged)
            <recordingId>_vessel.craft         (existing, unchanged)
            <recordingId>_ghost.craft          (existing, unchanged)
            <recordingId>.pcrf                 (retired; no longer written or read)
        RewindPoints/
            <rewindPointId>.sfs.gz             (gzip of the KSP-format quicksave; plain .sfs for an older point; the record keeps the .sfs name)
    Parsek_Rewind_<sessionId>.sfs              (NEW; transient, root-level)
```

The transient `Parsek_Rewind_<sessionId>.sfs` at save-root exists only between `RewindInvoker.StartInvoke` (which copies `Parsek/RewindPoints/<rpId>.sfs` to this location) and the post-load cleanup in `RewindInvoker.ConsumePostLoad` (`RewindInvoker.cs:453`). The copy is required because `GamePersistence.LoadGame(fileName, folder, ...)` does not accept subdirectory paths. The cleanup runs in a `finally` block regardless of success. A crash mid-invocation leaves the copy (and its `.loadmeta`) behind; the next invocation does not overwrite it, because every session id is fresh. The next cold load deletes it instead: `ParsekScenario.SweepStaleParsekTempSaves` (from `LoadExternalFiles`) removes every top-level `Parsek_Rewind_*`, `Parsek_TempRP_*` (rewind-point authoring's temp, which a crash between `GamePersistence.SaveGame` and the move into `Parsek/RewindPoints/` leaves) and `parsek_rw_*` save with its `.loadmeta`, never the file a pending invocation still needs (`RewindInvokeContext.TempQuicksavePath`). In-session loads, the Re-Fly start and the Discard Re-fly load among them, do not run the sweep.

### 5.13 Unfinished Flights virtual UI group

File: `Source/Parsek/UI/UnfinishedFlightsGroup.cs`.

Not stored in `GroupHierarchyStore`. Membership derived per frame from ERS filtered by `EffectiveState.IsListedUnfinishedFlight` (section 1.9). As a system group it **cannot be hidden** and **cannot be a drop target** for manual group assignment. Rename on an individual member row is a vessel name decision like any other (`VesselNameStore`, `docs/dev/design-vessel-and-mission-names.md`); Archive on a member row warns and refuses with a message on the screen.

The virtual group is not the only safe affordance. The same recording can also appear in the normal recordings table, where its tree root still carries a legacy launch rewind save. RP-backed unfinished-flight rows therefore preempt the normal `RecordingStore.CanRewind` / `InitiateRewind` path and resolve the row's child slot before any legacy fallback is considered.

---

## 6. Behavior

### 6.1 Effective Recording Set (ERS)

File: `Source/Parsek/EffectiveState.cs:236`.

```
ERS = { r in RecordingStore.CommittedRecordings
      : r.MergeState != NotCommitted
        AND IsVisible(r, ParsekScenario.RecordingSupersedes)
        AND (activeMarker == null OR r.RecordingId not in SessionSuppressedSubtree(activeMarker)) }

IsVisible(r, supersedes) :=
    walk forward from r.RecordingId via supersedes,
    return true iff the walk terminates at r.RecordingId itself.
```

Cached. Rebuild triggered by any change to `RecordingStore.StateVersion`, `ParsekScenario.SupersedeStateVersion`, or the active `ReFlySessionMarker` identity. Every rebuild emits a single `[ERS]` Verbose line:

```
[Parsek][Verbose][ERS] Rebuilt: <N> entries from <raw> committed
(skippedNotCommitted=<k> skippedSuperseded=<s> skippedSuppressed=<u>
marker=<sessionId|none>)
```

### 6.2 Effective Ledger Set (ELS)

File: `Source/Parsek/EffectiveState.cs:310`.

```
ELS = { a in Ledger.Actions : a.ActionId not in { t.ActionId for t in ParsekScenario.LedgerTombstones } }
```

**One filter only: tombstones.** There is no recording-level filter. A superseded recording's action remains in ELS unless its `ActionId` has an explicit `LedgerTombstone`. The broad merge predicate decides which reviewed recording-scoped career actions receive tombstones; seeds, null-scoped rows, rollout costs, and unknown future action types remain visible until reviewed.

Cached. Rebuild triggered by any change to `Ledger.StateVersion` or `ParsekScenario.TombstoneStateVersion`. Every rebuild emits a single `[ELS]` Verbose line with the count and skipped-tombstoned counter.

### 6.3 Session-suppressed subtree (physical-visibility only)

Computed by `EffectiveState.ComputeSessionSuppressedSubtree(marker)`. Forward-only closure from `marker.OriginChildRecordingId`:

```
closure(r) = { r }
  for each child c whose ParentRecordingIds contain r:
    if c.ParentRecordingIds is a subset of the current closure:
      include c (and recurse)
    else:
      stop — c has a parent outside the subtree (mixed-parent halt)
```

The same-PID gate, chain-sibling, PID-peer and debris expansions are unchanged. Owner ruling 2026-09-27 (section 1.6) adds four rules, all logged in the closure summary line (`stretchSeeds=`, `evaKerbalsAdded=`, `sameVesselBoards=`, `placedPartsAdded=`) and per admission (`admitted own-EVA kerbal child=`, `admitted same-vessel board child=`, `admitted kerbal side-branch child=`):

- **Own EVA crew.** At an `EVA` branch point whose parent is the dequeued VESSEL recording, the kerbal child (an `EvaCrewName` recording, committed, not the live session's own, split at or after the rewind UT) is admitted although its pid differs (`EffectiveState.IsOwnEvaKerbalClosureChild`, a pure gate that names the failed condition).
- **Same-vessel Board.** A `Board` child that carries the pid of a VESSEL parent already in the closure is admitted even when the kerbal parent is the one dequeued, so the order in which the vessel and the kerbal leave the queue does not matter. A `Board` with a parent outside the closure still halts (mixed-parent).
- **Placed parts and cargo partners.** A kerbal in the closure pulls in the children of his kerbal side branches, found by parent id: `GroundPartPlaced` (a part he placed) and `InventoryTransfer` (a foreign vessel whose inventory he changed, flight recorder design section 4.12). Both count in `placedPartsAdded=`.
- **Stretch seeding.** A closure rooted anywhere but the slot origin (the merge-time root is the marker's `SupersedeTargetId`, the walked tip) is seeded with the own-vessel stretch walked backward from the root (`EffectiveState.CollectOwnVesselStretchBackward`): back across switch-continuation, own-EVA and same-vessel-Board points to the slot origin, stopping at a re-fly fork and before any recording whose sampled content starts before `marker.RewindPointUT` (a spanning recording belongs to `RecordingTreeSplitter`, which now also looks for it along the stretch; when it cannot cut the vessel's first piece, that piece becomes the root, section 6.12 step 3). Skipped for a legacy marker with no `RewindPointUT`.

A kerbal who goes EVA DURING the session is not a supersede source: his recording is the session's own and is not a committed closure member when the merge runs.

Consumed by physical-visibility subsystems:

- **Ghost playback engine** (`GhostPlaybackEngine.UpdatePlayback`) — per-frame filter with a `sessionSuppressed=<n>` counter in the frame summary log; destroys leftover ghost visuals on session entry.
- **Ghost chain walker** (`GhostChainWalker`) — suppressed recordings do not claim chain tips. Aggregated skip log.
- **Ghost map presence** (`GhostMapPresence`) — create-entry-points gate + per-tick prune of suppressed presence.
- **Watch mode** (`WatchModeController`) — refuses entry on suppressed anchor; exits on session-start if the current anchor is suppressed.

Subsystems that read ERS / ELS directly and do NOT apply the session-suppressed filter:

- Ledger recalculation (`LedgerOrchestrator`) reads ELS directly via `EffectiveState.ComputeELS()`.
- Career-state UI (Contracts / Strategies / Facilities / Milestones tabs).
- Crew reservation manager (`CrewReservationManager`), with a narrow live-re-fly-crew carve-out (see §6.4).
- Contract / milestone / facility state derivation (KSP-owned, reconciled only through the post-tombstone recalc/patch path when reviewed recording-scoped ledger rows are retired).
- Timeline view.
- Unfinished Flights membership.
- RewindPoint reap logic.

Exactly one `[ReFlySession] Start` / `End` log line is emitted per transition via `SessionSuppressionState` (`Source/Parsek/SessionSuppressionState.cs`), which observes marker-identity changes and logs once per transition.

### 6.4 Kerbal dual-residence carve-out (during active session)

`CrewReservationManager.IsLiveReFlyCrew(pcm, marker)` exempts kerbals physically embodied in the live re-fly vessel from reservation lock. Without this carve-out, a kerbal whose ledger `KerbalAssignment`-to-Dead event is still in ELS (tombstone not yet written — that happens at merge) would be reservation-locked as dead, silently blocking EVA or crew transfer during the re-fly.

Other reservation effects (kerbals reserved to unrelated still-ghost recordings, stand-in generation for other unreserved slots) remain active.

**The crew of the mission's other ships (2026-12-28, todo REFLY-STRANDED-CREW-CAN-DIE).** Player rule: the ship you do not fly again comes back at the end of its recording with the crew it had, however long the Re-Fly takes and whatever the crew respawn setting. Until then no ship in the world carries these kerbals, and stock treats a kerbal who is Assigned without a ship as lost: Missing at the next save, Dead at the first load 2000 s later when respawn is off. So the scrub that takes the ships out of the save (`RewindInvoker.ScrubQuicksaveToSelectedSlotForReFly`) sets their crew Available in the same file (`FreeCrewOfRemovedVessels`: type Crew and Assigned only, never a kerbal a kept ship also carries). It is done in the file so that it holds from the flight's first save on (stock marks them under a second after the load). Their reservations keep them out of the crew lists, and a stand-in made for one of them stays, as after a plain Rewind. A disabled slot's ship, which the scrub does not know, leaves through `ClaimedVesselRemoval.Remove`, which takes the crew off first.

### 6.5 Multi-controllable split detection

Every joint-break, undock, and EVA event funnels through `SegmentBoundaryLogic.ClassifyJointBreakResult` and its siblings (an EVA is classified like any split for the recording DAG, then refused at RP authoring, below). `SegmentBoundaryLogic.IdentifyControllableChildren` (`SegmentBoundaryLogic.cs:235`) enumerates the post-split vessels and counts the ones that have a `ModuleCommand` part or are EVA kerbals. `SegmentBoundaryLogic.IsMultiControllableSplit(count)` is a one-line gate: `count >= 2`.

When the gate passes, `ParsekFlight.CreateSplitBranch` / `ProcessBreakupEvent` / the EVA handler invokes `RewindPointAuthor.Begin` with the new `BranchPoint`. `Begin` refuses an EVA BranchPoint first (`RewindPointAuthor.IsReFlySplitType`, one gate for every authoring path) and logs `Split type=EVA: no Rewind Point (Re-Fly is for vessel separations only) bp=<id>`; otherwise it takes the list of `ChildSlot`s (one per controllable child), and the list of controllable child PIDs. For BG-recorded splits that originate outside the focus vessel, `BackgroundRecorder` takes the same path with a cached PID payload.

### 6.6 Rewind Point capture

File: `Source/Parsek/RewindPointAuthor.cs`.

`Begin` runs synchronously (same frame as the split):

1. **Scene guard**: if `HighLogic.LoadedScene != GameScenes.FLIGHT`, abort with `[RewindSave] Warn: Aborted: scene=<loaded>`. Return null.
2. **Scenario guard**: verify `ParsekScenario.Instance` is live (using `ReferenceEquals` to bypass Unity's overloaded `== null` for test fixtures).
3. Generate `rpId = "rp_" + Guid.NewGuid().ToString("N")` and validate via `RecordingPaths.ValidateRecordingId`.
4. Build the RP stub with empty `PidSlotMap` / `RootPartPidMap`, `SessionProvisional = true`, `CreatingSessionId` set from the active marker if one is live.
5. Append the RP to `ParsekScenario.RewindPoints` and stamp `BranchPoint.RewindPointId = rpId`. This is the synchronous wiring — an `OnSave` triggered between `Begin` and the deferred coroutine will already see the in-progress RP.
6. Emit `[Rewind] Info: RewindPoint begin: rp=<id> bp=<bpId> slots=<N> controllablePids=<M> ut=<x>`.
7. Record the pending write on the scenario (`ParsekScenario.PendingRewindPointWrites`) and start the deferred coroutine (or, in tests, the `SyncRunForTesting` hook).

**Scene exit inside the deferred frame.** Stock destroys the scenario, and the coroutine with it, when a scene load is requested, so a split flushed by the scene-exit save (`OnSave` -> `SaveActiveTreeIfAny` -> `FlushPendingSplitsForSave`) or by the exit's own flush would never get its quicksave. `ParsekFlight.OnSceneChangeRequested` (an `onGameSceneLoadRequested` listener newer than `ScenarioRunner`'s, so it runs first) calls `RewindPointAuthor.CompletePendingWritesBeforeSceneExit` right after its pending-split flush and before the tree finalize: each unsettled pending write runs the deferred body now while the scene is FLIGHT (`[RewindSave] Info: Writing rp=<id> now: the scene is leaving before its deferred frame (<reason>)`) and rolls back otherwise. The write is never made from inside `OnSave`: a stock `GamePersistence.SaveGame` there would re-enter every scenario's `OnSave`. A coroutine that resumes after an early write finds it settled and does nothing. A write still pending at `ParsekScenario.OnDestroy` logs `[RewindSave] Warn: Deferred write never ran: rp=<id>` and is left for the load-time missing-quicksave sweep. The write is gated on a live active tree, so it covers the Space Center and Tracking Station exits and FLIGHT -> FLIGHT reloads. A main-menu exit finalizes the tree earlier, in the `HighLogic.LoadScene` prefix (auto-merge commits it there) or in the pre-transition merge dialog: `ParsekFlightMergeFlow.FinalizeTreeOnSceneChangeForCallback`, which both run, makes the same call right after its own pending-split flush, while the tree is still active. Every RP quicksave (this one and the deferred-frame one) is a side save: it runs inside `ParsekScenario.RunSideSaveKeepingSaveStamp`, so the `saveStamp` its nested `OnSave` writes never becomes the in-session canary's reference (design-load-restores-the-save.md 4.1).

`RunDeferred` / `ExecuteDeferredBody` (one-frame-deferred):

1. Skip a write the scene-exit path already settled. Re-check scene guard; if we left FLIGHT between `Begin` and the deferred frame, `RollbackBegin` removes the RP from the scenario and clears the BranchPoint back-reference.
2. Drop high warp if `CurrentRateIndex > 1`. Wrapped in a `finally` so a mid-save throw still restores the player's rate.
3. Populate `PidSlotMap` and `RootPartPidMap` by iterating ChildSlots. For each slot, resolve the expected `Vessel.persistentId` via the injected `RecordingResolver` (or `CommittedRecordings` fallback), look up the live vessel via `FlightGlobalsProvider.TryGetVesselSnapshot`, and record `{pid → slotIdx}` and `{rootPid → slotIdx}`. A slot with no live vessel is marked `Disabled = true` with `DisabledReason = "no-live-vessel"`.
4. Log `[Rewind] Info: RewindPoint slot capture: rp=<id> populated=<p>/<total> disabled=<d>`.
5. If every slot failed, mark the RP `Corrupted = true` but continue with the save so the on-disk quicksave is still available for diagnostics.
6. Call `GamePersistence.SaveGame(tempName, saveFolder, SaveMode.OVERWRITE)` to `Parsek_TempRP_<rpId>.sfs` in the save root. KSP always writes to the save root per its own convention.
7. `FileIOUtils.SafeMove` the temp file to `<saveDir>/Parsek/RewindPoints/<rpId>.sfs` (atomic tmp + rename). `RecordingPaths.EnsureRewindPointsDirectory` creates the directory on demand. Since the recorder format step (PR #2976, 1.0.5; `docs/dev/design-recorder-format-step.md` 8.6, owner ruling R7) a new point is stored gzip-compressed as `<rpId>.sfs.gz`, about a tenth of the size; a point written before the update stays a plain `.sfs` and keeps working.
8. Log `[RewindSave] Info: Wrote rp=<id> path=<relPath> bytes=<N> ms=<t>`. On any failure in steps 6-7, call `RollbackBegin` so a partial-write never leaves a half-registered RP.
9. Restore warp rate in the `finally`; log `[RewindSave] Info: Warp restored to <rate> for rp=<id>` or `[RewindSave] Warn: Warp restore to <rate> failed for rp=<id>: <reason>`.

Failure modes: disk full, permissions, save exception, scene transition between `Begin` and deferred frame. All paths either roll back cleanly or keep a Corrupted RP for diagnostics; the split itself proceeds normally either way.

### 6.7 Between split and merge

The recorder keeps recording normally: the focused vessel is actively sampled, unfocused controllable siblings are BG-recorded. All have `MergeState = NotCommitted`.

On session merge (the NON-re-fly merge that commits the tree that just ran):

- Children of a BranchPoint with a Rewind Point whose slot qualifies (section 6.21, Site A; a crashed focus slot too) -> `CommittedProvisional`: they are Unfinished Flights.
- Every other recording, the focused vessel's included -> `Immutable`.
- Session-provisional RPs promote to persistent during `TagRpsForReap` when their `CreatingSessionId` matches the merging session — but for tree merges outside an active re-fly session, `CreatingSessionId` is null on the RPs written during flight, so the session promote path doesn't apply. `LoadTimeSweep` retains those normal staging RPs during the scene load that presents the merge dialog; `TreeCommitService.CommitTree` promotes the accepted tree's normal staging RPs to persistent. Nested/session-created RPs with a dead `CreatingSessionId` are the ones purged. Unfinished Flights membership recomputes.

Note: the distinction between "session merge of a normal flight" and "session merge of a re-fly session" is driven by whether `ActiveReFlySessionMarker` is non-null. Only re-fly merges go through `MergeJournalOrchestrator.RunMerge`.

### 6.8 Invoking a Rewind Point

File: `Source/Parsek/RewindInvoker.cs`.

**Precondition gate** (`CanInvoke`, `RewindInvoker.cs:63`). Each check emits a reason string on failure (the list grew past the original five):

1. Scene is `FLIGHT` / `SPACECENTER` / `TRACKSTATION` (not a transition).
2. `RewindInvokeContext.Pending` is false (no in-flight invocation).
3. RP is not `Corrupted`.
4. Quicksave file exists on disk at the expected path (`ResolveAbsoluteQuicksavePath`).
5. No active re-fly session (`ParsekScenario.Instance.ActiveReFlySessionMarker == null`).
6. Deep-parse precondition passes: the quicksave is loaded as a ConfigNode and every `PART` node's `name` must resolve via `PartLoader.getPartInfoByName`. Cached per RP via `PreconditionCache` until the scene unloads: a pass or a missing-parts refusal while the stored file is unchanged (path, length, write time; checked every 60 seconds), a file that could not be read for 60 seconds. Missing parts refuse the invoke without marking the RP (7.29).
7. (Section 2.12 Rule 1.) The selected slot's retire set holds no sealing row (`SupersedeCommit.RetireSetHoldsSealingRow`). Unfinished Flights already hides such a slot; the re-check catches a ledger that changed after the row was drawn. Reason `recordingAction:<Type>:<ActionId>` in the log and the command seam; the player reads `This flight earned something after the separation, so it stays as flown.` (`UnfinishedFlightClassifier.PlayerReason`).
8. (Section 1.8, owner rulings 2026-11-30, as built.) No later committed mission used the selected slot's vessel, no kerbal who was aboard it has flown since, and no supply route delivers to it (`SlotInteractionSeal.IsSlotSealed`). Checked after precondition 7. Player reason "A later mission used this vessel - its flight is sealed", "Jebediah Kerman has flown again since - this flight is sealed" or "A supply route delivers to this vessel - delete the route to re-fly it"; logged `reason=claimedByCommittedFlight` / `crewFlewAgain` / `routeDeliversToVessel`.
9. No camera drone exists (a far watch or a Mission Rewatch is running). Reason `CameraDroneIdentity.BlockedHoverText`.
10. (Owner ruling 2026-09-23.) The Rewind Point is not in the player's future. Reason "This separation is in your future - Re-Fly opens once the clock reaches it".
11. (Owner ruling 2026-12-18.) The Rewind Point is not from before the latest reinstall of Parsek (`RewindLauncher.IsBeforeLatestReinstall`). Reason "Parsek was removed and reinstalled after this point, so you can't go back to before the reinstall".
12. (Owner ruling Q17, narrowed 2026-12-27.) The Re-Fly would not change the part of the flight a supply route uses, launch to its last undock (`SlotChangesRouteSource`). Reason "A supply route is built from this flight - delete the route to re-fly it".

The numbers are names, not the order. `EvaluateCanInvoke` asks 9, 1, 2, 3, 10, 11, 4, 5, 12, 7, 8, 6, and the first refusal wins.

**Confirmation dialog** (`ShowDialog`, `RewindInvoker.cs:138`). A `PopupDialog.SpawnPopupDialog` with a MultiOptionDialog. Title `Confirm: Re-Fly`, dialog id `ParsekRewindInvoke`. The message says the date it is now (owner, 2026-12-29), asks "Fly this again?", names the date the clock goes back to (just after the separation) and the ship the player takes control of (`ComposeReFlyQuestion`). Then the advisory (`ComposeReFlyAdvisoryBody`) says, in this order:

- The world goes back to the rewind point. The science, tech tree, funds, reputation, facility upgrades, milestones and contracts are carried forward (`PatchedCareerFacetsSummary`). This flight earned nothing after its separation, so a merge takes nothing back. Contract waypoint progress and deployed science gathered since then go back with the clock. Kerbal experience and resource surveys are not named: the ledger puts the first back at the merge or the discard and the second when the clock reaches it.
- Which other craft of the same separation are put away and replayed as ghosts, by name ("an unnamed ship" for one without a name, never a slot number).
- That ships used or recovered later show as ghosts until then, and that what they earned stays (section 2.12 Rule 3).
- That the player's other ships, stations, asteroids, comets and planted flags stay.

Buttons: `Fly` (fires `StartInvoke`), `Cancel` (logs and dismisses).

**A crashed flight that still waits (2027-01-01, todo REFLY-STARTED-WHILE-A-CRASHED-FLIGHT-WAITS).** Game rule (recorder design 5.4, rule 11): starting a Re-Fly is going on with something else, so a crashed flight that waits undecided is saved to the timeline first, with the one saved message, and the Re-Fly flies in the mission of its separation. `StartInvoke` does it past its gate (a refused Re-Fly settles nothing) and before the game before the Re-Fly is written and the bundle captured, so both hold the flight as saved: `SettleWaitingFlight`, the save of a Switch To (`ParsekFlight.SaveWaitingFlightForReFly`), then the slot's own backstop for what that declines (`TreeCommitService.KeepFlightWaitingInSlot`: committed, or parked in the side slot while a merge journal is live). Left in the slot, the rewind point's load would keep it over the point's own tree (#290d) and the Re-Fly would record in the crashed mission. The saved flight can close the separation (it used the ship, or flew one of its kerbals again), so the gate is asked a second time. A Retry settles another ship's waiting flight the same way; its own attempt has left the slot by then (section 6.14). Log: `[Rewind] Re-Fly start: the finished flight that waited is settled first tree=... savedInFlight=... onTimeline=... parked=... stillWaiting=...`.

**Pre-load phase** (`StartInvoke`, `RewindInvoker.cs:206`). All synchronous, no yield:

1. Generate `sessionId = "sess_" + Guid.NewGuid().ToString("N")`.
2. `ReconciliationBundle.Capture()` snapshots every in-memory state that must survive the KSP scene reload: committed recordings, committed trees, ledger actions, ledger tombstones, scenario lists (RPs, supersedes, marker, journal), crew reservations, group hierarchy, milestone store, ResourcesApplied flags. Any exception aborts with `[Rewind] Error` and a user toast.
3. `CopyQuicksaveToSaveRoot` copies `saves/<save>/Parsek/RewindPoints/<rpId>.sfs` (expanding a compressed `<rpId>.sfs.gz`; a damaged file refuses the Re-Fly with one screen message) to `saves/<save>/Parsek_Rewind_<sessionId>.sfs` (root). Required because `GamePersistence.LoadGame` does not support subdirectory paths. The copy is then scrubbed (`ScrubQuicksaveToSelectedSlotForReFly`): the split's other ships are removed, the selected one becomes the active vessel, and a kept ship whose stored orbit stock cannot use is repaired (the paragraph after this list).
4. Store the session id, bundle, RP, selected slot, temp path, and slot metadata in the static `RewindInvokeContext`. This is the only state that survives the scene reload.
5. `HighLogic.CurrentGame = GamePersistence.LoadGame(tempLoadName, HighLogic.SaveFolder, true, false)` + `HighLogic.LoadScene(GameScenes.FLIGHT)`. From here, Unity tears down the current scenario; only the static context survives.

Any failure between steps 2 and 5 triggers `TryRestoreBundle` + `HandleQuicksaveMissing` (clears filename + marks Corrupted if the file really is missing) + toast + context clear.

**A ship stored with no usable orbit (todo REFLY-PAD-SPLIT-NAN-ORBIT, 2026-12-27; `RewindPointOrbitRepair`).** A part released while its ship is still packed on the pad gets no velocity from stock, so the rewind point stores it FLYING with a conic through the body's centre (`SMA = NaN`, or half the radius when the eccentricity rounds below 1), and stock removes it on load or lets it fly west at the ground's speed. The scrub stores it LANDED at its own latitude, longitude and altitude, with stock's `skipGroundPositioning` flags set and the orbit of the standing ship, when a ship of the same rewind point stands on the ground within 0.1 degrees of it. It is not given a computed orbit: a loaded FLYING ship stays packed for at least 25 frames and falls along its orbit into the pad for that time, while a LANDED one is held where it is and stock reads the ground contact again at the unpack. A landed or splashed ship is never touched (its orbit is not read), nor is a ship that is not beside a standing ship of the split. If the selected ship has a non-finite orbit and no such neighbour, the Re-Fly is refused here, before the load. The stored rewind point is never rewritten, so every Re-Fly and every older save gets the same repair.

**Post-load phase** (`ConsumePostLoad`, `RewindInvoker.cs:335`). Called by `ParsekScenario.OnLoad` exactly once per invocation. All synchronous:

1. `ReconciliationBundle.Restore(bundle)` re-applies the pre-load in-memory state over the quicksave-loaded state. The quicksave's `RecordingStore`, `Ledger.Actions`, scenario lists, crew reservations, etc. are discarded; the bundle's are restored. `Planetarium.UT` remains at the quicksave's UT (that's the whole point).
2. `PostLoadStripper.Strip(rp, selectedSlotIndex)` strips the non-selected siblings (§6.9).
3. `FlightGlobals.SetActiveVessel(selectedVessel)`.
4. `AtomicMarkerWrite(rp, selected, stripResult, sessionId)` — the critical section (§6.10).
5. `LedgerOrchestrator.RecalculateAndPatch()` - non-fatal; a throw logs Warn but does not fail the invocation. The walk horizon is `double.MaxValue`, so the session shows the committed career; under section 2.12 Rule 3 the contract deadline clock passed to `ContractsModule.PrePass` is the current UT, not the horizon (`RecalculateAndPatch(double.MaxValue, deadlineClockUT: <live UT>)`), so a deadline still ahead of the session does not read as expired. A contract the walk ends with active but accepts only after the session's clock is kept out of stock's active list until the clock reaches its accept (Rule 3).
6. `finally`: delete the root-level temp quicksave and clear `RewindInvokeContext`.

The code also runs a step between the strip and the marker write that this list predates ("Step 3b"). It used to be `RetireResurrectedVesselRecoveryRows`, which tombstoned the recovery rows of any vessel the rewind point brings back that the committed timeline recovered later, outside any merge, with the drawdown guard bypassed, and the tombstones outlived a Discard. Section 2.12 Rule 3 replaced it with `HoldResurrectedVesselsWithCommittedFuture`: such a vessel goes to the claimed-vessel hold (section 6.9 step 5), its recovery rows stay, and the invoke writes no tombstone.

**The spawn-state reconcile settles the session tree too (2026-12-27, todo REFLY-MERGE-LOSES-A-SHIP).** The strip removes vessels that earlier flights put back in the world, so every recording whose spawn claim (`VesselSpawned` + `SpawnedVesselPersistentId`) names a stripped vessel is reset to spawn again (`RewindInvoker.ReconcilePostStripSpawnState`). Since the load, each recording of the session's tree exists twice: the committed row (the bundle restore put it back) and the loaded session tree's own instance, a clone with the stamp of the moment it was spliced in. The merge replaces the row with the tree's instance, so the reconcile runs over both with the same survivors (`CollectSessionTreeCopies`: the pending tree, and the active tree when the flight scene took it first). The rule holds for the whole session: whoever releases a committed row's claim because the vessel is gone also releases the copy (`VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies`, called by the invoke hold and by the chain ghosting). A claim on a vessel that survived is kept on both, or the ship would be doubled.

**Restored-world reconcile (owner ruling 2026-12-10, todo REWIND-LOSES-HISTORY-FLOWN-AFTER-SAVE; Phase 1, bring back).** The rewind point's quicksave is written once, at its split, so a mission the player flew later in real time but at an earlier game time is committed history that quicksave does not hold. After the strip, the spawn-state reconcile, the marker write and the resurrected-vessel hold, the post-load runs `ParsekScenario.ReconcileRestoredWorldAtReFlyStart`: it reads what the quicksave knew (its vessels by pid and launch guid, and the recording ids and chains of the quicksave's own Parsek scenario node, parked at OnLoad) and brings back the committed history it lacks, as a plain rewind does (flight-recorder design 4.12, the paragraph after the strip scope's keep set; code `Rewind/RewindSpawnScope.Materialize.cs`): an ended spawnable recording returns through its end spawn, one still under way replays from the landing point, flags come back through the flag catch-up, and a recording whose launch is in the save, whose chain the save knew, or that a recovery, termination or destruction ended is left alone. The session's own tree is exempt (the session owns it) until the session ends (section 6.15, "The mission's other ships keep replaying"). The Discard Re-fly load runs the same reconcile over the rewind point's world (section 6.14). An F9 quickload and a Load-menu load never run it: they restore the save as it was (owner ruling 2026-12-10). Removing a vessel of the restored save that committed history says left before the landing is not built (Phase 2): such a vessel is logged and kept.

### 6.9 Post-load strip (authoritative matching)

File: `Source/Parsek/PostLoadStripper.cs`.

For each live `Vessel` in the enumeration:

1. **Ghost ProtoVessel guard**: if `GhostMapPresence.IsGhostMapVessel(pid)`, skip. Do not strip — it is a Parsek-spawned map presence. Increment `GhostsGuarded`.
2. **Primary match** via `RewindPoint.PidSlotMap`: if `pid` is in the map, record the match with the slot index.
3. **Fallback match** via `RewindPoint.RootPartPidMap` using the vessel's root-part `Part.persistentId`: if primary miss but rootPart is present and the map has a matching entry, record the match and increment `FallbackMatches`; log `[Rewind] Warn: Fallback match via root-part v=<pid> rootPart=<rootPid> slotIdx=<idx>`.
4. **No match**: `LeftAlone`++. Log `[Rewind] Verbose: Strip leaveAlone: unrelated v=<pid> name=<name>`.
5. **Used by the committed future** (section 2.12 Rule 3): an unmatched vessel that a committed recording of the same launch (`VesselLaunchIdentity`) flies, changes or recovers after the rewind UT is not left alone: it goes to the claimed-vessel hold (`VesselGhoster`, drawn by `ParsekFlight.UpdateClaimedVesselHoldGhosts` in its rewind-save shape until its first committed recording starts, which then plays it). Its committed rows stay, a later recovery's included. Log `[Rewind] Info: Strip heldForCommittedFuture v=<pid> rec=<id> firstUT=<ut>`. This replaces Step 3b (section 6.8). A vessel with no committed recording after the rewind UT stays live. Implemented in `RewindInvoker.HoldResurrectedVesselsWithCommittedFuture`, which runs after the post-strip spawn reconcile (pure decision `ReFlyInvokeHold.Classify`, POSITIVE launch identity: pid and both launch guids known and equal, or, for a recovery or termination alone, a ship Parsek put back found by the link row of its spawn; the re-flown and stripped vessels excluded). It reads the effective recordings and ledger (2026-12-31, `ClassifyInvokeSurvivors`): a flight an earlier Re-Fly replaced, or a recovery it undid, holds nothing. It feeds `ParsekFlight.HoldReFlyInvokeVessels`. A recording that flies the vessel after the rewind UT claims it at its start (or at the rewind UT when it is already playing), and its end-spawn stamp on the despawned pid is released so it brings the vessel back at its end; a recovery claims it at the earliest post-rewind recovery row. A vessel a committed recording changes (a dock, a board, a part transfer) is a ghost-chain claim and stays with the chain feed. The per-vessel line also carries `evidence=<recovery|flies> sess=<s>`, followed by one summary `Resurrected vessel hold: survivors=<n> held=<m> notLive=<k> alreadyHeld=<a> matchedWithoutFuture=<j> cutoffUT=<ut>`.

After enumeration: walk the matches. The vessel matching the selected slot is kept as `SelectedVessel`; all other matches are stripped via `Vessel.Die()`. If multiple vessels match the selected slot (shouldn't happen in practice), the first is kept and the rest are stripped with a `[Rewind] Warn: Multiple vessels match selectedSlot=<n>`.

Final log: `[Rewind] Info: Strip stripped=[<indices>] selected=<idx> ghostsGuarded=<N> leftAlone=<M> fallbackMatches=<f>`.

If the stripper returns `SelectedPid == 0u` (selected vessel not present on reload), `ConsumePostLoad` toasts an error and aborts — the quicksave is stale relative to the RP's expectations.

**One failure exit (todo REWIND-FAILURE-LEFTOVERS, 2026-12-22).** Every failure after the load (the bundle restore threw, the flight never became ready, no strip, an unusable strip result, a failed marker write, a throw) goes through `RewindInvoker.FailAfterLoad`: one screen message, an Error log line, and, when the player stays in the loaded world, the career recalculation a started Re-Fly runs, because that world holds the rewind point's older career and the game saves it soon after. The wait for the selected vessel gives up only when both 300 frames and 10 s have passed. A failed Re-Fly applies no vessel holds. Then the game goes back to the click (todo REFLY-FAILED-KEEPS-THE-OLD-WORLD, 2026-12-27): `StartInvoke` saves the running game to a file of its own in the save root before it loads the point (`ReFlyReturnSave`, `Parsek_Rewind_<session>_return.sfs`), because the flight's first save writes the point's world to persistent.sfs before the failure is known. `RewindInvoker.ReturnToGameBeforeReFly` writes that file over persistent.sfs and leaves for the Space Center the way stock's quit without saving does (`ParsekFlight.LoadSpaceCenterFollowingTheSave`): the failed flight is dropped, not committed, the load is a Cold save-file load, and one message says so. Nothing is recalculated in the dropped world unless the file cannot be put back. A flight under way at the click is committed at the Space Center, as after any load of such a save there. A failure inside `OnLoad` waits for the flight first. The file is deleted when the Re-Fly does not start or has been put back; one a crash leaves goes with the cold-load sweep. **A Restart that fails goes back to the same game (2026-12-31).** Its own running game is the cancelled attempt's, which is no game to go back to, so once a Re-Fly has started its file moves to `Parsek/ReFlyReturn/<session>.sfs` (`KeepForRestart`), out of the Load list, still a referrer for the recording files, and stays there while that session flies. `RevertInterceptor.RetryHandler` takes it back into the save root (`TakeBackForRestart`), and a Restart that fails after its load, or is refused before it (the session is over by then), puts it back like any failed Re-Fly; one that starts keeps it again under its own session. `LoadTimeSweep` deletes it at the first load without that session, or at one outside flight (`SweepKept`): a game quit during a Re-Fly comes back at the Space Center with the session alive, and what the player buys there is not in the kept game. The player loses the attempt they had just cancelled and nothing else. A session begun by an older build or resumed through the Space Center, or an F9 to a quicksave of an earlier attempt, has no such file, and its Restart falls under the next sentence. Without the file (KSP could not write it) the older exit stands: when the Re-Fly leaves a flight with no live active vessel, the wait's coroutine takes the player to the Space Center (`RewindInvoker.LeaveFlightWithoutShip`, todo REFLY-FAILED-LEAVES-A-SHIPLESS-FLIGHT, 2026-12-27): it drops the parked copy of the mission the load restored for a resume, when all its recordings are committed (outside flight it would be committed again), queues one message for the Space Center, saves and loads that scene. With a ship in the flight the player stays and the pause menu works. From the marker write on the session is live, so each later step runs through `RunStepOfLiveSession`: a throw is logged, the next step runs, and nothing says the rewind failed. The recorder's wait for the marker (`ParsekFlight.WaitForRewindInvokeContext`) has the same limit as the wait for the vessel.

### 6.10 Atomic provisional + marker write

File: `RewindInvoker.cs:463` (`AtomicMarkerWrite`).

The critical section. Runs synchronously; throws MUST leave global state untouched. NO yield, NO await, NO deferred save.

1. `CheckpointHookForTesting("CheckpointA:BeforeProvisional")`.
2. Build the provisional Recording (`BuildProvisionalRecording`, `RewindInvoker.cs:527`): fresh `RecordingId = "rec_" + Guid.NewGuid().ToString("N")`, `MergeState = NotCommitted`, `CreatingSessionId = sessionId`, `SupersedeTargetId = selected.OriginChildRecordingId`, `ProvisionalForRpId = rp.RewindPointId`, `ParentBranchPointId` cloned from the origin child (or the RP's BranchPoint as fallback), `TreeId` cloned from the origin child, `VesselPersistentId = stripResult.SelectedPid`, `VesselName = stripResult.SelectedVessel.vesselName`.
3. `RecordingStore.AddProvisional(provisional)`.
4. `CheckpointHookForTesting("CheckpointA:AfterProvisional")`.
5. Build the `ReFlySessionMarker` from the provisional, selected slot, and RP.
6. `CheckpointHookForTesting("CheckpointB:BeforeMarker")`.
7. `scenario.ActiveReFlySessionMarker = marker; scenario.BumpSupersedeStateVersion();`
8. `CheckpointHookForTesting("CheckpointB:AfterMarker")`.
9. Log `[ReFlySession] Info: Started sess=<sid> rp=<id> slot=<idx> provisional=<rid> origin=<oid> tree=<tid>`.

A `catch` around steps 5–8 rolls back both: removes the provisional via `RecordingStore.RemoveCommittedInternal(provisional)` and sets `ActiveReFlySessionMarker = null`. Both are idempotent. Rollback is the reason `try/catch` wraps those steps rather than wrapping the whole method — a mid-provisional throw doesn't leave a half-marker behind either.

KSP's `ScenarioModule.OnSave` cannot preempt this synchronous block. The `CheckpointHookForTesting` is the only observer that can see between checkpoints — tests use it to verify no save boundary is crossed.

### 6.11 Within a re-fly session

Ghost playback engine, chain walker, map presence, watch mode enumerate `ERS \ SessionSuppressedSubtree(marker)`. Career subsystems read ERS / ELS directly.

Nested multi-controllable splits during the session create additional session-provisional RPs with `CreatingSessionId = activeSession.SessionId`. On session merge, all promote; on discard, all purge (load-time sweep spare-set logic, §6.16). Only the provisional itself carries the session's `CreatingSessionId` (`RewindInvoker.BuildProvisionalRecording`); child recordings born in the session's splits do NOT (an earlier version of this paragraph said they did). They are the attempt's through topology instead: `MergeDialog.CollectReFlyAttemptOwnedRecordingIds` and `EffectiveState.CollectActiveSessionOwnedRecordingIds` walk forward from the provisional.

**Switching during a session (section 2.12 Rule 3, owner ruling 2026-10-19).** While a marker is live the player can fly only the re-flown vessel and its own crew on EVA. Before the block, the two stock paths gave different results: `[` / `]` attached the vessel switched to under a `Launch` branch point of the session's tree (attempt-owned, dropped on Discard), while a map Switch-To created a parentless segment (not attempt-owned, so its rows survived a Discard). A map Switch-To to an unloaded vessel opened the pre-switch Merge / Discard dialog, which takes no Re-Fly input (`DecidePreSwitchDialogAction`) and whose Merge runs an ordinary `CommitTreeFlight` on the live Re-Fly tree: no supersede rows, no tombstones, the marker left set. Gains earned on a vessel switched to also survived the merge without sealing the slot, so a second Re-Fly could switch over and earn them again. The rule, as built in `ReFlySwitchGate` (one pure `Decide(markerLive, targetPid, allowedPids, path)`):

- **Allowed targets:** the vessel whose live recording continues the re-flown vessel's own walked stretch (section 1.6, `EffectiveState.WalkSlotVessel` started at the provisional), and kerbals on EVA from it. A vessel the session split off by a separation is NOT an allowed target; it is background-recorded, its split keeps a session rewind point, and it can be re-flown after the merge. As built, `ReFlySwitchGate.ComputeAllowedPids` walks the session tree forward from the provisional on every switch attempt, so the set grows as the session goes EVA: chain segments, switch-continuation and dock children, the same-pid continuation across an EVA / undock / joint break / breakup, the EVA kerbal stepping out of the vessel, and a board back into it. An unresolvable session tree refuses fail-closed.
- **Refused paths:** a switch to a target outside the allowed set from any player-input entry point: the `[` / `]` switch keys, the map context menu Switch-To and focus Fly (`MapContextMenuOptions.FocusObject.OnSelect`, where the Re-Fly refusal comes before `DecidePreSwitchDialogAction`), Tracking Station Fly, the KSC marker Fly, the Jump button of the stock alarm dialog (`AlarmClockMessageDialog.OnJump`, which calls `SetActiveVessel` in FLIGHT and saves + `StartAndFocusVessel` elsewhere; GC-13), the "Switch to Target" button of the mod Kerbal Engineer Redux, a click on another ship with the mod Easy Vessel Switch, the Go button of the mod Haystack Continued, and the "Jump to Ship" button of the mod Kerbal Alarm Clock. The block sits at those entry points, not inside `FlightGlobals.SetActiveVessel`, so the active-vessel changes stock makes inside an EVA, a board, a dock or an undock are not switches and stay allowed; what such an event does to the slot is the existing contract (section 4.9: an undock or a foreign board seals). As built: `MapFocusObjectOnSelectPatch.Prefix`, `GhostTrackingFlyPatch.Prefix` (mirrored silently by `SwitchIntentTrackingStationFlyPatch` so no intent is armed), `KscVesselMarkerFlyPatch.Prefix`, `AlarmJumpSwitchPatch.Prefix` (path `alarmJump`; in FLIGHT it runs the same gates as the map Switch-To through `MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch`, and `AlarmJumpButtonMarkPatch` hides the Jump button for a refused alarm), `KerbalEngineerSwitchPatch.Prefix` (path `kerbalEngineer`, the same gates, read from the mod's stored request at the start of its `Update`), `EasyVesselSwitchClickPatch` (path `easyVesselSwitch`, the gates of the vessel cycle in place of the mod's own switch call), `HaystackGo` (path `haystack`: in FLIGHT the same gates, at the Space Center those of the alarm Jump, in the Tracking Station stock's own Fly; the mod's Terminate is refused by the same test, `HaystackTerminate`), `KerbalAlarmClockSwitchPatch.Prefix` in FLIGHT and `KerbalAlarmClockJumpPatch.Prefix` elsewhere (path `kerbalAlarmClock`), and `VesselCycleReFlySwitchPatch` on stock `VesselSwitching.Update` (decompiled: the only reader of `FOCUS_PREV_VESSEL` / `FOCUS_NEXT_VESSEL`), which drops refused candidates from stock's own candidate list and still switches to an allowed one (it also drops ghost map markers on every press, in or out of a Re-Fly, GC-4). The automation verb `SimulateStockSwitchClick` answers `REJECTED refly-switch-refused:<reason>`.
- **Feedback:** none beyond the refusal and its log line (`[ReFlySession] Info: Switch refused sess=<s> path=<p> target=<pid> reason=<r>`). Where the refused control is a stock control with its own disabled state (the map context menu entry, the Tracking Station Fly button), the stock-control annotation rule applies: the control is greyed with the reason on its stock tooltip, from the same predicate the refusal reads. As built (owner, 2026-12-29, plan item 22): during a Re-Fly, Switch To in the map's menu is greyed for every ship you may not switch to, and its hover says "Not available during a Re-Fly"; the re-flown ship and its own crew on EVA stay live. The entry of an unowned object (an asteroid) stays live too, because it opens the Tracking Station and switches nothing. The same goes for the Tracking Station's Fly and the Space Center marker's Fly. A Re-Fly is not normally met there, because leaving the flight ends it with the Merge / Discard question; it is after the game was closed or crashed in the middle of one, when stock's own flight autosave (`FlightAutoSave`, start scene Space Center) is loaded with the session's marker and `LoadTimeSweep` keeps a valid one. The marks (`MapFocusObjectReFlyMarkPatch` on `FocusObject.OnCheckEnabled`, `ClaimedVesselDisposalPatches` for the two Fly buttons) read `ReFlySwitchGate.GreyReason`, which asks the refusal's own `IsRefused` with the same path token.

**Award tagging during a session (section 2.12 Rule 3).** A row is tagged to the recording of the vessel whose event caused it: the vessel a contract parameter, a science subject, a recovery or a destruction names. Only an event that names no vessel goes to the live recording. As built (`ReFlyAwardTagging.ResolveByCause` / `TryResolveCauseTag`, reason `cause-vessel`, an `InfoRateLimited` `outcome=tagged-by-cause` line when the tag differs from the live one): a science subject is filed under the vessel that transmitted or recovered it (`GameStateRecorder.CaptureScienceSubject`), a lab payout under the lab's vessel (`OnScienceLabCredited`), and any event raised inside a vessel recovery, plus the strategy conversion that follows it, under the recovered vessel (`RecoveryDispatchScope.CurrentPersistentId` in `Emit`). The vessel resolves to its session recording through the active recording, then the tree's background map, then an open line end of that pid; the origin still substitutes to the provisional. Stock contracts and contract parameters carry no vessel (parameters read the active vessel), and stock destruction and crew-death events carry a crew member, not a vessel, so those rows keep the live tag (the re-flown vessel, since switching is blocked); kerbal death rows are built per recording from crew end states at commit and were already filed by cause. An empty live tag still falls back to the provisional (`unbound-empty-tag`). With switching blocked, the remaining background vessels in a session are the ones the session split off and the unrelated live vessels; filing by cause keeps each one's rows on its own recording.

### 6.12 Merging a re-fly session (staged commit, journaled)

File: `Source/Parsek/Rewind/MergeJournalOrchestrator.cs`.

Triggered by `MergeDialog.MergeCommit` when `ActiveReFlySessionMarker` is non-null. The dialog's button reads `Merge & Seal` when the outcome closes the slot (section 4.9). Otherwise the dialog shows `Commit (don't seal)`, which keeps the slot open, and `Merge & Seal`, which closes it (`MergeDialog.DialogText.cs`). The 14-step design-spec merge is consolidated into eleven phase transitions:

0. **Dominance check, before the tree commits** (section 2.12 Rules 2 and 5; `ReFlyMergeDominance.EvaluateForMerge`, the row build `LedgerOrchestrator.BuildTreeCommitRowsPreview`, the cloned walk `RecalculationEngine.WalkBalancesOnClones`). It runs in `MergeDialog` when the merge dialog opens and again on the Merge click, BEFORE `MergeDialog.MergeCommit` calls `CommitPendingTree`, because the attempt's rows are filed at tree commit (`NotifyLedgerTreeCommitted`), before any journal step; it reads them from the pure row-build step section 2.12 Rule 5 splits out of `FileRecordingCommitRows`. It computes the merge closure and the retire set the Supersede and Tombstone steps will write, picks the loss-swap variant (A, or B when A would lower reputation at some UT), and evaluates Invariant LS on cloned resource modules over `L` (ELS without the attempt's rows) and the chosen `L'`. It also refuses when the retire set holds a sealing row (Rule 1 re-checked at the last moment). Nothing live is touched and nothing is written, so a refusal needs no rollback. On refuse the merge is not offered: the existing merge dialog says why in its body and keeps Discard (and Retry where stock offers it); a refusal at the click (the state changed after the dialog opened) commits nothing and shows the dialog again with Discard only. The check is a no-op outside a session and while a merge journal is already running (the journal carries its variant). `MergeCommit` hands the chosen variant to `RunMerge`, which stores it on the journal at `Begin` so a crash-recovered Tombstone step writes the same set (`MergeJournal.LossSwapVariant`, a new optional value, absent = A). Log `[LedgerSwap] Info: Merge dominance check ...` and `[LedgerSwap] Info: Loss swap ...` (section 12.6).
1. **Journal write, phase = `Begin`**. `scenario.ActiveMergeJournal` assigned. Log `[MergeJournal] Info: sess=<sid> phase=Begin lossSwapVariant=<A|B>`.
2. **Tree merge, then the Begin save**. `MigrateActiveReFlyForkIntoCommittedTree` folds an in-place-continuation re-fly fork into the committed tree (a no-op when there is no such fork), then `DurableSave("begin", persistSynchronously: true)` writes the journal with the committed attempt and the migrated fork, and the phase advances to `TreeMerge`. The forward-completion path (`CompleteFromPostDurable`) begins at `Begin`, resumed as `TreeMerge`. Idempotent on re-run.
3. **Origin split at rewind UT** (`AdvancePhase → Split`). When the closure-root recording's lifetime strictly spans `marker.RewindPointUT`, `RecordingTreeSplitter.SplitOriginAtRewindUT(marker, scenario)` cuts it into HEAD (kept visible, pre-rewind half) + TIP (the tail from the cut onward that the fork will supersede; its `StartUT` can sit a fraction of a second BEFORE the rewind UT - RW-7 measured a TIP from 185786.41 with the rewind at 185786.49 - so nothing may assume a TIP row or sample is dated at or after the rewind point), and rewrites `marker.SupersedeTargetId = TIP.RecordingId` so the supersede write-set in step 4 retires TIP instead of the spanning origin. The splitter owns its own deep-clone snapshot + ChainIndex map + incremental retag ledger and rolls back transactionally on exception. A dedicated `DurableSave("split", persistSynchronously: true)` barrier sits between this step and step 4, isolating the in-memory split from the post-Begin forward-completion path. Idempotent on re-run: if TIP already exists (or the origin's lifetime does not span the rewind UT), the splitter exits via the existing-tip / not-yet-mutated arms without re-cutting. The cut never lands inside a time jump or a teleport (owner ruling Q18): when the rewind UT falls strictly inside one, the cut moves to its start, the last recorded point before it, so HEAD still ends at or before the rewind (`RecordingTreeSplitter.ResolveDiscontinuitySafeCutUT` over `RecordingDiscontinuities`, Info `[Splitter] Re-Fly cut moved out of <kind>[a,b]: ... rewindUT=<ut> cutUT=<ut>`); the windows are read over the vessel's chain neighbours, so a re-entry after the split resolves the same cut. Relative sections of any other recording anchored to the origin after the cut follow to TIP (a section straddling the cut stays on HEAD and is counted). Log `[Splitter] Info: Split origin <originId> at UT=<cutUT>: HEAD=[..] (kept, id unchanged), TIP=<tipId> [..] ...` (or the existing-tip / not-spanning short-circuit log).
   **A short first piece is kept (2026-12-29, todo REFLY-CUT-REFUSED-JUST-AFTER-THE-SEPARATION).** The rewind point is saved about half a second after the separation, so HEAD often holds one body-fixed sample, and the parent-anchored path draws from two. `RecordingOptimizer.SplitAtUT` then gives the short half a second sample at the cut, blended from the samples on both sides, inside a section and at its edge alike; when the section ends just after the cut with no sample left in it, from the first sample of the section that follows without a gap (2026-12-31, measured in lane SWL-4). Before, it refused the cut and the whole recording was superseded, so the replay missed the dropped ship's first half second. A half with no body-fixed sample at all keeps what it has, with nothing made up (2026-12-31): refusing that cut left the old flight whole beside the new one, so the ship showed twice, which is worse than a replay that misses less than a second. A cut past the last section (flat samples or a predicted coast) is made too. `SplitAtUT` now refuses only a recording that holds nothing before the cut, and changes nothing then.
   **When the piece to cut is the slot's first one and cannot be cut (2026-12-27, todo REFLY-FIRST-PIECE-STAYS).** A separated vessel that was flown on by a switch segment (or went on past its own EVA) is several recordings, and the closure root is the last one. A rewind point is written up to one coalesce window (0.5 s) after its separation, so the first piece starts just before the rewind UT: it is a spanning recording for the splitter, and the closure walk stops before it. When the split refuses the cut or has nothing to cut, `RecordingTreeSplitter.RerootWholeSupersedeAtSeparationPiece` moves `marker.SupersedeTargetId` to that first piece, the closure root a slot that was never flown on has, and every piece of the vessel after the separation is superseded. It does so when the piece (its chain head) starts at the rewind point's own branch point (`StartsAtRewindPointSeparation`), or when nothing in it lies before the cut: a piece with older history, the tree-branching parent of section 4.8, is never replaced whole. Such a piece is cut, its history stays and the rest is replaced. The finisher's whole-recording stage (below) applies the first rule; it runs only when the split has thrown twice, and is the one case left where a piece with older history stays whole. A split that succeeds is unchanged: the fraction of a second before the rewind UT stays as HEAD.
4. **Supersede relations** (`AdvancePhase → Supersede`). `SupersedeCommit.AppendRelations` computes the forward-only merge-guarded subtree closure via `EffectiveState.ComputeSessionSuppressedSubtree(marker)`, appends one `RecordingSupersedeRelation { old=subtreeId, new=provisional.Id, UT, CreatedRealTime }` per subtree id. Idempotent — a pre-existing relation with the same old/new pair is skipped with a Verbose log. Log `[Supersede] Info: Added <N> supersede relations for subtree rooted at <originId>`. Before any row, the provisional is validated by `SupersedeCommit.ValidateReFlySessionSupersedeSource` (see "A session that went EVA" below); a refusal writes 0 rows and logs `outcome=refused-unflown-provisional` with the payload and walk evidence. The closure never admits the live session's own recordings: the fork is fenced by the NotCommitted guards, and everything the recorder created from it (`EffectiveState.CollectActiveSessionOwnedRecordingIds`: forward along every branch point naming a member as a parent, chain segments of a descendant, anchored debris) is removed from the walk's candidate index, because a continuation carries the re-flown vessel's pid and starts after the rewind point, which is exactly the pid-peer gate. Verbose `fenced live session's own recordings ... count=N`.
5. **Tombstones** (`AdvancePhase → Tombstone`). `SupersedeCommit.CommitTombstones` walks `Ledger.Actions`, groups in-scope actions by RecordingId for bounded rep-pairing, emits `LedgerTombstone`s for every action passing `TombstoneEligibility.IsSupersedeTombstoneEligible`. See §6.13. Under section 2.12 the retire set it walks holds only loss rows (the value gate kept every other slot from being re-flown); with loss-swap variant B it skips the replaced flight's `ReputationPenalty` loss rows and tombstones the re-fly's own instead (`RetiringRecordingId` = the re-fly's recording). The re-run on crash recovery reads the variant from the journal. `TombstoneStateVersion` bumped. `CrewReservationManager.RecomputeAfterTombstones` re-derives reservations; tombstoned crew reservations disappear and roster-created kerbals queue guarded cleanup. Log `[LedgerSwap] Info: Tombstoned <N> career actions (Contract=<c>, Milestone=<m>, Facility=<f>, Strategy=<s>, ScienceSpending=<t>, Science=<sc>, Funds=<fn>, Reputation=<r>, Kerbal=<k>, Other=<o>); <M> excluded (Seed=<s>, Rollout=<r>, Other=<o>)` plus `[Supersede] Info: Supersede tombstone effects: tombstoned <N> recording-scoped career actions; ... from the old subtree are removed from ELS.`
6. **Finalize** (`AdvancePhase -> Finalize`). `SupersedeCommit.FlipMergeStateAndClearTransient` flips `provisional.MergeState` to `Immutable` (slot closed) or `CommittedProvisional` (slot stays open) by the section 6.21 rule, clears `SupersedeTargetId`, bumps `SupersedeStateVersion`. When the slot walk from the provisional hops (own EVA, same-vessel Board, switch continuation), the same verdict is written on the walked tip (`SupersedeCommit.ApplyMergeStateToSessionVesselTip`, log `session vessel tip rec=... mergeState a->b`): open/closed is read there (section 4.7), and a continuation is born `Immutable`. Marker preserved (`preserveMarker: true`) so it stays live across Durable Save #1.
7. **Durable Save #1** (`AdvancePhase → Durable1Done`). Deferred to the next natural `ScenarioModule.OnSave` in production; tests inject a synchronous hook. This is the durability barrier — on-disk state is now supersedes + tombstones + MergeState all committed; marker + RPs still live.
8. **RP reap** (`AdvancePhase -> RpReap`). `TagRpsForReap(marker, scenario)` flips `SessionProvisional = false` on every RP with matching `CreatingSessionId`, and defensively promotes the marker's origin RP when it is a normal staging RP with `CreatingSessionId == null`. Then `RewindPointReaper.ReapOrphanedRPs` walks all RPs; for each non-session-provisional RP, it walks every ChildSlot's `EffectiveRecordingId` and marks the RP reap-eligible if every effective recording has `MergeState == Immutable`. Eligible RPs get their quicksave file released (`ParsekFileCollector` deletes it once no save lists the point), scenario entry removed, BranchPoint back-reference cleared. Log `[Rewind] Info: ReapOrphanedRPs: reaped=<R> remaining=<rem>`.
9. **Marker clear** (`AdvancePhase → MarkerCleared`). First the mission's other ships that were under way at the rewind point go into replay scope (`ParsekScenario.KeepSessionTreeReplaying`, section 6.15), so Durable Save #2 holds the latch; the finisher does the same. Then `scenario.ActiveReFlySessionMarker = null`; `BumpSupersedeStateVersion`. Log `[ReFlySession] Info: End reason=merged sess=<sid> provisional=<rid>`.
10. **Durable Save #2** (`AdvancePhase → Durable2Done`).
11. **Clear journal** (`ClearJournalAndFinalSave`). `ActiveMergeJournal = null`, then one committed-list optimizer pass (owner ruling Q6, so the new attempt is split into its rows at once instead of on the next commit or cold load; never while a journal or marker is live, and a throw is logged and the merge stands: `[MergeJournal] Info: Post-merge optimization pass ran sess=<sid> route=<merge|finisher>`), then Durable Save #3, which holds the split. The load-time finisher marks the journal `Complete` and clears it in memory in the same step (it never re-enters `SaveGame`). Log `[MergeJournal] Info: Completed sess=<sid>`.

**An attempt that recorded nothing opens no journal** (EMPTY-REFLY-LEAVES-A-ROW, 2026-12-27). The scene-exit prune has already retired it from its tree, but `RewindInvoker` had put it into the flat committed list, and the journaled merge used to write it back as an empty second row of the ship. `MergeDialog.DetachEmptyReFlyAttempt` takes it off the list and out of every committed tree right after the tree commit, before the optimizer and the ledger read them; an attempt with payload, a branch point of its own or a second recording made by the session is left to the journaled merge. The merge then concludes through `SupersedeCommit.ConcludeRetiredProvisional`, as when a quickload had already dropped the attempt: 0 supersede rows, 0 tombstones, its crew rows removed, its other ledger rows kept untagged (the player merged), marker cleared, the rewind point kept and not reaped. `FinishEmptyReFlyConclusion` runs the recalculation, the interaction seals and the optimizer pass that the journaled merge runs after its marker clear, saves once, and deletes the attempt's files only when that save succeeded. `Merge & Seal` seals the slot through the flight that still holds it. Crash safety: every step before the save is in memory, so a crash there loads the save from before the merge: the Re-Fly session is still live with its attempt NotCommitted, as after any crash during a Re-Fly, and it can be merged or discarded again. A save that caught the marker without its attempt is cleaned by the load-time sweep, which clears the marker and keeps the rewind point. A crash after the save loads the finished state with at most unlisted files, which the file collector takes. Log `[MergeDialog] Info: Empty Re-Fly attempt taken off the timeline ...`, `[Supersede] Info: ConcludeRetiredProvisional outcome=concluded-no-supersede ...`, `[MergeDialog] Info: Empty Re-Fly attempt concluded ... saved=<bool>`.

**The message after the merge (owner ruling 2026-11-06).** When a merge took losses of the replaced flight off the career, one message names them, for example "Re-Fly merged - the old flight's losses are gone: Bob Kerman's death, 1 contract failure, 2 reputation penalties". It is shown once, and nothing is shown when nothing was undone (`SupersedeCommit.UndoneMessage.cs`). When the merge is answered on the way out of flight, stock's scene change would wipe it, so it waits and shows for 6 s once the next scene has settled (`SettledSceneNotices`). The "Re-Fly slot sealed" line and its failure line wait the same way.

**A session that went EVA** (REFLY-SESSION-EVA-CANNOT-SUPERSEDE, fixed 2026-09-27). When the player steps a kerbal out of the re-flown vessel, the recorder ends the provisional fork at the `EVA` branch point with no terminal; the vessel flies on as a same-pid continuation, and a re-board merges it again at a `Board` point. A stock Switch-To away and back splits the fork the same way at a `VesselSwitchContinuation` point. The merge contract:

- **Validation reads the vessel, not the fork.** `ValidateReFlySessionSupersedeSource` walks the fork with `EffectiveState.WalkSlotVessel` (the one slot walk, section 1.6): the terminal is read on the walked tip, the playable payload on the fork or any vessel segment the walk stood on. With no hop it is exactly `ValidateSupersedeTarget` on the fork, so a placeholder or an unflown provisional is still refused. Info `AppendRelations outcome=validated-through-vessel-walk provisional=... terminalRec=... terminal=... evaHops= boardHops= switchHops=`.
- **Rows name the fork.** `NewRecordingId` stays the fork, the head of the new flight; the slot tip is reached from it through the same walk (`EffectiveTipRecordingId`). The marker is not re-pointed (section 5.9).
- **The session's EVA kerbal, the continuation and the re-boarded vessel are never superseded** (the closure fence in step 4).
- **Sealing** is Site B-1's usual verdict read on the walked tip (section 4.9): a stable ending seals (`stableTerminalFocusSlot`), the session's own `EVA` branch point seals a non-stable ending (`structuralMutation`), a `Destroyed` ending keeps the slot open for another try, a sealing row filed on the EVA (science, a milestone, section 2.12) seals (`recordingAction`), and step 6 writes the verdict on the walked tip.
- **A kerbal who boards a FOREIGN vessel during the session** (section 1.6 rule 2): the merge still supersedes the old stretch and the slot seals on `evaCrewJoinedForeignVessel`, even when the vessel crashed.
- **Crash recovery** needs nothing new: every journal step re-derives the same walk from the same fork (`ResolveProvisional` reads the unchanged marker).
- **Mirror shapes.** A Dock closes the fork `Docked` and staging keeps the fork's id (tree-branching split), so neither changes.
- **A session that undocks** (REFLY-SESSION-UNDOCK-CANNOT-SUPERSEDE, owner-approved and fixed 2026-09-27). An undock ends the fork at the `Undock` split with its terminal untouched (`docs/dev/dock-undock-recording-structure.md` section 4), and the slot walk stops at a separation by design (section 1.6), so the walked tip is the fork with no terminal. The marker overload of `ValidateReFlySessionSupersedeSource` accepts that tip as concluded when the walk stopped at a separation THIS session authored (`SupersedeCommit.IsSessionSeparationStop`: an `Undock` / `JointBreak` / `Breakup` branch point naming the tip as a parent and absent from `marker.PreSessionBranchPointIds`). Info `AppendRelations outcome=validated-at-session-separation provisional=... bp=... type=Undock bpUT=...`. Only the missing-terminal refusal can be answered this way; a placeholder or unflown fork still refuses on payload, a separation that predates the session does not count, and a legacy marker with no pre-session baseline keeps the refusal. Rows name the fork; both halves are the fork's descendants and so are fenced out of the closure (step 4). Site B-1 then reads the fork ending at a downstream branch point and seals the slot (`classifierClosed:downstreamBp`, section 4.9 rule 4; it closes before the rule 2 structural gate is reached), whatever either half did afterwards. Crash recovery re-derives the same decision from the unchanged marker.

**Failure recovery matrix** (`MergeJournalOrchestrator.RunFinisher`). On load, if `ActiveMergeJournal != null`. What can be on disk: the merge's own durable checkpoints write `Begin`, `Split`, `Durable1Done` and `Durable2Done`; any other phase reaches the save only when an in-session merge threw after advancing to it and a later ordinary save wrote the in-memory journal (`TreeMerge`, `Supersede`, `Tombstone`, `Finalize`, `RpReap`); `MarkerCleared` and `Complete` are never saved (nothing between them and the next checkpoint can throw outside test fault injection, and `Complete` is cleared in the step that sets it). The rows below say how each phase resumes if it is found.

| Phase on disk | Recovery |
|---|---|
| `Begin`, `TreeMerge` | **Forward-completion.** `RunFinisher` dispatches to `CompleteFromPostDurable`, which resumes `Begin` as `TreeMerge` and re-runs `MigrateActiveReFlyForkIntoCommittedTree` (idempotent: an already-tree-resident fork is a no-op) before Split. `Begin` used to roll back (remove the session-stamped recordings, clear the marker) on the belief that the Begin save held only the journal; it holds the committed attempt, whose EVA kerbals, payloads and ledger rows carry no session stamp, so the rollback left them committed beside the restored origin (todo MERGE-BEGIN-ROLLBACK-LEAKS-ATTEMPT). The player clicked Merge and the click-time dominance check passed, so completing the merge is the outcome the player chose. `[MergeJournal] Info: Completed from phase=Begin sess=<sid> stepsDriven=<n>`. |
| `Split` | **Forward-completion.** `RunFinisher` dispatches to `CompleteFromPostDurable`; `SplitOriginAtRewindUT` re-runs idempotently via the existing-tip / not-yet-mutated arms (an already-cut TIP is detected and skipped, or the spanning predicate fails because `marker.SupersedeTargetId` already points at TIP). Tail then drives through Supersede → Tombstone → Finalize → Durable1Done → RpReap → MarkerCleared → Durable2Done → Complete. |
| `Supersede` | **Forward-completion.** `CompleteFromPostDurable.Supersede` block re-runs `AppendRelations`; existing rows are skipped via `RelationExists`, so a partial in-memory write becomes a no-op on the second pass. The subtree id list is stashed on `journal.RecoveredSubtreeIds` so the Tombstone block reuses it instead of recomputing the closure. |
| `Tombstone` | **Forward-completion.** `CompleteFromPostDurable.Tombstone` block re-runs `CommitTombstones`; dedup via the `alreadyTombstoned` HashSet means a pre-existing `LedgerTombstone` with the same `ActionId` is skipped. Subtree is reused from `journal.RecoveredSubtreeIds` when present, or recomputed via `RebuildSubtree` fallback. |
| `Finalize` | **Forward-completion.** `CompleteFromPostDurable.Finalize` block re-runs `FlipMergeStateAndClearTransient(preserveMarker: true)`; value-write idempotent because the inputs are the same `TerminalKindClassifier.Classify` verdict and the same provisional, so the same `MergeState` and the same cleared `SupersedeTargetId` get rewritten over identical values. |
| `Durable1Done`, `RpReap`, `MarkerCleared`, `Durable2Done`, `Complete` | **Forward-completion.** `CompleteFromPostDurable` drives the remaining steps. Idempotent: missing file deletions are no-ops, an already-cleared marker is a no-op, `journal.Phase = Complete` overwrites itself harmlessly. `[MergeJournal] Info: Completed from phase=<p> sess=<sid> stepsDriven=<n>`. |

**A merge that keeps failing** (owner ruling 2026-11-18, RULE 4). `RunFinisher` never throws, so the load always continues to the sweep, the reaper and the file collector. Each attempt starts from the state the load read (`RestoreFinisherEntryState`: supersede rows, tombstones, the marker's supersede target, the phase and the provisional's merge fields are put back after a failed attempt; the split is transactional on its own). Stage 1 is the ordinary retry above. When it fails before Finalize, stage 2 runs in the same load: the whole old recording is hidden instead of cut (the split is skipped; a split an earlier attempt completed has its closure root pointed back at HEAD, so HEAD and TIP are both superseded), re-running every step from `TreeMerge`. When that fails too, the merge is given up: the rows and tombstones this merge wrote are removed (rows naming the provisional created at or after the journal start), the journal is cleared and the marker kept, so Discard is no longer refused and the old flight plays as it was; the attempt then ends like any dropped attempt (Discard purges it with its session rewind points, or the load-time sweep does once the marker no longer validates), and the ledger is recalculated at once because the load's own recalc ran with the removed tombstones in place. A failure after Finalize (the merge state already flipped and saved) is a completed merge: the session's rewind points are promoted and reaped as the Durable1Done step does, then the marker and the journal are cleared and the ledger recalculated. Logs `[MergeJournal] Finisher stage=<retry|whole-recording-fallback> ...`, `Finisher escalating ...`, `Finisher gave up ... Discard unlocked` and a one-shot screen message. The escalation state lives in locals of the one `RunFinisher` call and is never saved: the finisher always ends with the journal cleared in the load that started it, so a game killed between stage 1 and stage 2 leaves the journal as the load read it, and the next load starts again at stage 1 (one more retry before the fallback).

The finisher is triggered by journal presence, **not** by marker state. This is the v0.5 pre-impl correction that survived into v1. Recovery is driven by **idempotency, not by the durable barrier**: every phase drives forward because every step has its own idempotency guard (`SplitOriginAtRewindUT`'s existing-tip check, `AppendRelations`'s `RelationExists` skip, `CommitTombstones`'s `alreadyTombstoned` HashSet, `FlipMergeStateAndClearTransient`'s value-write semantics). Forward-completion via re-run is safer than rollback (which would otherwise have to undo serialized state mutations after the Split durable barrier); the Split phase has its own DurableSave between Begin and Durable1Done so a crash from Split onward is recoverable via re-run rather than via reversing the split's BranchPoint / debris / ledger retags.

### 6.13 Supersede tombstone-eligible scope

File: `Source/Parsek/GameActions/TombstoneEligibility.cs` + `TombstoneAttributionHelper.cs`.

An action `a` is in supersede scope when:
- `a.RecordingId` is non-null AND `a.RecordingId` is in the forward-only merge-guarded subtree closure.

For actions in scope, broad reviewed-career eligibility retires recording-owned consequences from the superseded subtree:

| `GameAction.Type` | Eligible? | Condition |
|---|---|---|
| Initial seed rows (`FundsInitial`, `ScienceInitial`, `ReputationInitial`) | **no** | Baseline save state, not a mission consequence. |
| `FundsSpending` with `SpendingKind == VesselBuild` | **no** | Rollout/build cost stays outside the re-fly consequence set. |
| Other recording-owned actions in the supersede subtree | yes | Retired so replay uses the new branch's career/science/facility/contract consequences. |

Null-scoped actions (action's `RecordingId == null`) are not tombstoned because they are not owned by the supersede subtree (§7.41).

**Loss and sealing classes (section 2.12).** The eligible rows of a slot's closure after the rewind point are its retire set. Before a slot is offered, and again before a merge, the set is split in two:

| Class | Rows | What happens |
|---|---|---|
| Loss | `KerbalAssignment` with end state `Dead`, `Aboard` or `Unknown`; `ReputationPenalty` with source `KerbalDeath` or `Other`; `FacilityDestruction`; `VesselDestroyed` | Retired by the merge. The re-fly re-records each of them by itself if it repeats the event. Reputation goes through the loss swap (section 2.12 Rule 2). |
| Sealing | every other eligible row: all gains, all contract outcomes (accept, complete, fail, cancel, and the `ContractFail` / `ContractDecline` reputation penalties), flight-tagged spends and exchanges, facility and strategy rows, `KerbalAssignment` with end state `Recovered`, and any type added later | The slot is not re-flyable (Rule 1), so the merge never meets one. A merge whose retire set holds one anyway is refused at step 0 of the merge (section 6.12), whatever its effect on the balances. |

The class list is a closed allowlist on the loss side: a new `GameActionType` (or a new `ReputationPenaltySource`) is a sealing row until it is reviewed into the loss list, the same default-safe shape as the eligibility list above.

A superseded TIP's loss rows, `KerbalAssignment` `Aboard` / `Unknown` included, are therefore retired whatever their own UT: a TIP ends after the rewind point, and its crew rows are screened by their end. A loss crew row is placed against the rewind point by its END, not its boarding (`TombstoneAttributionHelper.ComputeAttributionUT`, the one key the pre-rewind guard and both split retags share): a `KerbalAssignment` ending `Dead`, `Aboard` or `Unknown` records the crew's fate at the end of the flight, so a crew that boarded at launch on a recording spanning the rewind point has its row moved to the TIP with the terminal and retired by the merge. Keyed by the boarding UT, an `Aboard` row stayed on HEAD outside the closure, kept the kerbal held open-ended by a flight the merge replaced (a respawn-on death in the re-fly read as a permanent loss through that co-row), and the next load re-derived a fresh, untombstoned row on the TIP (REFLY-MERGED-DEATH-PERMANENT-VIA-SUPERSEDED-CO-ROW, 2026-10-28). A `Recovered` row keeps its boarding UT.

Because the closure admits the vessel's own EVA crew recordings (section 1.6, section 6.3), the scope reaches a kerbal who died on an EVA from the re-flown vessel: his `KerbalAssignment`+Dead row and the bundled death penalty are tagged to his EVA recording and are retired exactly like a crash death aboard.

Eligibility is checked with an idempotence guard: an action that already carries a tombstone (any existing `LedgerTombstone.ActionId == a.ActionId`) is skipped. This makes the whole merge re-runnable if the finisher drives through the Tombstone phase on load.

### 6.14 Revert-during-re-fly dialog

Files: `Source/Parsek/RevertInterceptor.cs` + `Source/Parsek/ReFlyRevertDialog.cs`.

`RevertInterceptor` is a pair of Harmony prefixes — one on `FlightDriver.RevertToLaunch` (Esc > Revert to Launch and the flight-results dialog's Launch revert button) and one on `FlightDriver.RevertToPrelaunch` (Esc > Revert to VAB / SPH and the flight-results dialog's VAB/SPH revert button). Both prefixes delegate to the shared dispatcher `RevertInterceptor.Prefix(RevertTarget target, EditorFacility facility)` where `RevertTarget ∈ {Launch, Prelaunch}` and `facility` is captured from the stock `RevertToPrelaunch(EditorFacility)` argument (ignored for the Launch path). When `ParsekScenario.Instance?.ActiveReFlySessionMarker == null`, the prefix returns `true` and the stock revert runs. When non-null, it returns `false` (blocking stock revert) and `ReFlyRevertDialog.Show(marker, target, onRetry, onFullRevert, onCancel)` spawns a `PopupDialog` with three buttons:

- **Retry from Rewind Point** — `RetryHandler`: clear marker, generate fresh `Guid`, re-invoke `RewindInvoker.StartInvoke(rp, slot)` with the same RP + slot captured from the marker (after `MergeDialog.RepairSessionBeforeRetry`, see the OQ-1 paragraph below). The old provisional becomes a zombie for the next load-time sweep to clean up; under section 2.12 Rule 3 Retry removes the ledger rows tagged to the old attempt's recordings before the new invocation, exactly as Discard does, so a second attempt never inherits the first one's rows. RP-anchored and scene-agnostic: Retry lands the player back in FLIGHT at the split moment regardless of whether they clicked Revert-to-Launch or Revert-to-VAB/SPH. Log `[ReFlySession] Info: End reason=retry sess=<old> rp=<rp> slot=<i> target=<Launch|Prelaunch>`.
- **Discard Re-fly** — `DiscardReFlyHandler`: session-scoped cleanup. Removes the provisional re-fly recording from `CommittedRecordings` (by-id lookup in the raw committed list, then `RecordingStore.RemoveCommittedInternal`; ERS-exempt because NotCommitted is invisible to ERS) together with every other attempt-owned recording (`MergeDialog.PruneActiveReFlyAttemptOwnedTopology`, which removes the ledger rows tagged to the attempt's recordings through `Ledger.RemoveActionsForRecordings`, section 2.12 Rule 3, so the discard leaves the ledger exactly as it was before the invocation, an attempt a quickload resumed after its merge included; log field `ledgerRowsRemoved=<n>`), promotes the origin RP (the RP named by `marker.RewindPointId`) by flipping `SessionProvisional=false` and clearing `CreatingSessionId` so the post-load `LoadTimeSweep` treats it as persistent (the sweep's RP-discard pass skips every `SessionProvisional=false` RP and every normal staging RP with `CreatingSessionId == null`), clears the pending science subjects, `ActiveReFlySessionMarker` and `ActiveMergeJournal` and bumps `SupersedeStateVersion` (not `TombstoneStateVersion` - no tombstone rows are touched) through `MergeDialog.EndDiscardedReFlySession`, the session-state half the merge-dialog Discard runs too, then defensively deletes the prior session temp quicksave `saves/<save>/Parsek_Rewind_<sessionId>.sfs` if still present, then stages the RP quicksave through the same save-root copy path `RewindInvoker` uses and calls `GamePersistence.LoadGame(tempLoadName, SaveFolder, true, false)` to restore the RP's UT / career / vessels. On success, for the Prelaunch context pre-sets `EditorDriver.StartupBehaviour = EditorDriver.StartupBehaviours.START_CLEAN` (NOT `LOAD_FROM_CACHE` — the cached `ShipConstruct` is stale after `LoadGame` swaps `HighLogic.CurrentGame`) and `EditorDriver.editorFacility = facility`; then `HighLogic.LoadScene` dispatches to `GameScenes.SPACECENTER` for Launch or `GameScenes.EDITOR` for Prelaunch. Stock `FlightDriver.RevertToLaunch` / `RevertToPrelaunch` are NOT used — decompilation (via `ilspycmd` on `Assembly-CSharp.dll`) shows they restore the current flight's cached `PostInitState` / `PreLaunchState`, which are tied to the current flight's launch moment, not the RP's UT. `TreeDiscardPurge.PurgeTree` is NOT called: the tree's other Rewind Points, supersede relations, and tombstones are preserved. The origin split's crash recording plus its promoted RP still resolve, so `EffectiveState.IsUnfinishedFlight` stays true for `Immutable` legacy crashes and `CommittedProvisional` current crashes, together with the RP and a crashed terminal, and the Unfinished Flights row stays visible. Log `[ReFlySession] Info: End reason=discardReFly sess=<sid> target=<Launch|Prelaunch> facility=<VAB|SPH|-->` (the `facility=--` sentinel is logged in the Launch variant for grep-friendliness; the handler prepends `dispatched=false` and suppresses the scene call when the RP quicksave cannot be staged so the player is left in flight with a clear toast).
- **Continue Flying** — `CancelHandler`: no session state changes. It closes the pause menu stock left open behind its dismissed popup, so the flight runs again (not in the frame the pause key is released: stock closes the menu on that release itself). Esc on the dialog does the same (`ReFlyRevertDialog.ContinueFlying`, from the popup's `OnDismiss`; stock runs no button on Esc). A Retry or Discard Re-Fly that is refused or fails with the player still in flight closes the menu by the same rule (`CloseLeftoverPauseMenu`). Log `[ReFlySession] Info: Revert dialog cancelled sess=<sid> target=<Launch|Prelaunch>`.

Dialog body copy branches on `target`: the Launch variant says "returns you to the Space Center" as the Discard Re-fly destination; the Prelaunch variant says "returns you to the VAB or SPH" and explicitly clarifies that Retry still returns the player to FLIGHT at the split moment regardless of which Revert button they clicked. Title ("Revert during re-fly") and button labels are shared. When `ActiveMergeJournal` is non-null the Discard Re-fly button is omitted entirely (primary UX signal to the player that discard mid-merge is not allowed); the handler also refuses defensively with a `"merge in progress — retry in a moment"` toast + Warn log if called anyway. A third body hook (`ReFlyRevertDialog.BodyHookForTesting`) plus a buttons hook (`ReFlyRevertDialog.ButtonsHookForTesting`) let unit tests assert the variant + the journal gate without spawning a live popup.

The dialog takes an input lock (`DialogLockId = "ParsekReFlyRevertDialog"`) while visible so the player cannot interact with the flight scene during the decision.

**A save file another program holds (owner ruling 2026-12-22, "Retry briefly, then stop"; a Discard is never refused; todo REWIND-FAILURE-LEFTOVERS).** The handler copies the origin RP's quicksave to the save root BEFORE it ends the session, and keeps the copy open until its `LoadGame` has read it, so once the session has ended no other program can take the file the discard needs. A held file is tried again for about a quarter of a second (`FileIOUtils.RetryWhileHeld`, the plain rewind's helper). Still held: one message (`RevertInterceptor.DiscardSaveFileInUseMessage`), nothing changed, the Re-Fly goes on, the next click tries again (log `DiscardReFly: stopped before any change`). A damaged quicksave, or one the game may not open, can stay so for good, so it still ends the session and leaves the player in flight. The write of `persistent.sfs` waits the same way before it reads the session's PARSEK node from that file; held to the end, the discard goes on and lands on the file as it is (`persistentWritten=false`).

**The Discard Re-fly load.** The scene the discard opens (`SpaceCenterMain.Start` for Launch, `EditorDriver.Start` for Prelaunch; KSP 1.12.5, decompiled) reloads persistent.sfs and runs `Game.Load` on THAT game, so the one OnLoad that follows reads persistent.sfs as last written, not the origin RP's quicksave (todo DISCARD-REFLY-LANDS-ON-PERSISTENT-NOT-THE-REWIND-POINT). The handler arms `DiscardReFlyLoadIntent` after its load succeeded; that OnLoad classifies as `DiscardReFly` (scene-checked), and the in-session handoff (section 6.16) gives it the handler's own result: the cleared marker, the null journal, memory's supersede rows / retirements / tombstones, and memory's (promoted) copy of every rewind point of a tree memory holds committed. Whatever stale marker or session-stamped point persistent.sfs carries never reaches the sweep. The same OnLoad holds back every vessel of the rewind point's world the committed future uses after the split, as a plain rewind does (section 10.13, `ApplyDiscardReFlyVesselHolds`), and then runs the restored-world reconcile (section 6.8, `ReconcileRestoredWorldAfterDiscardReFly`) over that world, from the rewind point's own Parsek node, which the handler parks right after its `LoadGame` and before the session's node is spliced in. The supply routes take their state from the same node (its routes, route events and route state floor, carried in `DiscardReFlyLoadIntent`; logistics design 10.6), not from the session's. The file the handler writes holds the rewind point's world around the session's PARSEK node (`RevertInterceptor.SpliceLiveParsekScenarioNode`), with one exception: `STOCK_POOL_REFERENCE` stays the rewind point's own (none when it had none), because a pool reference describes the stock pools of the file that holds it, and the session's reference describes the pools its Re-Fly start wrote after walking the whole ledger. The load's first ledger walk then runs as a Re-Fly discard (an authoritative reduction to the ledger at the loaded clock, `reFlyDiscard`). Game rule: Discard Re-fly returns the career to just before the Re-Fly, and what the committed future earns after the split arrives when the clock reaches it; measured against the session's reference, the rewind point's pools read that future as a loss and kept it out of the career for good (todo REFLY-DISCARD-AFTER-REWIND-LOSES-COMMITTED-FUTURE, live lane RW-5).

**Discarding a resumed merged session (owner ruling OQ-1).** A load of a save file (F9, the Load menu) taken during a Re-Fly session that has since merged is a cold load (section 6.16): the save holds the session unmerged, without the merge's rows, so the session resumes unmerged and its Discard or Retry is an ordinary one. Phase 3 of the load design (`docs/dev/design-load-restores-the-save.md` section 8) deleted the handling an in-session resume of such a session needed: the prune of the rows the first merge's attempt wrote (`MergeDialog.PruneStagedRowsNamingAttempt` and its writer-side selectors) and Retry's restore of a detached tree. Both discards still identify the attempt by its session stamp (`MergeDialog.IsCreatedByReFlySession`), so another session's fork on the same rewind point, such as an earlier merged Re-Fly of the rewind point's other slot, is committed history the discard leaves alone with its rows, tombstones and stamps (owner ruling D2). Section 2.12 note (owner ruling 2026-10-19): every Re-Fly discard removes the ledger rows tagged to the attempt's recordings and is never refused. The Esc-menu Discard still puts a tree no committed copy backs back committed through `MergeDialog.RestoreDetachedTreeAfterEscDiscard` (todo ESC-DISCARD-REFLY-AFTER-A-QUICKLOAD-MAY-LOSE-THE-TREE). Retry cancels the attempt too: `RevertInterceptor.RetryHandler` calls `MergeDialog.RepairSessionBeforeRetry` after it clears the marker and before `RewindInvoker.StartInvoke` captures the reconciliation bundle, and it removes the attempt's ledger rows. Log `[MergeDialog] RepairSessionBeforeRetry callSite=RetryHandler ... treeState=<no-tree|still-committed|not-committed> ... stagedRowsPruned=0 ledgerRowsRemoved=N restoredCommittedTree=false` (the two fixed tokens stay for the lanes that read the line).

**A re-flown ship that crashed before the Discard or the Retry (2027-01-01, todo REFLY-DISCARD-AFTER-A-CRASH-KEEPS-THE-DEBRIS).** Game rule: a crash changes nothing about cancelling a Re-Fly. Discard Re-fly leaves the mission as it was before the Re-Fly, debris of the crash included, and a Retry starts as if the attempt before it was never flown. When no other ship of the mission is left, the crash finishes the flight while still in FLIGHT: nothing is live, and the attempt's tree waits in the pending slot under the committed mission's id (or in the side slot, when another ship's flight ended after it). So every way an attempt is cancelled (Discard Re-fly on each of its exits, Retry, a plain rewind) takes that tree out of both slots right after the prune, before the marker is cleared: `MergeDialog.ReleaseAttemptTreeFromPendingSlots`. The mission on the timeline is not touched; when there is no committed copy the waiting tree is the only one, and goes back committed without the attempt. A waiting flight of another mission stays. A save written between the crash and the discard does not hold the attempt (`SavePendingTreeNode` skips a waiting tree that shares an unwritten recording with the committed list). Logs: `[MergeDialog] ReleaseAttemptTreeFromPendingSlots callSite=... state=... fromSlot=... fromSideSlot=... restoredCommittedTree=...`.

`GameEvents.OnRevertToLaunchFlightState` / `OnRevertToPrelaunchFlightState` both fire from inside the respective stock body (after the state roll-back, before the scene unload). Because the interceptor's prefix returns `false` to block the body, neither event fires during an active session — `RevertDetector.PendingKind` stays `None` and `ParsekScenario.OnLoad`'s revert-aware branch is correctly skipped. `DiscardReFlyHandler` never re-calls the stock revert methods (it drives `LoadGame` + `LoadScene` directly), so `OnRevertToLaunchFlightState` stays un-fired across the whole revert flow; any post-load `RevertDetector` state has already been consumed (or is irrelevant) by the time the new scene's scenario loads.

### 6.15 Session end without merge

**The mission's other ships keep replaying (2026-12-27, todo REFLY-MERGE-LOSES-A-SHIP).** The start of a Re-Fly takes every other ship of the separation out of the world. While the session runs, its tree is exempt from the replay-scope rule (`GhostPlaybackLogic.IsInReFlySessionTree`), so those ships replay as ghosts and come back as real ships at the end of their recordings. The exemption dies with the marker. A recording that starts after the landing latched itself into replay scope when the clock stood before it; one that was under way at the landing never did, and would be history from then on: no ghost, no ship, its crew gone. So every end of a session after which the player goes on in the world the session was flown in runs `ParsekScenario.KeepSessionTreeReplaying` before it clears the marker, and before the save that follows: the merge (live, resumed by the journal finisher, given up after Finalize, or concluded with nothing to replace), the merge dialog's Discard, a session a load closes (invalid marker, uninstall gap), a Retry or a Discard Re-fly that ended the session and then could not load, and a Re-Fly that failed after its load. It latches each recording of the tree that starts at or before the rewind point's UT and ends after it, except: a superseded or retired one, one whose vessel is in the world (persistentId and launch guid), and, at a merge, the re-flown ship's own older pieces (pure `RewindSpawnScope.ResolveSessionTreeReplays`). A world that cannot be read counts as not holding the ship. The latch is saved with the game (`PLAYBACK_REPLAY_SCOPE`), so it outlives a restart. The Discard Re-fly load and a started Retry do not run it: they land in the rewind point's world, where those ships are real. Log `[Rewind] Info: Re-Fly session end (<end>): ...`, one line for each ship and one summary.

- **Return to Space Center** (without clicking Merge): the merge dialog's Discard (`MergeDialog.MergeDiscard`) clears the marker, discards the provisional and purges the session-provisional RPs; `ParsekScenario.OnDestroy` only hands the staged lists to the next load (section 6.16). It also removes the attempt's ledger rows (`DiscardReFlyAttemptRecordingsAndRewindPoints` calls `Ledger.RemoveActionsForRecordings`, section 2.12 Rule 3).
- **Quit without returning to Space Center**: marker stays on disk. Load-time validation (§6.16) decides what to do with it.

### 6.16 Load-time sweep

File: `Source/Parsek/Rewind/LoadTimeSweep.cs`.

**Save-file loads are cold (owner ruling 2026-10-19, `docs/dev/design-load-restores-the-save.md` 4.1):** a load of a save file stock announces (F9, the pause-menu Load, the main-menu Load; `SaveFileLoadIntent`, armed by `onGameStatePostLoad`) that is not a revert classifies `Cold` with `coldReason=save-file`. It reads every list below, the recordings and the ledger from that save; the in-session handoff is dropped (`save-file-load`). The in-session handoff and the OQ-1 resumed-merged-attempt handling described in 6.14 and here are therefore reached only by scene changes, stock reverts, the Discard Re-fly load and a load of a save no stock path announced (the `saveStamp` canary logs a Warn on one). Rewinds and Re-Fly loads keep D2. Phase 3 of the load plan has deleted what no load kind reaches (section 2.2).

**Where the sweep's inputs come from.** Committed recordings and the ledger survive every in-session load in memory, so the bookkeeping that indexes them does too. `ParsekScenario.OnDestroy` (stock `ScenarioRunner.OnGameSceneLoadRequested` destroys every scenario module when a scene load is requested, before the next scene's `Game.Load` creates the new instance; an `OnAwake` fallback captures from a predecessor still registered) hands the instance's rewind points, supersede rows, retirements, tombstones, merge journal and marker to the next OnLoad (`InSessionStagedStateHandoff`, `ParsekScenario.InSessionHandoff.cs`). Every OnLoad consumes it once: a cold load drops it (`cold-load`), a plain rewind keeps its own carry (`rewind-carry-owns`), a Re-Fly start its reconciliation bundle (`refly-bundle-owns`); the main-menu transition, a save-folder change, a save-file load (`save-file-load`) and the inert game-mode return drop it too. On every other load (revert, scene change, the Discard Re-fly load, a load no stock path announced) step A, right after the plain-rewind carries, installs memory's supersede rows, retirements and tombstones, the journal when memory's is null or `Complete` (memory drove every journal it holds to its end; an in-flight one keeps the loaded journal with a Warn), and, on the Discard Re-fly load only, memory's cleared marker; on the other kinds the marker comes from the save and step 1 below validates it. Step B, after the active-tree restore has detached a resumed tree and the pending-tree restore ran, partitions the rewind points by owner: a session-scoped point (`SessionProvisional` with a `CreatingSessionId`) is kept from either side, memory's instance first, and the spare / discard steps below decide it against the LOADED marker (a session the save never had is purged with its files); a point of a tree memory holds committed comes from memory (a point created after the save stays listed and gated by the future-RP rule; one reaped since is not resurrected); every other point (the resumed or reverted flight, an unknown owner) follows the save, its file untouched (owner ruling OQ-3, todo REWIND-POINT-FILES-OF-AN-ABANDONED-FUTURE-STAY-ON-DISK). Supersede rows, retirements and tombstones all come from memory: Phase 3 of the load design deleted the resumed-tree row rule and the abandoned Re-Fly fork prune, which only an in-session resume of a tree committed after the save reached, and save-file loads are cold. An in-session load of a quicksave taken during a session that has since merged (a load no stock path announces; an F9 is a cold load and resumes it from the save, unmerged, with none of the merge's rows) keeps memory's rows, and the session's points come back session-scoped from the save. A scenario instance hands off only once its own OnLoad got through step A (an OnLoad that threw earlier leaves lists no later load should install): its teardown skips the capture with a Warn (`staged-state-not-loaded`) and drops the older handoff that OnLoad never took, so the next load keeps its save's lists. Logs: `[Rewind] Staged-list handoff captured reason=<OnDestroy|OnAwake> ...`, `... dropped reason=<r>`, `In-session staged lists from memory: kind=<k> ...`, `In-session RP owner partition: ...`, and a Warn when an in-session load finds no handoff (the save's lists then stand).

**The frames in between (2026-12-27, todo LOOP-BUILT-WHILE-LEAVING).** Stock loads the next scene behind a buffer scene, so the old scene's hosts tick on for a few frames after the scenario module is gone. The supersede rows, retirements and tombstones read as empty there, and a replaced flight would count as part of the timeline. No host runs its playback pass in those frames: the Space Center and the Tracking Station ask `ScenarioAbsenceGate` (no loop unit rebuild, end spawn, map lifecycle or ledger clock without a `ParsekScenario` instance; one Verbose line each time), the flight scene stands down on its own `sceneChangeInProgress`. A scene's start is not affected: `SpaceCenterMain.Start` and `SpaceTracking.Start` load the game, scenario modules included, before the first Update.

Runs from `ParsekScenario.OnLoad` AFTER `MergeJournalOrchestrator.RunFinisher` and `RewindInvoker.ConsumePostLoad`, and BEFORE `RewindPointReaper.ReapOrphanedRPs`. Single-pass gather-then-delete (eligibility decisions are made against a stable snapshot before any mutation):

1. **Marker validation** (`MarkerValidator.Validate`, `MarkerValidator.cs:86`). Six durable fields checked in order: `SessionId` non-empty; `TreeId` present in `RecordingStore.CommittedTrees`; `ActiveReFlyRecordingId` resolves in `CommittedRecordings` with `MergeState == NotCommitted`; `OriginChildRecordingId` resolves in `CommittedRecordings`; `RewindPointId` resolves in `ParsekScenario.RewindPoints`; `InvokedUT` is not strictly greater than current UT. The other fields (section 5.9) do not fail a load. On any failure, `[ReFlySession] Warn: Marker invalid field=<f>; clearing` + marker cleared before the sweep continues (nested cleanup below depends on the cleared marker's session id).
2. **Spare set.** If marker valid: `ActiveReFlyRecordingId` and `RewindPointId` are in the spare set; additionally, any Recording with `CreatingSessionId == marker.SessionId` and any RP with `CreatingSessionId == marker.SessionId` join the spare set.
3. **Discard set.** Any Recording with `MergeState == NotCommitted` and not in the spare set is a zombie. Any RP with `SessionProvisional == true`, non-empty `CreatingSessionId`, and not in the spare set is a dead session-provisional RP. RPs with `CreatingSessionId == null` are normal staging RPs and are retained.
4. **Orphan supersede relations.** Walk `RecordingSupersedes`; remove a relation when NEITHER end resolves (`removedFullyOrphanSupersedes` in the summary line), and one that names the same recording at both ends (`selfSupersedes`); log a Warn and keep it when only one end is missing (section 7.47).
5. **Orphan tombstones.** Walk `LedgerTombstones`; log Warn for each `ActionId` that doesn't resolve in `Ledger.Actions`. NOT removed.
6. **Stray `SupersedeTargetId`.** Walk committed recordings; for each `Immutable` or `CommittedProvisional` recording with non-empty `SupersedeTargetId`, log `[Recording] Warn: Stray SupersedeTargetId on committed rec=<id>; treating as cleared` and clear the field.
7. **Nested session-prov cleanup** (§7.11). When step 1 cleared the marker, count the discard-set entries that carried the cleared marker's session id and emit `[ReFlySession] Info: Nested session-prov cleanup sess=<sid> recordings=<n> rps=<m>`. (The discard set already caught them — this is an observational log for the §7.11 contract.)
8. **Delete.** Remove discard-set recordings from `RecordingStore`, and (section 2.12 Rule 3) the ledger rows tagged to them, so a crash-quit session leaves the ledger as it was before the invocation. Remove discard-set RPs from `ParsekScenario.RewindPoints` (and release their quicksave files: `ParsekFileCollector` deletes them once no save lists the point).
9. **Summary log.** Single `[LoadSweep] Info: Marker valid=<b>; spare=<n> discarded=<r> selfSupersedes=<n> orphanSupersedes=<os> removedFullyOrphanSupersedes=<n> removedOrphanRewindRetirements=<n> orphanTombstones=<ot> strayFields=<s> discardedRps=<rps> missingQuicksaveRps=<n> orphanReFlyAnchors=<n>`.
10. **Cache invalidation.** `BumpSupersedeStateVersion` + `BumpTombstoneStateVersion` + `EffectiveState.ResetCachesForTesting` so ERS / ELS rebuild on next access.

### 6.17 Tree-scoped rewind-state purge

File: `Source/Parsek/TreeDiscardPurge.cs`.

Triggered by merge-discard (`TreeDiscardService.DiscardPendingTree`) or by any other path that discards a whole tree. Note: the Revert-during-re-fly dialog's Discard Re-fly button does NOT reach this path — design §6.14's `DiscardReFlyHandler` is session-scoped and leaves the tree's supersede / tombstone / RP state untouched. `TreeDiscardPurge.PurgeTree(treeId)` removes every Rewind-to-Separation artifact tied to the tree:

- Remove every RP whose `BranchPointId` is in the tree; release each RP's quicksave file (deleted once no save lists the point).
- Remove every `RecordingSupersedeRelation` with either endpoint in the tree.
- Remove every `LedgerTombstone` whose target `GameAction.RecordingId` is in the tree.
- Clear `ActiveReFlySessionMarker` if it references the tree.
- Clear `ActiveMergeJournal` if it references the tree.
- Recompute crew reservations via `CrewReservationManager.RecomputeAfterTombstones` when tombstones shrank.

**What this does NOT do:** it does not remove the tree's committed recordings themselves and does not delete the tree from `RecordingStore.CommittedTrees`. Removal of the recordings (for a pending tree being discarded before commit) is the caller's responsibility — `TreeDiscardPurge.PurgeTree` is invoked by `TreeDiscardService.DiscardPendingTree` BEFORE the recordings are removed from `CommittedRecordings` so the purge can still resolve recording ids to tree membership. The Revert-during-re-fly dialog's Discard Re-fly button is explicitly NOT a caller of this purge — it only clears the session artifacts and reloads the origin RP's quicksave; the tree's other RPs / supersede relations / tombstones are preserved (design §6.14).

Few paths delete supersede relations or ledger tombstones: this purge, the load sweep's removal of a supersede row with both ends missing or naming itself (section 6.16 step 4), and a merge the load-time finisher gives up, which removes only its own rows (section 2.2). One-sided orphans and orphan tombstones stay in place and are logged on every load.

### 6.18 Disk-usage diagnostic

File: `Source/Parsek/RewindPointDiskUsage.cs`.

Surfaced in Settings → Diagnostics as `Rewind points on disk: <size> (<N> files)`, with the live bucket counts in its hover. Backed by a 10-second snapshot cache — the directory is walked once per cache miss, so the Settings window doesn't thrash the filesystem on every repaint. The follow-up adds split buckets next to the byte/file total, derived from each slot's effective tip MergeState: live crashed-open RPs (a NotCommitted tip), live stable-open RPs (a CommittedProvisional tip), and concluded RPs (all tips Immutable). Buckets are explanatory and may overlap when a single RP contains both concluded and still-open slots; this is monitoring only, not an auto-purge trigger.

### 6.19 The Unfinished Flights predicate (v0.9.1)

This predicate says whether a slot is OPEN: it keeps its rewind point and offers `Fly` and `Seal`. Which open slots are LISTED in Unfinished Flights is the second question of section 1.9 (`IsListedUnfinishedFlight`), asked on top of it. Never narrow this predicate to shorten the list: the slot would close and its rewind point be deleted.

`EffectiveState.IsUnfinishedFlight(Recording rec)` is rewritten in v0.9.1 to use the shared classifier. The full evaluation:

```
IsUnfinishedFlight(rec) :=
    // Filter 1: visible, committed recording
    rec is in ERS                                                  // §1
    AND rec.MergeState in { Immutable, CommittedProvisional }       // §2

    // Filter 2: controllable subject at chain HEAD
    AND chainHead.IsDebris == false                                 // §3

    // Filter 3: matching RP with an open slot, with per-RP-context leaf check
    AND exists RP, exists slot in RP.ChildSlots such that:
        // Slot resolution -- v0.9.0 logic, unchanged shape
        slot.EffectiveRecordingId(supersedes) == rec.RecordingId
        AND (rec.ParentBranchPointId == RP.BranchPointId
             OR rec.ChildBranchPointId == RP.BranchPointId)
                                                                    // §4
        // Slot-open gate: open iff the slot's effective tip is CommittedProvisional
        AND slot.EffectiveTip.MergeState == CommittedProvisional    // §5

        // Per-RP leaf gate
        // The vessel's real tip: chain hops, switch continuations, and
        // (section 1.6) the vessel's own EVA + same-vessel Board, walked from
        // the slot stretch's head so every stretch member agrees
        AND let walk     = WalkSlotVessel(StretchHead(rec, slot))
        AND let chainTip = walk.Tip
            (chainTip.ChildBranchPointId == null
             OR chainTip.ChildBranchPointId == RP.BranchPointId)    // §6
        // section 1.6 rule 2: an own-EVA kerbal who joined a foreign vessel
        AND NOT walk.HasForeignJoin                  // evaCrewJoinedForeignVessel

        // Outcome gate
        AND TerminalOutcomeQualifies(chainTip, slot, RP)            // §7

        // Value gate (section 2.12 Rule 1). Run inside
        // every qualifying arm of TerminalOutcomeQualifies (crashed,
        // stashedStableLeaf, stableLeafUnconcluded, the focus override), as
        // the ScienceEarning-only recording-action check it replaced was,
        // so the verdict reason stays recordingAction:<Type>:<ActionId>.
        AND NOT RetireSetHoldsSealingRow(slot)                      // section 2.12

TerminalOutcomeQualifies(chainTip, slot, RP) :=
    let kerbal   = !string.IsNullOrEmpty(chainTip.EvaCrewName)
    let terminal = chainTip.TerminalStateValue
    let isFocus  = (slot.SlotIndex == RP.FocusSlotIndex)
    let noFocusSignal = (RP.FocusSlotIndex == -1)

    // 2026-09-27 ruling (§1.5): Re-Fly is for vessel separations only.
    // An EVA kerbal never qualifies, whatever its terminal (Destroyed
    // included). Runs before the terminal is read.
    if kerbal:
        return false                          // evaNotSeparation

    if !terminal.HasValue:
        return false                          // no terminal recorded

    // Crashed always qualifies, regardless of focus/everything.
    if terminal.Value == Destroyed:
        return true                           // Crashed

    // Owner ruling Q4c: a Landed / Splashed end Parsek only predicted was
    // not flown by anyone, so it qualifies on any slot.
    if IsPredictedTouchdown(chainTip):
        return true                           // predictedTouchdown

    // Stable in-flight terminals: only non-focus slots on RPs with a
    // defined focus signal qualify. noFocusSignal short-circuits to false.
    if noFocusSignal:
        return false

    if terminal.Value == Orbiting   && !isFocus: return true
    if terminal.Value == SubOrbital: return true
        // SubOrbital qualifies regardless of focus: a suborbital arc is
        // still in flight (the vessel will crash, land, splash, or with
        // a burn reach orbit), so the slot stays open for both the focus
        // and non-focus paths. Atmospheric SubOrbital that decays into
        // the planet is reclassified to Destroyed by
        // BallisticExtrapolator / IncompleteBallisticSceneExitFinalizer
        // before commit; what reaches here is a vacuum-arc SubOrbital
        // that may circularize, decay later, or land/splash on a body
        // with terrain.

    // Landed / Splashed / Recovered / Docked: stable surface or recovered
    // terminal. The universe gave the vessel a stable conclusion. Default
    // does not include the row regardless of focus.
    return false
```

The implementation lives in a new `UnfinishedFlightClassifier` static class (§6.20). The signature matches the v0.9.0 `IsUnfinishedFlight(Recording rec)` for backwards-compatible callers, but the implementation routes through `UnfinishedFlightClassifier.Qualifies(rec, slot, rp, considerSealed: true)` after the slot+RP resolution.

### 6.20 Classifier extraction (v0.9.1)

> SUPERSEDED (collapse-seal-into-mergestate): the `considerSealed` parameter on `Qualifies` / `TryQualify` and the `slot.Sealed` gate were removed. `TryQualify` is now a shape-only predicate; the open/closed read moved to `EffectiveState.TryResolveUnfinishedFlightRaw`, which gates on the slot's effective tip `MergeState` (open iff `CommittedProvisional`). Read `considerSealed: ...` arguments and `slot.Sealed = ...` steps in this section as "the tip-`MergeState` open-check" / "set the tip recording's `MergeState`". See §2.2 and the plan `docs/dev/done/plans/collapse-seal-into-mergestate.md`.

A new file `Source/Parsek/UnfinishedFlightClassifier.cs` (or alternatively all-in-one in `EffectiveState.cs`) owns:

- `Qualifies(Recording rec, ChildSlot slot, RewindPoint rp, bool considerSealed)` — the predicate body.
- `TerminalOutcomeQualifiesInternal` (private) — the outcome gate, `TerminalOutcomeQualifies` in the pseudo-code.

The following helpers move from `UI/RecordingsTableUI.cs` into this file (or `EffectiveState.cs`):

- `TryResolveRewindPointForRecording(Recording rec, out RewindPoint rp, out int slotListIndex)`
- `IsUnfinishedFlightCandidateShape(Recording rec)`
- `IsVisibleUnfinishedFlight(Recording rec, out string reason)`

`RecordingsTableUI` becomes a consumer of the moved helpers. Other consumers (Site A and Site B-1 predicate-call paths in §6.21, plus the Seal handler in §6.24) call them from non-UI namespaces. Site B-2 reads Site B-1's verdict downstream and does not call the predicate directly; it lives in `MergeDialog` and consumes the marker + the just-classified provisional state.

### 6.21 MergeState promotion: Site A display predicate, Site B merge-close policy (v0.9.1)

Site A decides whether a newly committed original-tree recording appears in Unfinished Flights. Site B decides what happens after the player re-flies one of those slots and commits the attempt back to the timeline. The policies share the same predicate but Site B also applies merge-time conclusion and safety gates: chosen stable leaves auto-seal, terminal failures can remain retryable, while recovered/docked/boarded terminals, downstream structural/world interactions, and a sealing row in the slot's retire set (section 2.12 Rule 1) closes the slot.

**Site A: original tree commit.** `TreeCommitService.ApplyRewindProvisionalMergeStates` (`RecordingStore.cs:715-770`) extends from the v0.9.0 Crashed-only check to the broader predicate:

```
for each rec in tree.Recordings:
    if rec.MergeState != Immutable: continue
    if rec.chainHead.IsDebris: continue

    if NOT TryResolveRewindPointForRecording(rec, out rp, out slotIdx):
        continue
    var slot = rp.ChildSlots[slotIdx]

    // considerSealed=false: a freshly committed slot is never Sealed yet.
    if NOT UnfinishedFlightClassifier.Qualifies(
            rec, slot, rp, considerSealed: false):
        continue

    rec.MergeState = CommittedProvisional
    log [UnfinishedFlights] Info: CommitTree promoted rec=<rid>
        slot=<slotIdx> rp=<rpId> reason=<crashed|stableLeafUnconcluded|predictedTouchdown>
```

The existing v0.9.0 crash-only path is subsumed: `Qualifies` returns true for `terminal == Destroyed` regardless of focus.

**Site B-1: re-fly merge classifier flip.** `SupersedeCommit.FlipMergeStateAndClearTransient` resolves the RP slot, evaluates the UF predicate for diagnostics with the merge-time slot supplied as `focusSlotOverride` (§4.9), then applies the merge-close gate:

```
// Slot resolution: walk supersedes from each slot's OriginChildRecordingId
// forward; the helper returns the slot whose forward trail contains the
// queried provisional. After Phase 2 (AppendRelations) of the merge journal,
// the new {priorTip -> provisional} relation is in supersedes (per §6.22),
// so the walk reaches the provisional cleanly.
if NOT TryResolveRewindPointForRecording(provisional, out rp, out slotIdx):
    // Hard failure in DEBUG (Debug.Assert + log Error); fall back to the
    // v0.9.0 default in RELEASE for crash safety. A release-build occurrence
    // indicates a §6.22 prerequisite regression or AppendRelations bug --
    // not a recoverable runtime state.
    log [Supersede] Error: Site B-1 slot lookup failed for provisional=<rid>
        rpId=<marker.RewindPointId> originChildRec=<marker.OriginChildRecordingId>
        supersedeTargetId=<marker.SupersedeTargetId>
    Debug.Assert(false, "Site B-1 slot lookup failed")
    provisional.MergeState = (Classify(provisional) == Crashed)
                                ? CommittedProvisional : Immutable
    return

var slot = rp.ChildSlots[slotIdx]
// focusSlotOverride: the slot the player chose to Re-Fly is the
// merge-time focus regardless of rp.FocusSlotIndex. Inside the
// classifier, slotListIndex == focusSlotOverride takes the
// stableTerminalFocusSlot branch on Orbiting tips, after
// the existing static-focus and section 2.12 value-gate checks
// have run.
bool qualifies = UnfinishedFlightClassifier.Qualifies(
    provisional, slot, rp, considerSealed: false,
    focusSlotOverride: slotIdx)

// Terminal failure: Destroyed. Crashed retries keep their existing
// keep-open path so the player can retry. (An EVA kerbal never reaches
// here: the classifier rejects it as evaNotSeparation.)
bool terminalFailure =
    terminal == Destroyed

bool hasRetryBlockingPlayerAction =
    RetireSetHoldsSealingRow(slot)   // the slot's tip is the provisional now
    // section 2.12 Rule 1: any sealing row the re-fly
    // filed (every gain, contract outcome and flight-tagged spend) seals;
    // only loss rows (crew deaths and bookkeeping, crew-death and
    // vessel-loss reputation, building damage) leave the retry path open.

// Structural mutation during this Re-Fly session: any BranchPoint with
// Type in {Breakup, Undock, EVA, JointBreak} authored at UT > rp.UT
// AND not already in marker.PreSessionBranchPointIds (the snapshot
// captured at marker creation, persisted on the marker, used to filter
// out spliced-back pre-session BPs). See §4.9.
bool hasStructuralMutation =
    HasReFlySessionStructuralMutation(provisional, marker)

bool keepOpen =
    qualifies
    AND NOT hasRetryBlockingPlayerAction
    AND (terminalFailure                 // a crash stays open, checked first
         OR (NOT hasStructuralMutation
             AND safeStableRetryReason)) // stableLeafUnconcluded (a SubOrbital end),
                                         // stashedStableLeaf, predictedTouchdown

provisional.MergeState = keepOpen
    ? CommittedProvisional
    : Immutable

// Auto-seal triggers: stableTerminalFocusSlot (player-chosen slot
// reached stable terminal), structuralMutation (session authored a
// new structural BP), recordingAction (a sealing row, section 2.12),
// downstreamBp (chain tip's child BP resolves to a deeper RP), and the
// existing hard-safety terminals (Recovered/Docked/Boarded).
// Nothing more is written: the Immutable tip is the seal.

log [Supersede] Info: provisional=<rid> mergeState=<state> qualifies=<b>
    slot=<slotIdx> rp=<rpId> focusSlot=<rp.FocusSlotIndex> focusSlotOverride=<slotIdx>
    classifierReason=<reason> autoSeal=<b> autoSealReason=<reason>
```

Under the v0.9.1 auto-seal revision (section 4.9), a `stableLeafUnconcluded` reason comes out of Site B-1 only for a SubOrbital end, which stays open: `focusSlotOverride: slotIdx` reroutes the player-chosen slot's Orbiting, Landed and Splashed ends to `stableTerminalFocusSlot` and the `!keepOpen` branch. `stableLeafUnconcluded` still appears at Site A and from non-Re-Fly callers (UI display, reap eligibility), where the override is `null`. At merge time the slot therefore stays open only after a crash, a SubOrbital end or a predicted touchdown, and only without a sealing row (section 2.12). If the player wants the stable Re-Fly to remain re-flyable, they don't merge yet (Discard/Retry the Re-Fly).

**Site B-2: in-place continuation merge handling.** `MergeDialog.TryCommitReFlySupersede` consumes Site B-1's result. Under the v0.9.1 revision, clean stable in-place outcomes commit `Immutable` + auto-seal at Site B-1, so Site B-2 lets the reaper remove the RP. Safety-closed outcomes follow the same path. A crash, a SubOrbital end or a predicted touchdown without a sealing row (section 2.12) stays `CommittedProvisional` and remains retryable from the same RP.

### 6.22 Closure-helper split + invocation linearization (v0.9.1 prerequisite)

The v0.9.0 invocation stamped `marker.OriginChildRecordingId` and `provisional.SupersedeTargetId` from `selected.OriginChildRecordingId` (the slot's immutable origin). `SupersedeCommit.AppendRelations` then wrote `{slot.OriginChildRecordingId -> provisional}` for every re-fly. Multiple re-flies into the same slot produced a star-shaped graph rooted at the slot's origin. The walker `EffectiveState.EffectiveRecordingId` scans supersedes from the beginning and stops at the first match — on a star, it resolves to the oldest re-fly, missing later ones. Site B-1's slot lookup against the provisional then failed.

**Linear semantics + closure-helper split.** Marker-write change in `RewindInvoker.AtomicMarkerWrite`:

```
// Compute prior tip ONCE before the in-place vs fresh-provisional branch.
string priorTip = selected.EffectiveRecordingId(scenario.RecordingSupersedes)

// Stamp BOTH marker fields unconditionally in the shared marker-creation
// block (runs on both branches).
marker.OriginChildRecordingId = selected.OriginChildRecordingId   // unchanged
marker.SupersedeTargetId      = priorTip                          // NEW (v0.9.1)

// Guard the provisional overwrite to the fresh-provisional branch only.
// In-place branch sets provisional == null.
if (provisional != null)
    provisional.SupersedeTargetId = priorTip                      // overwrite the
                                                                  // BuildProvisionalRecording
                                                                  // value
```

Closure-helper split in `EffectiveState`:

```csharp
// New: takes an explicit root, parameterized over the existing closure
// algorithm (PID-peer expansion via marker.RewindPointUT, mixed-parent halt,
// chain-sibling expansion, all preserved). Cache key includes rootOverride.
internal static IReadOnlyCollection<string> ComputeSubtreeClosureInternal(
    ReFlySessionMarker marker, string rootOverride)
{
    // ... existing closure body, with rootOverride substituted for
    // marker.OriginChildRecordingId at the seed point.
}

// Existing public helper: thin wrapper preserving null-guard +
// cached-null-guard + defensive-copy contracts.
public static IReadOnlyCollection<string> ComputeSessionSuppressedSubtree(
    ReFlySessionMarker marker)
{
    if (marker == null)
        return Array.Empty<string>();
    var cached = ComputeSubtreeClosureInternal(
                     marker, marker.OriginChildRecordingId);
    if (cached == null)
        return Array.Empty<string>();
    return new HashSet<string>(cached, StringComparer.Ordinal);
}
```

`SupersedeCommit.AppendRelations` switches to call:

```
ComputeSubtreeClosureInternal(marker,
    marker.SupersedeTargetId ?? marker.OriginChildRecordingId)
```

`CommitTombstones` continues to receive the closure unchanged; tombstone scope correctly tracks the chain-extension's actual descendants.

Runtime ghost suppression (ghost playback engine, chain walker, ghost map presence, watch mode) continues calling `ComputeSessionSuppressedSubtree(marker)` and gets the same return value as today.

**Migration concern.** Existing saves with star-shaped supersede graphs from prior v0.9.0 Crashed chain extensions are tolerated as-is. The walker continues to pick the oldest re-fly in the star portion, then walks linearly from there. New chains extend linearly from whichever leaf the walker reached. The hybrid case (legacy star + new linear extension) is covered by §7.72.

### 6.23 Reaper rule

> Updated by collapse-seal-into-mergestate: the rule reads open/closed solely from the slot's effective chain+supersede tip `MergeState` (no `slot.Sealed` term, no `sealedSlotsContributing` counter).

`RewindPointReaper.IsReapEligible`:

```
SlotIsClosed(slot, effectiveTipRecording) :=
    effectiveTipRecording == null                        // null / orphan tip -> closed
    OR effectiveTipRecording.MergeState == Immutable     // sealed / concluded / canon

RP is reap-eligible iff (not SessionProvisional) AND every ChildSlot satisfies SlotIsClosed.
```

A tip in `CommittedProvisional` (re-flyable Unfinished Flight or stashed stable leaf) or `NotCommitted` (recorder still running) is OPEN and blocks reap. Keeping `NotCommitted` open is the live-recorder guard: never remove an RP while an active re-fly is still recording.

Logging on reap:

```
[Rewind] Info: ReapOrphanedRPs: reaped=<R> remaining=<rem>
    fileReleaseOk=<n> fileReleaseFail=<n> bpBackrefCleared=<n> contractSnapshotsPurged=<n>
```

### 6.24 The Seal handler (v0.9.1)

> SUPERSEDED (collapse-seal-into-mergestate): the original v0.9.1 design below used a separate `ChildSlot.Sealed` bit decoupled from `MergeState`. That bit (and `SealedRealTime`, the `considerSealed` classifier parameter, and the `sealedSlotsContributing` reaper counter) was removed. Open/closed is now read solely from the slot's effective chain+supersede tip `MergeState`: `CommittedProvisional` = open, `Immutable` = sealed/closed. Seal flips the tip `CommittedProvisional -> Immutable` (permanent); the step "slot.Sealed = true" below is now "set the tip recording's MergeState = Immutable". The rest of the handler (dialog, lock, SupersedeStateVersion bump, reaperImpact, logging, persist-before-reap) is unchanged. See §2.2 and the plan `docs/dev/done/plans/collapse-seal-into-mergestate.md`.

The Seal action lives on each Unfinished Flight row in the Recordings tab. (`Merge & Seal` in the merge dialog closes a slot at the merge, section 6.12.) Visual layout per section 6.25.

Handler (in a new `UnfinishedFlightSealHandler` static class or as a method on the classifier):

```
1. Spawn Seal confirmation dialog (PopupDialog.SpawnPopupDialog with
   MultiOptionDialog body, see §6.25.2). Take input lock
   ParsekUFSealDialog.

2. On Cancel: log [UnfinishedFlights] Info: Seal cancelled rec=<rid>;
   release input lock; dismiss.

3. On Accept:
   - Locate slot via TryResolveRewindPointForRecording(rec, out rp, out slotIdx).
     If lookup fails: log [UnfinishedFlights] Error: Seal could not resolve
     slot for rec=<rid>; release input lock; dismiss; show toast
     "Seal failed -- slot not found." This should not happen for a row
     that was rendered as UF.
   - var slot = rp.ChildSlots[slotIdx]
   - resolve the slot's effective tip recording (slot.EffectiveRecordingId)
   - if tip.MergeState != Immutable: tip.MergeState = Immutable; tip.FilesDirty = true
   - SealedForGood = true on the slot and on every slot, in any rewind point, with the
     same effective tip (1.0.6; ends the offer of Fly, see below)
   - Bump SupersedeStateVersion (so ERS / UF group cache invalidates).
   - Determine reaperImpact: walk all slots of rp, check SlotIsClosed for
     each; "willReap" if all closed, "stillBlocked" otherwise.
   - log [UnfinishedFlights] Info: Sealed slot=<slotIdx> rec=<rid>
       bp=<bpId> rp=<rpId> terminal=<state> reaperImpact=<willReap|stillBlocked>
   - Release input lock; dismiss; row drops from group on next frame
     because the predicate now sees the slot's tip MergeState == Immutable.
```

**Seal flips the slot's effective tip `Recording.MergeState` from `CommittedProvisional` to `Immutable`** (the single open/closed source of truth). This is permanent and never reversed in-game. See §2.2.

**Seal on a slot that is closed already (1.0.6).** The row of a safely ended ship has an `Immutable` tip, so the flip changes nothing there. The press is recorded as `ChildSlot.SealedForGood` instead, and the resolver behind the row's `Fly` refuses the slot with `sealedForGood`: both buttons leave the row for good. `MarkSealedForGood` writes it on every slot with the same effective tip: a ship that dropped two controllable parts has a slot in two rewind points, and its row falls back to the older one when the newer is reaped. A Re-Fly merge that seals its slot by itself writes it the same way, so the flight just flown is not offered again. The bit never says whether a slot is open; that is still read from the tip alone.

### 6.25 UI changes for Seal / Stash (v0.9.1)

#### 6.25.1 Layout

The Recordings table has separate **Rewind** and **Re-Fly** columns. Rewind/Forward remain in the Rewind column so launch and timeline navigation stay visible. Unfinished-Flight actions live in the Re-Fly column: UF rows and safely ended ships (section 6.25.3) show `Fly` + `Seal`.

The separate Re-Fly column is chosen over widening/overloading the Rewind cell, a kebab menu, or right-click because:
- Rewind and Re-Fly are different workflows; keeping them in separate columns keeps a stable row's `Fly` from hiding launch Rewind.
- Rows need visible `Fly` and `Seal` affordances. A menu would make the safety/cleanup path too easy to miss.
- KSP's stock UI has no strong right-click table-row precedent, and the mod already uses explicit row buttons for primary actions.

Cascade: every row in the Recordings tab gets the Rewind and Re-Fly columns. Non-UF rows leave the Re-Fly cell empty unless the row is a safely ended ship that can be flown again. Tooltip refresh on the UF group header.

The same cell appears in two more places. The Missions tab draws it in its `Interact` column at the Interact geometry (`RecordingsTableUI.DrawReFlyColumnCell`: `Fly` + `Seal` as two 48 px halves) on vessel and interval rows, in both UI complexity modes. The row that draws a stashed slot's `Fly` + `Seal` is the slot's origin, also when the optimizer cut a launch in pieces and the first piece has no branch link of its own (`IsPotentialManualStashShape`). A mission's own line and a Recordings folder keep `Rewind` while that row is an unfinished flight. The Timeline draws `Fly` + `Seal` on `UnfinishedFlightSeparation` rows and on the plain `Separation` row of a safe ship whose slot is open (`TimelineEntry.OffersReFly`, section 1.9), resolving the slot through the same `RecordingsTableUI.ResolveUnfinishedFlightRewindRoute`, and its `Re-Fly` view lists only rows whose `Fly` or `Seal` is actionable.

#### 6.25.2 Seal confirmation dialog

`PopupDialog.SpawnPopupDialog` with a `MultiOptionDialog`. Title: `Confirm: Seal Unfinished Flight`. Dialog id and input-lock id: `ParsekUFSealDialog` (`UnfinishedFlightSealHandler.DialogName` / `DialogLockId`). Body, as emitted by `UnfinishedFlightSealHandler` (`UnfinishedFlightSealHandler.cs:160`):

```
Seal "<vessel-name>" (<ending> on <date>)?

This cannot be undone. After sealing, this flight is permanently merged
to timeline in its current state.

If you might want to re-fly this flight later, click Cancel.
```

The ending is a plain word (`crashed`, `landed`, `in orbit`, ...) with its date, of the flight's current last recording; the date is left out when the game has no calendar yet. Player texts say `flight`, never `slot`: the two pre-merge lines ("Commit (don't seal) keeps this flight open for another Re-Fly. Merge & Seal closes it for good: you cannot Re-Fly this flight again."; "Auto-seal closes this flight for good: you cannot Re-Fly it again."), `Flight sealed`, `Merged, but the flight could not be sealed` (owner, 2026-12-29).

Buttons: `Seal Permanently` (destructive style, fires the seal handler), `Cancel`.

#### 6.25.3 Fly on a safely ended ship (1.0.6, owner ruling 2026-12-26)

Owner decision: the row of a ship that ended safely shows `Fly` where it showed `Stash`. The accepted cost is that the chance can no longer be kept for later: `Fly` goes with the Rewind Point, once the other pieces are sealed or re-flown.

Since 1.0.7 the same buttons, hover and dialog also serve a safe ship whose slot is OPEN but not listed (section 1.9: left in orbit while the player flew the other piece, or on an escape path). `RecordingsTableUI.ResolveReFlyColumnAction` answers `FlySealSafeEnding` for both. The bullets below on which rows and on the closed slot are about the closed one; an open slot holds its Rewind Point itself.


- **Which rows.** `RecordingsTableUI.TryResolveSafeEndingRewindPoint`: `UnfinishedFlightClassifier.TryResolveStashableRewindPointForRecording` (visible, a slot in a live Rewind Point, not stashed, not `SealedForGood`, excluded only as a stable terminal, a spawnable terminal that was not recovered later, no sealing row) and the one-row-per-slot rule that Unfinished Flights use (`EffectiveState.ClassifySlotRowAnchor`): a launch cut in pieces shows the buttons on one row only.
- **Fly does not open the slot.** The invoke gate asks for no open tip (`RewindInvoker.SlotIsSealed`), so nothing is written before the flight. A Discard therefore leaves the row as it was, and a merge follows section 4.9: a safe ending seals the slot and marks it `SealedForGood`; a crash replaces the good ending and leaves the slot open for another try.
- **A crash merged over a cut launch.** The merge cuts a launch that began before the separation: its first piece stays visible and draws the slot's row, and only the piece with the good ending is superseded. The row is then judged by the Re-Fly that left the slot open (`UnfinishedFlightClassifier.HoldsOpenReFlight`), so it enters Unfinished Flights and the Timeline's `Re-Fly` view like any crashed ship. When that Re-Fly has a rewind point of its own (it dropped another ship before it crashed), its own row carries the buttons and the first piece shows none (`endingReplaced`).
- **An attempt that recorded nothing.** Merged right after it started, it replaces nothing, so it seals nothing either and `Fly` stays (`SupersedeCommit.SlotHoldsAttempt`, log `Auto-seal skipped`).
- **What the player is told.** The Re-Fly dialog's text opens with `This ship ended safely: it landed. If you merge the new flight, it replaces that ending, even if the ship crashes this time.` (`it splashed down`, `it stayed in orbit`, `it was on an escape path`; `RewindInvoker.ComposeReFlyAdvisoryBody`). The log line carries `replacesSafeEnding=`.
- **The point outlives its own load.** With every slot closed, the sweep of the load that starts the Re-Fly would delete the Rewind Point the session still needs, so `RewindPointReaper.ReapOrphanedRPs` keeps the point of a Re-Fly that is starting.
- **What is left of Stash.** The `Stashed` slot state, its save keys and `UnfinishedFlightStashHandler.TryStash` stay, for slots stashed in older saves and for the `StashSlot` test command, which lanes use to hold a Rewind Point.

### 6.26 Unfinished Flights group tooltip refresh (v0.9.1)

The group draws in the Recordings tab under the name `Unfinished Flights` (`UnfinishedFlightsGroup.GroupName`), and its header tooltip (`UnfinishedFlightsGroup.Tooltip`) reads:

> Crashed or falling flights to re-fly from their separation. Only flights that earned nothing after it are listed. Fly takes control at the separation; Seal closes the flight for good.

The middle sentence is section 2.12's (Rule 1): it tells the player why a crashed flight that earned something is missing. The whole text stays inside the single-line Recordings help-strip budget (`TooltipEchoBudgetTests.UnfinishedFlightsGroupTooltip_FitsTheRecordingsStrip`), which is why the older wording ("Vessels and kerbals you may want to re-fly - crashed, abandoned in orbit, stranded on a surface") was shortened rather than extended; an EVA kerbal is never offered anyway (section 1.5).

---

## 7. Edge Cases

Each entry: scenario / expected behavior / shipped status. Status codes: **Shipped (test)** = dedicated unit / integration test; **Shipped (integration)** = covered by multi-test wiring or in-game test; **Deferred (v1 limitation)** = explicitly not in v1, documented; **N/A** = design evolved out. Test names name `*.cs` test classes in `Source/Parsek.Tests/`.

### 7.1 Single-controllable split
No RP. Debris path unchanged. **Shipped (test)**: `MultiControllableClassifierTests`.

### 7.2 Three or more controllable children at one split
One RP with N ChildSlots + N entries in each PID map. Player iterates through the slot rewind buttons. **Shipped (test)**: `RewindPointRoundTripTests` + `RewindPointAuthorTests`.

### 7.3 Scene-transition during deferred save
§6.6 step 1 of the deferred coroutine re-checks the scene guard; if we left FLIGHT, `RollbackBegin` removes the RP and clears the BranchPoint back-reference. Log `[RewindSave] Warn: Aborted mid-coroutine: scene=<loaded>`. **Shipped (test)**: `RewindPointAuthorTests`. A scene exit requested before the deferred frame (the coroutine dies with the scenario) writes the quicksave synchronously from `ParsekFlight.OnSceneChangeRequested` instead (§6.6, todo RP-QUICKSAVE-LOST-ON-IMMEDIATE-SCENE-EXIT). **Shipped (test)**: `RewindPointAuthorTests.SceneExit_*`.

### 7.4 Partial PidSlotMap failure at split
One slot's lookup fails at split time; RP still created with partial maps. The affected slot is marked `Disabled = true` with reason `no-live-vessel`; other slots usable. Log `[Rewind] Warn: Slot <i> disabled: no live vessel`. **Shipped (test)**: `RewindPointAuthorTests`.

### 7.5 Invoking RP while a re-fly is active
UI + CanInvoke gate rejects with `"Another Re-Fly is running. Merge or discard it first."`. No nested sessions in v1. **Shipped (test)**: `RewindTests` (precondition matrix).

### 7.6 Re-fly target with BG-recorded descendants
SessionSuppressedSubtree includes descendants (forward-only closure). Merge step 2 adds supersede relations for each descendant. **Shipped (test)**: `SessionSuppressionWiringTests` + `SupersedeCommitTests`.

### 7.7 Cross-tree dock during re-fly
Station `S` from a different tree's Immutable recording is real at its chain tip. The re-fly can physically dock. Dock event is added to the re-fly's recording. No cross-tree merge; S's tree is not modified. **Acceptable v1 limitation**: no dedicated in-game test for cross-tree dock; covered by `InvokeRPStripAndActivateTest` behavior when a docked station is present.

### 7.8 Non-Parsek stock vessel interaction
Standard — the stripper leaves unrelated vessels alone (§6.9 step 4). **Shipped (test)**: `PostLoadStripperTests`.

### 7.9 Visual divergence for cross-recording stock vessel
Ghost-B recorded a dock with S at UT=X; the live re-fly also docks with S at UT=X-100 and moves S. This cannot happen any more: a committed flight still uses S, so S is held as a ghost during the session (section 2.12 Rule 3, section 7.83) and the re-fly can neither dock with it nor move it.

### 7.10 EVA duplicate on load
Strip detects a kerbal present in EVA form AND in a source vessel's crew. Canonical live location is the selected child's crew manifest; dedup via KSP crew removal. **Shipped (integration)**: KSP's own reload logic handles the dedup; the stripper's ghost-ProtoVessel guard + left-alone path cover the remaining cases.

### 7.11 Nested session-provisional cleanup on parent discard
Nested RP's `CreatingSessionId` matches the discarded session; load-sweep spare-set logic removes it. **Shipped (test)**: `LoadTimeSweepTests`.

### 7.12 F5 mid-re-fly + quit + load
Marker validates; all session-tagged recordings AND RPs spared; re-fly resumes. Atomic §6.10 write means no save can capture an intermediate state. **Shipped (integration)**: in-game `F5MidReFlyResumeTest`.

### 7.13 Contract supersede retires old-branch contract rows
**Unreachable under section 2.12:** a `ContractComplete` is a sealing row, so a flight that completed a contract after its separation is not offered for a Re-Fly. The text below is the shipped behaviour, kept for the patcher contract it documents (the same patch path still runs for a tree discard). BG-crash completed contract X. Player re-flies, merges. The old `ContractComplete` action is tombstoned, disappears from ELS, and the post-tombstone patch removes unsupported active stock contract state plus terminal stock state only for the explicit tombstoned Parsek contract id. Terminal preservation is outcome-aware, so a surviving retry failure/cancel for the same contract id does not preserve the old completed stock row. A retry completion can then be credited from the surviving branch subject to normal once-ever and deadline rules. **Shipped (integration)**: `TombstoneEligibilityTests` and `PatchContractsPreservationTests`. The in-game `ContractTombstonesAcrossSupersedeTest` no longer drives this path (it skipped on every host because the state is unreachable); since 2026-10-24 it asserts section 2.12 in a live session: no contract row in the merge's retire set, and no stock Active contract accepted after the session clock.

### 7.14 Contract failed by BG-crash; re-fly succeeds
**Unreachable under section 2.12:** a `ContractFail` is a sealing row (during a session stock already holds the contract as failed, so the re-fly could never fail it again and retiring the old failure would erase its penalty for good). A booster whose crash failed a contract is not re-flyable. Shipped behaviour, kept for the patcher contract: BG-crash failed contract X. The old `ContractFail` action is tombstoned with the old subtree. The contract patcher removes unsupported terminal stock state only for that explicit tombstoned Parsek contract id when the surviving ledger no longer carries a compatible fail/deadline-expired outcome, so a retry can supply the canonical result without erasing unrelated stock finished history.

### 7.15 Milestone earned by superseded recording
**Unreachable under section 2.12:** a `MilestoneAchievement` is a sealing row. It had to be: during a session stock already counts the milestone as achieved (the invoke walk replays the whole ledger), so the re-fly cannot earn it again, and the merge used to retire the original, losing the reward (the LAB-10 log shows `set achieved 'Kerbin/Science'` followed by `cleared achieved`). Shipped behaviour: the old milestone action is tombstoned with the old subtree. The milestone/repeatable-record patch path rebuilds authored progress from the surviving ledger state.

### 7.16 Kerbal death + recovery
Still the case Re-Fly exists for (section 2.12 keeps deaths in the loss class). `KerbalAssignment`-to-Dead + bundled `ReputationPenalty` tombstoned at merge; the death penalty goes through the loss swap (section 2.12 Rule 2), so a re-fly that loses more crew than the original keeps the original's reputation penalty instead of a larger one. Stock charges per kerbal, so a flight files one `ReputationPenalty` per captured loss, at its own UT, never for more kerbals than it lost (`KerbalDeathRepPenalty.Decide`; one event can hold several deaths, counted in its `hits` detail); a loss on a ship of the flight the player was not flying is filed on that ship's recording when the recording is new in the commit, lost every kerbal the event names and ends at that moment, else it stays with the ship flown (`KerbalDeathRepPenalty.FindShipOfTheDead`); the last one is screened with the death row, an earlier one at its own UT, so a loss before the rewind point is not refunded. `CrewReservationManager.RecomputeAfterTombstones` re-derives; kerbal returns to active. **Shipped (integration)**: `CrewReservationRecomputeTests` + in-game `KerbalRecoveryOnSupersedeTest`.

### 7.17 Re-fly crashes; player merges
Re-fly commits as `CommittedProvisional` with `TerminalKind = Crashed` per `TerminalKindClassifier`. Supersede relation appends (`A → A'`). A' satisfies `IsUnfinishedFlight` only if A' filed no sealing row (section 2.12: a crash after a science transmission, a milestone or a contract result seals). Player CAN invoke RP again to try once more. If A' lost more reputation than A (more crew killed), the loss swap keeps A's reputation penalty (section 2.12 Rule 2). **Shipped (integration)**: in-game `MergeCrashedReFlyCreatesCPSupersedeTest`.

### 7.18 Re-fly reaches stable outcome; player discards at dialog
Provisional discarded; marker cleared; original BG-crash remains Unfinished; RP durable. **Shipped (integration)**: the discard path drops the provisional via `RecordingStore.RemoveCommittedInternal` + `ActiveReFlySessionMarker = null`.

### 7.19 Simultaneous multi-controllable splits
Two independent RPs; two quicksave writes serial through KSP. **Shipped (integration)**: `RewindPointAuthorTests` (deferred-one-frame ensures serialization through KSP's save pipeline).

### 7.20 F9 during re-fly
Standard quickload + auto-resume. Marker validates against the loaded state; if consistent, the session continues. **Shipped (integration)**.

### 7.21 Warp during re-fly
Standard Parsek warp. Not a new code path.

### 7.22 Rewind click during scene transition
CanInvoke returns `"Scene transition in progress - please wait"`. **Shipped (test)**: `RewindTests`.

### 7.23 Two children crash at same location
Independent rewinds via independent RPs.

### 7.24 Re-fly vessel with no engines
Allowed. The rewind only restores a quicksave state.

### 7.25 Drag Unfinished Flight into manual group
Moot since the manual folders were removed (owner ruling 2026-12-09, todo MANUAL-FOLDERS-REMOVED): there is no group picker to drag into. It was `GroupPickerUI.CanAddToUserGroup` (reject with a toast), tested by `UnfinishedFlightsDragRejectTests`, both deleted.

### 7.26 Mod-modified joint-break / destruction
Classifier is `ModuleCommand`-based; mods that add alternative controller-like parts may not be seen. **Deferred (v1 limitation)** outside stock parts.

### 7.27 High physics warp at split
Forced to 0 during save (`RewindPointAuthor.ExecuteDeferredBody` step 2). **Shipped (integration)**: in-game `WarpZeroedDuringSaveTest`.

### 7.28 Disk usage diagnostics
Settings → Diagnostics shows total RP disk usage with a 10-second cache. **Shipped (test)**: `DiskUsageDiagnosticsTests`.

### 7.29 Mod part missing on re-fly load
Deep-parse precondition (`RewindInvoker.CanInvoke` step 6) walks the quicksave's PART nodes through `PartLoader.getPartInfoByName`. Any missing part disables the `Fly` button and names the parts, but does not mark the RP `Corrupted`: it says nothing about the file, and the point works again once the mod is back (2026-12-22, todo MISSING-MOD-DISABLES-REWIND-POINT; until 1.0.5 the mark was permanent). A load drops the mark older versions left on a point whose file is still named and which has a usable slot (`ParsekScenario.DropRecheckableCorruptedMarks`); the gate marks a damaged file again. The spawn of a ship at the end of its recording follows the same rule (`parsek-flight-recorder-design.md` 13.1). **Shipped (test)**: `RewindTests` precondition matrix.

### 7.30 Cannot hide Unfinished Flights group
`GroupHierarchyStore.CanHide` denies. UI hide checkbox is not drawn for the virtual group. **Shipped (test)**: `UnfinishedFlightsGroupCannotHideTests`.

### 7.31 Non-crashed BG sibling — focus vs non-focus (v0.9.1 contract)
Terminal kind classifies as `Landed` / `Orbiting` / `SubOrbital` / `InFlight` via `TerminalKindClassifier`. v0.9.1's broadened predicate splits this case in two. "True" below means the slot is open; whether it is also listed is section 1.9:

- **Focus-continuation slot** (`slot.SlotIndex == RP.FocusSlotIndex`) reaching `Landed` / `Splashed` / `Orbiting`: `IsUnfinishedFlight` returns **false**. The recording does NOT enter the Unfinished Flights group and the slot is closed from the start - this slot is the player's continued mission. The recording plays back from its committed trajectory and the end-of-recording spawn puts the real vessel where it actually ended up. The ship's own row shows `Fly` + `Seal` while the Rewind Point exists (section 6.25.3), for the player who decides afterwards to fly it again.
- **Non-focus slot** reaching `Orbiting` / `SubOrbital`: `IsUnfinishedFlight` returns **true** under the v0.9.1 stable-leaf contract (the 4-probe deploy case in §4.4, the upper-stage-left-coasting case in §4.5). Site A promotes the recording to `CommittedProvisional` and the row shows `Fly` + `Seal`; it appears in Unfinished Flights only when it is falling (`SubOrbital` and no escape). `Landed` / `Splashed` / `Recovered` / `Docked` / `Boarded` non-focus terminals still return false (stable conclusion, not listed); a `Landed` / `Splashed` one shows `Fly` + `Seal` on its own row (section 6.25.3).
- **Any slot** ending `SubOrbital` (still in flight, `stableLeafUnconcluded`), or `Landed` / `Splashed` where Parsek only predicted the touchdown (`predictedTouchdown`, owner ruling Q4c; `parsek-recording-finalization-design.md` edge cases 27, 28 and 38): returns **true**, the focus slot included. All are listed except a `SubOrbital` on an escape path.
- **EVA kerbal** (`EvaCrewName != null`): never qualifies, whatever its terminal (`evaNotSeparation`, section 1.5 / section 4.6).
- **Legacy / no-focus-signal RPs** (`FocusSlotIndex == -1`): conservatively short-circuit Orbiting / SubOrbital to false (the focus signal is missing), preserving v0.9.0 Crashed-only behavior on pre-feature saves.

Corollary: if a sibling that **should** have been destroyed shows up with a non-crashed terminal (e.g. a booster left behind on reentry but misclassified `Orbiting`), the bug is in the terminal-state classifier, not the UF predicate. The scene-exit finalizer (`IncompleteBallisticSceneExitFinalizer` / `BallisticExtrapolator`) is the usual suspect; its `[Extrapolator]` log tag traces the decisions. A `Start: body=… alt=-<large>` preceded by `PatchedConicSnapshot: solver unavailable` (NullSolver) means KSP has already invalidated the vessel, and the extrapolator now short-circuits to `TerminalState.Destroyed` via `ExtrapolationFailureReason.SubSurfaceStart` rather than silently horizon-capping to Orbiting. Fixing the classifier upstream restores the Crashed Unfinished Flights entry automatically — do not work around it by further broadening the UI predicate.

### 7.32 Classifier drift across Parsek versions
Old RPs retained; no reclassify. `[Rewind] Verbose` notes the mismatch.

### 7.33 Rename / hide on Unfinished Flight row
Rename is a vessel name decision (`VesselNameStore`). Archive is refused with the message "Cannot archive '<name>': it is an Unfinished Flight. Fly it again or press Seal first." **Shipped (test)**: `RenameOnUnfinishedFlightTests`.

### 7.34 Corrupted quicksave on invocation
RP marked Corrupted via `HandleQuicksaveMissing` at CanInvoke time (file missing) or via `PartLoaderPrecondition.MarkCorrupted` (damaged file / parse failure; missing parts do not mark, 7.29). The `Fly` button is disabled with the precondition reason. **Shipped (test)**: `RewindTests`.

### 7.35 Auto-save concurrent with RP save
One-frame defer + root-save-then-move + KSP's serial save pipeline. Auto-save is blocked during the synchronous `GamePersistence.SaveGame` inside the deferred body. **Shipped (integration)**.

### 7.36 Rewind while unrelated new mission in-flight
CanInvoke gate rejects if a session is already active. A mission being flown outside any session goes on the timeline first, as flown so far, or is dropped when it never left the pad; where KSP refuses to switch ships (in the air, under thrust, moving over the ground, about to crash, on a ladder) the Re-Fly does not start and KSP's own sentence is shown (owner ruling 2027-01-01; one rule with the Rewind and the Warp to time, recorder design 14.1). When that flight on the timeline would close the picked separation (it docked with the ship, used it or flew its kerbal), nothing is saved and the seal's reason is shown. A Restart leaves only the cancelled attempt, which is never saved. **Shipped (unit)**: `LeaveFlightSettleTests`, `ReFlyStartWaitingFlightTests`.

### 7.37 Pre-existing vessel reservation conflict during re-fly
`CrewReservationManager.IsLiveReFlyCrew` carve-out exempts the live re-fly crew from reservation lock for the session duration. **Shipped (test)**: `SessionSuppressionWiringTests` + in-game `KerbalDualResidenceCarveOutTest`.

### 7.38 Strip encounters ghost ProtoVessel
`PostLoadStripper.Strip` step 1 ghost guard via `GhostMapPresence.IsGhostMapVessel`. **Shipped (test)**: `PostLoadStripperTests`.

### 7.39 Strip encounters unrelated committed real vessel
Step 4 left-alone path. Log `[Rewind] Verbose: Strip leaveAlone: unrelated v=<pid>`. **Shipped (test)**: `PostLoadStripperTests`.

### 7.40 SessionSuppressedSubtree with mixed-parent descendant
Closure halts at the mixed-parent node. Descendant stays in ERS. **Shipped (test)**: `EffectiveStateTests` (mixed-parent halt case).

### 7.41 Null-scoped action in supersede scope
Supersede tombstones only attach to actions whose `RecordingId` is in the supersede subtree. Null-scoped actions (deadline `ContractFail`, stand-in generation, etc.) are not subtree-owned and stay in ELS. They are not in any retire set, so they never seal a slot either (section 2.12). **Shipped (test)**: `TombstoneEligibilityTests`.

### 7.42 KSC action during active re-fly
Player doesn't typically leave flight during re-fly. If a KSC action fires (mod or edge case), it's added to the ledger with null `RecordingId`; not in supersede scope; stays ELS. It also survives a Discard, which removes only rows tagged to the attempt (section 2.12 Rule 3). **Shipped (integration)**.

### 7.43 Chain extends through multiple merged crashes
Each `CommittedProvisional Crashed` merge extends the supersede chain. `EffectiveRecordingId` walks forward through all relations. Unfinished Flights moves along with the chain's tip. **Shipped (test)**: `ChildSlotEffectiveRecordingIdTests` exercises the forward walk through 0/1/2/3-length chains; the chain-extension flow over multiple merges is covered by the in-game `MergeCrashedReFlyCreatesCPSupersedeTest` matrix.

### 7.44 Vessel-destruction rep penalty
Original BG-crash had a vessel-destruction rep penalty (not kerbal-death; just "vessel blew up"). Broad reviewed-career tombstones now retire recording-owned `ReputationPenalty` actions in the superseded subtree, including vessel-destruction penalties. Under section 2.12 a vessel-destruction penalty (source `Other`) is a loss row: it does not seal, and it goes through the loss swap. Null-scoped reputation penalties are still not subtree-owned and stay in ELS. **Shipped (test)**: `TombstoneEligibilityTests`.

### 7.45 Merge interruption recovery
Journaled commit + finisher triggered by journal presence on load, regardless of marker state. Five distinct crash windows covered. **Shipped (test)**: `MergeCrashRecoveryMatrixTests` + `MergeJournalOrchestratorTests` + in-game `MergeInterruptionRecoveryTest` / `JournalFinisherMarkerPresentVariantTest`.

### 7.46 EffectiveRecordingId walk direction + orphan handling
Walks forward via `RecordingSupersedes`. Cycle detection via visited set (`EffectiveState.cs:88`). One-sided orphan relation (new endpoint missing) is treated as a chain terminator at prior node and logs Warn. Fully orphaned rows are removed by load-time sweep before they can warn forever. **Shipped (test)**: `EffectiveStateTests` + `ChildSlotEffectiveRecordingIdTests`.

### 7.47 Orphan supersede relation on load
Step 4 of load sweep logs Warn and retains one-sided orphans; fully orphaned rows (`oldResolved=false && newResolved=false`) are removed because neither endpoint can affect effective state. Walk treats retained one-sided orphans as terminators. **Shipped (test)**: `LoadTimeSweepTests`.

### 7.48 Immutable-merged re-fly — player wants to retry anyway
They cannot. `Immutable` seals the slot. The same holds for a slot sealed by section 2.12's value gate (the original flight or the re-fly earned something): the earning may already have paid for something later, and re-flying it away is the paradox the gate exists to prevent. To retry, the player loads a save made before that merge (a load restores the save exactly, section 6.16). `TreeDiscardPurgeTests` covers the purge of a discarded pending tree.

### 7.49 4-probe deploy from a Mun mothership (the canonical v0.9.1 stable-leaf case)
Mothership is focus → Immutable. 4 probes are non-focus, terminal Orbiting → 4 CP slots → `Fly` + `Seal` on 4 rows, none listed (section 1.9); of four probes of which two crash, those two are listed. RP stays alive while any probe slot is unsealed. Unit: `UnfinishedFlightsListRuleTests`; lanes RF-37 (one staging) and RF-38 (four undocks). **Shipped (in-game test)**: end-to-end coverage in `RuntimeTests` (Mun-mothership-deploy → fly probe #2 → land → merge → slot closure + supersede chain extension).

### 7.50 Auto-parachute booster, focus on upper stage
Booster non-focus, terminal Landed -> not UF (a flown landing returns false from `TerminalOutcomeQualifies`; one Parsek only predicted qualifies, section 7.31) -> Immutable. Upper stage is focus, terminal Orbiting -> not UF (focus exclusion) -> Immutable. RP reaps cleanly. **Critical regression guard test** (largest-impact failure mode of an over-broad predicate).

### 7.51 Inverted: focus on booster, upper stage left orbiting
Booster is focus, terminal Landed → not UF → Immutable. Upper stage non-focus, terminal Orbiting → open (CP), not listed (section 1.9). RP stays alive while upper-stage slot is unsealed.

### 7.52 Stranded EVA kerbal (alive)
EVA kerbal terminal Landed (or Splashed for water) on a body, `EvaCrewName` non-null. Not UF (`evaNotSeparation`, 2026-09-27 ruling, §1.5): no EVA Rewind Point is authored, and a legacy one loads best effort without surfacing (section 7.68). The player uses F9 or Discard. **Shipped (test)**: `UnfinishedFlightsMembershipTests.EvaKerbalUnderRp_NeverMember`.

### 7.53 EVA kerbal reboards
Board BP fires. Not UF: an EVA kerbal never qualifies (`evaNotSeparation`, section 1.5), so the old leaf-gate reasoning (the Board BP is downstream of the matching RP's BranchPoint) is no longer the operative reject. The VESSEL he re-boarded is another matter: when it is the separated vessel of a staging / undock slot, that slot walks through the EVA and the re-board to the vessel's real tip (section 1.6). A Board into a different vessel blocks the slot (`evaCrewJoinedForeignVessel`). **Shipped (test)**: `ReFlyThroughEvaTests`.

### 7.54 Dead EVA kerbal
Terminal `Destroyed`. Not UF: the EVA gate runs before the Crashed branch (`evaNotSeparation`, section 1.5). A kerbal death on EVA is recovered with F9 or Discard, not a Re-Fly of the kerbal - unless he went EVA from a separated vessel whose slot is open: re-flying that vessel from its separation rewrites the EVA and tombstones the death (section 1.6), and only then does the Kerbals window's Lost hover offer the Re-Fly way back. **Shipped (test)**: `TreeCommitTests.CommitTree_EvaKerbalUnderLegacyEvaRewindPoint_NeverPromoted`.

### 7.55 Breakup-survivor active parent, terminal Crashed
Survivor V's chain TIP terminal Destroyed. Crashed branch returns true regardless of focus. UF. v0.9.0 behavior preserved exactly.

### 7.56 Breakup-survivor active parent, terminal Landed
Survivor V's chain TIP terminal Landed. A flown landing returns false from `TerminalOutcomeQualifies`. Not UF. RP reaps when other slots close. v0.9.0 behavior.

### 7.57 Breakup-survivor active parent, terminal Orbiting, focus slot
Survivor V is FocusSlot, terminal Orbiting → not UF (focus exclusion). Player loses access to re-fly the breakup moment via UF by default, but the row shows `Fly` while the backing RP still exists (§6.25.3). The origin-only fallback from §4.8 does not bypass focus exclusion; it only restores the missing RP-slot link when the slot would otherwise qualify.

### 7.58 Cross-tree dock during stable-leaf re-fly
Re-flown probe docks with another tree's station. Dock BP fires; probe-re-fly's chain TIP gets `ChildBranchPointId = dockBp.Id`. Per-RP leaf gate fails. Site B-1 sees the downstream structural/world interaction → `TerminalOutcomeQualifies` returns false → Immutable, auto-sealed. AppendRelations closure walk (rooted at SupersedeTargetId) is tree-scoped and halts at the mixed-parent BP; station's tree unaffected.

### 7.59 Re-fly a stashed probe, end in Mun orbit
Re-fly merge under the v0.9.1 auto-seal revision (§4.9): Site B-1 calls the classifier with `focusSlotOverride: slotIdx`. The chain tip is Orbiting and the slot the player chose to fly equals the override, so the classifier returns `classifierReason=stableTerminalFocusSlot`. `ShouldKeepReFlySlotOpenAfterMerge` exits at `!classifierQualifies` with `closeReason=ClassifierClosed/stableTerminalFocusSlot`; the provisional tip commits `MergeState=Immutable` (the slot is sealed). Supersede still appends `{priorTip -> provisional}` so the timeline points at the new recording. The row drops from UF. The player intentionally engaged this slot to fly it; the merge concludes the engagement. If the player wants the stable-orbit retry to remain open, they don't merge — they Discard or Retry the Re-Fly. The variant where the re-fly also earned something (credited science, funds, reputation, a milestone, a contract outcome, a recovery) follows the same Immutable + auto-seal path through the `recordingAction:*` reason (the section 2.12 value gate fires before the focus override branch; it reads the attempt's own retire set, so the replaced flight's rows no longer decide it). KSC-scene player decisions (`ScienceSpending`, `ContractAccept`, `KerbalHire`, `FacilityUpgrade`, ...) carry no flight-recording tag in practice, so they are in no retire set; only loss rows (a kerbal death, its reputation penalty, a destroyed facility) stay non-sealing.

### 7.60 Re-fly an auto-included stable-leaf probe, end Landed
The chain tip is Landed (a stable conclusion) and the slot the player chose to fly equals `focusSlotOverride`. Under the v0.9.1 focus-override contract, `IsReFlyOverrideStableTerminal` accepts `{Orbiting, Landed, Splashed}`, so Site B-1's classifier returns `classifierReason=stableTerminalFocusSlot`; the provisional tip commits `MergeState=Immutable` (the slot is sealed). The row drops from UF and the rewind point reaps once all sibling slots are closed. Re-fly merges from non-Re-Fly call sites (`focusSlotOverride=null`) still fall through to the existing `terminal != Orbiting && terminal != SubOrbital` branch and return `stableTerminal` without auto-seal - used by `EffectiveState.IsUnfinishedFlightCandidate`, the natural scene-exit promotion path, and reap-eligibility checks. Any sealing row (section 2.12) still fires ahead of the override and reports `recordingAction:*` + auto-seal. Manual-Stash variant: a stashed slot Re-Fly to Landed routes through the same `stableTerminalFocusSlot` close reason because the override precedes the stashed-keep-open branch by design.

### 7.61 Re-fly a stashed stranded EVA kerbal (retired 2026-09-27)
No longer reachable: an EVA kerbal is never stashable or re-flyable (§1.5). A Re-Fly session a player started on a legacy EVA Rewind Point before upgrading still concludes: the classifier returns `evaNotSeparation` and Site B-1 closes the slot.

### 7.62 Player Seals a UF row
The slot's effective tip flips to `Immutable`; row drops from group; reaper runs (RP removed if all sibling slots are also closed, i.e. every tip is `Immutable`). Recording trajectory unchanged; ghost playback unchanged on subsequent rewinds. **Shipped (test)**: Seal handler + reaper integration tests.

### 7.63 Player Seals a Crashed row (not a stable leaf)
Same Seal handler. The Crashed terminal originally qualified the row; Sealing closes it as "I accept the crash as canonical." Provides v0.9.0 users with a cleanup affordance they didn't have before.

### 7.64 Sealed row was never Immutable
A CP slot whose recording is in chain extension (e.g. probeReFly1 with subsequent CP attempts). Player Seals: the slot's effective tip flips `CommittedProvisional -> Immutable`, so the reaper sees it as closed. RP reaps when the other slots also close.

### 7.65 Sealed slot whose effective recording is NotCommitted
Should not occur in normal operation (NotCommitted recordings are not in ERS, so the row never appears as UF, so the player can't Seal it via the UI). If a load-time race leaves a slot's effective tip at NotCommitted, the reaper's rule (a NotCommitted tip blocks reap, §6.23) prevents the RP from being deleted. **Defense-in-depth test.**

### 7.66 Pre-feature save load — Orbiting non-focus sibling from before upgrade
Legacy RP loads with `FocusSlotIndex == -1`. `noFocusSignal` short-circuit returns false for Orbiting/SubOrbital. The legacy Immutable Orbiting sibling stays Immutable; row does not appear in UF. **Forward-only migration for vessels.** See §9.4.

### 7.67 Pre-feature save load — Crashed sibling from before upgrade
Legacy RP loads with `FocusSlotIndex == -1`. Crashed branch returns true regardless of focus. Row appears in UF as it did in v0.9.0. **Regression guard.**

### 7.68 Save load with a legacy EVA Rewind Point
No longer handled (1.0 save-format ruling, 2026-11-04): the load-time EVA RP reap is deleted. Such an RP loads best effort and never surfaces in UF (`evaNotSeparation`) and is subject only to the ordinary reaper.

### 7.69 New post-feature RP, no slot was focused at split time
RP captures with explicit `FocusSlotIndex = -1` (player was focused on an unrelated vessel outside the split). Same `noFocusSignal` behavior as legacy RPs: Orbiting/SubOrbital suppressed; Crashed qualifies. The row of such an Orbiting sibling shows `Fly` while the backing RP still exists (section 6.25.3).

### 7.70 BG-only multi-controllable split with all controllable Orbiting siblings
RP captures with `FocusSlotIndex = -1` (no focus involved). All sibling slots stay Immutable post-commit. No UF rows. RP reaps. Same outcome as legacy save case.

### 7.71 In-place re-fly merge ending Orbiting (Site B-2 behavior)
Player drives a re-fly merge through `MergeDialog.TryCommitReFlySupersede` (in-place path). Under the v0.9.1 revision, Site B-1 sees Orbiting on the chain tip with `focusSlotOverride=slotIdx` matching the merge-time slot → `stableTerminalFocusSlot` → `Immutable` (slot sealed). Site B-2 does not override; it lets the reaper remove the RP when all sibling slots are closed. Retry-blocking recording-linked actions still fire ahead of the focus override branch and auto-seal via `recordingAction:*` (unchanged).

### 7.71b In-place re-fly merge after a session-authored decouple
Player Re-Flies a stashed slot whose chain tip is stable and stages debris during the session. Under the v0.9.1 focus-override contract, the classifier reaches `stableTerminalFocusSlot` before the stashed keep-open branch, so the chosen slot closes as `Immutable` (slot sealed). The structural-mutation helper still detects the new `Breakup` BP authored at `UT > rp.UT` (and not in `marker.PreSessionBranchPointIds`) as a defensive backstop for safe-stable retry paths that do not close through the override. Pure-ablation part loss without spawning a sibling vessel does NOT trip this gate (no `BranchPoint` is authored). Destroyed in-place merges use the same gate: pure terminal failure, plus loss rows only (kerbal deaths, their reputation penalties, facility destruction), stays `CommittedProvisional`; any sealing row in the retire set closes the slot (section 2.12 Rule 1).

### 7.72 Hybrid star+linear supersede graph
Save loaded with legacy star portion `{probeOrig -> probeReFly1, probeOrig -> probeReFly2}` from a pre-§6.22 chain extension. Player invokes a new re-fly into the same slot. New invocation computes `priorTip = slot.EffectiveRecordingId(supersedes)` — the walker picks the oldest member of the star (probeReFly1) and walks linearly from there. New relation appended: `{probeReFly1 -> probeReFly3}`. Resulting graph is hybrid: star portion preserved, linear portion grows from probeReFly1. `TryResolveRewindPointForRecording(probeReFly3, ...)` returns the slot via the forward walk from slot.OriginChildRecordingId → probeReFly1 → probeReFly3. **Tolerated, no migration sweep needed.**

### 7.73 Crash-quit during a stable-leaf re-fly
Marker validates against on-disk session-provisional + RP. Session resumes. **No new state vs v0.9.0.** `MarkerValidator.Validate` extension weakly validates `SupersedeTargetId`; failure clears the field and AppendRelations falls back to `OriginChildRecordingId`.

### 7.74 Player reverts a stable-leaf re-fly mid-flight
`RevertInterceptor` 3-option dialog appears. Discard Re-fly preserves the stashed row in UF (origin RP promoted, slot still CP). **Same as v0.9.0** (the merge-close gate in §6.21 doesn't affect Discard Re-fly because the Discard path doesn't reach the merge classifier).

### 7.75 Tree discard during chain-extension state
`TreeDiscardPurge.PurgeTree` removes every RP, supersede relation, and tombstone scoped to the discarded tree. The `slot.Stashed` flag on the tree's RP slots is removed alongside the RPs (open/closed lives in the recordings' `MergeState`, which the tree-discard purge also clears). `marker.SupersedeTargetId` clears alongside the marker. **No new code paths needed in TreeDiscardPurge** — the discard already removes the parent objects.

### 7.76 Recording with no terminal state
`TerminalStateValue` is null (finalization didn't run cleanly). `TerminalOutcomeQualifies` returns false → not UF. Logged as `reason=noTerminal`. The upstream finalization-reliability contract in `parsek-recording-finalization-design.md` is responsible for ensuring this is rare.


### 7.77 Booster crashed after the upper stage earned everything (section 2.12, the purpose case)
The upper stage reaches orbit and earns the orbit milestone and a contract reward; the booster, background-recorded, crashes with no crew. The booster's retire set is empty (a crash with no crew files no row, or only a vessel-loss reputation penalty, a loss row), so it stays in Unfinished Flights. The player re-flies it to a landing and merges: the vessel-loss penalty, if any, is retired, the slot seals (`stableTerminalFocusSlot`), and recovering the landed booster later adds its value as a new earning. Every balance after the merge is at least what it was before. The upper stage's rows are never in the booster's retire set.

### 7.78 Crashed booster that earned science before it crashed (section 2.12 Rule 1)
The booster transmitted a crew report on the way down, then crashed. Its retire set holds a `ScienceEarning` (a sealing row), so it is not offered (`recordingAction:ScienceEarning:<id>`, the reason the shipped gate already gave). The same now holds for a milestone, a contract result, lab science, a recovery or any funds or reputation earning filed on the booster after the split.

### 7.79 Earn, spend at the Space Center, then try to re-fly (the bank-then-retire exploit)
A flight earns a contract reward on a background booster, the booster crashes, the player commits and spends the money on a facility upgrade, then comes back to re-fly the booster. Before the value gate the merge retired the reward and left the upgrade unpaid (funds below zero). Under section 2.12 the reward is a sealing row, so the booster was never offered. **Red-first test**: the facility upgrade case showed the negative balance before the fix and shows a sealed slot after it.

### 7.80 Re-fly kills more crew than the original (section 2.12 Rule 2)
The original crash killed one kerbal; the re-fly crashes too and kills two. Variant A (retire the original's penalty, count the re-fly's two) would lower reputation, so the merge takes variant B: the original's death penalty stays, the re-fly's two penalties are tombstoned with the re-fly as the retiring recording. The roster follows the re-fly (both kerbals dead, the original victim among them). The slot stays open (a crash that filed only losses).

### 7.81 Re-fly fails a contract the committed timeline still holds active (section 2.12 Rule 5)
Contract X was accepted before the rewind point and is still active in the committed timeline (a later committed flight completes it, or nothing resolves it yet). During the session stock holds X active, the re-fly's vessel is destroyed and stock fails X. The failure's penalty lands earlier than anything in `L`, and a later committed completion of X would pay nothing, so funds or reputation drop at some UT. The dominance check refuses the merge when the merge dialog opens (`[LedgerSwap] Info: Merge dominance check ... result=refuse pool=Funds ...`), before the tree commits; the dialog explains it and offers Discard, which removes the failure row (section 2.12 Rule 3). A contract the committed timeline already completed or failed before the session's UT is terminal in stock during the session and cannot be failed again.

### 7.82 Player tries to switch away during a re-fly (section 2.12 Rule 3)
`]`, map Switch-To, Tracking Station Fly, a KSC marker Fly, an alarm's Jump button, Kerbal Engineer's "Switch to Target", a click of Easy Vessel Switch, Haystack's Go or Kerbal Alarm Clock's "Jump to Ship" to any vessel other than the re-flown vessel and its own crew on EVA is refused, with a `[ReFlySession] Info: Switch refused` line. The map menu's Switch To and both Fly buttons are greyed for such a vessel and say why on hover. Going EVA from the re-flown vessel, boarding it again, and switching between the vessel and that kerbal stay allowed. A probe the re-fly itself decoupled is refused too; it keeps its session rewind point and can be re-flown after the merge.

### 7.83 Rewind point brings back a vessel the committed future uses (section 2.12 Rule 3)
Vessel V was live at the rewind point (UT 1000), a committed recording flies it from UT 1500 and recovers it later for 50k. The strip hands V to the claimed-vessel hold (section 6.9 step 5): a hold ghost in its rewind-save shape until UT 1500, then the recording's ghost until the recovery. Its recovery rows stay, and the player cannot dock with, board or recover V during the session. Before the fix (2026-10-20) Step 3b tombstoned V's recovery rows at invoke, so a facility upgrade that recovery paid for went unpaid, and the tombstones stayed after a Discard. **Red-first test**: the Step 3b example (20k start, +50k recovery, -65k upgrade, re-fly of another split) read -45k after a Discard before the fix.

### 7.84 Deadline contracts during a session (section 2.12 Rule 3)
A contract with a deadline after the session's UT, and after every committed row, stays active in stock during the session. One whose deadline a committed row walks past expired in the committed timeline: the session walk fails it at the deadline with its penalty, as every other walk of that ledger does. Before the fix (2026-10-20) the invoke walk passed its `double.MaxValue` horizon as the deadline clock, so every deadline contract read as expired, a synthetic failure was charged in the session's pools, and the contract left stock's active list until the merge walk restored it. **Red-first test**: a unit cell on `ContractsModule.PrePass` with a horizon past the deadline and a clock before it.

### 7.85 Existing save with an open slot that holds value (section 2.12 Migration)
A save made before the change has a crashed booster in Unfinished Flights whose flight earned a milestone. On load the sweep concludes its tip `Immutable` (`[LoadSweep] Value-sealed slots ...`), the row leaves Unfinished Flights, and the reaper can delete its rewind point once every slot is closed. A deficit an earlier merge already wrote stays; nothing is repaired.

---

## 8. What Doesn't Change

- **Flight-recorder principle 10** (additive-only recording tree). Enforced rigorously: supersede is a relation, not a field; tombstones are append-only; no field on a committed Recording is written post-commit except the ones section 2.2 names; supersede relations are deleted only by the few paths section 2.2 names.
- **Single-controllable split path.** Unchanged.
- **Merge dialog UI shell.** Unchanged; the feature adds a supersede-advisory line when an active session is present, and (section 2.12 Rule 5) the reason in the body text when the dominance check refuses the merge.
- **Ghost playback engine.** Reads ERS via `SessionSuppressionState`; `SessionSuppressedSubtree` is upstream of the engine, not inside it. The v0.9.1 closure-helper split (§6.22) preserves the wrapper contract — runtime ghost suppression continues calling `ComputeSessionSuppressedSubtree(marker)` and gets the same return value as before.
- **Active-vessel ghost suppression.** Natural ERS filter (`NotCommitted` recordings are excluded; the live provisional is `NotCommitted`).
- **Ledger recalculation engine.** Reads ELS via `EffectiveState.ComputeELS`; no engine change.
- **Rewind-to-launch (the existing T0 quicksave-reload feature).** Same reload path, with Re-Fly-aware edges added since v0.9: a plain Rewind-to-Launch clears any loaded Re-Fly marker before replay resumes, keeps every supersede row, because a rewind moves the clock and unseals or undoes nothing (owner ruling 2026-10-24: a sealed slot stays sealed, an open slot stays open, a merged re-fly stays the tip). A dangling row (its fork missing because the fork's recording failed to load, or still uncommitted) stays too and keeps hiding the flight it replaced, exactly as the load-time sweep keeps a one-sided orphan (section 2.2): the ledger still holds the re-fly's rows and the replaced flight's tombstones (owner ruling O3), so bringing the replaced flight back would show a timeline the career does not match. The rewind writes no rewind retirement; one `Rewind keeps supersede rows:` line counts the rows it kept by fork state. As of v0.10.5 it carries rewind points, supersede rows, rewind retirements, kerbal-death tombstones and the merge journal across the reload from memory rather than from the possibly stale `persistent.sfs`; a rewind point left in the player's future stays in Unfinished Flights with Fly disabled until the clock reaches its split; and a Rewind-to-Launch taken while a Re-Fly is still open (its vessel destroyed, focus moved on) ends that Re-Fly exactly like leaving it unmerged, so the slot stays re-flyable.
- **Loop / overlap / chain.** Read ERS through the same filter; no per-feature code change.
- **Recording sidecar format.** No changes.
- **Reservation manager internals.** Re-derivation from ERS is existing; the carve-out in `IsLiveReFlyCrew` is a single-method filter.
- **Career state (KSP-sticky subsystems).** Supersede does not rely on stock systems re-emitting events. It retires reviewed recording-scoped ledger rows, then runs a recalc/patch pass over the surviving ELS to reconcile `ContractSystem`, progress tracking, facilities, strategies, tech, science, funds, reputation, and safe roster cleanup.
- **Vessel-destruction reputation.** Recording-scoped reputation penalties in the superseded subtree are tombstone-eligible after review, while null-scoped/system rows remain pass-through.
- **Tombstone eligibility list.** Unchanged by section 2.12. What changed is which slots can be re-flown: only those whose eligible rows are all loss rows.
- **Science rewards.** Recording-scoped `ScienceEarning` rows in the superseded subtree are tombstone-eligible (and, under section 2.12, sealing, so a slot holding one is never superseded); the committed-science cache rebuilds from the full surviving ledger so removed subjects clear without losing recovery metadata for surviving future subjects.
- **v0.9.0 Crashed UF behavior (preserved by v0.9.1 extension).** Every recording that was UF under v0.9.0 is still UF under v0.9.1 (preserved by §7.55 + §7.67). Site A's broader predicate subsumes the v0.9.0 Crashed-only check; the Crashed branch returns true regardless of focus / kerbal status / `FocusSlotIndex` short-circuit.
- **Reaper "every slot closed → reap" rule.** The close definition reads the slot's effective tip `MergeState`: closed iff `Immutable`; both `CommittedProvisional` and `NotCommitted` tips block reap.
- **`marker.OriginChildRecordingId` contract.** Still the slot's immutable origin, even after the v0.9.1 invocation linearization. Existing consumers (`RevertInterceptor.FindSlotForMarker`, in-place continuation, ghost suppression) continue to read it unchanged.
- **CommitTombstones tombstone scope.** Still uses the closure from AppendRelations; the closure now correctly walks the prior-tip's descendants on chain extension (more accurate, not different in shape).
- **Discard Re-fly + Retry from RP semantics.** Both run before the merge classifier; the v0.9.1 Site B-1 / Site B-2 changes don't affect them. Section 2.12 Rule 3 changes one thing in both: the attempt's ledger rows are removed (`Ledger.RemoveActionsForRecordings`) instead of untagged; Retry removes them in `MergeDialog.RepairSessionBeforeRetry`, before the re-invoke captures the reconciliation bundle, and the load-time sweep removes a zombie's rows with it (`LoadTimeSweep.LedgerRowsRemovedByLastRun`; the in-session branch recalculates again when it removed any).
- **TreeDiscardPurge.** New v0.9.1 fields are removed alongside their parent objects; no purge-side changes.
- **ERS / ELS routing rules.** No new raw-read sites; the v0.9.1 classifier reads through `EffectiveState.ComputeERS()` like every other consumer.
- **EVA kerbal-death retry behavior.** Retired 2026-09-27 (§1.5): EVA crash / stranded rows no longer qualify. Tombstone eligibility itself is unchanged: kerbal-death rows in a superseded vessel subtree are still retired alongside the other reviewed recording-scoped career consequences.
- **Legacy saves.** Pre-1.0 saves load best effort (section 9): a ledger row with no `actionId` keeps the fresh id its constructor assigns, and an absent `mergeState` reads as `Immutable`; new ConfigNode sections (`REWIND_POINTS`, `RECORDING_SUPERSEDES`, `LEDGER_TOMBSTONES`, `REFLY_SESSION_MARKER`, `MERGE_JOURNAL`) are optional and absent on pre-v0.9.0 saves. v0.9.1 fields (`ChildSlot.Stashed`, `RewindPoint.FocusSlotIndex`, `ReFlySessionMarker.SupersedeTargetId` / `PreSessionBranchPointIds`) are absent on pre-v0.9.1 saves; defaults match v0.9.0 behaviour.
- **Standalone ghost playback mod (Gloops).** The feature touches only Parsek-internal code; nothing the engine depends on moves.
- **Existing chain semantics outside a re-fly session.** BranchPoints, chain tips, ghost extension, trajectory walkback, etc. are read-only consumers of the new ERS view; the session-suppressed subtree only takes effect while a marker is live.

---

## 9. Backward Compatibility

From the 1.0 save format (owner ruling 2026-11-04) the rewind, supersede, tombstone, marker and journal nodes are versioned by the save-wide `parsekSaveFormat` stamp: a shape change bumps it and ships an upgrade step, and saves from before 1.0 load best effort with no repair pass (policy `docs/dev/design-save-format-policy.md`). The subsections below record the pre-1.0 releases' behavior.

### 9.1 Pre-v0.9.0 saves on v0.9.0+

- Load cleanly. All five new ConfigNode sections are absent → treated as empty lists / null singletons (`REWIND_POINTS`, `RECORDING_SUPERSEDES`, `LEDGER_TOMBSTONES` → `List<T>()`; `REFLY_SESSION_MARKER`, `MERGE_JOURNAL` → `null`).
- `Recording.MergeState` is read from its `mergeState` key; an absent key reads as `Immutable` (any recording reachable from a committed tree was already sealed). The pre-v0.9.0 binary `committed` flag is no longer read.
- `Recording.SupersedeTargetId` — never set on pre-v0.9.0 saves. Non-empty values on `Immutable` / `CommittedProvisional` recordings (should only happen on a corrupt or hand-edited save) log Warn and are treated as cleared (`LoadTimeSweep.ClearStraySupersedeTargets`, `LoadTimeSweep.cs:326`).
- `BranchPoint.RewindPointId` — absent on pre-v0.9.0 saves. No `IsUnfinishedFlight` predicate matches on pre-feature BG-crashed siblings because the predicate requires a non-null parent `RewindPointId`. The player's existing crashed siblings are NOT retroactively made Unfinished Flights.
- Pre-v0.9.0 recordings have no cargo/crew manifest changes; Rewind to Separation does not read or write those fields.

### 9.2 Post-v0.9.0 saves on v0.8.x

**Not supported.** A post-v0.9.0 save carries `REWIND_POINTS` / `RECORDING_SUPERSEDES` / `LEDGER_TOMBSTONES` / `REFLY_SESSION_MARKER` / `MERGE_JOURNAL` nodes that pre-v0.9.0 Parsek does not know. Depending on the KSP version's ConfigNode parser tolerance, the save may:
- Load cleanly but silently drop the new sections on next save (losing supersede relations → superseded recordings reappear in ERS).
- Fail to load with a KSP-side parse error.

No downgrade path is provided.

### 9.3 Feature removal

All new entities are ignorable as orphans. Removing the feature from a save would leave `REWIND_POINTS` etc. unused; the shipped code does not offer a "strip rewind state" toggle.

### 9.4 Pre-v0.9.1 saves on v0.9.1+

- Load cleanly. The new ConfigNode keys (`stashed`, `focusSlotIndex`, `supersedeTargetId`) are absent on disk. Default values match v0.9.0 behavior:
  - no slots are pre-sealed; existing CommittedProvisional-tip slots stay open.
  - `slot.Stashed = false` → no slots are pre-Stashed; default predicate continues to govern membership.
  - `RewindPoint.FocusSlotIndex = -1` → the `noFocusSignal` short-circuit suppresses Orbiting/SubOrbital qualification on every legacy RP. **Forward-only migration for vessels.**
  - `marker.SupersedeTargetId = null` → AppendRelations coalesces with `?? OriginChildRecordingId` fallback. **No change in supersede behavior for legacy markers** (they continue to produce star-shaped graphs from the prior re-fly invocation).
  - `marker.PreSessionBranchPointIds = null` → structural-mutation gate (§4.9) skips conservatively on those markers, preserving pre-fix keep-open behavior on merge for in-flight sessions at upgrade time.

### 9.5 Stranded EVA kerbals: retroactive carve-out (retired 2026-09-27)

v0.9.1 surfaced stranded EVA kerbals from legacy saves retroactively. The 2026-09-27 ruling (§1.5) removed EVA from Re-Fly entirely: no EVA kerbal surfaces.

### 9.6 v0.9.1 CHANGELOG split

The v0.9.1 migration + behavior-change story splits into three notes that must be presented separately to the player:

> **Vessels: forward-only.** Past missions where you deployed probes or stages and left them parked are not retroactively converted to Unfinished Flights. The feature only surfaces splits made after the upgrade. (Why: legacy data has no focus signal, and we'd rather under-include than flood your list with every routine upper stage from your career.)

> **Stranded EVA kerbals.** (Superseded 2026-09-27.) The v0.9.1 note announced stranded EVA kerbals in Unfinished Flights. EVA kerbals no longer appear there and cannot be re-flown; use F9 or Discard.

> **Re-Flying a stashed entry to a stable conclusion seals the slot.** (Partly superseded. Since 2026-10-19 (section 2.12) a flight that earned anything after its separation, a milestone, a contract result, funds, science or reputation, is closed and cannot be re-flown; the sentence below that keeps those retryable is history. A `SubOrbital` end keeps the slot open, section 4.9.) When you Fly a UF entry and the merge commits the slot's chain tip at a stable terminal (`Orbiting`, `SubOrbital`, `Landed`, `Splashed`, plus the existing `Recovered`/`Docked`/`Boarded` set), Parsek seals that retry slot - the recording is `Immutable`, the row drops from Unfinished Flights, and the rewind point's quicksave is reaped on the next sweep. The same applies if the Re-Fly authors any structural shape change during the session (decouple, stage, undock, joint break, kerbal EVA - anything that creates a new sibling vessel). The intent: when you actively engage a slot to fly it yourself, the merge concludes that engagement. Destroyed vessels still stay retryable for another attempt unless they also credited science via Crew Report / EVA Report / Surface Sample / Transmit / Recover during the recording. Automatic milestones / contract complete-fail / funds-rep rewards, KSC-scene player decisions you happened to make while the recording was live (tech unlock, contract accept/cancel, hire, facility upgrade/repair, strategy toggle, vessel build cost), and tombstoneable kerbal death stay retryable. Routine non-structural part actions like deploying solar panels, ladders, gear, cargo bays, or braking a rover do NOT count as structural mutation. If you want to keep a stable Re-Fly retryable, don't merge - Discard the Re-Fly and revisit the slot later.

### 9.7 Post-v0.9.1 saves on v0.9.0

Not supported. The new ConfigNode keys (`stashed`, `focusSlotIndex`, `supersedeTargetId`, plus `preSessionBranchPointIdsPresent` / `preSessionBranchPointId`) would be silently dropped on next save. The player would lose the Stashed state and the FocusSlotIndex; UF predicate would degrade to the v0.9.0 Crashed-only behavior on the now-modified save. **No downgrade path provided.**

### 9.8 Hybrid supersede graphs

Per §6.22 migration concern + §7.72: legacy star-shaped supersede portions in pre-v0.9.1 chains stay as-is. New post-feature chains extend linearly from whichever leaf the walker picks in the star portion. No migration sweep.

### 9.9 Saves with open slots that hold value (section 2.12)

Forward-only, like section 2.10. A slot that is open in an existing save but whose retire set holds a sealing row is concluded on the first load (`LoadTimeSweep`, `[LoadSweep] Value-sealed slots ...`), so it leaves Unfinished Flights and its rewind point becomes reap-eligible once every slot of it is closed. Tombstones earlier merges wrote, and any deficit they left, stay as they are: repairing them would rewrite past events again. A `MERGE_JOURNAL` written before the change has no `lossSwapVariant` and resumes as variant A, which is what the old code would have done.

---

## 10. Known Limitations / Future Work

### 10.1 ERS-exempt consumers (index-keyed state)

The ERS-audit allowlist (`scripts/ers-els-audit-allowlist.txt`) now carries many more files than the original thirteen; the map/TS render rewrite and ledger-trace subsystems added exemptions, each with an inline `[ERS-exempt]` comment and a `TODO(phase 6+)` marker. The eleven enumerated below (`ChainSegmentManager.cs` was the thirteenth until its removal on 2026-09-27) are the index-keyed subset holding raw state keyed by positions in `RecordingStore.CommittedRecordings`:

- `Source/Parsek/GhostMapPresence.cs`
- `Source/Parsek/WatchModeController.cs`
- `Source/Parsek/ParsekFlight.cs`
- `Source/Parsek/ParsekPlaybackPolicy.cs`
- `Source/Parsek/ParsekTrackingStation.cs`
- `Source/Parsek/Diagnostics/DiagnosticsComputation.cs`
- `Source/Parsek/FlightRecorder.cs`
- `Source/Parsek/ParsekKSC.cs`
- `Source/Parsek/ParsekUI.cs`
- `Source/Parsek/UI/RecordingsTableUI.cs`
- `Source/Parsek/UI/SettingsWindowUI.cs`

The follow-up work is a recording-id-keyed refactor so the remaining grep-audit exemptions can be lifted. Each exemption has a call-site comment explaining why the raw index read is currently required. The refactor is structurally large (touches every subsystem that keys on committed-recordings index) and deferred beyond v0.9.

### 10.2 Background-split RP capture relies on cached PID payload

For BG-recorded splits that originate outside the focus vessel, the RP author consumes a cached PID payload produced by `BackgroundRecorder`. A joint-break during high warp on a truly unloaded vessel may not emit the event, in which case no RP is captured and the BG-crashed sibling cannot be rewound. Covered by `BackgroundSplitRpTests` for the supported paths; edge cases with on-rails breakups remain deferred work.

### 10.3 Broad tombstone runtime smoke coverage

The broad reviewed-career tombstone scope has shipped for contracts, milestones,
facilities, strategies, science, funds/reputation, and kerbal consequences.
Runtime smoke coverage inside KSP for the stock systems xUnit can only exercise
through wrappers is now partly shipped: `ContractTombstonesAcrossSupersedeTest`
(Mission Control contract state in a live session), `KerbalRecoveryOnSupersedeTest` (Astronaut
Complex roster cleanup), and the non-circular `LedgerGroundTruthHarness`
(recalc-vs-on-disk-save diff). Remaining follow-up narrows to R&D tech
availability and KSC facility levels.

### 10.4 Cross-tree supersedes

`EffectiveState.EffectiveRecordingId` has an inline TODO (`TODO(phase >=3)` in `EffectiveState.cs`) to halt the walk at cross-tree boundaries once cross-tree supersedes become producible. v1 does not produce them; the invariant is enforced by the merge logic (supersede relations are scoped to the session's tree).

### 10.5 End-to-end automated in-game RunInvoke test

Stubbed. Scene reload is not drivable under xUnit, and the KSP in-game test runner does not yet support the full Restore -> Strip -> Activate -> AtomicMarkerWrite pipeline as a single test. The in-game `InvokeRPStripAndActivateTest` covers the strip + activate portion; the pre-load copy-to-root and the scene reload are flown by harness lanes (for example RF-11, RW-5, LAB-10b).

### 10.6 Auto-purge policies for reap-eligible RPs

A point whose slots are all closed is removed at the merge, at Seal and at every load (`RewindPointReaper.ReapOrphanedRPs`). A point with an open slot stays for as long as the slot is open. The disk-usage diagnostic surfaces the current total. (The player could once clear them with Wipe All Recordings; that button was removed 2026-09-26, since recordings are never player-deletable.) A purge of old points that are still open (age-based) is future work.

### 10.7 Recovery-snapshot feature

The pre-impl doc's `SplitTimeSnapshot` concept (`_split.craft` sidecar, redundant to the quicksave) was dropped before v1. A concrete recovery mechanism for corrupt quicksaves is deferred; v1's Corrupted flag keeps the RP visible for diagnostic purposes only.

### 10.8 Player-selectable merge mode for crashes

Shipped. When the slot could stay open (section 4.9), the merge dialog shows two buttons: `Commit (don't seal)` keeps the slot open, `Merge & Seal` closes it at once.

### 10.9 SpawnGhost_PrimesFreshGhostToCurrentPlaybackUT

A pre-existing Unity-gated test skip unrelated to Rewind to Separation, but exercised heavily by the feature's in-game tests. Carried forward as an open follow-up from earlier phases.

### 10.10 v0.9.1 invocation linearization (shipped)

The §6.22 closure-helper split + marker-write change shipped as a v0.9 prerequisite PR before the v0.9.1 stable-leaf extension. Its requirements:

- Adds `marker.SupersedeTargetId` field with weak `MarkerValidator.Validate` extension.
- Modifies `RewindInvoker.AtomicMarkerWrite` to compute `priorTip` and stamp both marker fields + the provisional (guarded for in-place).
- Splits `EffectiveState.ComputeSessionSuppressedSubtree(marker)` into the public wrapper + new `ComputeSubtreeClosureInternal(marker, rootOverride)`.
- Modifies `SupersedeCommit.AppendRelations` to call the internal helper with `marker.SupersedeTargetId ?? marker.OriginChildRecordingId`.

Listed in the limitations section as historical context; the prerequisite is not a future-work item.

### 10.11 Auto-purge of long-lived sealed RPs (deferred)

No TTL-based reaper extension for concluded RPs. Disk usage is the player's responsibility via the Seal button, surfaced through the Settings → Diagnostics disk-usage line and its crashed-open / stable-open / concluded RP breakdown (§6.18). A later release could add a TTL-based reaper extension or a "Wipe All Sealed RPs" button, but the v0.9.1 design does not invent destructive cleanup policy.

### 10.12 SealedBy / SealedReason persisted metadata (deferred schema follow-up)

There is no per-slot seal metadata to persist: open/closed is the recording's `MergeState`. The auto-seal reason from the merge gate is logged at merge time (`mergeState=<old>-><new>` / `reason=<closeReason>`) but not written to the recording. Persisted `SealedBy` (`player` vs `mergeAutoSeal`) and `SealedReason` metadata remains a deferred follow-up (now keyed on the recording / supersede relation rather than a slot bit); the original todo entry is marked obsolete in `docs/dev/todo-and-known-bugs.md`.

### 10.13 Vessels with a committed future stayed live after a plain rewind (fixed)

Section 2.12 makes a Re-Fly invoke hold back every vessel a committed recording uses after the rewind UT (section 6.9 step 5), through the claimed-vessel hold that already serves chain claims. Before the fix, a plain Rewind-to-Launch left such a vessel live when its committed future was a root-lineage or switch-continuation flight with no claiming branch point, so it could be bumped, docked with or destroyed before the flight its recording replays. A physical paradox, not a ledger one in itself; it was filed as todo `REWIND-LEAVES-VESSELS-WITH-A-COMMITTED-FUTURE-LIVE`, with the Re-Fly rule as the fix direction.

**Built (2026-10-22).** The plain rewind takes the Re-Fly rule, in every scene. The rewind lands in the rewind save's own world (it writes the pre-processed rewind game to persistent.sfs, which the Space Center start reloads, with the live Parsek node kept), and its OnLoad holds back every vessel of that world an active ghost chain claims or a committed recording of its launch flies, recovers, docks with or boards after the rewind UT (`RewindVesselHold`, `ParsekScenario.ApplyRewindVesselHolds`, the same `ReFlyInvokeHold` evidence and positive launch identity), counting only a use the rewind will replay (a historical recording would never bring the vessel back, so the vessel stays live). Once the pools are patched the rewind saves persistent.sfs again, so a crash never cold-loads the rewind world against the latest pool reference. The held vessel leaves the world before any scene loads it (crew Available), a flying recording's end spawn brings it back, and a recovery keeps it gone. The holds are saved with the rewind save's copy of each vessel, so every flight load draws its hold ghost until the first use of the vessel, its own flight or a chain's claim, whichever is earlier, with an icon and orbit line on the flight map (2026-12-30, a Re-Fly's held vessels too); the Tracking Station lists it as a ghost where the copy stands or flies, and a relay among them relays there and in flight (owner ruling 2026-12-29, flight recorder design 14.1; it replaces the one of 2026-10-22); the Space Center draws it when it stands on the ground near the KSC, but not on a launchpad or at the start of a runway (owner ruling 2026-12-31, same section). **Discard Re-fly (built 2026-10-24).** A Discard Re-fly also lands in an earlier world, the rewind point's, which brings back every vessel live at the split: the split's own vessels and every vessel the Re-Fly start held. Its OnLoad (the in-session branch, after the spawn-state restore and before the ledger recalculation, `ParsekScenario.ApplyDiscardReFlyVesselHolds`) runs the same hold pass at the loaded save's UT (never the Planetarium clock, which still reads the pre-load time inside a Space Center OnLoad; an unusable clock skips the hold with a Warn), then reconciles the spawn state and frees the held vessels' crew as the plain rewind does. The game rule is the same: after a discard, a vessel the committed future flies, docks with, boards or recovers after the split is not a live vessel until that flight brings it back. One crash window is accepted: persistent.sfs still holds the vessels until the next save (a scene change, a quicksave), because a save from inside OnLoad is forbidden.

**A vessel from another mission is held, never removed (built 2026-10-24 and 2026-10-25).** The hold covers a vessel the committed future reaches from outside its own mission too: a vessel a later mission's kerbal moves cargo into or out of, boards through a hatch or takes a seat on, and a vessel one mission spawned that a later mission adopted that way. Such a vessel existed before the later mission, so a Rewind-to-Launch keeps it in the rewind save and holds it with a hold ghost until the later flight reaches it, instead of stripping it as a vessel the replay re-produces (todos REWIND-HOLD-MISSES-CROSS-TREE-ADOPTED-VESSEL and FOREIGN-BOARD-TARGET-STRIPPED-AT-REWIND; lanes EVA-13, EVA-14, SEAT-3). A vessel the replay genuinely produces again is still stripped.

**A ship that waits between two of its own flights is held too (built 2026-12-27).** A plain rewind can land after one committed flight of a ship is over and before its next one starts. The next flight brings the ship back at its end, so the spawn strip removed the ship from the rewind save, one step before the hold, and nothing was drawn where it waited. The strip now leaves it to the hold, which takes it out of the world just the same and draws it until the next flight starts (`RewindSpawnScope.TryFindShipWaitingForLaterFlight`: a flight that is over on the save's own clock, a later one that starts after the landing, both of one launch; todo REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING). A rewind into one of its flights still strips it. A ship that was flown there without a recording waits the same way for its first recorded flight (2027-01-01): no flight of it is over, but the save holds this very launch and that flight starts after the save's own clock, so the flight did not make the ship. If it had begun by the save's clock, it may have, and the ship is stripped. The next use may also be a docking or a grab by a ship that keeps the vessel (2026-12-30, todo DOCKED-TO-SHIP-GONE-AFTER-REWIND): the joined flight then carries the other ship's number, so the docking itself is what lies ahead (`RewindSpawnScope.CollectWaitingShipClaims`). When the arriving ship was already on its way at the landing, its flight does not play again, and the joined flight stands for the docking (2026-12-31).

**A ship used twice waits for the use that is still ahead (2027-01-01, todo REWIND-BETWEEN-TWO-DOCKINGS-SHOWS-NO-STATION).** A station two saved flights dock with one after the other stands on its own between them. A rewind that lands there shows it where it stands until the second docking: as a ghost in flight, in the Tracking Station's list, as a relay and with its crew. The ghost chain over the dockings names only the first one, so when that is over at the landing the hold takes the date of the next use after it (`RewindVesselHold.MovePassedChainClaims`), and the flight scene, which reads the chain again, takes the hold's date (`ParsekFlightPlaybackHost.PastTheClaimsBeforeTheHold`). Not while a flight of the ship itself, or of a ship it is docked into, plays at the landing: that recording shows it, and the copy the rewind save holds is out of date once the flight ends. A joined flight can go by the other ship's number, so the ship's root part tells whether it is aboard.

**A waiting ship stays a ghost until its flight, whatever the player does in between (owner rule 2026-12-30, "both should be visible when they existed as ghosts before the merge").** A ship that exists at a time and is used later by a saved flight is there as a ghost from that time until the flight takes it over. The player rules:

- *Another rewind, a Re-Fly start or the discard of a Re-Fly.* The landed world may have been saved while the ship already waited, and then it has the ship's hold and not the ship. Every such hold comes over when the ship's first flight is still ahead of the landing. A ship launched after the landing does not come over, nor one recovered, lost or taken over before it.
- *Its flags.* A flag it planted stands again after such a rewind, also when the landed save is older than the flight that planted it (2027-01-01). That flight is not replayed, which would put the ship there a second time; only its flags are planted (`RewindMaterializePlan.FlagsOwedIds`).
- *Which copy.* The landed save's own: the ship as that world last had it. The session's only when the landed save has none, and only when the ship was already held at the landing.
- *Its flight is gone* (replaced by a Re-Fly, deleted): the ship is put back as a real one with its kerbals, exactly as a ship of the landed world that no saved flight uses stays real. If it cannot be put back it stays a ghost. A kerbal who is aboard another ship, dead, or booked for a saved flight stays out of it.
- *A merged Re-Fly.* The ships the Re-Fly held stay ghosts after the merge. Their holds are made at the start, when the ships leave the world, so a crash, a quit or a load in the middle keeps them too.
- *A flight that makes a ship a ghost for its saved dock* (a revert before it or not): it stays one after that flight ends.
- *Never twice.* A ship that is in the world, or that its own recording draws, has no second ghost, and a hold of a ship a flight uses never brings it back by itself: its flight does, at its end.

Built as `RewindVesselHold.Carry.cs` (which holds come over), `ParsekScenario.CarriedHolds.cs` (the check against the saved flights and the return of a real ship) and `RewindVesselHold.KeepShipTakenFromTheWorld` (the hold a Re-Fly start and the chain feed leave). The hold node gained `heldAtUT` (additive); `inLandedSave` is written only into the spliced node of one load. Todos SECOND-REWIND-LOSES-HELD-SHIPS, MERGED-REFLY-LOSES-HELD-SHIPS, REVERT-LOSES-CHAIN-SHIPS-AFTER-THE-FLIGHT. The rescue pods below keep their own rules.

**A ship's place is taken when it is put back (2027-01-02, todo HELD-SHIPS-AND-CHAIN-TIPS-SPAWN-UNCHECKED).** A ship put back from its hold was never checked against what stands there by then. Now the place is asked for as for any ship that comes back on the ground (recorder design 13.4).

- *At its date* (a pickup, the last hit): the release asks first. Taken, the ship goes to the level spot beside it, turned with the ground there. When its place or that spot is on a launch site, or no spot is found, it waits: the hold stays and is asked again every 5 seconds of real time, sooner once a vessel has left the world (`SpawnPlaceWait`). One in orbit or in the air is asked about by its orbit and goes a little along it, or waits. A question that fails is no "free": it waits.
- *No flight uses it any more:* this is found during a load, when the ground cannot be read, so a taken place always waits there. The hold becomes one that is due at once (`RewindVesselHold.WaitForItsPlace`, no recording named) and the release above brings the ship back with its own kerbals. While it waits, the end of the ship's own flight does not put it back as well (`GhostPlaybackLogic.HeldForPlaceSpawnReason`), and when it stands again those ends are settled with it (`ParsekScenario.NoteUnusedShipStands`): one ship, not two.
- *Putting it back fails* (2027-01-02, for all of them; a pod or a damaged ship was lost then): the hold is its only copy, so it stays and is tried again the same way.
- *A ship no flight recorded whose place the restored world has taken* (2027-01-02; it was dropped): it becomes such a hold too, without the kerbals who are elsewhere (`RewindVesselHold.HoldForItsPlace`). One in orbit is asked about too, where its orbit has it at the landing, against the ships of the restored world on theirs, part by part (`VesselSpawner.FindOrbitBlockerOfCopy`); a place that cannot be read counts as taken. Unless what is there is that ship itself, or a ship that was beside it before the rewind (`UnrecordedWorldVessels.FlewThereBeforeTheRewind`). A later rewind to before it was made leaves it out.
- *A rewind or load meanwhile:* the hold keeps `waitsForPlace` (additive), so a landing after its date carries it too, where a hold past its date otherwise counts as put back.
- *What stood beside it is no obstacle* (2027-01-02): its own wreckage and kerbals, the ships of its base. Two things say what that was. The hold notes the ships within 200 m when it is taken out of the world, or, for a ship no flight recorded, those of the world before the rewind (`RewindVesselHold.NoteBeside`; nodes `BESIDE` under the hold, additive, with identity and place only). One of them is left out of the question while it is the same launch, or the ship put back for it, and has not moved by more than 0.3 m or turned by more than 1 degree (a kerbal may turn). And the recording that left the ship where its copy stands asks for it, so the rules for ships of one flight hold (recorder design 13.4; `VesselSpawner.RecordingThatLeftTheCopyThere`). Both count at its own place only: at the spot beside it they are obstacles like any other. In orbit such a neighbour may be closer than 1 m, but the two must not touch (`ResolveClearanceBeside`). A hold of an older build has no note, and its ship asks by its recording alone.
- *Seen by the player:* the ship is missing until its place is free; its ghost ends at its date.

**A rescue pickup seals the stranded vessel (built 2026-11-30).** Game rule (owner ruling 2026-11-30): if a committed mission takes a kerbal out of a vessel it did not launch (a rescue contract's stranded pod, a derelict a later mission empties), that vessel's fate is sealed on the timeline. After a rewind to before the pickup the vessel is not a live vessel: it is a ghost until the pickup, and at the pickup it becomes the real vessel again, empty, where it was left (the kerbal leaves it in the committed flight). When two missions each take a kerbal out of it, it stays a ghost until the last of those pickups (2026-12-31, `RewindVesselHold.HoldForLaterUses`). When a committed flight docks to it, boards it, flies it or recovers it after a pickup, it stays a ghost until that flight has it and is never put back on its own: that flight brings it back or takes it away (`ParsekScenario.NextUseOfHeldShip`). Mechanics: a committed `KerbalRescue` row after the rewind UT, tagged to a recording the rewind world replays, is a change claim on every surviving vessel that carries that kerbal (`ReFlyInvokeHold.CollectRescuePickupClaims`, positive launch identity from the survivor's own guid), so the plain rewind's and the Discard Re-fly's hold pass hold it with evidence `rescue` and its first claim UT at the boarding row, keeping its snapshot for the hold ghost; Bill's crew slot is freed by the same pass (`RescueOrphanedCrew`). Each update, `ParsekScenario.ReleaseDueRescuePods` releases a due `rescue` hold (the clock reached the pickup, no committed recording flies the vessel itself): the hold ghost is removed and the snapshot respawns with its identity kept and the rescued kerbals left out (`RewindVesselHold.ReleaseDueRescuePods`, `VesselSpawner.RespawnVessel(preserveIdentity: true)`). The hold stays in `REWIND_VESSEL_HOLDS` (an additive `evidence` value, no new node). Because the release is in place, a rescue hold follows the loaded save on every load, in-session ones included (a revert to a launch made before the pickup gets the hold back; a save written after it has none), while every other hold stays memory's; and the release never spawns a pod the loaded world already holds (same launch guid, or same pid when the guids do not differ), and leaves out only the kerbals already picked up at the release. A load that drops or recomputes the holds (a plain rewind, a Re-Fly start, a Discard Re-fly) carries the rescue holds across: memory's and the loaded node's whose pickup is after the landed clock and whose pod the landed world lacks (`RewindVesselHold.CarryRescueHolds`, merged after the recompute by `MergeCarriedRescueHolds`), because a launch or rewind point written while the pod was held has no pod for a recompute to find (the other holds come over by the rules above since 2026-12-30). On a plain rewind and a Discard Re-fly the loaded node is the session's node spliced around the landed world (`RewindLauncher.WriteRewindGameAsPersistent`, `RevertInterceptor.WriteRewindPointGameAsPersistent`), which no longer holds a hold the session already released (the pod is back as its derelict); the splice therefore adds the landed file's own rescue holds to it, by pid, the session's winning (`RewindVesselHold.AddLandedRescueHolds`), so a rewind to a launch or rewind point written while the pod was held carries the hold again and the pod comes back at its pickup (todo REWOUND-RESCUE-POD-LOST-AT-REWIND-TO-A-LAUNCH-MADE-WHILE-HELD). Such a hold predates what the session did with the released derelict, so the hold pass drops a carried rescue hold whose pod the committed future itself flies, recovers, docks to or chains (`RewindVesselHold.DropRescueHoldsTheFutureUses`, the classifier run over the carried pods' identities): that flight brings the pod back, never a second copy (it is held as a ship of that flight then, by the rules above). A Re-Fly start reads the rewind point's own node, which already holds it. A rescue usually completes at the map Switch-To onto the pod (lane RSQ-5): the switch makes the pod a standalone switch segment of the live tree, and the pod's own recordings then carry it instead of the rescue claim. The plain rewind leaves the pod in its save as a vessel its tree adopted (`ForeignInventoryTransfer.IsForeignSwitchSegment`, a member kind beside an inventory transfer and a board / dock onto a foreign vessel), the hold holds it with evidence `flies` from the segment's start (the playback reset has already freed its tip's spawn claim, since the strip treats it as adopted rather than kept history), and the segment's ghost and the tip's end spawn bring it back as the empty derelict where its recording ends; a rescue claim never takes over a vessel a committed recording flies after the rewind, so the rescue release never adds a second pod, and that path has no released-hold gap. A Re-Fly start holds the pod for a pickup by a kept flight too, and a ship a kept flight damages later (2026-12-31, `RewindInvoker.CollectPutBackClaims`): both are put back when that moment comes, during the attempt or after its merge; what the replaced flight did holds nothing. Not covered yet: a flight load outside a rewind does not ghost the pod (the chain walker does not count a crew pickup as a claim). The rescue contract itself cannot be completed earlier on a live vessel either: game-actions design section 3.13 rule 1.

---

## 11. Risks

The shipped feature carries a handful of known risks. Each is mitigated in code or playtest practice; this section is the inventory for code reviewers and reviewers of follow-up changes.

- **Fewer re-flyable flights (section 2.12).** The value gate removes every crashed or stranded flight that earned anything after its separation from Unfinished Flights, including ones the player could re-fly today. That is the accepted cost of never taking credit back. The motivating case (a background booster that crashed and earned nothing) is unaffected; the regression lane for it must stay green. A player who wants a value-holding flight back can only load a save made before it was sealed (section 7.48).

- **Loss list drift.** The loss class is a closed allowlist; a new loss-shaped row type that is not added to it seals slots it should not. That fails safe (fewer re-flies, never a negative balance). The reverse mistake, a gain added to the loss list, is the dangerous one: the dominance check (section 2.12 Rule 5) is the backstop and must stay wired before `Begin`.

- **Disk usage growth.** Stable-leaf RPs persist while their slot is open (Site A keeps them open), listed or not. A safe ship no longer reminds the player of its open slot, so its quicksave stays until the player seals it on its row or another mission uses the ship (accepted with the ruling of 2026-12-29). Under the v0.9.1 auto-seal revision (§4.9), a *successful* Re-Fly merge now seals the slot and the RP becomes reap-eligible — so the disk-usage growth from this feature is bounded by un-Re-Flown rows and crash/death retries, not by repeated re-flies of the same slot. Crash/death retry RPs still persist until the player succeeds, hits a safety gate, or explicitly Seals them. Mitigation: the Settings → Diagnostics RP disk-usage line includes live crashed-open, stable-open, and concluded RP buckets next to the byte/file total (§6.18).

- **Over-inclusion of the stable-leaf predicate.** The simple terminal-state classifier keeps slots open in some cases where the player meaningfully flew or didn't intend to leave a vessel and it ended Orbiting/SubOrbital (Mun-transfer-and-park, briefly-nudged-probe, deep-space probe carried by transfer stage and undocked there). Since the ruling of 2026-12-29 (section 1.9) those that ended safely are no longer listed, so they cost the player nothing to look past; the Seal button closes one for good. **Do not re-introduce voluntary-action heuristics** — that path was explicitly rejected in the R1-R3 research-note exploration. The list reads the ending, not the player's intent, so the ban stands.

- **Predicate-vs-merge policy confusion.** Site A's UF-display predicate and Site B's post-merge policy share the classifier reason but compare against different focus signals. Site A uses the static `rp.FocusSlotIndex`, so non-focus stable leaves stay open. Site B-1 passes `focusSlotOverride: slotIdx` so the merge-time slot becomes the de-facto focus and a successful Re-Fly closes it. Tests must pin both the Site A classifier reason (`stableLeafUnconcluded` for non-Re-Fly callers) and the Site B merge result (`stableTerminalFocusSlot` + `Immutable` + auto-seal) so this contract does not regress into accidental closure or paradox-prone re-fly exposure.

- **Irreversible RP reap on stable Re-Fly.** Site B-1 auto-seal makes the slot reap-eligible immediately at merge, so the post-merge sweep removes the rewind point; its quicksave file is deleted once no save lists the point (`ParsekFileCollector`). A successful Re-Fly to stable orbit, or one that authored a structural BP, cannot be re-flown again from this save. Loading a save made before the merge brings the point back. This is intended behaviour ("player is done with that line of flight") but it removes the synchronization pass that an earlier draft of the design's keep-open contract was meant to enable. Players who want that retry path must Discard / Retry the Re-Fly instead of merging.

- **Structural-mutation false-positive surface.** Detection scans tree branch points with `UT > rp.UT` and excludes `marker.PreSessionBranchPointIds` (the snapshot taken at marker creation). The session-local baseline closes the obvious false-positive vector — `SpliceMissingCommittedRecordingsIntoLoadedTree` re-grafting pre-Re-Fly post-RP BPs back into the loaded tree. The remaining surface is BPs authored after marker creation but before the player actually engaged the slot (e.g. an RP captured during a F5 quicksave that snapshotted a tree mid-stage). The marker is created synchronously with the RP load, so this is a narrow window; tests must pin the cutoff and baseline together to prevent regression.

- **Reversal of v0.9.0 §7.31 stance.** v0.9.0 said "stable-end splits explicitly not in scope." v0.9.1 says some non-focus stable-end splits ARE in scope (Orbiting/SubOrbital non-focus; EVA-stranded was in scope until the 2026-09-27 ruling, §1.5). Focus-continuation stable terminals continue to NOT get a row, preserving the "your mission's upper stage didn't suddenly become unfinished" intuition. The CHANGELOG must be precise about what changed and what didn't (see §9.6).

- **Focus-slot breakup-survivor with stable-orbit terminal still isn't auto-added to UF** (§7.57). Origin-only RP-slot resolution fixes tree-branching parent rows that are otherwise eligible, including crashed parents and non-focus Orbiting/SubOrbital parents. It deliberately does not bypass focus exclusion: a focus-slot survivor that reaches stable orbit is considered the player's continued mission; its own row shows `Fly` while the backing RP still exists (section 6.25.3).

- **Site B-2 in-place duplicate-row invariant.** The in-place path has no separate provisional, so the recording remains its own effective slot target. Site B-1 owns the close/open decision under the v0.9.1 revision; Site B-2 lets the reaper clean up after stable Re-Fly outcomes (now `Immutable` + auto-sealed) and preserves CP only for terminal-failure outcomes that still allow retry.

- **Legacy hybrid supersede graphs.** §7.72 — tolerated by the design but the hybrid-graph regression test must run green for confidence. If the walker behavior on hybrids differs from expectations, a migration sweep may need to be added back.


- **Optimizer chain length (RESOLVED).** Earlier drafts flagged eccentric-orbit BG-recorded vessels with periapsis-grazing atmosphere as a possible source of unbounded chains. Resolved by the `docs/dev/done/research/optimizer-meaningful-split-rule.md` investigation: `BackgroundOnRailsState` omits `currentTrackSection` / `trackSections` / `environmentHysteresis` entirely (`BackgroundRecorder.cs:157`), and `OnBackgroundPhysicsFrame` early-returns on `bgVessel.packed`. On-rails BG vessels can't generate optimizer-splittable Atmospheric↔ExoBallistic toggles. Guarded by `EccentricOrbitOptimizerInvariantTests`. No action needed for this feature.

---

## 12. Diagnostic Logging

Every decision point in section 6 emits a log line. The tag catalog below enumerates what appears in `KSP.log` for a Rewind-to-Separation session. The tags are those of the shipped source; when a line's exact wording matters, grep the source, not this list. The pre-impl spec's candidate tags `Reap`, `Strip`, and `Tombstone` did NOT ship as distinct tag names - their log lines fold into `[Rewind]` and `[LedgerSwap]` respectively. `RewindSave`, `ERS`, and `ELS` DID ship as distinct tags and are cataloged below.

### 12.1 `[Rewind]`

Broad tag for RP lifecycle and strip outcomes. Used by `RewindPointAuthor`, `RewindInvoker`, `PostLoadStripper`, `RewindPointReaper`, `TreeDiscardPurge`, `LoadTimeSweep`, `RewindPointDiskUsage`.

- RP creation: `Info: RewindPoint begin: rp=<id> bp=<bpId> slots=<N> controllablePids=<M> ut=<x>`.
- Slot capture summary: `Info: RewindPoint slot capture: rp=<id> populated=<p>/<total> disabled=<d>`.
- Partial capture warning: `Warn: Slot <i> disabled: no live vessel for rec=<rid> (rp=<id>)`.
- All-slot failure: `Warn: All slots disabled; RP unusable (rp=<id>). Keeping for diagnostic visibility.`
- Rollback: `Info: RewindPoint rolled back: rp=<id> removals=<n>`.
- Strip: `Info: Strip stripped=[...] selected=<idx> ghostsGuarded=<N> leftAlone=<M> fallbackMatches=<f>`.
- Strip fallback match: `Warn: Fallback match via root-part v=<pid> rootPart=<rootPid> slotIdx=<idx>`.
- Strip leave-alone: `Verbose: Strip leaveAlone: unrelated v=<pid> name=<n>`.
- Strip ghost guard: `Verbose: Strip guard: ghost-ProtoVessel v=<pid> name=<n>`.
- (Section 2.12) Strip of a vessel the committed future uses: `Info: Strip heldForCommittedFuture v=<pid> rec=<id> firstUT=<ut>`. Replaces the Step 3b retirement's lines.
- Reaper: `Info: ReapOrphanedRPs: reaped=<R> remaining=<rem> fileReleaseOk=<n> fileReleaseFail=<n> bpBackrefCleared=<n> contractSnapshotsPurged=<n>`. `Verbose: ReapOrphanedRPs: reaped=0 remaining=<n>` when nothing to do.
- Tree discard: `Info: PurgeTree: tree=<id> rps=<r> supersedes=<s> rewindRetirements=<x> tombstones=<t> markerCleared=<b> journalCleared=<b>`.
- Load summary: `Info: [LoadSweep] Marker valid=<b>; spare=<n> discarded=<r> ...` (see `[LoadSweep]`).
- Disk usage Warn (directory walk failure): `Warn: Disk usage: failed to enumerate '<dir>': <Type>: <message>`.

### 12.2 `[RewindSave]`

Narrower tag for the RP save pipeline. Used by `RewindPointAuthor`.

- Scene abort: `Warn: Aborted: scene=<loaded>`.
- Deferred-coroutine abort: `Warn: Aborted mid-coroutine: scene=<loaded>`.
- Warp drop: `Info: Warp dropped from <prior> to 0 for rp=<id>`.
- Warp restore: `Info: Warp restored to <rate> for rp=<id>` / `Warn: Warp restore to <rate> failed for rp=<id>: <reason>`.
- Save success: `Info: Wrote rp=<id> path=<relPath> bytes=<N> ms=<t>`.
- Save failure: `Error: Failed rp=<id> reason=<…>`.

### 12.3 `[RewindUI]`

UI-layer decisions. Used by `RewindInvoker.ShowDialog` and `ReFlyRevertDialog`.

- Invoke button clicked: `Info: Invoked rec=<rid> rp=<rpId> slot=<idx> listIndex=<i>`.
- Dialog cancelled: `Info: Cancelled rp=<rpId> slot=<idx> listIndex=<i>`.
- ReFlyRevertDialog input lock: `Verbose: ReFlyRevertDialog input lock set (<lockId>)` / `... cleared`.
- Null callbacks on dialog buttons: `Warn: ReFlyRevertDialog: <Button> button had null callback sess=<sid>`.
- Callback throws: `Error: ReFlyRevertDialog <Button> callback threw: <Type>: <message>`.

### 12.4 `[ReFlySession]`

Session lifecycle. Used by `RewindInvoker`, `SessionSuppressionState`, `MergeJournalOrchestrator`, `LoadTimeSweep`, `RevertInterceptor`, `ReFlyRevertDialog`, `TreeDiscardPurge`.

- Session start: `Info: Started sess=<sid> rp=<id> slot=<idx> provisional=<rid> origin=<oid> tree=<tid>`.
- Session-suppressed subtree Start/End: `Info: Start. sess=<sid> SuppressedSubtree=[<n> ids: ...]` / `Info: End reason=<cleared> sess=<sid>`.
- Retry: `Info: End reason=retry sess=<old> rp=<id> slot=<i> target=<t>` (issued by `RevertInterceptor.RetryHandler`).
- End (merged): `Info: End reason=merged sess=<sid> provisional=<rid>`.
- End (discard): `Info: End reason=discardReFly sess=<sid> target=<Launch|Prelaunch> facility=<VAB|SPH|--> dispatched=<b>` from the revert dialog, `End reason=discardReFlyAttemptFromMergeDialog` from the merge dialog, `End reason=discardReFlyForRewind` from a plain rewind.
- Revert dialog shown: `Info: Revert dialog shown sess=<sid>`.
- Revert dialog cancelled: `Info: Revert dialog cancelled sess=<sid>`.
- Marker valid on load: `Info: Marker valid sess=<sid> tree=<tid> active=<rid> origin=<oid> rp=<rpid>`.
- Marker invalid on load: `Warn: Marker invalid field=<f>; clearing` (v0.9.1: includes `field=SupersedeTargetId` for the new weakly-validated field).
- Nested cleanup: `Info: Nested session-prov cleanup sess=<sid> recordings=<n> rps=<m>`.
- (Section 2.12) Switch refused: `Info: Switch refused sess=<sid> path=<vesselCycle|mapSwitchTo|tsFly|kscMarkerFly> target=<pid> reason=<notSessionVessel|targetUnknown|sessionVesselUnresolved>` (`ReFlySwitchGate`; a vessel the session split off reads `notSessionVessel`, and `sessionVesselUnresolved` means the session tree or its provisional could not be found, which refuses fail-closed). An allowed switch logs a Verbose `Switch allowed` line.

### 12.5 `[Supersede]`

Supersede relation writes + ERS-effective observations. Used by `SupersedeCommit`, `EffectiveState`, `LoadTimeSweep`, `TreeDiscardPurge`.

- Relation append: `Info: rel=<relId> old=<oid> new=<nid>`.
- Subtree count summary: `Info: Added <N> supersede relations for subtree rooted at <originId> (subtreeCount=<sc> skippedExisting=<se>)`.
- Flip MergeState: `Info: provisional=<rid> mergeState=<state> terminalKind=<kind> priorTarget=<oid>`.
- Advisory: `Info: Supersede tombstone effects: tombstoned <N> recording-scoped career actions; contracts/milestones/facilities/strategies/science-spending/science/funds/reputation/kerbals from the old subtree are removed from ELS.`
- Cycle detection: `Warn: EffectiveRecordingId: cycle detected in supersede chain starting from <id> ...`.
- Orphan relation on load: `Warn: Orphan relation=<relId> oldResolved=<b> newResolved=<b> old=<oid> new=<nid>`.
- Fully orphaned relation on load: `Info: Fully orphaned relation=<relId> old=<oid> new=<nid>; removing`.
- Tree-discard purge, one line per row: `Info: Purged supersede relation=<relId> old=<oid> new=<nid> tree=<id>`.
- (v0.9.1) Site B-1 verdict: `Info: provisional=<rid> mergeState=<state> qualifies=<b> slot=<slotIdx> rp=<rpId> focusSlot=<rp.FocusSlotIndex> focusSlotOverride=<slotIdx> classifierReason=<reason> autoSeal=<b> autoSealReason=<reason>` — the merge-time classifier verdict including separate `focusSlot` and `focusSlotOverride` fields so the source of the focus decision is greppable.
- (v0.9.1) Auto-seal observation: `Info: Auto-sealed re-fly slot=<slotIdx> rec=<rid> rp=<rpId> terminal=<state> reason=<reason>` (where `reason` is one of `stableTerminalFocusSlot`, `recordingAction:ScienceEarning:<actionId>`, `structuralMutation:<bpType>`, `downstreamBp`, `IsHardSafetyTerminal`).
- (v0.9.1) Site B-1 slot lookup failure: `Error: Site B-1 slot lookup failed for provisional=<rid> rpId=<marker.RewindPointId> originChildRec=<marker.OriginChildRecordingId> supersedeTargetId=<marker.SupersedeTargetId>` — fires when `TryResolveRewindPointForRecording` fails after `AppendRelations`; indicates a §6.22 prerequisite regression or `AppendRelations` bug.

### 12.6 `[LedgerSwap]`

Tombstone writes + reservation-recompute diagnostics. Used by `SupersedeCommit`, `LoadTimeSweep`, `TreeDiscardPurge`.

- Tombstone batch: `Info: Tombstoned <n> career actions (Contract=, Milestone=, Facility=, Strategy=, ScienceSpending=, Science=, Funds=, Reputation=, Kerbal=, Other=); <x> excluded (Seed=, Rollout=, Other=)`.
- Orphan tombstone on load: `Warn: Orphan tombstone=<tid> actionId=<aid>`.
- (Section 2.12) Dominance check before `Begin`: `Info: Merge dominance check sess=<sid> result=<pass|refuse> pool=<Funds|Science|Reputation|-> ut=<u> before=<b> after=<a>`; on a world-object refusal `world=<kerbal|facility>:<id>` replaces the pool fields; on a retire set holding a sealing row `reason=recordingAction:<Type>:<ActionId>`.
- (Section 2.12) Loss swap: `Info: Loss swap sess=<sid> variant=<A|B> repLossOld=<x> repLossNew=<y>`. Both lines are written at dialog open and again at the Merge click, followed by `context=<dialog-open|merge-click> attemptRows=<n> retireSet=<n> closure=<n>` (and `spend=<Type>:<ActionId>` on an affordability refusal).
- (Section 2.12) Variant B at the Tombstone step: `Info: Loss swap variant B applied sess=<sid> keptReplacedRepLoss=<n> tombstonedAttemptRepLoss=<n> retiring=<rid>`.

### 12.7 `[MergeJournal]`

Staged-commit phase transitions + finisher outcomes. Used by `MergeJournalOrchestrator`, `TreeDiscardPurge`.

- Phase start (Begin): `Info: sess=<sid> phase=Begin lossSwapVariant=<A|B>`.
- Phase advance: `Verbose: sess=<sid> phase=<phase>`.
- Fault injection (tests only): `Warn: Fault injected at phase=<Phase>`.
- Finisher: `Info: Finisher sess=<sid> markerWas=<present|absent> phase=<phase>`.
- Unknown phase: `Warn: Finisher: unknown phase=<p> sess=<sid> - driving forward from TreeMerge (every step is idempotent)`.
- Completion outcome: `Info: Completed from phase=<p> sess=<sid> stepsDriven=<n>`.
- Final cleared: `Info: Completed sess=<sid>`. `Verbose: sess=<sid> cleared`.
- TagRpsForReap: `Info: TagRpsForReap: promoted <n> session-provisional RP(s) for sess=<sid>`.

### 12.8 `[LoadSweep]`

Single summary line per load after `LoadTimeSweep.Run` completes.

- `Info: [LoadSweep] Marker valid=<b>; spare=<n> discarded=<r> selfSupersedes=<n> orphanSupersedes=<os> removedFullyOrphanSupersedes=<n> removedOrphanRewindRetirements=<n> orphanTombstones=<ot> strayFields=<s> discardedRps=<rps> missingQuicksaveRps=<n> orphanReFlyAnchors=<n>`.
- Pre-summary Verbose: `Verbose: LoadTimeSweep.Run: no ParsekScenario instance — skipping` when no scenario live.
- (Section 2.12) Migration: `Info: [LoadSweep] Value-sealed slots (section 2.12): found=<n> sealed=<m>` with one Verbose line per slot naming the sealing row (`recordingAction:<Type>:<ActionId>`).

### 12.9 `[UnfinishedFlights]`

Classifier + UI group decisions. Used by `EffectiveState`, `UnfinishedFlightClassifier` (v0.9.1), `UnfinishedFlightsGroup`, `UnfinishedFlightSealHandler` (v0.9.1).

Predicate verdicts (Verbose; rate-limited per `(rec, reason)` pair):

```
IsUnfinishedFlight=false rec=<rid> reason=mergeState:<state>
IsUnfinishedFlight=false rec=<rid> reason=notControllable headIsDebris=true
IsUnfinishedFlight=false rec=<rid> reason=noParentBp
IsUnfinishedFlight=false rec=<rid> reason=noScenario
IsUnfinishedFlight=false rec=<rid> reason=noMatchingRP bp=<bpId> rpCount=<n>
IsUnfinishedFlight=false rec=<rid> reason=sealedTipClosed rp=<rpId> slot=<idx>
IsUnfinishedFlight=false rec=<rid> reason=downstreamBp
    chainTipChildBp=<bpId> matchedRpBp=<bpId>
IsUnfinishedFlight=false rec=<rid> reason=stableTerminalFocusSlot
    slot=<idx> focusSlot=<idx> terminal=<state>
IsUnfinishedFlight=false rec=<rid> reason=stableTerminal terminal=<state>
IsUnfinishedFlight=false rec=<rid> reason=noTerminal
IsUnfinishedFlight=false rec=<rid> reason=noFocusSignalOrbiting
    terminal=<state>
IsUnfinishedFlight=true  rec=<rid> reason=crashed terminal=Destroyed
IsUnfinishedFlight=true  rec=<rid> reason=stableLeafUnconcluded
    slot=<idx> terminal=<state>
IsUnfinishedFlight=true  rec=<rid> reason=predictedTouchdown ...
IsUnfinishedFlight=false rec=<rid> reason=evaNotSeparation terminal=<state> crew=<name>
```

Whether an open slot is listed (Verbose, on change per recording; section 1.9). `ending` is the recording whose ending was judged:

```
UnfinishedFlightListed=<true|false> rec=<rid>
    reason=<crashed|predictedTouchdown|falling|stashed|endingUnknown|escaping|safe>
    terminal=<state> ending=<rid> rp=<rpId> slot=<idx>
```

Site A promotion (Info, one-shot per promotion, v0.9.1):

```
[UnfinishedFlights] Info: CommitTree promoted rec=<rid>
    slot=<slotIdx> rp=<rpId>
    reason=<crashed|stableLeafUnconcluded|predictedTouchdown>
```

Seal handler (Info, v0.9.1):

```
[UnfinishedFlights] Info: Seal cancelled rec=<rid>
[UnfinishedFlights] Info: Sealed slot=<slotIdx> rec=<rid>
    bp=<bpId> rp=<rpId> terminal=<state>
    reaperImpact=<willReap|stillBlocked>
[UnfinishedFlights] Error: Seal could not resolve slot for rec=<rid>
```

### 12.10 `[CrewReservations]`

Tree-discard reservation recomputation. Used by `TreeDiscardPurge`.

- Re-derive after tombstone set shrunk: `Info: PurgeTree: recomputed reservations after <n> tombstone(s) purged for tree=<id>`.
- No-op: `Verbose: PurgeTree: no tombstones purged for tree=<id> ...`.

### 12.11 `[RevertInterceptor]`

Harmony prefix decisions. Used by `RevertInterceptor.Prefix`.

- Pass-through (no session): `Verbose: Prefix: no active re-fly session ...`.
- Block: `Info: Prefix: blocking stock RevertTo<Launch|Prelaunch> sess=<sid> target=<t> facility=<f> ...`.

### 12.12 `[ReconciliationBundle]`

Invocation Restore / Capture observations. Used by `ReconciliationBundle`.

- Capture: `Info: Captured: recs=<n> trees=<m> actions=<l> routeEvents=<e> rps=<rps> supersedes=<s> rewindRetirements=<x> tombstones=<t> marker=<b> journal=<b> ...`.
- Restore: `Info: Restored: recs=<n> trees=<m> ...`, the same fields.

### 12.13 `[ERS]` / `[ELS]`

Cache rebuilds. Used by `EffectiveState`.

- ERS rebuild: `Verbose: Rebuilt: <n> entries from <raw> committed (skippedNotCommitted=<k> skippedSuperseded=<s> skippedSuppressed=<u> marker=<sessionId|none>)`.
- ELS rebuild: `Verbose: Rebuilt: <n> entries from <raw> (skippedTombstoned=<k>)`.

### 12.14 `[Recording]`

Stray-field cleanup on load. Used by `LoadTimeSweep`.

- `Warn: Stray SupersedeTargetId on committed rec=<id>; treating as cleared`.

### 12.15 `[Boundary]`

Multi-controllable classifier decisions. Used by `SegmentBoundaryLogic`.

- Classification outcome: `Info: ClassifyJointBreakResult: <outcome> originalPid=<pid> postBreakCount=<n>`.

---

## 13. Testing

### 13.1 Unit tests

The Rewind-scoped test classes in `Source/Parsek.Tests/`:

- `ActionIdMigrationTests` — `ActionId` assignment and round trip.
- `AtomicMarkerWriteTests` — `RewindInvoker.AtomicMarkerWrite` including the `Phase1And2_NoOnSaveBetween` atomicity guard.
- `BackgroundSplitRpTests` — BG-split RP capture with cached PID payload.
- `BranchPointRewindPointIdRoundTripTests` — BranchPoint.RewindPointId serialization.
- `ChildSlotEffectiveRecordingIdTests` — forward walk with cycle guard + orphan terminator.
- `CopyRewindSaveToRootTests` — quicksave copy to save-root for `GamePersistence.LoadGame`.
- `CrewReservationRecomputeTests` — dead kerbal returns active after tombstone; no-op-safe paths.
- `DiskUsageDiagnosticsTests` — directory walk, missing-dir zero fallback, 10s cache TTL.
- `EffectiveStateTests` — ERS/ELS computation, mixed-parent halt, IsVisible, IsUnfinishedFlight, EffectiveRecordingId.
- `GrepAuditTests` — CI gate: verifies the `scripts/grep-audit-ers-els.ps1` allowlist matches the current source.
- `LedgerTombstoneRoundTripTests` — tombstone serialization.
- `ActionIdMigrationTests` — ActionId assignment and round trip.
- `LoadTimeSweepTests` — marker validation, spare/discard sets, orphan logs, stray field, nested cleanup, summary.
- `MergeCrashRecoveryMatrixTests` — per-window state-invariant assertions for the 5-point crash matrix.
- `MergeJournalOrchestratorTests` - happy path, completion from every phase, idempotence, null-guard.
- `MergeJournalRoundTripTests` — MergeJournal ConfigNode round-trip.
- `MultiControllableClassifierTests` — `IsMultiControllableSplit` gate coverage.
- `PostLoadStripperTests` — ghost guard, primary match, fallback match, unrelated left alone, multi-slot conflict.
- `ReFlyRevertDialogTests` — Retry / Discard Re-fly / Cancel handlers + null callback paths; Discard Re-fly covers session-artifact clear, origin-RP promotion, journal-gate + defensive refusal, scene dispatch to `SPACECENTER` (Launch) or `EDITOR` with `EditorDriver.StartupBehaviour=START_CLEAN` + facility (Prelaunch), and survival of the origin RP across `LoadTimeSweep`.
- `ReFlySessionMarkerRoundTripTests` — marker ConfigNode round-trip.
- `ReconciliationBundleTests` — capture + restore over every field.
- `RecordingSupersedeRelationRoundTripTests` — relation ConfigNode round-trip.
- `RenameOnUnfinishedFlightTests` — rename persistence + hide-row advisory.
- `RewindCleanupClearTests` / `RewindContextTests` / `RewindLoggingTests` / `RewindTests` / `RewindTimelineTests` / `RewindTreeLookupTests` / `RewindUtCutoffTests` — overall invocation flow, log capture, tree lookup, UT-boundary behaviors.
- `RewindPointAuthorTests` — scene guard, warp drop, PID map capture, partial failure.
- `RewindPointReaperTests` — eligibility matrix, supersede walk, orphan slot, file-delete failure, idempotence.
- `RewindPointRoundTripTests` — RP ConfigNode round-trip including both PID maps.
- `RewindPrelaunchStripTests` — PRELAUNCH guard interactions.
- `SessionSuppressionWiringTests` — predicate + transition logging + chain-walker skip + map-presence gate + crew carve-out.
- `SpawnStateReconciliationTests` — post-strip state reconciliation.
- `SupersedeCommitTests` / `SupersedeCommitTombstoneTests` — commit + tombstone matrix + subtree + mixed-parent halt + idempotence.
- `TombstoneEligibilityTests` — full type matrix + 1s pairing window.
- `TreeDiscardPurgeTests` — RPs + supersedes + tombstones + reservations + marker/journal + sibling-tree isolation + state-version bumps.
- `UnfinishedFlightsGroupCannotHideTests` / `UnfinishedFlightsMembershipTests` - UI group invariants. `UnfinishedFlightsListRuleTests` - section 1.9: what is listed and what is only open.
- `EarningsReconciliationTests` — earnings-ledger interactions with tombstoned rep bundles.

The v0.9.1 stable-leaf extension adds:

- `UnfinishedFlightClassifierTests` — predicate gate matrix: `IsDebris`, per-state `TerminalOutcomeQualifies` (8 `TerminalState` values × 2 `isFocus` × 2 `noFocusSignal` × 2 EVA-vs-vessel; an EVA kerbal is `evaNotSeparation` in every cell), null-terminal, per-RP leaf gate, slot-closed gate. **Fails if:** any predicate branch verdict regresses.
- `RewindPointRoundTripTests` (ChildSlot section) — `ChildSlot.Stashed` + `StashedRealTime` round-trip through ConfigNode save/load. (The former `ChildSlotSealedRoundTripTests` was deleted with the `Sealed` / `SealedRealTime` fields; open/closed now lives in the recording's `MergeState`, covered by `CollapseSealMergeStateRegressionTests`.)
- `RewindPointRoundTripTests` (legacy-defaults cell) — there is no separate `ChildSlotStashedRoundTripTests`; the legacy half of the same class covers it. `RewindPoint_LegacyMissingStableLeafFields_LoadsDefaults` hand-builds a `POINT` node whose `CHILD_SLOT` carries no `stashed` / `stashedRealTime` keys and asserts the slot loads `Stashed = false`, `StashedRealTime = null`.
- `RewindPointRoundTripTests` — same class again, no dedicated `RewindPointFocusSlotIndexRoundTripTests`: the fully-populated cell saves `FocusSlotIndex = 1` and reads it back, and the hand-built legacy `POINT` node (no `focusSlotIndex` key) loads `-1`.
- `ReFlySessionMarkerRoundTripTests` — the `SupersedeTargetId` claim lives here, not in a `...SupersedeTargetIdRoundTripTests`: the field round-trips on both the all-fields marker and the mandatory-fields-only marker, and a hand-built legacy `REFLY_SESSION_MARKER` node without the key loads null (alongside `SelectedRootPartPersistentId = 0`).
- `ReFlySessionMarkerRoundTripTests` — likewise for `PreSessionBranchPointIds`: a populated list round-trips through repeated values, an EMPTY list survives as empty (the presence sentinel that separates "baseline known, tree had no BPs" from "legacy marker"), and a legacy node without the key loads `null` so the structural-mutation gate conservatively skips.
- `UnfinishedFlightClassifierTests` / `TreeCommitTests` / `UnfinishedFlightsMembershipTests` / `CollapseSealMergeStateRegressionTests` (the only caller of the `RecordingStore.ApplyRewindProvisionalMergeStatesForTesting` seam) — Site A coverage: stable-leaf non-focus controllable → CP; stable-leaf focus controllable → Immutable; stable-leaf debris → Immutable; crashed-leaf focus → CP (active-parent crash regression guard); crashed-leaf non-focus → CP. **Fails if:** the broader predicate misclassifies any case.
- `SupersedeCommitTests` — Site B-1 coverage, under the general class name rather than a `...MergeClassifierTests`: every cell below drives the real `SupersedeCommit.CommitSupersede` and asserts the `[Supersede]` `mergeState=` / `classifierReason=` / `autoSeal=` triple. Re-fly ending Orbiting or Landed on the chosen slot with no sealing row → `stableTerminalFocusSlot` + `Immutable`, whether the slot is the RP's static focus, a non-focus slot promoted by the override, or an RP captured with `FocusSlotIndex = -1`; Splashed → `Immutable` through the plain terminal path; `ScienceEarning` → `Immutable` (slot sealed) through `recordingAction:ScienceEarning:*`, including the origin-only marker-target and prior-supersede-lineage resolutions; Recovered/Docked/Boarded (a theory over all three) → `stableTerminal` + sealed, and a downstream structural interaction → `downstreamBp` + sealed; Destroyed with no ledger rows → CP and not sealed, and the same with non-structural part events or a loss row (a tombstone-eligible kerbal death) stays open, while Destroyed with any sealing row seals (section 2.12 Rule 1: credited `ScienceEarning`, a `ScienceSpending` row, a milestone row, every non-loss type over `TryFindRetryBlockingWorldAction_SealsOnEverySealingRowOfTheRetireSet`). **Not asserted at this site:** the SubOrbital-stays-open branch — the "still in flight, do not seal" verdict is asserted one level down against the shared classifier in `UnfinishedFlightClassifierTests` (both the override and static-focus paths return `stableLeafUnconcluded`), and `SupersedeCommitTests` only reaches SubOrbital through the slot-lookup-failure fallback cell. **Fails if:** chosen stable outcomes (Orbiting/Landed/Splashed) stay open, outcomes holding a sealing row remain re-flyable, or terminal-failure outcomes stop being retryable.
- `SupersedeCommitTests` (in-place cells) + `Bug585InPlaceContinuationRestoreTests` — **the Site B-2 matrix as written is NOT covered.** No in-place merge-classification suite exists under any name. What is in-place-specific: `InPlaceContinuationSlotLookupFailure_UsesFallbackWithoutError` (an in-place marker whose slot lookup misses degrades to the v0.9 terminal-kind classifier at Verbose, never the Site B-1 `Error`), the three `AppendRelations` self-skip cells that stop an in-place commit writing an `old == new` row or superseding one chain member with another, and `Bug585InPlaceContinuationRestoreTests` for the restore-side target swap and fork reconciliation. The seal verdicts the bullet describes — Orbiting seals, stashed-Orbiting/Landed seal (override-precedes-stashed), SubOrbital stays open, `recordingAction:*` closes, Destroyed stays retryable — are exercised only through the FORK path in `SupersedeCommitTests` and the shared classifier in `UnfinishedFlightClassifierTests`. Since both paths reach the same `ClassifyMergeStateOrThrow`, the verdicts are behaviour-covered, but no test drives them with an in-place marker.
- `SupersedeCommitTests` (`HasReFlySessionStructuralMutation_*` cells) — the gate's own coverage, not a `...StructuralMutationGateTests`: UT cutoff from `rp.UT` with the `marker.InvokedUT` fallback when the RP is missing from the scenario, and a pre-rewind breakup that stays undetected; the `PreSessionBranchPointIds` baseline filter (a pre-existing post-RP BP excluded, a new one still detected alongside it, a legacy marker without the baseline skipping the gate); lineage-set scope (same-chain tail detected, unrelated same-tree sibling and a different tree not detected, a standalone null-chain provisional detected by id alone); and the `BranchPointType` matrix (non-structural types not detected).
- `UnfinishedFlightSealHandlerTests` / `CollapseSealMergeStateRegressionTests` — Seal flips the slot's effective tip `MergeState` `CommittedProvisional -> Immutable`; `SupersedeStateVersion` bumps; idempotent on an already-`Immutable` tip; the first-commit guard (committed-tree membership OR supersede-fork identity) never re-opens a sealed tip on a later re-commit. `RewindPointReaper.IsReapEligible` matrix: every slot's tip `Immutable` -> reap; any tip `CommittedProvisional` (open) -> no-reap; any tip `NotCommitted` (recorder running) -> no-reap. `reaperImpact=stillBlocked` vs `willReap` log values.
- `RewindPointAuthorTests` — the focus-slot cells live in the author's general class, not a `...FocusSlotIndexTests`: `RewindPointAuthor.Begin` sets `FocusSlotIndex` to the slot whose recording resolves to the active vessel pid (and logs `focusSlot=`), sets `-1` when the active vessel matches no slot, and `ResolveFocusSlotIndex` returns the FIRST slot with a warning when two slots share the active pid.
- Split across three real classes; no `InvocationLinearizationTests` exists. `AtomicMarkerWriteTests` — the marker write and the recording it creates are stamped together on both branches: the in-place branch forks a fresh provisional and stamps `SupersedeTargetId` on marker and fork, the pid-mismatch branch stamps the prior tip on marker and placeholder, and `Phase1And2_NoOnSaveBetween` / `Phase1And2_SameSyncBlock_NoInterleaving` pin that no `OnSave` can observe a half-written pair. `SessionSuppressedSubtreeTests` — the wrapper contract: `ComputeSessionSuppressedSubtree(null)` and a null-origin marker both return empty, the wrapper hands out a defensive copy (poisoning the first result does not leak into the second), and `InternalClosure_OriginRootMatchesPublicWrapper` is the closure-equivalence refactor guard. `SupersedeCommitTests` — linear chain extension: `AppendRelations_ChainExtension_RootsAtSupersedeTargetPriorTip` roots the new row at the prior tip rather than the origin (so a 3-link chain resolves the origin forward to the newest attempt), and `ChainExtendsThroughCrashedReFly` guards the commit-state / ERS-visibility half — the crashed provisional stays visible and the origin drops out.
- `SupersedeCommitTests.HybridStarAndLinearGraph_ResolvesDominantTipAndAllSlotTrails` — the §7.72 hybrid topology test, a single cell rather than a `HybridSupersedeGraphTests` class: a legacy star (`probeOrig` superseded by both `probeReFly1` and `probeReFly2`) plus a linear extension onto `probeReFly1`; `EffectiveRecordingId` resolves the origin to the chain tip, and `TryResolveRewindPointForRecording` finds the same RP and slot from both the new tip and the orphaned star branch.
- `UnfinishedFlightStashHandlerTests` / `PendingStashLifecycleTests` / `RecordingsTableUIStashRewindTests` — Stash resolver matrix: spawnable stable terminals (`Landed`, `Splashed`, `Orbiting`, `SubOrbital`) accepted; `Recovered` / `Docked` / `Boarded` / Destroyed rejected; `ScienceEarning`-bearing recordings rejected; already-reaped RPs rejected (no resurrection).

Section 2.12 (built: `ReFlyValueGateTests`, `ReFlyMergeDominanceTests`, `ReFlyLossSwapJournalTests`, `ReFlySwitchGateTests`):

- **Red-first:** a facility upgrade paid by the replaced flight's contract reward reads a negative balance after the merge (section 7.79); a tech node paid by the replaced flight's lab science is never unlocked; a first-time milestone of the replaced flight is lost; a contract failure of the replaced flight is erased; the Step 3b retirement of a later-recovered vessel survives a Discard and leaves a later upgrade unpaid (section 7.83); a deadline contract reads as expired during a session (section 7.84).
- **Value gate:** the loss / sealing classification pinned per `GameActionType` and per `ReputationPenaltySource`, with a reflection cell that fails when an enum member is added without a class; every classifier arm, the Stash resolver, `CanInvoke` and Site B-1 refuse on a sealing row with `recordingAction:<Type>:<ActionId>`; a slot holding only loss rows stays open; pre-rewind rows on a spanning origin do not seal.
- **Loss swap:** variant A when the re-fly loses no more reputation than the original at every UT, variant B otherwise; variant B's tombstones carry the re-fly as `RetiringRecordingId`; the journal round-trips `lossSwapVariant` and a crash-recovered Tombstone step writes the same set.
- **Dominance check:** runs before `CommitPendingTree` from the pure row-build step and refuses with no state touched (section 7.81); the build step's rows equal the rows `FileRecordingCommitRows` then files (amounts and UTs; tags may move with the optimizer split); a re-fly that kills a kerbal a later committed recording flies is refused only when stock respawn would not return him in time; a property cell walks generated ledgers and asserts that no admitted merge lowers any pool at any UT or makes an affordable spend unaffordable.
- **Session isolation:** each switch entry point refuses a target outside the allowed set and allows the re-flown vessel and its EVA crew; awards are tagged to the causing vessel's recording; every discard path and Retry leave `Ledger.Actions` equal to the pre-invoke list apart from untagged session rows, the discard of an attempt resumed after its merge included (the science-node example from the design review is a red-first cell: the quickload undoes the node bought after the save, the discard removes the attempt's science, and science never goes below zero); the strip holds back every vessel a committed recording uses after the rewind UT.
- **Migration:** the load sweep concludes an open value-holding slot and logs it; a slot holding only losses is untouched.
- **Harness lane:** the booster case (upper stage to orbit, booster crashes in the background, re-fly it to a landing, merge) stays green and every pool after the merge is at least its value before; a second lane where the replaced flight's contract reward paid for a later facility upgrade proves the slot is never offered.

### 13.2 In-game tests (`Source/Parsek/InGameTests/RuntimeTests.cs`, Ctrl+Shift+T)

- `CaptureRPOnStaging` — asserts both PID maps populated, quicksave exists in `Parsek/RewindPoints/`.
- `SavePathRootThenMove` — no stray file left in save root.
- `WarpZeroedDuringSave` — warp drops to zero during save.
- `InvokeRPStripAndActivate` — strip counts + active-vessel PID unchanged.
- `MergeLandedReFlyCreatesImmutableSupersedeTest` — relation in list, provisional Immutable, RP reaps.
- `MergeCrashedReFlyCreatesCPSupersedeTest` — provisional `CommittedProvisional`, is Unfinished Flight, RP does not reap; re-invoke path exercises chain extension on next merge.
- `ContractTombstonesAcrossSupersedeTest` - in a live Re-Fly session, the merge's retire set holds no contract row (section 2.12, Rule 1) and no contract accepted after the session clock is Active in stock (Rule 3).
- `GhostSuppressionDuringReFlyTest` — no ghost rendering for supersede-target subtree.
- `KerbalRecoveryOnSupersedeTest` — kerbal returns active; reservation re-derived.
- `KerbalDualResidenceCarveOutTest` — live re-fly crew exempt from reservation lock.
- `UnfinishedFlightsRenderingAndNoHideTest` — UI group renders correctly and cannot be hidden.
- `F5MidReFlyResumeTest` — atomic phase 1+2 means marker validates; spare set survives.
- `MergeInterruptionRecoveryTest` — inject exception mid-merge; verify finisher behavior.
- `JournalFinisherMarkerPresentVariantTest` — marker-present variant of the finisher.
- `TreeDiscardRemovesSupersedesAndTombstonesTest` — tree-discard purge covers all scoped collections.
- `RPReapOnLastSlotImmutableTest` — RP reaps when the last slot becomes Immutable.
- `PartPersistentIdStabilityTest` — critical precondition probe: `Part.persistentId` is stable across the save/load cycle (required for `RootPartPidMap` fallback to work).

The v0.9.1 stable-leaf extension was specified as the eight in-game tests below.
**NONE of them was built under those names** (grep-verified against `Source/` on
2026-08-05: zero hits for all eight). What was actually built is recorded against
each, so this list reads as a record rather than as a plan. Three were built as
harness lanes instead of in-game tests, two were already covered under other names,
and three are NOT built and carry a named blocker.

The harness lanes referenced below live in `harness/scenarios/`; their armed
save-structure gates follow the S4.1/CL-3 three-run discipline (a report-only reading
run, then arming, then a negative control that is watched to fail and reverted).

- `MunMothershipFourProbeDeployTest` — **BUILT AS `GS-2-orbital-probe-deploy`** (harness lane, `[expectations.rewind]` ARMED: `rewindPoints = { min = 1 }`; reading run `2026-08-05_0853`, armed `_0856`, negative control `_0858`). The canonical S1 invariants are all carried: a real staging split authors a RewindPoint with a resolved `FocusSlotIndex`, the non-focus Orbiting child promotes to `CommittedProvisional` and appears in Unfinished Flights, the focus slot stays `Immutable`, and the RP survives. **Deviation, recorded honestly:** N = 1 deployed child rather than 4. The invariants are identical modulo slot count — nothing in `ApplyRewindProvisionalMergeStates` or `IsReapEligible` is cardinality-sensitive — but the 4-probe *fan-out* itself is not exercised. Per-slot Fly / Seal semantics are covered separately by the in-game `Rewind` category (below), not by this lane.
- `AutoParachuteBoosterFocusUpperStageTest` ("Critical regression guard") — **BUILT AS `GS-1-auto-chute-booster`** (harness lane, `[expectations.rewind]` ARMED: `rewindPoints = { max = 0 }`; reading run `2026-08-05_0824`, armed `_0832`, negative control `_0836`). A routine two-stage flight: the booster is non-focus and Landed, the focus upper stage is Landed, both resolve `Immutable`, and **the RP REAPS** — asserted as `rewindPoints = { max = 0 }` in the produced save plus the reaper's own log tokens. **Deviation, and it is a physics constraint rather than a shortcut:** the named test's "upper stage focus + **Orbiting**" is UNREACHABLE in stock. A chuting booster left unloaded below ~25 km is deleted by stock KSP, so a focus stage that actually reaches orbit cannot coexist with a booster that lands — that shape is S2 (crashed), and `GS-1` flight 2 measured exactly it when the two halves failed to separate and collided. The Orbiting-focus-gate direction is carried by `GS-2`'s focus-slot measurement instead. **Between `GS-1` and `GS-2` both branches of `RewindPointReaper.IsReapEligible` are now armed** — every slot tip `Immutable` (reap) and at least one tip `CommittedProvisional` (no reap).
- `InvertedFocusBoosterUpperStageOrbitingTest` — **BUILT AS `GS-2-orbital-probe-deploy`**, which is exactly this shape: focus stays on the crewed upper stage, the probe-cored half is released Orbiting and non-focus, it IS in Unfinished Flights, and the RP stays alive (the armed `rewindPoints = { min = 1 }` floor).
- `StrandedEvaKerbalRescueTest` — **RETIRED 2026-09-27** (§1.5: no EVA Re-Fly exists to test). Former note, kept for history: **NOT BUILT.** Blocker: the harness cannot address a specific RewindPoint slot from a mission, because the live RewindPoint id and its slot count are not in the `RecordingState` seam payload. The additive fix is already proposed and scoped in `docs/dev/todo-and-known-bugs.md` ("Rewind-in-flight", proposed fix (b): extend `TestCommandRecordingState.BuildPayload` — additive, pure, xUnit-coverable, read-only in an AnyScene verb). Automatable once that lands.
- `BreakupSurvivorMatrixTest` — **NOT BUILT AS A FLIGHT**, deliberately: a deterministic mid-air structural breakup is flake-bait, and `GS-1` flight 2 is the evidence (its unplanned breakup was a collision that no spec could have scheduled). The classifier matrix it describes is UNIT-covered — crashed → `CommittedProvisional`, Landed → `Immutable`, Orbiting-on-the-focus-slot → `Immutable` — across `UnfinishedFlightClassifierTests` (including the `reason=crashed` assertion), `TreeCommitTests`, `UnfinishedFlightsMembershipTests` and `CollapseSealMergeStateRegressionTests` (the only caller of the `ApplyRewindProvisionalMergeStatesForTesting` seam). **Still uncovered:** the per-RP leaf gate for a survivor that keeps the SAME recording id through the breakup. No test asserts that case.
- `CrossTreeDockDuringStableLeafReFlyTest` — **NOT BUILT.** Blocker: an RP quicksave's slot vessels are `CreateCopy()` clones of the host save's donor craft with only identity fields re-stamped (`StampVesselIdentity` touches no coordinate), so a re-fly always begins at the donor's position — it cannot reach a foreign orbiting station. This is the same limitation `CL-3-refly-crew-tombstone` records as "remedy (b) not taken". Named follow-up; needs a fixture whose RP quicksave carries a genuinely orbital slot vessel.
- `ReflyStableTerminalAutoSealTest` — **ALREADY COVERED UNDER OTHER NAMES.** The in-game cells are `MergeNonFocusReFlyToOrbitImmutableTest`, `MergeReFlyToSubOrbitalKeepsSlotOpenTest`, `MergeAndSealReFlyClosesSlotTest` and `MergeReFlyStructuralMutationAutoSealsTest`, all in the `Rewind` category and all driven live by `R7a-rewind-session-absent` / `R7c-rewind-spacecenter`. The manual-Stash variant is unit-covered by `UnfinishedFlightStashHandlerTests`, `PendingStashLifecycleTests` and `RecordingsTableUIStashRewindTests`; the supersede side by `SupersedeCommitTests` / `SupersedeCommitTombstoneTests`.
- `SealAndNoUnsealTest` — **ALREADY COVERED UNDER OTHER NAMES:** `UnfinishedFlightSealHandlerTests` and `CollapseSealMergeStateRegressionTests` (the unit half — a sealed `Immutable` tip is never re-demoted by promotion), plus the seal-dialog and stable-leaf group-seal cells in the `Rewind` category driven by `R7c-rewind-spacecenter`.

**Question raised by `GS-3-switch-nudge-deployed`, RESOLVED AS AN IMPLEMENTATION CHANGE (2026-08-05).** A no-input stock switch onto a deployed stable leaf caused the classifier to evaluate the SWITCH SEGMENT instead of the slot's origin recording — the segment's `VesselSwitchContinuation` branch point matches no RewindPoint, so it was rejected `reason=noMatchingRP` while the origin recording (the one the RP slot points at) was never evaluated at all. No promotion followed, both slots resolved `Immutable`, and the RP reaped: the leaf was dropped from Unfinished Flights after a single no-input click. Measured as a controlled A/B — `GS-3` run `2026-08-05_0903` against `GS-2` run `2026-08-05_0853`, one fixture, one mission, one changed step, `rewindPoints` 0 vs 1 in the produced saves. This contradicted S17 of `docs/dev/research/extending-rewind-to-stable-leaves.md` §8 ("probe still terminal Orbiting after the nudge. UF ... v1 over-includes nudged probes; player handles via Seal"), where over-inclusion is the deliberate bias and the player is meant to close the row themselves.

S17 stands and the code was fixed, not the intent. Reading the produced save closed the last gap in the forensics: the origin recording carries **no `terminalState` key at all** — a BG-member switch consumption closed it without classifying a terminal, so it failed `IsUnfinishedFlightCandidateShape` before `TryQualify` ever ran, which is why no `[UnfinishedFlights]` line named it. The fix is two-part: (1) the BG-member switch-consumption route stamps a classified terminal on the recording it closes, reusing the same finalization-cache-then-live-classify pair every other background close uses; (2) both UF gates resolve the terminal through `VesselSwitchContinuation` branch points via `EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations` — a switch bp is an observation boundary on the SAME vessel, not a consumption, while every other branch-point type still stops the walk so the `downstreamBp` reject keeps its original meaning. Tracked in `docs/dev/todo-and-known-bugs.md` under `GS3-NUDGE-DROPS-UNFINISHED-FLIGHT`; the harness spec re-flew green post-fix (run `2026-08-05_1132`), its window inverted to `rewindPoints = {min 1}`, and it is now ARMED as the fix's regression guard (armed confirm `_1142`, negative control `_1147`).

### 13.3 Grep-audit CI gate

- `scripts/grep-audit-ers-els.ps1` scans every source file outside the allowlist for raw `RecordingStore.CommittedRecordings` or `Ledger.Actions` reads.
- `scripts/ers-els-audit-allowlist.txt` lists the permitted exemptions with rationale comments. Each exemption has an inline `[ERS-exempt]` comment at the call site.
- `GrepAuditTests.GrepAudit_AllRawAccessIsAllowlisted` fails the build on any un-allowlisted raw read.

### 13.4 Crash-recovery reviewer sign-off

The pre-impl spec's v0.5 sign-off condition was "crash recovery matrix covers every window." `MergeCrashRecoveryMatrixTests` asserts per-window state invariants for the crash-point cases; `MergeJournalOrchestratorTests` exercises the forward-completion paths via `FaultInjectionPoint` + `DurableSaveForTesting` seams. Together they cover every crash window referenced in section 6.12's failure-recovery matrix - every window completes forward (`Begin` / `TreeMerge` / `Split` / `Supersede` / `Tombstone` / `Finalize` / `Durable1Done` / `RpReap` / `MarkerCleared` / `Durable2Done` / `Complete`).

### 13.5 v0.9.1 migration tests

- Legacy save with already-reaped split RPs has empty UF group for those splits (no retroactive surfacing). **Fails if:** the upgrade tries to resurrect deleted RPs.
- Legacy save with live RPs whose Landed siblings are Immutable: row count unchanged from v0.9.0. **Fails if:** Landed terminals start qualifying.
- Legacy save with live RPs whose Orbiting non-focus siblings are Immutable: `ApplyRewindProvisionalMergeStates` does NOT re-promote. **Fails if:** the `noFocusSignal` short-circuit doesn't fire on legacy RPs.
- Legacy save with a live EVA RP whose kerbal Landed: no row surfaces on either side (the load-time EVA reap is deleted, section 7.68). **Fails if:** an EVA kerbal or the vessel side of an EVA RP surfaces in UF.
- Post-upgrade fresh deploy: spawn a multi-controllable split, leave probes orbiting, commit. Verify the new RP has `FocusSlotIndex >= 0`, the probes promote to CP, and the row appears in UF. **Fails if:** the motivating case stops working for new RPs.

### 13.6 Log-assertion tests (v0.9.1)

- `[UnfinishedFlights] Verbose` reasons for each predicate gate appear with the right structured values. **Fails if:** the diagnostic catalog drifts from the predicate.
- `[UnfinishedFlights] Info: Sealed ... reaperImpact=...` log appears with the correct impact computation.
- `[Supersede] Error: Site B-1 slot lookup failed ...` log appears in the (intentionally-induced) test scenario where the §6.22 prerequisite is broken.
- `[Supersede] Info: provisional=... focusSlot=N focusSlotOverride=M` includes both fields so the source of the focus decision is greppable.
- Shared-classifier diagnostic test: assert that Site B logs the same classifier reason Site A would have produced on the same `(Recording, ChildSlot, RewindPoint)` triple, while separately asserting Site B's stricter merge result. **Fails if:** the diagnostic predicate drifts or the merge-close policy regresses.

---

## Appendix A — Gameplay Scenarios

### A.1 Booster recovery (the motivating case)

1. Player launches an AB stack: upper stage B (crewed capsule) on top of booster A (probe core + parachute, intended for recovery).
2. Staging: the decoupler fires. A and B split. Both controllable → RP-1 is captured (one-frame-deferred quicksave under `Parsek/RewindPoints/`). PidSlotMap records B and A by Vessel.persistentId; RootPartPidMap records their root-part PIDs.
3. Player flies B to orbit. A is BG-recorded; the player gets no chance to deploy the chute in time and A crashes into the ocean.
4. Player returns to Space Center. Merge dialog -> Merge to Timeline. Tree commits: ABC Immutable, B Immutable (Orbited), A CommittedProvisional (Crashed, terminal kind classifies as Crashed). RP-1 survives the scene load as a normal staging RP (`SessionProvisional=true`, `CreatingSessionId=null`) and is promoted to persistent when the tree commits. Recordings tab shows the Unfinished Flights virtual group containing A with `Fly` + `Seal` buttons.
5. Player opens the Recordings tab, finds A under Unfinished Flights, clicks **Fly**. The `Confirm: Re-Fly` dialog says it takes the player to the moment after the separation, what goes back with the clock and what stays (section 6.8). Player clicks **Fly**.
6. Scene reloads into FLIGHT at the staging moment. A is the active vessel (live physics); B has been stripped and now plays back as a ghost from its committed recording. ABC plays back as a ghost up to the split moment, then terminates. Player's career state matches what it was immediately before Rewind (B's orbit entry + all milestones / contracts are intact).
7. Player deploys A's parachute and lands it safely on the launch pad. Recorder finalizes A' with TerminalKind=Landed.
8. Merge dialog -> Merge & Seal. `MergeJournalOrchestrator.RunMerge` drives through the eleven phases. A -> hidden (superseded); A' -> Immutable + effective slot-1 representative. This example writes no tombstones because A has no reviewed recording-scoped career action rows to retire. RP-1 reap-eligible (both slots Immutable) -> quicksave released, scenario entry removed, BranchPoint back-reference cleared.
9. Unfinished Flights is now empty. The timeline shows B's orbit entry AND A's safe landing (the sealed slot points at `A'` via the supersede relation); both play back on any subsequent rewind-to-launch.

### A.2 EVA re-fly (retired 2026-09-27)

This example walked a kerbal who slipped off a ladder being re-flown from an EVA Rewind Point. Under the 2026-09-27 ruling (§1.5) an EVA authors no Rewind Point, so the example no longer exists: the player recovers an EVA mistake with F9 (quickload) or by discarding the flight before it is merged.

### A.3 Docking merge + re-fly

1. Player launches a tanker to rendezvous with a station. Lander undocks from the station; both controllable → RP captured.
2. Player flies the tanker. Lander is BG-recorded. Due to an autopilot bug the lander de-orbits and crashes.
3. Merge. Lander CommittedProvisional Crashed → Unfinished Flight. Tanker Immutable.
4. Player rewinds. Lander is live; tanker plays back as a ghost; the station stays real, unless a committed flight uses it after the split: then it is held as a ghost (section 2.12 Rule 3) and step 5 cannot dock with it.
5. Player manually flies the lander back up and docks with the station. Recording terminates at dock; `TerminalKind = Docked` → maps to Landed kind → Immutable merge.
6. Supersede `{Lander → Lander'}`. Station's tree unchanged. RP reaps if the tanker slot is also Immutable.

### A.4 Revert-during-re-fly (3-option dialog)

1. Player is in the middle of an A.1-style booster re-fly. Rocket barely controllable after re-entry.
2. Player hits Esc → Revert to Launch. `RevertInterceptor.Prefix` sees the active marker → spawns the 3-option dialog.
3. **Retry from Rewind Point**: dialog dismisses. `RetryHandler` clears the marker, generates a fresh session id, re-invokes `RewindInvoker.StartInvoke(rp, slot)`. Scene reloads back to split moment with a new provisional A''. The old A' is now a zombie for the next load-time sweep (or for the current-session load cycle's sweep if another save happens first).
4. **Discard Re-fly**: dialog dismisses. `DiscardReFlyHandler` removes the provisional A' from `CommittedRecordings`, promotes the origin RP to persistent (`SessionProvisional=false`, `CreatingSessionId=null`) so `LoadTimeSweep` does not reap it, clears the marker + journal, bumps the supersede state version, then stages the origin RP's quicksave through the save-root copy path and calls `GamePersistence.LoadGame` + `HighLogic.LoadScene(GameScenes.SPACECENTER)`. The player lands in the Space Center at the RP's UT. The Unfinished Flights entry is still present (the origin crash recording remains visible as an `Immutable` legacy crash or `CommittedProvisional` current crash, and its RP was promoted, so `IsUnfinishedFlight` continues to resolve true). Career state is unchanged. The tree's other committed supersede relations, tombstones, and Rewind Points are preserved — other re-fly attempts already merged into the tree are unaffected.
5. **Continue Flying** (or Esc): dialog dismisses and the flight runs again. Player keeps trying.

The same 3-option dialog appears when the player picks Revert-to-VAB (or Revert-to-SPH for a spaceplane). Retry's behaviour is identical (RP quicksave is FLIGHT-scoped — Retry lands back at the split moment in FLIGHT, not in the editor). Discard Re-fly in that case pre-sets `EditorDriver.StartupBehaviour = EditorDriver.StartupBehaviours.START_CLEAN` and `EditorDriver.editorFacility = facility` before `HighLogic.LoadScene(GameScenes.EDITOR)` so the scene swap lands in the VAB or SPH as originally clicked, with a fresh editor against the just-loaded career.

### A.5 Crash-quit-resume mid-re-fly

1. Player is 30 seconds into a re-fly. Home power fails. KSP dies without saving.
2. Player reopens KSP, loads the save. `ParsekScenario.OnLoad` loads the scenario including the `REFLY_SESSION_MARKER` that was on disk from the last F5 quicksave (if one was taken during the session) or from the last auto-save.
3. `MergeJournalOrchestrator.RunFinisher` runs first; no journal present (the player wasn't in the middle of merging), returns false.
4. `RewindInvoker.ConsumePostLoad` runs; no `RewindInvokeContext.Pending`, returns.
5. `LoadTimeSweep.Run` runs. `MarkerValidator.Validate` checks the six durable fields against the current scenario state. If the provisional recording from the session is still in `CommittedRecordings` with `MergeState == NotCommitted` AND the origin recording + RP + tree all resolve AND `InvokedUT` is in the past → marker valid. Spare set = {provisional, RP}. No discard.
6. `RewindPointReaper.ReapOrphanedRPs` runs. The RP is in the spare set and session-provisional; nothing to reap.
7. Player picks up where they left off. The live scene may need them to recover physics state (KSP's own auto-save quirks), but the Parsek-side re-fly session is intact.

Alternative: if the scenario state drifted (e.g. the provisional was corrupted on disk), `MarkerValidator` fails on the first mismatching field, emits `[ReFlySession] Warn: Marker invalid field=<f>; clearing`, clears the marker, and the nested-cleanup pass discards the provisional + session-provisional RPs. The player reverts to the pre-invocation state, with Unfinished Flights still showing the original retired sibling (because its CommittedProvisional stays). They can click Fly again.

---

*End of Rewind to Separation design doc.*

