# Recordings and Snapshots Around Dock / Undock Points

This document explains exactly how Parsek structures recordings, branch points, and snapshots as the player docks two vessels together and later undocks them. It is the reference for anyone working on logistics, re-fly, ghost playback, or the tree/segmentation pipeline — every change to those subsystems must keep the contracts here intact, because route-proof, ghost continuity, and ledger correctness all depend on snapshots landing at the right phases.

The walkthrough uses the 2026-05-18 dock-2 playtest as a concrete reference (`logs/2026-05-18_0015_logistics-v0-dock-test-2/`). Numbers refer to that run.

---

## 1. The actors

At a dock / undock event there are three distinct entities Parsek tracks:

1. **The two physical KSP vessels.** Each has a `persistentId` (PID). Pre-dock there are two; post-dock there is one merged vessel; post-undock there are two again (often with a different PID for the half that emerged from the docking port).
2. **Recordings.** A `Recording` is a flat time-series of trajectory points + structural events + snapshots for a single vessel identity. Each carries `VesselPersistentId`, `ExplicitStartUT`, `ExplicitEndUT`, and (since v0 logistics) optional `RouteConnectionWindows`.
3. **Branch points.** A `BranchPoint` (declared in `Source/Parsek/Core/BranchPoint.cs`) is the tree-topology node that connects parent recording(s) to child recording(s) at a structural event. The `Type` enum distinguishes `Undock`, `EVA`, `Dock`, `Board`, `JointBreak`, `Launch`, `Breakup`, `Terminal` (never written), `VesselSwitchContinuation`, `GroundPartPlaced`, `InventoryTransfer`. Dock and Board are "merge" branch points (N parents -> 1 child); Undock and EVA are "split" branch points (1 parent -> N children).

These three layers are independent but coupled through ids: branch points reference recording ids in `ParentRecordingIds` / `ChildRecordingIds`, and each recording stores its own `ParentBranchPointId` / `ChildBranchPointId` so the tree can be traversed in either direction.

---

## 2. KSP's vessel-PID semantics through a dock cycle

This is the part you have to keep in mind everywhere, because Parsek's logic depends on it.

### 2.1 Dock event

KSP fires `GameEvents.onPartCouple(data)` where `data.from.part` and `data.to.part` are the two coupling parts.

- The merged vessel keeps the `persistentId` of the half stock makes dominant (`Vessel.GetDominantVessel`), which can be either side, so the merged PID is one of the two pre-dock PIDs and the other half's PID is gone; on undock, the half that does not keep the merged PID gets a fresh one (`ChainTipStaleVessel`, `FlightRecorder.StartRecording`). Never assume which side survived: read the merged vessel. (In the playtest the pre-dock vessels were `2167625385`, the transport rover, and the destination rover, and the merged vessel's PID was `3965530352`.)
- `data.from.vessel` is the absorbed side. Briefly after `onPartCouple` fires, KSP destroys this vessel object; its parts have been reparented onto `data.to.vessel`.
- The transient pre-reparent window is small but real. When Parsek reads `data.from.vessel.persistentId` and `data.to.vessel.persistentId` at the top of `OnPartCouple`, both values are still meaningful — but a `FlightRecorder.FindVesselByPid(data.to.vessel.persistentId)` call later in the same frame returns a vessel object whose `parts` list already includes both sides' parts.

This timing window is why we capture the pre-couple partner snapshot at the top of `OnPartCouple` (see §5.1).

**A couple between two other ships.** Stock docks any two loaded ships whose ports meet, flown or not. When both sides are known and neither is the recorded vessel, `OnPartCouple` logs `neither ship is the recorded vessel` and arms nothing (`ParsekFlight.IsCoupleBetweenOtherVessels`). A second couple while a merge is already pending is exempt: it can absorb the ship the first one merged into, and the pending merge follows it.

**A dock nobody flies.** When at least one of those two ships is a background member of the live tree, the background recorder branches the dock itself, with or without a recorder running (`BackgroundRecorder.MemberDocks.cs`, todo BACKGROUND-SHIP-ABSORBED-KEEPS-NO-ENDING). No handler hears the absorbed ship go: `Part.Couple` removes it with `DestroyImmediate`, which fires `onVesselDestroy` and not `onVesselWillDestroy`. `OnPartCouple` therefore calls `NoteMemberDock` while both ships are alive (`DecideMemberDock` is the rule), and the next Update, or any earlier flush of the background recorder (save, scene exit, commit, recorder start, ship switch), runs `CompletePendingMemberDocks`. The tree shape is section 3's: each member ends `Docked` at the couple, the Dock branch point lists the surviving ship first and has the absorbed one as target, and the merged child goes on in `BackgroundMap`. With a ship outside the tree on one side there is one parent and the target stamp is the claim on that ship, whichever side it was on. There is no route window and `TransferKind` stays empty, because nobody flew the transfer. Two debris pieces are left alone.

**The claw moves the focus first.** A docking port couples and then switches the active vessel (`ModuleDockingNode.DockToVessel`). `ModuleGrappleNode.Grapple` does the opposite when the active vessel is the absorbed side, and for a grabbed kerbal the switch comes even before `Grapple`. `ClawGrabScope` (opened by `Patches/ClawGrabScopePatches.cs`) marks that call, so `OnVesselSwitchComplete` keeps the recorder live for the `onPartCouple` that follows in it.

### 2.2 Undock event

KSP fires `GameEvents.onPartUndock(undockedPart)` where `undockedPart` is the docking port that decoupled.

