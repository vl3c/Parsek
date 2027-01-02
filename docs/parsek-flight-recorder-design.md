# Parsek Flight Recorder — Design Document

*Comprehensive design specification for Parsek's vessel recording, playback, multi-vessel tracking, and timeline system — including the vessel interaction paradox resolution, ghost chain model, relative-state time jump, and spawn safety.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones.*

**Status:** shipped; current to Parsek 1.0.6 (owner rulings through 2026-12-22). Sections 9A.1-9A.4 are retained as history of the removed chain mode, as their own note says.

---

## 1. Introduction

This document specifies the full architecture of Parsek's flight recorder system. It covers:

- The recording tree model (DAG structure) and vessel identity
- Segment boundary rule (only structural separation creates segments)
- Within-segment events for controller changes, part destruction, etc.
- Crash breakup coalescing
- Multi-vessel recording sessions with focus switching, and Switch-To / Fly continuation segments
- Segment taxonomy (environment, reference frame, rendering zones)
- Background recording of the other vessels of the same flight
- Orbital checkpoint system for on-rails vessels
- Looped recording playback
- Multi-vessel merge to a single committed timeline
- Interaction with pre-existing persistent vessels and the vessel interaction paradox
- Ghost chain resolution: ghosting, spawn suppression, chain-tip spawning
- Spawn safety: collision detection, ghost extension, terrain correction, trajectory walkback
- Relative-state time jump for preserving rendezvous geometry across ghost windows
- Selective spawning UI for choosing which ghosts to materialize
- Ghost world presence: tracking station, map view, CommNet relay
- Distance-based rendering zones and performance budget
- Rewind and fast-forward with ghost playback
- Ghost implementation constraints, ghost FX and audio, mod FX recovery, and watch mode (camera follow)
- Recording file format
- Error recovery and schema compatibility

Terminal-state and synthetic-tail reliability across scene exit, vessel unload/delete, crash, and background recording end paths is specified in [`parsek-recording-finalization-design.md`](parsek-recording-finalization-design.md). That companion document supersedes older scene-exit-only assumptions whenever a recording can end before a live vessel is available for finalization.

---

## 2. Design Philosophy

These principles govern every design decision in the flight recorder. They are listed here because they inform every section that follows.

### 2.1 Recording and Playback

1. **Controller-based identity.** Vessel identity follows command authority, not KSP's unstable persistentId. A vessel is defined by its controllers, not its root part.

2. **Structural separation only.** Segment boundaries occur only when the vessel physically splits or merges. Controller changes and part destruction without separation are SegmentEvents within a continuing segment, and crew movement within a vessel is not even that (Section 4.15). A player who launches a vessel, partially crashes it, and recovers the wreckage sees ONE recording — not multiple disconnected segments.

3. **Highest fidelity wins.** Multiple overlapping data sources are merged by selecting the best at each UT: active > background > checkpoint.

4. **Stable recording format from 1.0.** Every recording carries a format version and a schema-generation discriminator (`RecordingFormatVersion = 1`, `RecordingSchemaGeneration = 4`, the 1.0 baseline). Every build loads every 1.0+ recording: an additive change needs no bump, and a shape change bumps the generation and registers an upgrade step in `SaveFormat.cs`. The format version is the recording's own trajectory layout: since the recorder format step (PR #2976, 1.0.5) every new recording is written in the smaller column layout, format 2, and a format-1 recording keeps its row layout and is never rewritten (Section 20.1). `RecordingStore.IsRecordingSchemaCompatible` rejects a newer or pre-baseline stamp; a committed tree it rejects is kept inert and written back. Policy: `docs/dev/design-save-format-policy.md`.

### 2.2 Ghost Chains and Paradox Prevention

5. **Ghosts are the only reliable paradox prevention.** UI blocks and reservation systems can be bypassed by physics. A ghost vessel has no physics, no colliders, no docking ports — physical interaction is impossible by construction.

6. **Ghost until tip of chain.** A vessel claimed by a committed recording stays ghost until the final committed interaction in its lineage completes. The real vessel spawns only at the chain tip.

7. **Physical state is the trigger.** Only events that change a vessel's orbit, part configuration, resources, or crew force ghosting. Observation and cosmetic changes do not.

8. **Warp past ghost windows.** Players time-warp past ghost windows. In stock KSP with no time-dependent consumables, this has zero gameplay cost, except for a player who is already beside the ghost: the drift would carry them apart. For them there is the time jump, Warp to Real (Sections 14.5 and 14.6), offered beside every ghost that becomes real later.

9. **First loop is real, rest are visual.** Looped recordings only spawn real vessels on the first iteration. Subsequent loops are ghost-only scenery. This prevents a looped docking recording from permanently ghosting a station.

10. **No deletion, no paradox.** Committed recordings are permanent. The ghost chain can only grow (new recordings added), never shrink (recordings removed). This guarantees monotonic convergence to a consistent timeline.

11. **Physical interactions and resource effects are decoupled.** Ghost chains control what the player can touch. The game actions timeline controls what resources exist. Neither system depends on the other. Ghosting a vessel does not affect its resource history.

12. **Paradox prevention is enforced by the physics engine, not by validation logic.** The player cannot create a conflicting recording because conflicting interactions are physically impossible — ghost vessels have no colliders, no docking ports, no physics presence. This is not a rule that can be bypassed by mods, exploits, or the debug menu. It is a property of the simulation itself.

### 2.3 Time Jump

The time jump is a specialized mechanism for **multi-vessel rendezvous configurations** where the player has set up an approach to a ghosted vessel and needs to skip past its chain tip without losing the alignment. Normal time warp (Section 14.4) remains the default way to advance time — the timeline plays out, ghosts appear and despawn, vessels spawn at their endpoints. The time jump exists because normal warp cannot do that: any small drift between two ships grows over the warped time, so a player who has reached a ship and warps until it is real is no longer beside it (owner, 2026-12-31).

13. **The clock jumps, and the group keeps its place beside the chosen ghost.** In orbit, the player's vessel and the loaded vessels close to it on nearly the same orbit are placed so their position, velocity and attitude relative to the chosen ghost's recording are the same as at the click. Everything else, ghosts included, follows the timeline. On the surface nothing moves. A jump that cannot be done this way is refused (owner rulings 2026-10-25, `docs/dev/design-realspawn-time-jump-move.md`).

14. **Selective spawning, chronological constraint.** The player picks which chain tip to jump to. Earlier independent tips are auto-spawned (ghosts cannot exist past their tip). Later tips stay ghost.

15. **Time jump complements warp, does not replace it.** Fast-forward via normal time warp is always available and plays out the timeline naturally. It is no substitute for the jump: whenever the player is beside a ghost that becomes real later, near and slow enough, the jump is offered (Section 14.6). No design may leave a ship out of it because "the player can warp instead".

16. **Visual honesty.** Planet rotation, sun angle, and star field change to reflect the new UT. The player sees that time passed. Only the local bubble geometry is preserved.

17. **No persistent side effects.** The time jump is equivalent to a warp — it advances UT and processes the timeline, and drills, refineries and labs work for the time skipped, as in a stock warp (Section 15.7). It ends at the first alarm that would stop a time warp (Section 14.6.1). Rewind undoes it normally. Recordings are not modified.

18. **Game actions processed atomically.** All resource recalculation happens once at the target UT, same as warp exit.

### 2.4 Ghost World Presence

19. **Ghosts participate selectively.** Ghosts are lightweight (raw GameObjects), not full KSP Vessels. They participate in CommNet and map view through selective API registration. They do not participate in any active game system. This preserves the paradox-proof boundary while allowing the game world to feel correct.

---

## 3. Vessel Identity Model

### 3.1 Why KSP's Vessel ID Is Insufficient

KSP assigns each vessel a `persistentId`. This ID is unstable across vessel lifecycle events: when a vessel decouples, one side inherits the original ID (the side with the root part) and the other gets a new ID. When two vessels dock, one ID survives and the other is destroyed. Stock picks the survivor by vessel type, then by mass, not by which ship you were flying (`Vessel.GetDominantVessel`).

This means a vessel that launches as one craft, drops stages, undocks a lander, docks to a station, and later gets recycled will have its KSP vessel ID change multiple times in ways that don't correspond to what the player considers "the same thing."

### 3.2 Controller-Based Identity

Parsek defines vessel identity around **command authority** — the presence of a controller part that gives a vessel agency.

**Controller parts** (in priority order):

- Crewed command pod (Mk1, Mk1-3, etc.)
- External command seat (listed as a controller, but a craft with only a seat is not controllable: it gets a recording of its own, without the 60 s limit, only with a kerbal aboard, and is never a Re-Fly slot)
- Probe core (with or without electric charge)
- Kerbal on EVA

**A vessel segment** is the continuous history of a command-capable assembly of parts, from the moment it gains command authority to the moment it loses it permanently.

**Gains command authority:** A controller part becomes the root of an independent vessel — either at launch, at a split event where this side has a controller, or via construction (a kerbal places and activates a probe core).

**Loses command authority permanently:** Recovery, destruction, recycling, or removal of all controller parts with no replacement.

### 3.3 Debris

An assembly of parts with no controller is debris. Debris that separates from a recorded vessel gets a short recording of its own (`Recording.IsDebris = true`, parent-anchored through `ParentAnchorRecordingId`) so the ghost shows spent stages falling away. That recording ends after `BackgroundRecorder.DebrisTTLSeconds` (60 s), on destruction, when the debris leaves the physics bubble, or when the recording it is anchored to stops being written or that vessel is gone, whichever comes first. Time warp does not end it (owner ruling Q12, 2026-11-18): when the parent goes on rails the debris keeps recording, on rails through its orbit checkpoints, until one of those ends it (`BackgroundRecorder.ClassifyDebrisTtlEntry`). Switching to a falling debris piece changes nothing (owner ruling Q13): it stays debris, keeps its parent anchor, and still ends 60 s after it separated. The limit is read from the tree (`BackgroundRecorder.TryResolveDebrisExpiryUT`: the separation branch point's UT plus 60 s, walking up through switch-continuation points), so it follows the piece when the active recorder promotes it (`ParsekFlight.CheckActiveDebrisLifetime` hands it back to the background recorder at the limit and ends it there; the player keeps the vessel in focus, unrecorded), when a Fly / Switch-To continuation segment takes it over (`SwitchSegmentBuilder.InheritDebrisIdentityFromParent`; a piece already past its limit continues as a plain segment), and when it goes back to the background (`OnVesselBackgrounded` re-arms the same limit). A post-switch watch armed on a piece whose recording ended is disarmed, so the piece does not start a fresh recording. Parsek does not track debris beyond that window; KSP's own persistence handles debris positions afterwards. When the timeline is replayed after a rewind, a piece whose recording ended in orbit, landed or splashed comes back as a real debris vessel at the end of its recording (Section 13.1, "Debris left behind").

**The size filter, and parts separated on purpose** (owner ruling 2026-12-12). A separated piece with no kerbal that has fewer than 3 parts and weighs under 0.5 t gets no recording (`ParsekFlight.ShouldRecordDebris`), unless the player separated it on purpose: then it is recorded whatever its size, so a dropped heat shield or the small parts a lander sheds to save weight are seen falling away in a replay. A piece is separated on purpose when it undocked, or when a decoupler fired for it: stock's `ModuleDecouple` / `ModuleAnchoredDecoupler` decouple, which staging and the Decouple action run (a stock heat shield carries its own `ModuleDecouple`), is the only decouple that fires `onStageSeparation`, and `DecoupleFireWatch` stamps the recorded `Decoupled` event of that part `Fired`. Pure `ParsekFlight.IsSeparatedOnPurpose`: an UNDOCK split, or a `Fired` `Decoupled` event on one of the piece's parts inside the split's window (plus 0.1 s). Fragments a crash or an explosion frees keep the size filter: KSP 1.12.5 decouples a dying part's children too (`Part.Die`, decompiled) and a launch clamp decouples itself at release (`LaunchClamp.Release`), but neither fires `onStageSeparation`, so their events read `NotFired`. The breakup summary counts these pieces as `keptOnPurpose=`, and each writes Info `ShouldRecordDebris: ... is under the size filter but was separated on purpose - recorded` (tag `Coalescer`). The same limit holds for the pieces of a background ship (1.0.6, `BackgroundRecorder.IsSmallCrashFragment`), where only a piece whose own joint break reads `NotFired` is dropped: with no such event the piece is kept.

**A crewed part with no controller is not debris** (todo SPLIT-OF-A-CREWED-COMMANDLESS-PART-READS-AS-DEBRIS, 2026-10-22). A separated assembly that carries a kerbal but no command module (a Hitchhiker or a Mk1 crew cabin decoupled or undocked with someone inside) is recorded as its own branch like a controlled vessel: no 60 s lifetime, it records until it ends and spawns at its end like any other vessel, so the kerbal inside is never lost with a debris recording. It is still not a controllable vessel: it is never a Re-Fly slot and does not count toward a Rewind Point (`ParsekFlight.ShouldRecordAsOwnBranch` decides recording, `IsTrackableVessel` stays the controllability test).

If a controlled vessel acquires debris (e.g., claw grab of a fuel tank), that's a merge event where one parent is a controller-based vessel and the other is inert. The recording notes the acquisition; the debris's prior existence is irrelevant to the recording.

A vessel does not become debris by losing power or crew: a dead probe core and an empty pod are still controllers (Section 4.5), and no segment starts or ends when power or crew comes back. A recorded vessel's identity is lost only when none of the controller parts it was recorded with is left on it and it has no other command part (`IdentityLossClassifier`). That is checked when a background vessel goes on rails and when its recording is finalized, and the recording then ends as Destroyed. When those controllers left in a separation the recording already holds, the rest ends by its own situation instead.

---

## 4. The Recording Tree (DAG)

### 4.1 Structure

A recording tree is a **directed acyclic graph (DAG)** of vessel segments connected by lifecycle events. It is not a simple tree because merge events (docking, boarding) join branches back together.

### 4.2 Terminology

This document uses two layers of naming. The **design model** uses conceptual names (VesselSegment, TreeEvent) to describe what the DAG represents. The **implementation** uses concrete class names (Recording, BranchPoint) that appear in code. The mapping:

| Design concept | Implementation class | Meaning |
|---|---|---|
| VesselSegment | `Recording` | One vessel's continuous trajectory + events |
| TreeEvent | `BranchPoint` | A DAG node where vessels split, merge, launch, or terminate |
| RecordingTree | `RecordingTree` | The complete DAG for one mission |

Throughout this document, "Recording" (capitalized) refers to the per-vessel data object. "Committed tree" or "mission recording" refers to a RecordingTree that has been committed to the timeline. The word "recording" (lowercase) refers to the act of recording.

### 4.3 Authoritative Data Model

These are the actual data structures. All types referenced elsewhere in this document are defined here.

**RecordingTree** — the complete DAG for one mission. Committed trees are stored in a flat list (`RecordingStore.CommittedTrees`) that survives scene changes via static field persistence and is serialized/deserialized by the ScenarioModule (`ParsekScenario`). The ghost chain walker iterates this list on every rewind and save load.

```
RecordingTree
  Id:                 string — unique identifier
  TreeName:           string
  RootRecordingId:    string — the first Recording (launch)
  ActiveRecordingId:  string — currently focused Recording (changes on focus switch)
  Recordings:         dict of {recordingId: Recording} — all vessel recordings in this tree
  BranchPoints:       list of BranchPoint — DAG events connecting Recordings
  BackgroundMap:      dict of {vesselPid: recordingId} — background vessel mappings (runtime only)
  (No career values: funds, science and reputation belong to the ledger.)
```

**Recording** — one vessel's continuous trajectory, events, and state. This is the VesselSegment of the design model. A Recording covers the lifetime of one command-capable assembly from creation to termination (or ongoing).

```
Recording
  RecordingId:              string — unique identifier
  TreeId:                   string — which RecordingTree this belongs to
  VesselName:               string
  VesselPersistentId:       uint — KSP's vessel PID at recording time
  RecordingFormatVersion:   int - the recording's own trajectory layout, also in its .prec header (1 = row layout, the 1.0 baseline; 2 = column layout, stamped on every new recording; currently 2)
  RecordingSchemaGeneration: int - schema discriminator (currently 4, the 1.0 baseline); load upgrades an older 1.0+ generation through its registered steps and rejects a newer or pre-baseline one

  // Trajectory data (primary)
  TrackSections:            list of TrackSection — typed trajectory chunks (Section 6)
  // Trajectory data (flat legacy representation, dual-written alongside TrackSections)
  Points:                   list of TrajectoryPoint — flat trajectory
  OrbitSegments:            list of OrbitSegment — flat orbit segments

  // Events
  PartEvents:               list of PartEvent - discrete visual state changes (`PartEventType`)
  SegmentEvents:            list of SegmentEvent — within-segment state changes (Section 4.8)
  Controllers:              list of ControllerInfo — controller parts at segment start
  IsDebris:                 bool — true if no controllers

  // DAG linkage
  ParentBranchPointId:      string — BranchPoint that created this Recording
  ChildBranchPointId:       string — BranchPoint at this Recording's end, or a split the vessel
                            flew on past (breakup-continuous: the piece that keeps control keeps
                            this Recording; GhostPlaybackLogic.IsEffectiveLeafForVessel)
  ParentRecordingId:        string — parent in the tree

  // Terminal state (how/where the vessel ended)
  TerminalStateValue:       TerminalState: Orbiting | Landed | Splashed | SubOrbital | Destroyed |
                            Recovered | Docked | Boarded | Disassembled, or null (not ended)
  TerminalOrbit*:           Keplerian elements at segment end (inc, ecc, sma, lan, argPe, mAe, epoch, body)
  TerminalPosition:         SurfacePosition — lat/lon/alt if surface-landed at end
  TerrainHeightAtEnd:       double — terrain height at final position (NaN if not surface; for spawn correction)

  // Vessel snapshots (ConfigNode from KSP's vessel.BackupVessel() — complete vessel state)
  VesselSnapshot:           ConfigNode — full vessel state: part tree, resources, crew, orbit, action groups
  GhostVisualSnapshot:      ConfigNode — visual-only snapshot for ghost mesh building

  // Loop configuration
  LoopPlayback:             bool
  LoopIntervalSeconds:      double
  LoopAnchorVesselId:       uint - old field: the live vessel a whole loop hung on (Section 10.3)
  LoopAnchorBodyName:       string — expected body (for drift validation)

  // Spawn tracking
  VesselSpawned:            bool — has this Recording's vessel been spawned into the game?
  SpawnedVesselPersistentId: uint — PID of the spawned vessel (0 = not spawned)

  // No stored antenna data: the ghost CommNet node derives it at load from
  // VesselSnapshot plus part prefabs (section 15.6).
```

**VesselSnapshot explained:** A snapshot is a KSP `ConfigNode` produced by `vessel.BackupVessel()`. It contains the complete serialized vessel state: the entire part tree with every module's persistent data, crew assignments, resource levels, orbital elements, vessel situation, action group states, and discovery info. Snapshots are captured at two points: (1) at recording commit time (stored on the Recording), and (2) at ghost conversion time (captured from the live vessel before despawn). For chain-tip spawning, the snapshot from the tip Recording is used — for a chain bare-S -> S+A -> S+A+B, the S+A+B snapshot comes from R2's Recording of the merged vessel at its endpoint.

**Finalization note:** `TerminalStateValue`, `ExplicitEndUT`, terminal orbit/surface metadata, and predicted `OrbitSegment` tails must be finalized consistently even if KSP destroys or unloads the vessel before scene exit. The reliability contract and cache design are documented in [`parsek-recording-finalization-design.md`](parsek-recording-finalization-design.md).

**End facts:** every recording says where it ended and what was aboard, whichever way it ended. A stop that captures the vessel (dock, undock, Stop) writes `EndBiome` and the end resources, stored parts and crew from it. A scene exit, a commit and a flight the end of the game cut short capture nothing, so the finalization takes them (`EndFacts`, once every ending is final): the biome at `TerminalPosition` for Landed and Splashed only, the amounts from an end snapshot taken by that finalization, none for a destroyed ship or debris. The start amounts are written at the recording's birth, never at a resume. A committed recording is not given them afterwards. The optimizer leaves the start amounts on the first piece of a flight it cuts and moves the end amounts to the last, so the Recordings hover compares the last piece with the first.

**BranchPoint** — a DAG node where the tree branches or merges. This is the TreeEvent of the design model.

```
BranchPoint
  Id:                       string — unique identifier
  UT:                       double — universal time
  Type:                     BranchPointType enum:
                              Undock=0, EVA=1, Dock=2, Board=3, JointBreak=4,
                              Launch=5 (a ship the player switched to starts recording inside a
                              running flight), Breakup=6, Terminal=7 (reserved, never written),
                              VesselSwitchContinuation=8, GroundPartPlaced=9 (Section 4.11),
                              InventoryTransfer=10 (Section 4.12)
  ParentRecordingIds:       list of string — Recordings that ended here
  ChildRecordingIds:        list of string — Recordings that began here

  // Type-specific metadata (nullable, set based on Type)
  SplitCause:               DECOUPLE | UNDOCK | BROKE_OFF; null for an EVA
  DecouplerPartId:          uint — part that triggered separation
  BreakupCause:             CRASH | OVERHEAT | STRUCTURAL_FAILURE
  BreakupDuration:          double — time window of the breakup
  DebrisCount:              int — non-tracked fragment count
  CoalesceWindow:           double — threshold used (default 0.5s)
  MergeCause:               DOCK | BOARD (a claw grab is a DOCK; the child's TransferKind says Grapple)
  TargetVesselPersistentId: uint — pre-existing vessel's PID (links to game state; used by chain walker)
  TargetVesselGuid:         string - that vessel's launch guid (Vessel.id) at couple time; optional, null when unknown
  TerminalCause:            reserved, never written (the end is Recording.TerminalStateValue)
  ParentContinues:          bool - the parent recording goes on past this split
  RewindPointId:            string - the rewind point taken at this split; null when none
```

`VesselSwitchContinuation` is not a physical event: it attaches the recording that starts when the player takes a vessel over through a stock Fly or Switch-To button (Section 5.4) under that vessel's last recording in the tree, so its history stays one lineage across the gap. When no earlier recording of the vessel exists, the new recording is a tree root and no branch point is written.

**TrajectoryPoint** - position sample. Sampled adaptively, the same way in every environment (Section 6.1). The most-sampled data structure in the system.

```
TrajectoryPoint
  ut:         double — universal time
  latitude:   double — body-relative
  longitude:  double — body-relative
  altitude:   double — above sea level
  rotation:   Quaternion — vessel attitude
  velocity:   Vector3 — vessel velocity
  bodyName:   string — reference body
  funds:      double — game state at this moment (for resource delta tracking)
  science:    float
  reputation: float
```

**OrbitSegment** — Keplerian orbital elements for on-rails coasting. Used within ORBITAL_CHECKPOINT TrackSections and as the legacy flat orbit list.

```
OrbitSegment
  startUT:                    double
  endUT:                      double
  inclination:                double
  eccentricity:               double
  semiMajorAxis:              double
  longitudeOfAscendingNode:   double
  argumentOfPeriapsis:        double
  meanAnomalyAtEpoch:         double
  epoch:                      double
  bodyName:                   string
  orbitalFrameRotation:       Quaternion
  angularVelocity:            Vector3
```

**TrackSection** — a typed trajectory chunk with a single environment + reference frame combination.

```
TrackSection
  environment:                SegmentEnvironment (ATMOSPHERIC | EXO_PROPULSIVE | EXO_BALLISTIC |
                                SURFACE_MOBILE | SURFACE_STATIONARY | APPROACH)
  referenceFrame:             ReferenceFrame (ABSOLUTE | RELATIVE | ORBITAL_CHECKPOINT)
  source:                     TrackSectionSource (ACTIVE | BACKGROUND | CHECKPOINT | PREDICTED)
  startUT:                    double
  endUT:                      double
  anchorVesselId:             uint - RELATIVE frame: live-PID anchor (a foreign-anchored section, or a loop with an old live-vessel anchor, Section 10)
  anchorRecordingId:          string - RELATIVE frame: the recording the anchor position is read from
  frames:                     list of TrajectoryPoint - ABSOLUTE frames, or RELATIVE anchor-local metre offsets
  bodyFixedFrames:            list of TrajectoryPoint - RELATIVE only: body-fixed world-coordinate primary playback surface for parent-anchored recordings
  checkpoints:                list of OrbitSegment — for ORBITAL_CHECKPOINT
  sampleRateHz:               float — actual recording sample rate
  boundaryDiscontinuityMeters: float — position gap vs previous section end
```

**PartEvent** - a discrete visual state change on a specific part. The types (`PartEventType` in `PartEvent.cs`; values from 34 on are explicitly numbered and append-only) cover engines, parachutes, solar panels, antennas, lights, landing gear, cargo bays, fairings, RCS, robotics, thermal animations, docked parts that turn at a port (`docs/dev/dock-undock-recording-structure.md` 2.3), a mod arm that changes the end it is docked by, inventory deployables, resource converters, wheel damage and repair, science runs, spinning and other animated mod parts, EVA jetpack / ragdoll state, what a kerbal does on EVA (Section 4.16), paint changed in flight (Section 4.17), and a Deploy Limit slider moved in flight (Section 4.18).

```
PartEvent
  ut:               double
  partPersistentId: uint — which part
  eventType:        PartEventType (EngineIgnited, EngineShutdown, EngineThrottle,
                      DeployableExtended, DeployableRetracted, LightOn, LightOff,
                      GearDeployed, GearRetracted, ParachuteDeployed, ParachuteCut,
                      CargoBayOpened, CargoBayClosed, FairingJettisoned, RCSActivated,
                      RCSStopped, Decoupled, Destroyed, Docked, Undocked, ... and more)
  partName:         string; for PartRepainted the paint, not the name (Section 4.17)
  value:            float — event-specific (e.g., throttle percentage)
  moduleIndex:      int — which module on the part (for multi-module parts); 255 in DeployLimitSet is the clip of a cargo bay;
                      in DrainValveOpened which plume plays (Section 4.19)
```

LightOn / LightOff: a part can carry several lamps that are switched one by one (todo MOD-LIGHTS-ON-REPLAYS). `moduleIndex` 0 is the part's stock lamp, whose value means nothing. A higher number is a lamp of a supported mod, by its module's place on the part plus 1, and its LightOn value is the mod's own setting: the flash pattern of an Aviation Lights lamp. Flashes are never recorded; the replay works them out from its own time, and above 4x warp it draws a flashing lamp steadily lit. The light Engine Lighting Relit gives an engine is not an event at all: the replay works it out from the recorded engine power, for the 8 strongest engines of a ship and 24 over all replays, nearest first, within 1 km.

**SegmentEvent** — see Section 4.8.

**ControllerInfo** — descriptor for a controller part.

```
ControllerInfo
  type:             string: CrewedPod | ExternalSeat | ProbeCore | KerbalEVA (a pod with no crew reads ProbeCore)
  partName:         string
  partPersistentId: uint
```

**GhostAntennaSpec** (`GhostCommNet.cs`) - in-memory antenna data for a ghost CommNet node, derived from the vessel snapshot and the part prefabs and never serialized (KSP does not persist antenna power in a snapshot). See section 15.6.

### 4.4 The Segment Boundary Rule

**CRITICAL: Only physical structural separation creates new segments. Controller changes never create segment boundaries.**

A segment boundary (TreeEvent) occurs ONLY when:
- The vessel physically splits into two or more independent assemblies (SPLIT, BREAKUP)
- The vessel physically merges with another assembly (MERGE)
- The vessel ceases to exist (TERMINAL)
- The vessel is created (LAUNCH)

A segment boundary does NOT occur when:
- A controller part is destroyed but the vessel remains one connected assembly
- A controller part loses power, hibernates, or becomes non-functional
- A controller part regains power or is repaired
- The player uses "Control From Here" to change the active control point
- KSP internally reassigns the root part
- Crew transfers between parts within the same vessel
- Parts are destroyed, added, or removed without splitting the vessel
- A joint whose child is the vessel's root part breaks (KSP destroys the root's autostrut and same-vessel docking joints whenever it rebuilds autostruts, as around an unpack, staging or undock, and fires `onPartJointBreak` for them with force 0; the root has no parent to separate from, so both recorders skip such a break, `FlightRecorder.IsStructuralJointBreak`, and playback ignores a Decoupled event on the ghost snapshot's root part, `RootPartDecouple`)

None of these ends the segment. A destroyed part or controller is recorded as a SegmentEvent (Section 4.8); power, crew moves and the control point are not recorded there. Who sits where is kept in a small list of its own, for the cabin view alone (Section 4.15).

### 4.5 Identity Persistence Rule

A vessel segment persists as long as at least one controller part **physically exists** on the vessel, regardless of whether that controller is currently **functional**.

- A probe core with no electric charge is still a controller (it physically exists).
- A command pod with no crew is still a controller (the part exists).
- A hibernating probe core is still a controller.
- A damaged but not destroyed controller is still a controller.

Only physical destruction or removal of ALL controller parts ends the segment.

### 4.6 Split Events

When a vessel physically separates into independent assemblies (staging, undocking, EVA), a split BranchPoint is written and each separated piece gets its own child Recording, inheriting whatever controller parts end up on its side. When parts decouple or break off, the piece that keeps the vessel's identity keeps recording in the SAME Recording past the branch point ("breakup-continuous"; separations within 0.5 s are collected into one branch point, section 4.7), on the focused vessel and in the background alike (Section 7.4). An undock or an EVA ends the Recording and gives both sides a child. An undocked half with no command part and no kerbal (a fuel depot, a station module) does not end it: the ship's Recording goes on and the half gets a debris Recording beside it, from the undock on (`ParsekFlightSplitBrancher.RecordUndockedHalf`, todo UNDOCKED-DEPOT-NOT-RECORDED); several let go in one frame get one each. Loops and supply routes read such a flight as if that half had no Recording (`Recording.UndockedHalf`, `RecordingTree.WithoutUndockedHalves`). Children without any controller are tagged as debris; each debris piece gets its own Recording, which stops after `BackgroundRecorder.DebrisTTLSeconds` (60 s), at its crash or destruction, or when it leaves the physics bubble.

An EVA is a split in the recording DAG like the others, but it is NOT a rewind split: Re-Fly is for vessel separations only (staging, decoupling, undocking; owner ruling 2026-09-27), so an EVA BranchPoint never carries a Rewind Point and an EVA kerbal is never an Unfinished Flight. See `parsek-rewind-to-separation-design.md` section 1.5.

**Each shot of a gun is a piece of the flight** (Impact!, 2026-12-28, todo IMPACT-GUN-SHOTS). A mod's gun that shoots off a small probe raises no separation event in KSP. The shot is recorded all the same as a separated piece with its own Recording, from the shot until it hits or is left behind, whether the player is flying the gun ship or the shot before. It makes no Rewind Point (`parsek-rewind-to-separation-design.md` section 1.5).

### 4.7 Breakup Events (Crash Coalescing)

Crashes, overheating, and structural failures can produce many fragments across multiple physics frames. Rather than recording 20 individual SPLIT events in rapid succession, Parsek coalesces all separation events within a short time window (default 0.5 seconds) into a single BREAKUP tree event.

The BREAKUP event records the parent segment and one child Recording per fragment: pieces with controllers get full trajectory recording, pieces without one are debris Recordings with the 60 s limit of section 4.6. A background vessel has a window of its own with the same 0.5 s (Section 7.4).

**Never drop a separation (owner ruling 2026-11-18).** A window that is still open when the active recording is about to change is emitted early, not reset: `ParsekFlightSplitBrancher.FlushPendingSplits` runs before every recorder session start (split / merge branch creation, background promotion, `StartRecording`, the switch-segment bind, both committed-tree resumes), on every save (`ParsekScenario.SaveActiveTreeIfAny`), on scene exit and revert (`OnSceneChangeRequested`, the merge-flow finalize). It first feeds decouple children captured since the last split check that no deferred check will process (a decoupler and a docking port fired in one frame), then emits the window as ONE branch point on the tree's active recording, seeded from the parent's recorder even while a split has it parked. A second undock in the same frame as a pending split joins the window as an `UNDOCK` separation instead of being dropped. A split check, undock branch or EVA branch waits one frame with its recorder parked; both scene exits finish it first (`CompleteDeferredSplitBeforeSceneExit`), because that frame never comes. A dock, an EVA or a boarding in that frame finishes it first too (`SettlePendingSplitFor`), and an undock or an EVA in the frame of a dock writes the dock first (`SettlePendingDockFor`): **events of one instant are recorded one after the other, none is dropped** (todo SHIPS-LOST-UNPROVEN-SHAPES). `PrepareSessionStateForRecorderStart` still emits (with a warning) any window a caller failed to flush before it resets the coalescer. Source gate: `PendingSplitFlushWiringTests`.

**Example — Mun crash with partial survival:**

```
Vessel with probe core A (front) and probe core B (rear) crashes.
Multiple parts break off across 0.3 seconds.

Parsek records:
  BREAKUP at T+0.00 (duration: 0.30s)
    parent: [original vessel]
    controlledChildren:
      - [assembly containing probe core A] -> new segment
      - [assembly containing probe core B] -> new segment
    debrisCount: 14
```

### 4.8 Within-Segment Events (SegmentEvents)

SegmentEvents record significant state changes that do NOT create DAG branches. They are annotations on a continuing segment, important for crew tracking, ghost visual fidelity, and vessel state history.

```
SegmentEvent
  type:      CONTROLLER_CHANGE | CONTROLLER_DISABLED | CONTROLLER_ENABLED |
             CREW_LOST | CREW_TRANSFER | PART_DESTROYED | PART_REMOVED | PART_ADDED |
             TIME_JUMP | FLAG_PICKED_UP | CROSS_BODY_TELEPORT |
             HELD_PART_POSE | HELD_PART_RELEASED |
             CABLE_HELD | CABLE_RELEASED
  ut:        universal time
  details:   type-specific data
```

Types:

- **CONTROLLER_CHANGE** - A controller part was destroyed and the vessel stayed in one piece. The segment continues.
- **CONTROLLER_DISABLED, CONTROLLER_ENABLED, CREW_LOST, CREW_TRANSFER** - Reserved names; nothing writes them. Power loss is not recorded, and a crew move between the parts of one ship is no event of the recording (owner ruling 2026-12-24, Section 4.15). A crew death is a career event of the ledger, not a segment event.
- **PART_DESTROYED** — Part destroyed without splitting the vessel. Ghost stops rendering this part mesh after this UT. Records part name, part ID, whether it was a controller.
- **PART_REMOVED** - The recorded kerbal took a part off a vessel outside this flight. Also a stored part taken out of a foreign vessel's inventory (Section 4.12).
- **PART_ADDED** - The recorded kerbal attached a part to a vessel outside this flight. Also a stored part put into a foreign vessel's inventory (Section 4.12).
- **TIME_JUMP** — Discontinuity from a relative-state time jump (see Section 14.5). Stores pre-jump and post-jump state vectors (position, velocity, UT) so playback can handle the gap as a visual cut.
- **FLAG_PICKED_UP** — The recording's kerbal took a standing flag down on EVA (stock `FlagSite.PickUp`). Stores the flag's body, surface position and name, so replay takes that flag down at this UT (Section 4.13).
- **HELD_PART_POSE / HELD_PART_RELEASED** — The recording's kerbal holds a part it is placing (inventory placement or EVA construction), at this pose in the kerbal's frame, or let go of it. Replay draws the part's mesh with the ghost kerbal in between (Section 4.14).
- **CABLE_HELD / CABLE_RELEASED** - A mod's line or cable hangs from this ship or kerbal, with this length and these two ends, or is gone (Section 4.17).

### 4.9 Merge Events

When two vessels merge (docking, boarding, claw attachment), both parent segments end and one child segment begins. The child inherits all controllers from both parents.

**Merging with a pre-existing persistent vessel** (e.g., docking to a station from a previous recording): The current recording's segment ends with a merge event. The `targetVesselId` field links the recording tree to the persistent game state. The combined vessel is a new segment in the current recording's tree. The historical recording tree of the station is NOT modified — it is immutable.

**A merge nobody flies.** Two ships of the flight can dock while the player flies a third, or stands outside on EVA. The background recorder then writes the same merge: both recordings end Docked and the combined ship's recording goes on in the background. A member that docks with a ship outside the flight claims it, as the flown ship's own dock does. Mechanism: `docs/dev/dock-undock-recording-structure.md` section 2.1.

### 4.10 Example DAG

A crewed lander with a probe-controlled transfer stage:

```
LAUNCH (capsule + transfer + booster)
  |
  +- SPLIT: staging
  |    +- [booster] -- no controller -- DEBRIS
  |    +- [capsule + transfer] -- controller: capsule crew
  |         |
  |         +- SPLIT: undock
  |         |    +- [capsule/lander] -- controller: crew
  |         |    |     +- SPLIT: EVA
  |         |    |     |    +- [kerbal] -- controller: self
  |         |    |     |    |     +- MERGE: board
  |         |    |     |    +- [lander] -- controller: remaining crew
  |         |    |     |         +- MERGE: board
  |         |    |     +- [reunified lander]
  |         |    |          +- MERGE: dock with transfer
  |         |    +- [transfer] -- controller: probe core
  |         |         +- MERGE: dock (lander returns)
  |         |
  |         +- [reunified vessel]
  |              +- SPLIT: decouple for reentry
  |              |    +- [capsule] -- RECOVERED
  |              |    +- [transfer] -- DESTROYED
```

### 4.11 Placement Events (EVA ground parts)

Owner ruling 2026-09-26 (todo EVA-GROUND-SCIENCE-PLACED-PART-PID-NOT-ON-VESSEL, option 1): a ground
part a kerbal places on EVA (Breaking Ground experiments, power and comms units, the Central Station)
gets its OWN recording and ghost, as a member of the flight's tree created at the moment of placement.

**What stock does (decompiled KSP 1.12.5).** The confirm press in `ModuleInventoryPart.OnUpdate`
(gated on `vessel.isActiveVessel`, so only the active EVA kerbal can place) calls
`DeployGroundPart` -> `GetProtoVesselNode` -> `Game.AddVessel`, which loads the ProtoVessel and fires
`onNewVesselCreated(vessel)` synchronously; back in `OnUpdate`, stock then fires
`onDeployGroundPart(partName)`. The new vessel is single-part and `LANDED`, and a frame or two later its
`ModuleGroundSciencePart.OnStart` fires `onGroundSciencePartDeployed`. The pick-up is the part's own
`RetrievePart` event: it clears `deployedOnGround`, stores the part in the kerbal's inventory, fires
`onGroundSciencePartRemoved`, plays the retract animation, and `OnRetractCompleted` fires
`onGroundSciencePartRemoved` a SECOND time and calls `vessel.Die()`.

**What counts as a placement.** Only `onDeployGroundPart`, matched to the vessel `onNewVesselCreated`
announced in the SAME frame (single part, same part name, not already a tree member), while the active
vessel is the EVA kerbal the tree is recording in the foreground. `onGroundSciencePartDeployed` is not a
placement signal: it also fires whenever an unlinked experiment merely starts landed (a load into physics
range, a Central Station removal), so nothing is recorded from it any more (sibling todo
INVENTORY-PLACED-FIRES-ON-ANY-LANDED-EXPERIMENT-LOAD). Pure gate: `GroundPartPlacement.EvaluatePlacement`.

**Tree shape.** A new `BranchPointType.GroundPartPlaced = 9` (a purely additive enum member: no key,
field or layout changes, so no schema generation bump; an older build reads it through the codec's
existing unknown-type fallback). The branch point has `ParentRecordingIds = [the kerbal's recording]`
and `ChildRecordingIds = [the placed part's recording]`. The kerbal's recording does NOT end and its
`ChildBranchPointId` is NOT set: placing a part does not change the kerbal, the single-slot pointer stays
free for the kerbal's own later split or merge (the board), and the kerbal stays an ordinary leaf instead
of relying on the breakup-continuous "effective leaf" rule. The spawn decision's #114 safety net
(`GhostPlaybackLogic.IsNonLeafInTree`, which reads "parent of any branch point" as "branched into a
continuation") skips `GroundPartPlaced` branch points for the same reason, so a kerbal left standing on
EVA after placing a part still spawns at the end of his flight (after a rewind, at the Space Center). The child is reached through its own
`ParentBranchPointId`, the way foreground debris children are once their parent splits again; a walk
that must own the placing recording's products finds it by parent id (the switch-segment subtree
behind scoped Discard and the no-op auto-discard, `SwitchSegmentAttempts.CollectSwitchSegmentSubtreeRecordingIds`,
so discarding a segment discards what its kerbal placed, and a placement makes the segment meaningful). The type
is non-claiming for ghost chains (the kerbal's vessel is unchanged), is not a structural mutation for
Re-Fly auto-seal, and reads "Placed" in the Missions composition.

**What is recorded.** The member is an ordinary background-recorded tree recording:
`VesselPersistentId` = the placed vessel's pid, `RecordedVesselGuid` = its `Vessel.id` (fresh per
placement, so the pid-vs-guid identity rules hold), `ExplicitStartUT` = the placement UT, `Generation` =
parent + 1, `IsDebris = false` (it records until it ends, no debris TTL) and NO parent-anchor contract
(it is static on the ground; anchoring it to a walking kerbal would record meaningless RELATIVE offsets).
Its `VesselSnapshot` / `GhostVisualSnapshot` are captured from the live vessel one frame after the
placement (in the placement frame the parts exist but have not started), and it joins the
`BackgroundMap`, so the background recorder samples its static pose and refreshes its end state like
any other member. Two part events go on the MEMBER, keyed by the placed part's own pid (which IS in the
member's snapshot, so INV4 resolves by construction): `InventoryPartPlaced` at the placement UT and
`InventoryPartRemoved` at the FIRST pick-up signal (the second `onGroundSciencePartRemoved`, from
`OnRetractCompleted`, is deduplicated). Nothing is recorded on the kerbal's recording.

**How the pick-up ends the member.** The first `onGroundSciencePartRemoved` for a member marks it
retrieval-pending; when `vessel.Die()` reaches `OnVesselWillDestroy`, the existing disassembly seam
(`TryStampDisassembledTerminal`) stamps `TerminalState.Disassembled` (reason `GroundPartRetrieved`)
instead of the crash path's `Destroyed`. The Central Station has no `ModuleGroundSciencePart` and fires no
Removed event, so the seam also accepts a live `ModuleGroundPart.deployedOnGround == false` read (stock
clears it at the start of `RetrievePart`; a crash leaves it true). Disassembled is already non-spawnable
and never a recovery (no funds, science or reputation), and the part really is back in an inventory.

**Spawn at end.** Nothing new: the member is a leaf. If it is still placed when the tree ends, it
finalizes `Landed` with a snapshot and is a spawnable leaf, so after a rewind it comes back as a real
vessel at its recorded end pose like any other vessel the tree leaves behind (the KSC exclusion-zone
retirement applies to it like to any vessel: a part left on the pad is retired, not spawned). A
picked-up member ends `Disassembled` and is never spawned. Members of one cluster stand a few metres
apart, well inside the spawn-collision box (12.6 m for one part), so the spawn collision check and
the Space Center landed de-overlap ignore a vessel Parsek spawned from another member of the same
committed tree that still stands where its spawn put it (`CoexistingTreeSiblingSpawn`; the same rule
lets the kerbal and the rover that end among the parts spawn there). Without it only the first
member of a cluster spawns. At a member's recorded end spot the rule's time gate (recorded
existence overlaps, persisting terminals running past their trimmed end) always passes for two
spawnable leaves; at a walkback candidate it is real: the other member counts only if it already
stood at its spot at the candidate's recorded UT, so a vehicle stepping back along its own path is
never placed inside a part set down there after it drove through. The other member may be its
spawn or its recorded vessel still live (a positive pid + launch Guid match, never the spawning
member's own launch), measured from that vessel's latest recorded segment.

**Beside a vessel of an earlier flight** (operator ruling 2026-09-29). An EVA kerbal or a placed
part is not pushed off its recorded spot by a vessel that was already standing there when its
recording was made and has not moved since (the capsule the kerbal climbed out of, recorded in
an earlier committed tree); a vessel that arrived later still pushes it. Parsek records no
foreign vessel's position during a recording, so the proof is the blocker's own committed
history (`CoexistingTreeSiblingSpawn.ClassifyOtherTree`): the blocker is positively that history's
vessel (spawn stamp or pid + launch Guid, from the effective recording set), its tree was
committed before the spawning member's tree, its latest segment is a standing leaf that ended at
or before the spawning member arrived at its spot (a placed part's placement, an EVA kerbal's
start of its final stand; a walkback candidate's UT on a walkback; a history still running then
was a replay, not a vessel), and it stands within 3 m of that leaf's spot.
Every collision site above and the Space Center de-overlap apply it. For a vehicle such a vessel
counts like any other: it moves the vehicle only when it stands in the very place the vehicle
comes back to (Section 13.4), and not when the vehicle stood on it (Section 13.7, "A ship that
stood on another ship"). A vessel with no committed history, or only a later one, counts the same
way.

**The ghost.** The member's ghost is the placed part standing where it was placed: visible from the
placement UT (the Placed event), hidden at the pick-up (the Removed event), and gone when the recording
ends at the vessel's `Die()` about 4.7 s later.

**Re-Fly.** A kerbal on EVA is never re-flown (Re-Fly is for vessel separations only, owner ruling
2026-09-27), so no Re-Fly session has the placing kerbal as its root. Re-flying the vessel the kerbal
came from does not reach the member either: the supersede closure
(`EffectiveState.ComputeSubtreeClosureInternal`) skips the kerbal's own recording as a side-off
branch (different pid) at the EVA branch point, so the kerbal and every part it placed keep their
recordings, and `EffectiveState.EnqueueDebrisChildren` admits debris only. Todo
REFLY-CLOSURE-OMITS-PLACED-GROUND-PARTS closed as moot on that evidence.

### 4.12 Inventory Transfers with a Foreign Vessel

Todo EVA-INVENTORY-MOVE-TO-FOREIGN-VESSEL-UNCLAIMED (2026-10-15). A kerbal on EVA can move a
stored part (KSP 1.12 cargo) into or out of an inventory container on a vessel that is not part of
his flight's tree: a rover parked by an earlier mission, a base. That changes the other vessel's
physical state, so by Section 12.6 the flight claims it: after a rewind it must be a ghost until the
flight ends and then come back in its post-transfer form. Without a record of the transfer the
rewound game kept the container's old contents while the kerbal also spawned with the part
(duplicated), or the part he put away vanished (deleted).

**What stock does (decompiled KSP 1.12.5).** `ModuleInventoryPart.StoreCargoPartAtSlot`,
`ClearPartAtSlot`, `UpdateStackAmountAtSlot` and `RemoveNPartsFromInventory` fire
`onModuleInventorySlotChanged(module, slot)` after the slot changed, on the module whose slot
changed. A drag from a container into the kerbal's inventory clears the container's slot first and
then fills the kerbal's (two events, one per module). `OnLoad` fires only
`onModuleInventoryChanged`, never the slot event, so loading a vessel records nothing.

**What counts as a transfer.** `ForeignInventoryTransfer.Evaluate`: the tree is recording, the
active vessel is the EVA kerbal whose recording is the tree's active recording, the changed module
sits on another real vessel (not a ghost map vessel, not an EVA kerbal) and the change is not one of
Parsek's own supply-route writes (`ParsekInventoryWrites`, set around the pickup and delivery
writers). A vessel no recording of the tree carries is adopted; a vessel adopted by an earlier
transfer gets one more event; any other tree vessel (the kerbal's own lander, a station the flight is
docked to) is left to its own recording, whose end snapshot already carries the change. It is never
claimed a second time. A part attached to or taken off such a ship is different in one way, because it
shows: see "EVA construction on a ship of the flight" below.

**Tree shape.** A new `BranchPointType.InventoryTransfer = 10` (purely additive: no schema
generation bump), the same shape as `GroundPartPlaced`: `ParentRecordingIds = [the kerbal's
recording]`, `ChildRecordingIds = [the foreign vessel's recording]`, and the kerbal's
`ChildBranchPointId` is not set, so he keeps recording and stays a leaf. Every walk that treats a
placement as the kerbal's product reads both types through one predicate,
`RecordingTree.IsKerbalSideBranch`: the spawn decision's #114 safety net, the Re-Fly downstream
check, the session-suppressed and supersede closure, and (generically, by parent id) the
switch-segment subtree behind scoped Discard. The branch point is non-claiming and names no target
vessel; it reads "Cargo" in the Missions composition.

**What is recorded.** The member is an ordinary background-recorded recording of the foreign
vessel: its pid, its `Vessel.id` as `RecordedVesselGuid`, `ExplicitStartUT` = the transfer UT,
`Generation` = parent + 1, not debris, no parent anchor. Its snapshot is taken at the transfer
(after the change) and refreshed at every later transfer, so the end snapshot is the post-transfer
vessel; it joins the `BackgroundMap`. Each transfer is one `SegmentEvent` on the member,
`PartRemoved` or `PartAdded` (fewer or more parts in the slot than the last reading of it, else the
vessel's saved `ProtoPartSnapshot`; with neither, an emptied slot reads as a removal), with details
`inventory part=<name> slot=<n> qty=<after> container=<part pid>`. Nothing is written on the
kerbal's recording: his own snapshot carries his side of the move.

**The claim.** Both segment event types are ghosting triggers, so the chain walker's
background-event scan claims the member's pid (the member is not in the root lineage: the kerbal
does not point at it). The chain's tip is the member's own leaf, so the spawn snapshot is the
foreign vessel's own post-transfer form, never the kerbal's; the kerbal stays the tip of nothing and
spawns as himself.

**The rewind.** The in-flight commit adoption-stamps the member with the foreign vessel's own pid,
and the chain tip spawns with that same pid, but the vessel existed before the tree: a rewind of the
tree must leave it in the rewind save for the chain to claim and ghost. So a holder whose spawn pid
is the pid of an InventoryTransfer member of its own tree
(`ForeignInventoryTransfer.FindAdoptedForeignVesselMember`) neither strips nor keeps its pid in the
rewind strip scope (`Rewind strip scope: leave spawned pid=...`, counted as `foreignAdoptedPids=`)
and its spawn state resets, so the tip spawns again at the member's end; a member never counts as
re-producing another tree's spawned vessel of the same pid; and the OnLoad launch-identity strip
leaves the members and their adoption holders out of its match set
(`ForeignInventoryTransfer.ExcludeForeignAdoptions`). A pid another holder genuinely re-produces is
still stripped. Live finding: EVA-11's reading run 2026-10-15_2302. The same holds for two more ways a mission reaches a vessel it did not launch: a kerbal who boards a foreign vessel's hatch or takes a seat on it leaves a merged child the in-flight commit adoption-stamps with that vessel's pid, which counts as an adoption member like an InventoryTransfer member in both strips (`ForeignInventoryTransfer.IsForeignMergeAdoptionChild`, 2026-10-25, todo FOREIGN-BOARD-TARGET-STRIPPED-AT-REWIND); and a vessel that one tree spawned and a later tree adopted is never read as re-produced by the adopting member's replay (`RewindSpawnScope.FliesTransferAdoptedVessel`, 2026-10-24, archived todo REWIND-HOLD-MISSES-CROSS-TREE-ADOPTED-VESSEL). Either way the vessel stays in the rewind save and the plain-rewind hold draws its hold ghost until the later flight reaches it (rewind design section 10.13).

**EVA construction on a foreign vessel (todo EVA-CONSTRUCTION-ON-FOREIGN-VESSEL-UNCLAIMED,
2026-10-15).** A part the kerbal attaches to or detaches from a foreign vessel in construction mode
changes no inventory slot of that vessel, so it goes through the same gate and the same adoption
from its own two stock events. `EVAConstructionModeEditor.AttachInput` fires
`OnEVAConstructionModePartAttached(parentVessel, part)` right after `AttachPart` (and
`RestoreLastAttachedPart` fires it again when a detach is undone); `DetachInput` fires
`OnEVAConstructionModePartDetached(vessel, part)` after `DetachPart`, with the vessel captured
before the detach (decompiled KSP 1.12.5). `DetachPart` -> `Part.OnDetachFlight` -> `Decoupling` ->
`disconnect` has already removed the held part from `vessel.parts` when the event fires, so the
member snapshot taken there is the vessel without the part and needs no frame wait. An attach is a
`PartAdded`, a detach a `PartRemoved`, with details `construction part=<name> action=attach|detach
pid=<part pid>`; skips log `Foreign construction change not recorded: reason=...`.

**EVA construction on a ship of the flight (todo OWN-SHIP-CONSTRUCTION-SHOWS-LATE, 2027-01-01).** The
game rule: a part a kerbal attaches or takes off shows or goes on the replay when he did it, on any
ship. For a ship the flight records in the background under a recording of its own
(`ForeignInventoryTransfer.ResolveOwnShipRecording`) there is nothing to adopt and nothing to claim, so no
branch point and no `PartAdded` / `PartRemoved` is written. The change goes on that recording as the same
ghost-shape event a cargo partner gets (`ConstructionGhostShape`, Section 13.10 item 6), and the ship's
end snapshot is taken again. It does not ask whether the kerbal's own recording runs yet: one who has just
stepped out waits for his first change without a recorder, and the ship is recorded all the same. Log:
`Own ship construction: rec=...`, then `Construction ghost shape: ...`. A flight recorded before this keeps
the old form until the ship's next recording starts, usually when the kerbal boards: it never noted the
moments, and a committed recording does not change.

**A foreign EVA kerbal (2026-10-23).** Another kerbal standing on EVA is a vessel like any other
here: a part taken from or given to his own inventory adopts his kerbal vessel as the member. Its
snapshot carries him as the kerbalEVA part's crew, so the cargo flight writes his crew assignment
from the transfer on, and the cross-tree claim hand-off (game-actions design 9.3) ends an earlier
mission's open-ended hold on him at the transfer, as a dock or a boarding does.

**A ship built by a base (todo USI-KONSTRUCTION-AND-MKS, 2026-12-28; owner ruling 2026-12-16).** An
orbital shipyard of Konstruction and the docks, pads and survey sites of Extraplanetary Launchpads
build a ship away from the space center and take its parts from the base. The rules:

1. The ship is its own new flight, recorded from the build (section on switching vessels, table row 8).
   The exception is a craft let go from a dock or pad of Extraplanetary Launchpads: the undock is a
   change to the base, so the base's flight starts there (or was running already) and the ship
   branches off it, as after any undock. It is recorded in the background from the first moment and
   becomes the flown recording at its first change. Base and ship are in one flight either way.
2. The base joins the ship's own flight as a member, by the same adoption: one `PartRemoved` on it, details
   `shipyard ship=<launch guid> mod=<name>`, under an `InventoryTransfer` branch point with
   `SplitCause = "SHIPYARD"` (`BranchPoint.IsShipyardBuild`). A flight that already records the base
   needs no link: the ship joins the base's flight.
3. After a rewind to before the build the base is a ghost until its member ends, and then comes back
   as it was left, so the parts cannot be spent a second time. After a rewind to between the build
   and a later flight of the ship, the save already holds the ship and the base that paid: only the
   ship waits for its flight, and the base can be used. A base refilled in between keeps the refill,
   once: a visit's own member is the later tip, and a route's delivery is taken off by the chain tip
   as for any base.
4. A kerbal aboard the base, or another recorded flight that is there, is treated as for a base a
   kerbal on EVA took a part from. There is no rule of its own.

`Patches/ShipyardBuildPatch.cs` hooks the two mods by name and notes ship and base
(`ShipyardBuilds`); the post-switch watch starts the recording at the first physics frame of the
ship off rails, and `ParsekFlightSurfaceCapture.LinkShipyardOfStartedShip` adopts the base. Every
note is kept and saved (`SHIPYARD_BUILDS`, one row for each built ship, matched by its launch guid
alone; a cold load takes the save's rows, any other load keeps memory's). Normally the recording has
started before the player can leave. The note is for the ship whose first recording is not the one
that began at the build: it never started (stock refused the focus), or the player threw it away.
Whenever that ship gets on record, days later too, the base joins that flight: flown, boarded or docked
with by another flight, or giving parts to a kerbal. A flight that already holds both ship and base has
settled the build (`IsShipyardSettled`), so a later one does not claim the base again; one that holds
the ship alone has not.

Konstruction's ship is not loaded yet, so stock's `FlightGlobals.setActiveVessel` saves the game and
reloads the flight scene (decompiled KSP 1.12.5). The build is noted before that save, on
`onVesselSwitchingToUnloaded`, so a game quit right after the build still has the note. A base that is being
recorded goes to the background before that save too (`LeaveRecordedShipyardBeforeStockSaves`), as on a
switch to a ship in sight: the reload resumes the flight the save holds, and with the base still its flown
vessel it would wait for the base to come back. So the flight goes on around the new ship, and the base's
recording goes on in it. A craft finished at a
dock of Extraplanetary Launchpads stands free for a few frames and then couples to the dock: that is
no launch and no ship yet; the undock that lets it go makes the ship.

What reads the member differently from cargo moved by a kerbal, all through `IsShipyardBuild`: a
loop does not take the base for a station the flight docks with (`OrbitDepartureTurn`), and the
Missions tab, its step list and the Mission Profile say that a ship was built.

Built at 500, first recorded at 800: the base joins at 800, in the form it has then. A rewind to
before the build holds it from there to the end of its member, so the parts cannot be spent twice. A
rewind to between 500 and 800 holds it too, as any base a later flight takes from, although it has
paid already. A route's delivery in between is taken off its end form, as for any base.

Limits: a built ship with no recording at all has no link. Then neither ship nor payment is on the
timeline, and a rewind to before the build undoes both. A ship built before this version, or while
Parsek was off, has no note.

A ship whose own recording was thrown away gets on record later, and every way there asks for its
base. Two are rare: another ship of a flight, which nobody is flying, docks with it by itself, and a
kerbal pockets it whole after the player retyped it as debris. The base hangs on the recording of the
joined ship in the first, on the kerbal's in the second, as when he takes a part off it.
`BackgroundRecorder.MemberDockBranched` tells the flight of each such dock
(`ParsekFlightSurfaceCapture.LinkShipyardsOfMemberDock`); only one launch guid survives a dock, so both
sides are asked. Tests: `BackgroundMemberDockTests`, `ShipyardLateLinkInGameTests` (lane DKN-13).

**A part dropped on the ground in construction mode (2026-10-31).** A held part the kerbal sets
down, whether he took it from an inventory or detached it from any vessel (a foreign one included),
becomes its own new vessel: `EVAConstructionModeEditor.DropAttachablePart` builds a single-part
`DroppedPart` ProtoVessel, `Game.AddVessel` loads it and fires `onNewVesselCreated`, and the same call
then fires `onEditorPartEvent(PartDropped, heldPart)` with the HELD part (decompiled KSP 1.12.5; the
panel's close and the exit from construction mode drop a held part the same way, through
`ForceDrop`). `PartDropped` fires from nowhere else. Parsek reads it as a ground placement (Section
4.11): the same gate (`GroundPartPlacement.EvaluatePlacement`, the held part's name against the
created vessel's one PART node), the same `GroundPartPlaced` member one frame later, and the same
`InventoryPartPlaced` event, with the source named on the lines (`Ground part placement detected:
... source=construction-drop`, `via onEditorPartEvent(PartDropped)`). So a part detached from a
foreign vessel and dropped leaves the foreign vessel's member with its `PartRemoved` and the dropped
part with a member of its own, and after a rewind both come back. A member picked up again in
construction mode ends `Disassembled` through the existing pocket seam (its vessel is a
`DroppedPart`, the last part goes into the kerbal's hand).

**A foreign loose part picked up in construction mode (2026-11-04, todo
CONSTRUCTION-PICKUP-OF-FOREIGN-LOOSE-PART-UNCLAIMED).** `EVAConstructionModeEditor.PickupPart` takes
a childless part of a `DroppedPart` / `Debris` vessel into the kerbal's hand and calls `vessel.Die()`
on its whole vessel. Usually that part is the vessel's only one, but not always (decompiled KSP
1.12.5): with empty hands the same click runs `DetachInput` first, which takes a non-root leaf as a
detach (recorded as above, the vessel lives on), but while the kerbal holds a part `DetachInput`
returns at once, the hovered part is the one behind the held part, and when the held part cannot
attach there `DropPartInput` drops it and `PickupPartInput` picks the leaf up in the same frame,
killing the multi-part vessel. Stock deletes its other parts with it (no explosion, nothing stored),
so the pocket classifier reads any part count (todo SEALED-FATE-RULINGS-2026-11-30). Its witness is
the call itself: a Harmony prefix and finalizer on `PickupPart` (`EvaConstructionPickupScopePatch`)
hold the hovered part and its vessel for the duration of the call (`EvaConstructionPickupScope`,
log `Pick-up scope opened:` / `closed:`), and the death counts as the pick-up when the dying vessel
is that vessel and the part one of its parts (`Pick-up death classified: ... -> Disassembled`). No
object state at the destroy seam can serve: `PickupPart` points the hovered part's
`protoPartSnapshot.partRef` at the new cargo part, but its `BackupPart` then builds another snapshot
of the hovered part, whose constructor points the part back at a snapshot of itself, all before
`Die()`. A crash happens outside the call, another vessel dying inside it is not the scope's
vessel, and a vessel with crew aboard stays `Destroyed` (stock kills the crew with it). An in-tree member stamped this way logs
`reason=part-stored-vessel-removed` instead of `last-part-stored`.
When that vessel is not in this tree's `BackgroundMap` (a part an earlier flight left, or one never
recorded), the pocket seam (`TryStampDisassembledTerminal`) hands it to
`TryAdoptForeignConstructionPickup`: when the pocket classifier reads the death as the pick-up and
the transfer gate above adopts the vessel, it joins the tree as an InventoryTransfer member of the
kerbal with its snapshot and launch guid, one `PartRemoved` event (`construction part=<name>
action=pickup pid=<part pid>`), its last pose as its one trajectory point (a member with none is
pruned as a zero-point leaf), and `Disassembled` at the pick-up UT (`Recording terminal:
kind=Disassembled reason=foreign-part-picked-up`; skips log `Foreign construction pick-up not
recorded: reason=...`). The same destroy event then finishes it like a pocketed tree member. The
chain walker's claim on it ends Disassembled, a terminated chain, which ghosts and holds nothing;
what brings the old part back to the right place after a rewind to before the pick-up is the
member's recorded launch: the plain-rewind and Re-Fly holds (rewind design 10.13) hold a vessel of
the rewound world that a committed recording of its own launch (pid and guid equal) flies after the
rewind UT (`evidence=flies`, first claim = the pick-up), so the part leaves the rewound world, shows
as a hold ghost until the pick-up, and nothing spawns it back. Before this, nothing recorded the
death and the rewound world kept the old part beside whatever the replayed kerbal made of it.

**A foreign ground part retrieved (2026-12-02, todo SEALED-FATE-RULINGS-2026-11-30).** A deployed
ground part an earlier flight placed is not a member of the retrieving kerbal's tree, and stock kills
its vessel from `OnRetractCompleted` with the construction panel closed, so neither seam above saw it.
The first `onGroundSciencePartRemoved` of a part outside the tree reads the transfer gate and, when it
adopts, remembers the tree and the kerbal's recording (`Foreign ground part retrieval signalled:`; the
death comes about 4.7 s later, when the player may have switched away). At the destroy seam's
BackgroundMap miss, after the construction pick-up declines, `TryAdoptForeignGroundPartRetrieval`
adopts the part when that signal was seen or `deployedOnGround` reads false (the member rule), as an
InventoryTransfer member shaped like the construction pick-up's: one `PartRemoved` event (`groundpart
part=<name> action=retrieve pid=<part pid>`), its last pose, `Disassembled` at the destroy UT
(`reason=foreign-ground-part-retrieved`; skips log `Foreign ground part retrieval not recorded:
stage=...`). The rewind holds the real part the same way, and the member's pid marks the earlier
flight's end spawn of the part superseded. Until that commit the earlier flight's spawn claim on the
part must survive its vanishing: the spawn-death check reads a gone spawn that a Disassembled
InventoryTransfer member of the active, pending or a committed tree flies (either pick-up, by launch
identity) as taken over, not dead, and keeps the claim (`Spawned vessel picked up by a recorded
kerbal:`); a discarded pick-up leaves no member, and the death is counted on the next frame (todo
SPAWN-CLAIM-RESET-BY-FOREIGN-PICKUP). After that commit the rewind's strip scope keeps the part as
the earlier flight's committed history even while that flight is still latched in replay scope: a
holder whose end spawn a continuation superseded re-produces nothing on its own replay, so it counts
as re-producing the vessel only when the rewind lands before its flight
(`RewindSpawnScope.HolderReplayReproducesItsSpawn`).

The strip set is keyed on the spawn each recording's stamp names in memory, which a later replay of
the recording moves to its newest spawn. The rewind save's own Parsek scenario stamps the spawn the
save holds: when memory has re-spawned the recording since, the save's copy is an earlier spawn of
the same recording, and a holder whose replay runs again would spawn it a second time next to that
copy. The save-stamp pass (`RewindSpawnScope.ScopeSaveStampedEarlierSpawns`, todo
RESPAWN-DUP-SAVE-STAMP) reads each recording's saved stamp (`RewindSaveInventory.SavedSpawnStamps`)
and strips the save's vessel when the holder re-produces it under the same rule as the memory
stamp; a saved stamp equal to memory's, one naming a vessel the save lacks, an adoption-shaped
stamp whose vessel is another launch, and a foreign vessel its tree adopted (transfer, board, dock,
switch) are left to the memory pass. A holder that does not replay keeps the save's copy as
committed history (`Rewind strip scope: keep earlier spawn pid=...`), and so does a holder whose
vessel the player recovered or terminated after the commit: a recovery or termination ledger row
refuses its end spawn on every replay, with no UT filter, so stripping the save's copy would lose
the vessel between the save and the recovery. Both passes read that row
(`RewindSpawnScope.IsEndSpawnRefusedByLedgerRow`): the holder's own replay never counts as
re-producing its vessel, though a superseding continuation, a chain member or another recording
flying the vessel still can.

Two launches of one craft file carry the same craft-baked pid when the first no longer has it at the
second launch (it was recovered, terminated or destroyed, or got a new pid at an undock), so a launch
save from before can hold the first under the number the second flight is stamped with. Such a stamp takes a
vessel of the save only when it can be the recording's own launch: the memory pass asks
`VesselLaunchIdentity.SpawnClaimStillHeld` (launch guid, link rows, then the guid of the end
snapshot; an unknown one keeps the strip). Another launch is left alone (`Rewind strip scope: spawned
pid=... left alone`, counted as `otherLaunch=`), so the player finds every ship that stood in the world
then, and the holds and ghost chains see it as any other (todo REWIND-STRIPS-AN-EARLIER-LAUNCH).

A ship the strip would take but that waits for its next committed flight at the landing (one is over
and the next is still ahead, or none was recorded before and the first starts after the save's own
clock) stays in the save for the vessel hold, which removes it from the
world and draws it until the next flight (`Rewind strip scope: leave spawned pid=...`, counted as
`leftForHoldPids=`; rewind design 10.13, todo REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING).

The strip scope's keep set assumes the rewind save holds the kept vessel. A save written before a
flight in real time does not, when the player went back and flew it at an earlier game time; nor
does a rewind point's quicksave, written once at its split. The restored-world reconcile
(`Rewind/RewindSpawnScope.Materialize.cs`, todo REWIND-LOSES-HISTORY-FLOWN-AFTER-SAVE) runs after a
plain rewind, a Re-Fly start and a Discard Re-fly load (never after an F9 or a Load-menu load): it
reads what the restored save knew (its vessels by pid and launch guid, the recording ids and chains
of its own Parsek scenario) and decides every committed recording the save does not know that is
historical at the landing UT, from that inventory and committed history alone, never from the
session's replay-scope latch. A recording whose vessel of the same launch is in the save, or whose
chain the save knew, stays as it is; one still under way replays from the landing point; one that
ended in a vessel that spawns, with or without a spawn claim, and that no recovery, termination or
destruction ended, is latched into replay scope (with its chain's historical segments) so its end
spawn runs through the ordinary gates; one that ended otherwise comes back only for its flags. A
kept holder the save lacks and did not know leaves the keep set. A recording still under way at the
landing whose save copy is positively its own launch (pid and an equal known launch guid) replays
from the landing point too, and the vessel holds take the stale copy.

The other direction is the stale-world pass (`Rewind/RewindSpawnScope.StaleWorld.cs`, todo
REWIND-MIRROR-VESSELS-NOT-REMOVED), the time-axis complement of the vessel holds. The holds take a
vessel the committed future uses after the landing UT; this pass, run right after them in all three
loads and before the spawn-state reconcile, the orphaned-crew rescue and the career recalc, decides
each vessel of the loaded world through its vessel identity (`VesselIdentity`, a positive launch
guid match plus a leg carrying the vessel's pid, or for a ship Parsek put back the spawn's link
row; a pid alone decides nothing). A leg that starts at
or after the landing, or a recovery, Tracking Station termination or loss row (another flight
destroyed it, section 12.9.6) after it, is the holds'
(the vessel exists until that UT and then leaves, exactly like a later recovery: owner ruling Q2).
A recovery, termination or loss row at or before the landing, with nothing flown after it, or a committed
dock into the vessel at or before the landing by a flight the save does not hold, removes the
vessel; the dock claims are filtered and identified as the holds do (no superseded claimant, none
inside the active Re-Fly session's suppressed subtree; an unstamped claim on an asteroid takes the
rock's own guid). Otherwise the vessel's latest leg decides when the save does not hold it: ended recovered,
destroyed, docked away or boarded removes the vessel; ended in a vessel whose end spawn runs, or
still under way at the landing, removes the stale copy and latches that leg (and its chain's
historical segments), so the ship comes back where the later flight left it (owner ruling Q1,
never two copies); a predicted crash is left to the crash reconciler; an end spawn any gate of the
spawn path would refuse (the stock debris setting, a launch-site retirement, no snapshot, the
rewind-target block and the rest) keeps the ship, because the old copy is removed before the end
spawn runs. Removal writes no ledger row and pays nothing (`ClaimedVesselRemoval`, the kerbals aboard
go back to the roster as Available); a merged, continuing or boarding vessel comes back only
through its own recording's end spawn. The Re-Fly start never touches the re-flown and stripped
vessels or the session's own tree. The Discard Re-fly load runs the restored-world reconcile
before its hold, so a recording under way at the landing is latched before the hold asks whether
its use replays. A kerbal a counted flight rescued at or before the landing is taken out of the pod
the save still holds him in (`RewindSpawnScope.ResolveStaleRescues`, read from the ledger's rescue
rows, right after the removals): only a flight the save does not know counts, and the rescuing ship
itself is never touched. A rescue after the landing is the holds'.

Three things the restored world needs beyond the vessels (todo REWIND-RESTORED-WORLD-PHASE-3 part
A). A Breaking Ground station is stock scenario state keyed by the controller part's persistentId,
and an end spawn regenerates every part persistentId, so the spawn unlinks the station's parts (the
controller names its own new id) and `GroundScienceClusterRestore` registers the cluster once the
spawns are quiet, from the pre-rewind world's copy (`PreRewindWorldCapture`, taken just before the
plain rewind's and the Re-Fly start's `LoadGame`, its ids put back to the recorded snapshot's when
a Parsek spawn made the station earlier) or else the copy stored with the controller's
recording at its commit (`GROUND_SCIENCE_CLUSTER`): ids remapped, parts not in the world dropped,
progress kept, clocks set to now, never a cluster whose controller is missing. A placed ground
part keeps the craft-baked persistentId of the inventory part it came from, so two stations of one
craft share every part id: each spawn link names the recorded vessel as well as the old part id
(an experiment names its vessel in the cluster; any other part takes the copy nearest its station's
controller, never a tie), and the links live for the save they were made in (kept by a scene change,
an F9 or a stock revert, dropped by another save or a restored-world load). A reached hire row
whose kerbal the restored save never offered recreates him from the pre-rewind roster. A vessel
Parsek removes for the timeline (a claimed-vessel hold, the Re-Fly strip) is kept away from stock's
vessel-loss contract handlers (`ParsekRemovalContractGuard`, keyed by the dying Vessel instance, so a
respawn that keeps the guid still fails a contract when it is really lost). A stock contract keeps
its vessel and its parts by id, and an end spawn regenerates every id, so each spawn keeps an
old -> new id row (`SpawnIdentityMap`, saved as `VESSEL_NAMES/SPAWN_IDS`) and
`ContractVesselIdentity` puts the ids of the vessel that is in the world into every contract node
`Contract.Load` reads (stock's load and the ledger's restore) and into the loaded contracts at each
spawn; an id that is in the world is never moved. While the target of a station, base or satellite
contract is only away (its flight still replays, has not spawned it yet, or a later flight claims
it: `ContractTargetHold`), stock's target search is skipped, so the contract is not failed; a vessel
really lost still fails it (todo CONTRACT-TARGET-SHIP-LOST-AFTER-REWIND). One audit Warns per kerbal on two
vessels after a restored-world load.

Vessels no recording covers (todo REWIND-RESTORED-WORLD-PHASE-3 part B, owner ruling 2026-12-11:
"the ship, as before going back"). The pre-rewind capture also holds every vessel of the world
(not a ghost map vessel or the camera drone) as its saved VESSEL node, with the roster entry of
each kerbal aboard; the plain rewind, the Re-Fly start and the Discard Re-fly take it before their
`LoadGame`, and only that load reads it. After the stale-world pass and before the spawn-state
reconcile, the orphaned-crew rescue and the career recalc, all three loads run
`ParsekScenario.ApplyUnrecordedWorldVessels` (pure decisions in `Rewind/UnrecordedWorldVessels.cs`).
"No recording covers it" is: no leg of the vessel identity resolver, no launch guid the resolver
reaches (a recording's own, or one its Spawn / Resume / undock link rows reach), no recording's own
pid with a launch guid that is not another launch, no Parsek spawn pid, no committed dock / board /
rescue claim and no recording of a tree kept inert. Every one of these loads zeroes the recordings'
spawned pids (the playback reset, the post-strip reconcile, the restored-world spawn reset) before
the copy pass runs, so the capture marks each vessel whose pid is an effective recording's spawned
pid at that moment (`RewindLauncher.ReadPreRewindParsekSpawnPids`); a marked vessel is never copied:
its recording spawns it again at its end. Only a genuine spawn pid marks (KSP made it unique); an
adoption stamp is the craft-baked pid every relaunch of the craft carries, so it marks nothing, and
the adopted vessel itself still reads as recorded through its pid and launch guid. First the mirror: a vessel no recording covers that
left the world (a stock recovery, a Tracking Station termination, a loss in flight but not a dock
absorption, a ship stock deletes under time warp at the Space Center or in the Tracking Station, whatever the recorder state; a ship a dock absorbed leaves with whatever vessel holds
its root part when that vessel departs, read from the departing vessel's own parts at the same UT
and kind, unless it is a vessel of its own in the world again (a load back to before the dock),
kept as
`UNRECORDED_DEPARTURES` in the PARSEK node by pid and launch guid, never debris, a flag, an EVA
kerbal or a dropped part, never an untracked asteroid or comet (stock expires it again by itself),
never Parsek's own removal or a rewind's strip) and that the loaded
world still holds is removed when it left at or before the landing UT (`ClaimedVesselRemoval`: no
ledger row, no payout) and held until its departure when it left after it (a vessel hold with
recovery or termination evidence and no flying recording: it never comes back). Then the copy: a
captured vessel the loaded world lacks (pid equal, launch guid not another launch) comes back with
its pid, guid, part ids and crew when it came into being at or before the landing (its rollout row
in the ledger, else `lct`; stock rewrites a loaded PRELAUNCH ship's `lct` to the current UT every
frame, so for one with no rollout row `lct` only bounds the creation from above: at or before the
landing it is copied, past it the creation is unknown; a PRELAUNCH ship whose rollout row is past the
landing stays out and that row leaves the ledger, 2027-01-01, `LedgerRolloutAdoption.DropRolloutOfUnflownShip`),
it is
not debris or a flag, and it is not an asteroid or comet the player stopped tracking (stock's
`DiscoveryLevels.StateVectors` bit); an unknown creation time, or a pid another vessel of the
loaded world holds, keeps it out, and so does a vessel of the loaded world standing within 50 m of a
landed, splashed or PRELAUNCH copy on the same body, unless that vessel stood on that same spot in
the pre-rewind world beside it. Crew: a kerbal the loaded roster lacks is made again from his
captured entry; one who is free (not crew at the complex, aboard no vessel, not reserved by a
committed flight at the landing) is seated; any other is taken out of the copy (one kerbal is
never in two places), and an EVA vessel whose kerbal is taken out is not copied. A load that lands
in Space Center or the editor only edits the flight state; the Re-Fly start spawns the copy with
its identity kept (`VesselSpawner.RespawnVessel`, `preserveIdentity`); either way the copy logs
whether it kept its persistent id (a Warn when stock gave it a new one), and a copy that fails
gives every kerbal it made or seated his prior state back. A cold load (F9, the Load menu) reads
the save's departures and copies nothing; a stock revert goes back to the departures its target
held at the flight entry (taken with the ledger's flight entry rows, Revert-to-Launch and
Revert-to-editor each their own, owner ruling O2), so a departure noted before that flight stays
whatever its UT. Logs: one `[RestoredWorld] Restored-world unrecorded vessel (<context>): copy|skip|
remove|hold pid= guid= ...` line per vessel, `Restored-world unrecorded vessels (<context>):
captured= copied= ...` and `Restored-world unrecorded departures (<context>): ...` summaries, and
`Unrecorded vessel left the world: ...` at each departure.

### 4.13 Flag Plants

A flag a kerbal plants (`GameEvents.afterFlagPlanted`, after the stock site-name dialog) is captured
as a `FlagEvent` on the recording that owns the planter (the foreground recorder's vessel, else a
background tree member whose crew holds the planter): UT, site name, planter, plaque text (Parsek
stamps the planting date on it), flag image, surface position and surface-relative rotation. Stock
sets the name and plaque only in the planting dialog, so the event carries them whole. A later rename
or plaque edit is cosmetic and not recorded (owner ruling 2026-11-04). A kerbal's pick-up of a
standing flag IS recorded (below).

**A replayed flag is a real flag, planted once.** A ghost exists only while its recording plays, but
a flag stays, so replay plants a real flag vessel when it reaches the event's UT
(`GhostPlaybackLogic.ApplyFlagEvents` / `SpawnFlagVesselsUpToUT`), whatever the ghost's zone or build
state (#249, #414). A recording whose window passed with no ghost at all (high warp, the Tracking
Station, a time jump, a load, the Space Center for anything off Kerbin) gets its walk from
`ReplayedFlagCatchUp`, in flight and at the Space Center, once per scene, when the clock is past the
recording's end and its last flag plant or pick-up. It runs under the end spawn's gates (in replay
scope, timeline-active, not session-suppressed, not being flown), so plain forward play never replants
the live flight's own flags. One kind of flight passes without being in replay scope: one that a rewind's
save was written before and whose ship comes from elsewhere (a hold, the save itself), so that only its
flags are missing (`PlaybackScopeTracker.OwesFlags`, saved as `owedFlags`). The Tracking Station plants nothing itself; the flag stands from the next
flight or Space Center visit. A plant never looks for a craft standing on the spot: a replayed flag can
stand against a relaunched craft and block its hatch until the craft moves or the flag is removed
(owner ruling 2026-11-24: leave it; holding the plant could lose a committed flag). The world dedup (a flag already standing within 1 m; for the catch-up walk also one of the same name within 3 m, since
it runs at every scene load and a flag may have toppled) keeps a walk from planting a second copy. That dedup reads the world, so on its own every later walk over the event (each loop
cycle, overlap ghost and chain-loop unit cycle, each fresh playback state after a scene change, each
deferred flush) planted the flag again once the player had removed it (replay-theory audit R5, todo
LOOP-REPLAY-REPLANTS-REMOVED-FLAG), against section 12.7's "subsequent loops are purely visual".

So every removal of a flag vessel leaves a tombstone (`RemovedReplayFlags`: body, position, removal
UT): a kerbal's pick-up or a crash in flight (`onVesselWillDestroy`), a recovery or termination
(`onVesselRecovered` / `onVesselTerminated`); never a ghost map vessel, never a rewind's own strip,
and never Parsek's own removal (a replayed pick-up, a failed spawn's cleanup, a claimed-vessel
removal run inside `RemovedReplayFlags.BeginParsekRemoval`, since stock `Vessel.Die()` fires
`onVesselWillDestroy` synchronously).
A flag event on the same body within 3 m whose plant UT is not after the removal is never planted
again; a flag planted at that spot after the removal is a new flag and plants. Position, not
recording identity, is the key: chain splits, Re-Fly HEAD / TIP splits and the optimizer clone an
event onto several recordings, and the live flight's own flag is the world object the event
describes. The tombstones are saved in the PARSEK node (`REMOVED_REPLAY_FLAGS`). A cold load takes
the save's copy; every other load keeps memory's and drops the removals after the loaded world's UT
(`LoadStateCategory.RemovedReplayFlags`, the live-only income drop's UT), so a rewind to before the
removal brings the flag back when replay reaches its moment.

**A pick-up on a recorded flight replays (owner ruling 2026-11-04).** A Harmony prefix on stock
`FlagSite.PickUp` notes the flag and the active EVA kerbal for the duration of the call; the flag's
`onVesselWillDestroy` inside it then appends a `FLAG_PICKED_UP` segment event (body, position, name;
`FlagPickUp`) to the recording of that kerbal, foreground or background tree member, besides the
tombstone. The foreground case writes the active tree recording directly when there is one. When replay reaches the event (`GhostPlaybackLogic.ApplyFlagPickUps`, run before the
plants of the same walk so a catch-up walk never plants a flag it would take down), it writes the
same tombstone at the pick-up UT and takes down a standing flag at that spot. A walk that finds the
tombstone already written (the live pick-up itself, an earlier walk, a loop cycle) does nothing. So
after a rewind to before a pick-up and a re-plant elsewhere, the flag stands at its first spot until
the pick-up's moment and at the new spot from the re-plant's moment: one flag, in one place. A
Tracking Station or Space Center removal is not part of any flight: a rewind before it undoes it.

**A flag that is part of a ship stays (owner ruling 2027-01-01).** Stock takes a flag down with its vessel's `Die()`.
A flag that a mod has made a part of a ship has the whole ship as its vessel, so the same prefix refuses `FlagSite.PickUp` when that vessel has more than one part, and one message says why
(`FlagPickUp.RefuseAsPartOfShip`). Nothing is recorded.

**A flag on a ship in space is no flag event.** The event is a fixed spot on the body. A flag that moves over the ground faster
than 1 m/s when it is named (G3 Magnet Boots lets a kerbal plant one on a hull) has none, and is not recorded
(`ParsekFlightSurfaceCapture.HasNoFixedPlace`). Stock plants flags on the ground only.

### 4.14 Held Parts (a part a kerbal is placing)

**The game rule.** While a kerbal on EVA holds a part to place it (a ground experiment dragged out of
the inventory, or a part picked up in EVA construction), the ghost of that kerbal shows the part
where the player saw it, moving with the kerbal and turning as the player turned it, until the kerbal
lets go. A ghost never changes the game: the drawn part is only a mesh, with no collider, no part
and no vessel. Recordings made before this rule show no held part.

**What stock does (decompiled KSP 1.12.5).** The held part is a live `Part` that is not a vessel of
its own, so nothing Parsek already records sees it:

- Inventory placement: `ModuleInventoryPart.CreatePartObject` turns on `KerbalEVA.PartPlacementMode`,
  builds the part from the stored snapshot (with its variant) in the `PLACEMENT` state, makes its
  colliders triggers, parents it to the kerbal's vessel transform and keeps it in
  `ModuleInventoryPart.SelectedPart`. Every frame `Update` turns it with the rotate keys
  (`placementRotateSpeed` 80 deg/s about its local axes) and `SetPositionFromTerrain` puts it
  `spawnDistance` (its largest extent + 0.2 m) in front of the kerbal, dropped onto the terrain. The
  confirm key deletes it and calls `DeployGroundPart` at its last pose (the placed vessel of section
  4.11); Escape, a jump or a switch cancels it. It is drawn opaque (`placementOpacity` is unused) with
  the part highlight.
- EVA construction: `EVAConstructionModeEditor.SelectedPart` is the part taken from an inventory or
  detached from a vessel, following the pointer within construction range until it is attached
  (section 4.12), dropped (`DroppedPart`, section 4.11) or put back. A part taken from an inventory is
  first built where its snapshot says, about 1 km from the kerbal, and moves to him only once the
  pointer is within `GameSettings.EVA_CONSTRUCTION_RANGE` (7 m) of him
  (`UpdatePartPlacementPosition`).

Both belong only to the ACTIVE kerbal, which is the vessel the foreground recorder samples.

**What is recorded.** Two additive `SegmentEventType` members on the kerbal's own recording (no
key, field or layout change, so no format bump: an older build reads the raw number from the binary
sidecar, and its ghosting-trigger and switch-segment gates read an unknown type as a change, the
`CrossBodyTeleport` precedent):

- `HELD_PART_POSE` (11): `part=<name>;src=inventory|construction;pos=x,y,z;rot=x,y,z,w;variant=<name>`.
  The pose is the held part's transform in the kerbal's vessel-transform frame, the frame the ghost
  root reproduces (a trajectory point stores `v.transform.position` and `v.srfRelRotation`). Each
  sample names the part, so any one sample is enough to draw it.
- `HELD_PART_RELEASED` (12): `part=<name>`, when the kerbal lets go (placed, attached, dropped, put
  back or cancelled: what became of the part is recorded by its own sections; this only ends the
  drawing), when the recording stops while a part is held, and when the recording leaves the
  active recorder for the background recorder (a vessel switch or a far watch handover), which
  samples no held part: an open hold would otherwise show the part to the end of the recording.

`FlightRecorder.CheckHeldPart` reads the holder every physics frame from `CheckEvaState`, and the pure
`HeldPartTrack.Decide` writes: a sample at once when a hold starts or the part changes (a release of
the old part first, at the same UT); a sample on a change past 3 cm or 3 degrees once 0.1 s has passed
since the last one; and a sample on any change past 5 mm or 0.5 degrees that has stood 1 s, so the last
pose before a still spell is not lost. A held part that does not move writes one sample. A construction
part farther from the kerbal than the construction range and 1 m is not held yet (`IsWithinReach`): the
hold starts when stock has put it near him.

**What playback does.** `GhostHeldPart.Apply`, from the engine's per-frame part-state pass
(`ApplyPartStateForFrame`, so the flight scene's ghosts, loops, overlap copies, watch and rewatch), reads
the samples once per ghost and evaluates them at the playback UT (`HeldPartTrack.Evaluate`): the last
sample at or before the UT decides; a release, or no sample yet, draws nothing; a pose draws the part,
eased toward the next sample when that one continues the same hold within 0.35 s (otherwise the part
stood still, so the earlier pose holds until the next sample). A pose more than 200 m from its kerbal is
skipped: flights recorded before the reach check above start most construction holds with one. The mesh is built once per hold from
the part prefab and the recorded variant (`GhostVisualBuilder.BuildHeldPartVisual`, the same per-part
clone a ghost vessel's parts get, meshes only) under the ghost's visuals root, so it moves with the
ghost kerbal. It is a pure function of the UT: a loop, a seek, a rewatch or a rebuilt ghost needs no
replay state. A part missing from the install is not drawn (one Verbose line). The Space Center scene's
ghosts and the Tracking Station do not draw held parts (a kerbal-sized prop is not visible there).

**A cut inside a hold.** When the optimizer or the Re-Fly splitter cuts a recording while the kerbal
holds a part (in practice never: placement needs a kerbal standing on the ground, and a kerbal's surface
run is not cut), `RecordingOptimizer.SplitAtUT` re-states the open hold's last sample at the cut on the
second piece (`HeldPartTrack.SeedSecondPieceAtSplit`), so that piece's ghost draws the part from its
first frame. A merge simply keeps both copies.

**An F5 inside a hold.** The save flush moves the recorder's segment events to the tree recording with
the other lists, so an F9 keeps the samples written before the F5. Stock does not save an open
placement, so the resume writes a `HELD_PART_RELEASED` at the resume UT when the last held-part event
is still a pose (`HeldPartTrack.CloseOpenHoldAtResume`).

**Scenarios, step by step.**

1. *Place a seismometer.* Jeb stands on the pad with a seismometer in his inventory and drags it out
   (UT 100.00). Stock builds the preview 1.1 m in front of him on the ground. Next physics tick
   `CheckHeldPart` reads `PartPlacementMode`, `SelectedPart` = `DeployedSeismicSensor`, local pose
   (0, -0.6, 1.1), identity rotation: `Decide` -> Start, `HELD_PART_POSE` at 100.02,
   `Held part: start part='DeployedSeismicSensor' ... src=inventory`. He turns it 90 degrees over
   1.1 s: one sample every ~0.1 s (about 11). He stands still 2 s: nothing (one settle sample if the
   last turn left more than 0.5 degrees). He confirms at 103.40: stock deletes the preview and places
   the part (section 4.11 member, `InventoryPartPlaced` at 103.40); next tick `Decide` -> Release,
   `HELD_PART_RELEASED` at 103.42. Replay: from 100.02 the ghost Jeb has the seismometer in front of
   him, turning with the recorded samples, standing still during the still spell; at 103.40 the
   placed member's ghost appears where the held one was and at 103.42 the held copy is hidden.
2. *Walk with it.* He drags it out, walks 5 m and turns: the part is parented to him, so its pose in
   his frame changes only with the terrain under it (a few cm on the pad); the ghost carries it along
   because it is drawn under the ghost kerbal, which follows his recorded path.
3. *Cancel.* He drags it out and presses Escape: a pose then a release, the ghost holds it for that
   moment and nothing is placed.
4. *Swap parts.* In construction he picks a Z-200 from the inventory, puts it back and picks a
   battery: release of the Z-200 and pose of the battery in one tick, the ghost swaps the mesh.
5. *Attach in construction.* He picks a panel (pose samples as it follows the pointer) and attaches
   it to the rover: the rover member's `InventoryPartPlaced` shows it on the rover ghost (section 4.12)
   and the release hides the held copy one tick later.
6. *Loop and rewatch.* The mission loop replays the tree each cycle: each cycle's ghost Jeb evaluates
   the same samples at its own playback UT, so the held part appears and disappears in every cycle,
   with no state carried between cycles.
7. *Old recording.* A recording made before this rule has no held-part events: `Apply` finds none and
   draws nothing, the kerbal walks with empty hands as before. Nothing is rewritten.
8. *Older build.* A 1.0.4 build loading a recording with these events keeps the raw type number and
   writes it back; it draws nothing for them.

### 4.15 Crew Seats

Who sits in which seat, for the cabin (IVA) view of a watched ship and for nothing else. The view and
its rules are `docs/dev/design-far-watch.md` 7.9.

**Owner rulings, 2026-12-24.** A kerbal who moves inside the ship is "just an internal change, so it
should not push the recordings tip to force the vessel to be a ghost up to that point", like fuel pumped
between two tanks (Section 12.5, "Fuel moved inside the vessel during a trimmed tail"). And: "we need an
alternative recording system for kerbal transfers, which is only used for their positions for IVA and does
not affect anything else; should be a small system."

- **What is kept.** `Recording.CrewSeatings`, one entry per change, in time order. An entry is the whole
  crew from its moment on, not the change: part, seat number and own name of each kerbal (`CrewSeating`,
  `CabinSeat`). An entry with nobody in it is a ship everyone left. A ship that never had a crew has no list.
- **Who writes it.** `CrewSeatingTracker`, ticked beside the science data tracker and outside both
  recorders. It reads the crew of the loaded ships of the flight about once a second, and on the frame after
  stock reports a changed crew (`onVesselCrewWasModified`: a move in the ship, an EVA, a boarding). The first
  entry is the start layout; a recording made by a split, a dock or a switch gets its own the same way.
  Kerbals on EVA and in outside seats are parts of their own and are left out. A stand-in is
  kept by his own name beside that of the kerbal he stands in for, because both can be aboard. The ship
  snapshots write him under that kerbal's name and keep the pair, but not which seat is whose.
- **Seat numbers.** Stock's `ProtoCrewMember.seatIdx`, which it saves with the kerbal and not with the ship,
  so no snapshot has it. Stock gives the number out a moment after a move and takes it back while it rebuilds
  the interiors: a missing number is no change, and the number completes the entry when it comes.
- **Nothing else reads it.** Not the idle-visit check (Section 5.4), the tail trim's last activity, the ghost
  chain, the spawn at the end or the ledger; a source gate in `CrewSeatingTests` names the files that may.
  A visit on which a kerbal only changed seats is dropped as idle, and the ship is no ghost for longer. When
  something else keeps the visit, the ship appears at its end with the kerbals where the player left them,
  since that comes from the end snapshot.
- **Cuts and joins.** A split gives the later piece the layout in force at the cut as its first entry, and a
  join drops that repeated entry. The quickload trim and the tail trim drop the entries after the new end.
- **Saved** as an optional `CREW_SEATS` node of the recording's metadata, one `LAYOUT` per entry with `ut` and
  `seat = part,seat,kerbal` lines (`CrewSeatingCodec`), where a stand-in's line names his kerbal as the snapshots
  do. `standIns = <count>` says that the layout names them, one `standIn = <seat line>,<own name>` each (from 0).
  Additive, no format bump. A layout this build cannot
  read is held and written back. At most 1000 entries a recording.
- **Older flights** have no list: the cabin view seats the crew of the ship snapshot in stock's order. A list
  from before stand-ins were named gets their own names from the pairs in the snapshots when it is read
  (`CrewOwnNames`, nothing is written back). With a kerbal and his stand-in both aboard, which of their two seats is
  whose is not known there: the stand-in gets the first.
- **Log** (tag `CrewSeats`): `Crew seats recorded:` and `Crew seats completed: rec= vessel= ut= layouts= crew=
  [<kerbal> part= seat= for='<kerbal he stands in for>'; ...]`.

### 4.16 Kerbals Move in a Replay

A replayed kerbal walks, runs, jumps, climbs, swims, floats, plants a flag, falls over, sits, welds, takes a
rock sample and does the EVA experiments with KSP's own animations and tools.

**Owner ruling, 2026-12-28:** "build all kerbal animations kits and use them as well as you can, so the kerbals
don't look just like T pose meshes everywhere, but have some animations for experiments, walking, running,
jumping, ladders, planting flags etc. and also other cases i might have missed".

**For the player.** What the kerbal did is what the replay shows, wherever a replay is drawn in 3D: the flight
scene, a watch, a Mission Rewatch, a loop and the Space Center. Flights recorded before 1.0.7 are not changed;
their kerbals move too, by a movement worked out while they play.

- **What is recorded.** One part event at each change, `EvaMotionChanged`, nothing in between: `value` is the
  `EvaMotion` (`EvaMotion.cs`; the numbers are saved and only ever added to), `moduleIndex` how long he had
  already been at it, in hundredths of a second (0 at a change the recorder saw; more on the first event of a
  recording and on the one an optimizer cut repeats, so a flag half planted is not planted twice). The motion
  is read from the state of stock's `KerbalEVA` state machine and, where the state says too little, from the
  same readings stock picks its clip by (`EvaMotionRules`). Short stops, turns, hops and leans are kept only
  once they last 0.15 s. Both recorders share `EvaMotionPoll`; a kerbal on rails records none. Additive, no
  format bump: a build without a motion's number goes on with the motion before it.
- **The event is for the eyes only.** It never keeps an idle visit, never moves the tail trim's last activity,
  does not make a ship a ghost and has no row in the Log. The trim's list of such events carries no version
  (14.1); adding this one re-organizes no older row, because no older row holds the event.
- **What the ghost plays.** `KerbalMotionTimeline` turns the events into stretches, `KerbalMotionClips` names
  stock's clip for each with stock's fades, starts and speeds, and `KerbalPoseResolver` gives the clips, times and
  weights of one moment: a pure function of the time, so a loop, a jump and a rewound watch show the same pose.
  Walking blends into the low gravity skip by the body's gravity as stock does it; the arms take the jetpack's
  controls while it is out.
- **How.** The kerbal's ghost part carries a Unity `Animation` with his own suit's clips on the copied bones
  (`GhostKerbalRig`). It never runs by itself: `GhostKerbalAnimator` samples one pose for each drawn frame. Helmet
  lamp, packs, folded parachute, jetpack flames and flag patch follow their bones as stock's `TrackRigObject` moves them, one that follows
  another piece after that piece. When other clips come in, every bone first goes back to the model's own pose, because a clip
  leaves the bones it does not know where they are. Beyond 1000 m, where he is a pixel
  or two high, he keeps his last pose.
- **Tools.** `GhostKerbalProps` copies the meshes, never the scripts or colliders, of stock's golf club and
  ball, frozen banana, wingnut, rock hammer and welding gun, the first time each is needed. What stock hands to the physics
  (the ball in flight, the banana's pieces) follows a fixed path, the same in every replay.
- **The flag he plants.** Stock puts the flag there as he begins and asks for its name when it stands; the replay plants
  the real one at that later moment. From his first move until then `GhostKerbalFlag` draws it, unfolding with stock's
  clip, on the recorded spot, unless a flag of an earlier pass stands there or the player took it away.
- **The helmet lamp.** The replayed lamp goes on and off when it did, its flares with it, and lights what stands in front of
  him with the suit's own light (stock: `KerbalEVA.headLamp`, on while `lampOn`). Each change is a `LightOn` / `LightOff` of
  the kerbal's part (`PartStatePoller.PollKerbalLamp`, both recorders, also in a command seat). An older recording has only
  the state its snapshot was saved with (`lampOn`): the lamp stays as it was when the recording began, on or off, the rule
  for every part state without events. Every light draws its surroundings again, so beyond the same 1000 m the lamp keeps
  its flares and casts no light (`GhostPlaybackLogic.KerbalLampLights`).
- **The helmet.** A kerbal who takes off his helmet, or the neck ring too, has it off on the replay from that moment, and
  puts it on again when he did. Each change is one `KerbalHelmetSet` event of his part (`KerbalHelmet`: 0 none, 1 the ring
  only, 3 the helmet on, which stock never shows without the ring), read by both recorders from stock's saved switches
  `isHelmetEnabled` and `isNeckRingEnabled`, not from the meshes, which a mod may hide for a view from his eyes. The look at
  the start comes from the snapshot, so an older recording keeps it to the end. The lamp and its flares sit on the helmet and
  go with it. Like the lamp's, the event is for the eyes only.
- **On a ship's hull (the mod G3 Magnet Boots).** He stands, walks, plays golf, welds and jumps there as on the ground. The
  mod adds three states to `KerbalEVA` that play stock's own clips, and `EvaMotionRules` names their motions like stock's. A
  kerbal on a hull is not landed, so the recorder keeps whether he went into a stock construction state from there
  (`EvaMotionRules.IsOnHull`): then he welds on his feet and not afloat. Lane EVA-33.
- **Older flights.** `KerbalMotionInference` works the motions out from speed, height above the ground, flags,
  experiments, parachute and falls. Such a recording holds no trace of a ladder: holding still or creeping up or
  down in the air without a jetpack is read as one. Only a kerbal alone in his recording gets this; one who is a
  part of a ship sits. Nothing is written to the recording.
- **Not shown.** A falling kerbal goes limp in the floating pose and tumbles with his recorded path (stock leaves
  his limbs to the physics); faces, sounds, the welding flame and a wingnut that spins on after he let go are not
  replayed.
- **Log** (tag `GhostKerbal`): `Kerbal rig built:`, `Kerbal prop built:`, `Kerbal motions: rec= pid= source=recorded|worked-out
  spans=` and `Kerbal motion shown: rec= pid= motion= ut= clips= source=`; the recorder writes `Part event:
  EvaMotionChanged '<part>' pid= motion= ut= elapsed= state=` and `Part event: KerbalHelmetSet '<part>' pid= helmet= ring= ut=`,
  and the ghost `Kerbal helmet shown: pid= helmet= ring= atStart=`. In-game category `KerbalMotions`, lane EVA-27.

### 4.17 Lines and Cables in a Replay

The safety line of a kerbal and the cable between two ships, of the mod KSP Tethers, hang in a replay where
they hung in the flight. So do the pipes, winch cables and hoses of KAS.

**Owner ruling, 2026-12-28:** "can we support this visually?", and on the card "The same, plus KAS pipes and
cables".

**For the player.** A replayed kerbal is on the line he was on, and a replayed cable joins the two ships it
joined: straight when taut, hanging to the ground under gravity, floating in a loose bow in space, in the look and
thickness picked in the mod now. A KAS pipe slides and turns to reach the other ship, and a winch cable or hose runs
straight to its connector, also when a kerbal carries that. It shows in the flight scene, a watch, a Mission Rewatch and a loop. It is a
picture: it pulls nothing and nothing can be clipped to it. Flights recorded before 1.0.7 have none.

- **What is recorded.** Two additive `SegmentEventType` members, no format bump: `CableHeld` (13) when a cable
  is clipped on, when its length has changed by 0.5 m or 8% (whichever is more, at most every 0.5 s), when it
  goes between hanging and floating (at most every 3 s) and when its far end changes ship; `CableReleased` (14) when
  it is gone. Each `CableHeld` names all that is drawn: the mod, line or cable, the length, both ends (part id with
  the clip point and its direction, or the kerbal's backpack) and the ship at the far end with its launch
  guid (`CableTrack.Format`). A KAS link also names the part and renderer that draw it (`look=`, with `from=far` when
  that part is the far end); its `len` is the joint's limit, so a winch that runs writes nothing. `new=1` marks one that was clipped on now.
- **Who writes it.** One recording per cable: that of the mod's own first end (the kerbal of a line, the winch or pipe part of a KAS link), else, when that ship
  is not recorded, the other end's (`CableRecorder`, one per recorder). A recording says at its start
  what hangs already, and an optimizer cut says it again at the start of the later piece (`CableTrack.SeedSecondPieceAtSplit`).
  `LiveCables` reads both mods by reflection every 0.1 s (`KspTethersRead`, `KasRead`), only cables that hold; without
  the mods it costs one check.
- **After a load** the mod finds its cables again some frames later. One that is not back after 5 s is released.
- **Clipping on and letting go is an act** of the player and keeps a visit; a cable that only paid out, or is said
  again, is not (`CableTrack.IsRestatement`), so an idle visit on a line stays idle.
- **Finding the far end** (`GhostCables.FarEndRank`): among the ghosts in play at the same moment (1 s) and of the same ship
  number of a looped flight (`ShipRowId.ShipOf`), the ship of the recorded launch (the near ship
  itself, when the cable was strung between two of its own parts), else another ship of the same flight that has
  the part; then among the loaded real ships by launch guid and part id (`SpawnIdentityMap` for one Parsek put
  back); last the near ship when its launch guid is another one. With none there, nothing is drawn.
- **Drawing.** Once a frame, after every ghost has its final place (`ParsekFlight.OnCameraPreCull`). The curve
  is a pure function of the two ends, the length and the time (`CableShape`), so a loop, a jump and a rewound
  watch show the same one; on the ground it lies on the terrain (12 rays down along it). `KspTethersLook` takes
  material and thickness from the mod, plain white when the mod is gone. Nothing farther than 600 m from the flight camera is drawn.
- **Drawing a KAS link** (`KasLinkVisual`): from the prefab of the part it comes from, with the poses KAS gives it. That
  part's parked pipe or connector is hidden on the ghost meanwhile, never on a real ship.
- **Not shown.** A KAS connector that swings loose from its winch or lies on the ground. The real rope goes round a hull it touches, the replayed one through it. A released line is gone at once
  and does not reel in. The Space Center view draws none, and neither does the map, as in the mod.
- **A kerbal Parsek puts back** at the end of his recording hangs on his KSP Tethers line again, clipped to the part
  it held or the one that part became (`KspTethersSpawn`); when that part is not in the world the line is let go.
  A cable between two ships does not come back with them.
- **Log:** `[Recorder]` / `[BgRecorder] Cable: CableHeld|CableReleased ship= pid= ut= <details>`; `[GhostCables]
  Cable drawn: rec= cycle= ut= kind= length= apart= hangs= far=replay:<recording>|ship:<pid>` once per cable and ghost, and
  `Cable not drawn:` when no far end is in play. For a KAS link `kind=` is its
  `look`. In-game categories `GhostCables`, lane PP-117, and `GhostKasLinks`, lane PP-118.

### 4.17 Paint Changed in Flight

**Owner decision, 2026-12-28:** "Yes, plus paint changed in flight" (Textures Unlimited).

**For the player.** A replay shows each part in the paint it had at that moment of the flight: before the
repaint the old one, after it the new one, on a loop, a jump back and a rewind too. This holds for flights
recorded from 1.0.7 on; an older one shows the paint saved with it.

- **What is recorded.** One part event `PartRepainted` for each finished repaint of a part, dated at its last
  change. A repaint is finished when nothing changed for one second, so dragging a colour slider gives one
  event, and painting back within that second none. No event when nothing changed. Both recorders share
  `PartPaintPoll`; a ship without a paint module costs one null check a frame.
- **What the event holds.** `partName` holds the paint as text (`PartPaint`), not the part's name: which mod's
  paint it is, and the values that mod saves on the part's modules (`TexturesUnlimited|KSPTextureSwitch 0
  currentTextureSet=...|KSPTextureSwitch 0 persistentData=...`). Another mod's paint is one more row in
  `PartPaint.Rows`. Additive, no format bump: a build that does not know the event leaves it out.
- **No event at the start.** The start snapshot holds the paint. A recorder that starts later in a recording
  compares the part with what the recording shows (its last repaint, else the snapshot) and writes the
  difference, so a repaint made on rails or before a switch is not lost, only dated at the first look.
- **What the ghost does** (`GhostRepaint.cs`). The part's meshes are built once more from its snapshot with the
  paint of the event written in, through the same rules as the ghost itself, only for their materials. A mesh
  with a shared material takes the new one; one with a copy of its own (glow, lamp, flag) keeps it and takes
  over only what the paint changed on it. Each look is made once per ghost.
- **The event is for the eyes only.** It does not make a ship a ghost and has no row in the Log. It does keep a
  visit to a ship: the player changed something. A cut of a recording repeats the last paint at its start.
- **Not shown.** A stock variant picked in flight that shows other meshes (only its materials follow); a shroud
  drawn on another part's ghost.
- **Log:** the recorder writes `Part event: PartRepainted '<part>' pid= ut= paint=`, the ghost `GhostPaint
  repainted part= pid= meshes= ownMaterials= paint=`, or `GhostPaint not repainted part=` with the reason.
  In-game categories `RepaintGhost` and `RepaintRecording`, lane PP-158.

---

### 4.18 A Deploy Limit Moved in Flight

**For the player.** When you move the Deploy Limit slider of a cargo bay, or of a mod's leg or arm, during a flight,
the replay moves the doors at the same moment. This holds for flights recorded from 1.0.7 on; an older one keeps the
limit the ship was saved with. (Todo DEPLOY-SLIDER-MOVED-IN-FLIGHT, 2026-12-30.)

- **Stock.** A new limit puts the clip at the new stop at once, from any state, shut too, with no motion
  (`ModuleAnimateGeneric.FixedUpdate`, state `CLAMPED`, decompiled 1.12.5). So the slider alone can open or shut a bay.
- **What is recorded.** One part event `DeployLimitSet` for each finished move, dated at its last change. A move is
  finished when the slider stood still for 0.5 s and the clip is at its stop, so dragging gives one event. `value` is the
  clip time it rests at. No event when nothing moved. Both recorders share `DeployLimitPoll`; a ship without such a
  slider costs one null check a frame.
- **Beside opened and closed.** While the slider moves, the bay's own opened and closed events are held; the one the move
  caused stands right after the level at the same UT, so the replay plays no motion for it.
- **Not recorded.** A clip outside a cargo bay with `revClampSpeed`. A limit of about 2% or less reads neither open nor shut.

### 4.19 Drain Valves

**For the player.** Fuel, oxidizer, monopropellant, xenon or ore let out through an FTE-1 drain valve is something you
did to the ship. A visit in which you only drained a tank is kept, so a later rewind leaves the tank empty. The ship
becomes real where the draining ended, not earlier. The replay shows what comes out of the valve, stronger with the
drain rate. This holds for flights recorded from 1.0.7 on. (Todo DRAINED-FUEL-BACK-AFTER-A-REWIND and
DRAIN-VALVE-VENTS-NOTHING-ON-A-REPLAY, owner 2027-01-01.)

- **Stock** (`ModuleResourceDrain`, decompiled 1.12.5). An open valve takes `drainRate` percent (1 to 20) of the tank for
  each second, while its part is loaded, in time warp too. It shuts itself when all it was set to let out is gone. Stock
  plays one of two FX groups of the part, `gasDraining` or `particlesDraining` (ore), at power `drainRate * 0.05`. The
  part has no moving piece and no sound.
- **What is recorded.** `DrainValveOpened` when it opens, and again when the rate or what it drains was set while it is
  open (finished after 0.5 s without a change). `DrainValveClosed` when it shuts. Both recorders share `DrainValvePoll`; a
  ship without a valve costs one null check a frame. Opening a valve on an empty tank is no event.
- **Who did it is the value.** Opened: the rate, below zero when nobody touched the valve (found open when the recorder
  started, or one of two resources ran out). Closed: 0 by the player, -1 by itself on an empty tank, -2 because the
  recorder stopped watching. Only what the player did keeps a visit (Section 5.4) or a flight on the pad.
- **An ending.** A recorder that stops with the valve open writes the closed at that moment, as it does for an engine. So
  the ending is quiet, and may be cut, only after the draining (Section 14.1). The next recorder states the valve open.
- **Time warp.** Nothing polls on rails. A valve found shut on an empty tank afterwards is dated from the amount and the
  rate last seen.
- **On the ghost.** The two plumes are copies of the part's own effects, kept beside the thrusters' (`RcsGhostInfo`), so
  time warp, hiding, loops and a part that breaks off treat them alike. A cut repeats an open valve at its start.
- **In the Log.** "Valve opened" and "Valve closed", for what happened to the valve, not for a recorder's start or stop.
- **A valve used before the recording starts.** A parked ship no saved flight owns, and any ship while a crashed flight
  waits, starts its recording at its first change (Section 5.4). The watch before it reads the valves too, and hands what
  the player did over as events of the start (`DrainValvePoll.Acts`), also when the tank is empty by then. So a visit in
  which the valve is the first and only thing used is kept. While a crashed flight waits, a valve the player opened is a
  first change even when it has shut itself again before the watch compares.
- **Known limits.** A valve opened in the first second of a scene that opens on a saved ship reads as found open. A ship
  in the background that goes on rails near you drains on for a while without an event.
- **Log:** `Part event: DrainValveOpened '<part>' pid= ut= rate= plume= by=player|found-open` and
  `DrainValveClosed ... by=player|empty|recorder-stop`; `Drain valve used before the recording started:`; the ghost `[GhostPartEvents] apply family=DrainValveOpened
  surface=drain-valve`.

## 5. Multi-Vessel Recording Sessions

### 5.1 The Problem

KSP gameplay frequently involves multiple vessels that are simultaneously relevant: rendezvous, base construction, orbital assembly. The player switches control between vessels, and the recording must capture all of them at appropriate fidelity so that playback looks correct regardless of camera position.

### 5.2 Recording Session

A recording session is scoped to a single RecordingTree. During a session, the recorder maintains:

1. **The focus track**: Full recording (source=Active) of whichever vessel the player is currently controlling.
2. **Background physics tracks**: Reduced-rate trajectory sampling (source=Background) + all discrete part events for the other loaded vessels of the same tree (Section 12.2: no other vessel is recorded). Sample rate varies by proximity: <200m: 5Hz, 200m-1km: 2Hz, 1km and beyond: 0.5Hz, until the vessel goes on rails (section 7.2).
3. **Orbital checkpoints**: Keplerian element snapshots (source=Checkpoint) captured automatically at on-rails transitions, time warp boundaries, and scene changes.

### 5.3 Data Model

The recording session uses the data structures defined in Section 4.3. In summary: the RecordingTree holds a dictionary of Recordings (one per vessel), connected by BranchPoints. Each Recording's TrackSections list contains typed trajectory chunks tagged with a source (Active, Background, or Checkpoint) for diagnostics. The merge algorithm (Section 9) produces a single merged Recording per vessel with non-overlapping TrackSections selected by highest-fidelity-wins.

### 5.4 Focus Switching

When the player switches focus from vessel A to vessel B:

1. Vessel A's active recording transitions to background (or orbital checkpoint if going on rails).
2. Vessel B's background recording transitions to active, at the moment the table below gives.
3. The tree's ActiveRecordingId changes.

The focus history is implicit in the sequence of ActiveRecordingId changes — no explicit focus log is stored.

The decision is `FlightRecorder.DecideOnVesselSwitch` (`TransitionToBackground` / `PromoteFromBackground`). It has no stop outcome: a focus change never ends the tree's recording session.

**When recording starts after a switch.** This table is the one list of cases; the bullets below, the user guide ("Vessel change") and the code comments follow it. The columns:

- **Click:** Tracking Station Fly, a Space Center marker's Fly and an alarm's Jump from either scene; in flight, Map view Switch-To and an alarm's Jump onto a loaded ship (one near enough to be in the physics range). The switch buttons of Kerbal Engineer, Kerbal Alarm Clock and Haystack and the debug console's `/switch` count like the alarm's Jump. A `[` / `]` press that first has to merge or drop the flight being left (Cases A and C under Pre-switch decision) counts as a click.
- **No click:** `[` / `]` otherwise, a switch stock makes itself, a save or quickload that opens on the ship, and an in-flight Switch-To or Jump onto an unloaded ship. That last one reloads the flight scene and deliberately arms no intent (`ShouldArmIntentForSwitchTarget`).
- **On the surface** is PRELAUNCH, LANDED or SPLASHED; everything else, a ship coasting on rails included, is not.

| # | The ship you switch to | Click, not on the surface | Click, on the surface | No click |
|---|---|---|---|---|
| 1 | A ship of a saved flight, at the end of its recordings, with nothing else being recorded | At once | Within about a second, with no change needed | Within about a second, with no change needed, on the surface or not |
| 2 | A ship of another saved flight, while a flight is being recorded | The flight you leave is merged or dropped first, then row 1 | Same | Same. If the flight you leave could not be settled first (another merge dialog is open, a switch stock makes itself), nothing starts under it |
| 3 | A ship the recorded flight already follows in the background | At once, as a new segment | At the first change | At the first change. An unloaded one: the recorded flight is merged or dropped first, then row 1 or row 4 |
| 4 | A ship no saved flight owns | At once | At the first change | At the first change |
| 5 | A ship (not a kerbal) no saved flight owns, on the pad when the scene opens; any fresh rollout until its flight is saved (from then on row 1, in the scene it was launched in too) | - | At launch or the first stage | At launch or the first stage |
| 6 | A kerbal on EVA that no flight follows | At once | At the first change | At the first change. A kerbal who just stepped out is recorded at once by the EVA itself |
| 7 | A ship whose saved recording runs past the current time (a revert or a load put the ship back before its recorded end) | At once, as a new mission | Never continues the saved recording in this scene. After an in-flight switch the first change starts a new mission; when the scene opened on it, launch or the first stage does | Same as on the surface |
| 8 | A ship a base just built (Konstruction, a survey site of Extraplanetary Launchpads; section 4.12) | At once | Normally the build itself started it | At once, wherever it stands |
| 9 | Any ship, while the flight you just flew waits undecided because every ship of it was destroyed (game rule 11) | The crashed flight is saved first, then row 1 or row 4 | Same | At the first change, on the surface or not, a ship of row 1 included: the crashed flight is saved first, then the ship goes on in its own mission or starts one |

- **Which code decides.** "At once" is the click's own segment (`TryConsumeStockActionIntent`). "Within about a second" is the committed-tree restore (`TryRestoreCommittedTreeForSpawnedActiveVessel`), run at flight ready and then once a second of real time while no flight, recorder or pending tree is live (a crashed flight that waits is a pending tree: row 9). A vessel change makes it due at once, so an undock right after a `[` or `]` is recorded (`ParsekFlightSwitchContinuation.NoteVesselChange`). It asks only whether the ship is the end of a committed recording: it reads no situation, no movement and no change, so a parked, floating or coasting ship starts the same way. "At the first change" is the post-switch watcher (`ParsekFlightPostSwitchAutoRecord`). "Launch or the first stage" is `EvaluateAutoRecordLaunchDecision` / `EvaluateAutoRecordStagingDecision`, which also start a landed ship that leaves the ground after 5 s at rest. A click whose intent is refused as stale is treated as no click. The restore stands back for a fresh rollout, because a craft launched again carries the ids of its last flight; a switch back to it once a committed recording made in this scene's launch ends it lifts that (`NoteSwitchBackToFreshRollout`, todo MINER-ROUTE-NOT-OFFERED).
- **A parked ship of a saved flight does not wait for a change** (owner ruling 2026-12-24): the start of a change is never missed, and an idle visit is dropped anyway. A parked ship no saved flight owns does wait. The one exception is row 9, where a start would have to decide the crashed flight.
- **A coasting ship.** Coasting never counts as a change, so a coasting ship no saved flight owns, reached without a click, stays unrecorded until the player does something. A click (row 4) and a saved flight (row 1) start its recording without any change; that is the takeover itself, not a change the watcher saw.
- **On rails and in time warp.** A ship outside the loaded range is always reached through a scene load, which brings it in at 1x. The click and the restore do not wait for the ship to come off rails: a recording that starts on rails takes one boundary point and, off the surface and above the atmosphere, the orbit. The watcher does wait: while the ship is on rails or any warp runs it looks at nothing, and it compares with its baseline afterwards, all of it at once: what the player did under physics warp still counts. Only an orbit that docking magnets moved under the warp is taken again.
- **What a first change is.** An engine or RCS firing, a rotation the player commands (3 degrees, held 0.2 s), crew, resources other than electric charge and intake air, stored parts, a deployable, gear, bay, ladder or fairing changing state, a separation, a dock (the recording starts just before the two ships become one, so it names both), movement on the surface (0.5 m or 0.5 m/s), or an orbit change. On the surface the comparison starts 5 s after the baseline, so settling does not count; a separation counts at once. A time jump is not a change either: after one the watcher takes attitude, orbit and, off the surface, place again, and on the surface it waits the 5 s from there (`StepClockJump`). A ship on the surface keeps the place it had, so a drive made under warp just before the jump still counts. After a jump SAS may steady a ship off the surface with RCS; until the player steers, that firing, its propellant and the orbit it moves are no change either, except for row 3 and for a kerbal (`StepJumpSteadying`, todo WARP-STARTS-A-RECORDING-WITH-RCS-ON). The same holds for 5 s after a load and after the end of a time warp, which set the ship down in physics the same way, and while a docking port of the ship pulls it toward another (todo MAGNET-PULL-KEEPS-A-VISIT): a pull with nobody steering is no change, the dock it ends in is one. For row 3 a rotation or an SOI change counts even when nobody commanded it, because the ship is already part of the recording.
- **What a first change is while a crashed flight waits** (game rule 11). That change saves the crashed flight and takes Revert away, so only what the player does counts, and the watcher (`WaitingFlightShipActs`) asks for a fact that no running part, mod, crash debris or drag makes. *Resources:* the amounts never count, whatever moves them (fuel cell, drill, ISRU, life support, boiloff); what counts is a converter or drill switched by hand (one that stopped by itself is not), a drain valve opened, an engine lit or shut down, and a transfer in the part window, which starts the recording although the ship's total stays the same. *Motion* (engine, RCS, movement on the surface, orbit) counts from the first use of a control: stick, translation, wheels, throttle, brakes, or an engine the player lit; place and orbit are measured from there. So a rover that creeps, a shove by debris, SAS answering it and an orbit that drag lowers do not count; a kerbal counts when he moves, unless he was knocked over. *Parts:* one that breaks off or whose neighbour explodes is no separation (a decoupler or an undock is), the ship is taken anew as it is without them, and a panel or antenna that breaks is nobody's doing. *Crew:* a kerbal who comes aboard or leaves alive counts, one who dies does not. A landed ship that is thrown off the ground starts nothing by itself either (`LeavesLaunchToTheWatch`). Everything else is as above. What the ship did on its own is not counted afterwards: its resources and crew are followed. Limits: an autopilot mod that steers, and a mod workshop that puts a finished part into storage, count as the player; robotics alone is no change, as everywhere.
- **Where the recording goes.** Row 1 continues the ship's own mission: normally in a new segment under its last recording, or in that recording itself when it ended at most 10 s ago, holds the ship's parts and follows split rules version 4 (Four branches below). When several saved missions recorded the ship (a tanker docked at a station is one ship, in the station's mission and in the tanker's), the mission whose recording of it ends latest goes on, whichever was saved first, except that a mission whose own ship still stands docked there goes on before one that only docked to the two later and left again (a crew ship's visit: the tanker's undock and flight home stay in the tanker's mission; `RouteSplitStay.OwnsTheDockedPair`); a recording that a Re-Fly replaced or a rewind took off the timeline gives way to one that counts, a forecast is no recorded time, one past the clock is row 7, and of two that end together the mission saved later goes on (`IsLaterMissionOfVessel`, todo DOCKED-PAIR-GOES-ON-IN-THE-WRONG-MISSION). The click, the restore and the check "is this a ship of another saved flight" ask the same question. Row 3 continues the ship's recording in the flight, which kept recording it in the background the whole time, so waiting for a change loses nothing. That holds for what the ship or kerbal earns too: a first, science or a contract won during the wait belongs to that recording and reaches the ledger when the flight is saved (`GameStateRecorder.ResolveWaitingFlownRecordingTag`, todo AWARD-RIGHT-AFTER-AN-EVA-FILED-UNDER-NO-FLIGHT; what no flight causes stays under none, game actions design 3.14). Rows 4 to 8 start a new recording, in the live flight if there is one, else as a new mission.
- **If nothing changes.** A start in row 1 or a click's segment that did nothing is dropped when you leave the ship (No-op auto-discard below), and the ship keeps the history it had. When in doubt it is kept.
- **Never:** a ghost, the far-watch camera drone, and anything while the game is paused. A Re-Fly starts its own recording.

**Switch-To and Fly continuation segments.** Taking a vessel over through a stock button (Tracking Station Fly, the Space Center vessel marker's Fly, Map view Switch-To onto a loaded vessel) starts a recording segment for it at once when the vessel is not on the surface. The trigger is a positive intent armed by the click, never an inference from a focus change. Plan of record: `docs/dev/done/plans/segment-scoped-switch-fly-autorecord.md`.

- **Arming.** `StockActionIntentMarker` is armed only by confirmed stock-UI click handlers: `SwitchIntentTrackingStationFlyPatch` (`Patches/GhostTrackingStationPatch.cs`), `Patches/KscVesselMarkerFlyPatch.cs` (`KSCVesselMarkers.FlyVessel`) and `Patches/MapFocusObjectOnSelectPatch.cs` (`MapContextMenuOptions.FocusObject.OnSelect`; the Postfix refunds the marker when stock's `SetActiveVessel` returns early). The marker carries the target pid, the capture UT, a wall-clock TTL (2 s from the click for Switch-To, 10 s from the new flight's `onFlightReady` for the two Fly buttons) and `ParsekProcess.ProcessSessionId`. `ParsekScenario` saves it, so a Fly marker survives the scene load, and `StockActionIntentLoadTie` ties it to the one FLIGHT load its click started, however long that load takes; on load the pure `EvaluateStaleness` clears a marker from another process, outside its own load, past its TTL, or from before a UT regression (a quickload).
- **Consuming.** `ParsekFlight.TryConsumeStockActionIntent` runs from `OnVesselSwitchComplete` (Switch-To) and `OnFlightReady` (Fly). The pure `StockActionIntentConsumeDecision.Evaluate` (`SwitchSegmentConsume.cs`) re-applies the staleness checks and also refuses a marker for a different vessel, a duplicate of the armed session's target, or one raised during missed-switch recovery; every refusal clears the marker and logs its reason. A target on the surface (PRELAUNCH, LANDED, SPLASHED) gets no segment from the click itself. For a vessel of a committed tree the restore described next starts recording within about a second (row 1 of the table); any other is left to the ordinary launch trigger and to the post-switch watcher below, which wait for a launch or a first change.
- **Four branches**, tried in order. (1) **Committed-tree clone:** the vessel is the spawned end of a committed tree; a copy-on-write clone of that tree becomes the live tree (`TryRestoreCommittedTreeForSpawnedActiveVessel`) and the segment attaches under it, so the committed original is untouched until the player merges. While such a copy exists (the live tree, the pending or saved-pending tree a quicksave carries across a restart, or the armed restore attempt), the committed-list optimizer leaves that committed tree whole, and the commit of the copy keeps the new leg even when the committed side holds ids the copy lacks: a split piece the live recording covers is folded back into it, any other committed-only recording stays (owner RULE 3 "my live flight wins", `TreeCommitService.LiveFlownCopy.cs`; todo LIVE-FLOWN-TREE-RECUT-DROPS-NEW-LEG). The same restore also runs with no click (an on-surface target the consume leaves to the trigger, a flight load focused on the vessel, the 1 Hz retry); there it records into the matched recording only when that recording's snapshot (ghost, else vessel) holds every live part persistentId (`ResumedSpawnPartCoverage`). A Parsek spawn regenerates them, so a spawned vessel continues in a new segment under the recording instead (entry reason `ResumedSpawnedVessel`, a session with an empty intent id); its part events then resolve against the segment's own start snapshot, and a stock click consumed for the same vessel afterwards adopts that segment rather than adding a second. The same new segment is taken when the clock is more than `ParsekFlight.ResumeInPlaceMaxGapSeconds` (10 s) past the matched recording's end (`IsResumeAcrossRecordingGap`; todo COMMITTED-RESTORE-RESUMES-ACROSS-GAP): the vessel coasted unrecorded since, and a resume in place would put its next sample after the gap, which playback interpolates straight across; an in-flight commit's own resume is within a frame of the end. It is also taken when the matched recording was committed under split rules 1 to 3, or under a newer build's, so a committed row is never recorded into again (`ResumeInPlaceWouldRewriteCommittedRow`, Section 14.1; a version-4 row resumes in place and its commit appends). When the consume's own restore binds a recorder to the parent across such a gap, the segment's bind drops it instead of flushing it into the parent (`recorder-prior-dropped-across-gap`). (2) **Background-member continuation:** the live tree tracks the vessel in its `BackgroundMap`; the segment continues that member. (3) **Ended-recording takeover:** the live tree holds the vessel's ended recording with a predicted ending; the prediction is dropped and the segment attaches under it (owner ruling Q1b). (4) **Standalone:** otherwise the segment has no parent: the root of a new tree, or a parentless recording in the live tree when one exists.
- **Building.** `SwitchSegmentBuilder` is the pure tree mutation. `ResolveSwitchContinuationParent` walks read-only from the vessel's recordings forward to terminal leaves carrying the same pid; `CreateSwitchContinuationSegment` creates the recording, stamps `Recording.SwitchSegmentSessionId`, attaches it under the chosen leaf with a `VesselSwitchContinuation` branch point (none when standalone) and makes it the tree's active recording. The live wrapper flushes the parent's background track before and removes the vessel from the background map after.
- **Session.** A started segment arms a `SwitchSegmentSession` (session id, tree, parent and segment recording ids, source and focused pids, switch UT, entry reason). It is owned by `ParsekScenario` and saved with the game, so the scoped Discard below stays correct across a save and reload. A successful merge clears it.
- **Scoped Discard.** With a session armed, Discard at the merge dialog removes only the segment: `SwitchSegmentAttempts.TryDiscardActiveSwitchSegmentAttempt` deletes the segment recording and its whole topological subtree (debris, EVA and dock children made during the segment), their branch points, game-state events and sidecars, and the session marker; every committed recording is kept. Only the branch points made since the switch that name a recording it removes go (`NarrowSessionBranchPointsToDiscardedRecordings`): a separation another ship of the flight had while the segment was open keeps its branch point, links and rewind point. A branch point joining the segment and another ship (that ship docking to the segment's vessel) names a removed recording and goes; the other ship's link to it falls back to the breakup it kept flying past, or none, and it keeps its own ending. A segment in a committed-tree clone drops the clone; a segment in a pending tree prunes the tree in place. Without a session, Discard falls back to the whole pending tree (`MergeDialog.MergeDiscardRanToCompletion`).
- **No-op auto-discard.** A resumed segment that changed nothing is dropped rather than prolonging the ghost state. A kerbal who only moved inside the ship and fuel pumped between its tanks change nothing in this sense (owner ruling 2026-12-24; crew seats are Section 4.15). `SwitchSegmentNoOpClassifier.IsNoOpSegment` keeps a segment that has descendants, a destroyed vessel, a meaningful part event (structural, deploy, parachute, servo / hinge / piston / rotor motion, inventory, dock, a drain valve the player opened, set or shut, or engine / RCS at positive throttle; shutdown and zero-throttle seeds are inert here, deliberately unlike `RecordingOptimizer.IsInertPartEventForTailTrim`), a segment event other than a time jump, a flag plant, a dock target, a kerbal a crew mod took out of the ship (`Recording.CrewTakenOutAlive`: only this visit says he left), a science lab payout filed under it (`GameStateStore.CountLabPayouts`; the payout is banked at once and a rewind gives the lab its data back, so a dropped visit would let the same data pay twice), science data that came aboard or left (`Recording.ScienceDataMoves`: taken or stored by a kerbal, sent, processed in a lab, thrown away, lost with its part, or put straight into a container by a mod; a stock run of an experiment is a part event and counts as one, and data that only changed part inside the ship counts as little as pumped fuel; the holdings are checked once more right before the visit is judged, `CheckBeforeTheVisitIsJudged`), a non-boring track section (atmospheric flight, powered flight, surface motion, an approach), or an orbit change beyond small tolerances (size, eccentricity, the direction of the plane, and the periapsis where the orbit is long enough for its turn to move the ship); when in doubt it keeps. Only the player acting on the vessel counts, never motion the physics makes on its own (owner ruling 2026-11-01): a wheel module's robotic events (suspension, steering, motor; the module is resolved from the recording's snapshot by the event's robotic ordinal, then from the part prefab, and an unresolved one still counts), a robotic stop, a converter that ran when the segment began and still ran at its end (the recorder seeds one `ConverterActivated` at the start, which is ignored; on a drill or an ISRU a change to another converter while one runs is a `ConvertersChanged` event of its own, which counts; a seed without a value is from a build before that event and is ignored only on a part with exactly one converter), an EVA ragdoll, and a surface-motion section when the vessel never got 1 m (3D, measured across every surface section of the window, since the 3 s debounce puts the start of a drive in the stationary section before it) from where the window started (a rover settling after a load) are ignored. A converter that starts or stops after the segment's start counts, unless it switched itself: a drill whose ore or power ran out, a lab without a scientist or a part that got too hot is nobody's doing, and its event carries a value below zero (`ConverterSet.SwitchedThemselves`, noted while the converter's own step runs, `ConverterOwnSwitch`). One that Parsek did not see switch itself, and every such event of a build before 1.0.7, counts as the player's. SAS-held RCS still counts: a real RCS nudge for a rendezvous looks the same in the recording, and dropping one is worse than an extra auto-merge. At scene exit `SceneExitInterceptor.TryAutoDiscardNoOpSwitchSegment` tears down a no-op standalone segment's tree or reverts a committed-clone segment to the committed original; a segment of a background member of a still-live tree takes the normal commit there (its idle end is trimmed by the optimizer). At a vessel switch every no-op segment is discarded, the background member's included (see the pre-switch decision below).
- **Pre-switch decision.** The Map Switch-To Prefix (and the stock alarm dialog's Jump, through the same `PrepareOwnedVesselSwitch`) decides what happens to the recording the player is leaving before stock switches, gated by the pure `MapFocusObjectOnSelectPatch.DecidePreSwitchDialogAction`. **Case A:** a session is armed and the new target is a different vessel; Merge commits the prior session, Discard scope-discards it. **Case B:** no session is armed, a recording is live, and the target is either unloaded (a far Switch-To reloads the scene through `FlightDriver.StartAndFocusVessel`, which bypasses the scene-exit merge prompt) or a loaded vessel of a separate committed tree (whose clone restore needs no live tree); Merge commits the live tree, Discard discards it. `TryAutoResolvePreSwitch` picks the button through the pure `DecidePreSwitchAutoResolution` (the rules below) and runs that button's handler, which arms a fresh intent and calls `FlightGlobals.SetActiveVessel`. A switch stock is about to refuse (`FlightGlobals.ClearToSave` not CLEAR: under acceleration, in atmosphere, throttled up, moving over the surface, about to crash, on a ladder) decides nothing: it takes the plain arm path and stock refuses it with its own message. A prior recording whose no-op check could not run (a restore coroutine owns the tree, or the check threw) is merged, which keeps the data. The Merge / Discard dialog (`MergeDialog.ShowPreSwitchDecisionDialog`, no Cancel) remains only with auto-merge off, an automation hook, and while a Re-Fly session or merge journal is live (a switch between the re-flown vessel and its own crew; the Re-Fly owns how its tree is merged). A re-click on the same target and a re-entry while a dialog is open are filtered by the same predicate. The `SimulateStockSwitchClick` seam verb drives the same auto-resolution for an in-bubble target (routes `pre-switch-auto-discard` / `pre-switch-auto-merge`). The stock `[` / `]` vessel cycle takes the same decision for the vessel the press lands on (owner ruling Q16, 2026-11-18): `VesselCycleReFlySwitchPatch.RunCycle` keeps stock's candidate order, the ghost-marker drop and the Re-Fly gate, picks the candidate stock's own final step would take (the pure `RouteCycle`) and hands it to `MapFocusObjectOnSelectPatch.TryTakePreSwitch`, the Cases A / B / C core the map Switch-To and the alarm Jump share. When a case applies, the Merge / Discard handler (or the dialog's buttons) commits or discards the recording being left, arms the intent and switches with the cycle's own call (`ForceSetActiveVessel` + `ResumeVesselCtrlState`), so a vessel of another committed mission continues its own mission through the committed-tree clone and is never attached to the flight being left. When a case applies and stock is not clear to save (under acceleration, in atmosphere, driving, on a ladder), the press is refused exactly as stock refuses the map Switch-To: nothing is committed, the active vessel stays and stock's own `SetActiveVessel` refusal message shows (`SwitchWillBeRefused`, `TakeForStockWillRefuse`, `pre-switch refused: vessel cycle press needs case=...`), although the cycle's own forced switch would not be refused. A press that needs no case (a cycle between members of one tree or to an outsider, with no switch session armed) switches exactly as before, `ClearToSave` or not, and arms no intent; the post-switch watcher below then owns it.
- **Post-switch watcher.** ("At the first change" in the table.) A switch that started no segment (the `[` / `]` cycle, a switch stock makes itself, a consume that left an on-surface target to the trigger) arms `ParsekFlightPostSwitchAutoRecord`'s watcher when nothing is recording (not when the change names the ship already waiting on the pad, as a crew mod fires it after moving a kerbal: `IsRepeatedVesselChangeOnThePad`): a background member of the live tree is promoted to the foreground recorder on its first change, and any other vessel (an outsider) starts a fresh recording on the player's first change to it (for a vessel of a committed tree with no live tree the restore gets there first and the watcher disarms, except while a crashed flight waits, which holds the restore back: then the first change saves that flight and runs the restore in the same frame, `ParsekFlight.SaveWaitingFlightAndContinueShip`, called by every recording start and by an EVA from the flown ship), under the live tree as a `Launch` child of the recording the player left, or as a new tree when none is live. A scene load arms it too, for the ship the flight opens on (a Tracking Station or Space Center marker Fly to a parked ship no saved flight owns, a quickload of one): the flight-ready reset clears what the scene's own vessel change armed, so `ArmPostSwitchAutoRecordAtFlightReady` arms it once as the last step of the flight-ready setup, unless something else owns the next start (`FlightReadyWatchSkipReason`: a live or pending tree, a scheduled restore, a Re-Fly, a ship on the pad or a fresh rollout, a ghost or a camera drone, a kerbal on EVA, a ship a saved flight owns, which the 1 Hz committed-tree retry takes over; Info `Flight-ready watch not armed: ... reason=...`; a crashed flight that waits lifts the pending-tree and the saved-flight reasons, and the crash handler arms the same watch when stock changed ship before the crash was settled). A vessel of a separately committed tree is never started that way under a live tree (`IsPostSwitchGraftOfSeparateCommittedVessel`, `Post-switch fresh start refused: ... reason=separate-committed-vessel`, the watcher disarms): it would get a second history and lose its own mission; it continues that mission through the committed-tree clone once the live tree is committed. What counts as a change follows rule 5 of the game rules below. For an outsider the attitude is measured only from the first rotation the player commands (`IsPlayerRotationCommand`: raw rotation input, SAS switched on or off or another SAS mode, or with SAS off a rotation on the vessel's control state, which is how keys, trim, kRPC and autopilot mods reach it); until then the baseline follows the vessel (`DecidePostSwitchAttitudeBaselineStep`), so a tumble, the co-rotating world frame of a low orbit or the attitude a packed vessel comes back with after warp never count (`Post-switch attitude follows passive motion: ...`, then `Post-switch rotation command seen: ...`). An SOI change moves an outsider's orbit baseline to the new body instead of counting (`IsPassiveSoiTransition`, `Post-switch orbit baseline moved to the new body: ...`); a burn shows as an element change on the old body or as spent fuel. What a supply route moves into or out of the watched vessel (a resource or stored parts) moves the baseline by the same amount (`RouteCargoMoves`, raised by the route's writers at the write; `TakeRouteResource` / `TakeRouteStoredParts`, `Post-switch baseline took route cargo: ...`), for an outsider and a tracked member alike, so only what the player pumps, burns or stores in the same moment is left to count. Its weight can move the centre of mass, whose place and orbit KSP gives as the vessel's, so both are taken anew five physics frames later (`StepRouteCargoMass`). A tracked background member is already part of the recording and is promoted to the foreground recorder on any observed change, a tumble included.

**Game rules: switching vessels in flight.** These are the rules a player sees; the bullets above are how they are built.

1. Switching to another vessel in flight never asks a question. Leaving a vessel by switching is treated like leaving the flight for the Space Center, which already merges without asking.
2. When you switch away from a vessel you took over (by Switch-To, Fly or a Jump), Parsek looks at what happened to it since you took it over. If nothing changed - no thrust, no orbit change, no landing or take-off, no driving, no staging or separation, no docking or undocking, no deploys, no flag, no experiment run, no science data taken, stored, sent, processed or thrown away, no science paid by a lab, no kerbal taken out of the ship by a crew mod, the vessel was not destroyed - the recording made for it is dropped, and the vessel keeps the history it had before. If it belongs to the flight you are recording, it simply goes back to being recorded in the background.
3. A fresh flight that never left the launch site is dropped the same way when you switch away from it, as it is when you leave for the Space Center.
4. Anything else is merged into the timeline at the switch, with no confirmation. One message says so: "Flight saved to the timeline.", and, while the game's pause menu still offers a revert, "Revert will no longer remove it." (owner, 2026-12-29). A change you did not mean to make is undone with a quickload (F5 / F9), not with a dialog.
5. Lights, warp, sitting still, coasting on an unchanged orbit and what a supply route delivers to the ship or picks up from it do not count as a change. When in doubt Parsek keeps the recording.
6. A switch the game itself refuses (the vessel is accelerating, in the atmosphere, throttled up, and so on) changes nothing: the recording is neither merged nor dropped, and the game shows its own refusal.
7. During a Re-Fly, switching between the re-flown vessel and its own crew is the one case that still asks, because the Re-Fly decides how its flight is merged.
8. A kept recording loses its idle end. At every merge the latest recording of each vessel is cut to about ten seconds after its last real activity, so its ghost does not sit still longer than it needs to before the real vessel takes over (a recording too short to cut, or whose end still changes its resources or its resting state, keeps its end). This applies whenever the recording was added in the vessel's life. An idle stretch at the start of a later recording is kept: the vessel is a ghost until its last recording ends either way, so cutting it would change nothing the player sees.
9. Dropping a recording never takes away anything already earned. Contracts, milestones, lab science and other earnings the game already paid stay in the career (the discard re-homes them), and a merge only adds.
10. A separation of a vessel you switched to but Parsek does not record yet (an undock or a decoupler firing) is a change: the watched vessel starts recording on the next frame, ahead of the settle wait, and the piece that came off gets its own recording from the separation (owner ruling 2026-11-18, never drop a separation). The watch captures the separated vessel at the split (`ParsekFlightPostSwitchAutoRecord.TryCapturePostSwitchStructuralSplit`) and feeds it to the crash coalescer once the recording runs.
11. When every ship of your flight is destroyed, the flight stays undecided until you do something with another ship. Looking at the ship the game hands you decides nothing: Revert to Launch still removes the crashed flight. The first thing you do with another ship saves it: something you do to the ship you are given or cycled to (what a ship does on its own, like a base that runs its fuel cells and drills, does not count, nor does damage by the debris), picking a ship with Switch To, Fly or a Jump, or starting a Re-Fly. The message of rule 4 says so. The ship you act with then goes on in its own mission, or starts one, and what you did is on it from its first moment. Leaving without doing anything saves the crashed flight as well, as always. A quicksave made after the crash brings the crashed flight back undecided, and nothing is asked. During a Re-Fly nothing is saved this way: the Re-Fly decides about its own flight.

**A finished flight is never lost to the next one.** The pending slot (`PendingTreeSlot`) holds one tree. Every stash goes through `TreeCommitService.StashPendingTree`, which keeps a waiting flight before another flight takes the slot, whoever calls it and whatever the auto-merge setting (`KeepFlightWaitingInSlot`): it is committed with the steps of an in-flight commit, or, while a Re-Fly or a merge journal is live, moved to the side slot that every save writes and the next Space Center or Tracking Station load commits. This is the backstop of rule 11 (WARN `Pending slot taken over: ...`). A stock revert that is leaving the scene is the exception: it undoes the waiting flight as well as the one that takes the slot, so the waiting one is dropped. A newer view of the same flight (same tree id) replaces the older one. A copy of a flight that is on the timeline already is dropped when a save brings it back, unless its ship flew on in it, so it is never asked about or committed twice (`TryDeclinePendingCopyOfCommittedTree`).

**Game rules: a ship that drives while you are away** (the mod BonVoyage; owner go 2026-12-28; `AwayDriveLog`, `AwayDriveInsert`; details in `docs/dev/mod-compatibility-notes.md`, "BonVoyage").

1. A drive the mod made while nobody flew the ship is shown on replays: the ship rolls over the ground from where you left it to where you found it.
2. The drive joins the timeline with your next visit to the ship. Flights already on the timeline are not changed by it.
3. A visit that is dropped because nothing changed takes no drive with it: the drive waits for the next visit. Giving, changing or cancelling a drive order is a change.
4. A drive you have not visited yet is not on the timeline. After a rewind to before it, the real ship comes back at the end of its last flight, with its order, and drives again.
5. The drive has no buttons of its own (no Fly, no Stash) and decides nothing about the crew; the visit after it does.
6. A Parsek time jump does not stop a drive: the ship has driven on when the jump ends.
7. The replay is there the whole time between two visits with a drive: it stands where the ship was left until the drive begins, and where it arrived until the next visit begins.

### 5.5 Scene Changes

When the player leaves the flight scene, all vessels go on rails and orbital/surface checkpoints are captured automatically. When the player returns, new checkpoints are captured and physics sampling resumes. The absence of trajectory points between checkpoints IS the gap, and playback propagates from checkpoints during these intervals.

### 5.6 Time Warp Boundaries

Every time the player enters or exits time warp, Parsek snapshots the orbital elements of all vessels involved in the current recording session. This creates clean reference points for orbital propagation during playback and prevents drift accumulation over long time periods.

---

## 6. Segment Taxonomy

Every vessel segment carries two classification axes that are independent of each other.

### 6.1 Axis 1: Environment

Determined automatically at recording time by vessel state. Changes trigger track section boundaries.

| Environment | Trigger | Notes |
|---|---|---|
| ATMOSPHERIC | Below atmosphere ceiling | Chaotic trajectory (drag, lift, heating). No analytical reconstruction possible. |
| EXO_PROPULSIVE | Above atmosphere AND engine producing thrust | Thrust is player-controlled, trajectory not Keplerian. |
| EXO_BALLISTIC | Above atmosphere AND no engines producing thrust | Keplerian, analytically propagable. |
| SURFACE_MOBILE | Landed/splashed AND ground speed > 0.1 m/s | Rover driving, vessel repositioning. |
| SURFACE_STATIONARY | Landed/splashed AND ground speed < 0.1 m/s for >3s | Parked vessel, base module. Body-fixed coordinates. |
| APPROACH | Airless body AND below the approach-altitude threshold AND not on the surface | Low-altitude descent/approach over airless terrain (powered or coasting; engine on/off does not fragment the segment). Load-bearing in the optimizer split predicate. |

The environment does not set the sample rate. In physics the focused vessel gets a sample when its direction, speed or attitude has changed enough since the last one, never sooner than the minimum interval and always after the maximum one. The Recorder Sample Density setting picks the two: Low 0.5 to 8 s, Medium (default) 0.2 to 3 s, High 0.05 to 1 s. For a moment after a separation, and within 250 m of a piece that came off or of the anchor of a Relative section, every sample comes at the minimum interval. On rails there are no samples, only orbit segments (Section 8), except on the ground.

**A ship that stands in time warp.** A ship on the ground or afloat has no orbit to record, so it stays on the sampler, and at 1000x one physics step is 20 s of game time, past every interval. Stock puts it back at the same place and attitude at each step, so its stay is two points: where it began and where it has come to, the second one moved on at each step (`StandingShip`). A new place, attitude or change of the career's pools starts a new point, and the stay keeps a sample where something last happened (a drill that stopped) and one 10 s later, so the commit's cut of an idle tail lands where it would with a sample at every step. Only events copy the whole ship: a start, a stop, a dock, a split, a destruction (the timed copy is for a kerbal on EVA, `FlightRecorder.PeriodicBackupIsNeeded`). Rule for the player: a base or miner left standing in warp costs nothing, at any warp, and its replay stands where it stood.

Transitions use hysteresis: 1 second for thrust toggle (prevents rapid toggling during pulsed burns), 3 seconds for surface speed threshold.

### 6.2 Axis 2: Reference Frame

| Reference Frame | When Used | Position Data | Playback |
|---|---|---|---|
| ABSOLUTE | Default for active flight | Body-fixed coordinates (body, lat, lon, alt, attitude) | Ghost placed at recorded coordinates. |
| RELATIVE | Close to an anchor vessel (a pre-existing persistent vessel, or a parent during separation) | Anchor-local metre offsets overloaded into the `latitude`/`longitude`/`altitude` fields of each `TrajectoryPoint` (not body-fixed lat/lon/alt); parent-anchored recordings also carry a body-fixed primary surface (see note) | Sections resolve against a recorded anchor trajectory. Only a loop with an old live-vessel anchor, or a looped dock at another mission's station, resolves against the live vessel (Section 10). |
| ORBITAL_CHECKPOINT | On-rails coasting, no physics | Keplerian elements at discrete timestamps | Ghost position computed by Kepler propagation to current UT. |

**RELATIVE contract details:** There is one current RELATIVE contract; the legacy v5 world-offset RELATIVE path was purged in PR #916. A `TrackSection` has two anchor fields: `anchorRecordingId` (the recording whose trajectory is the anchor; what playback uses) and `anchorVesselId` (a live vessel's pid; read only for a foreign-anchored section, below, and for a loop with an old live-vessel anchor, Section 10.3). The anchor-local offset is stored as metres along the anchor's local axes in the misleadingly named `latitude`/`longitude`/`altitude` fields, so those values commonly fall outside normal lat/lon ranges - any reader must resolve the section's reference frame before interpreting them. For parent-anchored recordings - genuine debris AND controlled-decoupled children (`IsDebris=false` probes/landers that come off a parent through a decoupler) - the PRIMARY playback surface is `TrackSection.bodyFixedFrames` (full body-fixed world-coordinate `TrajectoryPoint`s); the anchor-local offsets in `frames` are the secondary surface for loop-anchored chains and diagnostics.

**Docking approach rule:** Any approach in flight within 2.3 km of a vessel that can serve as an anchor (left again at 2.5 km) uses the RELATIVE reference frame to ensure positional accuracy for visually correct docking playback.

**The station half of an undock is the anchor.** Inside one tree a recording can be anchored only to one with a lower `TreeOrder`, so no two recordings can be anchored to each other. At a dock the ship is anchored to its station; at the undock the station half therefore joins the tree first, whichever half the player keeps, and the ship is recorded beside it when it leaves too (owner, 2026-12-24). `UndockStationHalf.Decide` reads, first match wins: the Dock merge this undock parts, when its partner was no vessel of the tree (by part ids, so a visitor leaving a stack does not match); the vessel types; the origin a flight that began docked was bound to; that Dock merge's own order; the heavier half. With no evidence the focused half stays first. The background recorder asks the same: a new vessel that is the station joins the tree before its parent's continuation and carries no parent-anchor contract. `BranchPoint.ChildRecordingIds` keeps its order (the focused half, or the continuation, first). An EVA, a decouple and a broken joint are not affected. A flight recorded before that has the stretch the wrong way round where the player kept the ship: the ship Absolute, the station Relative to it. It is never rewritten; replay turns it round beside the live station (`StationLeaveInversion`, `docs/parsek-ghost-trajectory-rendering-design.md`, "Leaving a station").

**Foreign anchor (looped station dock step 4):** the active recorder's anchor scan has two sources. An in-tree candidate (a live vessel of the recording's own tree, through the tree's background map, or a committed ghost) always wins; only when none is in range does the recorder consider a FOREIGN live vessel: one that is loaded, not the focus vessel, not a ghost or the camera drone, not debris, an EVA kerbal, an asteroid or a flag, and not landed, splashed or prelaunch (`ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible`), and that is not a vessel of the tree (not in the background map, not the pid of a tree recording whose launch guid does not conclusively differ, not the launch identity of a tree recording or of the recorded vessel; `ForeignAnchorSelection.ClassifyLiveVessel`) nor a piece of this flight's own vessel. A stage that just decoupled or a piece that just undocked is in neither the background map nor the tree until the split branch is created in a later `Update`, and the anchor scan runs in the physics callback in no fixed order with it, so the recorder keeps an `OwnSplitEvidence`: the part persistentIds seen on the recorded vessel during this recorder's life (refreshed whenever its part count or vessel changes, never shrunk; a split-off piece keeps its part persistentIds, so it is refused in the very frame it appears), the decouple callback's new-vessel origins (a chain reaching the recorded vessel or a background member), and whether a split check is pending (every vessel but the current foreign anchor is refused until it runs). The stock target's vessel is picked first, else the current foreign anchor while it stays in range, else the nearest (`ForeignAnchorSelection.Pick`), with the same thresholds as an in-tree anchor (enter 2300 m, exit 2500 m). The section it opens is Relative with `anchorVesselId` = the vessel's pid and no `anchorRecordingId`, and carries both surfaces: `frames` (anchor-local offsets against the live vessel transform) and `bodyFixedFrames` (the body-fixed shadow). The recording notes each foreign anchor once, when a section naming it persists at close (a section dropped as payload-free or as a seed-only transient notes nothing), in an optional `FOREIGN_ANCHOR { pid guid name firstUT }` child node (additive; absent on every older recording, so no format step), which supplies the launch guid that makes the pid an identity (`VesselLaunchIdentity`). The foreign pose is read from the live vessel only while it is loaded and still the same launch; when it is lost (unloaded, docked into the recorder's own vessel, a different launch) the section ends with a forced exit to Absolute, logged at Info. The background recorder takes no foreign anchors. Shape predicate: `ForeignAnchorSection.IsForeignAnchored` (Relative, pid set, no anchor recording, and the recording has no whole-recording `LoopAnchorVesselId`, whose pid-only sections keep the loop contract). Non-loop playback (flight engine, flight positioner, Space Center, map / Tracking Station state vectors, the recorded anchor chain `RelativeAnchorResolver`) draws such a section from its body-fixed frames, exactly as an Absolute approach of the same samples, with no per-frame warning; following the live station is step 5. The optimizer keeps on each half of a split only the entries its sections name; the merge pass (`CommittedListOptimizer`, not the frozen merge conditions `CanAutoMerge` / `MergeInto`, which a rule change may not edit) refuses to merge two recordings whose foreign-anchor sets differ and unions the absorbed recording's entries after a merge, both acting only on a recording that carries an entry. The mission readers (`MissionPeriodicity`, `StationMeetingDiagnostic`, the loop unit's station digest) read the guid from the entry.

### 6.3 Combined Example

A cargo delivery to a Mun base - one VesselSegment (no staging or docking), eight TrackSections:

```
Recording: "Cargo Run Alpha" (single VesselSegment, 8 TrackSections)

Track 1: [ATMOSPHERIC + ABSOLUTE]         Kerbin launch through atmosphere.
Track 2: [EXO_PROPULSIVE + ABSOLUTE]      Gravity turn completion and orbital insertion.
Track 3: [EXO_BALLISTIC + ORBITAL_CKPT]   Kerbin parking orbit coast, on rails.
Track 4: [EXO_PROPULSIVE + ABSOLUTE]      Transfer burn to Mun.
Track 5: [EXO_BALLISTIC + ORBITAL_CKPT]   Transfer coast, on rails.
Track 6: [EXO_PROPULSIVE + ABSOLUTE]      Munar orbit insertion and deorbit.
Track 7: [APPROACH + ABSOLUTE]            Descent beside the base (a landed vessel is never an anchor).
Track 8: [SURFACE_STATIONARY + ABSOLUTE]  Landed near base.
```

A dock at an orbiting station would add an [EXO_BALLISTIC + RELATIVE] or [EXO_PROPULSIVE + RELATIVE] section from about 2.3 km out to the dock.

---

## 7. Background Vessel Recording

### 7.1 Principle

When the player controls one vessel, KSP keeps simulating the other vessels near it. Parsek records those that belong to the running flight's tree, so playback looks correct whichever vessel the camera follows. A vessel of another mission is not recorded (Section 12.2).

### 7.2 Background Trajectory Recording

Background vessels are sampled at reduced rate compared to the focused vessel:

| Distance to focused vessel | Sample Rate |
|---|---|
| < 200m (docking range) | ~5 Hz |
| 200m - 1km | ~2 Hz |
| 1km - 2.3km | ~0.5 Hz (parent-anchored debris: 2 Hz) |
| past 2.3km, still loaded and unpacked | ~0.5 Hz (parent-anchored debris: ~1 Hz) |

There is no silent band. 2.3 km is where rendezvous-distance physics ends, not where stock stops simulating: `VesselRanges` keeps a flying vessel loaded out to 22.5 km (pack 25 km) and packs a sub-orbital one at 10 km, so a booster dropped during an ascent falls in physics for another half minute. Its samples are the only record of that fall, so the sampler runs until the vessel goes on rails or unloads (a packed vessel is never sampled, section 8). Past 2.3 km the rate is adaptive between that floor and the configured maximum interval: the 0.5 s debris ceiling does not apply, and the attitude trigger has the same floor as motion, so a tumbling piece costs no more than a steady one. A piece of debris is bounded by its 60 s time limit (at most about 60 such samples). A vessel parked on the surface past 2.3 km is sampled once at rest and then not again (`BackgroundRecorder.ShouldRestSamplingBeyondRange`; stock packs a surface vessel at 350 m, so this is an install with extended physics ranges).

**A focus a mod borrows is not a switch** (owner request 2026-12-28). Physics Range Extender makes a landed ship that loads far away the active vessel for about two seconds, so that KSP builds the ground under it, and gives the focus back. The player still flies his own ship: its recording runs on as the same recording, no recording starts on the far ship, and a far ship recorded in the background takes no sample while the mod lifts it, so its replay stays on the ground. A switch the player makes himself in those seconds is an ordinary switch, and so is a focus the mod keeps (`BorrowedFocus`; `mod-compatibility-notes.md`, "Physics Range Extender").

When a loaded vessel's recording leaves physics (goes on rails, ends, is destroyed, is committed) its open Absolute section takes one closing frame at that instant (`BackgroundRecorder.BuildSectionClosingFrame`). With nothing to go on to, playback holds a section's last frame to the section end, so the closing frame is what joins the section to the on-rails conic, the predicted tail or the impact without a hang and a jump.

Replay past an Absolute section's last sample borrows from what follows on the same body: the next sections' samples up to the section's end, or the last sample moved on as the next orbit checkpoint's recorded orbit moves, when that starts less than 8 s after it (`ParsekFlightGhostPositioner.FramesPastSectionEnd`). A surface section borrows no orbit. The recording's own last section, when the ship is in space, goes on to the recording's end along the orbit it coasted in on, or, with no such orbit, along its own last stretch for at most 3 s (`TryGoOnToTheRecordingsEnd`), and the ghost is held there and not at the last sample (`GhostPlaybackEngine.EndsPastItsLastSample`). In the air and on the ground the last sample holds.

### 7.3 Background Part Event Recording

**All discrete (visual) part events are recorded for every loaded vessel of the tree**: engine ignition/shutdown, staging, decoupling, parachutes, landing gear, solar panels, antennas, cargo bays, fairings, lights, RCS, EVA, etc.

**A state that swings back and forth is held** (both recorders, `PartStateFlickerGate`). A state that a poll reads (glow, light, deploying part, bay, gear, converter, a mod's clip or spin) and that keeps coming back to one it just had is no longer written change by change: a glow stands at medium, anything else at its on state. When it has been quiet for a while, at a save, or when the recording ends, the state it settled in is written at the time it began. The case is a mod whose simulation overshoots when a step gets long (SystemHeat's coolant loop in warp). Rule for the player: a part that flickers faster than anyone could watch is shown steady, and a part switched by hand is recorded as it was switched.

High-frequency continuous events (engine gimbal angles, control surface deflections, throttle) are captured ONLY for the focused vessel.

### 7.4 Structural Events for Background Vessels

Events that affect the DAG structure (staging, decoupling, docking, undocking) are captured for every loaded vessel of the tree. A background vessel that stages while the player is focused elsewhere produces a proper SPLIT event in the recording tree, in the same shape a focused one does (owner ruling Q15, 2026-11-18, "one shape for both"): for a decouple or a part that broke off, the parent recording continues past the split (no parent continuation recording) and the pieces that come off inside one 0.5 s coalescing window become children of one JointBreak branch point anchored to the parent recording (`BackgroundRecorder.SeparationWindows.cs`: one `CrashCoalescer` per background parent pid, fed by the deferred new-vessel scan, ticked by `ProcessPendingSplitChecks`, emitted early by `FlushPendingSplits` and whenever the parent stops being a background vessel: removal / promotion / switch, going on rails, destruction, commit and shutdown). The branch point carries `ParentContinues` (key `parentContinues`, written by every `ParsekFlight.WireBreakupIntoTree` caller), so the vessel-line rule never reads the parent as closed at the split while its end still equals the branch UT; a piece is held by one window only, and a held piece that acts on its own (separates again, undocks, is switched to) emits its window first. The deferred new-vessel scan applies the focused origin rule (`SegmentBoundaryLogic.IsForeignDecoupleOrigin` over `decoupleOriginByNewPid`): a piece whose recorded decouple origin chain never reaches the background parent came off another vessel and is left to it; a piece with no recorded origin is kept. When the flown ship and a background ship break in the same instant both can still collect a piece, so every breakup child creation site (the two loops of the focused `ProcessBreakupEvent` and the background `RegisterBackgroundSeparationChildren`) first asks `BackgroundRecorder.IsPieceAlreadyRecordedBySameSplit`: a piece that already has a recording from the same separation (`SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit`: same pid, made by another branch point, starting within one coalescing window of this split, launch guid not conclusively different; the BackgroundMap entry first, then the tree, for a piece destroyed in the window) gets no second one. A stale BackgroundMap entry (a recording gone, another vessel, another time, another launch) does not count. A background undock keeps closing its parent into a continuation plus the undocked vessel, which is the focused undock shape. Debris children from intentional splits get a TTL: recording stops after `BackgroundRecorder.DebrisTTLSeconds` (60 seconds), or on crash/destruction, or when leaving the physics bubble. A background vessel with crew or a probe core records every one of its separations (owner ruling Q14, 2026-11-18); plain debris records only the separation that made it, so a fragment of a fragment is not tracked (`BackgroundRecorder.ShouldSkipForCascadeCap`, cap `MaxRecordingGeneration = 1` on `Recording.Generation`, which counts separations from the launched vessel: the vessel that keeps the parent's identity keeps its generation, the piece that comes off gets one more). Pieces that come off together inside one 0.5 s window share one BREAKUP branch point; each piece still gets its own recording.

---

## 8. Orbital Checkpoint System

### 8.1 Purpose

For vessels on rails (outside the physics bubble, during time warp, or across scene changes), full trajectory recording is impossible and unnecessary. Parsek records Keplerian orbital elements at discrete points and propagates analytically between them.

### 8.2 Checkpoint Data

Checkpoint data is stored as `OrbitSegment` and `SurfacePosition` values (defined in Section 4.3). In summary:

```
OrbitSegment (used for orbital checkpoints)
  startUT, endUT, inclination, eccentricity, semiMajorAxis,
  longitudeOfAscendingNode, argumentOfPeriapsis, meanAnomalyAtEpoch,
  epoch, bodyName, orbitalFrameRotation, angularVelocity

SurfaceCheckpoint
  ut, body, latitude, longitude, altitude, heading
```

**Densified checkpoint frames.** When the active recorder builds its capture at a stop (`FlightRecorder.BuildCaptureRecording`), `OrbitalCheckpointDensifier` adds frames to each elliptic ORBITAL_CHECKPOINT section of 600 s or more (one every 5 degrees of true anomaly, both ends, at most 360 per section), as body-fixed lat / lon / alt samples of the section's conics. Each frame is lowered with the body's rotation at the frame's OWN UT (`OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed`: the stored-frame conic of `TwoBodyOrbit.TryCreateFromSegmentStoredFrame`, then `TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed`, longitude = inertial longitude - `rotationAngle(ut)`), so a frame raised through the rotation of its own UT lies on its conic. Not every reader raises it that way: the flight checkpoint positioner raises the two frames around the playback UT with the body's current rotation and lerps between them, and loop copies raise with the current rotation, so a drawn point can be off its conic by up to one sample step of body rotation (large near apoapsis of a high eccentric orbit, where the 5-degree steps are longest; open in the todo below); the old lowering was off by the whole rotation between the frame and the recorder stop. Frames written before todo COAST-CHECKPOINT-FRAME-ROTATION-RECORDER were lowered with the rotation at the recorder stop (turned about the spin axis by the rotation between the frame's UT and the stop); nothing marks them, so a reader that can use the section's conic prefers it. The frames still carry an identity rotation and stock's Zup orbital velocity, not the world-axis velocity other samples carry (open in the same todo).

### 8.3 When Checkpoints Are Captured

- Session start (all on-rails vessels)
- Focus switch (vessel going on rails)
- A background ship that a mod moves to another orbit while it is on rails: stock sends no event for that, so the recorder compares the live orbit with the open segment every 30 frames and cuts the segment when the two put the ship more than 100 m apart, now or a quarter turn on (`MovedOrbit.WasMoved`, todo UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT). The flown ship has the same check while it is on rails (`FlightRecorder.RecaptureMovedOnRailsOrbit`, todo FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT): a mod that lowers it during time warp is on the replay from the frame it is noticed, and the ship keeps its attitude over the cut
- Time warp enter/exit (all session vessels): only a real change of the warp rate. Stock fires its warp-rate event again at 1x every frame for a while after a warp exit, and those repeats at an unchanged rate are skipped, so a background vessel's orbit is not cut into hundreds of tiny checkpoints (todo BG-CHECKPOINT-PER-FRAME-WARP-EVENT)
- Scene change (all session vessels)
- A save made during time warp: the active vessel's open rails orbit segment is closed at the save UT into the section the save writes and goes on from there with the same elements, so the save holds the whole on-rails span and a load of it resumes from the save (a segment of a spinning vessel, whose attitude is rebuilt from the segment start, is kept whole; todo ACTIVE-ONRAILS-ORBIT-LOST-AT-SAVE-IN-WARP)
- A load that rebuilds the recorder over an existing tree (a save-file load or F9 mid-flight, a stashed-tree switch, a committed-tree restore): every background member already on rails with an orbit gets the orbit segment going on rails would have opened, starting at its recording's own last recorded UT (the load UT when it has no data or that sample is on another body), because no go-on-rails event comes for it (todo BG-ONRAILS-ORBIT-LOST-AFTER-LOAD)
- SOI transition

### 8.4 Playback from Checkpoints

The ghost's position between checkpoints is computed by Keplerian propagation from the nearest prior checkpoint. If a ghost's propagated orbit intersects terrain during a gap, the ghost follows the orbit into the ground — this accurately represents what KSP computed.

---

## 9. Multi-Vessel Merge

### 9.1 The Problem

A recording session involving multiple vessels produces overlapping trajectory data. This must be merged into one continuous track per vessel for the committed timeline.

### 9.2 Merge Rule: Highest Fidelity Wins

For any vessel at any moment in time, use the best available data source:

```
Priority 1: Active focus recording (full trajectory + events)
Priority 2: Background physics recording from nearest focused vessel
Priority 3: Orbital checkpoint propagation
```

### 9.3 Merge Procedure

For each vessel: collect all data sources, select highest-priority source at each UT interval, stitch into one continuous track. Source-switch boundaries use snap-switch (no interpolation) — a 0.5s crossfade at orbital velocities (2200 m/s in LKO) would create 1100m of fake trajectory. The position discontinuity magnitude is logged at each boundary. A zero-duration section (a scene exit right after a save leaves the force stop's final sample alone in a reopened continuation) is not dropped with its frames: `SessionMerger.ResolveOverlaps` folds its new frames into the adjacent compatible section it continues, unless a section of another source starts at that instant, so the final sample stays in the sections instead of forcing the flat point list to be stored beside them (todo MERGE-ZERO-DURATION-FINAL-SAMPLE-DROPPED). Flat samples that lie before the first section and that no section carries (a save wrote them while the background recorder still held their open section, and the load restored the recording with flat points only) are kept as their own Absolute section ahead of the first one, so the flat rebuild and the section-authoritative write keep them: `SessionMerger.TryBuildFlatHeadSection` accepts the head only when the first resolved section is an Absolute section with frames, the recording has no Relative section and no parent anchor (a flat sample of a Relative stretch is an anchor-local offset, not lat/lon/alt), every head sample is a finite lat/lon/alt on one body, and each step inside the head and the step onto the first section's first frame stay within 1.5 x the recorded speed x the time step + 100 m (refused above 20 km); otherwise the head is left out as before, with a `flat head kept out` line naming the reason (todo MERGE-DROPS-FLAT-HEAD-BEFORE-FIRST-SECTION). A save no longer produces such a head: before the active tree is written, the save moves the sections the background recorder holds for each loaded member (the closed ones and the open one, closed at the save UT) into its recording and reopens a continuation section with the same environment, frame and anchor, seeded with the last frame, exactly as the active recorder's serialization checkpoint does; a Relative stretch, a parent-anchored recording and a stretch between two sections are saved with their sections too (`BackgroundRecorder.CheckpointLoadedTrackSectionsForSerialization`, todo BG-SECTIONS-NOT-SAVED-AT-ONSAVE). Saves written by earlier builds keep the head recovery above.

### 9.4 No Circular References

At any given UT, exactly one vessel is the active focus (the scene origin). All other positions derive from that perspective or from orbital mechanics. There is no circularity because focus is a total order.

### 9.5 Committed Timeline Output

After merge, each vessel has a single clean Recording with non-overlapping TrackSections covering the full session, each tagged with source (Active/Background/Checkpoint) for diagnostics. This is what gets stored in the timeline and used for all subsequent playback.

---

## 9A. Chain Segmentation and Recording Optimizer

Section 4.4 defines segment boundaries within the recording tree (structural splits/merges only). This section covers the **chain segmentation** system and the **RecordingOptimizer** that merges or splits committed chain segments at save/load time.

> **Note (v0.8.0, T56):** Chain mode (standalone single-vessel recordings with eager boundary splitting) was removed. All recordings now use tree mode. The boundary detection code (9A.2) is retained in `FlightRecorder` but its flags are always suppressed because `activeTree` is always non-null. Chain segments are now produced exclusively by the RecordingOptimizer's post-commit split pass (9A.5). Sections 9A.1--9A.4 describe the original chain mode architecture for historical reference; section 9A.5 (the optimizer) remains current.

### 9A.1 Motivation (historical)

> Chain mode was removed in v0.8.0 (T56). This section describes the original motivation for chain segmentation, which is now handled entirely by the RecordingOptimizer's post-commit split pass (Section 9A.5).

Chain recordings (the former single-vessel recording mode) produced one Recording per flight. A long flight that traversed multiple environments (atmosphere → vacuum → different SOI → landing) resulted in a single monolithic segment. This made it impossible for the player to selectively loop or configure playback for individual flight phases (e.g., loop just the atmospheric ascent, or hide the boring transfer coast).

Chain segmentation automatically split the recording at environment boundaries so each flight phase became a separate, independently configurable Recording linked by a shared `ChainId`.

Tree recordings (now the only mode) do not use eager chain segmentation — they keep all data in a single Recording with multiple `TrackSections`. Environment changes are tracked internally via the TrackSection `environment` field and the session merger (Section 9) handles fidelity resolution. The RecordingOptimizer's split pass (9A.5) produces chain segments post-commit.

### 9A.2 Chain Segment Boundary Conditions

Seven conditions trigger a chain segment commit-and-restart. The first three are environment boundaries; the rest are vessel lifecycle events.

#### A. Atmosphere Boundary (atmospheric bodies only)

Detected per-frame by `FlightRecorder.CheckAtmosphereBoundary()`. Fires when the vessel crosses the body's `atmosphereDepth` altitude.

**Hysteresis** (prevents rapid toggling near the boundary):
- **Time**: 3.0 seconds sustained on the new side
- **Distance**: 1,000 meters past the boundary

Both conditions must be met simultaneously. If the vessel drifts back before both thresholds are met, the pending detection resets.

**Phase tags**: Outgoing segment tagged `"atmo"` (was in atmosphere) or `"exo"` (was above atmosphere).

#### B. Altitude Boundary (airless bodies only)

Detected per-frame by `FlightRecorder.CheckAltitudeBoundary()`. Only active when the body has no atmosphere. Fires when the vessel crosses the **approach altitude threshold**.

**Threshold computation** (`FlightRecorder.ComputeApproachAltitude`):
1. **Primary**: KSP's `timeWarpAltitudeLimits[4]` (the 100x warp limit) — this is KSP's own definition of "close enough that fast warp is dangerous" and adapts to modded planets automatically.
2. **Fallback**: `body.Radius * 0.15`, clamped to `[5,000m, 200,000m]`.

**Hysteresis**:
- **Time**: 3.0 seconds sustained
- **Distance**: `max(1000, threshold * 0.02)` meters past boundary

**Phase tags**: `"approach"` (descended below threshold) or `"exo"` (ascended above).

#### C. SOI Change

Detected by `FlightRecorder.OnSoiChange()` when a vessel transitions between celestial bodies' spheres of influence. The current segment is committed immediately (no hysteresis — SOI changes are discrete events). Phase tag is derived from the **departing** body's environment at time of exit.

Inside a recording, an SOI change always closes the open track section: on rails at the orbit-segment rollover, and in physics (a burn or a 1x / physics-warp coast through the boundary) at the first sample on the new body, after a closing sample at the same UT expressed on the old body (`FlightRecorder.PhysicsSoi.cs`). The background recorder does the same for its loaded (physics) vessels, a vessel flying in formation with the active one through the edge (`BackgroundRecorder.PhysicsSoi.cs`, sharing the pure `DecidePhysicsBodyChange` and closing-sample rule); its on-rails vessels only roll their orbit segment over.

#### D. EVA Exit (Vessel → EVA)

When a Kerbal goes EVA, the recording tree branches at an EVA branch point: the Kerbal becomes the active child recording and the vessel keeps recording as a background child of the same tree.

A kerbal leaving an external command seat, or released by a claw, is an EVA too (owner ruling 2026-10-24: "a kerbal leaving an external seat is an EVA, as we get a vehicle and a kerbal; undock is between vehicles"). Stock reaches Parsek through `Part.Undock` with no `onCrewOnEva` there, so `OnVesselsUndocking` classifies the shape first and sends a vehicle-plus-kerbal split to the same deferred EVA branch: no Rewind Point, never a Re-Fly slot, and with nothing recording it arms the hatch-EVA auto-record once the kerbal holds focus. When the flight follows his ship in the background and nothing records it yet, his EVA branches off that background leg. A kerbal thrown off a ship nobody flies is an EVA branch too, written by the background recorder. Each kerbal gets one recording, whichever road takes him. Only a vehicle-plus-vehicle split is an Undock (`docs/dev/dock-undock-recording-structure.md` section 4.1).

#### E-G. Boarding, Dock / Undock, Vessel Switch (chain mode, deleted)

Chain mode committed and restarted a segment at each of these, and its handlers
(`HandleDockUndockCommitRestart`, `HandleVesselSwitchChainTermination`, the ghost-only undock
continuation on `ChainBranch = 1`) were deleted with it. In tree mode a boarding, a dock and
an undock are tree branch points (`BranchPointType.Board`, `Dock`, `Undock`;
`docs/dev/dock-undock-recording-structure.md`), and a vessel switch moves the recorder to the
new vessel while the left vessel keeps recording in the background of the same tree
(`FlightRecorder.DecideOnVesselSwitch` has no Stop decision).

#### Not a Boundary

Staging and part joint breaks are recorded as `PartEvents` within the continuing segment. They do **not** cause chain splits.

### 9A.3 Tree Mode Suppression

When recording in tree mode (`activeTree != null`), atmosphere, altitude, and SOI boundary splits are **suppressed**. The boundary flags on the FlightRecorder are cleared (`"Boundary flags cleared (tree mode bypass)"`), and the data stays in the single tree Recording. The environment changes are captured as TrackSection boundaries within that Recording instead.

This is because tree recordings use the session merger (Section 9) for multi-source data and the RecordingOptimizer's split pass (Section 9A.5) post-hoc if the user later wants to break them apart.

### 9A.4 Chain Structure

Each chain segment is a separate `Recording` linked by:
- **`ChainId`** — shared GUID identifying the chain
- **`ChainIndex`** — 0-based sequential position (reindexed by `StartUT` after optimizer passes)
- **`ChainBranch`** — 0 = primary (playable, spawnable), >0 = parallel ghost-only (e.g., undock continuation)

The **boundary anchor** ensures seamless stitching: the first TrajectoryPoint of each new segment is copied from the previous segment's last point, guaranteeing zero positional discontinuity at chain boundaries.

Mid-chain segments have their `VesselSnapshot` nulled (ghost-only playback) — only the final segment in the chain retains the full vessel snapshot for spawn-at-end.

### 9A.5 Recording Optimizer

`RecordingOptimizer.cs` contains pure static functions that merge or split committed chain segments; `CommittedListOptimizer.RunOptimizationPass` applies them. The pass runs on a COLD load (`ParsekScenario.OnLoadFlowCold`; F9 and the Load menu are cold loads and run it; an in-session load such as a revert or a rewind does not), after every tree commit (the merge dialog, the in-flight commit, the auto-commit outside flight) and right after a Re-Fly merge finishes (owner ruling Q6). This is a **post-hoc cleanup pass**: it operates on already-committed Recordings, merges first, then splits until no candidate remains (ruling Q19), then trims boring tails. It is not a licence to re-organize history: a committed row is organized at its commit and the later runs are an idempotent catch-up (Section 14.1, "What a commit fixes", which also lists the places versions 1 to 3 still change a committed row). Which split rules a recording gets depends on the rule version it was committed under (`docs/dev/source-file-contracts.md`, "Optimizer split predicate"; the current version 4 is `docs/dev/design-split-rule-v4.md`).

#### Auto-Merge: `CanAutoMerge(a, b)`

Two consecutive chain segments can be merged if **all** of these conditions hold:

1. Neither is null
2. Neither is on the old side of a supersede row (the Re-Fly HEAD / TIP guard)
3. Neither is named by a live Re-Fly session or merge journal (the marker's supersede target
   and origin, and with a journal the provisional)
4. Same `ChainId` (non-empty)
5. Both have valid `ChainIndex` (>= 0)
6. Consecutive: `b.ChainIndex == a.ChainIndex + 1`
7. Both on primary branch (`ChainBranch == 0`)
8. No `ChildBranchPointId` on A (no branch point between them)
9. A is not destroyed (a destroyed recording is sealed at its terminal)
10. Same `SegmentPhase` and `SegmentBodyName`, except a continuous EVA atmo / surface boundary
11. Same split rule version and the same row role (`SegmentRole`)
12. Neither has ghosting-trigger events (checked via `GhostingTriggerClassifier`)
13. Neither has `LoopPlayback` enabled or a loop range (`LoopStartUT` / `LoopEndUT`)
14. Both have `PlaybackEnabled == true`
15. Neither is `Hidden`
16. Both have the untouched `LoopIntervalSeconds` sentinel (`LoopTiming.UntouchedLoopIntervalSentinel`)
17. Both have default `LoopAnchorVesselId` (0)
18. Neither carries route harvest windows
19. Same `IsDebris` and the same `ParentAnchorRecordingId`
20. Same `RecordingGroups` (ordered list equality)
21. Neither carries a merge settings hold (`Recording.SettingsHold`, Section 14.1: a refusal of
    conditions 13 to 17 that a pass saw on a version 1 to 3 row, kept after the setting is undone)

`MergeInto` refuses (returns null, changing nothing) a destroyed target, and the
pass then stops merging for this pass instead of deleting the absorbed recording.

The purpose: if two consecutive segments have the same environment, same body, and neither has been customized by the user, they are redundant splits and should be re-merged into one.

**Merge operation** (`MergeInto`): Points concatenated, events merged and re-sorted by UT, TrackSections concatenated, VesselSnapshot and TerminalState inherited from the absorbed (later) segment; when the absorbed segment's snapshot is no longer in memory, the pass reads it back from that segment's own `_vessel.craft` before deleting its files (`CommittedListOptimizer.HydrateAbsorbedEndSnapshotForMerge`, never the ghost fallback; todo CHAIN-HEAD-MERGE-LOSES-END-SNAPSHOT). Ghost geometry cache invalidated on the result.

#### Auto-Split: `CanAutoSplit(rec, sectionIndex)`

A single Recording can be split at a TrackSection boundary where the environment changes, if:

1. Recording has ≥ 2 TrackSections
2. No ghosting-trigger events anywhere in the recording
3. Both resulting halves are **≥ 5 seconds** long
4. Both resulting halves hold trajectory payload: the recording's actual sampled bounds (points, orbit segments, playable track sections, never an explicit or terminal bound) strictly straddle the cut (`SplitHalvesCarryPayload`). The 5-second test reads `StartUT` / `EndUT`, which an explicit bound can carry past the samples (a crash UT after the last sample), so without this a cut there left a half with no sample, whose `StartUT` read the 0.0 fallback.

The optimizer's candidate scan (`FindSplitCandidatesForOptimizer`) never offers a cut in five kinds of recording, each counted in its one summary line:

- a recording cut under a newer build's split rules (`IsSplitRuleVersionNewerThanBuild`): held verbatim, not even normalized;
- a recording with fewer than two TrackSections;
- a superseded recording: the supersede row names it by id, so a fresh-id second half would be named by no row and play again;
- a recording with a player loop range, or a version 1 to 3 recording whose split settings hold records one (Section 14.1);
- a `NotCommitted` recording, which is a live Re-Fly attempt, not a committed row (mirror of `MergeInto`'s `NotCommitted` refusal and of ERS skipping it). The session marker and the supersede commit name the attempt by id and read its terminal state, and a split would move that terminal onto a fresh-id second half nothing names. This matters on the merge-journal finisher's path: the finisher clears the marker before its own optimizer pass, so the marker deferral no longer covers the attempt there. It is cut on a later pass once the merge has committed it (`kept N NotCommitted recording(s) whole`, todo OPTIMIZER-SPLITS-LIVE-REFLY-PROVISIONAL). The Re-Fly HEAD / TIP split (`RecordingTreeSplitter`) calls `SplitAtUT` directly and is not affected.

**Split operation** (`SplitAtSection`): Points partitioned by UT at the section boundary. Both halves get a sample on the cut, in their sections too (`MeetAtCut`): a section opens with the last sample of the one before it, and with that one the second half would start before the cut. Events partitioned (backward loop to avoid index shifting). TrackSections split at the section index. `GhostVisualSnapshot` cloned to both halves. The player's row settings (`Hidden`, `PlaybackEnabled`, the whole-recording loop, the seal, the groups) stay on both halves, and a recording with a loop range is never split. The end-of-flight fields (the terminal, the end snapshot, `VesselSituation`, the dock and route-transfer partner, the route windows not closed before the cut, and in the optimizer pass the mark that a later flight owns the end, `TerminalSpawnSupersededByRecordingId`) go to the second half. Each half tagged with `SegmentPhase` derived from its first section's environment via `EnvironmentToPhase` (the first half of a launch-site start from the section where it leaves the site, since the pad time stays with the ascent):

| SegmentEnvironment | Phase |
|---|---|
| Atmospheric | `"atmo"` |
| SurfaceMobile | `"surface"` |
| SurfaceStationary | `"surface"` |
| Approach | `"approach"` |
| All others | `"exo"` |

**Parent links across a split** (`SplitParentLinks`): the original id stays on the first
half and the second half gets a new id, so every link that names the recording as the
PARENT of something at or after the cut moves to the second half: each `BranchPoint` whose
`ParentRecordingIds` lists it with `UT >= cut - 0.0001 s` (any type: the branch point the
recording ends at, which also carries `ChildBranchPointId` over, a decouple the vessel flew
on past, a dock, an EVA, a ground part, a post-switch launch), and each child recording whose
`ParentRecordingId` names it with a link UT at or after the cut (the UT of the branch point
that created the child's first chain segment, else that segment's start, so a split child
moves whole). An event exactly at the cut belongs to the second half, whose first sample is
the cut. The Re-Fly HEAD/TIP split (`RecordingTreeSplitter` step 2.6) applies the same rule
through its rollback ledger. The merge that reverses a split points every link naming the
absorbed recording at the survivor. Trees written before the rule are corrected on load by
`SplitParentLinks.RepairStaleParents` (after sidecar hydration in `LoadRecordingTrees` and the
pending / active tree restores): a link walks forward through the unique next chain segment
while the event is at or after that segment's start, never onto a segment the branch point
itself created, and stops on an ambiguous or data-less successor; idempotent, one Info line
per repaired tree. The repair rewrites ids within the current shape, so it is not a format
change and touches no schema generation. The playback anchors (`ParentAnchorRecordingId`,
`TrackSection.anchorRecordingId`) are frame links, not parent links, and stay on the
segment they were recorded against. Readers that decide a later segment's continuation or
leafness from its branch points skip one the vessel flew on past
(`SplitParentLinks.IsFlownPastOnLaterSegment`: a later chain segment, at or after its start,
not its `ChildBranchPointId` and not at its end UT), which is how those readers saw the
branch point when it stayed on the first segment. Readers that walk UP from a child cross a
split through the chain predecessor (a later segment has no branch point or parent link of
its own): the logistics transport lineage does, and the mission Log lets any later segment
own a stage whose branch point still names an earlier segment that ended before it (a repair
that had to stop).

**Career results across a split** (`CommittedListOptimizer.RetagLedgerActionsAfterOptimizationSplit`):
three things carry the recording id as their owner, and the split moves each one whose UT is
at or after the cut to the second half, with the same `>=` sense as the parent links: the
ledger rows (`Ledger.RetagActionsForSplitSecondHalf`, attribution UT: a death row and an
Aboard / Unknown crew row by their `EndUT`, a KerbalDeath reputation penalty with its paired death), the captured game-state
events not yet converted (`GameStateStore.RetagEventsForSplitSecondHalf`) and the pending
science subjects by capture UT (`GameStateRecorder.RetagPendingScienceForSplitSecondHalf`,
which also retags the cached pending-milestone copies the reward enrichment matches by tag).
One exception to the cut: the second half takes the whole flight's crew end states, so every
kerbal-death reputation loss, row and event, goes there too, also one before the cut (it keeps
its own UT). The version 4 append and the Re-Fly split keep an earlier loss on the first half.
The last two matter at a fresh commit: the flight commit paths (`MergeDialog.MergeCommit`,
`ParsekFlight.CommitTreeFlight`; the ghost-only auto-commit outside flight converts first) run the optimizer BEFORE
`LedgerOrchestrator.NotifyLedgerTreeCommitted` converts the flight's events into rows, and the
converter reads an event's tag as ownership, so without them every result of the flight was
booked on the first segment (RETAG-ON-SPLIT-MISSES-LATER-ROWS). A Re-Fly of a later segment
carves the earlier chain segments out of its tombstone set (`SupersedeCommit.IsPreRewindCarveOut`),
so a row is retired by a re-fly only when it sits on the segment that owns its UT.

#### Discovery Passes

**`FindMergeCandidates`**: Groups committed recordings by `ChainId`, sorts each group by `ChainIndex`, tests all consecutive pairs with `CanAutoMerge`.

**`ReindexChain`**: after every merge and split, renumbers a chain's branch-0 members from 0 in `StartUT` order (ties by the previous index, then id). A member with no trajectory payload and no explicit start has only the 0.0 fallback as its `StartUT`, so it is ordered by its first track section's start instead, or last with no section: the highest index must stay the chain's end, which the chain-tip walks read.

**`FindSplitCandidates`**: Scans each committed recording's `TrackSections` for adjacent sections with **different environments**. Tests each boundary with `CanAutoSplit`. Finds **at most one split per recording per pass** — the caller re-scans after each split because indices shift.

**`FindSplitCandidatesForOptimizer`**: Same as `FindSplitCandidates` but uses `CanAutoSplitIgnoringGhostTriggers` — does not require absence of ghosting-trigger events (engine ignitions, RCS activation, etc.). This is correct for the optimizer because both halves inherit the `GhostVisualSnapshot` and part events are correctly partitioned by `SplitAtSection`. The ghost rendering system handles part events over time. The conservative `HasGhostingTriggerEvents` check remains on `CanAutoSplit` for other callers (ghost chain walker).

**Which boundaries split** (`IsSplittableEnvOrBodyBoundary`, evaluated top-down): (1) a section flagged `isBoundarySeam` (recorder bookkeeping) never splits; (2) a boundary with the same environment class and body is not a boundary; (3) a body change between two coasting Exo sections stays one recording (a transfer coast); (4) any other body change splits; (5) a boundary with Surface on either side splits, except (a) a brief Atmospheric / Approach run (under 120 s) bracketed by Surface on both sides, a hop or bounce, and then (b) the departure from the **leading launch-site Surface run**: when the recording starts on a launch site (`LaunchSiteName` set, which the recorder writes only for a launch start on the pad, the runway or another stock site, or `StartSituation` Prelaunch) and its first sections are Surface on its own start body, the first Surface -> non-Surface boundary that is not such a hop is never split, so a launch keeps the time it spent on the launch site with the flight and its recording count never depends on how long ignition-to-liftoff took (owner ruling 2026-10-07). Touchdowns, take-offs from anywhere that is not a launch site (a Mun lander, a field) and every later Surface boundary still split; (6) a boundary where an engine was firing (`ExoPropulsive`) splits; (7) an Atmospheric / Approach <-> Exo boundary splits unless one side is a brief run bracketed by the other class (a graze). Each suppressed boundary is counted on the per-recording `Split summary` Verbose line (`launchSiteRunKept=` for 5b). Rationale and calibration: `docs/dev/done/plans/optimizer-persistence-split.md`.

**Split rule versions.** Those seven steps are the version-1 rules. A recording keeps the version it was committed under (`Recording.SplitRuleVersion`, ruling Q5), so a rule change is always a new version and never re-cuts an old flight. Version 2 keeps transfer coasts and atmosphere passes whole and names its rows by role (`reentry`, `aerobraking`); version 3 adds cuts at burns that change the orbit's kind (roles `circularization`, `orbit`, `transfer`, `injection`, `deorbit`, `descent`); both are frozen. Version 4 (current since 2026-12-06, `docs/dev/design-split-rule-v4.md`) is for new flights only and makes rows line up with the Mission Profile's sections: burns up to 120 s of game time apart are one maneuver, and a row is cut at every maneuver that changes the kind of orbit, judged once per vessel line at the commit from what the commit stored, never with hindsight (owner rulings 2026-12-03 and 2026-12-04):

- a departure in several kicks gets a new row at every kick whose coast already heads to the target; a kick that only raises the orbit is no cut, and a transfer between two children of one body stays one row;
- a trip that leaves a moon or a planet on a path that meets nothing yet and aims with a later burn stays one row (cutting it would break the loop re-aim);
- leaving a moon and braking into an orbit around the planet that the ship then keeps starts a new row at that braking burn, at every such burn;
- a row keeps the role its cut gave it (an undone deorbit still reads `deorbit`); the Profile's section header over the rows shows what really happened;
- a recorded teleport to another body (another mod calling the stock set-orbit cheat) is marked with a `CrossBodyTeleport` segment event and is a fence the judgment never reads across, so it never becomes a transfer the vessel did not fly; versions 1 to 3 do not read the marker.

Version 5 (1.0.7, section 13 of the same document) is version 4 for a flight in a system that is not stock's: a rescale, JNSQ, a pack that adds planets. It reads the sizes and orbits of that system instead of stock's, so the same flight is cut at the same places there. A stock flight still gets version 4.

A version-4 row is organized once, by the commit's pass, and is never merged, cut, re-named or trimmed again; a later flight of the same vessel appends a new chain piece after it (Section 14.1). EVA kerbals and debris keep their own rules. Every Recordings table row is still one recording: the section headers of the table (`docs/dev/design-mission-profile.md` 4.9) group rows, they never split one.

The boring-tail trim never trims the active vessel's recording at an in-flight commit after which the player keeps flying (the commit passes that recording to the pass, which holds its chain branch from the trim), so the next sample continues the same recording instead of opening a new segment across a trimmed gap (todo INFLIGHT-COMMIT-TRIMS-LIVE-TAIL).

**A ship stays on the replay for as long as someone of the flight is beside it** (2027-01-02, todo QUIET-SHIP-LEAVES-KERBAL). The boring-tail trim ends a ship's recording 10 s after the last thing it did, so that the real ship is there soon. It never does so while another recording of the same flight is still beside that ship: a kerbal on its hull, on its ladder or floating near it, or a ship that has just left it. Two witnesses, the later one counts (`RecordingOptimizer.RecordedBeside`): a Relative section naming the ship's recording, or an earlier piece of its chain; and, for a ship that ends coasting, a kerbal outside within 2.5 km of it by both recorded places (in time warp neither has samples, and the last place before it counts on). The second is for a kerbal no section ties to the ship: a section cannot name a recording younger than its own (the `TreeOrder` rule, Section 6.2), and the ship gets a younger one whenever another kerbal goes out or comes in. The ship then goes when they do, no sample sooner; one that is on rails by then has no near sample and its orbit is cut right there, so a probe let go in orbit becomes real once the ship has left it and not at the end of the mission. Kerbals, then whoever is recorded beside a ship, are trimmed before the ship, so a tug that idles beside an idle station and can be cut itself does not hold it, and a kerbal's own recording is held by nobody. Debris, another flight's recordings and a superseded attempt keep nothing. On the ground nothing is kept against a ship, and nothing needs to be: the real one stands where the replayed one stood.

*Example.* Bob goes out for ten minutes in orbit to look at the engines, and the flight ends with him outside. The ship did nothing in that time. On the replay it is there for all ten minutes, and ship and Bob become real together. Had he let go and drifted out of range after four minutes (2.5 km), the ship would become real then. Had Jeb gone out and in again meanwhile, nothing would change for Bob: the ship still stays for him.

The optimizer is wired into save/load (`ParsekScenario`), running merge candidates first (to clean up redundant same-environment boundaries), then split candidates (to break multi-environment recordings into per-phase segments with individual loop toggles). Split recordings share a `ChainId` for UI grouping — they appear as expandable chain blocks in the recordings window.

### 9A.6 Chain Segments Within Tree Recordings

> **Historical note:** Prior to v0.8.0 (T56), chain mode and tree mode were two separate recording strategies. Chain mode split eagerly at environment boundaries during recording; tree mode deferred splitting to the optimizer. T56 removed chain mode entirely — all recordings now use tree mode. The description below reflects the current (tree-only) architecture.

All recordings produce `Recording` objects (same class, no subclasses) with the same playback-relevant fields: `TrackSections`, `Points`, `OrbitSegments`, `SegmentPhase`, `SegmentBodyName`, `GhostVisualSnapshot`. Environment changes within a recording are tracked as `TrackSection` boundaries. The `SessionMerger` resolves overlapping data streams (active/background/checkpoint sources) by fidelity priority.

After commit, the `RecordingOptimizer` split pass (Section 9A.5) breaks multi-environment tree recordings into per-phase chain segments — separate Recording entries linked by `ChainId`, each with its own loop toggle. Split recordings carry both `TreeId` (for tree-level resource tracking) and `ChainId` (for UI grouping as chain blocks).

The `GhostPlaybackEngine` is completely mode-agnostic — it receives `IPlaybackTrajectory` interface references and has zero knowledge of chains, trees, or policy. This clean abstraction boundary means the engine could be extracted as a standalone library.

---

## 10. Looped Recordings

### 10.1 Principle

A loop repeats a recorded flight as ghosts. It never changes the real game. The player loops a whole mission in the Missions tab ([`parsek-missions-design.md`](parsek-missions-design.md)), or one recording row with its Loop setting in the Recordings tab (Advanced).

### 10.2 Where a Looped Ghost Is Drawn

A looped ghost flies its recorded path: body-fixed samples, recorded orbits, and Relative sections against the recorded path of their anchor.

One case follows a live vessel: a looped dock at another mission's station. In flight, while the recorded station is in the world, the approach is drawn against it (`LoopStationAnchor`, [`parsek-ghost-trajectory-rendering-design.md`](parsek-ghost-trajectory-rendering-design.md) 7.10.1). When it is gone, or the vessel there is another launch, the approach is drawn from the recorded body-fixed samples. The player is told nothing.

### 10.3 The Old Live-Vessel Anchor

`Recording.LoopAnchorVesselId` belongs to an earlier design in which every loop hung on a real vessel. No player action sets it. It is still loaded and copied for saves that carry it: such a loop is drawn only while its anchor vessel exists on the recorded body (`GhostPlaybackLogic.ShouldSpawnLoopedGhost`).

### 10.4 Per-Phase Looping

All recordings support per-phase looping. The optimizer split pass (Section 9A.5) breaks multi-environment tree recordings into per-phase chain segments post-commit. The result: separate Recording entries per flight phase, each with its own `LoopPlayback` toggle in the recordings window.

**Auto loop range**: When a recording's loop toggle is enabled, `ComputeAutoLoopRange` trims boring bookends (`ExoBallistic` orbital coasts, `SurfaceStationary` idle) to auto-select the visually interesting portion. This narrows the loop to the action phase without user intervention.

**Loop range fields**: The Recording carries optional `LoopStartUT` and `LoopEndUT` fields (default `double.NaN` = loop entire recording). When set, the engine's loop math (`TryComputeLoopPlaybackUT`) uses these bounds instead of `StartUT`/`EndUT`. The auto loop range sets these automatically; they are also available for manual customization.

**Architecture**: The `LoopStartUT`/`LoopEndUT` fields are exposed via `IPlaybackTrajectory`. `EffectiveLoopStartUT`/`EffectiveLoopEndUT` static helpers provide cross-validated bounds with inverted-range fallback. No modification to the `TrackSection` struct or the `GhostPlaybackEngine`'s core architecture — only the loop UT computation narrows its range.

---

## 11. Rendering Zones

### 11.1 The Floating Point Problem

KSP uses Unity's single-precision float coordinate system with the scene origin pinned to the active vessel. At large distances, positional precision degrades:

- At 100km: ~0.01m precision (acceptable)
- At 500km: ~0.05m precision (visible jitter)
- At 1000km+: severe jitter, unusable

### 11.2 Zone Definitions

`RenderingZoneManager` sorts every ghost by its distance from the active vessel, or from the watched ghost in watch mode:

| Zone | Range |
|---|---|
| Physics | 0 to 10 km (`FullFidelityRangeMeters`) |
| Visual | 10 to 120 km (`GhostVisualRangeMeters`) |
| Beyond | past 120 km |

The first zone is wider than KSP's 2.3 km physics bubble on purpose: engine plumes and smoke are visible from several km. The 2.3 km bubble still sets relative-frame anchoring and background sampling. For looks it decides only two things: which ghosts wear the full reentry fire, and which few stay drawn above 50x warp.

### 11.3 Ghost Rendering Rules

What is drawn follows the tiers of Section 11.4. A mesh appears and disappears at once, with no fade. The position always comes from the recording's own section at that time, whatever the zone.

### 11.4 Distance-Based Ghost LOD (replaced the soft caps)

There is no ghost-count cap. The original count-based soft caps (reduce fidelity, despawn
the oldest loops, collapse to an orbit line past a ghost count) and their settings were
removed in 0.8.1 (PR #226) in favour of a per-ghost distance LOD, so cost scales with what
is near the camera rather than with how many recordings exist. The thresholds live in
`ParsekConfig.DistanceThresholds.GhostFlight`; the per-frame decision is
`GhostPlaybackLogic`'s render-tier resolver:

| Distance from the active vessel (from the watched ghost in watch mode) | Tier |
|---|---|
| Under 10 km (`FullFidelityRangeMeters`) | Full fidelity: full mesh, part events, engine / RCS / reentry FX |
| 10 km to 50 km (`LoopSimplifiedMeters`) | Reduced: a coarse mesh silhouette, FX suppressed, part events caught up (no puffs) only when a part leaves or joins the vessel; full fidelity returns below 9.7 km (`FullFidelityRestoreMeters`, hysteresis) |
| 50 km and beyond | Mesh hidden; the ghost's logical playback, map presence and CommNet node continue |

A watched ghost (watch mode, 15.10) ignores the LOD and always renders at full fidelity.
Hidden-tier ghosts unload their built mesh and rebuild it from the snapshot shortly before
they come back into the visible tiers or before an imminent structural part event.

### 11.5 Map View

In map view, KSP uses double-precision coordinates. Parsek can display ghost positions as icons on the map regardless of distance, without jitter. Ghost orbital paths can be drawn on the map for the full duration of their recording.

---

## 12. Interaction with Pre-Existing Persistent Vessels

### 12.1 Core Rule

Parsek never modifies a real vessel's state directly. The only objects Parsek creates and controls are ghost vessels (raw Unity GameObjects) for playback, and replacement real vessels spawned at ghost chain tips (see Section 12.5).

When Parsek needs to prevent the player from interacting with a vessel during a ghost chain window, it **hides** the real vessel (despawning it and replacing it with a ghost) and **spawns a replacement** at the chain tip. It never edits the vessel's orbit, parts, resources, or crew.

### 12.2 Background Tracks of Existing Vessels

Parsek does not record a vessel outside the recording's tree. A pre-existing vessel (one launched before Parsek was installed, or by another mission) that comes into the physics bubble during a recording gets no trajectory and no recording of its own: the background recorder records only the tree's own members (`RecordingTree.BackgroundMap`: vessels that came from this launch through splits, docks and switch continuations), and has no foreign anchor source.

The one trace such a vessel leaves is as an anchor. On a final approach with no in-tree anchor in range, the active recorder may write a Relative section against the loaded foreign vessel (`ForeignAnchorSelection`; `ForeignAnchorSection.IsForeignAnchored`: `anchorVesselId` set, `anchorRecordingId` empty), naming it by pid with the launch guid kept on the recording's `FOREIGN_ANCHOR` node. Such a section also keeps body-fixed frames, and the non-loop engine, the anchor resolver and the Space Center and map paths draw it from those, so playback never needs the foreign vessel to exist or to be where it was.

No ghost is ever drawn for a vessel Parsek did not record; the real vessel, where it still exists, is its own visual presence.

A pre-existing vessel becomes a recorded one when the player flies it. A Tracking Station Fly, a Space Center marker Fly or a map Switch-To starts a standalone switch continuation recording for it (`SwitchSegmentBuilder.CreateSwitchContinuationSegment` with no parent), recorded as a promotion with no rewind save. That recording, and the tree it roots, have no launch to rewind to; Rewind to Launch and the Mission Rewatch hover say so with `RewindLauncher.FlewBeforeRecordingReason` when the line's start shows no launch (no launch site, a known non-Prelaunch start situation).

### 12.3 Merge Events with Existing Vessels

When a recording's vessel docks to a pre-existing vessel, the recording tree notes the merge with a `targetVesselId`. The ghost chain model (Section 12.5) resolves how this interaction is replayed when the player rewinds.

### 12.4 The Vessel Interaction Paradox

When a committed recording includes a physical interaction with a pre-existing vessel (e.g., docking to a station), a dependency is created: that vessel must be in a specific state when the ghost interaction occurs during playback. If the player rewinds and modifies the vessel before the recorded interaction, the timeline breaks.

**The Scenario (Three Timeline Runs):**

**Setup:** Station S exists in 100km Kerbin orbit (launched in earlier recording R0). S has one docking port and one probe core.

**Run 1 — Normal play.** The player launches vessel A and docks it to S, then commits this as recording R1.

| UT | Station S | Vessel A | What happens |
|---|---|---|---|
| 0 | real, bare | — | S orbiting from R0 |
| 1000 | real, bare | real | A launches, R1 recording starts |
| 1600 | real, combined S+A | part of S+A | A docks to S, R1 recording ends |

R1 is committed. It covers UT 1000-1600 and contains a MERGE event at UT 1600 targeting S.

**Run 2 — Rewind to UT 500.** R1 is committed and claims S via the merge event. S becomes a ghost until R1 resolves.

| UT | Station S | Vessel A | What happens |
|---|---|---|---|
| 500 | ghost, bare | — | Quicksave loaded, S is ghost because R1 claims it |
| 1000 | ghost, bare | ghost | R1 playback starts, ghost-A appears |
| 1600 | real, combined S+A | part of S+A | R1 playback completes, real S+A spawns |

This works. S is untouchable as a ghost.

**Run 3 — Rewind to UT 500 again (the paradox scenario).** R1 is still committed. The player launches a new vessel B at UT 800 and wants to dock B to S at UT 1200 — before R1 completes.

| UT | Station S | Vessel A | Vessel B | What happens |
|---|---|---|---|---|
| 500 | ghost, bare | — | — | Quicksave loaded, S still ghost |
| 800 | ghost, bare | — | real | B launches |
| 1000 | ghost, bare | ghost | real | R1 playback starts |
| 1200 | ghost, bare | ghost | real, wants to dock | **B cannot dock — S is a ghost** |
| 1600 | real, combined S+A | part of S+A | real | R1 completes, real S+A spawns. B can now dock. |

B cannot interact with S before UT 1600. After UT 1600, S+A exists as real and B can dock to it. A player who is elsewhere simply time-warps past the ghost window — zero gameplay cost in stock KSP (no time-dependent consumables). A player who already waits beside S uses the time jump (Warp to Real, Section 14.6) and is still beside it when it is real; under a normal warp the two would drift apart.

### 12.5 The Ghost Chain Rule

**When a committed recording contains a physical interaction with a pre-existing vessel, that vessel becomes a ghost from the moment the rewind quicksave is loaded until the recording completes and the final-form vessel spawns as real.** The ghost window starts at whatever UT the rewind loads — not necessarily UT=0.

If multiple committed recordings interact with the same vessel lineage, the ghost chain extends:

| Recording | Event | Ghost chain state |
|---|---|---|
| R1 | A docks to S at UT 1600 | bare-S ghost -> S+A ghost |
| R2 | B docks to S+A at UT 2000 | S+A ghost -> S+A+B ghost |
| Spawn | — | real S+A+B spawns at UT 2000 |

The real vessel materializes only at the tip of the chain — after the last committed recording that touches the vessel lineage completes. Parsek walks the full chain of committed recordings that reference a vessel's lineage to determine the spawn point.

**Chain walker algorithm:**

```
function ComputeAllGhostChains(committedTrees, rewindUT):
  claims = {}   // map of vesselPID -> list of {treeId, recordingId, branchPointId, ut, type}

  // Step 1: Scan all committed trees for vessel-claiming events
  for each tree in committedTrees:
    for each branchPoint in tree.BranchPoints:
      if branchPoint.Type in {Dock, Board, Undock, EVA, JointBreak}
         and branchPoint.TargetVesselPersistentId != 0:
        claims[branchPoint.TargetVesselPersistentId].add({
          treeId: tree.Id, ut: branchPoint.UT, type: "BRANCH_POINT"
        })
    // Also scan background recordings for ghosting-trigger PartEvents
    for each recording in tree.Recordings where recording is background:
      if recording has any PartEvent with ghosting-trigger type (not LightOn/LightOff):
        claims[recording.VesselPersistentId].add({
          treeId: tree.Id, ut: event.ut, type: "BACKGROUND_EVENT"
        })

  // Step 2: Build chains, sorted by UT
  chains = {}   // map of vesselPID -> GhostChain
  for each (vesselPID, claimList) in claims:
    sort claimList by UT ascending
    chain = new GhostChain(originalVesselPid: vesselPID, ghostStartUT: rewindUT)
    chain.links = claimList
    chain.tipRecording = find the Recording at the last claim's endpoint
    chain.spawnUT = chain.tipRecording.EndUT
    chain.isTerminated = chain.tipRecording.TerminalStateValue in {Destroyed, Recovered, Disassembled}
                         // GhostChainWalker.IsChainTerminatingTerminal
    chains[vesselPID] = chain

  // Step 3: Cross-tree linking — extend chains across trees
  for each chain in chains:
    tipRecording = chain.tipRecording
    tipVesselPID = tipRecording.VesselPersistentId  // PID of vessel at chain tip
    // Check if any OTHER chain claims this PID
    if tipVesselPID in claims and tipVesselPID != chain.originalVesselPid:
      // Merge into the existing chain for tipVesselPID
      extend that chain with this chain's links
      // The merged chain keeps the absorbed chain's claimed vessels: its tip ends them too,
      // so all of them are held back until the tip (a tug carrying a depot to a station)
    // Also check: does any BranchPoint in another tree have
    // TargetVesselPersistentId == tipVesselPID?
    // If yes, this chain extends through that tree.

  // Step 4: Compute final spawn points
  for each chain in chains:
    walk to the furthest link -> that Recording's endpoint is the spawn point
    chain.spawnUT = furthest link's Recording EndUT
    chain.tipRecording = furthest link's Recording

  return chains

function IsIntermediateChainLink(chains, recording):
  // True if this recording's EndUT matches a non-final link in any chain
  for each chain in chains:
    if recording's EndUT matches a link that is NOT the chain tip: return true
  return false
```

**A tree never claims its own vessels** (todo TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT). The background-event scan skips every recording whose pid is in the tree's root lineage (`GhostChainWalker.GetRootLineageVesselPids`): the root, its chain links, and the children of every branch point whose parent is a lineage recording, found by the branch point's parent recording ids and not only through the parent's `ChildBranchPointId` (a stage decoupled with the parent flying on is linked to the parent only that way when the parent later takes another branch point). An `InventoryTransfer` child is a foreign vessel and stays outside the lineage, so its claim above stands. The scan logs one Verbose `Background-event scan: tree=<id> left <n> recording(s) of its own vessels unclaimed` line when it skipped any. Three spawn-side rules back it up, each a rule of its own: a chain whose claimed vessel is the tip's own vessel, live in the scene with the same launch, once the clock is past the tip's last recorded UT with only a predicted tail ahead, is resolved and holds nothing, only when that identity is positive (both launch guids known and the same identity, and not this scene's fresh rollout; any doubt keeps the chain, `ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel`); the tree-leaf spawn pass skips a leaf an active chain holds, since the chain spawns it at its tip (`FindActiveChainHoldingLeaf`); and a terminal-orbit spawn at a UT inside the recording refuses when the recording's own orbit segment there is on another body (`VesselSpawner.ResolveRecordedBodyContradictingTerminal`). A vessel a chain holds out of the world is not one stock deleted: the stock-fate spawn gate and the touchdown / crash reconciler leave it alone, the held vessel counting for a recording only when its launch guid does not conclusively differ from the recording's (`GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain`). Lane TCO-1.

**Output:** A map of `{vesselPID -> GhostChain}` where each GhostChain contains: the original vessel PID, every claimed vessel it holds back (its own key first, then the key, launch guid and first claim UT of each chain folded into it by the cross-tree link), the ghost start UT, the ordered list of chain links, the tip Recording (which provides the spawn snapshot), the spawn UT, and whether the chain terminates (no spawn). This map is recomputed on every rewind and save load from the committed trees; it is never persisted.

**Outside the flight chain path.** Only the flight scene ghosts a claimed vessel (on every flight load, a Fly from the Tracking Station or the Space Center included, `ParsekFlight.RunSceneEntryTimelineSteps`, while the chain's spawn UT is ahead), and never the vessel of a live Re-Fly session: that one stays live and its chain stays active (`VesselGhoster.RemoveChainGhostExemptions`, a Warn backstop, since a later mission that uses a vessel seals its Re-Fly slot, rewind design section 1.8; todo REFLY-ACTIVE-VESSEL-DESPAWNED-BY-GHOSTER). A live vessel that only shares a claimed pid is not the claimed vessel and stays live too (todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY): KSP bakes the pid into the craft file, so after a rewind takes the claimed vessel out of the world a fresh launch of the same craft carries its pid. The chain key and every folded claim are held by launch identity (`ParsekFlight.SelectChainPidsToGhost`): a live vessel whose `Vessel.id` and the claim's launch guid are both known and differ, with no link row joining them, is another launch, and so is the vessel that rolled out fresh from the editor in this scene (`SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid`, the one fast path for a claim with no guid); each is logged `Chain vessel pid=<p> kept live: other-launch|fresh-rollout`, and its chain stays active. The Space Center and Tracking Station gate (GC-2, below) and the rewind hold read the same selection. An unknown guid on either side keeps the vessel held: every doubt seals for the same launch. Any other flight load onto a genuinely claimed vessel (an F9 to a quicksave flying it) still ghosts it, and then the player leaves FLIGHT for the Space Center with one screen message naming the vessel and the date it becomes flyable, the holding chain's spawn UT (`ClaimedPlayerVesselLeave`; the recommended option). The leave applies only when this load's chain feed ghosted the active vessel; it never runs during a Re-Fly, a rewind's or Re-Fly invoke's own load, or a Mission Rewatch, nor when another vessel became active; it waits while a command-seam step awaits completion, a tree restore runs or a Parsek dialog is open (at most 120 s, then it stays). It saves persistent.sfs and loads the Space Center as stock's pause-menu exit does, and the Space Center posts the message, since stock drops screen messages on a scene load. The Space Center and the Tracking Station do not, and a flight load past the spawn UT no longer ghosts the chain, so after a rewind or a load to before the claim the claimed vessel stays live there in its pre-claim form, under its claimed pid (the tip's own pid when the claimed vessel dominated the dock, a new one on undock when it did not, Section 12.8). When the tip's spawn UT then passes (the Tracking Station hand-off, the Space Center end spawn, or the flight leaf spawn), every live vessel carrying one of the claimed pids that end at the tip is replaced, not adopted or left beside the tip: each is removed with `Vessel.Die()` after its crew are taken off and set Available (no recovery, no funds, no ledger row) and the tip spawns once from its snapshot with its identity preserved (Section 13.3). A tip that ends several claimed vessels (a tug docks to a depot, then carries it to a station: the walker folds the station's chain into the depot's) replaces all of them and spawns as their recorded merged form, and flight likewise holds back every claimed vessel of a chain, its key and each folded claim, not only the key. The replacement needs two independent pieces of evidence, for every live claimed vessel: this session saw the playhead strictly before the tip's start (a rewind or a load), and the live vessel was last simulated in physics (`lastUT`) before the chain's last claim, which no vessel that went through every claim was. A vessel the player is flying or recording is never replaced, nor are the claimed vessels when a live vessel already matches the tip's own identity on a pid that is not one of them (the site adopts that one); a stale claimed vessel carrying the tip's own pid is replaced like the others. One live claimed vessel in doubt keeps all of them on the plain adoption. Claimed vessels are counted by live vessel, not by pid: a station claimed again under the new pid it took in a dock it did not dominate is still one vessel, its original pid the live one. A replacement never loses a vessel: they are removed only when the tip can spawn now (not abandoned, out of attempts, held by the terminal-orbit safety, without a snapshot, or retiring in the KSC exclusion zone, where 13.1 adopts the live counterpart), a removal that fails puts back the ones already removed, and if the spawn still yields no vessel every removed one is respawned from the snapshot taken just before its removal. Any doubt keeps the plain adoption. A plain Rewind-to-Launch now despawns the claimed vessel at the rewind in every scene, as this section and 20.3 describe (2026-10-22, todo CLAIMED-VESSEL-DESPAWN-AT-REWIND-OUTSIDE-FLIGHT): its OnLoad removes every vessel an active chain holds back from the rewind's world (`RewindVesselHold`), keeps the rewind save's copy for the flight hold ghost, and shows nothing for it outside flight until the committed flight's own ghost appears (owner ruling 2026-10-22). The stale-vessel replacement above stays for a world that still holds one (a load outside a rewind). Where a pre-claim vessel is still live outside flight, it cannot be disposed of there (GC-2): while the flight load would ghost it (the chain not terminated, its spawn UT ahead, the pid one `ParsekFlight.SelectChainPidsToGhost` returns), the Tracking Station's Recover and Delete and the Space Center vessel marker's Recover are greyed with the reason on their stock tooltips, and the stock handlers behind them refuse it (`ClaimedVesselDisposalGate`, `Patches/ClaimedVesselDisposalPatches.cs`). Recovering it would let the tip spawn its parts a second time and pay for them twice. Fly is greyed the same way (owner ruling 2026-11-30, `parsek-rewind-to-separation-design.md` section 1.8 rule 5: "Can you fly a sealed ship from the Tracking Station before its moment? -> No, grey out Fly"; todo FLY-GATE-CLAIMED-VESSEL): its fate is sealed on the timeline, a flight load would ghost it and leave the player in an empty scene, and any exemption would let them change or recover it while the tip spawns it again. The Tracking Station's and the vessel marker's Fly buttons are greyed with the same reason on their stock tooltips, and every stock save-and-index Fly to it refuses it on the same predicate (`ClaimedVesselDisposalPatches.RefuseFly`): `SpaceTracking.FlyVessel` (the button and the map-icon double click), `KSCVesselMarkers.FlyVessel`, the Space Center launch-site picker dialog's go-to button (`LaunchSiteFacility.ResumeFlightOnSite`, greyed there; the pad or runway building's own click offers it only in a Making History mission with vessel recovery prevented, where Parsek is inert), the stock alarm dialog's Jump outside flight (`AlarmJumpSwitchPatch`, its button hidden as for a ghost) and the Alarm Clock app's Switch To outside flight (`AlarmClockUIFrame.OnSwitchTo`, the same save-and-index Fly, greyed on the Jump's own decision with the reason on its tooltip). In flight the vessel is already ghosted, so the map Switch-To, the in-flight Jump and the app's in-flight Switch To never reach it. Stock's launch-site clear holds it the same way (GC-9): while it stands on the runway or pad, the launch-site warning in the editor and at the Space Center adds the reason, the editor's dialog offers no Recover, the Space Center's greys its Recover button, and neither recovers it or launches over it (`Patches/ClaimedVesselLaunchSitePatches.cs`).

**The chain's map stand-in waits for its vessel** (todo CHAIN-MAP-GHOST-BEFORE-VESSEL-BORN, 2026-12-20). The flight chain feed (`ParsekFlightSpawnHost.FilterAndGhostChains`) gives a chain whose tip is not landed a map stand-in (`GhostMapPresence.CreateGhostVessel(chain, tip)`, icon and orbit line at the tip's orbit). A chain's ghost start UT is its first claim, and for a background-event claim that is the claimed recording's start, the vessel's birth: a lander that separates from its carrier mid-mission does not exist before it. So the stand-in is built at once only when a claimed vessel of the chain exists (it stands in for something real) or the clock has reached the ghost start UT. A claimed vessel exists when it is in the scene, when the ghoster already holds it, or when a hold took it out of the world before the scene loaded: a plain rewind and the Discard Re-fly load remove every chain-claimed vessel from flightState at OnLoad (`RewindVesselHold.Holds`), and a Re-Fly invoke or its reload holds others (the host's invoke holds, the session marker's `InvokeHolds`), all of which the flight load re-registers only after the chain feed (`ResolveClaimedVesselExistsEvidence`); a claimed vessel also exists when a recording of it (its pid with a launch guid that does not conclusively differ from the claim's, in the effective set, with a span) started at or before the clock: the Re-Fly save scrub removes another slot's vessel from the save before the scene loads and no hold names it, yet it is in orbit until the mission that claims it (`ResolveClaimedVesselRecordedEvidence`, evidence `recorded`, todo CHAIN-STAND-IN-REFLY-SCRUBBED-VESSEL-UNBORN, lane CI-2), while a vessel born inside a mission has no recording before its birth; so a station a later mission docks to keeps its stand-in from the load on; otherwise it is deferred (`ResolveChainMapStandInDeferReason`, reason `before-vessel-born`, one Info line per chain) and the playback tick builds it once the clock reaches the ghost start UT (`CreateDueChainMapStandIns`, one `due` line), or drops it when the chain leaves the active set or the clock jumps past its spawn UT. Whether the chain is active, and the claimed vessel hold, are unchanged (`ShouldGhostChainAtUT`). Lane CSB-1. Player rule: *until another ship docks with it, a ship is on the map under its own name and on its own orbit.* So before the first claim the stand-in takes both from the ship's own last recording, not from the tip, which can be the ship that docks with it much later; the first claim removes that one and the tip's takes its place. Where no recording of its own left it in an orbit and the tip is another ship, nothing is drawn until the claim (`ResolveChainStandInRecording`, todo MAP-STAND-IN-NAMED-AFTER-THE-LAST-FLIGHT, 2027-01-02).

**The stand-in hides while the vessel's own recording shows it** (todo CHAIN-STAND-IN-BESIDE-RECORDING-GHOST, 2026-12-20). Player rule: one vessel, one icon. The stand-in on the tip's final orbit is the vessel only while nothing else draws it; while a recording of the vessel plays (its own ghost and icon are the vessel) or has its own ghost map vessel, the stand-in is gone, and it comes back once nothing has shown the vessel for half a real second (so a recording's map vessel replaced across a frame does not blink it). A recording is the vessel's when it is the chain tip, a piece of the tip's optimizer chain from the first claim on (the tip is the vessel's final form, a docked stack included), or carries the chain's pid with a launch guid that does not conclusively differ (`ParsekFlightSpawnHost.IsChainOwnRecording`); "shows" reads the effective recording set, so a superseded or Re-Fly suppressed recording shows nothing (`ResolveChainOwnRecordingShown`). The per-frame tick (`CreateDueChainMapStandIns`) hides a built stand-in (`hidden` line), holds a due one (`held` line) and builds a held one after the delay (`due` line). Example: in CSB-1 the lander is born at 451.2 inside its own recording, which plays until the tip spawn at 571.2, so the stand-in is never built; in a Duna 4 rewatch the lander's stand-in appears only in a stretch no lander recording covers. Lane CSB-1.

**Supply-route cargo in the tip snapshot.** The tip snapshot is captured when its mission is committed, so it carries every supply-route crossing that touched the claimed vessel up to the tip's end: deliveries into it, pickups from it, and debits of it as a route origin. A rewind (or a Re-Fly restore, or an in-session load back in time) to before the claim retires the route events after its cutoff, the reverted save restores the origin, and while the claimed vessel is held back the replayed crossings into it are blocked; spawned verbatim, the tip would hold cargo nobody paid for (owner ruling 2026-10-07: subtract it from the snapshot). Each retire (even one that removed no event) hands its removed events to `ChainTipRouteCargo.CaptureRetiredRouteCargo`, and an in-session load whose route reconcile finds nothing after its cutoff (an F9 at the Space Center) calls it with none, which keeps the cargo rows a committed, non-terminated tip carries (the row's route endpoint, read from the pre-rewind route store, or the vessel its writer resolved, is one of the tip's claimed pids or its own pid with a launch guid not conclusively different, and the row is no later than the tip's end), in `RetiredRouteCargoStore` (an additive `RETIRED_ROUTE_CARGO` child of the PARSEK scenario node, saved and loaded with the route store). Each row is tied to the one snapshot that carries it: its tag names the tree, the recording holding the snapshot, that recording's optimizer chain, the capture UT and a fingerprint of the snapshot's resource content, so a later tip of the same tree (a switch continuation flown on from the already adjusted station, a Re-Fly fork) gets none of it, while an optimizer split that moves the snapshot to its later half is followed through the chain. A row is also kept only when it is no later than the snapshot's watermark, the lowest retire or load-back cutoff seen since one first saw that snapshot: a row above it was created in a timeline that branched after the capture. Every site that makes a spawn copy of a recording's snapshot (the shared `VesselSpawner.BuildValidatedRespawnSnapshot(Recording, ...)`, `VesselGhoster`'s chain tip copy, the Space Center end spawn) passes the copy to `ChainTipRouteCargo.ApplyToSpawnCopy`: the rows tagged with that snapshot are undone latest first (a delivery removed, a pickup or origin debit added back), from the claimed vessel's own parts first (`GhostChainWalker.ResolveClaimedPartIds` at each claim), every tank clamped at zero and at capacity. A crossing the current timeline performed again (a cargo row back in the effective ledger, for example into the pre-claim vessel standing live at the Space Center) is paid again and left in; a replay is matched to a stashed crossing by route, stop, row type and nearest UT inside the snapshot's window, never by cycle id, which every rewind rebuilds from the kept rows. The committed snapshot is never changed. Stored parts follow the same rule and the same rows (owner, 2026-12-29, logistics design 10.6: the ship goes back to its state at that moment; `RetiredRouteParts.Undo`): a delivered part leaves the inventory it fills last, the claimed vessel's own parts first, and a part a run took is put back from the row's own copy of it, onto a stack with room and then into the first empty slot of the vessel's own parts. A part that is not there any more, or finds no slot, is counted as clamped in the log line, as a tank is. A row saved by 1.0.6 or older names no delivered part, so a rewind that was already made then takes out its fuel alone.

**Supply-route cargo in any end-of-recording snapshot** (todo END-SPAWN-SNAPSHOT-CARRIES-UNPAID-ROUTE-CARGO, owner ruling 2026-10-07). The same holds for an ordinary leaf whose own recorded vessel is a route endpoint (the route-fed vessel's own recording, for example a station flown on from the Tracking Station while a route delivers into it): its snapshot holds the crossings made while it recorded, and after a rewind it spawns from that snapshot. Each retire therefore also tags the rows to every committed final spawn segment (`GhostPlaybackLogic.IsFinalSpawnSegment`, not debris, spawnable or no terminal) whose vessel is POSITIVELY a stop or non-KSC origin of a committed or dormant route: pid equal, then the launch guids decide when both are known, else both root part flightIDs must be known and equal, never a bare pid (`ChainTipRouteCargo.IsPositiveEndpointMatch`; the row carries the endpoint's root part flightID). A recording that is already a chain tip keeps its one chain identity, and a spawn builds exactly one identity (`BuildSpawnIdentity`: the chain tip's, else the leaf's), so it is adjusted once. Tags, watermarks, fingerprints and the replay rule are the chain tip's. The capture UT of a snapshot is the recording's end before any tail trim: `RecordingOptimizer.TrimBoringTail` moves the end and the spawn earlier and keeps the snapshot, so the trim pass notes the pre-trim end against the snapshot's tree and fingerprint (`ChainTipRouteCargo.NoteTrimmedSnapshotCapture`, `CAPTURE` entries beside the stashed rows, only while a route exists) and every capture bound reads the later of the end and that note (`SnapshotCaptureUT`). A crossing in the trimmed tail is thus taken out of the early spawn copy and replayed live by the route after the spawn, paid once; a spawn that comes after such a replay leaves it in. The three copy sites above already carry every end-of-recording spawn (flight leaf, Tracking Station hand-off, deferred spawn queue, Real Spawn Control's warp, Space Center); `ChainTipRouteCargoTests.EveryVesselMaterializer_IsAKnownSpawnCopyOrRestoreSite` pins each production `RespawnVessel` / `SpawnAtPosition` caller so a new spawn path must choose.

**Fuel moved inside the vessel during a trimmed tail** (todo TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES, owner ruling 2026-10-25: accepted). A transfer that leaves the vessel's totals unchanged (crossfeed, the stock transfer menu, a docked pair's fuel transfer) is no witness for `TrimBoringTail`, so when it happens in a quiet tail the vessel spawns at the trimmed end with the commit-time per-part split: the totals are exact and only which tank holds what arrives early. No ledger value moves. Parsek records no per-part fuel layout to catch it, by choice: the cost would fall on every recording for a split no player tracks.

**A converter on a background vessel recorded only on rails** (todo TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES, closed 2026-10-31 by decompile, no defect). Such a recording carries no converter event (the on-rails init reads no part module), so its tail can trim with a drill or ISRU switched on. That delivers nothing early: an unloaded vessel runs no converter, and stock's `BaseConverter` catches up `now - lastUpdateTime` in slices once it loads, from the `lastUpdateTime` its module snapshot persists (decompiled KSP 1.12.5, the same fact `ConverterJumpPolicy` relies on). The end snapshot of a vessel unloaded through the whole recording therefore holds the resources of its last loaded frame and that frame's `lastUpdateTime`, wherever the trim puts the spawn, and the production of the tail arrives through the catch-up at the moment the spawned vessel next loads, exactly as without the trim. Only a loaded converter's snapshot holds production up to the snapshot UT, and that case keeps its tail through the `ConverterActivated` witness.

**Sealed fate (owner rulings 2026-11-30).** Everything this section ghosts is also sealed for Re-Fly: a vessel or kerbal a committed mission interacts with cannot be re-flown from an earlier Rewind Point, is a ghost after a rewind until the interaction's chain tip, and cannot be flown, recovered or deleted early. The full player-level rules, including rescued kerbals, the stranded vessel after a rescue, supply-route endpoints and contracts tied to a touched object, are in `parsek-rewind-to-separation-design.md` section 1.8. Taking a kerbal out of a pre-existing vessel counts as an interaction (this section's taxonomy already lists it). The chain walker builds no claim from it; the rewind vessel hold does (`RewindVesselHold.RescuePod.cs`, todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER, closed).

### 12.6 Ghosting Trigger Taxonomy

**A committed recording forces ghosting on a pre-existing vessel if and only if the recording contains a recorded event that changes that vessel's physical state.**

**Physical state changes (TRIGGER ghosting):**

*Structural:*
- Docking to vessel (MERGE)
- Undocking from vessel (SPLIT)
- Part destruction on a vessel that is already part of the recording's tree (docked, grabbed or adopted). A ship of another mission that is only hit: see Section 12.9.6
- Crew transfer to/from vessel (kerbal = vessel; boarding = merge, EVA = split)
- Claw/AGU grab (structural MERGE)
- EVA construction: part added to or removed from vessel (a stored part moved into or out of a foreign vessel's inventory, and a part attached to or detached from a foreign vessel in construction mode, are recorded on that vessel's adopted member, Section 4.12)
- Building a ship: a shipyard or launchpad mod took its parts from the base (recorded on the base's adopted member, Section 4.12)

*Orbital / positional:*
- Engine burns (changes orbit)
- RCS translation (changes position/orbit)
- Staging (fires decouplers, changes mass distribution and trajectory)

*Part state:*
- Deploying/retracting parts (solar panels, radiators, antennas, landing gear)
- Running/collecting science experiments
- Action group triggers that change physical part state
- Resource transfers (fuel, monoprop)

**Does NOT trigger ghosting:**

*Cosmetic:* toggling lights, animations without physical effect. A mod part whose lights are an animation clip is recorded as a deploy so that the replay shows it, and counts as lights here and in the no-op check of Section 5.4 when the clip, played on a copy of the part's model, moves nothing and changes a glow or a lamp (`LightOnlyClips`). A clip that cannot be read counts as a deploy.

*Observation:* switching focus to the vessel, switching focus away, camera movement, map view, recording the vessel's background trajectory, SAS mode changes, minor orbital perturbation from physics settling, a trailer hitch of Feline Utility Rovers that swings (`HitchBend`).

**The dividing line:** Would removing this event from the timeline leave the vessel in a different physical state than if it had been left alone? If yes, the event triggers ghosting. If no, it does not.

### 12.7 Looped Recording Interactions

Looped recordings that include interactions with pre-existing vessels follow a different rule:

- The **first run** of a looped recording is the real run — it follows the ghost chain logic described above. The vessel spawns as real at completion of the first run.
- **All subsequent loops** are purely visual. Ghosts appear and disappear on the loop cycle. They do not affect gameplay, do not spawn real vessels, and do not extend the ghost chain. In a mission that overlaps itself the cycle is each copy's own: a copy ends at its own recorded (or trimmed) end, exploding there once when the recording ended Destroyed and just going otherwise, and the next row's copy carries on (owner ruling 2026-11-24, PR #2827; `parsek-missions-design.md` section 7.2, with the watch camera at an end).

**A looped replay never offers to become real** (owner, 2026-12-23). The player-level rule: *only the original flight turns into a real ship; a looped mission's copy, a supply route's ship and a looped recording's later runs are replays, and nothing in the game offers to spawn them. They can still be set as target, focused and watched.* The Tracking Station popup's Warp to Spawn is greyed on such a ghost and its text reads `Recording: looped replay`; Real Spawn Control lists it like any ghost beside the player, with the word `Never` and this reason (owner, 2026-12-31), its Warp is never live, and the nearby notice and Warp to Next Spawn pass it over, also when the recording's own end is still ahead. One predicate answers for both, `GhostPlaybackLogic.IsLoopReplay`: a member of a live loop unit, or a Recordings-tab loop past its first run. The first run keeps both offers until it ends, also while later copies already fly beside it: each copy is judged by its own cycle.

**Definition of "first run":** The first chronological playback of the recording after its commit point. If the recording was committed at UT=1000, the first playback spanning UT=1000 to 1600 is the real run. If the player rewinds to before UT=1000 and fast-forwards again, the playback starting at UT=1000 is still the first run — "first" is defined by the recording's timeline position, not by how many times the player has rewound. The real run always corresponds to the recording's original UT span. Every subsequent loop iteration is visual only.

**A chain with a looped phase keeps its first run real** (operator ruling 2026-09-27: the per-recording Loop toggle is visual only). Looping ONE phase of a chain (a single chain segment's own loop toggle) does not turn the whole chain into a replay and changes no career state. The chain's first run is the real run: its tip spawns once, when the first run reaches the end of the tip segment, and every later loop replay is ghost-only (the tip's `VesselSpawned` / spawned-pid dedup, exactly as for a standalone looped recording). Mid-chain segments never spawn, looped or not; each scene's chain-tip gate refuses them. So `ShouldSpawnAtRecordingEnd` has no "chain looping" refusal, and the crew side's final-segment notion (`IsFinalSpawnSegment`, used by the KSC end-of-flight retirement) agrees. A looped tip reaches the spawn through the loop first-run seams below; a non-looped tip of a chain whose earlier phase loops reaches it through the ordinary past-end completion. The spawn logs `Chain loop first-run spawn:` once per recording. The crew side follows (`KerbalsModule.ProcessAction`, `CrewRecoveryReservationClose`): a looped segment elsewhere in the chain changes no hold, so a Recovered end frees the crew at its EndUT, an Aboard / Unknown hold ends at a split handoff, a recovery or a KSC retirement, and a death follows the stock respawn (this retires the 2026-09-26 looping-chain-death rule). The looped segment's own crew rows hold like any segment's: a looped recording, standalone or in a chain, holds its crew for its real first run exactly like a non-looping recording, and the loop replays reserve nobody (LOOP-RECORDING-CREW-NEVER-RESERVED, 2026-10-01). Only the looped segment replays on a loop: every other segment of the chain shows its ghost, and draws its map line, exactly as if nothing looped, so only after the player went back to it, and never on its predicted end beside the ship it predicts (2026-12-23, replacing "every segment of a looping chain renders regardless of the history scope"). One rule answers this for FLIGHT, the map, the Space Center and the Tracking Station: `GhostPlaybackLogic.ResolveReplayScope`. A mission loop over a chain-split tree sets no per-recording toggle, so it was never affected. A Rewind-to-Launch still keeps a chain target's vessel blocked (#573 lifts only standalone targets).

**The first run of a mission loop plays as a normal ghost** (operator ruling 2026-09-24). A mission loop's copies start at its phase anchor: the UT the loop was enabled at, never earlier than the recorded span's end (`MissionLoopUnitBuilder` step 7b-i), or later when the periodicity phase lock snaps it to a launch window. Before the first copy launches no copy exists, so each scene publishes only the loop units that are live at the current UT (`LoopUnitSet.LiveAt`, via `MissionLoopUnitBuilder.ResolveLiveUnits`) and a unit before its first copy is left out. The first copy launches at the anchor, except on a re-aim loop with the launch hold (`docs/dev/design-reaim-launch-hold-seam.md` section 3.6): there it lifts off its launch advance earlier, never before the recorded span's end, and the unit is live from that launch (`GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT`). Its members are then ordinary recordings in every scene (flight engine, Space Center, Tracking Station, map presence, the watch camera), so the first run is drawn exactly like a non-looping recording and its end takes the ordinary completion and spawn. From the first copy's launch on the unit owns the members: the engine rebuilds the slot's ghost for loop cycle 0 (an ordinary ghost carries no loop cycle), so there is never a second ghost. A clock that jumps straight past the anchor never ran the ordinary path; for that case the loop first-run spawn seams (`TryQueueLoopFirstRunSpawn` in flight, `TryLoopFirstRunSpawnKsc` at the Space Center) still spawn the first run once.

### 12.8 Undocking Scenarios

Undocking follows the same ghost logic as docking. If R1 involves undocking a module from S (a SPLIT event), S's physical state changes. Therefore S is a ghost until R1 completes, at which point S spawns as real in its post-undocking form (fewer parts). The undocked module also spawns as a separate real vessel. Both products of the split are independently subject to ghost chain rules. If a later committed recording docks something to the undocked module, that module's ghost chain extends independently.

**Which half is the claimed vessel.** The chain walker finds the tip by walking from the last claim to a leaf, and at every split it follows the CLAIMED vessel by its parts, not by its vessel pid. The pid does not track the vessel: a dock keeps the dominant vessel's pid (`Vessel.GetDominantVessel`: higher vessel type, then mass) and an undock gives the departing half a new pid, so after a heavier visitor docks and leaves, the station is the half with the NEW pid. Part persistentIds survive both, so the walker reads the claimed vessel's part set from snapshots the tree already holds (its own recording when it is in the tree, else the merged recording's parts minus the docking partner's) and takes the child that holds those parts; when several children do, the one keeping the current pid (KSP's root-part side), else the one holding most. With no part snapshot (on the claimed vessel, or on the child keeping the current pid) it falls back to the child keeping the current pid. Implemented in `GhostChainWalker.ResolveClaimedPartIds` / `SelectWalkChild`.

**The tip is the last optimizer segment.** The optimization pass (Section 9A.5) cuts a recording at environment and body boundaries into chain segments: the first keeps the recording's id (and so stays the child of the branch point that started it), and the last one carries the vessel snapshot, the terminal state and the branch point that closes the recording. Wherever the walk finds the vessel ending in a recording (no child branch point, or a breakup-continuous one it flew past), it goes on to the last segment of that recording's chain (`EffectiveState.ResolveChainTerminalRecording`, the same hop the Rewind Point slot walk takes) and continues from there. The chain's tip, spawn UT and termination are therefore read from the segment the tip spawn uses, and an earlier segment is never a leaf (`GhostChainWalker.WalkToLeaf`, `IsTreeFullyTerminated`).

**The tip follows a Re-Fly.** A Re-Fly replaces a vessel's flight from a Rewind Point: it cuts the slot's recording at the rewind into a HEAD and a TIP on one optimizer chain, and on merge every recording of TIP's subtree gets a supersede row naming the fork, which no branch point lists as a child. So wherever the walk hops (the child it picks at a branch point, the hop to a chain's last segment) onto a recording a supersede row names, it goes on to the recording that replaced it (`EffectiveState.EffectiveRecordingId`, nested Re-Flies included) and continues from there: the chain's tip, spawn UT and termination are the fork's, and the fork is not suppressed as an intermediate link of the flight it replaced. The hop is taken only when the replacing recording is in the same tree (supersede rows are tree-scoped) and continues the vessel the walk follows: it holds one of the claimed vessel's parts, or, without part data, carries the replaced recording's pid and launch. A row on another vessel of the replaced subtree (a stage it dropped, the merged vessel of a dock it made) names a fork that does not carry the claimed vessel, and the walk stays where it was. A claim made by a dock or undock that only a replaced flight recorded is still counted (todo CHAIN-CLAIM-FROM-SUPERSEDED-RECORDING).

### 12.9 Edge Cases

**12.9.1 - Vessel destruction terminates the chain.** If R1 docks with S (so S is part of R1's tree) and S is then destroyed, the ghost chain terminates with no spawn. Ghost-S plays the crash, then disappears. A surviving piece with a controller spawns as a real vessel at its final recorded position. Surviving debris comes back as real debris (Section 13.1, owner ruling 2026-12-01). For a ship that is hit or destroyed without a dock, see Section 12.9.6.

**12.9.2 — Spawn-point collision.** At a chain tip, a real vessel spawns at the ghost's position. If the player has parked another vessel at that position, the spawn could cause physics overlap. Resolution: bounding box overlap check at spawn time. See Section 13 (Spawn System) for full details.

**Full spawn collision sequence:**

| Step | What happens |
|---|---|
| UT reaches chain tip | Bounding box overlap check. A landed or splashed tip then goes to the spot beside its place, one in orbit a little along its orbit (13.4, 13.7), like any other ship. With no such spot: spawn blocked, the tip's ghost is held past its end and continues on its propagated orbit (or holds its landed pose). |
| While blocked | The ghost is drawn at its propagated position every frame; the place, and the spots beside it, are asked about again every 5 seconds of real time, sooner when a vessel leaves (`SpawnPlaceWait`), with no time limit. |
| Overlap clears | Spawn real vessel at ghost's current propagated position (or beside it). Ghost destroyed in the same frame. |

**12.9.3 - Independent ghost chains.** If R1 docks A to S1 and R2 docks B to S2, both chains are independent. The player must wait for both to resolve before interacting with S1 or S2.

**12.9.4 — Recording scope and vessel claiming.** A recording is tied to its vessel controller. A recording does NOT claim a pre-existing vessel merely by switching focus to it. Each vessel has its own separate recording timeline. When the player switches control to a different vessel during a recording session, they are switching to that vessel's own recording chain. A recording can only claim a pre-existing vessel through physical interaction (Section 12.6). If the player only observed a vessel without physical interaction, that vessel remains real after rewind.

**12.9.5 — Intermediate spawn suppression and ghost visual transition.** When a ghost chain has multiple links (bare-S -> S+A -> S+A+B), Parsek suppresses the spawn at intermediate points. At UT 1600, R1 completes and would normally spawn real S+A, but R2 claims S+A's controller (docking B at UT 2000). Parsek detects this: the controller that would spawn is referenced by a later committed recording. The spawn is suppressed, S+A continues as a ghost, and only S+A+B spawns at UT 2000. Rule: before spawning a real vessel at a chain link, check whether any committed recording further down the chain claims that vessel's controller.

**Ghost mesh transition at intermediate links:** When ghost-S reaches R1's completion UT and the spawn is suppressed, the ghost's visual must change from bare-S to S+A (the post-merge form). The mechanism: destroy the current ghost GameObject (bare-S mesh), create a new ghost GameObject from R1's endpoint VesselSnapshot (which contains the S+A part layout). This is a visual transition only — the ghost remains a ghost. The new ghost continues on the chain using R2's trajectory data.

**12.9.6 - Cross-perspective interaction attribution.** A recording is of vessel B. During that recording, B collides with station S and breaks off S's solar panel. The damage belongs to S's own timeline and is a ghosting trigger for S. Parsek records only the vessels of the running tree and S is not one of them (Section 12.2), so S gets no recording of it: a ledger row names what it lost.

*When S is lost outright* (2026-12-23, S2-G1): a ship that was destroyed stays destroyed; after a rewind it is there, as a ghost, until the moment it was lost. S is a ship a committed recording left in the world, and the flight running when it dies does not record it. The rules for the player:

1. A ship is lost when no piece of it that has crew or a command part is left. A ship whose piece lives on is not lost. When the last such piece leaves the world, in the same stay in flight, a later one or outside flight, the ship is lost then. Until then it is not put back beside its piece.
2. The loss belongs to the ship that caused it: fly that ship again and the loss counts only if it happens again. Flying another ship of that flight again changes nothing about it.
3. A lost ship is lost in every save, also when the save holds an earlier copy of it than the one that was destroyed. In a save from between the damage and the loss it stands as its pieces: after a rewind to there each of them is a ghost until the loss, and then it is gone (2027-01-01).

- *What is written.* `onVesselWillDestroy` ends in `ParsekScenario.NoteRecordedVesselLost`: one `VesselDestroyed` game-state event per committed recording S continues, tagged to the recording of the ship that did it. That recording's commit turns it into a `VesselDestroyed` ledger row: `recordingId` is the ship that did it, `lostRecordingId` the recording of S. A stock revert or a dropped flight never files it; with no flight at all the row is written at once, untagged, and a revert takes it back with the flight's other untagged rows (never in a Re-Fly session).
- *Which ship did it* (`RecordedShipLosses.PickCause`). Of the running tree's ships, the active one and the ones recorded in the background, the one nearest to S or to a piece of S at that moment, nearest part to nearest part, within 300 m. A ship of the tree that was destroyed in the last 10 s counts with the distance it had then. Debris counts as the ship it broke off (`ParentAnchorRecordingId`), because a Re-Fly of that ship decides again what its debris hits, and the debris of a background split is not in that Re-Fly's replaced set. A kerbal on EVA is no candidate. Nobody within 300 m: the recording the player controls. A tree that awaits its merge (the flown ship is gone and only debris was left) is still the running tree here: with nothing recording, its loss is tagged to its nearest ship, else to its active or root recording, and is filed or dropped with it.
- *Whether it is lost* (`RecordedShipLosses.PieceStands`). When a root part dies, stock first splits every child off as a vessel of its own and then ends the vessel, so S reads as destroyed while its crewed habitat stands. Every piece that comes off a ship the flight does not record (`onPartDeCoupleNewVesselComplete`) is noted with its parts that have crew or a command module. While one of those parts stands, loaded or not, nothing is written and a put-back S keeps its spawn claim, so it is not put back beside its own piece; the first frame in which none stands writes the loss, once, for the nearest ship of all those moments. The save keeps the damaged ships (2026-12-30, `DamagedShips`, node `DAMAGED_SHIPS`, additive): the ship and the parts that are its pieces, so a later stay in flight goes on where this one left it. A piece that is destroyed, recovered or terminated outside flight counts as gone too (`ParsekScenario.NoteDepartureCore`). The rows say what is in the save's own world, so every load takes the loaded save's (`LoadReconcilePolicy.DecideDamagedShips`), and the spawn policy never puts S back while a row names it.
- *A rewind to between the damage and the loss* (2027-01-01). No recording is of the piece, but the landed save's row names its parts, so the loss of S is a claim on every vessel of the landed world that is a piece of it (`DamagedShips.ShipOfPiece`, `ReFlyInvokeHold.CollectPieceLossClaims`), for a rewind, a stock revert and a Re-Fly start alike, and for a piece that was held already. A vessel with a command part that is none of S's pieces (a tug docked to one) is more than a piece and is not taken away with it. A piece that left the world before the loss (recovered, for example) has a date of its own (`UnrecordedDepartures`) and is a ghost until that one. What stood in the world just before the rewind can be the wreck of the held piece, under the same number: a held ship counts as there, so the wreck is not copied back beside it (`ParsekScenario.CollectHeldShips`, verdict `Held`). While the loss of S is still ahead S stands, whatever a saved flight does with its pieces meanwhile (`DamagedShips.IsLostLater`), and so does a piece that is held for another reason (`RewindVesselHold.AnyPartWaits`), so no loss is written at the landing; when the hold ends, the loss is not written a second time if a saved flight has it already (`ParsekScenario.IsLossSavedAlready`). The loss of a flight that is being flown again does not count as saved.
- *What it does.* The row counts as removal evidence for S exactly like a Tracking Station termination: S is never spawned again, the crew that died with it is away for the respawn time (game actions design 9.3), its spawn claim ends without counting a spawn death, and a rewind to before the loss holds S as a ghost until it (not met today, see todo DESIGN-REVIEW-2026-12-23, when the rewind goes back to before S's own flight: between the end of S's replay and the loss a landed S shows no ghost, the same as for a later recovery). While the flight still awaits its merge, S's spawn claim is kept and nothing is put back. A save is searched for S by the pid and launch guid the row carries and by S's own recording (`VesselLaunchIdentity.LiveVesselIsShipOfRecording`): Parsek gives a ship it puts back a new pid and guid, so an older save can hold the first ship when a copy was lost, or the reverse. A rewind clears the spawn pid; the spawn's link row still names the copy, for the holds, the restored-world pass (Section 4.12) and the next loss alike.
- *Re-Fly.* The row belongs to the ship that did it. While that ship is flown again its loss does not count from the rewind point on, so S stands there and can be hit or missed; the merge retires the row, and a new hit writes a new one. A loss a kept flight causes holds S during the session as any other later use does, and so does damage by one (2026-12-31): S leaves the world at the start and is put back at the last hit without the lost parts, during the attempt or after it.

*When S is damaged and stands on* (2026-12-30, S2-G1): a ship another flight broke parts off stays without them; after a rewind it is there, as a ghost, until the hit, and then the real ship stands there without those parts. The rules for the player:

1. The hit takes the parts that died or broke off, with everything that hung on them. What stands on is the ship.
2. Several hits: S is a ghost until the last one, whole as its recording shows it, and then comes back without all the lost parts.
3. The damage belongs to the ship that did it, as a loss does: revert or drop that flight and it is gone; fly that ship again and it counts only if it happens again.
4. Any other later use of S comes first: when S is flown, docked to, recovered, terminated or lost later, that decides when S is a ghost and what comes back.
5. A kerbal who died in a lost part is dead for the respawn time, as with a lost ship. Everybody else aboard stays aboard.

- *What is written.* `RecordedShipLosses` hears `onPartWillDie` (a dying part, its subtree still attached) and `onPartJointBreak` with a force above 0 (a part torn off; undocking, decouplers, EVA construction and the children of a dying part raise it with 0 or not at all) of ships the running flight does not record. A crash takes many parts over several frames, so `RecordedShipDamage` gathers one ship's parts until 0.5 s pass without another one, or until the scene ends, the game is saved or a flight is committed. Then `ParsekScenario.NoteRecordedVesselDamaged` files one `VesselDamaged` event per committed recording S continues, at the UT of the first part, tagged as a loss is. Its row carries the lost parts' flight ids, each as it was in the world and as launched. If S ends in that moment, only the loss row stands.
- *What it does.* The row is no removal evidence. `GhostPlaybackLogic.DamagedLaterAtUT` gives the last hit while nothing else decides S: S's ghost waits until then and its end spawn is refused until then (`TryRejectSpawnBeforeDamage`), in flight, at the Space Center and in the Tracking Station. While it waits S is seen there as well, near the Space Center and off its launch sites (14.1). The spawn copy then loses the parts (`ShipDamage.ApplyToSpawnCopy`, `SnapshotPartRemoval`); the stored snapshot stays whole. A rewind to between S's end and the hit finds the real S in its save. When S's own flight still plays again (an earlier rewind had put S back), that copy is taken out and the end spawn waits as above. Otherwise S is held with a damage claim (`ReFlyInvokeHold.CollectDamageClaims`, `RewindVesselHold.RescuePod.cs`), put back at the hit without the parts, and its recording is told that its ship stands, so the end spawn brings no second one. When several flights flew S (one docked to it and left), the hold is told by the one that ends last, which owns S's end. A hold is not carried over a rewind to before the flight that owns S's end: that flight shows S again, and its end spawn waits for the hit. A save from after the hit that does not know the flight which did it holds a whole S: the parts are taken off it at the load (`RewindSpawnScope.ResolveStaleDamage`).
- *When the parts cannot be taken out* (the snapshot's root part is among them, or its part list does not read), the whole ship is put back, with a warning in the log.
- *Not covered:* a piece that broke off with living crew or a command part aboard and still stands (S comes back whole, with that piece; one log line); the pieces themselves, which no recording is of; a part that breaks without leaving the ship (a solar panel's glass, a tyre); a ship whose root part died while its crewed piece stands.
- *What is no loss.* A ship whose root part survives (stock keeps the vessel; the wreck keeps the claim), one of which a piece with crew or a command part stands, a ship the running flight records itself (its own recording ends Destroyed), a placed ground part, debris, and a ship Parsek put back that breaks up of the spawn itself: within 5 s of its first moment under physics (`VesselSpawner.SpawnDeathWindowSeconds`), less when another vessel was already closing in on it. That is a spawn death for every flight that recorded S, whichever of them put it back; it is put back up to three times (`VesselSpawner.MaxSpawnDeathCycles`). At the Space Center and in the Tracking Station (2026-12-28) no ship is under physics, and stock first checks a new one 25 frames after it was made (decompiled `Vessel.CheckKill`). So there a loss is a spawn death only within 5 s of the moment Parsek put the ship back, or in time warp at that first check (`PutBackShips`). A ship lost later there, for example on a moon its orbit meets, is lost like any other.

**12.9.7 — Single recording with vessel separation.** R1 launches vessel A. A separates into A1 and A2. A1 docks to S1, A2 docks to S2. The DAG handles this naturally — the chain walker follows edges through split/merge nodes. S1 and S2 are ghosted independently.

**12.9.8 — Vessel recovery terminates the chain.** R1 deorbits S and the player recovers it. On rewind, ghost-S plays the deorbit trajectory. At the chain tip, nothing spawns — the vessel was recovered. The game actions system credits recovery funds through the normal earning-action pipeline.

**12.9.9 - Spawn queue and time warp.** When the player time-warps past a ghost chain tip, spawns are deferred to warp exit. All vessels whose chain tips were crossed during warp spawn as real on warp exit. A waiting spawn does not block warp (Section 13.8).

**12.9.10 — Self-protecting property.** The ghosting model is self-protecting by construction. Once R1 is committed and claims S, S becomes a ghost. A ghost has no physics, no colliders, no docking ports — the player cannot create a second recording R2 that also modifies ghost-S. The only way to interact with S again is to wait for the chain tip spawn. This guarantees all recordings modifying a vessel lineage are naturally ordered — no branching conflicts are possible.

**12.9.11 - Asteroids, comets, and debris (owner rulings 2026-11-15).** An asteroid or comet ("rock": vessel type SpaceObject, part PotatoRoid / PotatoComet) is recorded only from the moment the player's vessel first grabs it with the Klaw (AGU, `ModuleGrappleNode`): the grab is a Dock-type merge branch point with transfer kind Grapple, from then the rock is part of the ship's recording, and it becomes real again at that recording's tip. A rock the player lets go of gets its own recording from the release (a branch of its own, never debris) and becomes real at its tip, also when the ship that lets it go is not the one being flown (`BackgroundRecorder.IsKnownToHaveLeft`). A released rock is never a Re-Fly slot: releasing a rock alone authors no Rewind Point, and a ship that carries a rock and separates from another controllable vessel still counts as controllable (`ParsekFlight.IsReFlyControllableVessel`; `parsek-rewind-to-separation-design.md` section 1.5).

**12.9.12 — Surface base position drift.** KSP's procedural terrain can shift by a few meters between sessions. The terrain correction system (Section 13.6) handles this via recorded ground clearance, terrain raycast at spawn time, and physics settling.

**12.9.13 — KSP load vs Parsek rewind.** On any save load, Parsek re-evaluates all ghost chains using the loaded save's committed recording set and current UT. If the loaded save predates a recording's commit, no ghost chain exists. If it postdates the chain tip, the vessel is already real.

**12.9.14 - Ghost visual identity.** A ghost looks like the real vessel in the flight view and carries no label there. On the map and in the Tracking Station it is named `Ghost: <vessel name>`, and the state of its chain is in the hover of its Recordings row. EVA kerbals pass through ghosts without interaction - the kerbal clips through the ghost mesh.

### 12.10 Fallback: Real Vessel Missing

If a recording references a pre-existing vessel that no longer exists (destroyed, recovered, deorbited since the recording was made):

- A vessel of the recording's own tree has its own recording and plays as a ghost. For any other vessel nothing is drawn (Section 12.2).
- For merge events: the ghost reaches the merge point and despawns. The merge target's absence is logged.
- For a looped dock at another mission's station: the approach is drawn from the recorded body-fixed samples (Section 10.2).

---

## 13. Spawn System

### 13.1 Spawn at Recording End

When a recording reaches its end UT, Parsek checks whether to spawn a real vessel:

- If the vessel doesn't exist in the game world, spawn it from the recording's snapshot.
- If it already exists (from the quicksave), skip — the ghost just despawns.
- If the flight ended parked in the KSC exclusion zone, retire it: no vessel (see below).
- If its snapshot has parts this install lacks, leave it away until they are installed (see below).
- On revert, spawn state is reconciled after vessel stripping (see Section 13.11).

Looping recordings spawn their vessel at the end of the **first** playthrough. Subsequent loop cycles are visual-only ghosts.

**KSC end-of-flight retirement** (for a flight committed since 1.0.7 the whole launch site counts, a runway from end to end, see the table below; operator ruling 2026-09-23; the runway's start spot, owner ruling 2026-12-22). The player-level rule: *a flight that ends where it was launched from, still on the launch pad or still on the spot of the runway where a plane is rolled out, is put away at its end: no ship is left there and its crew is free.* A recording whose vessel ENDS its flight parked in the KSC exclusion zone has ended its flight and is retired: it never becomes a real vessel, in any scene (flight, Space Center, Tracking Station), and its ghost is not held for spawn retries. The zone is the two 50 m circles of #170, around the launch pad centre and the runway's start spot, where stock puts a runway launch (`SpawnCollisionDetector.DefaultKscExclusionRadiusMeters`), plus one circle per other launch site the game lists (see "Which launch sites" below); a plane stopped mid-runway is outside it and, from a flight saved before 1.0.7, spawns normally, at the Space Center. Stock rolls a plane out further east while the runway building is at its first level (150 m) or its second (119 m); such a spot counts for a flight whose first recording began on it, whatever level the runway has now, and for no other: on a fully built runway it is mid-runway, so a plane that taxied or landed there spawns normally (2026-12-23, `LaunchSiteExclusionZones.WithOwnRunwayStart`, stock KSC position only). The predicate is `SpawnCollisionDetector.DecideKscEndOfFlightRetirement`: a non-EVA vessel, an effective terminal of Landed or Splashed (the stamped terminal state, or for an un-finalized recording its snapshot situation, where PRELAUNCH maps to Landed), on the body that circle stands on, whose end position (the position the spawn would use: the vessel snapshot's lat/lon, or the trajectory endpoint for EVA and breakup-continuous recordings) lies inside a circle. When that position is the snapshot's, the recording's resolved trajectory endpoint must lie inside a circle too (operator edge-case ruling: parked for a while, then moved, is no conflict), so a stale start-of-flight snapshot on the pad of a flight that ended elsewhere is not retired; a dropped in-memory snapshot is re-hydrated from its sidecar before the decision, exactly as the spawn gate does, so the spawn side and the crew side read the same position. Only the FINAL stop of the whole flight counts: the rule applies exactly where an end-of-recording real spawn would otherwise be attempted (a spawn-eligible final segment, chain tip or tree leaf), so a vessel that sat on the pad and then drove or flew off, in the same recording or through a later chain or switch-continuation segment, is not retired, and neither is an intermediate chain link or a non-leaf segment that happens to end on the pad. Every end-of-recording spawn entry point (the flight completion and warp flush, tree leaves, the Space Center, the Tracking Station hand-off, and the chain-tip spawns in flight and during a time jump, which also close the retired chain and remove its map ghost) calls `VesselSpawner.TryRetireEndedFlightAtKsc` after its source-vessel adoption check (a real counterpart that still exists is adopted, never retired) and before any spawn route: it settles the recording as spawned with no vessel (`VesselSpawned` and `SpawnAbandoned` true, spawned pid 0, the same transient state an abandoned spawn uses, which a rewind or revert resets) and logs one Info line, `[Spawner] Spawn RETIRED for #N (Name): flight ended within KSC exclusion zone (pad|runway) - no vessel lat=... lon=... body=... terminal=... rec=...`. The kerbals aboard are freed at the recording's EndUT as if recovered (see `parsek-game-actions-and-resources-recorder-design.md` 9.3); no recovery funds and no ledger row. A kerbal (crew or tourist) the committed timeline records as recovered from that flight is freed at that recovery instead.

**No ship stays on a launch site** (owner ruling 2027-01-02: "force the player to acknowledge and recover that vessel to clean up the pads and runway so no ghost are left there and no chance of spawning a real vessel later.. i prefer a simple rule which prevents any issues down the line"; todo RUNWAY-SHIP-RETURNS-BEFORE-A-TAKE-OFF). As a player rule: *the launch pads and runways are for launching. A ship you leave on one is asked about when you come to the Space Center: Recover it, or Fly it away. A ship you did not answer for, because you rewound straight out of its flight, is put away at the end of its replay. None becomes real there while you are flying.*

| Case | What happens |
| --- | --- |
| You leave a flight, or the Tracking Station, for the Space Center, or load a save there, and a ship or kerbal stands on a launch pad or anywhere on a runway | The dialog asks, one ship at a time: Recover or Fly. It cannot be closed otherwise |
| Recover | Stock's own recovery, the Space Center marker's: funds, science, crew, contracts, and the recovery of that flight on the timeline. After a rewind its replay ends and it is gone, as for any recovered ship |
| Fly | The marker's Fly, with its gates. Coming back, the dialog asks again |
| You rewind, start a Re-Fly or discard one, or a Mission Rewatch or a teleport test comes back | No question on that arrival; the next ordinary one asks. A ship that comes back during that visit is asked about |
| You come back from the editors | No question: they are reached only from the Space Center, which has asked already |
| A Re-Fly, a merge or a rewatch is under way | No question |
| `Warp to time` begun in flight | The question first, then the warp; Fly drops the warp, and so does leaving the Space Center before the warp has run. With no ship to ask about the warp does not wait, whatever screen is open |
| The ship was rolled out and never launched; debris, flags, asteroids; a base or placed science beside the site, on ground stock does not name as it; a ship a later saved flight still needs; another world's sites | No question |
| A base or placed science on the pad or the runway itself, on ground stock names as the site | Asked about: stock would recover it at the next launch there anyway |
| A ship on the grass beside the runway | No question, and it is not put away: stock gives that ground no name |
| The island airfield and the desert and Woomerang sites | Launch sites with Making History, scenery without it |
| You rewind straight out of a flight that left its ship on a pad or a runway, and it was committed by 1.0.7 or later | It is put away at the end of its replay, wherever on the site it stood: no ship, no pay, its crew home and alive, its science and milestones kept. Beyond 50 m only what the question would have asked about |
| The same flight, committed before 1.0.7 | The older rule below: put away within 50 m of the pad or of the runway's start. Farther down the runway, or on the edge of the pad, it comes back real, but not while you fly: it waits for the Space Center, where the dialog asks at once, or the Tracking Station |
| A ship or a kerbal a rewind held, put back on a pad or a runway | It waits for the Space Center the same way. One that a later saved flight uses does not: that flight's replay takes it over when it starts |
| A kerbal on his own | Asked about at the Space Center, never put away. On a pad or a runway he does not come back while you fly, he waits like an older ship |
| Multiplayer | A player's own launch sites: each player answers for the ships on his own |
| Kerbal Konstructs | Its launch sites on the home world count, with the name and the circle the mod gives them |
| KSC Switcher | The pad and the runway of the space center as it stands now. A place without a name is known only within 50 m of them there, because the strip's outline is that of the stock place |

How it works. One function says on which launch site a place stands, `LaunchSiteGround.At`, for the dialog, the put-away and the wait: the 50 m circles; then, on the home world, the name stock wrote for the ground (`landedAt`, read as `ShipConstruction.FindVesselsLandedAt` reads it, `KSC_Runway_09` of the second level included); then, only for a landing stock never saw (one Parsek predicted or corrected), the outline of the stock runway at the level it stands at. Ground that stock names otherwise, or saw a ship stand on and gave no name, is no launch site. `LaunchSiteGround.NameStockGave` tells the two kinds of missing name apart: a correction takes the `landedAt` key out of the snapshot, stock writes it empty. Its width is assumed. A ship that comes back from such a landing on the strip gets the name `Runway` as it is put into the world (`VesselSpawner.NameTheRunwayUnderneath`), so the question and stock's own clearing of the site find it. `LaunchSiteGround.AsksAbout` says which kinds of vessel count, for the question and for the put-away beyond 50 m alike. `LaunchSiteRecoverPrompt` decides when to ask, `LaunchSiteRecoverStage` reads the running game, `LaunchSiteRecoverDialog` is the dialog. The commit marks a recording (`Recording.WholeSitePutAway`, key `wholeSitePutAway`, absent = an older flight); a split copies the mark to both halves and a join keeps the later one's. The wait is `VesselSpawner.HoldForSpaceCenter`, asked by every end spawn in flight, chain tips included; a held ship asks `CopyWaitsForSpaceCenter`. Log tags `[LaunchSiteAsk]` and `[Spawner]` ("waits for the Space Center").

**Which launch sites** (2026-12-22, todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY). As a player rule: a launch site a mod adds behaves like the stock ones, on any world, and the space center is where it stands, not where stock puts it.

- *The space center* is read from the game's own pad and runway spawn points (`LiveHomeSpaceCenter`), so a mod that moves it (KSC Switcher) moves both circles. A position within 500 m of stock's keeps the stock constants, so an ordinary install reads exactly as before.
- *Every other site* the game lists has a circle on its own body: the Making History sites (`PSystemSetup.LaunchSites`, with the fallback table when they are not loaded) and the sites a mod registers as space center facilities (`PSystemSetup.SpaceCenterFacilities`, where Kerbal Konstructs puts its own). `LaunchSiteExclusionZones` resolves the list again when the game's list or the space center changes. A site another mod's name shares with the moved KSC gets no second circle.
- *Parked on a site of another world* is the same rule: a ship whose flight ends within 50 m of a pad on the Mun is put away when its replay ends, so the pad stays free, and a ship that never left such a pad shows no replay on it (`LaunchSiteOnlyGhost`).
- *The site's name* is recorded only when the ship stands on that site's body. Stock leaves the last launch site's name set, so a name that belongs to another body is refused with one Info line (`Launch site '...' ignored`).
- *A copy of a stock pad or runway is a site of its own* (2026-12-28, KSC Enhanced): a flight is named after the site it was launched to, or, when it starts later, after the added site it stands on, although the copy's ground carries the stock name (`FlightRecorder.ChooseStartSite`).

**A ship that never left its launch site shows no ghost** (owner ruling 2026-10-25, "Never show it"; `LaunchSiteOnlyGhost`). When every recording of a ship stays inside one launch-site circle, close to the ground, and ends parked there (a rocket on the pad that a kerbal stepped out of and that never flew), its replay draws nothing. Only the picture is left out: crew, ledger and retirement run as usual, and the kerbal's own EVA is shown. A hop that lands back on the pad keeps its ghost, and a later flight that takes the ship off the pad shows them all again.

**A ship with missing parts stays away** (S14-G1, 2026-12-23). *A saved ship whose parts are not installed stays away until they are; its crew are left alone. One message per game start names the ship and the parts.* Stock answers such a ship in `ProtoVessel.Load` with its modal "Vessel Loading Error" window and puts everyone aboard on the respawn timer (Missing, and dead later where missing crews do not come back), so an end spawn never hands it one. Every end-of-recording entry point (flight, tree leaves, Space Center, Tracking Station) asks `VesselSpawner.TryHoldEndSpawnForMissingParts` first, before the source-vessel adoption and before a chain tip replaces its pre-claim vessel: a held tip leaves the earlier vessel as it is and does not settle on it. A held ship counts no spawn attempt and is not abandoned, so it comes back at the next scene once the parts are there; Real Spawn Control does not list it. Log line: `End spawn held for missing parts (...)`. `RespawnVessel` and `SpawnAtPosition` refuse such a snapshot too, before the crew rescue, for the callers that are not end spawns. The pod a rescued kerbal left behind has no end spawn, its rewind hold brings it back: with missing parts the hold stays, under the same rule and message (2026-12-30, `VesselSpawner.HoldsRescuePodForMissingParts`; until then the hold was dropped and the pod was gone for good). The part test is the Re-Fly gate's (`RewindInvoker.PartLoaderPrecondition`, `parsek-rewind-to-separation-design.md` 7.29).

**Debris left behind** (owner ruling 2026-12-01, todo REPLAY-ORBITING-DEBRIS-NOT-RESTORED). The player-level rule: *debris a flight left in the world stays in the world when the timeline is replayed. A spent stage the flight left in orbit, on the ground or in the water comes back as a real debris vessel at the end of its recording after a rewind and fast-forward, exactly as the live game kept it. Clearing it up is the player's job, and a piece the player or stock has cleared is never put back.* Mechanics:

- A debris recording (`Recording.IsDebris`) spawns at its end through the same gate as every vessel (`GhostPlaybackLogic.ShouldSpawnAtRecordingEnd`, flight, Space Center and Tracking Station alike): a spawnable terminal (Orbiting, Landed, Splashed, or an escape trajectory), a leaf of its tree, inside replay scope. A piece that was still falling (SubOrbital) or was destroyed when its recording ended does not come back, because stock deleted it too.
- The player's stock debris setting is read. "Max Persistent Debris" (`GameSettings.MAX_VESSELS_BUDGET`, `StockDebrisSettings`) at 0 means the player's game keeps no debris across a save, so no debris recording spawns (`GhostPlaybackLogic.TryRejectDebrisSpawnForStockSetting`, reason `debris recording, stock Max Persistent Debris is 0`). Any other value spawns it: the piece keeps its stock `Debris` type, so stock's own limit drops the oldest debris at the next save exactly as in normal play (stock trace: `docs/dev/research/ksp-settings-debris-budget-trace-2026-09-26.md`). A piece that ends parked on the pad or the runway end is retired like every vessel (KSC end-of-flight retirement above), which is also what stock's "declutter KSC" does to it.
- No double spawn: during normal forward play the debris recording is historical (the replay-scope latch, `PlaybackScopeTracker`) and the live piece is the real one, so nothing spawns. When the real piece is still in the world at the recording's end (a Re-Fly rewind point taken after the separation keeps it in its quicksave), the spawn adopts it instead of spawning a copy (`VesselSpawner.TryAdoptExistingSourceVesselForSpawn`, launch identity pid + guid).
- Re-Fly: a debris recording inside the active session's suppressed subtree never spawns while the session runs (`ComposeFlightFinalNeedsSpawn`'s `reFlySuppressedDebris` in flight, `SessionSuppressionState.IsSuppressedDebris` at the Space Center and in the Tracking Station), and the merge decides it with the rest of the tree (`MergeDialog.BuildDefaultVesselDecisions`).
- Debris a later flight docks with or grabs waits for it (owner rule 2026-12-30: a ship is there as a ghost for all the time it existed; todo DEBRIS-GONE-UNTIL-ITS-DOCK). Its end spawn is held back for that flight like any ship's, so in flight its ghost stays where it landed, or coasts on its last orbit, until the dock (`ParsekPlaybackPolicy.TryResolveCoastTakeover`), also in a scene entered during the wait. The day it was recovered or terminated on counts the same way. It gets no map icon, no Tracking Station row and no CommNet node, and debris drawn on the clock of a looped flight does not wait.
- Gone stays gone: a spawned debris piece that later disappears (stock's save-time limit, a crash, the player's Recover or Terminate) is settled with no vessel and never re-spawned (`ParsekPlaybackPolicy.TrySettleGoneSpawnedDebris`, Info `Spawned debris gone: ...`). The settle is saved (`Recording.SpawnedDebrisGone`, key `spawnedDebrisGone`), so it holds across scene changes, saves and loads; a player Recover or Terminate also leaves its usual ledger evidence, which refuses the spawn on its own. A rewind to before the flight, or loading a save from before the piece went, resets it, so the piece comes back on that replay.
- The commit no longer drops a surviving debris piece's spawn snapshot (`MergeDialog.ApplyVesselDecisions` follows the spawn gate), and a recording whose in-memory snapshot was dropped re-reads it from its `_vessel.craft` sidecar at the spawn gate. A debris recording committed by an earlier build, when debris was ghost-only, never got that sidecar; an orbiting (or escaping) one spawns from its ghost snapshot, which is the same vessel, placed on the recording's own terminal orbit (`RecordingSidecarStore.TryUseGhostSnapshotForDebrisSpawn`, only once the sidecar read has failed). A landed or splashed one from such a save stays a ghost: its ghost snapshot holds the separation point, not where it came down. A piece spawned on an orbit gets the situation stock would give it (`VesselSnapshotOps.ClassifyStockOrbitalSituation`, applied in `VesselSpawner.SpawnAtPosition` for every orbital spawn): a closed orbit whose periapsis dips into the atmosphere is SUB_ORBITAL, as save 5's 55 x 363 km stage is in the live game, not ORBITING.

Scenarios, step by step:

1. **The filed case (save 5).** Minmus I drops its spent stage at UT 151454; the stage's recording ends within its 60 s window, Orbiting on a 55 x 363 km Kerbin orbit. In the live game the stage stays a real vessel. The player rewinds to the career start and uses Warp to time back to UT 1182900. Once the clock is past the stage recording's end, the Tracking Station hand-off (or the flight scene; the Space Center defers an orbiting spawn to them) spawns a real `Minmus I - SPO Debris` on the recorded orbit, and the replayed save holds the same ships and the same stage as the live save.
2. **No rewind.** The player flies Minmus I, drops the stage and goes back to the Space Center. The tree commits; the stage recording starts behind the clock, so it is historical and nothing spawns: the real stage is the one the player left.
3. **Re-Fly after the separation.** The player re-flies the upper stage from the separation's rewind point. The quicksave already holds the spent stage; when its recording ends the spawn finds that vessel by launch identity and adopts it, so the Tracking Station shows one stage, not two.
4. **The player cleans up.** After the replay the player terminates the stage in the Tracking Station. It is gone, nothing spawns it again in this timeline, and the termination row keeps the spawn gate shut.
5. **Max Persistent Debris = 0.** The same replay spawns no stage: the player's game keeps no debris, so the live save (pruned by stock at its first save after the flight) has none either.
6. **A full debris budget.** The player's limit is 25 and the replayed world holds 30 vessels. The stage spawns; at the next save stock drops the oldest debris down to the limit, possibly this stage. If it is dropped, the next load finds it gone and Parsek settles it (`Spawned debris gone`), saves the settle, and never respawns it, on that load or any later one.
7. **A falling stage.** A first stage whose recording ends 60 s after separation still in the atmosphere is SubOrbital: no spawn on replay, as stock deleted it in the live game.

### 13.2 Chain-Aware Spawn

When ghost chains are active, the spawn logic is extended:

```
Recording reaches EndUT
  -> Is this an intermediate chain link?
    -> Yes: suppress spawn, continue ghost chain
    -> No: proceed to spawn
  -> Does the real vessel still exist? Yes: adopt it, no spawn
     (unless it is the chain's claimed original still in its pre-claim form outside the
     flight chain path: replace it, Section 12.5)
  -> Did the flight end parked in the KSC exclusion zone?
    -> Yes: retire it, no vessel, no hold (Section 13.1)
  -> Is spawn blocked by collision?
    -> Blocker is this recording's own earlier spawn: recover it, proceed (#112; the name does not count)
    -> Other blocker, landed or splashed end: a clear point close behind on its own track, else the
       nearest level spot beside its place, proceed (Section 13.4)
    -> Other blocker, recorded orbit: a little ahead or behind along its own orbit, proceed (13.7)
    -> Other blocker, any other end: walk back to a clear point at once, proceed (Section 13.7)
    -> No clear spot, or its place is not known: it waits and is asked about again (Section 13.5)
    -> Clear: proceed
  -> Is this a surface spawn?
    -> Apply terrain correction
  -> Spawn vessel (preserving PID for chain-tip spawns)
```

**A ship never becomes real where another one stands. It comes back beside it, and where there is no room it waits** (owner rulings 2027-01-02: "we should never, ever, ever spawn a real vessel over an existing one at the end of a recording chain"; "we have clear design rules about this, we should not even risk it"). This holds for every place a ship comes back at and every way it does: the end of a flight in flight, in the Tracking Station and at the Space Center, a chain tip, a ship a rewind held, a ship no flight recorded, on the ground, in the air and in orbit, against ships that are loaded and ships that are not. A place that cannot be read is not free. A ship that waits is never given up and never lost. `VesselMakerGateTests` lists every method that makes a vessel with where it asks; a new one reds there.

The bounded ghost hold of Section 13.5 covers only a spawn that failed for another reason; a flight that ends in the KSC exclusion zone is retired, not held. A ghost-chain tip is asked at the place it will be put at (the end of its track or its orbit, else the place its snapshot names); taken, a landed or splashed one goes to the spot beside it at once, as at the Space Center; only with no such spot does it keep its ghost and wait (an end in the air also walks back after 5 seconds of a stationary blocker) (Section 12.9.2, "Chain tips" in Section 13.5).

**The real ship a tip replaces leaves only for a free place** (2027-01-02, `ChainTipStaleVessel.cs`). When the chain's claimed original still stands in the world in its form from before the claim, the tip's place is asked about first, as if that ship were gone (`NotInTheWay`), and the ship is taken out only once the place is free or there is a spot beside it. Until then it stays in the world untouched, however long the tip waits. The same in flight, at the Space Center and in the Tracking Station.

### 13.3 PID Preservation

For chain-tip spawns, the spawned vessel must preserve the original vessel's persistentId. This is critical for cross-tree chain linking: if R1 docks A to S (PID=100), and the chain-tip spawn produces a vessel with a new PID (e.g. 567), then a later R2 that claims PID=100 cannot link to it. The cross-tree chain breaks silently.

**Fix:** Chain-tip spawns skip PID regeneration. Since the original vessel was despawned during ghost conversion, the PID is free — there is no collision. With PID preservation: R1's spawn has PID=100 (from snapshot), R2's MERGE has target PID=100, chain walker matches correctly, chain extends.

Normal (non-chain) spawns continue to regenerate PIDs as before.

### 13.4 Spawn Collision Detection

Nothing warns the player before a spawn: no message says that a ghost is about to become real or that a ship is parked on its spot. The one check is made at the spawn itself.

**Bounding box overlap check (spawn blocker):** At the chain tip UT, Parsek computes the bounding box of the vessel about to spawn (from its recorded part layout) and checks for geometric overlap with bounding boxes of all real vessels in the loaded physics bubble, plus a padding margin of 5 m. If overlap is detected, the spawn is blocked. A landed or splashed ship is tested at its recorded place by its own shape instead, with no such margin (below), and a ship in orbit by its own shape with 1 m (14.5 step 4).

**The box lies the way the craft lies** (todo SPAWN-BOX-IGNORES-ROTATION, 2026-12-22). The bounds come from the snapshot's part positions, which are in the root part's axes, so the box is turned by the world attitude the spawn writes: the body's rotation times the recorded surface-relative rotation (the terminal pose or the point spawned at, else the snapshot's own `rot`), plus 5 m on every side (`VesselSpawner.ResolveSpawnBox`, `SpawnCollisionDetector.ResolveSpawnOverlapBox`). A plane lies flat and reaches from its nose to its tail, on any heading. A landed or splashed craft is put down by its root part; one placed by an orbit by its centre of mass, so its box is taken about that. When no attitude is known, the box is the cube that holds the craft at any attitude. A walkback tests each spot with the attitude the craft would have there.

**A ship comes back exactly where it stood** (owner ruling 2026-12-29, "Your call: Yes"; built the same day; it replaces his ruling of 2026-09-23 for landers, 13.7 "Fallback"). The player's rule: a ship comes back exactly where it stood. Only when something stands in that very place is it put down beside it, and it is never left out. Two base modules that ended 6 m apart come back 6 m apart, not 15; a lander whose spot is taken stands beside it, not nowhere. It holds near the player, far from him, in the Tracking Station and at the Space Center alike, and for recordings of any age.

- **Is the place taken?** The ship's own shape is tested, a box for each part in the attitude the ship had, 0.25 m wider on every side (`StandingShape`, `SpawnCollisionDetector.CheckRecordedPlace`, `OwnShapeMarginMeters`). The box is the part's own size as stock measured it (the prefab's drag cube, folded, since an open arm or panel is not in it). A loaded ship is tested by its colliders. A ship that is not loaded has none, so its saved parts get the same boxes and the two shapes are compared (`StandingShapesMeet`). A ship above or below, on a deck or under an arch, is not in the place. When a shape or an attitude is unknown the older test decides: 5 m around the box near the player, 15 m between the root parts and 5 m between the ground the two cover elsewhere.
- **Wreckage and standing kerbals are in the way too** (todo SHIPS-PUT-BACK-INTO-WRECKAGE-AND-KERBALS, 2027-01-02), for a ship and for a kerbal who comes back on the surface (`ShouldSkipVesselType` with `surfaceReturn`). Of known size, only the ground they cover with the 5 m keeps a ship away from a spot beside, not the 15 m between root parts. Flags and asteroids are not. In flight the live vessels alone are asked, because the flight state's list is from the last save (`LiveVesselsAreAll`).
- **A kerbal who ended standing** asks the same question everywhere. The ship he stepped out of is no obstacle for him at his place (`IsKerbalsOwnShip`), by pid and launch guid: a later launch of that craft shares its pid and is one.
- **On a launch site no ship comes back in flight** (owner ruling 2027-01-02, 13.1): the place may be free and a plane may still be rolling towards it. The ship of an older flight, a kerbal, and whatever a rewind held and puts back there wait for the Space Center or the Tracking Station, as for a place that is taken.
- **Ships it belongs with are no obstacle there:** the recorded layout of its own flight (4.11) and the ship it stood on (13.7). They are obstacles at every other spot.
- **Where beside it?** The nearest free spot on rings of 15 m steps, clear of every ship (loaded ones by their colliders with 5 m around the box, the others by 15 m and by size), of the places of ships that are still to come back, of buildings and, for a lander, of water; a splashed ship stays on water deep enough for it (`VesselSpawner.SpotBeside.cs`, `FindSpotBeside`). Level means the ground falls or rises at most 5 degrees under the ship. A level spot is taken before a nearer steep one when it lies at most six rings farther; with no level ground there, the least steep spot is. The ship is turned with the ground: what stood square on a slope stands upright on the level spot. When the ground is bad everywhere, it still gets the nearest spot clear of every ship. A spot on a launch site is never taken: the ship would keep the name of the place it came from, and stock would not clear it before the next launch. With no spot left the ship waits (Section 13.5): it is never left out. The recording keeps the place itself, so after another rewind the ship comes back there when it is free (`RecordedPlaceValues`).
- **A ship with a track** (a rover that drove up, a plane that taxied) near the player goes back along it first, as before (13.7), when that finds a clear spot within 100 m where the ground lies as it did at the place, within 5 degrees. A ship put back in the same frame has no colliders yet, so on the track the ships that are not loaded and the places still to be taken are kept 15 m away as well.
- **Why.** Every ship a flight left behind comes back at the end of that flight (14.1), and he said of a ship on another, "just like stock does when it loads a saved game" (2026-12-28). Until then a lander near the player was not placed until the next scene load, and after one it was put 15 m aside, so the result depended on whether a load happened. Against it stood that a lander put aside on a slope can tip over, hence the level spot. Two deliveries to one spot stay apart, because their shapes cut into each other. The shape is tested, not a note of every near ship at the recording's end: a note works for new recordings only, and with it one moved rover would scatter a base.

The log names the outcome: `De-overlap for #N ...: clear` or `nudged`, `Spot beside a taken place for #N ...` with the slope of both spots and what was refused, `CheckSpawnCollisions: #N ... comes back <M>m from its place`. The chain row's hover while a ship waits for its spot: "Spawn blocked: something stands on its spot. It appears when the spot is clear."

**The vessel you fly is an obstacle too** (todo GC9-SPAWN-IGNORES-ACTIVE-VESSEL, 2026-10-24). Every loaded vessel blocks a spawn, the active vessel included, for an EVA kerbal and a vessel alike: a plane whose flight ended mid-runway does not appear inside the rover you parked on its stop point; it walks back along its own track to the first clear spot behind the rover. The exceptions are the ones that are not obstacles: a vessel of a skipped type (flag, asteroid, and for a spawn that is not a surface return debris and EVA kerbals; an orbit-route spawn pushes off an asteroid or comet instead, Section 13.7), a ghost map vessel, an EVA kerbal's own parent vessel, and a live vessel of the same committed tree that stood at its spot at that time (`CoexistingTreeSiblingSpawn`). A recording whose own vessel is the one you fly never reaches this check: the live vessel is adopted as its spawn first. The vessel you fly is never recovered as a duplicate blocker (#112); it only moves the spawn.

**A ship a rewind holds asks too when it is put back** (2027-01-02), from its stored copy: a stranded pod after its pickup, a damaged ship after the hit, a ship no saved flight uses any more (`VesselSpawner.AskHeldShipPlace`, the same question in `AskPlace`). Its place taken, it goes to the spot beside it; on a launch site, or with no such spot, it stays held and is asked again every 5 seconds of real time, sooner once a vessel has left the world (`SpawnPlaceWait`), until its place is free (`RewindVesselHold.Hold.WaitsForPlace`). It is never dropped for that, nor when putting it back fails. In orbit or in the air it goes a little along its own orbit, or waits. Rules: rewind-to-separation design, "A ship's place is taken when it is put back".

**In orbit and in the air** (2027-01-02) a ship meets every real ship, also one that is not loaded: that one is taken where its orbit has it at the spawn UT, in the attitude it has, a box for each saved part (`ReadOrbitShape`), and the two ships are compared part against part with the same margin as a loaded one: 1 m at the recorded spot, 5 m at another along the orbit (`SpawnCollisionDetector.CheckOverlapOffTheGround`, `GatherUnloadedShips`, `UnloadedShip.Boxes`). Where the parts or the attitude of either are not known it is a ball around its saved parts (25 m when they cannot be read), which must be farther away than both sizes plus the margin. Before, everything was asked against loaded ships only, so at the Space Center and in the Tracking Station a ship could be put into a station. Wreckage and kerbals count, except those of the ship's own flight, which were beside it when it was recorded. A kerbal's own ship, ghosts and flags do not count, and a rock is pushed away from. Ships that were close together come back where they were, two that had undocked too, as long as 1 m of air is between their parts; with less the later one moves about 4 m along its orbit, loaded or not.

**What stands on a launch site is cleared before a launch** (2027-01-02). Stock finds the vessels to clear by the site's name in `landedAt` (`ShipConstruction.FindVesselsLandedAt`), which can be blank for a standing kerbal or a ship put back from a snapshot. `LaunchSiteUnnamedVesselPatches` adds the vessels with a blank one that stand within 50 m of a start of the site asked about (`LaunchSiteExclusionZones.CirclesOfSite`; of the KSC Runway only the start of its present level). Left alone is what the player placed to stay: a base, placed science, a ground anchor (`IsPlacedToStay`). Stock's own warning and recovery do the rest. `FlightDriver.Start` asks while no scenario module is alive, so the patch reads only static data.

### 13.5 Ghost Extension

Operator ruling 2026-09-23: this section describes the code's behaviour; the earlier indefinite-extension design was retired.

A blocked non-chain spawn does not normally extend the ghost. The collision check resolves the block at once: a blocker that is this recording's own earlier spawn is recovered (#112; matched by launch identity, never by name), any other blocker sends a landed or splashed ship to the spot beside it (Section 13.4), one in orbit along its orbit and any other end back along its trajectory to a clear earlier point (Section 13.7). The spawn is then settled, so the ghost ends at the recording's end time as usual.

**No clear spot: the ship waits** (owner ruling 2027-01-02; until then it was given up, at once after a walkback and after 150 blocked frames otherwise). Nothing is settled (`VesselSpawner.WaitForItsPlace`, `WaitsForItsPlace`), its ghost stays at its end for as long as it takes, without the timeout below, and the place is asked about every 5 seconds of real time, 1 second after a vessel has left the world (`SpawnPlaceWait`). The same when the place cannot be known (no body, no position): then the log names the ship once with a WARN. The Space Center and the Tracking Station wait the same way; the Space Center does not draw the ghost after its end. The timeout of the failed spawn below counts from the end of the wait, so one failed spawn after a long wait is tried again too (`ParsekPlaybackPolicy.WaitEndedWithoutShip`). Only a taken place waits: a spawn given up for another reason (a dead crew, an unsafe orbit, a part that is missing) is as before.

**KSC exclusion zone: retirement, not a hold** (operator ruling 2026-09-23; the runway's start spot, owner ruling 2026-12-22). A flight that ends parked within 50 m of the launch pad centre, the runway's start spot or another listed launch site is retired at the spawn call (Section 13.1): it is settled with no vessel, so the ghost ends at the recording's end time like any settled spawn. Nothing is held or retried, in flight or during time warp. Until the ruling the zone refused the spawn every frame (#170), which held the ghost for the 5 seconds below, and the Space Center spawned the vessel on the pad with no check at all; the #170 block is gone from the collision check.

**Failed spawn:** when the spawn itself fails outright, the ghost is held past the recording's end time too, and that hold is bounded. The ghost stays visible for up to 5 seconds while Parsek retries the spawn every 1 second (`HeldGhostRetryIntervalSeconds = 1`, `HeldGhostTimeoutSeconds = 5`). A retry that succeeds spawns the vessel and releases the ghost. On timeout the ghost is destroyed without a spawn. Destroying a past-end ghost clears its completion mark, so on the next frame the recording completes once more and Parsek makes one last spawn attempt with no ghost to hold (operator ruling 2026-09-23: kept as a last retry, so a blocker that clears just after the window still gets its vessel). If that attempt is refused too, the recording stays unspawned for the rest of the scene.

**Time warp:** a completion during warp defers the spawn (Section 13.8) through the same hold.

**Terminal-orbit spawn safety** (operator ruling 2026-09-27: "Any orbit Parsek calls Orbiting will spawn. A periapsis inside the atmosphere is a decaying flight and ends SubOrbital or Destroyed, never as a refused orbit. If a spawn is still refused for a reason that can never clear, the ghost finishes its replay and disappears at the end of the recording; it is not held."). An Orbiting recording, an EVA kerbal's included, spawns from its recorded terminal orbit propagated to the spawn UT (`VesselSpawner.TryPassTerminalOrbitSpawnSafety`); without recorded orbit data it spawns from its last trajectory point. There is one periapsis line, the periapsis floor of `OrbitClearance`: the atmosphere top on a body with an atmosphere, the body's highest terrain (stock PQS `radiusMax - radius`) on an airless body, sea level when neither is known. Every producer of an Orbiting verdict reads it (commit classification `RecordingTree.DetermineTerminalState`, the unloaded-vessel inference `ParsekFlight.HasStableOrbitEvidenceForTerminalInference`, the scene-exit finalizer's `ApplyPeriapsisFloorToExtrapolatedTerminal`), so a periapsis at or under it is SubOrbital (or Destroyed by the extrapolator) and never reaches the spawn as Orbiting. The spawn check (`TerminalOrbitSpawnSafety.Evaluate`), in order: a non-finite propagated altitude or periapsis, or a periapsis not above the floor, is `CannotSpawnSafely`; a propagated altitude under the atmosphere top plus 5 km (`DefaultSafetyMarginMeters`) with the apoapsis above that margin is `DeferUntilSafe` until the orbit scan's next safe UT (the one remaining use of the margin: the vessel is low in the band right now); otherwise the vessel spawns now, including an orbit that never climbs above the margin and a deferral whose scan finds no next safe UT. A deferral holds the ghost past the timeout until the next safe UT, then the spawn is re-evaluated. `CannotSpawnSafely` (the periapsis refusal, a terminal orbit that cannot be resolved, a spawned terminal-orbit vessel that died, non-finite values) is permanent: the completion does not hold the ghost, a held ghost is released on the next retry tick (`HeldGhostAction.ReleaseCannotSpawnSafely`), and the terminal map presence is not retained, so the ghost ends at the recording's end time. Across a load only the spawn-death abandon persists (BUG-C: a vessel that died on spawn is not re-materialized every scene); every other saved refusal is dropped and re-derived from the recorded terminal orbit on the next attempt.

**Where a flight ends** (todo FLIGHT-END-SEGMENT-BEFORE-POINTS). A recording ends on its last orbit segment (the ghost's end pose, the watch's coast seed and the endpoint coordinates all read that segment) only when no authored trajectory point comes after the segment's end (`RecordingEndpointResolver.PointsContinuePastLastOrbitSegment`, 1e-6 s tolerance). When points go on past it (a capture burn flown after the last coast, or a coast sampled after the last time warp) the recording ends on its last point, and the terminal orbit (the same orbit the end spawn builds) is its orbit; a decision saved before this rule that names the segment is not honoured. "Last segment" is the segment that ends last (`LastEndingOrbitSegmentIndex`), never `[Count-1]` alone. A live terminal capture belongs to the recording that is still the vessel's latest: finalization leaves an ended recording whose vessel a later recording of the same launch carries on (a switch or Fly continuation, a superseded terminal spawn) as it stands (`ParsekFlight.ShouldKeepEndedRecordingFromLiveVessel`, todo TERMINAL-ORBIT-RESTAMPED-BY-LATER-RECORDING), and a cached terminal orbit dated more than 60 s after the recording's own end is healed from its last segment at load. The heal never takes a last segment that is older than the recording's end orbit: for an Orbiting ending, when a burn above the atmosphere, an atmosphere pass or surface time comes after that segment, the cached terminal orbit is left as stored and an empty one stays unknown (`ParsekFlight.IsLastSegmentOlderThanOrbitChange`, todo TERMINAL-ORBIT-OLDER-THAN-LAST-BURN); old recordings are not rewritten.

**The orbit of a late spawn** (todo TAIL-SEED-ROTATION-DRIFT-AT-SPAWN). When a burn came after the last stored orbit, only the last coast frames say which orbit the ship is on. The spawn builds it from the last two of them in the stored element frame of the last frame's own UT (`OrbitSeedResolver.TryBuildSpawnTailSeed`: body-fixed longitude plus the body's rotation angle at that UT), never with the body's rotation of the spawn, so the orbit is the same however long the Space Center, a blocked spot or the safe-altitude hold keeps the spawn back. The frames are always those round the body the recording ends at (`VesselSpawner.ResolveTailSeedBody`), also when the carry below has put the ship in a moon's sphere by then: the spawn asks for the seed once to find that sphere and once more to build the orbit in it. A stored orbit the last frame still flies, within 50 m and 0.25 m/s and as fast to 0.005 m/s (`RecordedEndOrbit.SameOrbitMaxSpeedDifference`), is taken instead (`VesselSpawner.PreferStoredOrbitOverTail`). The waiting ghost, the Ready row and the next-safe-altitude scan read the same seed. A recording that ended Orbiting with no terminal orbit at all takes this seed too (`VesselSpawner.LastCoastGivesSpawnOrbit`, todo SPAWN-WITHOUT-ANY-STORED-ORBIT-DRIFTS), but only when the seed is accepted, its orbit is closed and the recording holds nothing flown after that coast; otherwise it spawns at its last point.

**Escape-trajectory spawn** (owner ruling Q10, 2026-11-18: "spawn on its path"). KSP reports a vessel ESCAPING when its conic is open or closed with an apoapsis beyond the sphere of influence, and the terminal classifier folds that into `SubOrbital`, the not-yet-settled class every Re-Fly, timeline and map consumer reads; the terminal state is unchanged. What the ruling changes is the spawn: a `SubOrbital` recording whose recorded terminal orbit is propagatable and is an escape (an open conic, or KSP's ESCAPING situation in the vessel snapshot for a closed one) spawns as a real vessel (`Recording.IsEscapeTrajectoryTerminal`, `EscapeTrajectoryTerminal`). Every other `SubOrbital` keeps not spawning. The spawn takes the orbit route (`ShouldUseRecordedTerminalOrbitSpawnState`, `SpawnAtPosition` with the orbit override) seeded from the terminal orbit itself, carried from its epoch (or the recording's end, when later; a start on the sphere boundary the patch began on does not cross it again at once) to the spawn UT through patched conics by the scene-exit finalizer's own two-body extrapolator (`EscapeTrajectoryTerminal.ResolveAtUT`: sphere-of-influence exits and encounters), so a vessel that has left the sphere by the spawn UT spawns in the body it is in then (`VesselSpawner.ResolveEscapeSpawnBody`, read by the end-of-recording, chain-tip and Ready-reference spawns). A path the extrapolator ends in an atmosphere or on a surface before the spawn UT, or cannot follow, is refused (`terminal-orbit-resolution-failed`, re-derived on load). The terminal-orbit safety check then runs on the spawn-UT orbit with one change: for a conic that leaves the sphere and is already past periapsis, the periapsis it judges is the current altitude (the lowest point of the remaining path); a conic still approaching periapsis, or one that stays in the sphere, is judged on its own periapsis. The Space Center defers an escape spawn to the flight scene like an Orbiting one (#171). A chain tip that spawns on a recorded terminal orbit (Orbiting or escape) whose orbit cannot be resolved is refused like the end-of-recording spawn (`VesselGhoster.StopChainTipForUnresolvedTerminalOrbit`), never placed at its last trajectory point; every orbit-route spawn picks its body from the recording's preferred endpoint body before the last trajectory point (`VesselSpawner.ResolveSpawnBodyName`), so a tip whose last point is in another sphere than its terminal orbit still spawns. The collision check and the spawn-death abandon apply as for an orbit spawn.

**Closed orbit carried through a moon's sphere** (todo TERMINAL-ORBIT-SPAWN-IGNORES-MOON). An Orbiting spawn is two-body from its recorded orbit seed (the trajectory tail or the endpoint-aligned stored orbit) to the spawn UT, except when the seed is a closed conic, the spawn UT is later than its epoch (or the recording's end, when later), and its radius range [periapsis, apoapsis] meets the orbit band of a child of its body widened by that child's sphere radius ([child periapsis - sphere, child apoapsis + sphere]; `ClosedTerminalOrbitCarry.RadiusRangeReachesChildBand`, checked first against the live children so a conic with no moon in reach never builds the body table and keeps the two-body path unchanged). Such a seed is carried through the same `EscapeTrajectoryTerminal.ResolveAtUT` the escape spawn uses (`ClosedTerminalOrbitCarry.Decide`, pure; live `VesselSpawner.TryCarryClosedTerminalOrbit`): a path in another sphere at the spawn UT spawns in that body (`VesselSpawner.ResolveEscapeSpawnBody` answers for it too, so every `ResolveSpawnBody` caller picks it), a path that never leaves the recorded conic builds exactly the two-body orbit, and a path that ends at a surface or in an atmosphere before the spawn UT, or cannot be followed, is refused (one Info line, then the same unresolved-orbit refusal as an escape: `terminal-orbit-resolution-failed`, or `StopChainTipForUnresolvedTerminalOrbit` for a chain tip). A long gap is followed as stock's rails follow it (todo SPAWN-CARRY-LONG-GAP): the carry allows `EscapeTrajectoryTerminal.SpawnCarryMaxSoiTransitions` sphere changes and `SpawnCarryMaxChildEntrySamples` encounter-search samples for the whole carry (`ExtrapolationLimits.maxChildEntrySamples` / `maxTotalChildEntrySamples`; the scene-exit finalizer keeps 8 changes and 16384 samples per conic), and a computed path is reused by later spawn attempts of the same seed until the spawn UT passes its horizon (10 % of the gap, at least 6 h, past the spawn UT that computed it), so a blocked chain tip's retries do not carry again. Those bounds stop only a runaway carry: when the search budget runs out before an encounter is found, the extrapolator reports where its search stopped (`ExtrapolationResult.childEntrySearchIncomplete` / `childEntrySearchStoppedUT`), and `ResolveAtUT` refuses a spawn past that point (`child-encounter-search-incomplete-before-spawn`, escape terminals included) instead of reading the path as encounter-free. The carry keeps the chain-tip retry quiet: its outcome lines (carried, refused, body resolved, body mismatch) are rate-limited per recording and outcome (30 s), and the extrapolator's own lines under it print at most once per recording per 30 s.

**Chain tips** (phase 6b-4, Section 12.9.2). A ghost-chain tip whose spawn is blocked by a collision keeps its ghost past the tip UT for as long as the block lasts: the blocker can move away at any time, so the bounded 5-second hold does not apply (`ChainTipBlockedGhost.IsExemptFromHeldGhostTimeout`). The same holds for a blocked tip with no ghost to keep, as after a load past its end (`ParsekPlaybackPolicy.RetryGhostlessSpawns`; until 2027-01-01 it was given up after 5 seconds). The visible ghost is the tip recording's own playback ghost, held by the policy; each frame `ParsekFlight.UpdateSpawnBlockedChainTipGhosts` draws it where the vessel would appear if the spawn cleared now: an Orbiting tip with a recorded terminal orbit follows that orbit propagated to the current UT (the orbit the blocked-tip spawn resolves), any other tip holds its recorded end pose body-fixed; both register the FloatingOrigin reapply entry. The place is asked about again every 5 seconds of real time, sooner when a vessel leaves, like every ship that waits (`SpawnPlaceWait`; every second until 2027-01-02) (`TrySpawnBlockedChain`, whose first question after the block also walks back a tip that ended in the air when the blocker has not moved, `WalkbackAfterSeconds`; an orbital tip never walks back, each retry re-runs the orbit-route clearance of Section 13.7 at its terminal orbit propagated to that moment). The ghost is released the moment the tip has a real vessel (spawned, walked back or adopted), when the chain closes (KSC retirement, chains rebuilt), when the chain is no longer blocked, and whenever the policy ends the hold for its own reasons (superseded, rewind-retired, a permanent `CannotSpawnSafely` verdict, the ghost destroyed); each hold and release is logged `[ChainTipGhost] Blocked chain tip ghost held: ...` / `... released: ... reason=<spawned|chain-closed|unblocked|index-shifted|hold-ended|ghost-gone>`. A spawn that fails outright (not a collision: the tip recording or its snapshot is gone, or the spawn fails at a clear position) ends the collision block and takes the ordinary bounded hold. Walkback exhaustion does not end the hold (operator ruling 2026-10-01: keep the ghost and keep retrying quietly for the rest of the scene; the vessel appears the moment the spot clears, nothing disappears silently). The retry is quiet: every log line on the retry path is rate-limited per recording, so only a first or changed verdict prints at once. A walkback that finds a clear point whose spawn then fails backs the full-trajectory rescan off to once every 10 seconds of real time (`VesselGhoster.WalkbackRescanBackoffSeconds`, logged once per chain); the direct retry at the tip position stays at 5 seconds. The chain status in the Recordings row hover reads `Spawn blocked: something stands on its spot. It appears when the spot is clear.` A landed or splashed tip asks for its place by its own shape too (Section 13.4), against loaded ships and, since 2027-01-02, ships that are not loaded (`VesselSpawner.AskPlace`). Its place taken, it is put beside it at the first question and at every later one, a clear point of its own track first, else the nearest level spot (`VesselGhoster.FindSpotBeside`, the same `TryResolveSpotForTakenPlace` every other ship uses; until 2027-01-02 it only walked back once and then waited). It waits only when there is no such spot, or when its place is not known.

### 13.6 Terrain Correction

For surface spawns, KSP's procedural terrain can shift by a few meters between sessions.

**Step 1 — Record terrain height.** For surface-stationary segment endpoints, the recording stores vessel altitude and terrain height as separate values (the `TerrainHeightAtEnd` field). Ground clearance = recordedAlt - recordedTerrainHeight.

**Step 2 — Terrain raycast at spawn.** Before spawning, cast a ray downward from above the recorded coordinates to get current terrain height at that lat/lon on that body.

**Step 3 — Altitude correction.** Spawn altitude = currentTerrainHeight + recordedClearance.

**Step 4 — Physics settling.** A brief physics settling period (a few frames) where landing legs and wheels interact naturally with terrain. This handles sub-meter errors below raycast resolution.

The blocked-spawn resolution of Section 13.5 applies here too. A blocked surface spawn recovers its own earlier spawn or walks back to a clear earlier surface point, and the raycast correction runs at the spawn position actually used. If the spawn is held (single-point recording, failed spawn), a retry within the 5-second hold uses the terrain height at that moment.

**The ghost's last 30 seconds** follow a change of the terrain too: the tail lift moves them by the bare terrain now minus the stored height, when that is 2 m or more (`ParsekFlightGhostPositioner.ResolveTailLiftPlan`). The stored height is the surface the ship stood on, built things included, about 3 m over the bare terrain on the Space Center's grounds. So a lift that LOWERS the ghost is settled in the ramp by a down ray onto the scenery at the recording's end: something built there, nearer to the stored height than the bare terrain, is what the ship stood on, and the ghost moves only by what it moved (`TerrainCorrector.LiftOverBuiltGround`, log `TailLift ground read: ... built=True`; todo END-HEIGHT-COUNTS-THE-SPACE-CENTER-GROUNDS). With no scenery loaded there the ray is asked again on the next draw.

### 13.7 Trajectory Walkback

The standard spawn collision system assumes the player can move to clear the overlap. This fails when the blocking vessel is immovable infrastructure (surface base, ground-anchored station).

**Resolution:** As soon as the overlap is detected (and the blocker was not this recording's own earlier spawn, #112), walk backward along the spawning ghost's recorded trajectory frame-by-frame, checking bounding box overlap at each position. Spawn at the latest non-overlapping position. Recompute orbital elements (or surface coordinates) for the new spawn position. The result: the rover materializes a few meters back from where it originally parked, as if the base grew and the parking spot is now occupied.

**A spot is tested where the ship will stand** (todo SPAWN-BOX-IGNORES-ROTATION, 2026-12-22). For a Landed or Splashed end the walkback first works out the altitude the ship is put at there, then tests the box at that altitude, and spawns it there (`VesselSpawner.BuildWalkbackAltitudeRule`, shared with the chain tip). The recorded altitude stands when it keeps the ship's lowest part out of the ground there and is at most 5 m above that. A ship that would be in the ground, or was still coming down, goes to the height its root stands at: the clearance recorded at the end of the flight when it fits the ship's shape, else its lowest part 1 m above the ground (`ResolveStandingRootHeight`). The ground is the terrain or building under the ship, never another ship or a roof above it. For a ship still above the sea it is the sea level; a ship resting on the sea floor (a sub, a wading rover) stays on the floor. Nothing corrects the height afterwards: a chain tip put beside its place skips the floor over its recorded end. A ship that came straight down onto a taken spot has no clear spot on its track and is put beside it (Section 13.4).

**A ship that stood on another ship comes back on it** (owner ruling 2026-12-28, todo SHIP-STANDING-ON-A-SHIP-MOVED-OFF). A rocket on its tower's arms, a plane on a carrier's deck, a rover on a base: after a rewind the ship is put back exactly where it stood, if the other ship is still there and has not moved, as stock does when it loads a saved game. Otherwise everything stays as described here: it is moved aside, walked back or given up. Two deliveries to one spot stay apart. Since 2026-12-29 a ship beside the place is no obstacle either (Section 13.4); this rule is for the ship that touched, whose shape cuts into the other one or nearly so.

- The proof is taken when the recording ends (`StandingShipCapture`), because nothing recorded tells it later. When a loaded ship that is landed or splashed, and is no kerbal or placed part, has a collider within 0.25 m of another real ship's, the end place (`SurfacePosition.standingShips`, nodes `SHIP_AT_END` under it) notes that ship: launch Guid, place, attitude, and the saved state of the modules that can move it between the touched parts and its root (robotics, deploy clips, tower arms). The other ships within the range of the spawn checks are noted too, as not touched. A ship that touches none has no note, and the save is as before.
- A blocker does not push at the recorded end when it is a noted ship that has not moved and a touched ship has not moved either (`CoexistingTreeSiblingSpawn.ClassifyStoodOnShip`). Not moved: the same launch Guid, or the ship Parsek put back from that launch's recording; the same body; turned by at most 1 degree; where the recorded ship stood on it, its move, turn and tilt together come to at most 0.3 m sideways and 0.2 m of height, because the ship goes back to its old absolute place; and the noted modules read the same. The places compared are the root part's, as stock saves them, so fuel burnt or pumped is no move. A module that cannot be read counts as moved.
- It holds only while the ship is put where its recording ended, within the same 0.3 m and 0.2 m. When another ship is in the way and the ship is moved aside or walked back, the ships it stood on or beside are obstacles like any other (`VesselSpawner.ResolveLandedDeOverlap`).
- On a floating ship a ship ends Splashed (Landed on wheels or legs). A Splashed ship spawns at its recorded depth and never above sea level, except where it stands again on such a ship by the same test: there it keeps its recorded height (`VesselSpawner.ResolveSplashedEndAltitude`, asked by the flight, the Space Center and the chain tip). With that ship gone or moved it goes to sea level and is moved aside. When both ships are of one flight and end at the same moment, the upper one can be put back first: it keeps its height too when the recording of the ship below still has to be put back (`StoodOnShipVerdict.TouchedShipDue`: same flight, same launch Guid, ends no later than 1 s after). A Landed ship that is moved aside from a floating ship goes to the sea level, not along the sea floor (`VesselSpawner.StoodOnFloatingShip`, todo SHIP-ON-FLOATING-SHIP-GAPS).
- It holds for a real ship that was never recorded as well as for one of another flight. Ships of the same flight, kerbals and placed parts keep their own rules (Section 4.11).
- Recordings made before 1.0.7 have no note and stay as they were, and so does a ship that was not loaded when its recording ended.

**Fallback:** If the entire trajectory overlaps, a landed or splashed ship is put on the nearest level spot beside its place (Section 13.4; owner ruling 2026-12-29, which replaces the ruling of 2026-09-23 for landers). That is the usual way for a lander: its last row starts at the touchdown (split rules), so all its points lie on the taken spot. Any other end waits (Section 13.5; owner ruling 2027-01-02, it was given up before). There is no manual placement UI (operator ruling 2026-09-23). A single-point recording that ends neither landed nor splashed cannot walk back at all and waits too.

**Chain tips** (operator ruling 2026-10-01). When its walkback is exhausted, a ghost-chain tip keeps its ghost and keeps retrying quietly for the rest of the scene, and the vessel appears the moment the spot clears; nothing disappears silently ("Chain tips" in Section 13.5). That is for a tip that ended in the air, and there the walkback starts only after 5 seconds of a stationary blocker; a landed or splashed tip goes beside its place at once (Section 13.4).

**Orbit-route spawns: move along the orbit, never walk back** (owner ruling 2026-11-21, todo SPAWN-ORBITAL-WALKBACK-NOT-WHERE-IT-SPAWNS). A spawn that goes through the recorded terminal orbit (an Orbiting terminal with orbit data, or an escape path, Section 13.5) is placed by its ORBIT node, so the walkback above, which reads recorded points as lat / lon / alt on a planet that has turned since, cannot move it. Such a spawn overlapping another vessel (tested at its recorded spot part by part with 1 m, elsewhere with 5 m) instead moves a little ahead or behind along its OWN orbit: same elements, a mean anomaly at the spawn epoch shifted by the time the along-track offset takes at the orbital speed (`OrbitSpawnClearance.TryBuildPhaseShiftedOrbit`). The search tries +4 m, -4 m, +6 m, -6 m, ... growing by 1.5 each pair up to 1000 m (about 0.45 s of low Kerbin orbit; 30 candidates, `BuildPhaseShiftScheduleMeters`) and takes the first candidate whose bounds overlap no vessel, loaded or not, and no rock; the terminal-orbit spawn safety check is then re-run on the moved orbit. No clear phase within the bound: the ship waits (Section 13.5) (a chain tip stays blocked and keeps retrying). The duplicate-blocker recovery (#112) still runs first. Sites: the end-of-recording spawn (`VesselSpawner.ResolveEndOfRecordingSpawnCollision`), the first chain-tip attempt and the blocked chain-tip retry (`VesselGhoster.ApplyChainTipOrbitClearance`, `TrySpawnBlockedOrbitChainTip`); since 2027-01-02 the Space Center, the Tracking Station and a ship a rewind held as well, against the ships that are not loaded (Section 13.4). Landed, splashed, EVA-endpoint and breakup spawns keep the walkback unchanged. One `[SpawnCollision] Orbit spawn clearance: site=... outcome=...` line per outcome (rate-limited) and a `Orbit phase search:` summary record every search.

**Resting on an asteroid or comet** (owner ruling 2026-11-21, todo SPAWN-RESTING-ON-ROCK). An orbit-route spawn whose bounds reach an asteroid or comet does not move along its orbit: it is pushed straight out from the rock's centre until its bounds clear the rock by 1 m and takes the rock's orbital velocity, so it co-moves with the rock and drifts slowly, as stock does with a vessel parked against a rock. A rock is a SpaceObject vessel or a loaded part with `ModuleAsteroid` / `ModuleComet`; it counts when its colliders are inside the spawn box (loaded), or, unloaded, when its size-class sphere (`RockHalfExtentForClass`) is that close to the propagated spawn point (`SpawnCollisionDetector.TryFindRockBlocker`). The push-out steps 0.5 m outward against the rock's colliders when it is loaded and lands on the size-class radius when it is not; a pushed spot that overlaps another vessel waits. Nothing new is recorded or saved; every push-out is logged (`Rock push-out: ...`). The ordinary overlap check keeps skipping SpaceObjects, so a landed spawn is unchanged. The supported way to stay attached to a rock is the Klaw: a gripping vessel records and spawns as one vessel with the rock (todo SPAWN-RESTING-ON-ROCK, finding 1).

### 13.8 Spawn Queue and Time Warp

During time warp, vessel spawning is deferred to a spawn queue. When a recording completes during warp, the spawn is queued. The queue is flushed on warp exit. This prevents physics instability from spawning vessels during warp. One-off effects (staging puffs, part explosions, launch dust) stop above 10x warp, except a crash in view; engine flames, RCS, reentry fire and engine sound show at every warp the ghost is drawn at (owner ruling 2026-12-02). Ghost meshes are hidden above 50x warp for performance (up to 100x, at most 3 ghosts within about 2.3 km of the ship stay drawn; the watched ghost always does).

A waiting spawn never blocks time warp. A ghost held at its end is retried every second (every 5 seconds when its place is taken) even while warp runs, so it can become real before warp ends. The watched ghost is different: its spawn sets warp to 1x (owner ruling 2026-12-01).

### 13.9 Loaded vs Unloaded Spawning

**Loaded spawn (vessel inside physics bubble):** Full sequence: ghost replacement, KSC end-of-flight retirement (Section 13.1), bounding box check, blocked-spawn resolution if blocked (recovery, a spot beside the place, along the orbit, walkback or waiting, Section 13.5), terrain raycast for surface, physics settling.

**Unloaded spawn (vessel outside physics bubble):** Create a ProtoVessel entry in the save data at the correct orbital elements or surface coordinates. No Unity objects, no collider check; a landed or splashed one is compared with the saved shapes of the ships there and put beside its place only when one of them stands in it, one in orbit with the orbits of the ships near it (Section 13.4). The vessel appears immediately in the tracking station and map view and propagates on rails like any normal unloaded vessel.

### 13.10 Ghost Conversion

When a vessel must be ghosted:

1. Quicksave loads — real vessel exists.
2. Ghost chain walker identifies the vessel as claimed by a committed recording.
3. Vessel's snapshot is captured (via the existing backup snapshot mechanism).
4. Real vessel is despawned (removed from the game).
5. Until the vessel's first claim, a ghost GameObject is built with the same visual builder that creates recording ghosts (`ParsekFlight.UpdateClaimedVesselHoldGhosts`, pure decisions in `ClaimedVesselHoldGhost`). Its source is the last Rewind-to-Launch's own copy of the vessel when there is one, else the captured snapshot: the Space Center that a Rewind-to-Launch opens reloads persistent.sfs, so the live vessel, and therefore the captured snapshot, is already in its post-claim form there, while the rewind save holds the form before the claim (`PreProcessRewindSave` copies the VESSEL node of every vessel a chain holds back at the rewind's adjusted UT). It sits where that source says: body-fixed at the snapshot's lat/lon/alt when landed, splashed or prelaunch, otherwise propagated on the snapshot's orbit, with the snapshot's surface-relative rotation, and it registers the FloatingOrigin reapply entry. It is hidden beyond the ghost visual range, yields to any recording of the same launch that is inside its playback window (the vessel is never drawn twice), and is destroyed at the first claim, when the chain goes away, and on scene teardown. Each show and release is logged `[ClaimedHoldGhost] Claimed vessel hold ghost shown: ... from=<rewind-save|despawn>` / `... released: ... reason=<claimed|covered-by-recording|chain-inactive|ghosting-ended|scene-teardown|flight-ready-reset>`.
6. From the first claim on, the committed recording that carries the vessel draws it with its own playback ghost. EVA construction changes that ghost's shape at the moment it happened, on a cargo partner (PART_ADDED / PART_REMOVED) and on a ship of the flight alike (Section 4.12). A ship of the flight has a ghost snapshot from before its first change; a cargo partner's ghost snapshot is the vessel just after its first construction change, a later attach appends the part to it and shows it from the attach UT, and a detach hides the part from the detach UT (`ConstructionGhostShape`; the playback events are `InventoryPartPlaced` / `InventoryPartRemoved` on the ghost part). A part re-attached at another place gets a stand-in node of its own (a derived pid with `parsekGhostOf` naming the live part), because ghost parts are named by persistentId. When the recording is cut in two, both pieces keep the one ghost snapshot, so a part attached after the cut is hidden from the start of the first piece (`RecordingOptimizer.HidePartsPlacedAfterTheCut`), one taken off before it is hidden from the start of the second (`SeedRemovedInventoryParts`), and one put back before it stays on.
7. At chain tip: final-form vessel spawns from the tip recording's snapshot (with PID preservation, minus the supply-route cargo a rewind refunded, Section 12.5), ghost is destroyed.

Safety: the quicksave is always available as a full backup. Ghost conversion is wrapped in error handling — if it fails at any step, the vessel is left untouched and current behavior applies (no paradox prevention, but no data loss).

### 13.11 Spawn State Reconciliation After Revert

Spawn tracking uses `SpawnedVesselPersistentId` on each Recording to prevent duplicate spawns — if the PID is non-zero, the spawn system treats the vessel as already spawned and skips it. This creates an edge case on revert:

```
1. Recording reaches EndUT → vessel spawns → SpawnedVesselPersistentId = X
2. Game saves (PID = X persisted in .sfs)
3. Player reverts/rewinds
4. OnLoad restores SpawnedVesselPersistentId = X from save
5. Vessel stripping removes the spawned vessel (PID = X no longer in flightState)
6. PID is still X → dedup check blocks re-spawn permanently
```

The problem: spawn tracking is restored from the save *before* vessel stripping runs, but stripping removes the vessel the PID points to. The recording thinks it already spawned, but the vessel no longer exists.

**Fix:** `ReconcileSpawnStateAfterStrip` runs after all vessel strip operations complete. It collects the identities of the surviving vessels from flightState, then iterates all recordings: any recording whose spawned vessel is not among them has its spawn tracking reset (`Recording.ClearTransientSpawnState`). The ghost replays normally and re-triggers the spawn at EndUT.

These load paths call it: the revert and the plain rewind in ParsekScenario, the two vessel-hold passes (`ParsekScenario.RewindVesselHold.cs`), and the Re-Fly start (`RewindInvoker.StripActivate.cs`).

---

## 14. Rewind and Timeline Operations

### 14.1 Core Principle

Committed recordings are permanent — they survive rewind. Rewinding moves the player's position on the timeline but does not erase committed recordings. All committed recording ghosts play at their recorded UTs regardless of the player's current position on the timeline.

A mission that began with a launch has a rewind save taken at its launch UT. It holds the game state needed to go back to that point. Later recordings of the same ship (a switch, an undock, an EVA) have none of their own.

**Timeline immutability (append-only):** Committed recordings are not edited or deleted in place. The player's decision at recording end is commit to timeline or discard. Immutability is append-only rather than absolute: a committed subtree can be superseded by a re-flown fork (Rewind-to-Separation, Section 14.9) - the original rows are retained and marked superseded, never mutated or removed. Nothing in the UI deletes a committed recording or wipes the timeline (the Wipe All buttons and the table's delete button were removed in 0.10.5); to stop seeing a recording the player ticks its Archive checkbox in the Recordings tab instead. Deletion is disallowed because it could orphan spawned vessels, break chain continuity, or create inconsistent ghost playback.

**What a commit fixes, and what may still touch a committed row (owner statement 2026-12-03).** V: "after optimizer commits recordings to the timeline, we can extend the chain but not modify; recordings are immutable on the timeline after being committed; the optimizer is basically the last chance to organize them, after that, we just extend and add links to the chain etc (with the exception of the re-fly, thats a separate case in which we replace etc.)". The rule: a recording is organized when it is committed (its cuts, row ids, roles, start and end UT), and later flying only appends. Continuing a committed vessel adds a new recording under its last chain piece (a switch continuation, Section 5); a Re-Fly replaces the re-flown part by supersede and nothing outside it (Section 14.9); player metadata (name, hide, loop, group, seal) and derived copies (vessel names) are not recording content.

The optimization pass (Section 9A.5) still runs over the whole committed list on a cold load, after every commit and after a Re-Fly merge. That is a catch-up, not a second organizing step: running it twice equals running it once (ruling Q19) and a recording keeps the split rule version it was committed under (ruling Q5), so on a row whose content did not change, under rules that did not change, it changes nothing. Under split rule versions 1 to 3 the rule has these known exceptions (code audit of 2026-12-03, todo COMMITTED-ROW-IMMUTABILITY-GAPS; two closed and two pinned on 2026-12-10):

- **Resume in place** (closed 2026-12-10). A vessel flown again within `ParsekFlight.ResumeInPlaceMaxGapSeconds` (10 s) of its committed recording's end, with every live part in that recording's snapshot, records into the SAME recording (the resume an in-flight commit takes). For a version 1 to 3 row the next commit used to replace the committed copy under the same id and the pass could then cut inside the old span. Now such a resume continues in a new segment under the row like every other return (`ParsekFlight.ResumeInPlaceWouldRewriteCommittedRow`; a row stamped by a newer build is treated the same); a version-4 row still resumes in place and its commit appends the later flight (5.4 of the v4 design). A save written before the fix that already holds an in-flight resumed copy of an old row still commits it the old way (`OptimizerSplitRulesV2Tests.GrownTip_CutAgain_NoMergeSplitPingPong` keeps the pass's side of that pinned).
- **Predicted-ending takeover** (owner ruling Q1b). Taking over a vessel whose committed recording ends in a predicted tail drops that tail and commits the flown continuation over the same id (`docs/parsek-recording-finalization-design.md`, "Committed recordings remain immutable after commit").
- **Rules without a version** (pinned 2026-12-10). Only the split predicate is versioned. The merge conditions, the boring-tail trim, the checkpoint normalizer and the pass's own loop are not, so a build that changes one of them would re-organize old rows on its next cold load. Their comment-stripped source is pinned (`SplitRuleFrozenProofTests.UnversionedRules_SourceHashesEqualThePins`, `SplitRulePins/unversioned-members.txt`) beside every fixture's rows after the pass forced to version 1 (`rows-v1.txt`), so such a change reds until it is re-pinned on purpose and needs the care of a split rule change. Re-pinned 2026-12-31 for `TailMatchesTerminalSurfaceState` (todo UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT): it now refuses to trim a landed tail that holds a coast. It only ever refuses more, so an old row is touched less often, never more. Re-pinned 2027-01-02 for the ship that stays while someone is beside it (Section 9A.5, `RecordingOptimizer.TailBeside.cs`): it cuts later or not at all, never sooner, and asks only after the ordinary cut has passed every other check, so a row cut before stays as it is and a row refused before stays whole. `FixedPointSave_ASecondPassLeavesEveryTreeByteEqual` proves a settled save loads byte-identically at versions 1, 2 and 3.
- **Roles.** Every pass re-reads the role of each version-2 and later row from its content (`CommittedListOptimizer.ReReadRowRoles`); the answer is a function of the row's own content under pinned rules, so on a settled row it changes nothing (the fixed-point cell above, and `CommittedRowImmutabilityTests.StoredVersionFixtures_AColdLoadPassChangesNoRow` over the fixtures that carry a stored version). It can still move a role on a row whose content changed (the takeover above, the fold below) or that no pass ever reached.
- **Player settings** (closed 2026-12-10). A loop, a loop range, ghost off, hide, a loop interval or a loop anchor refuses the merge of a row with its chain neighbour, a loop or a loop range refuses the boring-tail trim, and a loop range refuses a split. Undoing the setting used to lift the refusal, so the next pass re-organized the row. Each pass now first records, on every committed version 1 to 3 row it may touch, what the row's settings refuse at that moment (`Recording.SettingsHold`, a merge / trim / split bit mask saved as `settingsHold` only when not zero; `RecordingOptimizer.StampSettingsHolds`), and a recorded refusal stays when the setting is undone. At the pass that records it the hold refuses exactly what the settings refuse, so no row loads differently; only a later undo behaves differently. A route source, a tree held by a live flown copy, a row a live Re-Fly owns, a NotCommitted attempt and a superseded row are not stamped (the pass leaves them alone anyway). Version-4 rows need no hold.
- **Burn cut evidence** (version 3) is read over the row's chain line, the pieces before and after it (`RecordingOptimizer.ResolveBurnLineContext`), so what the pass finds on a row depends on the pieces its chain holds when it runs.
- **Split piece fold** (PR #2727). When a live flown copy of a committed tree is committed while the committed side holds split pieces the live recording covers, the pieces are folded back into it (`CommittedListOptimizer.ReabsorbSplitPieceIntoLiveCopy`), so a row the player saw becomes part of one longer row. Every path read since PR #2922 holds the committed tree whole while a copy exists, so the fold is reached only through a save from before #2727 or a flight-scene tree with no armed restore attempt; refusing it would bring back the double replay #2727 fixed, so it stays (todo COMMITTED-ROW-IMMUTABILITY-GAPS gap 6).

Split rule version 4 (`docs/dev/design-split-rule-v4.md` 1.6, 1.7 and 5.4; current since 2026-12-06), and version 5 with it, makes the rule mechanical for the flights committed under it: a row is organized once at its commit and skipped by merge, split, role re-read and trim from then on, and a later flight of the same vessel always appends. Versions 1 to 3 keep the behaviour above.

One approved exception reaches a version-4 row (owner ruling 2026-12-18, card "Build the safe repair"; todo SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES): the commit of version 1.0.5 dropped the link (`ChildBranchPointId`) from a version-4 row to the switch continuation that flew its ship on. A load writes that link into the old committed row, and nothing else of it, where the answer is the one a 1.0.6 commit of the same flight stores and no kerbal, Re-Fly offer or past event changes (`LostSwitchLinkRepair`, `docs/dev/design-split-rule-v4.md` 5.4; the save folder is backed up before the first write). It adds a link, as flying on does, and never re-cuts, re-names or trims a row; a crewed ship keeps the lost link.

**What a rewind changes (owner rulings 2026-10-22 and 2026-10-24).** V: "rewind to launch just takes the timeline to that moment, it does not unseal anything". A Rewind-to-Launch moves the clock and the world, nothing else:

- Committed recordings, ledger rows, Re-Fly merges and seals all stay. A sealed slot stays sealed, an open slot stays open, and a merged re-fly stays the slot's tip whether it was sealed or not. Every supersede row stays, including one whose re-fly recording failed to load (rewind design section 8, "Rewind-to-launch"; todos REWIND-TO-LAUNCH-UNDOES-AN-OPEN-REFLY, REWIND-KEEPS-EVERY-SUPERSEDE-ROW).
- The game lands in the rewind save's own world, not in the latest one.
- Every ship a flight left behind comes back at the end of that flight, also when the same craft is launched again after the rewind: the timeline is append-only, so a relaunch is a new flight and replaces none, and both ships stand there. The one end spawn held back is that of a rewound flight whose own ship is already in the world (same vessel number and same launch, `GhostPlaybackLogic.AnyLiveRealVesselIsRecordedShip`), so a ship is never there twice.
- **Leaving a flight for another time (owner ruling 2027-01-01, "save it, but same limitations as stock game puts on exiting / switching during flight", and "Refuse, in KSP's words").** One rule for a Re-Fly, a Rewind and a Warp to time. The flight being flown goes on the timeline first, as flown so far, as at a Switch To; one that never left the pad, or a visit that changed nothing, is dropped. Where KSP refuses to switch ships (in the air, under thrust, moving over the ground, about to crash, a kerbal on a ladder) the button does nothing but show KSP's own sentence, with the action in it: "Cannot rewind while flying in atmosphere." A ship that coasts above the air towards the ground may be left, as in stock; its saved flight ends in that crash, and the question says so. A crashed flight that waits is saved the same way. A running Re-Fly is not: its Merge or Discard stays the player's own, and the Rewind button is refused while it records. The Forward button and a mission's "Warp to..." leave nothing: the clock jumps and the flight goes on. Code: `LeaveFlightSettle` (the order is its contract), `RewindLauncher.LiveFlight.cs`, `RewindInvoker.LiveFlight.cs`, `ParsekFlight.WarpRefusedNow`; a Warp to time leaves through the Space Center, where the scene exit saves or drops the flight. Todo LIVE-FLIGHT-AT-A-REWIND.
- A ship left on a launch pad or a runway is asked about at the Space Center, Recover or Fly, but a rewind never stops on that question either; rewound straight out of its flight, the ship is put away at the end of its replay (owner ruling 2027-01-02, 13.1).
- A rewind never waits on a merge dialog (owner ruling 2026-11-01). A recording that is still live when the rewind's own load comes is settled the auto-merge way whatever the setting says: dropped if it changed nothing, otherwise committed silently at the rewind's own Space Center load (`SceneExitInterceptor.ResolveSceneExitAutoMerge`, read by the LoadScene prefix and by `FinalizeTreeOnSceneChange`). A switch-segment session left without a live recording is cleared there instead of asking about its tree.
- Leaving flight commits (owner ruling 2026-11-01), the main menu included. A flight whose ships were all destroyed is saved earlier, when the player does something with another ship (5.4 game rule 11). A main-menu exit unloads the game, so no destination scene can commit: under auto-merge the LoadScene prefix runs the merge dialog's Merge itself (`MergeDialog.CommitPreTransitionWithoutDialog`: the same finalize, default vessel decisions and `MergeCommit`), writes `persistent.sfs` and lets the load through (`SceneExitInterceptor.ShouldCommitMainMenuExitWithoutDialog`). The no-op and idle-on-pad drops still run first; a Re-Fly (its dialog is a manual decision, owner ruling 2026-11-01) and a merge journal still finishing keep their dialogs, and a commit that refuses or throws falls back to the dialog. The switch-segment session branch (an armed session with no live recording) follows auto-merge too (`ShouldSessionExitFollowAutoMerge`): a session whose tree is the pending tree leaves it to the pending-tree path, and any other session is cleared. A stock "Quit without saving" follows the save instead (owner pick 2026-11-01): `PauseMenu.drawExitWithoutSaveOptions` fires `onSceneConfirmExit` and calls `LoadScene` with no `GamePersistence.SaveGame`, and the Space Center and Tracking Station start reload the older `persistent.sfs`. `NoSaveSceneExit` reads that shape (a confirm-exit with no `onGameStateSaved` after it in the same frame; when another mod refuses that load to repeat it later, the note waits for the repeat to the same scene, and a save made meanwhile ends it); the altimeter's Leave Anyway, which its Space Center and Recover buttons offer for a kerbal on a ladder (`AltimeterSliderButtons.drawExitWithoutSaveOptions`) saves nothing either but fires no event, so `AltimeterLeaveAnywayPatch` notes its press (2027-01-01); the LoadScene prefix then shows no dialog, commits nothing and writes nothing, the scene-exit finalize stashes the live tree as Limbo, and for the Space Center and Tracking Station the save-file load intent makes the reload a Cold load, so Parsek rebuilds from the save as stock does; once that load's lists are final it deletes the files the dropped flight wrote (`NoSaveSceneExit.ReapDroppedFlightSidecars` through `DiscardSidecarReap`: ids the save still names are kept, and the hashed sidecars stay retained for any other save that names them). A Re-Fly, a merge journal still finishing and a rewind keep their usual handling. Every other flight exit is saved (stock `saveAndExit`, and `FlightLogger` writes the save before the flight results screen).
- A flight that never left the pad is not saved, a kerbal's death in it included (owner ruling 2026-12-27, "we don't save or commit that event"). A capsule that explodes on the pad is recorded, and the recording is thrown away when the flight ends because nothing in it got 30 m from the launch point (`IsTreeIdleOnPad`, `IsTreePadFailure`). The kerbal stays dead, as in stock; a rewind to before that launch has him alive. The reputation stock took stays on the ledger like everything else stock paid or took during a thrown-away flight (game actions design 3.13).
- A vessel the committed future flies, docks with, boards, moves cargo with or recovers after the rewind UT is held back: it leaves the world with its crew freed, flight draws it as a hold ghost in its rewind-time form, the Tracking Station lists it and the Space Center draws it (next two points), and that flight's end spawn brings it back (rewind design section 10.13). A vessel another mission reaches this way is held, never removed (Section 4.12).
- **A waiting ship waits until its flight takes it over (owner rule 2026-12-30).** Another rewind, a Re-Fly and its merge or discard, a stock revert, a scene change or a load do not end the wait: a ship that exists at a time and is used later by a saved flight is there as a ghost all that time. Hiding that flight does not end the wait either: the ship stays until the flight begins, and from then on nothing of it is drawn; when a flight that is shown follows the hidden one, the ship stays until that one begins, in flight, on the map, in the Tracking Station and at the Space Center alike, whether its own replay ended there or the rewind holds it. When its flight is gone (replaced or deleted) the next rewind gives the ship back as a real one. The rules case by case: rewind design section 10.13.
- **A waiting ship is on the map in every scene that has one (owner, 2026-12-30: "both should be visible when they existed as ghosts before the merge").** From the landing of the rewind to the flight or the docking that takes it over, a ship has an icon and, in orbit, its orbit line, on the flight map as in the Tracking Station, and its model stands or coasts where the ship is. Three stretches follow each other without a gap: held (from the copy the rewind kept, until the first recorded use of the ship, whether that is its own flight or a docking), replayed (its own recording), and waiting past that recording's end (on its end orbit, whole, with no window to clip at). After its first use the held copy is out of date and never comes back. While a held ship is drawn, the ghost chain that a docking builds shows nothing of its own, because its orbit is the joined ship's. Two launches of one craft that wait are two ships: each is drawn, is on the map and relays, and so does one that waits while the player flies the craft again (they share the number of the craft file, so the launch tells them apart). A docking takes it over with the first sample of the joined ship, so it waits for that ship and not only for the moment of the docking. A save loaded while it waits brings back the ghost, never a real copy: until OnFlightReady the end decisions read the ghost chains from their own walk (todo WAITING-SHIP-REAL-AFTER-A-LOAD). Todo WAITING-SHIP-DARK-ON-THE-MAP, lanes WSH-5 and WSH-7. A ship that left the Sun for good waits the same way on its open path, in flight, on the map, in the Tracking Station and as a relay (todo ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS, lane WSH-17).
- **A rewind removes a ship only when a replay brings it back.** A recording that still counts as replaying but lies before the landing, and whose ship flew on in a later recording that is history, brings nothing back, so the real ship stays (`RewindSpawnScope.HandsItsShipToHistory`; todo REWIND-LOSES-A-SHIP-WITH-A-ONE-SECOND-FLIGHT, lane WSH-6). And a ship that another one docks with or grabs later is brought back only from then on, as a part of the joined ship. So when it stood there at the landing it is not removed but waits as a ghost until the docking, whichever of the two ships keeps the vessel (todo DOCKED-TO-SHIP-GONE-AFTER-REWIND, lane WSH-9).
- **A waiting ship is listed in the Tracking Station (owner ruling 2026-12-29, "Your call: Yes", built the same day; it replaces his ruling of 2026-10-22, "hidden outside flight").** A ship that waits for a saved flight is listed there as a ghost, in orbit or on the ground, and a relay among them keeps relaying, there and in flight, which ends the gap he accepted on 2026-11-16 (15.6 rule 15). Two kinds wait: the ship the rewind holds (its map vessel is built from the held copy, `GhostMapPresence.HeldShips.cs`), and the ship whose own replay ended before its next flight (its ghost stays where it landed, or on its orbit). A ship that is recovered or terminated on a later date waits the same way until that date (4.12, ruling Q2 of 2026-12-11), in flight and in the Tracking Station, also in a scene that begins in the wait, and then it is gone; a supply route to it reads lost, not held. Never beside the real ship, never for debris and never for a loop. (In flight debris waits too, in 3D only: Section 13.1.) No new control and no "held until" text: Fly, Recover and Delete are already held for such ships. Why: a station or base that is missing looks lost, and in flight the same ship is there.
- **A ship Parsek put back waits the same way for the day it was recovered or terminated (2026-12-31).** It has a pid and launch guid of its own, so the hold finds it by the link row its spawn wrote. It is one ship with its flight: the held copy and the ghost its flight leaves standing are never both drawn, and one of them relays (`VesselLaunchIdentity.HeldShipIsRecordedShip`, read by the flight view, the map, the Tracking Station and CommNet). Game actions design 15.11, "a put-back ship is found without its spawn pid".
- **A waiting ship near the Space Center is drawn in its view, off the launch sites (owner ruling 2026-12-31: "yes, but only if its not on the launchpad or at the start of the runway, so it does not interfere visually with other launches and flights").** Both kinds of the point above, until their next use, and only on the ground: a ship in orbit is not seen from there. `ParsekKSC.WaitingShips.cs`.
  - *Where.* Within 25 km of the launchpad, the distance the scene draws any ghost at. Not within 50 m of the launchpad or of a runway's start, the circles that also put an ended flight away ("KSC end-of-flight retirement"). A runway starts at another spot at each level of its building; a ship on any of the three is left out. So is one on another launch site near the Space Center (Kerbal Konstructs and others). A ship halfway down the runway is drawn, as a real one would be.
  - *How.* A ship whose replay ended keeps its own ghost at its last point; one that a rewind holds is built from the held copy. Both stand there at every warp, as a parked ship inside its replay does. When the next flight starts, its ghost takes over in the same frame.
  - *Never* beside the real ship, beside a ghost of the same ship, for debris or for a loop, as in the Tracking Station. When the player hid the flight that brought the ship there, it is not drawn after that flight's end; a ship that never left its launch site is not drawn at all. A hidden next flight ends the wait at its start, or at the start of the next one that is shown, as on the map.
  - No marker and no name: the markers of the scene are stock's own, made from real vessels.
  - The log says once per ship that it stands there, or on which launch site it is left out (`[KSCWaiting]`).
- **In flight a waiting ship on a launch site is not drawn into the next launch (the same ruling of 2026-12-31: "so it does not interfere visually with other launches and flights"; built 2027-01-02).** A ship you left on the pad and recover next week waits there as a ghost; without this rule a new rocket, which starts on the same spot, stands inside its picture. `WaitingShipOnLaunchSite.cs`, todo WAITING-SHIP-STANDS-IN-THE-NEXT-LAUNCH, lanes WSH-16 and EVA-14.
  - *Where.* Within the same 50 m circles as at the Space Center: the launchpad, each start of a runway, and every other launch site. Both kinds of waiting ship. A ship beside the circle is drawn.
  - *What.* Only its model, and only while it waits. Its replay is drawn, the landing on the pad included, and so is the flight that takes it over. Its icon, its row in the Tracking Station and its relay stay. Like every ghost that is not drawn it is not in the Real Spawn Control list.
  - *Shown all the same* when it is needed there: in a watch or a Mission Rewatch with the camera on it; while a flight of its own missions, or of the one that uses it next, is in its last hour and ends within 2.5 km of it (a tanker that drives up to dock, the kerbal who walks round his parked ship); and through a pause of its own replay of up to a minute.
  - The log says so at every change of the answer (`[FlightWaiting]`).
- **A rewind keeps every alarm (owner ruling 2026-12-29, "Keep all my alarms"; built 2026-12-29).** After a Rewind, a Warp back, a Warp to game start, a Re-Fly or the discard of a Re-Fly the alarm list holds the alarms of the old save and those the player has now, at once. An alarm that is in both lists is taken as it is now. One the player deleted after that save was made comes back, as it did before. An alarm whose time is ahead again rings again, also when it rang before the rewind. An alarm for a ship that is not back yet waits for it and points at it again when it returns; a maneuver alarm finds its node again too. If the ship never returns the alarm still rings at its time, for no ship. F9, Load and stock's Revert stay as the game has them, and a Mission Rewatch, which goes back to the career it left, adds none. Why: an alarm is the player's own note, like a rename or a setting, and knowing it early gives nothing away. Not taken: "each alarm comes back on the day it was set", the rule for maps and discoveries (2026-12-23); it needs a set date and a memory of deletions, and a jump would pass an alarm that is not back yet. The mod Kerbal Alarm Clock keeps a list of its own, and the same rules hold for it (built 2026-12-30).
  How it is built: each of the three loads (`RewindLauncher.ExecuteRewindSaveLoad`, `RewindInvoker`, `RevertInterceptor.TryLoadGameAndAssign`) reads the live list before `LoadGame` and merges it into the loaded game's `AlarmClockScenario` node by alarm id before that game is started or written (`AlarmCarry`). Stock ties an alarm to the ship's `persistentId` alone, which every launch of a craft shares, and drops keys it does not know, so the ship's launch guid is kept in the PARSEK node (`ALARM_SHIPS`, an additive child; `AlarmShipLinks`). While the ship is not in the world its alarm names no ship (`vesselId` 0): on the old number it would follow the next launch of that craft. The new number is set at the spawn, before the ship's flight plan loads, because stock looks for a maneuver alarm's node only then (`AlarmTypeManeuver.OnManeuversLoaded`). Lanes RF-34, RF-35 and RF-36.
  Kerbal Alarm Clock (`KerbalAlarmClockAlarms`, lane KAC-2): the same three loads capture the mod's scenario module and merge its alarms by their own id. Three things differ. An alarm names its ship by launch guid, so it needs no row beside it and keeps that name while the ship is away. An alarm of a contract that is not in the game at the landing is a plain alarm until the contract is there again, because the mod deletes the alarm of a contract it cannot find. A repeating alarm that rings again after the rewind makes its next copies again, so the copies it had made are left out; the Ap and Pe alarms of a ship all stay and only the last goes on repeating, because the ship may still be away when the first ones ring. An alarm of the real clock (Earth time) is kept and not armed again.

### 14.2 Rewind Procedure

The player is at UT=6000 and rewinds to Recording B's launch at UT=2000:

```
1. Load quicksave at UT=2000.
   Vessels spawned by earlier completed recordings ARE in the quicksave.

2. Ghost chain evaluation fires:
   - All committed recordings are scanned for vessel-claiming events.
   - Any claimed pre-existing vessels are ghosted (despawned, replaced by ghost GOs).
   - Chain state is NOT persisted — it is re-derived from committed recordings on every load.

3. Ghost playback resumes from committed recordings:
   - Recordings completed before UT=2000: their spawned vessels are in the quicksave.
   - Recordings in flight at UT=2000: ghosts play at their trajectory positions.
   - Recordings not yet started: no ghosts yet, they appear at their StartUT.

4. Player resumes at UT=2000 with correct state.
```

**What the question says (owner, 2026-12-29).** `Confirm: Rewind` opens with the date it is now, then the date the clock goes back to, that the player arrives at the Space Center 15 seconds before it, and how many recordings replay after the launch. Then: "What you bought since then stays on the timeline and arrives on its date." It is true because a purchase is a ledger row at its own time. `Confirm: Warp to Time` ends the same way when it goes back. Nothing is said about lost progress: a rewind takes no committed flight away. In flight the question adds that the flight you are flying is saved first (14.1). During a Re-Fly that records the button is greyed: "Leave the flight first, then rewind". Code: `RewindLauncher.ComposeRewindQuestion`, `WarpToTimeController.BuildConfirmMessage`.

### 14.3 Spawn at Recording End

At each recording's end UT: if the vessel doesn't exist in the game world, spawn it from the recording's snapshot. If it already exists (from the quicksave), skip. On revert, spawn state is reconciled after vessel stripping (Section 13.11) to ensure re-spawn is not blocked by stale PID references.

No vessel is spawned at an end a later recording of the same ship has. `JoinedFlight.TakenOverBy` answers which one that is: the saved mark (`TerminalSpawnSupersededByRecordingId`), else, for a flight an older version saved as several missions, the first piece of the next mission (the join rule is logistics design 5.2.1). Until that piece begins the ghost goes on along its orbit, or stands where it landed, and a watch stays on it (`docs/dev/design-mission-rewatch.md` 17).

### 14.4 Fast-Forward (Time Warp with Ghost Playback)

After rewinding, the player can time warp forward. All committed recording ghosts play at their recorded UTs. The player can drop out of time warp at any point and start flying. Ghosts continue playing around them.

**The Forward button works in flight (2027-01-01).** Going forward takes nobody out of the ship they fly, so a running flight does not refuse it: the clock jumps in place, the recorder is told (`TimeJumpManager.NotifyRecorder`), the flight and its recording go on, and a crashed flight that waits stays as it is. It is the same jump as a mission's `Warp to...`, with the same one refusal, a kerbal on a ladder. Code: `RewindLauncher.CanFastForward`, `ParsekFlightSpawnHost.FastForwardToRecording`.

### 14.5 Relative-State Time Jump

Normal time warp (Section 14.4) is the default way to advance time. The timeline plays out: ghosts appear, play their trajectories, despawn or spawn vessels at their endpoints. The player can fast-forward to any point in the future at any time. For most gameplay, this is sufficient.

The time jump is a specialized mechanism for a specific scenario: **the player has set up a multi-vessel rendezvous approach to a ghosted vessel and needs to skip past its chain tip without losing the alignment.**

**The Problem:** The player rewinds to T0. Ghost-S is in the physics bubble, chain tip at T1. The player maneuvers vessel A into a rendezvous approach — 80m from ghost-S, velocities matched, docking alignment set up. To interact with S, the player must advance UT past T1. Normal time warp propagates A and ghost-S on their independent Keplerian orbits. Since they are 80m apart, their orbital elements differ slightly. Over the warp interval, differential drift separates them — potentially by hundreds of meters. The carefully set up rendezvous is destroyed.

**The Solution:** A time jump is a discrete UT skip (not a warp) that advances the game clock and places the player's group beside the chosen ghost where the timeline puts it. No intermediate physics simulation occurs. The full contract (gates, group, spawn room, recording seam, walkthroughs) is `docs/dev/design-realspawn-time-jump-move.md`; owner rulings of 2026-10-25 replaced the earlier "nothing moves" freeze, which left every bubble vessel a whole skip's worth of orbit out of step with the timeline (free orbital phasing, a Leaves ghost lost by about 1,100 km, Ready ghosts spawned off their own recordings).

**The Operation:**

1. **Read the chosen ghost.** Its RECORDED state at the click (T0) and at the target (T1); for a Ready row T1 is its spawn state from the spawner's own resolver. The recording that spawns is often not the one drawn beside the player: a station that later flights use is drawn from an earlier flight, or waits on a kept orbit, so T0 is read from what is drawn now and T1 from the flight at whose end it becomes real. No ghost or recording is modified.

2. **Gate.** Refused (greyed `Warp`, reason in its existing hover) when the player's vessel, a group vessel or the ghost is inside an atmosphere, the ghost changes body or lands before T1, or a group vessel's new spot is taken by a real vessel outside the group. A player on the ground is not moved by the jump, so there the ship must become real where the player stands, else its Warp goes to its departure (see the surface case below). A ship that moves to another orbit before it becomes real is no `Ready` row at all: its Warp goes to its departure (Section 14.6, "A ship that still has a move ahead"), so no jump carries the player to an orbit they did not fly to.

3. **Capture the group.** The loaded orbital vessels within 200 m and 1 m/s of the player's vessel, each with its offset, relative velocity and attitude in the ghost's local frame (up, along-track, sideways).

4. **Make room.** For a Ready row, every part of the ghost's ship is tested against every part of the group at its placed spots, open solar panels, antennas and arms as they are. Where no two parts are within 2 m nothing is moved, so a player parked between the arms of a station stays there; otherwise the whole group slides back along the orbit, away from the ghost, until the nearest parts are 5 m apart. The ghost always spawns on its recorded spot, and the check at its spawn reads the same shape with 1 m (`design-realspawn-time-jump-move.md` 4.4).

5. **Jump UT and place.** Vessels on rails with the unpack held, clock to T1; on the next physics frame each group vessel is placed at the ghost's T1 state plus its turned offset (same for velocity; attitude relative to the ghost's orbital frame), every other loaded orbital vessel is left on its own orbit, and stock unpacks after the hold. A landed or splashed player vessel keeps the plain epoch-shift path.

6. **Process spawns and game actions.** The chosen Ready ghost spawns on its recorded end state; every other ghost whose spawn time was crossed spawns where its own recording puts it, through the ordinary spawn path and collision check (Section 13.5). The ledger recalculates at T1, same as warp exit.

**What changes visually:** Planet rotation, sun angle, star field. All celestial bodies are at their correct positions. These serve as natural visual cues that the jump occurred.

**What does NOT change:** The group's geometry relative to the chosen ghost: distances, directions, relative velocities, attitudes, approach geometry. The jump gives away the small drift between the two orbits over the skipped time, which is what the feature exists to remove, and at most the 5 m/s by which other ships may have pushed the ghost in between.

**Surface case:** The player is landed, splashed or on the pad. The body rotates with UT and carries the player; nothing is moved. So the ship must become real where the player stands: on the ground or in the water of the same body, within 2 km (`TimeJumpManager.SurfaceSpawnReachMeters`, inside the distance at which KSP loads a landed vessel). A parked ship that a later flight takes to orbit, to another body or farther away (`EvaluateSurfaceReadyGate`) is a `Leaves` row, as in orbit: Warp goes to 15 s before it leaves the place where it stands (`GroundDepartureFinder`), the player sees it go and follows it. Settling, or rolling a few metres and standing again, is not leaving. Only when no recording shows it go is the `Warp` greyed: `Can't warp: {name} is somewhere else when it becomes real`. The only visual change is the sun angle. The clock is set between a pack and an unpack in one frame, so the wheel colliders stock's pack only marks for the end of the frame are destroyed before the unpack (`TimeJumpManager.DestroyWheelCollidersOfThePack`); a parked rover keeps its grip and rails warp after the jump (lane H91).

**Atmospheric case:** Refused. Atmospheric motion is not a coast, so no placement is consistent with the timeline.

**Other ghosts during a jump:** Every ghost, looped ghosts included, is drawn where its recording puts it at T1. Co-orbital ghosts near the chosen one stay near it by the drift their recordings had.

**Interaction with active recording:** If the player is recording during a time jump, a TIME_JUMP SegmentEvent is stored and the recorder treats the placement like an on-rails same-body teleport (the existing cheat-teleport bookkeeping): the orbit segment opened at go-on-rails closes at T1, so the skipped span replays as a natural coast on the vessel's own orbit, and a fresh segment opens on the placed orbit. A background-recorded group vessel gets the same re-capture.

**Ships that are not loaded (every clock jump: this one, Fast-Forward and warp to a time):** they go where a rails warp takes them. Stock's on-rails sphere of influence search covers only the last physics tick, so right before the clock is set `TimeJumpManager.CarryUnloadedShipsAcrossJump` follows each unloaded ship whose orbit does not provably hold (`DecideForwardJumpPlacement`) through its patched conics and applies every sphere change in time order at its own UT, with stock's own events (fly-by and escape records, crew log). A ship whose path ends on the way is lost with its crew at that UT, as in normal warp (owner ruling 2026-12-22), by the rule stock has in that scene (decompiled `Vessel.CheckKill`): in flight in air over 1 kPa or below the terrain, at the Space Center and in the Tracking Station only below the terrain, so a ship dipping into thick air lives through a jump made there. One message names the lost ships (debris with nobody aboard is lost silently), and the confirm dialog of Warp to Time, Fast-Forward and a mission's Warp to lists them first. Real Spawn Control asks no question, so the hover of its Warp names them (Section 14.6); nor does the Tracking Station's Warp to Spawn, so the popup that holds the button has one more line for them, `Lost on the way: Probe 3 (hits Mun)`, worked out when it opens. Warp to Time saves and leaves the flight before it jumps, so its dialog also counts the ship being flown and its loaded neighbours, as the unloaded ships the jump will find (`AsUnloaded`), and names the flown one first, by its present course. A loss outside flight notes the departure of a ship no recording covers (`ShipLostNote`), as flight does, so a later rewind removes or holds it. Never lost to a jump, only logged and left on the old orbit: a ship a committed future flight claims or holds, an asteroid or comet, and a ship whose path or ground height could not be worked out.

**Automation seam:** the automation-only `TimeJump` verb has no chosen ghost and keeps the plain epoch-shift freeze.

### 14.6 Selective Spawning UI (Real Spawn Control, "Warp to Real")

The player's rule (owner, 2026-12-31): *when I reach a ghost and am under 100 m from it and under 1 m/s, I can warp to the moment it becomes real and am still beside it. That is the whole point of the function.* Normal time warp cannot do this, because any small drift grows over the warped time. *When the ghost still has a move ahead, I can only warp to its departure: I see it leave for its new orbit, and to warp to its real self I follow it there as a target.*

| What | When | Limits |
|---|---|---|
| The main window's `Real Spawn Control (N)` button appears | a ghost is near, any ghost | within `ParsekFlight.NearbySpawnRadius` = 200 m and at most `MaxListRelativeSpeed` = 20 m/s ("if we're flying past it there's no point in showing it") |
| A row's `Warp` can be pressed | the player has reached that ghost, and the move is one the jump can make (Section 14.5, step 2) | within `SpawnWarpRadius` = 100 m and at most `MaxRelativeSpeed` = 1 m/s |
| That `Warp` goes to the moment the ship becomes real (`Ready`) | the ship is then still on the orbit it is on now | pushed by at most 5 m/s in all, or 5% of its speed where that is less |
| It goes to the ship's departure instead (`Leaves`) | the ship moves farther than that, goes to another body, or comes down | 15 s before it leaves |

Distances are measured from the player's ship to the middle of the drawn hull, the point the target marker shows (`GhostHullCentre`). The button is not drawn at all while no ghost is that near, and it is never greyed: when it is there, it can be pressed. It is there in Basic mode as in Advanced (owner, 2026-12-31). The window opens with the condition in words, above the list, and every row that cannot be warped to says why in a line under it:

```
To warp to a craft's spawn, come within 100 m of it and slow to under 1 m/s relative to it.

Craft                 Dist    Speed     Spawns     Spawn date        Status    Actions
Station Alpha         40 m    0.0 m/s   T- 18m 20s Y1, D01, 00:18    Ready     [ Warp ]
Mun Lander            90 m    0.2 m/s   T- 3m 0s   Y1, D01, 00:03    Leaves    [ Warp ]
    Warp goes to its departure for Mun; follow it there to warp to its spawn
Fuel Depot + Cargo    140 m   0.3 m/s   T- 41m 40s Y1, D01, 00:41    Too far   [ Warp ]  (greyed)
    Warp needs you within 100 m; it is 140 m away
Old Tug               60 m    0.1 m/s   -          -                 Never     [ Warp ]  (greyed)
    It is recovered later, so it never becomes real
```

**Which ghosts are listed.** Every ship's ghost that is drawn within the two limits of the button, whatever its future: a ship with an ordinary end, a station that later flights still use, a ship that waits for its next flight, a looped copy, a ship that is recovered or lost later. A ghost beside the player with no row, and no word why, is a fault. Two kinds are left out: debris (owner, 2026-12-05), and a ghost whose real vessel is already in the world. Distance and speed are measured to the ghost that is drawn (the speed frame-agnostically, from the change in separation between two 1.5 s scans; the scan samples out to `NearbySpawnTrackRadius` = 1000 m, so a ghost that comes near is listed with its speed known). When the ghost goes over from one flight of a ship to the next, the new one goes on from the ship's last sample, so its row stays. A time jump turns the line between the player and every ghost, so the samples of before it are dropped; the rows stay, for about a second with `-` as speed and status and their Warp greyed, until the speed is measured anew, and the window stays open (`JumpedRows`). No row is there in the first 1.5 s beside a new ghost and while a watch runs, and under time warp the speed reads high, as it is measured in real time: stop the warp first.

**When the ship becomes real.** A ship that later committed flights use stays a ghost until the last of them ends (Section 12.9.5), so the recording drawn beside the player is often an earlier link of its chain, or the ship is a stand-in waiting for its next flight. The row is still that ship's row, and its Warp goes to the end of the flight that puts it into the world: `NearbySpawnTargetResolver.Resolve` goes from the drawn recording to the tip of its ghost chain, or along the pieces of its own flight, until it finds the recording whose end spawns. Until 2026-12-31 an intermediate link was left out of the list, because "T1 is not offered"; that kept every station with a later flight out of it (todo WARP-TO-REAL-MISSING-AT-A-CHAIN-STATION).

**A ship that still has a move ahead (owner, 2026-04-01, 2026-10-25 and 2026-12-31).** His words: "we only allow "Warp to departure" in this type of case, and we see the ghost leave to its higher orbit; and we have to follow it as a target to 120km if we want to warp to real". The rule, for every ship in the list, whichever of its flights is drawn now:

1. *Is it still here when it becomes real?* The orbit it is on now is compared with the orbit on which it becomes real. They count as the same one when the change between them is at most 5 m/s, or 5% of the ship's speed where that is less: the limit of a pushed station in supply routes and loops (`docs/dev/route-and-loop-rules.md`, "The limit"; owner 2026-12-31: "moving a little is fine - in some kind of margin of error in case there was a bump or short rcs puff, but moving from 80km to 120km is not"). Only the two orbits count, so pushes add up and opposite ones cancel. Round another body, or on the ground, is never the same.
2. *The same orbit:* the row is `Ready`, Warp goes to the moment the ship becomes real. A ship that goes away and comes back to this orbit is `Ready` too, also when it is then at another place on it: Warp takes the player to that place, beside it. (The rule of 2026-04-01. The owner has not ruled on this case since, and it is open to his change.) An alarm that would end the jump while the ship is away makes the row `Leaves`.
3. *Not the same:* the row is `Leaves`. Warp goes to 15 s before the ship leaves the orbit it is on now, the player's group stays beside it, and then the player sees it go. Nothing becomes real. When small pushes only together pass the limit, the departure is the one that passes it. The count starts at each press, from the orbit the ship is on then.
4. *After the departure* the same question is asked again from the new orbit. A ship with two moves ahead has two departures, and only on its last orbit can the player warp to its real self.

A player on the ground has the same rule with another question 1: the ship is still here when it becomes real on the ground within 2 km of them (Section 14.5, "Surface case").

All committed flights the ship still has ahead are read, not only the one that is drawn, and also the waits between them (`ShipDepartureFinder`, `GroundDepartureFinder`). A ship that is changing its orbit right now, or does so within 15 s, reads `Leaving`.

*Example.* A station is at 80 km. Three later flights use it: a crew ship docks and leaves (pushed by 0.6 m/s), a tug docks and raises it to 120 km (65 m/s), a tanker docks there (0.4 m/s) and after that it is real. At 80 km the row says `Leaves`, and Warp goes to 15 s before the tug's burn, past the crew ship's whole visit. The player sees tug and station go, sets the station as the target, flies to 120 km and stops beside it. There the row says `Ready`, though the tanker has not been yet, and Warp goes to the moment the station becomes real. Without the tug, or when it only trims the orbit by 3 m/s, the row says `Ready` at 80 km.

From 2026-04-01 until 2026-12-31 this was the rule for the drawn flight alone, with any change of orbit counted as a move, and from 2026-10-25 a `Ready` jump allowed 2 m/s. For some hours on 2026-12-31 (PR 4205) a burn round the same body was no move at all and the jump carried the player to the ship's new orbit without fuel. That was a wrong reading of "Warp is always there".

**Why a row says `Never`.** The search ends at a flight that puts no ship into the world: a replay of a loop or route (Section 12.7), recovered later, lost later, joins another ship whose flight is not there to become real, built of parts this game does not have, or a flight that leaves nothing behind. A ship held back after a rewind with no flight of its own ahead has its reason from the hold (recovered or lost later). The words are `SpawnControlPresentation.NeverRealReasonText`. A ship that another ship's flight still damages, or takes a kerbal out of, does become real, at the last such moment, and that moment is the one its row and its Warp go to (built 2027-01-01, todo WARP-TO-REAL-LEFTOVERS). Two things can bring it back then: its own end spawn, which waits for the last hit (`GhostPlaybackLogic.BecomesRealAtUT`, Section 12.9.6), or the hold of a rewind, when its own flight is over and never plays again (`RewindVesselHold.ReleaseUT`; its row names no recording). In both cases it stands on the orbit it waits on, so the row is `Ready`, and a flight that only hits it or takes a kerbal is no departure. The hold waits until the jump has put the player down, then brings the ship back. The row says `Later`, with the reason and a greyed Warp, only where no date is known: a ship held by a running Re-Fly, or one that its hold keeps on for a flight of its own after the hit.

**Status and Warp.** `Ready`: inside both limits, Warp jumps to the moment the ship becomes real; a refusal found only at spawn time (a blocked spot, an unsafe orbit, no living crew, a launch-site retirement, a failed load) is told once after the Warp (`SpawnWarpOutcomeWatch`). `Leaves`: the ghost leaves its current orbit (onto another orbit round the same body, into another body's SOI, or down to the surface), or its place on the ground, before it becomes real; Warp jumps to just before it leaves (the jump lead), and the line under the row says where it goes and that the player has to follow it there, because it becomes real later and elsewhere. `Leaving`: that departure is due now or within those 15 s. `Passed`: the spawn time is behind the clock. `Too fast` and `Too far`: outside a limit, with the measured value. `Later` and `Never`: as above. All but the first two have a greyed Warp, and so has a `Ready` or `Leaves` row whose move is not safe (Section 14.5, step 2). The `Spawns` countdown and `Spawn date` cells show the moment the Warp acts on, and `Warp to Next Spawn` picks the earliest such moment among the rows with a live Warp.

**Ships the jump will lose.** The window asks nothing before a jump, so the hover of a live `Warp`, and of `Warp to Next Spawn`, names every ship that ends in air or ground on the way: `Warps to Y1, D01, 00:18. Lost on the way: Probe 3 (hits Mun).` It names two, those with a crew first, then `and 2 more`; empty debris is left out. With nothing to lose the hover is the usual one. Only ships that are not loaded count, as the loaded ones are the jump's own business, and only up to the alarm that stops the jump (Section 14.6.1). It is worked out when the pointer reaches the button, when the end of the jump moves, and every 5 s while the pointer stays (`JumpLossHover`, `TimeJumpManager.LossHoverBeforeJump`), by the same walk as the jump and the dialogs. No question was added: that would be a new popup.

**Spawn selection behavior:** the jump spawns the selected ghost's vessel at its chain tip, on its recorded state. Any independent chain tips chronologically before the target are also spawned, each where its own recording puts it - a ghost cannot remain ghost past its chain tip. Ghosts with chain tips after the target UT remain ghost, drawn at their recorded state for the new UT. A `Leaves` Warp places the group beside the departing ghost 15 s before its burn; nothing spawns.

**Chronological constraint:** The player cannot jump backward - only forward.

**Chained jumps:** The player can perform multiple jumps in sequence. Each jump uses its own chosen ghost and moves whatever group is around the player at that click (including real vessels spawned by previous jumps).

#### 14.6.1 A jump stops at an alarm (owner ruling 2026-12-29, "B. The jump stops there"; built 2026-12-29)

His words: "do what the stock game does when time warping and encountering an alarm", "but also check how it affects special cases like "warp to real"".

**The player's rules.** They hold for every Parsek jump: Fast Forward, a mission's "Warp to...", Warp to time, Warp to Spawn and the Real Spawn Control jumps.
1. A jump ends just before the first alarm that would stop a time warp. The alarm rings, and the player presses the button again for the rest. Stock slows the warp so that such an alarm rings at normal speed (`AlarmClockScenario.HandleWarpActions`); it does so for an alarm set to stop warp, its default, or to pause the game. An alarm set to leave warp alone does not stop a jump either. The alarm's own time already includes its margin.
2. What was to happen on arrival happens only on arrival: a ship that a Warp to Spawn makes real does not appear at a stop before it, and a watch that follows a Fast Forward does not start.
3. Warp to real in orbit: the player arrives beside the replay ship at the alarm's moment, as close as before, and it is not real yet. Another Warp keeps them together until it is. On the ground nothing moves.
4. Warp to time backwards: the rewind is done first, then the way forward stops at the alarms.
5. A Mission Rewatch holds the alarms and is not touched.

**Why.** His rulings treat a jump as a warp for routes (2026-12-16) and for crashes (2026-12-22). **Not taken:** one line in the question that names the first alarm. It leaves the alarm to ring late, after the moment it was set for, and Warp to Spawn and Real Spawn Control ask no question at all. The price: a second click.

**As built.** `JumpAlarmStop.ForJump(entry, now, target)` gives every one of these jumps its end: the target, or 1 s before the first alarm that has not rung and is set to stop warp or pause the game. The second is there so that a jump in orbit has put the ships down before an alarm that pauses the game rings. Stock rings the alarm itself. When that alarm is due within the second, the press makes no jump. An alarm at the target or after it changes nothing. After a stop one message names the alarm (`Stopped at the alarm "Burn" (3h 20m)`) in place of the usual one. The alarm is the player's and can ring while the ship beside them uses its RCS, as in a docking, when no recorded coast covers the moment: the two places recorded around it, at most 3 s apart, then say where it is (`TimeJumpPlacement.TryFindManeuverPair`, 2027-01-01). The limit of Section 14.6 still holds, so a ship that is away from its orbit at that moment gives no ride. Lane RSC-22. The jumps that ask a question first say there how far the clock will really go (`Time will advance by 3 hours and 20 minutes, to the alarm "Burn" on the way.`) and list only the ships lost up to that point, as the hovers of Real Spawn Control do (Section 14.6) and the popup of Warp to Spawn does; Warp to time backwards cannot know that before its rewind. In orbit the stop uses the placement of `dev/design-realspawn-time-jump-move.md` 4 with T1 = the stop, and the row is greyed by the gates of that move. In the Tracking Station the replay stays selected after a stop. Every jump that asks writes one `[JumpAlarm] Jump end (...)` line. **The mod Kerbal Alarm Clock** (built 2026-12-30): its alarms stop a jump by the same rule, an enabled one set to stop warp or to pause the game (`KerbalAlarmClockAlarms.ReadForJump`); the first alarm of the two lists counts. One set by the real clock (Earth time) stops none. Lane KAC-2.

### 14.7 Time Jump Scenario Walkthroughs

**Simple two-vessel rendezvous:**

| UT | State | Action |
|---|---|---|
| T0=500 | A: real. Ghost-S: 80m away. | Player sets up docking approach. |
| - | - | Player presses Warp on Station Alpha's `Ready` row (T1=1600) |
| T1=1600 | A: real, placed 80m from S's recorded end. S: real, on its recorded end state. | UT jumped. Planet rotated. A keeps its offset to S. |
| T1+ | A docks to real S. | Recording R2 starts. |

**Three vessels, player picks the middle one:**

Physics bubble at T0=500: A (real), Ghost-S1 (tip T1=1600), Ghost-S2 (tip T2=2000), Ghost-S3 (tip T3=5000). Player presses Warp on S2's row (T2=2000); S1's tip (T1=1600) is crossed on the way.

| Object | Before jump (T0) | After jump (T2=2000) |
|---|---|---|
| A | real | real, placed at its T0 offset from S2's recorded end |
| S1 | ghost (tip T1=1600) | real (tip T1 crossed) where its own recording puts it, near S2 |
| S2 | ghost (tip T2=2000) | real (tip T2 = target) on its recorded end state |
| S3 | ghost (tip T3=5000) | ghost, drawn at its recorded state for UT 2000 |

Player docks to S2. Later, if needed, presses Warp on S3's row for another jump.

**Linked chain - player must wait for full chain:**

R1 docks X to S at T1. R2 docks Y to S+X at T2. Chain: bare-S -> S+X -> S+X+Y. The player is beside bare S's ghost at UT 500, long before T1. Real Spawn Control lists it, and its Warp goes to UT=2000, when the combined vessel S+X+Y becomes real: the player arrives beside it, at the same offset from S as at the click.

T1 is NOT offered as a spawn option, because S+X is not real then - intermediate spawn suppression prevents it. The row is offered all the same: the ship beside the player does become real, only later.

**Surface base approach:**

Rover A is 50m from ghost-base S on the Mun. Chain tip at T1. Player presses Warp on Base S's row. Jump to T1. Both surface-fixed - Mun rotates, sun angle changes, but relative positions identical. Base spawns as real. Rover drives up and docks.

**Jump, then rewind:** Player jumps to T1, S1 spawns real. Player docks A to S1, commits R2. Player then rewinds to T0. Everything resets: S1 is ghost again (R1 claims it), R2 is committed and plays as ghost. The time jump left no persistent state - standard rewind rules apply.

### 14.8 Quicksave Pruning

A rewind save or rewind point file stays as long as any save file in the folder, or the loaded game, still names it. After that `ParsekFileCollector` removes it (`docs/dev/design-load-restores-the-save.md` 4.5).

### 14.9 Rewind-to-Separation and Re-Fly (v0.9)

Rewind-to-Separation lets the player roll a mission back to a decoupler/undock separation point and re-fly a fork of a committed subtree. This is the mechanism that makes recording immutability append-only (Section 14.1) rather than absolute: a committed subtree can be superseded by a re-flown fork, with the superseded rows retained and marked, never mutated. The full model - preconditions, crash-recovery journal, and effective-state resolution - lives in [`parsek-rewind-to-separation-design.md`](parsek-rewind-to-separation-design.md); the summary:

- **Invocation** (`RewindInvoker`): a gate of twelve checks (rewind design section 6.8) comes first; then it captures a pre-load reconciliation bundle, copies a Rewind-Point (RP) quicksave to the save root, and on load restores/strips/activates state, writes an atomic provisional, and drops a `ReFlySessionMarker`.
- **Subtree supersede** (`SupersedeCommit`, `RecordingTreeSplitter`): the re-flown fork appends `RecordingSupersedeRelation` rows for the superseded subtree, splitting the closure-root recording into a kept pre-rewind HEAD and a superseded post-rewind TIP. Superseded rows are retained, never deleted.
- **Merge journal** (`MergeJournalOrchestrator`, `LoadTimeSweep`): the merge is driven through crash-recovery checkpoints; after a crash the next load always finishes the merge (it never rolls back), and a load-time sweep validates the marker and discards zombie provisionals.
- **Effective state** (`EffectiveState`): visibility and ledger reads resolve through the Effective Recording Set / Effective Ledger Set (ERS/ELS), which walk supersede relations so only the winning fork is surfaced.

---

## 15. Ghost Implementation

### 15.1 Ghosts Are Purely Visual

Ghosts are playback-only visual objects. They never become real vessels. They never carry enough state to be "promoted" to real vessels. There is no "take control of a ghost" feature — this is explicitly out of scope due to the complexity of reconstructing full vessel state from recorded data mid-flight.

### 15.2 Raw Unity GameObjects

Ghosts are implemented as raw Unity GameObjects with meshes cloned from part prefabs — NOT as KSP Vessel objects. All visual effects (engine flames, staging, parachutes, solar panels, etc.) are re-implemented by Parsek specifically for ghost playback.

**Advantages:**
- Ghosts are invisible to KSP's vessel management — no tracking station entries (unless explicitly registered), no persistence overhead, no accidental interaction with game systems.
- No KSP per-vessel overhead (orbit calculation, thermal simulation, resource processing).
- Cleaner separation of concerns.
- Safer — no risk of ghost state leaking into the save file or confusing other mods.

**Tradeoffs:**
- All visual effects must be manually re-implemented for ghost playback.
- Modded parts with custom shader effects or animations may not replay perfectly.

**Performance:** Since ghosts are not KSP Vessels, the ghost count limit is driven purely by Unity rendering cost (draw calls, polygon count), not by KSP's vessel management overhead.

### 15.3 Ghost Interaction Rule

Ghosts do not physically interact with anything:
- No collisions with real vessels, terrain, or other ghosts.
- No resource transfer to or from ghosts.
- No docking with real vessels (ghost docking events are visual only — the ghost approaches and despawns at the merge point).
- The player cannot click on or select ghosts for vessel control.
- EVA kerbals pass through ghosts without interaction.

Ghosts are visible scenery. They make the world feel alive but do not participate in game mechanics. The one exception is communications: a ghost relays signal and can be a probe control point exactly as the real vessel would (section 15.6).

### 15.4 Ghost Visual Identity

A ghost has no label in the flight view. On the map and in the Tracking Station it is named `Ghost: <vessel name>`. The state of a ghost chain is in the hover of its Recordings row, with a date and never a raw UT: "Ghost until <date>, then the real ship appears.", or, when the chain ends in a lost, recovered or dismantled ship, "Ghost: this ship was lost, recovered or dismantled later, so it does not come back." (owner, 2026-12-29).

A visual treatment (transparency, color tint, outline) is not built. One would have to leave the vessel's shape readable and look the same on every kind of ghost.

### 15.5 Ghost World Presence

Ghosts represent vessels that exist in the world pending chain resolution. They participate selectively in game systems:

**Tracking station:** Every visible ghost has a row named `Ghost: <vessel name>` with the stock icon of its vessel type (owner ruling 2026-11-29). The info panel is stock's; it does not say when the ghost becomes real.

**Map view:** The ghost has a stock orbit line and icon; its label is the name `Ghost: <vessel name>`. The player can set a ghosted vessel as a navigation target - approach vectors, closest approach markers, and relative velocity all work normally. In the flight view the target marker, its distance and the navball point at the middle of the drawn hull (owner request 2026-12-31); with no hull drawn they point at the ghost's place on its orbit.

**Near ghosts (within 50 km, Section 11.4):** a Unity GameObject with the vessel's mesh, plus a CommNet node at the ghost's position with antenna data derived from its snapshot (Section 15.6).

**Far ghosts:** No mesh. A CommNet node at the ghost's position, plus a tracking station entry and map view marker. This is the minimum representation for a ghost that is far from the player but still participates in the communication network.

**Implementation: ProtoVessel-based map presence.** Every visible ghost gets one lightweight ProtoVessel for its whole life, set to the recorded place where no orbit is its path (launch, descent, ground) (single `sensorBarometer` part, `DiscoveryLevels.Owned`). This provides automatic tracking station entries, orbit lines via `OrbitRenderer`, map icons via `MapObject`, and `ITargetable` navigation targeting - all from a single `ProtoVessel.Load()` call. Ghost ProtoVessels are prevented from entering physics simulation via a Harmony prefix on `Vessel.GoOffRails`. They are stripped from saves in `ParsekScenario.OnSave` and reconstructed from recording data on load. A `CommNetVessel.OnStart` patch suppresses the duplicate CommNet node (the ghost's CommNet node is `GhostCommNetManager`'s, section 15.6). Tracking station Fly/Delete/Recover actions are blocked via Harmony patches on `SpaceTracking` methods. All `FlightGlobals.Vessels` iteration sites and vessel GameEvent handlers in Parsek have `GhostMapPresence.IsGhostMapVessel(pid)` guards. Full design in `docs/dev/done/research/ghost-map-presence-design.md`.

**Ghosts are invisible to the recording system.** Ghost mesh GameObjects are raw Unity objects (not KSP Vessels). Ghost map ProtoVessels ARE in `FlightGlobals.Vessels`, but every recording system path has an `IsGhostMapVessel` guard that excludes them. The background recorder, flight recorder, spawn collision detector, and all vessel event handlers skip ghost ProtoVessels. If a ghost flies through the physics bubble during an active recording session, the recorder does not see it.

### 15.6 Ghost CommNet Relay

**The rule (operator ruling 2026-09-26).** For CommNet, a ghost replaying a committed recording IS the vessel it replays. While that ghost exists in the timeline, its antennas relay signal for live vessels, and it is a probe control point when its recorded crew qualifies, exactly as the real vessel would be at that moment. When the recording ends and the vessel spawns, the real vessel's own stock CommNet node takes over and the ghost node goes away.

**Gameplay scenarios (binding).**

1. **Relay on its way.** The player records a relay flying to Duna and commits it, rewinds, and launches a probe. While the relay's ghost replays the transfer, the probe routes signal through it. When the recording ends at Duna, the relay spawns as a real vessel and stock CommNet carries on without a gap.
2. **Constellation dropped off mid-mission.** A carrier deploys three relays. Each separated relay is its own recording and relays from its separation onward. The carrier relays only with the antennas it keeps.
3. **Crewed ship with a control point.** A crewed Duna ship ghost carries an RC-L01 remote guidance unit and a pilot. A probe the player flies now stays under full control through the ghost even when there is no path to KSC (Duna behind the Sun, or the ghost has only direct antennas).
4. **Mun far side, early career.** A crewed control-point ghost in Mun orbit lets a lander be flown on the far side with no relay network at all.
5. **Jool mothership.** The ghost mothership makes the Jool system flyable for probes launched later, for the length of its ghost window.
6. **Control unit without qualifying crew.** It relays only, no control, as in stock.
7. **Science.** Transmissions route through ghost relays. As in stock, the first hop's relay power sets the transmit rate.
8. **Occlusion.** The node sits at the ghost's recorded position at the current UT, so a ghost relay behind the Mun cannot relay through the Mun.
9. **Deployable antennas.** A deployable antenna relays only while its recorded state is extended. A relay that unfolds after fairing separation joins the network at its recorded deploy event and leaves it at a recorded retract or break.
10. **Destroyed vessels.** A vessel that is destroyed in its recording relays until the recorded destruction and never afterwards.
11. **Loops.** Only the real run relays: the recording's own window up to its spawn. Loop replays and overlap copies are visual repeats and carry no signal.
12. **Hidden ghosts.** A recording whose playback is switched off still relays. Hiding is display only, and the timeline still spawns the vessel.
13. **Recordings no longer on the timeline.** Superseded, rewind-retired and historical-never-replayed recordings get no node. Neither does a recording suppressed because its real vessel already exists; the real vessel carries its own node.
14. **Vessel types stock ignores.** Debris, flags, deployed science parts and space objects get no node, as in stock.
15. **Chain-ghosted real vessels.** A real vessel despawned because a committed future recording claims it keeps relaying until it reappears, with exactly one node for it at any moment: from its despawn snapshot (or the copy a rewind or a Re-Fly holds of it, 14.1) until the first recording that carries it starts, then through each recording that carries it (docked into another vessel, it relays through that vessel's recording), and between two of them from the end state of the one that ended, at its terminal orbit or landing spot propagated to now, until the next claim or recording of it takes over. The same between-recordings hold covers any recording whose real terminal spawn a later continuation owns (a superseded terminal spawn). A ship that left the Sun for good relays along its open path the same way (`EscapingEnding.HoldEnding`, 2027-01-02). An escape from a planet or a moon is not held, where the watch's gap coast and the map hold nothing either: the ship goes on around the next body, which its last orbit does not say (todo ESCAPE-END-COMMNET-ONLY). A vessel with no known takeover is not held open-ended. A ship recovered or terminated later relays the same way from the end of its recording until that date. The Tracking Station relays through the ships a rewind holds as well (owner ruling 2026-12-29, 14.1; it replaces the silence accepted on 2026-11-16). A despawn snapshot exists in FLIGHT only; the Tracking Station despawns no vessel, so a claimed ship no rewind holds is the real one there and relays itself.
16. **Held ghosts.** A ghost held past its end while its spawn is retried keeps relaying until the vessel spawns or the hold gives up. There is no gap at its end in either scene: a host that ticks slower than every frame (the Tracking Station) works out the hold shortly before the end, so the node stays lit across it.

**Scenes.** FLIGHT (flight view and map view) and the TRACKING STATION, which draws the links. The Space Center and the editors have no consumer, so there are no nodes there. Scenario 13's replay scope is the same in every scene: FLIGHT, the Space Center and the Tracking Station each note every committed recording's playhead every frame, so a Tracking Station entered straight from a loaded save latches a recording whose window is still ahead (a hidden one included), and never one whose start is already behind the playhead.

**The node.** One free `CommNode` subclass per recording, keyed by recording id (never by the craft-baked pid).
- It overrides `position` to return `precisePosition`, because stock's getter reads a transform the node does not have and the CommNet UI would throw.
- `name` is `ParsekGhost:<recordingId>` and `displayName` is the vessel name.
- Both antennas carry a range curve. Stock evaluates it on every link, so a null curve breaks the whole network.
- The position is set in the node's CommNet pre-update hook, at the current UT, from the recorded trajectory. It does not depend on a ghost mesh existing. When the position cannot be resolved (for example a Relative section whose anchor is missing), the node's powers are zeroed for that rebuild; it is never left at a stale position.
- Registration and removal run from the scene host's Update, never inside the pre-update hook, which stock iterates by index.
- On `GameEvents.CommNet.OnNetworkInitialized` (a network reset or a settings change) every node is re-added with its powers recomputed.

**Antenna power.** Derived, never stored; the recording format is unchanged.
- Antennas come from the recording's vessel snapshot. That is the end state, or the start-state visual snapshot when the vessel was destroyed.
- For each antenna, its part prefab supplies power (including upgrades, through `CommPowerUnloaded`), type, combinability, exponent and range curve.
- Powers are combined by stock's algorithm (`CommNetVessel.UpdateComm`), including the relay/transmit split, then scaled by `CommNetParams.rangeModifier`.
- A deployable antenna follows its recorded `DeployableExtended` / `DeployableRetracted` / `DeployableBroken` events; otherwise the snapshot state (`CanCommUnloaded`) decides.

**Control point.** Stock's rule, applied to the recorded vessel:
- a `ModuleProbeControlPoint` that can operate;
- at least `minimumCrew` recorded crew with pilot skill (`FullVesselControlSkill`), looked up by name in the roster (an unknown name does not count);
- multi-hop from the module's own flag.

**Other mods.**
- **CommNet off.** When CommNet is disabled, by difficulty or by RemoteTech (which replaces CommNet), stock creates no CommNet scenario, so no ghost node is registered. Ghosts do not count under RemoteTech's own network.
- **Mods that replace CommNet types** (RealAntennas, CommNetManager-derived networks): ghost nodes register only when the network and range-model types are stock ones; otherwise a one-time log line records the skip.

**Ghost map ProtoVessels** keep their `CommNetVessel` suppressed (`GhostCommNetVesselPatch`). The marker is a single barometer part and must not become a second, zero-power node for the same ghost.

**Live proof by lane (2026-09-26).** Flown and armed: `CN-1-ghost-commnet-relay` / `CN-1T-ghost-commnet-relay-ts` (FLIGHT / Tracking Station) prove scenarios 6 (an uncrewed RC-L01 relays without control), 11 (a looped recording whose real run is over has no node) and 12 (a playback-disabled recording relays), and that a registered ghost node is the only way home for a free endpoint (the relay half of 1, and the control-source half of 3). Also flown and armed: `CN-2-ghost-commnet-live-probe` proves 1, 3 and 8 on a real live probe's own `ControlPath` (the DD1 probe behind Duna; reading run `2026-09-26_2030`); `CN-3-ghost-commnet-timeline-warp` proves 9, 10 and the spawn hand-off of 1 across one rails warp (reading run `2026-09-26_2053`: an orbital end spawns in the same frame at its EndUT even during warp, so no node is ever held there). Scenarios 2, 4, 5, 7, 13, 14, 15 and 16 (the held-node position) are unit-tested only.

### 15.7 Passive Resource Generation During Ghost Windows

Passive background processes (science lab processing, ore drilling, ISRU conversion) generate resources on real vessels over time. When a vessel is ghosted, these processes are not running — the ghost is a Unity GameObject, not a KSP Vessel.

**This is not a gap.** All passive earnings were already captured during the original playthrough and exist as committed game actions on the timeline. The game actions system's recalculation walk processes them regardless of ghost status. Science a lab transmits (or pays out on recovery) during the recording's time span is an immutable `ScienceLabEarning` action on the timeline; data the lab is still processing travels in the spawned vessel's snapshot. Funds from contract milestones are on the timeline. Everything is on the timeline.

After the chain tip fires and the real vessel spawns, all passive processes resume normally from that point forward. Any new passive earnings are captured when the player eventually commits.

**A jump is working time, like a stock warp (owner ruling 2026-12-29, "Like stock time warp").** The player's rule: drills, refineries and labs work for the whole time a Parsek jump skips, up to where it really ends when an alarm stops it (Fast Forward, warp to a time, Warp to Spawn, Real Spawn Control), on every ship that was there before it, near or far. A ship that only appears during the jump comes with the tanks and the clocks its recording ended with and catches nothing up (owner ruling 2026-10-17).

- **Ships that were there.** Parsek leaves their clocks alone. Stock works off the time since a converter last ran, in slices of 6 hours at most (`BaseConverter.GetDeltaTime`): a loaded one on its next fixed updates, one farther away when its ship loads. Wild Blue's part clocks catch up the same way. Four mods get help from `ConverterJumpPolicy.Apply`, right after the clock moves: a loaded Orbital Material Science lab counts ticks, not the clock, so the jump is added to the work it owes; and Wild Blue's scenario module, which works for all unloaded ships off one clock, runs at once, so that a ship put back a moment later gets no share of the jump. For Background Resource Processing every unloaded ship is worked up to the new time at once, so that a route that stops there right after the jump finds what was made and no more. A gas scoop of SpaceDust has no clock to catch up, so the mod's own gathering runs once for the whole jump, at the place and speed the ship has then (`GasScoops.WorkThroughJump`); like the mod's own work for ships far away it uses no power for that time, but a scoop near you must have power at the jump. A miner that was put back a few seconds before the jump counts as there: KSP switches its drills off while the ship waits for ground contact, so the jump starts them again before stock works it off (`SpawnedHarvesterRestore.CarryThroughJump`). Stock time warp started in those seconds is working time too: the drills stay off until the ship stands, and then get their clock back to where they stopped, so stock works the warp off.
- **Ships put back.** Every jumped span since the last load is remembered. The spawn moves each work clock of the snapshot on by the part of those spans that lies after the clock and after the recording's end (`ConverterJumpPolicy.ApplyToSpawnSnapshot`): stock's `lastUpdateTime` and the clocks `ModClockKey` names. A mod that runs converters on unloaded ships starts from the tanks and the clock of the recording's end. A ship that never left the world (a stale chain tip taken away and put back in its place, a ghosting that failed) keeps its clock as it is.
- **Rewind.** The save a rewind loads holds the tanks and clocks of its own time, and a ship a saved flight goes on with is a replay until its date, so the work of a jump is not paid twice.

**Why:** supply routes deliver in a jump (2026-12-16) and a ship that would crash in it is lost (2026-12-22), so a route could empty a depot in a jump while the depot's refinery made nothing. The player reads which ships crash before he jumps: in the question of the jumps that ask one, in the hover of Real Spawn Control's Warp (Section 14.6), in the popup of Warp to Spawn. The rule before it, "a jump is not production time", rested on this section alone, on no dated ruling.

### 15.8 Ghost Visual Effects and Audio

Every effect on a ghost is rebuilt by Parsek from the part prefabs and the recording; nothing is copied from a live vessel. Following the minimal-recording principle, the recording stores threshold crossings (the `PartEvent` stream of Section 4.3), and anything derivable at playback (reentry heating, audio choice) is derived, not stored.

- **Engines** (`EngineFxBuilder`). At ghost build, each engine module's particle FX is built from the part's EFFECTS node (or its legacy top-level `fx_*` keys); `EngineIgnited` / `EngineThrottle` / `EngineShutdown` events at their recorded UTs drive emission. `EngineThrottle` is written for every 0.05 of movement and once more at the value the throttle comes to rest on (within 0.001 for 1 s, more than 0.01 off the last event; `FlightRecorder.CheckEngineTransition`, both recorders, engines that wrote an event in this session). The recorder keys engines by `(ulong)pid << 8 | (uint)moduleIndex`, so a part may carry up to 256 engine modules.
- **RCS.** `RCSActivated` / `RCSThrottle` / `RCSStopped` carry a normalized aggregate power; the recorder tracks them in their own dictionaries (`activeRcsKeys` / `lastRcsThrottle`), so RCS and engine keys may overlap.
- **Part state.** Deployables, gear, cargo bays, lights (including blink), fairings, parachute stages, robotics, heat animations and inventory placements replay from their events. A wheel that breaks, and its repair by a kerbal, are recorded and shown on the ghost (owner ruling 2026-11-07; `WheelBroken` / `WheelRepaired`). A jetpack burst shorter than 0.2 s is not recorded (owner ruling 2026-12-20; `FlightRecorder.EvaThrustMinRunSeconds`). `Decoupled` and `Destroyed` hide the part's subtree. A robotic part that spins without end replays its recorded speed, not single angles. An arm that walks (docked at both ends, it lets go of one) stays on the ghost and hangs by the end that still holds (`DockedEndSwitched`; todo INFERNAL-ROBOTICS-CONNECTION-PACKS).
- **Asteroids and comets** (`SpaceObjectGhostVisual` / pure `SpaceObjectGhostModel`). Stock builds a rock's mesh at runtime: `ModuleAsteroid.OnStart` / `ModuleComet.OnStart` seed Unity's Random with the persisted `seed`, draw `radius = prefab.radius * Random.Range(minRadiusMultiplier, maxRadiusMultiplier)`, load the procedural prefab at the persisted `prefabBaseURL` (`Procedural/PA_<class>` / `Procedural/PC_<class>`), call its public `Generate(seed, radius, ...)` and destroy the part's `potatoroid` placeholder. The ghost builder repeats that from the snapshot's MODULE node on a detached object (parent null; Unity's Random state restored), copies the visual mesh, destroys the generated object before `SpaceObjectCollider`'s coroutine can build a collider, and puts the rock at the part origin in place of the placeholder (`currentState = 2` keeps stock's secondary material and emissive colour). One mesh per (part, URL, seed, state) is cached for the process and shared by every ghost of that rock. Fallbacks, each logged on the `RockGhost built: path=...` line: the placeholder scaled to the drawn radius when the generator fails (`scaled-prefab`), the plain placeholder when no seed or prefab is known (`prefab-lump`). A comet's tail and coma are scaled-space VFX driven by a live `CometVessel` (orbit driver, sun direction), so a comet ghost gets the rock at the right size without them. Map and Tracking Station ghosts are the ProtoVessel stand-ins of Section 15.5 and are not affected.
- **Reentry** (`GhostVisualBuilder.TryBuildReentryFx`): fire particles over a combined emission mesh, an additive flame-shell overlay and part-material glow. It is built lazily, and only for a trajectory with reentry potential (`TrajectoryMath.HasReentryPotential`: any orbit segment, or a sample at 400 m/s or more). Intensity is computed each frame from the playback speed and the body's atmospheric density and Mach number (`ComputeReentryIntensity`), matched to stock aeroFX: nothing below Mach 2.5 or near the top of the atmosphere.
- **Explosions.** A recording whose terminal state is Destroyed fires one explosion at its end (`GhostPlaybackLogic.ShouldTriggerExplosion`), and an individual `Destroyed` part event explodes at that part through stock `FXMonger.Explode` with the part's `explosionPotential`.
- **Audio** (`GhostAudioPresets`). Engine loops are chosen by propellant and thrust class (light / medium / heavy at 50 kN and 300 kN) from stock clips, independent of the part's EFFECTS AUDIO config, which sound mods delete. At most 4 looped sources play per ghost, ranked by priority and distance; explosion one-shots pick a clip by explosion power.

### 15.9 Mod Compatibility for Ghost Visuals

Ghosts load part meshes from whatever parts the original vessel used, including modded parts. Base mesh rendering works for any part. Custom visual effects from mods may require explicit support. Unsupported modded visuals degrade gracefully — the mesh is in the right place but the custom animation doesn't play.

**Waterfall and ReStock: ghost FX recovery.** Waterfall config packs (Stock Waterfall Effects) replace stock engine and RCS particles with Waterfall plumes and delete the stock EFFECTS definitions the ghost FX are built from; ReStock re-authors stock parts' EFFECTS in its ModuleManager patches. In flight a ghost draws the part's own Waterfall plume, driven by the recorded engine and thruster power (`GhostVisualBuilder.WaterfallPlumeFx.cs`, `WaterfallPlumePlan.cs`, `GhostWaterfallPlumes.cs`; contract in `docs/dev/mod-compatibility-notes.md`, "Waterfall plumes on ghosts"). Where no Waterfall plume is built, Parsek recovers a ghost plume from the pristine configs instead of drawing nothing:

- `WaterfallCompat.cs` is the per-part gate (a name check for `ModuleWaterfallFX`, with no compile-time Waterfall reference). With the gate closed, a stock install behaves identically.
- `PristinePartFxResolver.cs` reads the part's pre-ModuleManager EFFECTS node, per-ordinal engine / RCS effect names and legacy `fx_*` keys from its on-disk `.cfg` (ModuleManager patches the GameDatabase in memory only); `EngineFxBuilder.TryApplyPristineEngineFxFallback` and `GhostVisualBuilder.TryApplyPristineRcsFxFallback` consume it.
- `ReStockPatchFxIndex.cs` is a lazy per-session index of the EFFECTS ReStock authors for stock parts, parsed from ReStock's patch files on disk. A missing ReStock directory is a permanently empty index. `HasAuthoredEffectsFor` stands down Parsek's hardcoded stock per-part FX tunings for a part ReStock re-authored (gated on ReStock, not on Waterfall).
- Two hard rules. Never add `Effects/` to the shared `TryResolveFxPrefabExact` probes: legacy `fx_*` names resolve through KSP's builtin `Effects/{name}` path on their own, and stock paths rely on the deliberate `fxPrefabFallbacks` substitutions. Match a fresh `EFFECTS` patch node by its exact name, never `!EFFECTS` (a delete).

Parity instruments are `GhostFxFingerprint.cs` (`[FxFingerprint]` lines per built part) and `GhostFxEmissionProbe.cs` (`[FxEmissionProbe] measured:`, the measured particle direction). The full contract is `docs/dev/mod-compatibility-notes.md`, "Waterfall ... and ReStock".

### 15.10 Watch Mode (Camera Follow)

`WatchModeController` (owned by `ParsekFlight`, flight scene only) locks the flight camera onto a ghost so the player can follow a replay, then hands the camera back. It is a camera only: the ghost stays visual and the active vessel stays under KSP's control.

- **Entry.** `EnterWatchMode(index)` is reached from the Watch buttons of the Recordings table, the Missions window and the Timeline; pressing it again on the watched recording exits. Entry is refused for a recording suppressed by an active Re-Fly session, for a recording with no ghost state, and, when no far watch is available (the ship is not safe on rails), for a ghost on another body than the active vessel or at or beyond `WatchEnterCutoffMeters` (50 km; owner ruling 2027-01-01, 200 km before) from it, which posts `Ghost too far to watch (Nkm, max 50km)`: the floating origin, terrain, atmosphere and skybox are all anchored to the active vessel. With a far watch available, such a ghost starts a far watch directly (below). If the active vessel is not in a safe situation, `Your vessel continues unattended` is shown.
- **While watching.** A control lock (`ParsekWatch`: staging, throttle, vessel switching, EVA input, camera modes, pitch) keeps keys from reaching the unattended vessel, and KSP's pivot tracking is turned off so Parsek drives the camera. `V` toggles Free / Horizon-Locked framing, `W` cycles to the next watchable ghost (not debris, on the same body, drawn, and within 50 km of the watched one), and `[` or `]` exits (Backspace is stock's Abort key). Inside the exit cutoff the watched ghost is forced to full fidelity (mesh, part events, positioning) whatever its rendering zone.
- **Range exit.** The camera leaves a ghost that passes `WatchExitCutoffMeters` (55 km, a 5 km hysteresis band over entry) for `WatchExitCutoffDebounceFrames` (3) consecutive frames, so one stale distance across a floating-origin seam does not exit. Three consecutive frames with no usable camera target also exit (`WatchNoTargetExitFrames`). The range exit applies only when the far watch does not take over.
- **Far watch.** When the player's ship is safe on rails, `FarWatchController` takes the watched ghost over at 50 km from the ship, before the range exit: an invisible one-part camera drone becomes the active vessel and is moved along the ghost every physics tick, so the floating origin, terrain and main body follow the camera, at any distance and any body. The ship coasts packed, and its recording backgrounds and resumes as the same recording. The far watch hands back to this near watch when the ghost comes within 30 km of the ship on the ship's body; `[` `]` or W* hand back to the ship. A watched ghost that becomes a real vessel ends the watch on the ship too, with one screen message naming the new vessel (owner ruling 2026-12-01 11:29Z); the spawned vessel takes focus only when the ship cannot. `W` keeps its meaning (the next watchable ghost within 50 km of the watched one). The overlay distance is to the ship. Design: `docs/dev/design-far-watch.md`.
- **Chains and loops.** When the watched recording ends, the camera follows onto its continuation (`TransferWatchToNextSegment`, keeping the camera framing), during a short end hold when that ghost has not spawned yet. When nobody recorded the time before the next piece, the ghost coasts on its end orbit, or stands where it ended when it landed, until that piece starts and the watch goes over there. A watched part that came off a ship and is hidden by a hole in its own path keeps the watch when the path goes on within 3 s. On a loop cycle boundary or an overlap copy rebuild the camera is bridged on a temporary anchor at the ghost's last pose and retargeted to the new cycle's ghost; a destroyed cycle holds on the explosion first. Entering watch on a looping ghost that is beyond visual range resets its loop phase so it replays from the start, unless its current phase is itself watchable.
- **Exit and restore.** `ExitWatchMode` removes the lock, restores the pivot sharpness, and returns the camera to the vessel, distance, pitch and heading saved at fresh entry (hops between ghosts keep the original); if that vessel is gone it falls back to the active vessel. If the active vessel is destroyed while watching, the camera restore is skipped and KSP assigns the new vessel. A watch that ends with the camera back on the player's vessel, near or far, sets time warp to 1x whatever the rate was during the watch (owner ruling 2026-12-01, `WatchEndWarp`); a transfer between ghosts, segments or loop copies, the near/far hand-overs on the ghost and a scene exit keep the rate. An automatic exit (range cutoff, end of playback, lost target) keeps the watched lineage protected until a computed UT (`GhostPlaybackLogic.ComputeWatchLineageProtectionUntilUT`), so the watched flight's debris does not vanish the moment the camera leaves.
- **Index contract.** The controller keys its state by committed-list index plus recording id and rebinds through the committed-list notifications (`OnRecordingInserted` / `OnRecordingDeleted`).

### 15.11 Position Between Recorded Samples

A ghost is exactly on its recorded position at every sample time. Between two samples it is drawn on the straight line between them, with one rule on top: **a ghost that coasts, or burns steadily, follows its path's curve between recorded positions** (`CoastArc`). A straight line cuts `g * dt^2 / 8` below the orbit, 1.3 m for samples 3 s apart in a low Mun orbit, which shows as a bob against a real vessel beside it.

For a coasting pair the curve is the world-space cubic Hermite `TrajectoryMath.TryInterpolateWorldHermite` with end velocities made from the two positions and the body's gravity, Coriolis and centrifugal acceleration. The recorded velocities are not used for it: they are stored in the world axes of the moment of recording, some in the rotating and some in the inertial frame, so at playback they point elsewhere. The curve passes through both samples, so a pair on the curve beside a pair on the line leaves no step.

- **Which pairs.** Both samples in one ExoBallistic section's body-fixed samples, on one body, with a dip of at least 2 cm, and the acceleration measured from the neighbouring samples within 10 percent of gravity at each end that has a neighbour (at least one must). Anything else in such a section (an RCS push) and every other kind (atmosphere, approach, surface, a section seam, a body change) keeps the line; a burn has its own rule, next. The pair and its neighbours are read from the section's own samples, never from the flat point list, so an anchor-local offset at a shared time cannot be read as a place. The answer depends on the recorded samples alone.
- **Under thrust** (an ExoPropulsive section). The engine's push is not known, so the change of velocity over the pair is read from the two recorded velocities (`CoastArcKick`). They are stored in world axes turned about the body's axis by an angle nobody recorded; the pair's own displacement gives that angle, because a steady burn's mean velocity points along it. The pair is used only when the two then agree within 9 percent (surface or orbital velocity, whichever fits), so an engine that starts or stops inside the pair keeps the line, and so does a pair too slow to read the angle or with a dip under 2 cm. Half the change is kept in the pair's own axes (up, pole, east), so the curve needs nothing of the moment of playback.
- **Every reader agrees.** The drawn ghost and its LateUpdate re-apply, the far watch and distance resolver, the map icon in flight and in the Tracking Station, and the recorded anchor pose a Relative section is placed from all use the same pair test and the same curve.
- **What a Relative section was measured from.** Offsets from a live anchor need the anchor on the curve. Offsets from a ghost anchor (a Re-Fly beside a replayed vessel) were measured from the line, because the recorder resolves a ghost anchor without the curve, so the section keeps the line. `RelativeAnchorCoastArc` reads which one it was from the section's own body-fixed shadow, once per section; while the anchor does not resolve there is no answer and the curve is used, and it asks again after 64 calls, then twice as many each time up to 4096, and at once when a reader's own resolve of that anchor gets through.
- **Nothing stored changes.** The recorders never ask for the curve and no recording is rewritten.

Where the samples end and an orbit goes on, the ghost goes on from where it was:

- **A predicted orbit after the last sample.** What the sample and the orbit lie apart at the sample's own time fades over 5 to 10 s. Both are placed in space at that time (`ContinuityAnchorInSpace`): a sample is a place over the ground, and the ground has turned since.
- **A moment left out beside a recorded orbit.** The recorder can leave up to 0.5 s between its samples and a stored orbit, on either side. The orbit is flown on across it (`OrbitAcrossShortHole`). Every draw path of the engine asks for it before it places a ghost by its flat points (`TryPositionAcrossShortHole`), with the orbits the launch flies: a launch turned or aimed again never takes the recorded one, and stays on its samples when it has none of its own there. Where the launch waits at the end of that orbit, the hole belongs to what follows the wait: the orbit is drawn there with the turn of the samples after it, and from the place its way down begins at. A longer hole is missing coverage, and an orbit of a ship on the ground is not used.
- **A ship whose recording begins with missing seconds and then an orbit.** It is drawn from the recording's start on, on that orbit, when at most 30 s are missing (`PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT`; a lander undocked in orbit that came 16 s late, todo GHOST-OF-A-DEPLOYED-PART-COMES-LATE). Not for debris, not in the air, not on the ground, and not when anything was sampled before the orbit. The recording is not changed.

**An anchor whose attitude nobody recorded.** A Relative section is an offset in its anchor's own axes. An anchor on a stored orbit without `orbitalFrameRotation` is drawn along its path, which is a guess, and such an offset would put the ship anywhere round it. The section's own `bodyFixedFrames` then place the ship (`RelativeAnchorResolver.SettleOnOwnSamples`), turned in a loop as the anchor is. An anchor on an orbit without points stays in space even where the ground turns on, and what is beside it goes with it (`LoopTurnBack.AnchoredShiftFor`).

---

## 16. Data Flow Summary

### 16.1 Recording Phase

```
Player flies missions, switches vessels, interacts with world
  |
  +- Focus vessel -> ACTIVE recording (full trajectory + all events)
  +- Other vessels of the same flight nearby -> BACKGROUND recording (reduced trajectory + discrete events)
  +- On-rails vessels -> ORBITAL CHECKPOINTS at key moments
  +- Focus switches -> logged with UT
  +- Environment transitions -> trigger track section boundaries
  +- Reference frame transitions -> trigger track section boundaries
  +- Scene changes / time warp -> checkpoint all session vessels

Output: RecordingTree with multi-vessel, multi-track data
```

### 16.2 Merge Phase

```
RecordingTree
  |
  +- For each vessel: select highest-fidelity track at each UT
  +- Stitch into continuous single-source tracks
  +- Snap-switch at source boundaries (logged discontinuity)
  +- Collect DAG events into recording tree

Output: Merged Recording per vessel + RecordingTree (DAG)
```

### 16.3 Playback Phase

```
Committed timeline with recordings
  |
  +- Ghost chain evaluation on scene load:
  |    +- Walk committed trees for vessel-claiming events
  |    +- Ghost claimed pre-existing vessels
  |    +- Compute chain tips and spawn suppression
  |
  +- For each recording active at current UT:
  |    +- Under 10 km -> full mesh, part events, engine / RCS / reentry FX (Section 11.4)
  |    +- 10 to 50 km -> coarse mesh, no FX
  |    +- Past 50 km -> no mesh; position, map presence and CommNet go on
  |
  +- For looped recordings:
  |    +- Draw the recorded path at the current loop phase
  |    +- A dock at another mission's station -> relative to the live station (Section 10.2)
  |
  +- Chain-tip spawn: when recording ends, check chain status
  |    +- Intermediate link: suppress spawn, continue ghost
  |    +- Chain tip: spawn real vessel (with PID preservation)
  |    +- Apply collision detection, terrain correction, ghost extension
  |
  +- Part events fire at recorded UT for all visible ghosts
```

---

## 17. Recording File Format

### 17.1 Version Header

Every recording carries two load-gating discriminators: `RecordingFormatVersion` (currently 2; 1 is still read, see 20.1) and `RecordingSchemaGeneration` (currently 4). Any code that reads a recording or sidecar checks both first via `RecordingStore.IsRecordingSchemaCompatible`. A mismatched format version or an older/newer generation is rejected with a clear reason (`generation-missing`, `generation-older`, `generation-newer`, `format-version-mismatch`) rather than attempting to parse a shape it was not built for.

**1.0 baseline and the upgrade lane.** Format 1 / generation 4 / tree format 0 / PSN0 format 0 is the 1.0 save-format baseline, registered with every other persisted format in `SaveFormat.cs` (one row per format: name, on-disk key, baseline, live constant). Every gate classifies a stored number through `SaveFormat.Classify` as Missing, PreBaseline, Upgradable (baseline <= stored < current), Current or Newer. Current loads; Upgradable loads only when the format's upgrade steps (`SaveFormatUpgradeStep`, one per `from -> from + 1`) are registered, and the reader then runs them on a copy of the node (`RecordingTreeRecordCodec.TryUpgradeRecordingNode`) and stamps the recording current; an Upgradable stamp with no registered path is rejected as `generation-older`. PreBaseline and Newer stay rejected with the reasons above, and a committed tree they reject is kept inert (`InertRecordingTrees`). The same routing covers the PSK0 / PSN0 header probes (a binary layout step is a decode branch in the reader, registered with a null node delegate) and the metadata-vs-sidecar stamp check (`RecordingSidecarStore.SidecarStampsAgreeWithMetadata`: an upgraded recording accepts its sidecar at the stored Upgradable stamp). The recording format is the one format above its baseline today: its registered 1 -> 2 steps are decode branches, so a format-1 recording loads through the row-layout reader, keeps its number and is not converted (Section 20.1). The tree's own `treeFormatVersion` is checked too (`RecordingTree.TreeFormatRejectReason`): a newer tree format is rejected as `tree-format-newer` (a committed tree is kept inert), an Upgradable one runs the tree-format steps, a missing or pre-baseline one loads best effort as format 0.

### 17.2 Upgrade, Never Reset

From the 1.0 baseline (policy: `docs/dev/design-save-format-policy.md`) a bump never resets: it registers the upgrade step from the previous value (section 17.1), so every 1.0+ recording keeps loading. Recordings written by a newer generation, or before the baseline, are rejected on load (and their committed trees kept inert), not partially parsed or played back at reduced fidelity.

### 17.3 Separation of Concerns

```
Save file (ScenarioModule — persisted in .sfs):
  RecordingTree metadata:
    - Id, TreeName, RootRecordingId, ActiveRecordingId
    - BranchPoints (full serialization including type-specific metadata)
  Per-Recording metadata:
    - RecordingId, TreeId, VesselName, VesselPersistentId
    - DAG linkage (ParentRecordingId, ParentBranchPointId, ChildBranchPointId)
    - Loop config (LoopPlayback, LoopInterval, LoopAnchorVesselId, LoopAnchorBodyName)
    - Spawn state (VesselSpawned, SpawnedVesselPersistentId)
    - Terminal state, rewind save references
    - Sidecar file path reference
  Committed tree list (ordered by commit time)
  NOT persisted: ghost chain state (re-derived on every load from committed trees)
  NOT persisted: BackgroundMap (runtime only)

Sidecar files (per recording: <id>.prec, <id>_vessel.craft, <id>_ghost.craft):
  - Format version header
  - TrajectoryPoints (per Recording, per TrackSection)
  - OrbitSegments (per TrackSection, plus legacy flat list)
  - PartEvents (per Recording)
  - SegmentEvents (per Recording)
  - TrackSections (environment, reference frame, source, boundaries)
  - VesselSnapshot and GhostVisualSnapshot (ConfigNode blobs)
  - TerrainHeightAtEnd (per Recording)
  - ControllerInfo list (per Recording)
```

This separation keeps saves lightweight and makes file-sharing natural — you share sidecar files, not save games.

---

## 18. Performance Budget

### 18.1 Cost Model

Costs that scale with ghost count:
- Unity draw calls (mesh rendering) — dominant cost for visual ghosts
- Part event processing (checking if any event fires this tick)
- Trajectory interpolation (computing position from recorded frames)

Costs independent of ghost count:
- Recording (only physics bubble matters)
- Timeline management
- Orbital propagation (cheap analytical math)
- Ghost chain evaluation (microseconds for typical tree sizes of 5-20 committed trees)

### 18.2 Profiling Guidance

The distance LOD thresholds (Section 11.4) were set from the Phase 11.5 playtest measurements and are backend-owned constants, not player settings. The architecture (zone-based rendering, looped ghost spawn thresholds, anchor-dependent lifecycle) provides the levers to retune them from new measurements.

---

## 19. Error Recovery

### 19.1 General Principle

Parsek never crashes or corrupts a save due to bad recording data. Recording failures degrade gracefully: ghosts may be missing or visually imperfect, but gameplay continues.

Ghost chain vessel conversion (Section 13.10) introduces the first modification of real game state. If ghost conversion fails, the vessel is left untouched and current behavior applies (no paradox prevention, but no data loss). The quicksave is always available as a full backup.

### 19.2 Sidecar File Errors

- **Damaged sidecar (present but unreadable):** Log warning. The whole mission is set aside unchanged and does not play; its ledger rows stay, and the next load tries again. One message per load says how many missions could not be read (owner, 2026-12-29).
- **Missing trajectory file:** Log warning. The recording loads with no flight path, so it has no ghost. Its timeline metadata and ledger rows stay, and the mission is not set aside.
- **Incompatible schema (format version or generation mismatch):** Reject on load via `RecordingStore.IsRecordingSchemaCompatible` with a clear reason (`generation-missing`/`generation-older`/`generation-newer`/`format-version-mismatch`). Do not attempt to parse. The one exception is an Upgradable stamp (at or after the 1.0 baseline, below current) whose `SaveFormat` upgrade steps are registered: it is upgraded on read (section 17.1).

### 19.3 DAG Structure Errors

- **Orphaned segment:** Treat as root segment. Ghost plays from its own trajectory data.
- **Empty child segment:** Skip that child. Other children play normally.
- **Missing merge target:** Treat as terminal event. Ghost despawns at merge UT.
- **Circular reference:** Detect during load (topological sort fails). Reject as corrupted.

### 19.4 Trajectory and Checkpoint Errors

- **NaN/Infinity positions:** Skip affected frames. Use last valid frame.
- **Invalid Keplerian elements:** Skip ghost for the interval. Attempt recovery from next valid checkpoint.
- **Position underground:** Allow it (can be legitimate). Only flag if below body center.
- **Large discontinuity (>1km):** Log warning. Interpolate over 1 second to smooth.

### 19.5 Playback and Ghost Errors

- **Station of a looped dock missing, or another launch in its place:** The approach is drawn from its recorded body-fixed samples (Section 10.2).
- **A loop with an old live-vessel anchor (Section 10.3) whose anchor is missing or on another body:** The loop is not drawn. Logged; no message is shown.
- **Part type missing (mod removed):** Skip visual event for that part. Log on first occurrence per part type.
- **Ghost mesh fails to instantiate:** Skip ghost, retry on next load. At the Space Center a build that makes no ghost at all (every part missing) is not tried again until the committed list changes or the scene reloads; the recording's end-of-flight spawn does not need the ghost and runs as before (`ParsekKSC.ShouldSkipKscGhostBuild`).
- **One recording's playback throws:** It stays alone. The playback loop of each scene (flight `GhostPlaybackEngine.UpdatePlayback`, Space Center `ParsekKSC.UpdateKscRecordingPlayback`, Tracking Station startup create and every per-recording loop of the lifecycle tick: end spawns, refresh and removal of the map ghosts, overlap copies, create) catches the throw of that one recording, logs it at Warn (recording id, vessel, exception type and message, the stack trace the first time, repeats rate-limited per id), hides its ghost (in the Tracking Station a map ghost it already has stays on the orbit it has instead) and skips it for 10 s of real time or until the committed list changes (`PlaybackEntryFailurePause`, keyed by recording id so a list shift cannot move it); the other recordings get their frame and their end-of-flight spawn. A retry never repeats a step the failed turn took: the completion mark, the loop first-run latch, the explosion latch and the Space Center spawn latch are set before the step they guard and are kept, and a time-sliced build left half done is destroyed. In flight a handler that throws while the frame tail hands out the created or completed events loses none of the later events; that delivery is not repeated, but a recording whose ghost is cleaned up past its end completes once more, as after any ghost destroy, and a vessel spawned by then is not spawned again. The Tracking Station's prefix on stock `SpaceTracking.Awake` catches everything, so stock Awake always runs. Not covered: the steps of the Tracking Station tick that work over all trees or the whole list at once (loop units, vessel names, chain walk, inactive and suppressed sets), where a throw names no recording and ends that tick; the flight map's own passes other than the overlap copies, which it shares with the Tracking Station; and the flight frame's setup before its loop.
- **Too many ghosts:** Distant ghosts degrade through the distance LOD (11.4); there is no count cap and no hard failure.

### 19.6 Ghost Chain Errors

| Failure | Recovery | Data Loss |
|---------|----------|-----------|
| Chain walker throws exception | Skip all ghosting. All vessels remain real. No paradox prevention. | None |
| Snapshot fails | Skip this vessel's ghosting. Vessel remains real. | None |
| Despawn fails after snapshot | Log critical error. Attempt restore from snapshot. Quicksave as backup. | Possible — vessel may need quicksave reload |
| Ghost GO creation fails after despawn | Vessel despawned but invisible. Chain walker tracks it as ghosted (spawns at tip). Player sees vessel disappear then reappear. | Visual gap only |
| Chain-tip spawn fails | Blocked: the ghost is kept and the spawn retried every 5 seconds. Failed outright: the hold of Section 13.5 ends it. Both are tried again after a scene load. | None |
| Save during partial ghost conversion | On load, chain walker re-evaluates. Both save and quicksave would need to be corrupted for data loss. | Extremely unlikely |

**Principle:** Every failure path defaults to "leave the vessel alone" or "the quicksave has it." The worst case (despawn succeeds but everything else fails) is recoverable via quicksave reload. The failure is logged; no message is shown.

### 19.7 Persistence Errors

- **Timeline entries whose files are gone:** Kept; they have no ghost (Section 19.2, missing trajectory file).
- **Orphaned sidecar files:** Ignore on load, preserve files.
- **Sidecar versions and collection** (`docs/dev/design-load-restores-the-save.md` 4.4-4.5):
  each `RECORDING` node names its `.prec` / `_vessel.craft` / `_ghost.craft` by content hash
  (`precHash` / `vesselHash` / `ghostHash`; additive, no generation bump; `sidecarEpoch` keeps its
  meaning). A rewrite or delete files the replaced head under
  `Parsek/Recordings/_versions/<id>.<hash><suffix>`, and a cold load reads (and, when its save is
  the only owner, promotes) the version its save names. Only `ParsekFileCollector` removes Parsek
  files: a version, head, rewind point file or `parsek_rw_` rewind save goes when no save in the
  folder (including `Backup/`) and no in-memory state names it; heads go to a dated
  `_quarantine` folder, are deleted after 14 days if still unnamed, and come back to their place
  when a save names them again; an unreadable save stops the run.
- **Missing rewind save:** Rewind to that recording is unavailable. There is no fallback to an earlier save.
- **Save during active recording:** Parsek captures session state for resume. If this fails, in-progress recording is lost but committed recordings are unaffected.

### 19.8 Broken Install and Failed Patches

Parsek does not warn about which other mods are installed; a mod it cannot cope with degrades with a log line. Two startup EVENTS are told to the player on screen, once per game start and never on a correct install (`StartupNotices.cs` pure, `ParsekHarmony.cs` collect and post):

- **Failed Harmony patches.** Each `[HarmonyPatch]` class maps to a player-facing feature by name prefix (`StartupNotices.PatchFeatureFor`); the notice gives the failed count and up to three affected features (for example crew or tech tree reservations). A unit test fails when a new patch class has no feature rule.
- **Install location.** The loaded `Parsek.dll` must sit in a folder directly under `GameData`. A nested `GameData`, the zip's own wrapper folder, or a loose DLL posts a notice naming where it was found and how to fix it.

Stock `ScreenMessages` drops a post made during a scene load, so `StartupNoticePoster` waits for a playable scene to stay current for 3 s, posts through `ParsekLog.TryScreenMessage`, and re-queues a dropped notice for the next frame. Contract: `docs/dev/mod-compatibility-notes.md`, "Startup notices".

---

## 20. Schema Compatibility

### 20.1 The 1.0 Baseline

`RecordingFormatVersion = 1` with `RecordingSchemaGeneration = 4` is the 1.0 save-format baseline (owner ruling 2026-11-04; binding policy `docs/dev/design-save-format-policy.md`). Every build loads every 1.0+ recording: an additive change (a new optional key, a new enum member) needs no bump, and a shape change bumps the generation and ships an upgrade step registered in `SaveFormat.cs` (section 17.1). Before 1.0 each generation bump was a reset that deleted the prior generation's seams (generation 3 retired the legacy v5 world-offset RELATIVE contract; generation 4 renamed the parent-anchor ConfigNode key), so recordings stamped below generation 4 are pre-1.0 data: rejected on load, their committed trees kept inert. A newer generation is rejected the same way and written back verbatim.

**Recording format 2 (recorder format step, PR #2976, 1.0.5; `docs/dev/design-recorder-format-step.md`).** The format version names the recording's own trajectory layout: 1 is the row layout of the 1.0 baseline, 2 the column layout (`TrajectorySidecarV2`), about a third of the size, stamped on every recording made from then on, and the `.prec` header carries the same number. Old recordings are immutable here too (owner ruling R1, 2026-12-01): a format-1 recording is never re-encoded, its `.prec` bytes are kept, and only the optimizer's merge of it with a format-2 piece writes the merged recording in the newer layout. An older build keeps a format-2 tree inert and hides it until the player updates (R2). The same step writes new Rewind-to-Launch saves and Re-Fly points gzip-compressed (`.sfs.gz`, about a tenth of the size); plain ones already on disk stay plain and keep working (R3).

### 20.2 Ghost Chain State Is Never Persisted

Ghost chain state is not persisted - it is re-derived from committed recordings on every load. This guarantees deterministic behavior: the same committed recordings plus the current UT always produce the same chains.

### 20.3 Ghost Conversion of Quicksave Vessels

On rewind, the quicksave loads vessels that existed at recording start. Claimed vessels are despawned from the quicksave state, with their crew taken off first and set Available (`ClaimedVesselRemoval`): stock `Vessel.Die()` on an unloaded vessel kills everyone aboard, and a claimed vessel is held back, not destroyed. The chain tip's spawn seats the crew its snapshot carries. The quicksave itself is never modified - it remains a full backup. Loading the quicksave directly (bypassing Parsek rewind) restores all vessels with no ghosting.

---

## 21. Implementation Status

### 21.1 Completed Phases (1-5)

The recording system core is fully implemented:

- **Phase 1:** Segment boundary rule, SegmentEvents, crash coalescing, environment taxonomy, reference frames, orbital checkpoints, background part events.
- **Phase 2:** Multi-vessel sessions, focus switching, background trajectory recording with proximity-based sample rate, highest-fidelity-wins merge.
- **Phase 3:** Relative-frame recording, anchor-relative loop playback, loop phase tracking across vessel load/unload.
- **Phase 4:** Rewind procedure, spawn-at-recording-end, warp spawn queue, PID-based deduplication, timeline immutability.
- **Phase 5:** Distance-based rendering zones, ghost soft caps with priority-based despawning (the soft caps were replaced by the distance LOD in 0.8.1, see 11.4).

### 21.2 Phase 6: Vessel Interaction Paradox Extension — COMPLETE

The ghost chain system, spawn safety, time jump, and ghost world presence are implemented, covered by unit tests and the in-game test framework.

| Phase | Scope | Status |
|-------|-------|--------|
| 6a — Ghost Chain Infrastructure | Chain walker, claiming logic, intermediate spawn suppression, PID preservation | Done (105 tests) |
| 6b — Ghost Conversion + Chain-Aware Spawn | Real-to-ghost conversion, chain-aware spawn-at-end, save/load re-evaluation | Done (79 tests) |
| 6c — Spawn Safety | Bounding box collision, ghost extension, terrain correction, trajectory walkback | Done (93 tests) |
| 6d - UI | Chain status in the Recordings row hover | Done. The spawn warning was removed 2026-09-11; the floating ghost labels were never drawn and their code was removed 2026-12-29 (Section 15.4) |
| 6e — Relative-State Time Jump | Discrete UT skip, TIME_JUMP event | Done (27 tests) |
| 6f — Ghost World Presence | Map view, tracking station, CommNet relay (stock API), antenna specs | Done (47 tests); CommNet relay: see 15.6 |

New source files: GhostingTriggerClassifier, GhostChain, GhostChainWalker, VesselGhoster, SpawnCollisionDetector, GhostExtender, TerrainCorrector, SpawnWarningUI (now only the chain status text), TimeJumpManager, GhostMapPresence, and (rebuilt 2026-09-26 per section 15.6) GhostCommNet + GhostCommNetManager in place of the never-wired GhostCommNetRelay / AntennaSpec. The recording schema is at its 1.0 baseline (`RecordingSchemaGeneration = 4`); new recordings are written in recording format 2, the column layout, and format-1 recordings still load unchanged (section 20.1).

### 21.3 Deferred Items

| Item | Reason |
|------|--------|
| Ghost visual treatment (transparency, outlines) | Polish. The map name `Ghost: <vessel name>` tells a ghost from a ship. |
| Resource transfer tracking | Moot in stock KSP (requires docking, already a MERGE trigger). |
| Chain walker caching | Trivial cost for typical tree sizes. |
| Manual placement UI for total trajectory overlap | Dropped (operator ruling 2026-09-23): the ship waits until there is room (Section 13.5). |

### 21.4 Since-Shipped Subsystems

Beyond the Phase 1-6 core above, later cycles shipped substantial subsystems not reflected in the original phase list:

- **Missions and Logistics:** the mission abstraction (Missions tab, mission-tree fork) and the logistics route system (milestones M1-M6, including cross-tree docking and the claw producer).
- **Re-aim solver stack:** Lambert-based re-aim / retargeting for transfers, arrival, and descent.
- **Map / tracking-station render rewrite:** the Director-driven ghost polyline and orbit-line render pipeline with the render tracer (`MapRenderTrace`, `MapRenderProbe`).
- **Ledger game-actions system:** fully implemented (`GameActions/`, `LedgerOrchestrator`, eight resource modules, `KspStatePatcher`) with the ground-truth verification harness and `LedgerTrace` observability.
- **Rewind-to-Separation (v0.9):** re-fly of committed subtrees with append-only supersede (Section 14.9).

---

*Consolidated from: recording-system-design.md, parsek-vessel-interaction-paradox.md, parsek-vessel-interaction-paradox-addendum-time-jump.md, and recording-system-extension-plan.md.*