- At the moment `onPartUndock` fires, the parts of the un-decoupled half are typically still owned by the original merged vessel (`undockedPart.vessel.persistentId == mergedPid`). KSP creates the new vessel object for the separated half asynchronously, usually within the same frame but after `onPartUndock` returns.
- KSP fires `onPartUndock` once, with the transient (pre-reparent) PID. The follow-up that always arrives is a different event: `GameEvents.onVesselsUndocking(oldVessel, newVessel)`, fired at the END of the same `Part.Undock()` call with both vessels fully split and carrying their final persistentIds.
- **Authoritative handler (main PR #943, merged 2026-05-21):** Parsek subscribes to `onVesselsUndocking` and authors the Undock branch there via `DeferredUndockBranch`. `OnPartUndock` no longer drives the split or schedules discovery; it only captures the `Undock` structural-event snapshot plus a pre-split origin seed (`pendingUndockRootPartSeed`) for `OnVesselsUndocking` to consume. The earlier transient-state deferred-discovery coroutine (`DeferredHandleTransientUndock`) was removed in that merge, because it conflated "no follow-up `onPartUndock`" with "no follow-up event" and worked around the un-updated PID instead of using the correct event. The transient-state subsections below (§6.4 and the §7.3 walkthrough) describe that superseded approach and are kept for historical context only.

**Verified KSP event contract (decompiled `Part.Undock(DockedVesselInfo)`, KSP 1.12.5).** Inside one `Part.Undock()` call, in order:

1. `GameEvents.onPartUndock.Fire(this)`: fired FIRST, exactly once, before any split work. The part still belongs to the combined vessel, so `undockedPart.vessel.persistentId == mergedPid` here. This is the only `onPartUndock.Fire` in the method; do not expect a second one.
2. `attachJoint.DestroyJoint()`: synchronous; this is where the docking-port `onPartJointBreak` fires (consumed by `recorder.ConsumePendingJointBreakCheck()` so the within-segment PartDestroyed fallback does not also process the split). The same undock also releases autostrut joints whose child is the vessel's root part, which fire `onPartJointBreak` with force 0; both recorders skip a break on the root part, so it never names the split cause (a root break arriving first once made an undock read as DECOUPLE).
3. The split: a new `Vessel` is created (`AddComponent<Vessel>()`, fresh `Guid`), parts are reparented and removed from the old vessel.
4. `GameEvents.onVesselsUndocking.Fire(oldVessel, vessel)`: fired LAST, **unconditionally on every code path** (both the `newVesselInfo == null` branch and the `newVesselInfo != null` / sub-assembly / EVA branch converge on this single `Fire` immediately before `return`). `oldVessel` keeps the merged PID; `vessel` is the freshly split-off half with its final new PID.

So `onVesselsUndocking` is the guaranteed, final-PID signal for any docking-port undock. Empirically confirmed: log `2026-05-21_2236_switch-dock-transfer-undock` shows `OnPartUndock` ("deferring branch to onVesselsUndocking") then `OnVesselsUndocking:entry` ~23 ms later (`recordedPid=9871332 oldPid=9871332 newPid=1013512573`), then `Tree branch created: type=Undock`.

After the split completes (next frame), `FlightGlobals.Vessels` contains both halves as separate `Vessel` objects with separate PIDs. Each half's `vessel.parts` list contains only its own parts.

### 2.3 Docked parts that turn

Todos DOCKING-PORT-TURNS and DOCK-ROTATE-TURNS (2026-12-28). Rule: two docked ships turned against each other turn on the replay too, about the port, at the time and by the angle they really did, and a loop's next pass starts them where they stood at first.

What turns. Stock (decompiled `ModuleDockingNode`, KSP 1.12.5): with `canRotate`, Rotation Locked off and electric charge, the port turns the CHILD part of the docked pair, with every part beyond it, about the port's axis towards `targetAngle` (15 degrees either way, 2.5 degrees a second, unless the part says otherwise), and turns its ring back so that the two rings go on facing each other. The mod Dock Rotate turns the same joint without a limit, and its motor parts turn whatever hangs on one of their nodes. Neither is a robotic servo and neither raises an event.

What is recorded. The servo events `RoboticMotionStarted`, `RoboticPositionSample` and `RoboticMotionStopped`, in degrees, on the part that carries the joint. No save format change: the module number tells what turned. **These numbers are given out in one place, `JointTurn` in `Recording/JointTurn.cs`:**

| Module number | Part of the event | Value |
|---|---|---|
| 160 to 175 | the child part of a docked pair, k-th docking port | the angle of the joint |
| 176 to 191 | the part with the k-th `ModuleNodeRotate` (Dock Rotate) | the angle of the joint at that node |
| 192 to 207 | a docking port's part, k-th port | the angle of its ring against the part, 0 at rest |
| 208 to 210 | a trailer hitch of Feline Utility Rovers (`HitchBend`; `mod-compatibility-notes.md`) | the x, y and z part of its bend against the parent |
| 211 | the part behind the second port of a weld by Konstruction, or behind what Kaboom!'s glue took out | how far it stands from its first place, in metres |

A servo's number is its place among the servos of its part, so no part comes near 160. A build without this code looks for a servo with such a number, finds none and skips the event: its ghost keeps the shape of the snapshot.

- The angle is measured on the two parts (`JointTurn.JointAngleDegrees`), never read from a module; the modules are asked only whether they turn. So a station that flexes writes nothing, and neither do a port that settles after a dock and a turn under half a degree.
- `IsRotating` alone is not trusted for the end. KSPCommunityFixes replaces stock's turning (`DockingPortRotationDriftAndFixes`: it drives both ports from the child's side) and leaves the flag on for good at the parent's port once that one has turned; stock leaves it on after an undock in the middle of a turn. So a joint turns while a port says so and its `driveTargetAngle` has not reached `JointTargetAngle` (`JointTurnPoll.PortTurnsItsJoint`), and a ring while its port says so and the ring moves (`JointTurnSource.RingTurns`).
- An angle is written only where a straight line between the written ones would be more than half a degree off, and at least every 1.75 s: a steady turn costs about one event every two seconds.
- An undock, or a joint that breaks, ends a turn at the angle it had: the flown recorder writes that before it forgets the parts that left (`JointTurnPoll.EndTurnsOfPartsGone`), which stock asks of it inside the undock. The next recording's snapshot holds the turned ships.
- A port with `canRotate` off is never read, so parts that borrow the docking module for a motion of their own (Flexible Docking) are left to their own reader.
- On the ghost (`GhostVisualBuilder.JointTurns.cs`) the child part and everything beyond it follow a frame at the joint, like a servo's (`ServoFollowerPlanner`). A recording without such an event builds no frame. The rings of a docked pair are also set from the snapshot, as stock sets them on load.
- A piece of a flight is drawn on by the ghost of the piece before it only when that ghost has every joint the next one turns (`JointTurn.CoveredBy`).
- A turned port is an action of a visit (`SwitchSegmentNoOpClassifier`), like a servo's motion.

**A weld by Dock Rotate** (`JointWelder`) removes both ports and hangs the parts behind them on each other, which fires stock's joint break and part death. `JointWeld` tells the recorders so: no separation is written, and the two ports go without an explosion. Once the welder has joined the parts, one `DockedEndSwitched` event (`JointWeld.Closed`) hangs the welded half on the part behind the other port at its new place, so the replay closes the gap as well.

**A weld by Konstruction** (`ModuleWeldablePort.PerformWeld`, one call; `KonstructionWeldPatch`) does the same at once and also moves the part behind the second port, with everything beyond it, up into the ports' place. Its ports really explode, with a small blast, and are recorded so.

- Rule: a welded ship stays whole on the replay, its two ports blow, and its far half stands where the weld put it, from the moment of the weld; a loop's next pass starts it as two docked ships again.
- The move is written by whichever recorder has the ship when the second port dies (`JointWeld.RecordSlide`): the mod has moved the half by then. A `RoboticMotionStarted` at 0 and a `RoboticMotionStopped` at the full way, both at the time of the weld, on number 211.
- The ghost moves that half along the line from the second port to the first, as the mod does (`TryBuildWeldSlide`). A ghost built from a snapshot taken after the weld has no two docked ports there and needs no move.
- Not shown: "Compress Parts (Rotate)" also turns the one part behind the second port on the spot. The replay shows that from the ship's next recording on. The small struts the mod adds at a weld are not drawn.

**The glue of Kaboom!** (`Kaboom.Welding.PerformWeld`, one call; `KaboomWeldPatch`) is a copy of that weld, and the same events are written. It takes out two docked ports, or one ordinary part that is held by two nodes and carries one part.

- Rule: with the glue on, the part (or both ports) explodes on the replay and the ship stays whole: what was behind it moves up into its place at that moment. Without the glue the part only explodes, and what hung on it parts as in stock.
- A part can move up more than once, when parts before it go one after the other. The value counts from its first place, so each move starts where the last one ended (`JointWeld.MovedSoFar`).
- The snapshot has no docked ports to show the way then. The ghost takes the part the moved one hangs on, if it died at the moment of the first move (`JointTurn.TryFindGluedPart`), and the line between that part's two nodes. In a snapshot from after the glue the moved part hangs on one that did not die then, and no move is made.
- Not shown: a second move in another direction than the first follows the first one's line. A part that already turns on a joint of its own keeps its place. The small struts are not drawn.

---

## 3. Tree topology at a dock

At a dock event, Parsek creates a `BranchPoint` with `Type = Dock` and `MergeCause = "DOCK"`. The branch point joins:

- **Parents:** the recordings that existed before the dock (typically two — one for each docking vessel).
- **Child:** a single new merged-vessel recording that starts at the dock UT.

```
Pre-dock state                       Post-dock state
==============                       ===============

[Recording A]    [Recording B]       [Recording A]    [Recording B]
  pid=2167...     pid=3965...          terminal=Docked  terminal=Docked
  active rec      active rec           ChildBranchPointId=BP
                                            \              /
                                             \            /
                                              [BranchPoint BP]
                                                 type=Dock
                                                 mergeCause=DOCK
                                                 targetVesselPid=3965...
                                                       |
                                                       v
                                                 [Recording C]
                                                   pid=3965... (merged)
                                                   ExplicitStartUT = dockUT
                                                   ParentBranchPointId=BP
                                                   RouteConnectionWindows=[...]
```

### 3.1 What parents look like after the dock

Both parent recordings get:

- `ExplicitEndUT = dockUT` — closed at the exact dock moment.
- `TerminalStateValue = TerminalState.Docked` — marks the recording's terminal classification.
- `ChildBranchPointId = BP.Id` — back-link to the branch point.
- `MarkFilesDirty()` — sidecars need to be re-saved.

If only one of the two pre-dock vessels was Parsek-tracked (the cross-tree case), the absorbed/foreign side has no recording to close. In that case the branch point has only one `ParentRecordingIds` entry - the active side - and the merged child still proceeds normally. See `CreateMergeBranch` in `Source/Parsek/Controllers/ParsekFlightSplitBrancher.cs`.

The branch point's `targetVesselPid` (`BranchPoint.TargetVesselPersistentId`) carries the couple-event partner identity UNCONDITIONALLY for Dock merges (except when the partner is an EVA kerbal, a claw grab; a kerbal taking an external seat stamps the seat's vessel): since the stamp decoupling (`docs/dev/design-dock-event-graph.md` section 6.1) it is stamped independently of route eligibility via `ResolveBranchPartnerStampPid` -> `pendingDockPartnerPid` -> `BuildMergeBranchData`'s `branchPartnerPid` parameter, so a route-ineligible dock (partner with neither a pre-couple snapshot nor a known recording) still names who it docked with — derivable retroactively once the partner's tree commits. The route surfaces (`TransferTargetVesselPid` / `TransferKind` below, the route window, the phantom-spawn supersede) keep reading the route-eligibility-GATED pid. Board merges are not stamped in v1 (design Q1).

Beside the pid, `targetVesselGuid` (`BranchPoint.TargetVesselGuid`, optional, absent on older saves) carries the partner's live `Vessel.id`, read from whichever couple-event side holds the stamped pid (`ParsekFlight.ResolveDockPartnerGuidFromEvent` -> `pendingDockPartnerGuid` -> `branchPartnerGuid`). The pid is craft-baked and freed when the partner is absorbed, so a relaunch of the same craft can reuse it; the chain walker and the cross-tree dock links read the claim's launch from this guid first (`MissionCrossTreeDock.ResolveClaimLaunchGuid`).

### 3.2 What the merged child looks like

A new `Recording` is created via `BuildMergeBranchData` (in `ParsekFlight.cs`). It carries:

- `RecordingId` — fresh GUID.
- `VesselPersistentId = mergedPid` (the survivor PID = `data.to.vessel.persistentId`).
- `VesselName = ResolveLocalizedName(mergedVessel.vesselName)`.
- `ExplicitStartUT = dockUT`.
- `ParentBranchPointId = BP.Id`.
- `VesselSnapshot` / `GhostVisualSnapshot` — full ConfigNode snapshots of the merged vessel (see §5.2).
- `TransferTargetVesselPid` and `TransferKind` — populated when the merge is route-eligible (a Dock with a non-zero `routeTargetVesselPid`); used by the logistics analyzer.
- `RouteConnectionWindows` — list of `RouteConnectionWindow` entries. At dock creation, exactly one open window is appended (see §6).

A fresh `FlightRecorder` is started on the merged child via `StartRecording(isPromotion: true)`. From the player's perspective, recording continues uninterrupted across the dock — they don't see a pause — but in the data model the trajectory is split at the dock UT into two recordings.

---

## 4. Tree topology at an undock

An undock is a **split** branch point. One parent recording, two children (one per separated half).

```
[Recording C, merged]                         [Recording C]
  active rec, pid=3965...                       terminal=Docked? (no, see below)
                                                ChildBranchPointId=BP'
                                                     |
                                                     v
                                               [BranchPoint BP']
                                                  type=Undock
                                                  splitCause=UNDOCK
                                                  /              \
                                                 v                v
                                          [Recording D]     [Recording E]
                                            pid=3965...      pid=<new>...
                                            (survivor)       (separated half)
                                            ParentBranchPointId=BP'
                                                                ParentBranchPointId=BP'
```

In the 2026-05-18 playtest, the undock didn't actually split the recording (we'll get to that in §7), but in the normal case:

- The merged parent `Recording C` gets `ExplicitEndUT = undockUT` and `ChildBranchPointId = BP'.Id`. Its `TerminalStateValue` is left untouched (Docked / Recovered / etc. are merge-specific; undock just ends the merge).
- Two new children are created. The recorder follows the active vessel into `Recording D`; the other half goes into the background recorder as `Recording E`.
- A half with no command part and no crew is debris and does not end the merged recording: the recorder resumes on it. The half gets a debris recording of its own from the undock on, under a `JointBreak` branch point with `SplitCause = "UNDOCK"` and `ParentContinues = true`, built from the snapshot and pose `OnVesselsUndocking` takes in the undock itself (`RecordUndockedHalf`, todo UNDOCKED-DEPOT-NOT-RECORDED). It is marked `Recording.UndockedHalf`, and so is a further half with no command part that leaves in the same frame (`TryFeedConcurrentUndockToCoalescer`): no route window closes there, the split rules read no fence there, and loops and routes read the tree without it (`RecordingTree.WithoutUndockedHalves`), a later dock with it included. The one exception is a debris half that is the RECORDED vessel while focus moved to the departing half (a crewed tug leaving a probe-less depot that kept the root part): resuming would bind the recorder to the focused tug while the recording keeps the depot's pid, so `DeferredUndockBranch` branches instead (`ShouldBranchUndockWhenFocusLeftTheRecordedDebrisHalf`), the tug active and the depot in the background (todo UNDOCK-FOCUS-MOVE-RECORDS-UNDER-WRONG-VESSEL).
- The `BranchPoint`'s `SplitCause = "UNDOCK"`, `DecouplerPartId = undockedPart.persistentId`.
- The route window's `UndockUT` is written on `Recording C` (the parent), or on the earlier leg that carries the window when the stay was split (6.2.1; on `C` as a completed copy when that leg is committed), via `RouteSplitStay.TryCompleteWindowAtUndock`. See 6.3.

### 4.1 EVA, joint-break, breakup

These are also split branch points (`Type = EVA`, `Type = Breakup`). The structural mechanics are the same — one parent, multiple children — but their `SplitCause` / `BreakupCause` fields differ, and they don't carry route windows.

An undock whose two ends are a vehicle and an EVA kerbal is an EVA, not an Undock (owner ruling 2026-10-24: undock is between vehicles, a vehicle plus a kerbal is an EVA). Stock reaches `onVesselsUndocking` this way when a kerbal leaves an external command seat (`KerbalEVA.EjectFromSeat` undocks the kerbal's own part) and when a claw releases a grabbed kerbal (`ModuleGrappleNode.Release` undocks the grabbed part), and fires no `onCrewOnEva`. `OnVesselsUndocking` classifies the shape first (`SegmentBoundaryLogic.ClassifyUndockShape`) and sends `KerbalLeftVehicle` to the hatch EVA's deferred branch (`HandleKerbalLeftVehicleUndock` -> `DeferredEvaBranch`): `Type = EVA`, the crew name on the kerbal child, the vehicle backgrounded whatever its crew or command state, no route window and no Rewind Point. The ship in front can be a background leg that nothing records live (the first-change watch waits): `TryBranchKerbalOffBackgroundSeat` then branches him off that leg and keeps the background recorder from recording him again (`LeaveOutOfPendingSplitCheck`). Off a background ship nobody flies the background recorder writes the same `Type = EVA` branch (`BranchKerbalsWhoLeft`), after the ship's split check, so a piece that leaves in the same frame keeps its own branch and cause. Taking the seat stays a Dock merge.

---

## 5. Snapshots: what gets captured when

There are five distinct kinds of "snapshot" in the dock/undock pipeline. Don't conflate them.

### 5.1 Pre-couple partner snapshot — `pendingDockPartnerSnapshot`

**Captured in:** `OnPartCouple`, BEFORE `recorder.AppendStructuralEventSnapshot` and `StopRecordingForChainBoundary`.

**Of what:** the partner vessel only (the side of the couple pair that ISN'T the recorder's vessel), while `data.from.vessel` and `data.to.vessel` still reference distinct vessel objects (i.e. KSP hasn't reparented yet).

**Why:** the route window's `DOCK_ENDPOINT_RESOURCES` and `DOCK_ENDPOINT_INVENTORY` must reflect the partner's pre-dock state. Once KSP reparents the parts onto `data.to.vessel`, any `FindVesselByPid(mergedPid)` snapshot includes both sides' parts and resource extraction over-counts. This was sub-bug A in the 2026-05-18 playtest: `DOCK_ENDPOINT_RESOURCES = LiquidFuel 400/800` instead of the endpoint's actual `200/400`.

**Stored as:** `ConfigNode pendingDockPartnerSnapshot` + `uint pendingDockPartnerSnapshotPid` on `ParsekFlight`. Consumed in `CreateMergeBranch` and cleared in `ClearDockUndockState` and the deferred-merge cleanup paths.

**When this can be null:** the retroactive `onPartCouple (tree, retroactive)` branch (where `OnPhysicsFrame` stopped the recorder before `OnPartCouple` fired) ALSO captures this snapshot now (post-fix), provided `data.from.vessel` and `data.to.vessel` still reference distinct vessels at retroactive-event time. If KSP has already reparented by then, the snapshot can't be captured and `CreateMergeBranch` falls back to `TryDeriveEndpointPartPidsFromPartner` (live vessel → active-tree recording → committed recording), accepting the over-count risk. The retroactive path is rare in practice.

### 5.2 Merged-vessel snapshot — `mergedSnapshot`

**Captured in:** `CreateMergeBranch`, via `FlightRecorder.TryBackupSnapshot(mergedVessel)` after `FlightRecorder.FindVesselByPid(mergedPid)`.

**Of what:** the post-couple merged vessel (`data.to.vessel`), which by this point holds all parts from both pre-couple sides.

**Why:** the merged child recording needs a full vessel snapshot for ghost playback (`mergedChild.VesselSnapshot = mergedSnapshot.CreateCopy()` for serialization, `mergedChild.GhostVisualSnapshot = mergedSnapshot` for visual rendering). The route window's `DockTransportResources` are also extracted from this snapshot — the merged snapshot is correct for transport's contribution because `TransportPartPersistentIds` only contains transport's parts.

**Stored as:** transient local in `CreateMergeBranch`; persisted via `mergedChild.VesselSnapshot` and `mergedChild.GhostVisualSnapshot`.

### 5.3 Structural event snapshot (couple side)

**Captured in:** `OnPartCouple`, via `recorder.AppendStructuralEventSnapshot(dockEventUT, dockInvolved, "Dock")` and the mirrored `backgroundRecorder?.AppendStructuralEventSnapshot(...)`.

**Of what:** a high-fidelity `TrajectoryPoint` at the exact dock UT for each vessel still in the recording. The point is flagged as a structural-event boundary (see `Pipeline-Smoothing structural event snapshot UT=...`). It lands in the parent recording's active section.

**Why:** ghost playback needs a precise sample at the boundary so the trajectory doesn't interpolate across the dock seam, and the optimizer uses the flagged point to gate splittable boundary detection.

**Important:** this is a `TrajectoryPoint`, not a full vessel snapshot. Resources/inventory aren't captured here — that's the route window's job.

### 5.4 Structural event snapshot (undock side)

**Captured in:** `OnPartUndock`, BEFORE `recorder.StopRecordingForChainBoundary`, via the same `AppendStructuralEventSnapshot(undockEventUT, undockInvolved, "Undock")` mechanism.

**Of what:** a `TrajectoryPoint` at the undock UT for the recorded vessel (filtered by `RecordingVesselId`).

**Why:** mirrors the couple-side rationale. Required for `Trajectory-Anchor` candidate detection and visual continuity.

**What follows:** `OnPartUndock` writes this point before the split; `OnVesselsUndocking` then stops the recorder and queues the branch (section 6.3).

### 5.5 Route window snapshots (dock-side and undock-side)

These live on the `RouteConnectionWindow` record attached to the merged child recording. See §6 below — they're complex enough to deserve their own section.

---

## 6. RouteConnectionWindow lifecycle

The route window is the data structure logistics uses to compute "what cargo moved during this dock window?" It lives on the merged child recording (`Recording.RouteConnectionWindows`) and goes through three phases.

### 6.1 Phase 1: window opened at dock

`CreateMergeBranch` calls `RouteProofCapture.BuildDockRouteConnectionWindow(...)` when `branchType == BranchPointType.Dock && routeTargetVesselPid != 0`. The returned window is appended to `mergedChild.RouteConnectionWindows`.

Fields populated at dock:

| Field | Source | Notes |
|---|---|---|
| `WindowId` | `"dock-{dockUT:R}-target-{targetPid}"` | Stable id for cross-referencing |
| `DockUT` | merge UT | The structural-event UT |
| `UndockUT` | `double.NaN` | Sentinel — overwritten at undock |
| `TransferTargetVesselPid` | partner PID from event | The endpoint vessel |
| `TransferKind` | `DockingPort` or `Grapple` | A docking port, or a claw |
| `TransportPartPersistentIds` | from `transportSnapshot` parts | Recorder vessel's pre-dock parts |
| `EndpointPartPersistentIds` | from pre-couple partner snapshot (preferred) / `bgParentRec.VesselSnapshot` / committed recording | Partner's pre-dock parts only |
| `DockTransportResources` | `ExtractResourceManifest(mergedSnapshot, transportPids)` | Filtered to transport parts |
| `DockEndpointResources` | `ExtractResourceManifest(endpointPreCoupleSnapshot ?? mergedSnapshot, endpointPids)` | Partner's pre-dock state when override available |
| `DockTransportInventory` | same source as transport resources | |
| `DockEndpointInventory` | same source as endpoint resources | |
| `EndpointAtDock` | partner vessel's body/lat/lon/alt at couple UT | For dispatch-time endpoint resolution |
| `TransferEndpointSituation` | partner's `Vessel.situation` enum | LANDED / ORBITING / etc. |

`IsComplete` returns `false` while `UndockUT` is still NaN. `RouteAnalysisEngine` ignores incomplete windows.

### 6.2 Phase 2: docked window in progress

While the merged child is recording, the player transfers fuel / cargo through stock KSP UI. No route-window mutation happens during this phase — the resources/inventory are just on the merged vessel's parts, and they move freely. The route window's dock-side baselines stay frozen.

#### 6.2.1 A stay another event splits (todo ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED)

An EVA, a boarding or another ship's undock ends the merged recording and starts a new leg; the window stays on the first one. At the undock that ends the stay `Logistics/RouteSplitStay.cs` finds it:

- **The way back** goes from the recording the undock ends over the branch points (never by pid or guid), through the ship's side of an EVA and of a boarding, and ends at the first Dock merge. The newest open window on it whose two part sets the undock parts is completed with that undock's time and cargo. An undock that parts something else (another ship leaving) leaves the window open for a later one, and so does the later release of a part the ship took off the station: the other half must hold the root part the station had at the dock (`EndpointRootPartUId`).
- **Parts that left during the stay** count on their own side with what they held when they left (the leaving leg's ghost snapshot), so a ship that leaves with its fuel is neither a delivery nor a pickup. If no recording holds a left part that could hold cargo, the window stays open.
- **A stay that was saved while docked** (Space Center, quit, a switch to another ship, then back and undock): the dock's recording is committed, and committed rows never change. The undock writes a completed copy of its window, with the same `WindowId`, on the recording it ends; the saved window stays open. A return within a few seconds that records on into the saved recording ends the same way at the commit: the saved row keeps its open window, and the row appended behind it takes the closed one.
- **One dock, two windows:** `RouteWindowPairs.WindowsOf` is how every reader asks for a recording's docks when it matters whether or when one ended (the stops, the check for docks with no undock, the start at a mine, the docked stays, the middle-stop drawing). On the path read it gives the open window as its completed copy, at the dock's own recording, and leaves the copy out where it is held. A copy off the path closes nothing: a Re-Fly that replaced the undock leaves the dock open until its own undock.
- **Cargo of a stay saved while docked** is believed only when nothing else can have moved it, because nothing recorded the pair while the player was away (`RouteSplitStay.SavedStay.cs`). No copy is written, and the log names the reason, when (a) a recording of another flight that still counts holds a dock that began during the stay and has a part of the pair on either side, or (b) the ship gained more of a resource than the other vessel lost plus what was mined while docked. For (a) a dock from before the stay does not count: that ship was part of the pair at the dock (a station module), and its leaving is the rule above. Part ids repeat in every launch of a craft file, so what another flight docked WITH is cleared when its launch id is known to be neither ship's. A stored part from nowhere is refused by the analysis in any stay. A stay in one sitting is read as it always was.
- **Refused, with a log line, never guessed:** a window behind a later dock (another ship brought cargo into the pair, or the ship carried a payload on), and a ship Parsek put back in the save with new part ids (the two part sets of the window are not in its halves). The route analysis then refuses the flight as it does for older flights.
- **Reading it back:** the window's undock lies past its recording's end. `RouteSplitStay.IsClosedOnPath` accepts it only when the undock at that time is on the flight's own path, so an attempt a Re-Fly replaced does not close the dock. The middle-stop drawing hides the station's parts on every leg. A landed split stay is played as recorded (`split-stay` on the `Docked stay cuts:` line); in orbit the laps docked come from the first leg alone.
- **A ship nobody flies** (a kerbal outside clicks Undock on it): `BackgroundRecorder.CloseDockOfBackgroundUndock` closes the window and binds a start-docked origin the same way, and the branch point is an `Undock` that names the port (todo ROUTE-BACKGROUND-UNDOCK-NOT-READ). Only the undock of two docked vessels (`onPartUndock`) is one; a port built onto the ship stays `JointBreak` + `UNDOCK`, as it does on the flown ship. Recordings from before 1.0.6 hold the pair's undock as `JointBreak` + `UNDOCK` too and keep it.

### 6.3 Phase 3: window closed at undock (current path: onVesselsUndocking)

This is the single live path after main PR #943 (merged 2026-05-21). `OnPartUndock` captures the `Undock` structural-event snapshot + the pre-split origin seed, then KSP fires `onVesselsUndocking(oldVessel, newVessel)` at the end of the same `Part.Undock()` call. `OnVesselsUndocking` calls `StopRecordingForChainBoundary` and queues `DeferredUndockBranch(oldPid, newPid, undockRootPartSeed)`. One frame later, the coroutine:

1. Finds the new (separated) vessel via `FlightRecorder.FindVesselByPid(newVesselPid)`.
2. Calls `CreateSplitBranch(BranchPointType.Undock, activeVessel, newVessel, branchUT)`.
3. `CreateSplitBranch` snapshots both halves (`activeSnapshot` for the active vessel, `bgSnapshot` for the background half).
4. Calls `RouteSplitStay.TryCompleteWindowAtUndock(activeTree, parentRec, branchUT, isCommitted, activeSnapshot, bgSnapshot)`, which calls `RouteProofCapture.TryCompleteLatestRouteConnectionWindow` when the parent has the open window and walks back (6.2.1) when it has not. A window on a committed leg is completed as a copy on the parent.
5. `TryCompleteLatestRouteConnectionWindow` finds the latest incomplete window on the parent and calls `CompleteRouteConnectionWindowAtUndock(window, undockUT, activeSnapshot, bgSnapshot)`.
6. `CompleteRouteConnectionWindowAtUndock`:
   - Verifies `TryVerifyRoutePartSetsSeparated` — each snapshot must contain transport-side parts OR endpoint-side parts, never both, with exactly one snapshot per side. If a single snapshot still has parts from both sides, completion fails (KSP hasn't fully split — should never happen with the +1-frame defer).
   - Writes `window.UndockUT = undockUT`.
   - Computes `UndockTransportResources` and `UndockEndpointResources` from the side-scoped snapshots.
   - Computes `UndockTransportInventory` and `UndockEndpointInventory` analogously.

After this, `IsComplete` returns `true` and `RouteAnalysisEngine.AnalyzeTree` will consider the window viable. Net cargo movement = `UndockTransportResources - DockTransportResources` (transport deltas) and `UndockEndpointResources - DockEndpointResources` (endpoint deltas), which by conservation must sum to zero per resource.

**The same block ALSO binds the start-docked origin proof - see section 6.5.**

### 6.4 Phase 3: window closed at undock — transient-state path (SUPERSEDED, historical)

> **Superseded by main PR #943 (2026-05-21).** This subsection describes the removed `DeferredHandleTransientUndock` workaround. Undock recording is now driven by `OnVesselsUndocking` (§6.3); both paths funnel through the same `CreateSplitBranch` -> `TryCompleteLatestRouteConnectionWindow` sink, so route-window completion is unaffected. Retained for historical context only.

When `onPartUndock` fired only once with `newPid == recorder.RecordingVesselId` (transient state, no follow-up `onPartUndock`), the path was identical to the normal one with one extra discovery step:

1. `OnPartUndock`'s transient branch writes the `Undock` structural-event snapshot, stops the recorder, sets `pendingSplitInProgress = true` / `pendingSplitRecorder = recorder`, and schedules `DeferredHandleTransientUndock(undockedPartPid)`.
2. The coroutine waits one frame for KSP to finish the split.
3. Walks `FlightGlobals.Vessels` for a vessel whose pid differs from the recorder's `RecordingVesselId` AND whose `parts` list contains `undockedPartPid` (the docking-port part KSP told us about at event time). This identifies the un-decoupled half regardless of which side KSP assigned the new pid to.
4. Validates the new vessel passes `IsTrackableVessel` and the branch-dedup check.
5. Calls `CreateSplitBranch(BranchPointType.Undock, activeVessel, newVessel, undockUT, stoppedRecorder)` — the SAME entry point the normal chain-split path uses. This produces an Undock branch point, per-half recordings, and (because the parent has an open `RouteConnectionWindow`) calls `TryCompleteLatestRouteConnectionWindow` internally to write `UndockUT` and the post-undock resource/inventory manifests.

Fallbacks: if no separate vessel can be found (KSP didn't actually split — false alarm), the coroutine calls `ResumeSplitRecorder` to put the recorder back on the merged child. Same for the debris case (`!IsTrackableVessel`). The route window stays open in those degenerate cases, which is correct — there was no real undock.

Idempotency vs follow-up events: stopping the recorder + setting `pendingSplitInProgress = true` means any follow-up `onPartUndock` from KSP early-returns at the top of `OnPartUndock` (`recorder == null` and/or `pendingSplitInProgress` guard). No double-processing.

---

### 6.5 The undock binds the start-docked origin (P12, 2026-09-02)

The `CreateSplitBranch` block that completes a route window is also where a start-docked `RouteOriginProof` gets its origin. It is a second, independent consumer of the undock split, and it exists because nothing at recording start can say which half of a settled dock is the supply origin.

- **Capture (recording start) names no origin.** `FlightRecorder.CaptureStartRouteOriginProofIfDocked` reads BOTH halves of the seam off the docking-node pair and stores them as `RouteOriginProof.StartDockedPair` (`HalfA` = the near node's own half, `HalfB` = the facing node's), each with the part-`persistentId` set it owns on the merged vessel, derived by cutting the seam edge in the merged part tree (`RouteProofCapture.TrySplitPartsAcrossSeam`). `StartDockedOriginBindState` is `PairPendingBinding` and `StartDockedOriginRootPartUId` is 0. There is NO vessel-type discriminator any more: bases are ordinary vessels, and a route candidate is defined by transfers and docks. The pair is written onto the tree recording at once when the recording is at its birth and the tree holds no dock of this stay (`WriteStartDockedPairAtBirth`); the recorder's stop adopts it otherwise. While it waits for the undock the codec saves the part sets and start manifests of both halves too, so a quickload keeps them.
- **Bind (undock).** `RouteSplitStay.TryBindStartDockedOrigin` (called by `ParsekFlightSplitBrancher.CreateSplitBranch` and by `BackgroundRecorder.CloseDockOfBackgroundUndock`) -> `RouteProofCapture.TryBindStartDockedOriginAtUndock` matches the two post-split part sets against the two captured halves and binds the origin to **the half the RUN was not flying**. Which half the run WAS flying is decided by `RouteProofCapture.ResolveTransportHalfAtUndock`: a `RouteConnectionWindow` on this recording, or on an earlier leg of the same split stay (`RouteSplitStay.WindowsOfStay`), that WITNESSED the pair's dock names its own transport (derived at the dock from the recording's own pre-couple part set) and OUTRANKS everything; otherwise the post-split ACTIVE side, with the docked-span cargo flow as a cross-check. Focus used to be the whole rule and is now the fallback - it is only a proxy for "which half is the run", and it is wrong whenever the merge made the partner dominant (measured 2026-09-03: rover C took fuel off rover B, KSP held focus on B, and the binder named C its own origin). **The cross-check never REVERSES the halves**: "the half that gained is the transport" is false on a delivery, where the endpoint gains, so a contradicting flow logs a `RouteOriginProof transport half overridden: ... resolved=refused` Warn naming both halves and REFUSES the bind rather than swapping it. The shape REFUSALS from `ClassifyUndockOriginBinding` are never overruled either. Matching is by part set, never by vessel pid: a `persistentId` is craft-baked and proves no physical identity.
- **Bind gate.** `RouteProofCapture.ClassifyOriginBindGate` decides whether the seam may name an origin at all. A transport-half `Gain` always binds. When the recording WITNESSED the dock and the transport gained nothing, this is a delivery or a no-op re-dock and NOTHING is written (`RouteOriginProof bind skipped: ... reason=SkipDeliveryWindow`) - a vessel the transport only gave cargo TO is a destination. A cargo flow that contradicts focus with no window to arbitrate refuses too (`reason=SkipFlowContradictsFocus`). When the witnessing window is on an EARLIER leg of the stay, this recording saw only the last part of it, so the pickup is measured over the whole stay with `ClassifyPredecessorPickup`: that window's dock manifest against its own undock manifest, or against the transport half at the undock when the window stayed open (its recording is committed). A load before the split is a pickup (`GainFromPredecessorWindow`), cargo given away or given back is a delivery, also when the last recording alone took some back; the bind line then reads `transportSignal=WitnessedDockWindow dockWitnessed=0` and names the earlier leg as `predecessor=`. Otherwise, when no dock was witnessed, the load predates the recorder and the unvalidated `Carried` stamp is kept as observability. Write-once means first **valid** bind wins: only a pickup-validated `BoundAtUndock` is final.
- **Transport scoping.** The bind replaces `StartTransportResources` / `StartTransportInventory` with the transport half's own captured manifests and re-extracts the end manifests scoped to the same half. Before the bind the manifests are the whole merged pair's, which is the only honest baseline while both halves are one `Vessel`.
- **Transfer validation.** The transport half's manifest at the undock is compared with its start manifest: a rise in any admitted resource is `Gain`; otherwise non-empty admitted cargo is `Carried`; otherwise `None`. Only `Gain` sets `StartDockedOriginPickupValidated` (design 19.2.2 item 2, the "Loaded" provenance); `Carried` is observability, never an origin.
- **Pid stamping is guid-gated.** The ORIGIN half's live pid (read off whichever post-split vessel holds that half - the origin can land on either side of the split now that the run's actions choose the transport) is stamped only when it is not the recorded launch's own pid under `VesselLaunchIdentity`. When the merge made the origin dominant, the recording's own pid IS the origin's pid and the stamp is refused as `RefusedSameLaunch` even though the origin is a different vessel; that costs only the pid corroboration, because the root part `flightID` is the identity either way and `RouteEndpointResolver` tries the root-part step first. `RouteAnalysisEngine.IsSelfOriginProof` is the read-side floor against a proof whose two roots are one vessel.
- **Write-once.** Only a PICKUP-VALIDATED `BoundAtUndock` is final: an unvalidated `Carried` stamp is observability, not an origin, and a later seam that measures a real gain on the transport half may still bind. A later delivery undock cannot move the origin onto the delivery endpoint either way - a validated slot refuses the rebind, and an unvalidated one meets the bind gate, which writes nothing on a witnessed dock the transport did not gain at.
- **Never bound.** A recording that ends still docked is stamped `UnboundAtStop` at the ordinary recorder stop (a chain-boundary stop is the first half of a split and is exempt). An unbound proof - pending or `UnboundAtStop` - is kept as evidence but `RouteAnalysisEngine.HasDockedOriginProof` refuses it, so it is never forwarded as an origin.

Logging: `RouteOriginProof pair captured:` at start, `RouteOriginProof bound at undock:` (which half, why, the guid decision, the pickup delta) at the split, and `RouteOriginProof unbound:` with a reason on every path that does not produce an origin.

### 6.6 Windows are per dock; stops are derived (todo ROUTES-FINISH-1-0-6 A7)

Every dock opens its own window and every undock closes it, so a transport that docks, undocks and docks again at one vessel records two windows, on two recordings (the second dock is a two-parent Dock when the vessel is a background vessel of the tree). Nothing at capture time joins them. The route analysis groups consecutive windows at the same vessel into one visit (`Logistics/RouteVisits.cs`; design `docs/parsek-logistics-supply-routes-design.md` 5.5.1) and makes one stop of it with the net cargo, so the recording shape, the windows and the proof hashes stay as described above.

## 7. Concrete walkthrough: the 2026-05-18 dock-2 playtest

Two rovers, both named "rover fuel transfer":
- Vessel A (destination): pid `3965530352`, parked in place with `LiquidFuel = 200 / 400` in one mk2 tank.
- Vessel B (transport): pid `2167625385`, freshly launched, `LiquidFuel = 200 / 400` in its own mk2 tank.

Active recorder is on vessel B from UT 98.5 onwards (Recording `430d3a0d`).

### 7.1 At dock (UT 118.06)

KSP fires `onPartCouple` with `data.from.vessel.pid=2167625385`, `data.to.vessel.pid=3965530352` (or possibly a freshly-rebound merged PID — log shows `mergedPid=3965530352`).

**Parsek-side timeline:**

1. `OnPartCouple` runs. Resolves `partnerPidFromEvent=3965530352`. Eligibility passes via `partnerSnapshotCaptured=True` (the pre-couple partner snapshot worked) and/or `partnerKnown=True` (the partner has a recording in `activeTree.Recordings`/`CommittedRecordings`).
2. Pre-couple partner snapshot captured: `pendingDockPartnerSnapshot` = snapshot of vessel A (pid `3965530352`) with its 28 parts and `LiquidFuel = 200/400`.
3. Structural event snapshot appended to recording `430d3a0d` at UT 118.06 (Dock).
4. `recorder.StopRecordingForChainBoundary()`. `430d3a0d` gets `ExplicitEndUT = 118.06`, `TerminalStateValue = Docked`.
5. `pendingTreeDockMerge = true`, `pendingDockMergedPid = 3965530352`, `pendingDockRouteTargetPid = 3965530352`.

Next frame, `HandleTreeDockMerge` runs:

6. `CreateMergeBranch(BranchPointType.Dock, mergedPid=3965530352, activeParentId=430d3a0d, bgParentId=null, mergeUT=118.06, ...)`. The merge UT is the instant the recorder stopped in step 4 (`FlightRecorder.LastStopUT` through `ParsekFlight.ResolveMergeBranchUT`, never before its last sample), not its last trajectory sample, which adaptive sampling can leave seconds older (todo BOARD-POINT-AT-STALE-SAMPLE); a Board merge reads it the same way.
7. Merged-vessel snapshot captured: 28 parts, `LiquidFuel = 400/800` (both tanks now on the merged vessel).
8. `mergedChild = Recording 5b385a6f`, `VesselPersistentId=3965530352`, `ParentBranchPointId=BP(40c3ad0d)`, `VesselSnapshot = mergedSnapshot.CreateCopy()`.
9. Route window built: `endpointPreCoupleSnapshot = pendingDockPartnerSnapshot`, so `DockEndpointResources` extracts from the partner's pre-dock state → `LiquidFuel = 200/400` (correct!). Window appended to `5b385a6f.RouteConnectionWindows`.
10. Recorder restarts on `5b385a6f` with `isPromotion=true`. `ChildBranchPointId` set on `430d3a0d`.

Tree state after dock:
- `430d3a0d` (parent, terminal Docked, ExplicitEndUT 118.06)
- `BP(40c3ad0d)`, Type Dock, mergeCause DOCK, targetVesselPid 3965530352
- `5b385a6f` (child, ExplicitStartUT 118.06, RouteConnectionWindow open)

### 7.2 During docked window (UT 118.06 → 144.76)

Player drives the merged rover and triggers stock fuel transfer: pumps 200 LF from vessel A's tank to vessel B's tank. Net merged-vessel total stays at 400 LF; individual tank balance shifts.

Recorder `5b385a6f` samples ~60 trajectory points across 26.7 seconds. The route window is unchanged (its dock-side baseline is frozen).

### 7.3 At undock (UT 144.76)

KSP fires `onPartJointBreak` for `dockingPort2` (the endpoint-side docking port, structural=T), then `onPartUndock(dockingPort2)`. The `undockedPart.vessel.persistentId = 3965530352` (KSP hasn't reparented yet).

> **SUPERSEDED, historical (main PR #943, 2026-05-21).** Steps 1-7 below describe the removed `DeferredHandleTransientUndock` workaround. In the current code, `OnPartUndock` captures the snapshot + origin seed only, then `OnVesselsUndocking(oldVessel=3965530352, newVessel=3077499886)` fires at the end of `Part.Undock()` and queues `DeferredUndockBranch`, which performs the same `CreateSplitBranch` -> `TryCompleteLatestRouteConnectionWindow` work shown in step 8. The tree state, snapshots, and completed route window are identical.

**Parsek-side timeline (superseded transient path):**

1. `OnPartUndock` entry. `newPid = 3965530352 == recorder.RecordingVesselId` → transient state.
2. Writes the `Undock` structural event snapshot to the merged child recording's active section (the `dockingPort2` part as `undockInvolved`, plus the survivor `Vessel` via `FlightGlobals.Vessels` lookup if available).
3. Stops the recorder synchronously (`StopRecordingForChainBoundary`).
4. Sets `pendingSplitInProgress = true`, `pendingSplitRecorder = recorder`, schedules `DeferredHandleTransientUndock(undockedPartPid=895685739)`.

Next frame:

5. `DeferredHandleTransientUndock` runs. KSP has now split the vessels: vessel A keeps pid `3965530352` (the survivor with the empty tank); vessel B gets new pid `3077499886` (the full tank).
6. Coroutine walks `FlightGlobals.Vessels` for a vessel whose pid is not the recorder's RecordingVesselId AND whose parts include pid `895685739` (the docking port). Finds vessel pid `3077499886` (the transport-side half).
7. Verifies it's trackable (passes `IsTrackableVessel`), passes branch dedup, then calls `CreateSplitBranch(BranchPointType.Undock, activeVessel=mergedChild side, newVessel=3077499886, branchUT=144.76, stoppedRecorder)`.
8. `CreateSplitBranch` runs the normal Undock pipeline:
   - Closes `5b385a6f`'s `ExplicitEndUT = 144.76` and sets `ChildBranchPointId`.
   - Creates Undock `BranchPoint` (type=0) with parent `5b385a6f`, children = two new recordings.
   - Snapshots both halves.
   - Creates new active-side recording (continues on survivor pid 3965530352) and background-side recording (transport pid 3077499886).
   - Calls `RouteProofCapture.TryCompleteLatestRouteConnectionWindow(parentRec=5b385a6f, ...)` → writes `UndockUT = 144.76`, `UndockTransportResources[LiquidFuel] = 400/400`, `UndockEndpointResources[LiquidFuel] = 0/400`.

Tree state after undock (with the new fix):
- `430d3a0d` (parent, terminal Docked)
- `BP(40c3ad0d)`, Type Dock
- `5b385a6f` (merged child, ExplicitEndUT=144.76, ChildBranchPointId=BP', RouteConnectionWindow COMPLETE)
- `BP'`, Type Undock, parent=`5b385a6f`
- `R_new_survivor` (continues on pid 3965530352)
- `R_new_transport` (background, pid 3077499886)

The recording tree now reflects the undock split correctly. Both halves have continuous recording coverage post-undock.

### 7.4 At commit (UT 154.56)

Player commits the tree. `5b385a6f` gets `ExplicitEndUT = 154.56`, terminal classification, sidecars written. `RouteAnalysisEngine.AnalyzeTree(40f429f8)` walks the source path (via `CollectSourcePathRecordingIds`), finds `5b385a6f.RouteConnectionWindows[0]` is complete, accepts the candidate, computes the delivery manifest from `UndockTransportResources - DockTransportResources` (and the endpoint side). The flight then shows up as a route candidate in the Logistics window; no dialog opens.

---

## 8. Where each piece of state lands in persistent.sfs

For a save authored after a dock/undock cycle:

```
RECORDING_TREE
  id = ...
  rootRecordingId = <pre-dock recording id>
  activeRecordingId = <merged child id>          # while they are still docked
  RECORDING <pre-dock>                            # parent A
    explicitEndUT, terminalState=Docked, childBranchPointId
  RECORDING <merged-child>                        # the dock branch's child
    parentBranchPointId
    transferTargetPid, transferKind
    ROUTE_CONNECTION_WINDOWS
      WINDOW
        windowId, dockUT, undockUT
        transferTargetPid, transferKind, transferEndpointSituation
        TRANSPORT_PART_PIDS / ENDPOINT_PART_PIDS
        DOCK_TRANSPORT_RESOURCES / DOCK_ENDPOINT_RESOURCES
        UNDOCK_TRANSPORT_RESOURCES / UNDOCK_ENDPOINT_RESOURCES
        DOCK_TRANSPORT_INVENTORY / DOCK_ENDPOINT_INVENTORY
        UNDOCK_TRANSPORT_INVENTORY / UNDOCK_ENDPOINT_INVENTORY
        ENDPOINT_AT_DOCK
  BRANCH_POINT
    id, ut, type=2 (Dock)
    parentId, childId, mergeCause=DOCK, targetVesselPid
```

After an undock there are additional entries:
- The merged child gets `childBranchPointId` set, `explicitEndUT` advanced to the undock UT.
- A new BRANCH_POINT with `type=0` (Undock), parents the merged child, children the two post-undock halves.
- Two new RECORDING nodes for the halves, each with `parentBranchPointId` set.

---

## 9. Known gaps and invariants to preserve

When modifying any code in this area, do not violate:

1. **`onPartCouple` semantics — capture pre-couple state before KSP reparents.** Any new snapshot or PID reference that's supposed to reflect the partner's pre-dock state must be taken inside `OnPartCouple`, before `StopRecordingForChainBoundary`, while `data.from.vessel != data.to.vessel`. Once `CreateMergeBranch` runs (next frame), `FindVesselByPid(mergedPid)` returns the merged vessel and pre-dock state is gone.
2. **Undock is driven by `onVesselsUndocking`, not by a second `onPartUndock`.** `onPartUndock` fires once with the transient (pre-reparent) PID and only captures the structural snapshot + origin seed; the authoritative split signal is `onVesselsUndocking(oldVessel, newVessel)` at the end of `Part.Undock()`, where both pids are final. Do not reintroduce a transient-PID deferred-discovery coroutine.
3. **Route window completion is idempotent.** `TryCompleteLatestRouteConnectionWindow` checks `IsComplete` and returns false if the window is already closed, so it never double-writes.
4. **Route window part-PID sets must be partner-scoped, not merged-scoped.** Endpoint-side resource extraction must use a snapshot that contains only endpoint parts. If the snapshot is the merged vessel and the part-PID set includes transport parts (e.g. from a `CollectPartPersistentIds(mergedSnapshot)` shortcut), the dock-side baseline inflates.
5. **Structural event snapshots are `TrajectoryPoint`s, not vessel snapshots.** They flag boundaries for the optimizer and ghost playback. Resources/inventory are captured separately by the route window.
6. **The undock branch dispatches the same `CreateSplitBranch` call regardless of how it was reached.** `OnVesselsUndocking` -> `DeferredUndockBranch` -> `CreateSplitBranch` -> `RouteSplitStay.TryCompleteWindowAtUndock`. The downstream tree-shape / snapshot / route-window contracts are identical to any other split branch type.
7. **The branch-point partner stamp is decoupled from route eligibility.** `BranchPoint.TargetVesselPersistentId` carries the ungated couple-event partner pid (EVA-suppressed); `TransferTargetVesselPid` / `TransferKind` / the route window / the phantom-spawn supersede carry the gated route pid. Never re-couple them: gating the stamp re-creates permanently underivable docks, and feeding the ungated pid to a route surface invents route proof from an ineligible partner. Pinned by `DockStampDecouplingTests`.
8. **The approach to a vessel outside the tree is station-relative (looped station dock step 4).** When the docking ship's active recorder comes within 2300 m of a live vessel that is not in its tree (another mission's station) and no in-tree anchor is in range, the approach records as a Relative section with `anchorVesselId` = the station's pid and no `anchorRecordingId`, and the recording carries a `FOREIGN_ANCHOR` entry with the station's launch guid (`docs/parsek-flight-recorder-design.md` 6.2, "Foreign anchor"). The docking ship's recording stops at the couple (the chain boundary in `OnPartCouple`), which closes the Relative section as the last section before the Dock branch point; the merged child starts a fresh recorder, for which the station is the focus vessel and never a candidate. If the station stops resolving earlier (unloaded, or the pid now names another launch), the section ends there with a forced exit to Absolute (Info `Foreign anchor pid=... unresolved: forcing transition to ABSOLUTE`). The station's own recording, if any, is in another tree and is not touched. Recordings made before step 4 (the committed `bdock-recorded` fixture) record this approach Absolute; their only Relative sections are debris near a parent and the post-undock pieces anchored to each other inside the tree (todo WATCH-LANE-BDOCK-APPROACH-RECORDED-ABSOLUTE).

---

## 10. File index

| Path | Role |
|---|---|
| `Source/Parsek/Controllers/ParsekFlight.cs` (+ `ParsekFlight.*.cs` partials) | the subscribed `OnPartCouple` / `OnPartUndock` / `OnVesselsUndocking` forwarders, `DeferredUndockBranch` (coroutine), `pendingDockPartnerSnapshot` field |
| `Source/Parsek/Controllers/ParsekFlightSplitBrancher.cs` | the `OnPartCouple`, `OnPartUndock`, `OnVesselsUndocking` bodies, `CreateMergeBranch`, `CreateSplitBranch`, `HandleTreeDockMerge`, `pendingUndockRootPartSeed` field |
| `Source/Parsek/Recording/BackgroundRecorder.MemberDocks.cs` | `NoteMemberDock`, `CompletePendingMemberDocks`, `BranchMemberDock`: a dock of background members nobody flies |
| `Source/Parsek/Recording/JointTurn.cs`, `JointTurnPoll.cs`, `JointWeld.cs` | docked parts that turn and welds (2.3): the reserved module numbers, what both recorders read, the weld scope |
| `Source/Parsek/Ghost/GhostVisualBuilder.JointTurns.cs` | the turning joints and port rings of a ghost (2.3) |
| `Source/Parsek/Logistics/RouteProofCapture.cs` | `BuildDockRouteConnectionWindow`, `TryCompleteLatestRouteConnectionWindow`, `CompleteRouteConnectionWindowAtUndock`, `TryVerifyRoutePartSetsSeparated` |
| `Source/Parsek/Logistics/RouteSplitStay.cs` | a stay several recordings hold: `TryCompleteWindowAtUndock`, `WindowsOfStay`, `IsClosedOnPath`, `FindSplitStayLegs` |
| `Source/Parsek/Logistics/RouteProofMetadata.cs` | `RouteConnectionWindow` data type, `IsComplete` predicate |
| `Source/Parsek/Core/BranchPoint.cs` | `BranchPoint` + `BranchPointType` enum (Dock, Undock, Board, Breakup, EVA, ...) |
| `Source/Parsek/Recording/Recording.cs` | `Recording` type with `ParentBranchPointId` / `ChildBranchPointId` / `RouteConnectionWindows` |
| `Source/Parsek/Recording/RecordingTree.cs` | `RecordingTree.Recordings`, `BranchPoints`, `BackgroundMap`, `ActiveRecordingId`, `RootRecordingId` |
| `Source/Parsek/Recording/FlightRecorder.cs` | `AppendStructuralEventSnapshot`, `StopRecordingForChainBoundary`, recorder lifecycle |
| `Source/Parsek/Recording/FlightRecorder.LiveSnapshot.cs` | `TryBackupSnapshot` |
| `Source/Parsek/Core/VesselSnapshotOps.cs` | `ExtractResourceManifest`, `ExtractInventoryPayloadItems`, `CollectPartPersistentIds` |
| `Source/Parsek/Logistics/RouteAnalysisEngine.cs` | `AnalyzeTree`, `AnalyzeWindows` (the gate orchestrator; one private step per gate), the eligibility gates |
| `Source/Parsek/Logistics/RouteAnalysisEngine.SourcePath.cs` | `CollectSourcePathRecordingIds`: which ship's line of the flight the route is read from |
| `Source/Parsek/Logistics/RouteSplitStay.SavedStay.cs` | Cargo of a stay saved while docked that is no exchange of its two ships (6.2.1) |
| `Source/Parsek/Logistics/RouteWindowPairs.cs` | `WindowsOf`: a dock saved while docked and its completed copy read as one window (6.2.1) |
