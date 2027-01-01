# Parsek Roadmap

## Philosophy

Parsek is a **git-like recording system** for KSP missions. You record flights sequentially, commit them to a timeline, and they play back automatically as ghost vessels while you fly new missions. There is one timeline, recordings are immutable commits, and the game always moves forward.

Like git, you can go back to any earlier point and start new work. Existing recordings don't change - they play out as ghosts alongside your new missions. There is no branching and there are no paradoxes. One thing can be replaced: a Re-Fly flies a dropped piece of a mission again and puts the new flight in place of the old one, and only while the old one had earned nothing. Conflicts are prevented through resource budgeting: committed recordings have already claimed their costs, so the player can only spend what's actually available.

Time travel paradoxes are avoided by two invariants: **causality** (events are always processed in time-axis order) and **additivity** (the timeline is append-only — committed recordings and game actions can be added but never deleted). The world state at any point in time is fully determined by the ordered sequence of committed events before it. When a new event is inserted into the timeline (e.g., a recording committed at an earlier UT after a rewind), all derived resource values — available science, funds, reputation — are recalculated from scratch across the full timeline. Events themselves are immutable; the computed state that flows from them is not stored but recomputed whenever the event set changes.

---

## Current focus (state of 2026-12-27)

Three lines of work run side by side:

- **Version 1.0.7, on `main`:** supply routes, looped missions and the paths they fly (below), fixes
  from play testing, and support for more mods (Phase 16).
- **Multiplayer, the Space Race (Phase 15):** being built on its own branch, `multiplayer`, since
  the owner resumed it in 2026-12. Nothing of it reaches `main` or a release before version 1.1.0.
- **Tests:** live proof for fixes that so far have only unit tests, and the gaps the harness finds.

Owner ruling (V, 2026-11-14): cooperative multiplayer (Phase 14) is deprecated; the only multiplayer
is the competitive space race (Phase 15), designed in `docs/dev/design-competitive-multiplayer.md`.

v0.10.7 is the first stable save format (owner ruling, 2026-11-04): today's version
numbers become the 1.0 baseline, every later build loads every 1.0+ save, and the alpha-era save
repair code is gone (older test saves load best effort). Policy:
[`docs/dev/design-save-format-policy.md`](dev/design-save-format-policy.md).

The latest release is **v1.0.6** (2026-12-27); its changes are listed under `## 1.0.6` in the
CHANGELOG. The next release is **1.0.7**. 1.1.0 is kept for multiplayer. Every release loads
every save from 0.10.7 on. Parsek depends on Harmony, ClickThroughBlocker and ToolbarControl;
Module Manager is no longer listed, since Parsek ships no Module Manager patches.

State on 2026-12-27: every single-player phase of this roadmap through Phase 13 (supply routes)
is shipped, and the public releases 1.0.0 to 1.0.6 are out (CKAN since 1.0.0). What is left for
single player is finishing work, tracked in
[`docs/dev/todo-and-known-bugs.md`](dev/todo-and-known-bugs.md): open defects, fixes that so far
have only unit tests, and play testing of the late game. Owner rulings (V, 2026-12-16): the
graphic Mission Profile will not be built (Phase 17), and mod compatibility is ongoing work
rather than a later phase (Phase 16).

1.0.6 was about finishing and proving supply routes as a complete game mechanic (owner,
2026-12-16), and since 2026-12-20 also looped missions and the flight paths of loops (owner:
"integrate in this version"; what is still open is in the one plan,
[`plan-one-launch-planner.md`](dev/plans/plan-one-launch-planner.md)):
the route structure and trimming checked in practice, routes that launch in the right windows
and intervals and can be watched, and cargo that arrives as the route ship is seen to dock. The
design rule for loops and routes (owner, 2026-12-23): the flight the player flew is the design. Its
launch, landing, docks, orbits, slingshots and air braking stay in order; Parsek turns the parts,
trims or adds waits and aims the paths between them, and never drops a part or invents a route. A ship
between two stations circles on its way until the other one is in place, for at most 2% extra fuel
(owner, 2026-12-23; [route design](parsek-logistics-supply-routes-design.md) 8.3 and 8.4). The
work list is todo `ROUTES-FINISH-1-0-6`; every route document, plan and owner ruling is indexed
in [`docs/dev/supply-routes-index.md`](dev/supply-routes-index.md).

---

## Completed

### v0.3 — Foundation

Initial release. The core loop shipped end-to-end: record a flight, commit it, rewind, see it play back as a ghost alongside new missions.

**Recording & playback:** Position recording with adaptive sampling and geographic coordinates. Kinematic ghost playback with opaque vessel replicas. Orbital recording with analytical Keplerian orbits. Auto-recording on launch and EVA. Chained recordings across vessel lifecycle events (undock, EVA, dock). Context-aware merge dialog (Merge to Timeline / Discard). Vessel persistence with deferred spawn, crew reservation, and resource deltas.

**Ghost visual fidelity:** Comprehensive part event types recorded and replayed on ghost vessels — decoupling, staging, parachutes, engines (with FX), solar panels, antennas, radiators, landing gear, lights, cargo bays, fairings, RCS (with FX), docking/undocking, inventory parts.

**Career mode:** Milestones (tech research, part purchases, facility upgrades, contracts, crew changes) captured as immutable timeline commits. Resource budget computed on-the-fly from recordings + milestones. Epoch isolation to prevent abandoned timeline branches from leaking. Resource deduction on revert so KSP's top bar reflects available resources. Action blocking to prevent re-researching committed tech or re-upgrading committed facilities. Per-recording rewind saves with quicksave-based timeline restoration. Rewind UI with confirmation dialog, resource reset, crew re-reservation, and action replay. Fast-forward to advance past committed recordings.

**Recordings Manager UI** with sortable columns, per-recording loop/hide, rewind/fast-forward, and status indicators.

**Design:** `docs/dev/done/design-restore-points.md`, `docs/dev/done/design-going-back-in-time.md`

### v0.4 — Visual Fidelity & Polish

Orbital rotation fidelity, watch camera, heat effects, KSC scene playback, UI polish, and code refactoring.

**Orbital rotation:** Ghost vessels in orbital segments preserve their recorded attitude instead of always facing prograde. Rotation stored relative to the orbital velocity frame at the on-rails boundary and reconstructed from the Keplerian orbit. SAS-locked orientations hold correctly throughout the orbit. PersistentRotation mod detected and supported — spinning vessels reproduced during playback.

**Watch camera:** Camera follows a ghost vessel during playback. Automatically recenters on visible parts after separation events.

**Ghost visuals:** Re-entry heating FX with mesh-surface fire particles. Heat shield ablation, smoke and spark FX on decouple/destroy. Fairing ghost visuals. EVA kerbal facing fix. Explosion visual effect on impact with camera hold.

**KSC playback:** Ghosts visible in KSC scene with overlap support and distance-based part event culling.

**UI & usability:** Per-save settings panel (auto-record, sampling thresholds). Recording stats (max altitude, max speed, max G, distance, duration). Non-revert "Commit Flight" button. Two-phase parachute deploy. Auto-loop with per-recording interval controls. Recording groups with multi-membership. Time warp visual cutoffs and deferred spawn queue. Context-aware rewind button.

**Code health:** Major refactor reducing coupling between modules. Sandbox rewind fix.

**Design:** `docs/dev/done/design-orbital-rotation.md`, `docs/dev/done/design-camera-follow-ghost.md`

### v0.5 — Recording System Redesign

Comprehensive redesign of the recording and playback systems. Multi-vessel sessions, ghost chain paradox prevention, spawn safety, time jump, rendering zones, and ghost visual hardening.

**Design:** `docs/parsek-flight-recorder-design.md` (consolidated design document)

**Recording model:**
- Segment boundary rule — only physical structural separation creates new segments; controller changes and part destruction without splitting are SegmentEvents within a continuing segment, and crew moves are noted for the cabin view alone
- Crash coalescing — rapid split events grouped into single BREAKUP events
- Environment taxonomy — classification (Atmospheric, ExoPropulsive, ExoBallistic, SurfaceMobile, SurfaceStationary) with hysteresis
- TrackSections — typed trajectory chunks tagged with environment, reference frame, and data source
- Reference frames — ABSOLUTE for physics, ORBITAL_CHECKPOINT for on-rails, RELATIVE for anchor-vessel proximity

**Multi-vessel sessions:**
- Recording tree (DAG) — multi-vessel missions recorded as a single unit with split/merge tracking across undock, EVA, dock, joint break, and breakup events
- Background vessel recording — all vessels in the physics bubble sampled at proximity-based rates with full part event capture
- Booster/debris recording — automatic tree promotion on staging with debris TTL
- Highest-fidelity-wins merge — overlapping Active/Background/Checkpoint data merged per vessel
- Flag planting recording and playback

**Ghost chain paradox prevention:**
- Committed recordings that interact with pre-existing vessels cause those vessels to become ghosts from rewind until the chain tip resolves
- Intermediate spawn suppression — multi-link chains only spawn at the tip
- Ghost conversion — real vessels despawned and replaced with ghost GameObjects during chain windows
- PID preservation — chain-tip spawns preserve the original vessel's persistent ID for cross-tree chain linking
- Ghosting trigger taxonomy — structural events, orbital changes, and part state changes trigger ghosting; cosmetic events do not

**Spawn safety:**
- Bounding box collision detection — spawn blocked when overlapping with loaded vessels
- Ghost extension — ghost continues on propagated orbit/surface past recording end while spawn is blocked
- Trajectory walkback — for immovable blockers, walks backward along recorded trajectory to find a valid spawn position
- Terrain correction — surface spawns adjusted for terrain height changes between recording and playback
- KSC exclusion zone — 50m safety radius around launch pad and runway
- Spawn-die-respawn prevention (3-cycle limit), spawn abandon flags, retry limits (150 frames)
- Snapshot situation correction (FLYING→LANDED for landed terminals, FLYING→ORBITING for orbital terminals)
- Non-leaf tree recording spawn suppression, unsafe snapshot situation blocking
- Dead crew protection on spawn (strip dead crew, abandon all-dead spawn)

**Time jump:**
- Relative-state time jump — discrete UT skip preserving rendezvous geometry across ghost chain windows
- The player's group keeps its place beside the chosen ghost (redesigned 2026-10-25): in orbit the player is placed where the timeline puts the ghost, so every spawned vessel stays on its own recording

**Rendering & performance:**
- Distance-based zones — Physics, Visual, Beyond — with zone-aware playback and part event gating
- Ghost soft caps — configurable thresholds with priority-based despawning, reduced fidelity (75% renderer culling), simplified orbit-line mode (removed in 0.8.1, PR #226: replaced by the distance-based ghost LOD)
- Terminated chain early-out — fully-terminated trees and chains skip per-frame evaluation

**Ghost visual hardening:** Variant textures and materials (TEXTURE/MATERIAL/GAMEOBJECT rules), damaged wheel filtering, fairing meshes with procedural truss and nosecone caps, SRB nozzle glow (FXModuleAnimateThrottle), engine shrouds with variant awareness, initial state seeding for all 16 tracking set types. Compound part visuals (fuel lines, struts). Plume and smoke trail fixes (KSPParticleEmitter native control, emission module disabled). Control surfaces, robotics/servo detection, cabin lights, animation-based deployables. RCS debounce (8-frame threshold). Part separation smoke/spark FX. Lingering particle systems on ghost despawn.

**Ghost world presence:** CommNet relay: the antenna-power math only; ghosts relay for real since v0.10.5. Ghost labels. ProtoVessel-based map presence - tracking station entries, orbit lines, navigation targeting, ghost icon click popup (Set Target / Watch / Focus). Harmony guard rails (27 checks across 9 files, 4+ patches). Orbit segment updates on SOI transitions. Tracking station NRE protection.

**Real Spawn Control:** Proximity-based UI for warping to when nearby ghost craft become real vessels, in Basic and Advanced; it lists every ghost near you and says what Warp needs. Per-craft warp buttons, sortable columns, countdown display, screen notifications. Countdown column in Recordings Manager.

**Per-phase looping:** Chain recordings split at atmosphere/altitude/SOI boundaries. Tree recordings split by optimizer at environment boundaries. Auto loop range trims boring bookends. Debris loop sync via LoopSyncParentIdx.

**Watch mode hardening:** Zone-hide exemption for watched ghosts (no 120km cutoff). Hold timer with retry for chain transitions. Auto-follow through tree branching with PID-matched descent. FF watch transfer. Camera bridge anchors at cycle boundaries. Distance guard (100km rendering-safe limit). Orbital recording exemption from distance cutoffs.

**Rewind/spawn hardening:** Future vessel strip (PRELAUNCH and all types via quicksave PID whitelist). Spawn state reconciliation after strip. EVA vessel removal with crew rescue. Localization key resolution at all comparison sites. Spawn position from snapshot (not trajectory endpoint). EVA endpoint spawning. Ladder state stripping. Orbital vessel spawn via state vector orbit construction.

**UI:** Fast-forward redesigned as instant UT jump. Simplified merge dialog. Compressed Status column (merged countdown). Group header aggregate stats. Recording group unique naming. In-game test runner (90 tests, Ctrl+Shift+T).

**Code health:** GhostPlaybackEngine extraction (zero Recording references, IPlaybackTrajectory interface). ChainSegmentManager extraction. ParsekPlaybackPolicy event-driven architecture. Comprehensive log audit (92% output reduction). 4600+ xUnit tests. PartStateSeeder unification. GhostBuildResult consolidation.

### v0.6 — Game Actions System

Full redesign of milestone capture, resource budgeting, and action replay. Standalone resource ledger tracking every economic event on the timeline.

**Design:** `docs/parsek-game-actions-and-resources-recorder-design.md`

**Architecture:** Sidecar files capture raw data during flight; extraction to ledger on commit. Two-phase recalculate+patch on warp exit. Unified recalculation walk from UT=0 with two-tier module dependency ordering. KSP UI patched to display available funds (not gross balance).

**Resource modules (8):**

| Module | Key mechanics |
|--------|--------------|
| Science | Immutable awarded values + derived effective values, per-subject caps via full recalculation sorted by UT |
| Funds | Seeded balance from save, reservation system prevents overspending across rewinds, vessel build costs as recording-associated spendings |
| Reputation | Non-linear gain/loss curve, nominal vs effective values |
| Milestones | Once-ever binary cap, chronological priority, first-tier feeds funds and reputation |
| Kerbals | IResourceModule participant, reservation from UT=0 as continuous block, temporary vs permanent loss, replacement chains, stand-in generation, managed-kerbal filtering |
| Facilities | Upgrade/destruction/repair schemas, visual state management during fast-forward, KSP state patching, deferred replay for missing facilityRefs |
| Contracts | UT=0 reservation, accept/complete/fail/cancel lifecycle, parameter progress tracking, deadline failure detection |
| Strategies | UT=0 reservation, transform layer between first-tier and second-tier modules, commitment rates |

**Paradox prevention:** No-delete invariant, spending reservation (science/funds), UT=0 reservation (kerbals/contracts/strategies). Milestone path qualification. Budget deduction clamping. Chain gap closure for game state events.

**Crew lifecycle:** Crew reservation via internal managed state (Harmony patches for KSP roster validation and astronaut complex count). Crew swap in both flight and KSC spawn snapshots. Orphaned crew rescue after vessel strip. Dead crew spawn protection. Kerbal rescue detection. Managed-kerbal event filtering.

**Validated across all game modes:** Sandbox (no resources), Science (science-only), Career (full complexity). 4621 tests passing.

### v0.7 — Timeline

Unified chronological view of all committed career events, replacing the Game Actions window.

**Design:** `docs/parsek-timeline-design.md`

**Timeline window:** Flat chronological list of career events sorted by UT. Current-UT divider separates past (full color) from future (dimmed). Two significance tiers: Overview (mission structure — launches, milestones, contracts, facilities) and Detail (all resource transactions). Three source filters: Recordings, Actions (deliberate player choices), Events (gameplay consequences). Vessel-level telemetry (part events, segment events) stays in the Recordings Manager.

**Entry display:** EVA-aware (`EVA: Jeb from Mun Lander (MET 5s)`, `Board: Jeb (Mun Lander)`). Spawn at EndUT with VesselSituation (`Spawn: Vessel (Landed on Mun)`). Mission Elapsed Time on launches (KSP calendar). Humanized science subjects, tech nodes, milestones, strategy names. Color-coded: green = earnings, red = penalties, light blue = player actions, white = recordings.

**Operations:** Rewind (R) and Fast-Forward (FF) buttons on recording entries. GoTo cross-link opens Recordings Manager, unhides recording, expands parent groups, scrolls to target.

**Data model:** 26 entry types (2 recording lifecycle + 23 game actions + 1 legacy). `TimelineBuilder` with 3 collectors + stable UT sort. `IsPlayerAction` classification. Game-mode aware (career/science/sandbox). 4870 tests passing (53 timeline-specific).

**Location context:** Recordings become location-aware — body, biome, situation, and stock launch site name captured at recording start and end. Timeline shows location-enriched entries ("Launch: Vessel from Launch Pad on Kerbin", "Spawn: Vessel (Landed at Midlands on Mun)"). Sortable Site column in Recordings Manager with UT tiebreak. Prerequisite for logistics routes and async multiplayer.

### v0.8 — Resource Snapshots & Recording Optimization

The logistics-prerequisite release line. Phase 11 and Phase 11.5 shipped across `v0.8.x`, adding
resource/inventory/crew manifests to recordings and the observability/optimization work needed
before long-lived looped transport routes.

**Phase 11 — Resource snapshots:** recordings now capture start/end resource manifests, inventory
manifests, crew manifests, and dock-target identity at the boundaries needed for future route
endpoint and delivery logic.

**Phase 11.5 — recording optimization & observability:** storage/perf diagnostics are now exposed
in-game, Flight ghost LOD is live, and compact trajectory/snapshot sidecars plus readable mirrors
cut comparable recording payload size by `85.17%`.

#### Phase 11: Resource Snapshots

Recordings capture physical resource manifests at recording start and end.

**Resource manifests (implemented):** `ExtractResourceManifest` walks vessel snapshot PART > RESOURCE nodes, sums by resource name. `StartResources`/`EndResources` fields on Recording, serialized as additive RESOURCE_MANIFEST ConfigNode. Captured at 8 boundary sites (recording start/stop, chain boundaries, breakup, background splits, optimizer splits/merges). EC and IntakeAir excluded (environmental noise). Dock target vessel PID (`DockTargetVesselPid`) captured at dock boundaries for route endpoint identification. Hover tooltip in Recordings Manager shows per-resource start-to-end with delta.

**Inventory manifests (implemented):** KSP 1.12 `ModuleInventoryPart` items (stored parts in cargo containers). `ExtractInventoryManifest` walks MODULE > STOREDPARTS > STOREDPART nodes. `InventoryItem { count, slotsTaken }` struct + vessel-level `totalInventorySlots`. Same capture sites as resources.

**Crew manifests (implemented):** Crew composition by trait (Pilot/Scientist/Engineer/Tourist). Same capture pattern. Supply routes deliver no crew (owner ruling 2026-12-16, final for 1.0.6, todo ROUTES-FINISH-1-0-6 C4).

#### Phase 11.5: Recording Optimization & Observability

Optimization pass before logistics routes add many long-lived looped recordings. A long career with
dozens of missions will accumulate significant disk, memory, and playback pressure. Phase 11.5 now
has three shipped threads and one explicit follow-up:

1. observability and diagnostics so storage/perf pressure is measurable during playtests
2. playback-side optimization via the current Flight ghost LOD policy
3. recording-side optimization across both trajectory and snapshot sidecars
4. remaining follow-up: synthetic stress benchmarking/tuning for the shipped policy and formats

### Observability (shipped)

Phase 11.5 shipped the measurement/reporting pieces needed to make optimization work evidence-based:

- **Per-save storage report** — total disk size of Parsek data (sidecar files + `.sfs` metadata),
  broken down by recording in diagnostics.
- **Per-recording stats** — point count, part event count, orbit segment count, sidecar file sizes
  (`.prec`, `_vessel.craft`, `_ghost.craft`) visible in diagnostics / recording details.
- **Playback budget visibility** — playback timings, zone behavior, and FX counts exposed through
  diagnostics and one-shot/rate-limited logging.
- **Memory / LOD visibility** — live diagnostics for active ghost buckets and hidden-tier shell
  state, plus spawn/destroy timings for recent ghost lifecycle work.

### Flight Playback / LOD (shipped)

Phase 11.5 also shipped the current Flight ghost LOD policy used to keep replay density sane during
playtests:

- shared internal distance thresholds (`2.3 km`, `50 km`, `120 km`, watch cutoff)
- watched ghosts inside cutoff forced to full fidelity
- unwatched reduced tier (`2.3-50 km`)
- unwatched hidden-mesh tier (`50-120 km`)
- hidden-tier shells keep logical playback alive while unloading built mesh/resources
- live diagnostics reporting for `full / reduced / hidden / watched override`

### Recording Storage (shipped)

The storage-focused half of Phase 11.5 removed the biggest measured trajectory-side waste without
changing visible playback contracts:

- **Authoritative section sidecars** — `v1` `.prec` files stop duplicating flat `POINT` /
  `ORBIT_SEGMENT` data when `TrackSections` already contain the same trajectory.
- **Ghost snapshot alias mode** — identical ghost/vessel snapshots are stored once via
  `ghostSnapshotMode` metadata instead of always writing duplicate `_ghost.craft` files.
- **Compact binary trajectory sidecars** — current-format `.prec` files now use header-dispatched
  binary `v3` with exact scalar payloads, a file-level string table, and conservative sparse
  defaults for stable body/career point fields.
- **Compact lossless snapshot sidecars** — `_vessel.craft` / `_ghost.craft` now write as
  lossless `Deflate` envelopes at the highest built-in .NET compression level while still loading
  legacy text snapshot files.
- **Readable mirror sidecars** — default-on `.prec.txt`, `_vessel.craft.txt`, and
  `_ghost.craft.txt` mirrors keep the compact binary/lossless files authoritative while preserving
  a human-readable debugging path and diagnostics byte accounting.
- **Storage regression harness** — representative fixtures, mixed-format round-trips, sidecar log
  assertions, and scenario-writer coverage protect the new format path.

Measured outcome so far: recording sidecars are no longer dominated by text storage. In the April
13, 2026 comparable log-bundle corpus, authoritative `.prec`, `_vessel.craft`, and `_ghost.craft`
files totaled `1.34 MB` versus `9.03 MB` for readable text mirrors (`7.69 MB` saved, `85.17%`
smaller), and the latest bundle alone dropped from `745,079 B` to `102,845 B` (`86.20%` smaller).

### Remaining Follow-Up

With trajectory-side and snapshot-side storage optimization now shipped, the remaining Phase 11.5
follow-up is validation/tuning work against larger corpora rather than another planned format pass:

- run synthetic stress benchmarking against the shipped ghost LOD/storage stack
- tune thresholds or hot spots only if diagnostics show real pressure at scale
- keep future storage changes measurement-driven instead of pre-committing to another rewrite
- defer trajectory thinning, compression, or lazy loading until the snapshot bucket is re-measured
  and still justifies more work

### v0.9 — Rewind to Separation

Phase 12 shipped: re-fly unfinished missions after multi-controllable splits (staging, undock, EVA
with 2+ controllable outputs). Owner ruling 2026-09-27 narrowed it to vessel separations only
(staging, decoupling, undocking): an EVA never gets a Rewind Point or a Re-Fly. Full design: [`docs/parsek-rewind-to-separation-design.md`](parsek-rewind-to-separation-design.md).
The pre-implementation spec that drove v0.9 is archived at
[`docs/dev/done/parsek-rewind-separation-design.md`](dev/done/parsek-rewind-separation-design.md).

- **Rewind Points at split time** — every multi-controllable split writes a KSP quicksave to
  `saves/<save>/Parsek/RewindPoints/<rpId>.sfs` plus a persistent-id-to-slot map captured at save
  time, so the post-load strip can reliably identify which vessels to replace with ghosts.
- **Unfinished Flights UI group** — a virtual, computed group in the Recordings Manager lists every
  committed BG-crash sibling whose parent split has a Rewind Point. Non-hideable, non-drop-target;
  clicking Rewind re-flies the sibling from the moment of the split.
- **Append-only supersede** — merging a re-fly appends a `RecordingSupersede(old, new)` relation.
  The original recording is never mutated or deleted; ghost/claim subsystems filter via the relation
  list. Tree invariant preserved (additive only).
- **Reviewed supersede tombstone scope** — merge tombstones can retire recording-scoped career
  actions from the superseded subtree, including contracts, milestones, facilities, strategies,
  science, funds/reputation, and kerbal consequences. Seeds, null-scoped KSC/system rows,
  already-paid rollout costs, and unknown future action types stay preserved until reviewed.
- **Crashed re-fly stays rewindable** — merging a crashed attempt commits as `CommittedProvisional`
  and remains an Unfinished Flight the player can try again. Merging a stable outcome seals the slot
  as `Immutable`.
- **Effective-state model** — `EffectiveRecordingSet` and `EffectiveLedgerSet` give every subsystem
  one rule for "what counts right now." A narrow session-suppressed subtree carve-out applies during
  an active re-fly only to physical-visibility subsystems (ghost walker, claim tracker, map /
  tracking-station / CommNet). Career state reads ERS/ELS directly.
- **Journaled staged merge** — irreversible file operations (deleting reap-eligible Rewind Point
  quicksaves) happen only after a durable save, and the nine-phase `MergeJournal` recovers the merge
  on the next load if a crash occurs mid-sequence.
- **Revert-during-re-fly dialog** — intercepts stock Revert-to-Launch while a session is active and
  offers Retry from Rewind Point / Discard Re-fly / Continue Flying.

---

### v0.9.1 — Unfinished Flights Stable Leaves & Re-Fly Hardening

The 0.9.1 line shipped the Phase 12.5 Unfinished Flights stable-leaf extension
and a focused Re-Fly hardening pass. Full design (now folded into the
unified Rewind-to-Separation spec):
[`docs/parsek-rewind-to-separation-design.md`](parsek-rewind-to-separation-design.md).
Pre-implementation spec for the stable-leaf extension is archived at
[`docs/dev/done/parsek-unfinished-flights-stable-leaves-design.md`](dev/done/parsek-unfinished-flights-stable-leaves-design.md);
research note (R17) at
[`docs/dev/research/extending-rewind-to-stable-leaves.md`](dev/research/extending-rewind-to-stable-leaves.md).

- **Broader Unfinished Flights predicate** — `IsUnfinishedFlight` now includes
  controllable non-focus Rewind Point children that end `Orbiting` or
  `SubOrbital`, plus stranded EVA kerbals with non-boarded terminal states (the EVA branch was
  removed by the 2026-09-27 ruling: an EVA kerbal is never an Unfinished Flight).
  Focus-continuation upper stages, debris, and successful auto-recovered
  boosters stay out of the list.
- **STASH system group and row actions** — the virtual Unfinished Flights group
  is now displayed as `STASH`; rows expose `Fly` and `Seal`. `Seal` permanently
  closes a slot by flipping its effective tip recording to `Immutable`, and a
  stable terminal leaf backed by a Rewind Point can be manually `Stash`ed (which
  opens it by demoting its tip to `CommittedProvisional`). A slot's open/closed
  state is read solely from its tip `MergeState`, the single source of truth.
- **Persistent slot signals** — `ChildSlot.Stashed`,
  `RewindPoint.FocusSlotIndex`, and `ReFlySessionMarker.SupersedeTargetId`
  preserve manual stash intent, focus, and linear re-fly chain extension across
  save/load. (Open/closed itself lives in the recording's `MergeState`, not a
  separate slot bit.)
- **Helper extraction** — Unfinished Flight membership and route resolution now
  live outside the table UI so commit/merge/reap code can use the same predicate
  as the Recordings Manager.
- **Re-Fly supersede linearization** — repeated re-flies append from the slot's
  prior effective tip rather than creating origin-rooted star relations. Legacy
  star-shaped portions are tolerated while new appends form the dominant linear
  chain.
- **Re-Fly visibility and resume hardening** — session suppression no longer
  hides unrelated side-off siblings, raw playback/materialization paths share
  relation-supersede filtering, doubled GhostMap ProtoVessels are suppressed
  during pending-tree restore windows, and quickload-resume keeps active-only
  trim scope intact.
- **Ghost trajectory follow-through** — 0.9.1 also folded in the current ghost
  trajectory rendering hardening: continuous terrain correction, structural-event
  snapshots, outlier rejection, anchor/co-bubble fixes, and recorded-anchor
  fallbacks for Re-Fly relative playback.

### v0.10 - Mission Abstractions & Map/TS Render Redesign

The 0.10 cycle shipped two major features on top of the looping system: a mission
abstraction layer that loops whole missions as a unit, and a clean modular rewrite of the
map-view and Tracking-Station ghost render path. Designs:
[`docs/dev/design-mission-abstractions.md`](dev/design-mission-abstractions.md),
[`docs/dev/design-mission-periodicity.md`](dev/design-mission-periodicity.md),
[`docs/dev/design-map-ts-render-architecture.md`](dev/design-map-ts-render-architecture.md)
(plus the tracer design and the phased migration plan + status under `docs/dev/plans/`).

- **Mission abstractions and mission loops** - a new Missions tab groups a recording tree
  into a configurable mission (one continuous vessel per row; branches included or excluded
  with checkboxes; clonable into differently-configured variants). A mission can be looped as
  a single unit: the whole mission replays together on one shared clock in flight, the Space
  Center, and the Tracking Station, instead of each recording looping on its own. Watching a
  looped mission follows the live vessel and hands the camera to the next stage as the shared
  clock crosses each boundary.
- **Self-overlapping missions** - a looped mission whose period is shorter than its length now
  overlaps itself: it relaunches every period (in game-time, so faster under warp) so several
  staggered replays of the whole mission play at once.
- **Pad-aligned and transfer-window relaunch** - a looped mission relaunches at the right time
  so its replay lines up with the live sky. A launch-and-orbit mission relaunches when the pad
  has rotated back under the recorded orbit; a Mun or Minmus mission reschedules each relaunch
  to a window where the pad lines up and the moon is close enough that the recorded transfer
  still reaches it. A "Warp to..." button jumps to the next window; an atmosphere-only or
  surface mission loops continuously.
- **Map / Tracking-Station render redesign** - the ghost map/TS render path was rebuilt as a
  clean modular pipeline (chain assemble, sample, decide, treatment, draw) that replaces the
  prior smear of Harmony patches, OnGUI passes, and lifecycle ticks, driving each ghost's orbit
  line and icon from one source. It fixes a family of long-standing artifacts: looped and
  re-aimed icons ride their own orbit line, trajectory lines and labels stay put when panning
  (no jitter or doubled lines), escape and flyby lines clip to the part actually flown, and a
  self-overlapping looped mission shows one icon or marker per live replay in both the map and
  the Tracking Station, matching flight.
- **Logistics (Supply Routes) v0** - the Phase 13 logistics feature shipped in 0.10.0. Fly a
  cargo run once (launch from KSC, dock at a destination, transfer stock
  resources or inventory, undock) and commit it; a sealed run with one complete
  dock-deliver-undock window then surfaces as a Candidate in the new Logistics window, where one
  click turns it into a recurring Supply Route. The route replays the recorded run as a looped
  mission segment and delivers the same cargo at the dock each cycle, with a UT-driven scheduler,
  adjustable dispatch cadence, endpoint resolution (orbital by PID, surface with a nearest-vessel
  fallback), and a route ledger that participates in rewind / re-fly. Career KSC-origin routes
  charge a stock-realistic per-run funds cost and credit the recovered transport cost back one
  cycle later. Only KSC-origin routes dispatch in v0: a non-KSC (vessel) origin route can be
  created (its origin proof is captured) but the per-cycle origin-cargo debit is stubbed, so it
  holds without dispatching. The v0 cut is deliberately narrow (docking-only, delivery-only,
  single-stop, same-body, KSC-origin); pickup, mixed pickup/delivery, multi-stop, round-trip,
  non-docking connections, non-KSC origin cargo debit (docked and undocked), and inter-body
  re-aimed routes are future work. Full design:
  [`docs/parsek-logistics-supply-routes-design.md`](parsek-logistics-supply-routes-design.md).

### v0.10.1 - Re-aim Maturity, Logistics Network, Waterfall / ReStock

Point release maturing the re-aim / looping engine and expanding Supply Routes into a real logistics network.

- **Re-aim reliability** - looped interplanetary missions now re-aim far more launch windows: heliocentric two-burn (parking-orbit) departures, eccentric targets (Eeloo, Moho), near-Hohmann half-orbit angles, and steeply inclined targets all resolve a re-aimed transfer instead of falling back to a faithful replay; windows that still cannot solve fail closed cleanly.
- **Station phase-lock and arrival holds** - missions that rendezvous with a station relaunch phase-locked to the station's live orbit (launch-body, Mun / Minmus, and interplanetary destinations), with per-loop parking-loiter re-timing so nearly every pad window aligns; the station phase tolerance widened to 3 degrees for sustained daily windows. Launch-to-escape seams, derotated rendezvous burns, and looped landings after destination parking all render connected.
- **Logistics network (M1-M4)** - Supply Routes gained non-KSC docked origins (hub-and-spoke via chained routes), any-mod resources plus mining / harvest provenance, pickup and mixed pickup / delivery windows, and multi-stop / multi-origin / round-trip shapes. Dispatch priority, hold-reason legibility, and a per-mission / per-route Log window round it out.
- **Mod support** - Waterfall (with config packs such as Stock Waterfall Effects) and ReStock / ReStock+ ghosts keep correct engine plumes and RCS puffs in every configuration.

### v0.10.2 - Career-Safety and Render Cutover

- **Career-safety fixes** - fixed a career freeze on the first climb to space (a repeated world-record recalc storm), a discard-drops-the-contract-you-earned corruption, and the re-aimed heliocentric transfer rendering tilted out of plane.
- **Map render cutover cleanup** - the old per-frame orbit-line show / hide code was removed now that the modular render pipeline owns those decisions, so a driven ghost's line, icon, and visibility come from one source.
- **Code health** - a behavior-neutral refactor pass split large methods and de-duplicated shared route / settings / codec logic across the systems added since the last cleanup.

### v0.10.3 - Logistics Feature-Complete and Multi-Moon Missions

- **Inter-body Supply Routes (M5)** - Supply Routes now run between planets: delivery follows the transfer windows the ghost flies, and the dispatch cadence delivers every Nth window. With this, logistics milestones M1-M6 are all shipped.
- **Logistics legibility complete (M6)** - route paths draw on the map and Tracking Station, held routes name their exact blocker in the Status cell (including escrow contention naming the reserving route), the detail panel lists recent per-cycle cargo flow, candidates can be dismissed, and committing a qualifying flight prompts you to create a route. Undock-to-undock depot shuttles are now routable.
- **Claw producer** - supply runs that transfer across the Advanced Grabbing Unit (including asteroid grabs) can become routes, the second connection producer after docking.
- **Multi-moon and dual-constraint missions** - a looped multi-moon tour (the Jool-5 profile) aligns its moons' joint configuration on replay; a mission that both lands and docks with a station at the same destination aligns both; and a mission docked by a vessel from another mission can loop its whole shared journey from its own side (Partner journey). Shapes that cannot align fail closed to a faithful replay with an amber reason.

### v0.10.4 - Career Integrity, Missions and Basic Mode

- **Career books that add up** - long careers no longer silently lose accepted contracts (Parsek recorded the time allowed instead of the due date; old saves are repaired on load and the lost contracts restored), a researched tech node can no longer be quietly re-locked, and money, science, reputation and crew experience earned before or during a re-flight survive the merge. Strategy payouts, skims and currency trades are recorded, and recovery refunds and crew experience are filed against the flight they belong to.
- **No more lost missions or vessels** - a quickload can no longer cost a mission (neither a vanished mission nor a ghost-only commit of an interrupted flight), debris outcomes survive leaving a flight, discarding a flight cleans up its stranded recording files, and rewinding to re-fly a separation no longer removes every other real vessel from the game.
- **Missions and Basic mode** - the Recordings window becomes Missions, with a plain-language summary, a readable event history, chapters for sub-stories and named dock partners per mission. A Basic mode shows only Timeline, Missions, Logistics and Settings; Advanced is the full UI.
- **Leaner settings, auto-merge on** - nine settings were removed or hardwired, and auto-merge ships ON, so leaving a flight commits the mission (a Re-Fly exit and quitting to the main menu still ask). The one-time pre-Parsek save backup is now unconditional and verifies its own work.
- **Supply Routes, Watch mode and ghosts** - routes run between planets on real transfer windows, draw their path on the map and Tracking Station, name their exact blocker, wait instead of losing cargo when a destination is full, and survive a rewind. Watch mode works within its promised 300 km and no longer runs on with nothing to watch when a loop starts its next lap. Ghosts animate plumes, panels, gear, bays, drills and EVA jetpacks over their real durations, and a disabled control's hover says what is blocking it.

### v0.10.5 - UI Refresh

- **A full UI refresh** - Real Spawn Control, Logistics (with a new Route History window replacing the old route logs), Missions, the Mission Log, Kerbals, the Timeline (with a new Career view), the Recordings tab and Settings are redesigned or rebuilt under one shared window style: the same countdowns, colours, "Go to" and Interact buttons, empty-list wording and column alignment everywhere. The Career window is removed (its counts live in the Timeline), as is every recording-deletion and data-wipe surface. KSP's own KSC screens - R&D, Mission Control, Administration, the Astronaut Complex, the VAB/SPH crew dialog, part purchases and the facility menus - grey out actions the committed timeline has reserved, with a short dated reason on hover, using stock's own controls instead of Parsek badges.
- **Career and KSC reservations** - research, contract accept / decline / cancel, facility upgrades and repairs, hires and dismissals, strategy activation, part purchases and kerbal EVA or transfer are refused with a reason when the committed timeline needs them later; KSC building destructions and repairs join the career history, and the ledger follows non-Normal difficulty settings.
- **Re-Fly and rewind correctness** - Re-Fly is limited to vessel separations (an EVA kerbal is never an Unfinished Flight; old EVA Rewind Points are removed on load), a Re-Fly survives dropping a stage or switching away, and re-flies with an EVA or an undock replace the old flight on merge. Rewinds no longer delete an earlier launch of the same craft or a vessel an earlier flight left behind, nor spawn a second copy of a landed vessel, and a Rewind-to-Launch taken mid-Re-Fly ends that Re-Fly.
- **Recordings and replay** - recordings can no longer be deleted (Archive hides one instead); recording fixes for long frames, doubled staging samples, optimizer-split flights and PersistentRotation spin; a ground part placed on EVA is its own vessel that replays and spawns whole after a rewind; recovered vessels are saved as Recovered and credited to their own flight by identity; ghosts count for CommNet as the vessel they replay; and Parsek says on screen when it starts up with a failed patch or from the wrong folder.
- **Logistics updates** - routes are named after the mission they repeat, the Logistics window and Route History are rebuilt, a held route says how much fuel is missing, loading a save no longer stops routes, and cargo really moves between nearby vessels during time warp.
- **Automated test harness buildout** - the harness grows to 367 committed scenarios with every registry coverage cell claimed (253 of 253, [`docs/dev/autotest-status.md`](dev/autotest-status.md)), every in-game test group driven by an unattended run, a game-settings axis, physics-warp recording lanes, GUI census lanes that photograph Parsek's windows and the stock-screen annotations, and mutation checks that show a lane's gates can fail.

### v0.10.6 - Vessel Names, Logistics Without Money, Mining and Labs, Save-Exact Loads

- **Vessel names** - stock and Parsek renames stay in step: one rename renames the real vessel, every recording of it, its ghost and every Parsek window, and the name follows the vessel by its launch through rewinds, quickloads, docking, undocking and spawns.
- **Logistics without money** - supply routes only move cargo: no run costs or pays funds (Space Center routes are free in every mode), route runs are saved with the routes instead of the career ledger, and mining routes deliver only what their drills could really produce.
- **Mining, ISRU and science labs** - stationary miners and labs keep their recordings, spawned miners keep drilling, skipping time no longer gives drills, ISRUs, fuel cells or labs free production, lab science counts in the career, and resource scans are part of the committed career.
- **Loading restores the save** - F9 and the Load menu put Parsek back exactly as the save was (committed flights, career ledger, Re-Fly merges, Unfinished Flights, names, groups and missions); Space Center actions after a quicksave are undone as in stock, and recordings any save in the folder still uses are kept, the rest deleted after a 14-day quarantine.
- **Career safety for rewind and Re-Fly** - money, science and reputation that later committed flights need are reserved on every stock screen, a loss after a rewind stops at what they need and is carried as a debt, a new flight cannot fail a contract the timeline settles later, and a Re-Fly is offered only where its merge cannot take anything back.
- **Vessels kept for their future flights** - a rewind, a Re-Fly and a Discard Re-fly hold back every vessel a later flight flies, docks with, boards, builds on or moves cargo into, drawing it as a ghost until that flight takes it over; boarding, sitting in a seat and EVA construction or cargo claim another mission's vessel like a dock does.
- **Switching vessels without a prompt** - a map Switch To no longer asks Merge or Discard: the flight you leave is merged at the switch, or dropped when it changed nothing, as when leaving for the Space Center (outside a Re-Fly).
- **Fixes** - no more lost recordings or kerbals (orbit starts, crew cabins, seat dismounts, other-version recordings), no double charges or payouts, and ghosts, end spawns and undocked vessels keep their real orbits.

### v0.10.7 - Stable Save Format, UI Scale, Warp Beside the Ghost, Rewind-Proof Career

- **Stable save format** - the 1.0 save format baseline: every later build loads every save from this version on, an older build keeps data it cannot read instead of dropping it, the alpha-era save repair code is gone (older test saves load best effort), and golden saves plus a version-change gate enforce it ([`docs/dev/design-save-format-policy.md`](dev/design-save-format-policy.md)).
- **UI Scale** - every Parsek window, popup and tooltip follows KSP's UI Scale slider; the VAB and SPH show the same funds Total / Reserved hover as the Space Center and flight.
- **Warp beside the ghost** - Real Spawn Control's Leaves and Ready Warp in orbit move your vessel and its companions to the same spot beside the ghost at the new time, greyed with a reason when the move is not safe.
- **Career value across rewinds** - rewards, world-firsts, record steps, contract objectives, purchases and strategy shares count once after a rewind; a once-only reward earned again earlier at a lower setting is topped up to the larger amount; a kerbal fired at the Space Center stays fired until that date; "allow negative funds / science" is fixed at career start and rewinds keep your current difficulty settings.
- **Flights and exits** - replayed flags plant once and recorded flag pick-ups replay; burns through an SOI edge record a leg per body; EVA construction drops and pick-ups replay after a rewind; leaving for the main menu commits without asking, and Quit without saving drops the flight.
- **Save safety** - a failed save step can never write ghost vessels, a quicksave at staging keeps the newest points, a Re-Fly merge cut off by a crash completes on the next load, and unreadable save data is kept as written instead of guessed at.

### v1.0.0 - Public Release on CKAN

- **CKAN** - Parsek installs and updates through the CKAN mod manager, which also installs its dependencies; saves from 0.10.7 load unchanged.
- **Backup before the first change** - Parsek never changes a save it could not back up first: it stays off for that save and retries on the next load from the main menu.

### v1.0.1 - Ghost Parts and Route Fixes

- **Ghost parts** - broken wheels, fairings (KSP's own builder, interstage truss included), engine plates and engine shrouds look like the real ones.
- **Readouts** - a recording's hover lists the resources, cargo and crew the flight used and carried, and a Re-Fly merge names the losses it took back.
- **Looped trips to a lone moon** - a looped mission to Ike, Laythe, Gilly or any one moon waits until the moon is back where the flight met it.
- **Supply routes** - a mining flight and a flight that loaded at a depot can become routes; a route no longer delivers into its own transport after a rewind or pauses itself when made right after a merge.

### v1.0.2 - Internal Rebuild

- **Same game, rebuilt inside** - the source sits in one folder per module, unused code is gone, and looped ghosts cost less per frame.
- **Moon-to-moon loops** - a looped trip from one moon to another waits until both moons line up.
- **Fixes** - launch-site endings, Making History launch site positions, switching back to a ship a kerbal just left, routes after a load, ghosts during a Re-Fly.

### v1.0.3 - Mission Profile, Abandoned Stages, Ghost Part Parity

- **Mission Profile** - each mission has a Profile window: its phases, burns and events as a tree, with the delta-v spent and left (Phase 17).
- **Abandoned stages** - a stage you leave falls to the ground in replays, lands under open parachutes, and is never brought back once the game deleted it.
- **Rows that read like the mission** - new flights split where the mission changes (reentry, aerobraking, burns that change the orbit); older flights keep their rows.
- **Asteroids and comets** - a grabbed rock's ghost has the rock's own shape, mining a rock feeds a supply route like mining the ground, and a released rock is never a Re-Fly slot.
- **Ghost parity** - plumes, smoke, RCS, heat glow, lights, parachutes, robotics and many stock and ReStock parts match the real craft.

### v1.0.4 - Mission Rewatch and Far Ghost Watch

- **Mission Rewatch** - rewatch a whole mission from the Space Center, with the Profile window (F) to warp to any section.
- **Far ghost watch** - watch any ghost at any distance and around any world, from its launch to its end, also from its map marker or a Timeline row.
- **Ghost effects under warp** - engine flames, smoke, RCS jets and reentry fire show at any time warp a ghost is drawn at.
- **Mission Profile sections** - legs run from orbit to orbit, descents read back from the landing, and the Recordings table groups a vessel's rows under the same sections.
- **Rewind and fast-forward** - milestones, flight counts, records and debris come back as they were; saving is faster in a long career.

### v1.0.5 - Station Loops and Whole-Mission Rewatch

- **Career after a rewind** - research, part purchases, upgrades and repairs can be made earlier than the timeline has them; mission and mod rewards are kept once; open contracts no longer hold back funds.
- **Going back keeps the later world** - a Rewind to Launch or a Re-Fly keeps the ships, debris and flags flown later, and a ship an older flight docked to, boarded or took a part from is a ghost after a rewind to before it.
- **Smaller saves** - new flights take about a third of the disk space, launch saves and Re-Fly points about a tenth.
- **Rows fixed at the commit** - new flights split at every maneuver that changes the orbit, and a committed flight's rows no longer change.
- **Map and Tracking Station** - a ghost keeps one stock map icon for its whole life, and its map lines follow the Mission Profile's sections.
- **Watching** - the watch camera holds steady and turns smoothly between Horizon and Free, warp stops at 100x while a watched ghost takes off, lands or docks, and a rewatch steps through the mission's vessels with [ and ].
- **Supply routes and loops** - a route can be trimmed to the legs it repeats and can start at a station the ship docked to and left, a route row has a Watch button, and a looped flight to a station docks with the real one.
- **Windows** - Y shows and hides the Parsek windows and they reopen where they stood; the Timeline shows spendable funds and science per row and folds repeated rows; the Recordings tab's hand-made folders are gone and each mission keeps its own.
- **Cheats and other mods** - debug-menu cheats are booked on the timeline, a cheat teleport takes the game off the timeline first, and a stage StageRecovery recovers ends recovered.
- **Save safety** - a save Parsek could not finish loading is never saved over, unreadable ledger or recording data is kept as written, and a crash while saving cannot leave an empty file.

### v1.0.6 - Improved Path Solver for Supply Routes and Flights Between Planets, Mod Support and IVA Camera

- **Supply routes** - runs are timed to the stations they dock with, stations fill until they are full, more kinds of runs become routes, and Create Route opens with the part of the flight that works.
- **Looped missions** - launches at the true transfer windows, gravity assists, starts and landings on moons, docks with the real station, and landers that rejoin their mother ship.
- **Several ships on their way at once, and tours of several moons.**
- **IVA camera and hull cameras** - V in a watch shows the cabin with the kerbals in their recorded seats, and HullcamVDS Continued's cameras.
- **Mod support** - part packs, sizes and shapes, Waterfall plumes, RealChute, Ferram Aerospace Research's parachutes, flaps and spoilers, Infernal Robotics Next with its arm packs, Flexible Docking, KerBalloons Reinflated, Feline Utility Rovers, Orbital Material Science, Starship Expansion with its launch tower, SCANsat, ResearchBodies, Strategia, KRASH, State Funding, Bureaucracy, Mission Controller 3, ScrapYard, Kerbal Konstructs, KSC Enhanced, Firefly's flames, Camera Tools Continued, Outer Planets Mod, Minor Planets Expansion and JNSQ.
- **Install in a running career** - contracts, buildings, tech and science are taken over at the install date.
- **Recording** - parts dropped on purpose are recorded whatever their size, and replayed ships move without jumps during long coasts.
- **Performance** - fewer freezes in large careers, in flight, at the end of a time warp and with Parsek's windows open.

---

## Phase 13: Logistics (Supply Routes) - shipped in v0.10.0

Stock-first automated cargo delivery from proven player-flown Supply Runs. Shipped in 0.10.0; summarized under Completed (v0.10) above. Full design: [`docs/parsek-logistics-supply-routes-design.md`](parsek-logistics-supply-routes-design.md). Fly a cargo run once, dock, transfer stock cargo, undock, commit, then create a recurring Supply Route from the eligible Candidate in the Logistics window.

- **v0 route shape**: docking-only, delivery-only, single-stop Supply Routes created from complete dock/transfer/undock Supply Runs. Claw/grapple/crossfeed, pickup routes, crew delivery, multi-stop routes, and round-trip linking are deferred (future work). Since then the claw, pickup, multi-stop and round-trip linking shipped (design 19.4); crew delivery is ruled out for 1.0.6 (owner ruling 2026-12-16) and crossfeed stays out by doctrine.
- **Stock proof-of-work** — route creation derives the delivery manifest from connection-scoped snapshots: cargo must leave the transport-side part set and appear on the endpoint-side part set during the docking window. Aggregate merged-vessel totals are not enough proof.
- **Origin cost model** (owner ruling 2026-10-21: removed in 0.10.6; supply routes carry no money and Space Center routes are free in every mode, because recorded route money and free interaction with route vessels cannot both hold; logistics design section 10.6.1): KSC-origin Career routes charge a stock-realistic funds cost for the source vessel parts plus used/delivered cargo, and credit the recovered transport cost back one cycle later. Only KSC-origin routes dispatch in v0. A non-KSC (vessel) origin route can be created (its start-docked origin proof is captured), but the per-cycle origin-cargo debit is intentionally stubbed, so the route holds in WaitingForResources and never dispatches; non-KSC origin support is post-v0.
- **UT-driven scheduler** — route progress, delivery, pause behavior, save/load catch-up, and time-warp behavior are driven by universal time in `ParsekScenario`, with ghost playback treated as visual evidence rather than authoritative timing.
- **Endpoint resolution** — orbital endpoints use recorded vessel PID only. Surface endpoints prefer the recorded PID and may fall back to one nearest compatible stock vessel near the recorded coordinates, never to an abstract area warehouse.
- **Visual presence**: ghost supply vessels replay the recorded run as a looped mission segment, but route execution is pure math: deduct at origin, wait, add to destination. No physical vessel is spawned during transit.

**Logistics prerequisites delivered for Phase 13:** Phase 11 provides base vessel-level resource and inventory manifests. Supply Routes also required connection-scoped capture extensions: dock/undock resource and inventory manifests by transport/endpoint part PID set, `TransferTargetVesselPid`, `TransferKind`, `TransferEndpointSituation`, `StartDockedOriginVesselPid`, and exact `InventoryPayloadItem` snapshots from canonical `STOREDPART` data so inventory deliveries preserve per-item state.

Every supply ship remains a replay of a real mission the player flew, but v0 deliberately keeps the mechanics narrow so the first implementation is reliable and stock-realistic.

**Render-confirmation coverage (testing direction).** The network can run any route the player can fly, but automated confirmation that a looped route RENDERS accurately in map view, the Tracking Station and the KSC scene covers only part of the origin -> destination space. The class taxonomy, gap register and ranked plan to close it live in [`docs/dev/autotest-roadmap.md`](dev/autotest-roadmap.md) -> "The loop-render coverage program".

### Logistics: milestones to feature-complete (M1-M6, all SHIPPED)

**Status: COMPLETE as of 0.10.3.** M1 through M6 are all shipped, and the claw was lifted in as the second connection producer, so Supply Routes now cover any route the player can fly. The milestone sequence below is retained as the record of how it was built, each item marked with its shipping release.

The path from the shipped v0 to feature-complete is owned by **section 19 of `docs/parsek-logistics-supply-routes-design.md`** — the provenance model (provenance → transfer → disposition, with flow closure as the single validity rule) and the milestone sequence below. It replaces the earlier Tier 1-4 list (each old tier item is mapped to its milestone in section 19.4); the per-item system analysis stays in design doc section 17.1. Milestones are ordered by gameplay-per-effort, not committed versions; M6 runs in parallel with the others.

- **M1 — The network unlock: non-KSC origin debit. SHIPPED (0.10.2-dev, 2026-06-10).** Built `LiveOriginDebitWriters` + the physical `RouteCargoDebited` debit (a direct write at the loop dock crossing carrying the actual-debited manifest; `RouteModule` stays observe-only, the draft's "applier through RouteModule" wording was corrected in design doc 19.4), un-stubbed `LiveRouteRuntimeEnvironment.OriginHasCargo`, docked-start origins only with the origin location descriptor now captured for proximity rebuild. Pulled forward **dispatch priority** (persisted `Route.DispatchPriority` + deterministic tick comparator + detail-panel stepper) and the **scenario-lifecycle test harness** (3-layer: codec round-trips, ordered source-text gates, in-game lifecycle tests for the loaded/unloaded debit + save round-trip). Added the undocked-start workflow rejection (`RouteAnalysisStatus.UndockedStartOrigin`); the undocked-start origin PROVER is retired by the provenance doctrine (`docs/dev/done/logistics-origin-ownership-proposal.md` is superseded). Inventory-payload debit deferred to M3. Hub-and-spoke networks emerge here from composition alone.
- **M2 — Resource generality: mod resources + harvest provenance. SHIPPED (0.10.2-dev, 2026-06-12).** The transferability rule has one authority (`ResourceTransferability`: any defined resource routes, EC/IntakeAir excluded, undefined names excluded from admission-direction outputs and logged instead of priced at zero); CRP-style fixtures cover capture/analysis/delivery/funds; every active-stop recording carries a full-run transport-scoped cargo manifest (`RouteRunCargoManifest`, presence-gated so pre-M2 recordings analyze exactly as before); harvest windows capture `BaseConverter`-derived activity (stock and modded drills, asteroid/comet drills on an already-grappled asteroid, warp re-baselined at rails transitions); the analysis admits witnessed harvested gains and rejects untracked gains naming the exact quantity (`UntrackedCargoGain`); fully-harvested undocked runs become harvest-origin routes (empty cost manifest, no depot debit) and mixed runs reduce the depot debit by the witnessed harvest; the KSC funds charge for routes built from new recordings is launch-manifest based (existing routes keep their exact cost; design doc 19.2.4 decision). Stated non-goal: background production on unloaded vessels. Deferred: BG-leg harvest capture (run manifest voided, tree degrades to legacy analysis), drilling while docked (M3), N-window accounting (M4).
- **M3 — Direction generality: pickup, then mixed windows. SHIPPED (0.10.2-dev, 2026-06-15; M3a pickup direction, PR #1160).** The generalized transfer-direction model, paid for by pickup: source-side connection capture, availability probe, reverse-direction writers; `HasResourcePickup` classifies instead of rejecting; flow accounting replaces assume-start-loaded analysis; then per-window bidirectional manifests. Multi-origin semantics (all-or-nothing source gating + the RouteStore cargo-escrow reservation map) were resequenced to M4b (design doc 19.4).
- **M4 — Shape generality: multi-stop, then round-trip. SHIPPED (0.10.2-dev, 2026-06-20; multi-stop M4a + multi-origin M4b + round-trip M4c, PR #1180).** The multi-window model, paid for by multi-stop: N ordered windows in analysis, per-window delivery on the loop clock, one endpoint per stop (`Stops` / `DeliveryOffsetSeconds` already reserved in the save shape). Round-trip follows as a thin `LinkedRouteId` chain-constraint scheduler. Verified Missions-boundary scope: end-trims `[launch..dockN]` work with today's locked-layer boundaries; mid-recording start-trims (undock→undock shuttles) stay a documented limitation (Missions gap 1). Since 1.0.7 the player can no longer link two routes; pairs made before keep taking turns (owner ruling 2027-01-01, design section 9).
- **M5 - Reach: inter-body activation. SHIPPED (0.10.3, PR #1238; gate passed in-game 2026-07-08).** Routes dispatch on the same launch windows the ghost renders, with `DispatchInterval` N applied as a residual-cadence modulo on the window index (OFF for flat routes, 1 for zero-drift schedules, N for re-aim windows; the earlier "modulo on the scheduled-launch index" sketch was superseded by the ratified plan, see design doc 0.9/19.4). Route-layer only (the Missions / GhostPlaybackLogic / re-aim diff is empty), so flat routes stay byte-identical on disk. Completes "any route the player can fly, the network can run."
- **M6 - Legibility (parallel track). COMPLETE (2026-07-07).** Every non-dispatching route says why, in player language, at row level (live-route hold reasons + escrow-caused shorts naming the reserving route + the Status-cell row-level treatment, all SHIPPED; candidate near-misses already surface reasons); structure list window (SHIPPED 0.10.1 as the mission / route Log window); candidate intent helper (SHIPPED 0.10.3) + the Record Supply Run commit-time prompt (SHIPPED 0.10.3-dev, branch `logistics-m6-closeout`); map-view route lines (SHIPPED 0.10.3, retired 2026-11-12: a route's ship draws like a looped mission ghost); per-cycle flow display (SHIPPED 0.10.3); precise per-run recovery landing CLOSED won't-build by maintainer decision (2026-07-07, per `docs/dev/done/research/logistics-recovery-clock-memo.md`; superseded: routes carry no money since 0.10.6, so there is no recovery credit).

Out of scope by doctrine (revisit on demand): non-docking connection producers beyond the claw (stock crossfeed/fuel-line: continuous-flow, no couple event, no window to snapshot), crew delivery, persisting-transport materialization, undocked-start origin proving. Claw/grapple LIFTED and shipped 2026-07-07 (branch `logistics-claw-producer`): claw couples are classified and admitted as the second connection producer, including asteroid (PotatoRoid) grabs; see `docs/dev/design-logistics-claw-producer.md` and the decompile findings at `docs/dev/research/claw-grapple-coupling-internals.md`. Already resolved earlier: "Dispatch now" (subsumed by Send Once), dock-side-baseline edge case (shipped 0.10.1), structure list window (shipped 0.10.1 as the mission / route Log window: pure builders `MissionStructureListBuilder` / `RouteStructureListBuilder` feeding a reusable `StructureListWindowUI`, opened from the "Log" button on each Missions-tab mission header and the "Log (Route)" / "Log (Mission)" buttons in each Logistics route detail panel; the route Log was retired in 0.10.5, and a route's single "Log" button opens its source mission's Log).

---

## Phase 14: Cooperative Async Multiplayer (deprecated)

**Status: DEPRECATED (owner ruling 2026-11-14).** "i've decided its too complicated to support
coop multiplayer, so that idea is deprecated". No shared space program, pooled economy, real
spawns of other players' vessels or docking between players is planned. The design
(`docs/dev/done/design-coop-async-multiplayer.md`, v7) and its plans
(`docs/dev/done/plans/coop-async-multiplayer-*.md`) are archived for reference. What carries over
into Phase 15 is the exchange idea: a shared folder synced by any file-sharing service, one
writer per file, payload written before the file that names it. The phase number is kept so
older documents still resolve.

### Gloops Extraction (decoupled from Phase 14)

Revised 2026-10-05 (owner rulings; full design in `docs/dev/gloops-recorder-design.md`). Gloops becomes a standalone mod in its own repository; the in-Parsek Gloops recorder is deleted; there is no runtime API and no control of a standalone install, and the two record separately. No longer a Phase 14 prerequisite (see above). No extraction is scheduled (design section 12, 2026-10-05): Parsek is the priority, and a future standalone Gloops is expected to fork Parsek's ghost code at that moment rather than share a maintained Core (the shared-Core design, a Core compiled into `Parsek.dll` from a submodule, is kept in the design doc as a reference only). The in-Parsek Gloops recorder is deleted (PR #2022); removing player-authored looping (`docs/dev/plans/remove-player-looping.md`) is on hold (owner, 2026-10-13).

**Extraction scope (shared-Core path, reference only):**
- Core stays in this repository (top-level `Gloops/Core/`, compiled by `Parsek.csproj`) until engine churn settles; the submodule split is the last step
- Leaf moves first (data structs, FX, zones, audio, config, logging); then invert the engine's direct reads of `RecordingStore` / `ParsekFlight` / re-fly state into host interfaces and split `GhostPlaybackLogic` (engine vs. policy)
- One per-vessel part-event poller and sampler replaces the duplicated foreground / background wrappers
- Standalone take recorder: the original vessel and its children only, ending on any interaction with an external vessel

**Standalone Gloops mod (if demand exists):**
- Split into separate repository / submodule
- Content pack system for ambient world activity (KSC traffic, scenery)
- Standalone UI (loop manager, pack toggles, settings)
- Custom mesh support for non-vessel content

---

## Phase 15: Multiplayer - the Space Race

**Status: IN DEVELOPMENT on the branch `multiplayer`; nothing of it is on `main`.** Binding design:
`docs/dev/design-competitive-multiplayer.md`; implementation plan: `docs/dev/plans/multiplayer/`.
Planned to ship as version 1.1.0, which holds multiplayer only.

Up to four players race each other, each in their own save and at their own pace, exchanging
their public state through a shared folder. Nobody needs to be online at the same time.

- **A new game mode.** Multiplayer is chosen from the main menu and supports Sandbox, Science and
  Career. A race save is a normal save with a race mark; single-player saves are untouched.
- **Four space centers.** Each player gets an exact copy of the KSC at a fixed site on Kerbin's
  equator, assigned automatically so players are as far apart as possible. Only its owner
  launches from a KSC; the stock alternate launch sites are common when the race uses them
  (a race setting; they need the Making History expansion). Players can join later while a
  seat is free.
- **Name and look.** Each player picks a display name and one of four distinct looks (a stock
  suit style with its color; stock-like replacements where a DLC is missing).
- **Rivals are only seen.** Other players' buildings, flights and leftovers appear as ghosts and
  scenery that nothing can interact with, so no rival can change a player's own timeline. Flags
  are readable. Leftovers parked on a runway, a pad or a launch site are not shown.
- **Separate everything else.** Ledgers, science, funds, contracts, tech, facilities, rosters
  and vessels stay per player. A rival's data is never an input to the local game.
- **The race.** A Space Race window shows every player's game date for each milestone of a
  points ladder, color coded. A first belongs to the earliest game date and can be retaken by
  rewinding and getting there earlier. An optional real-time end date closes the race; "no
  retakes" is a house rule.
- **Fair play.** Edited shared files are noticed by every game (hash chain, a local record of
  what was seen, self-healing own files); the replay of a flight is the proof of its
  milestone. Signed files and automatic flight checks are later hardening.

A later optional feature the design allows for (its section 15.10, phase R8): recorded
opponents, a recorded space program to race against alone. An idea kept for later, not in
the design: community races against a published campaign.

---

## The Dependency Chain

```
v0.3–v0.5: Core Recording System (COMPLETE)
    │  Recording, playback, loops, ghost chains, spawn safety,
    │  time jump, rendering zones, multi-vessel sessions
    │
    ▼
v0.6: Game Actions System (COMPLETE)
    │  Science, funds, reputation, kerbals, contracts,
    │  facilities, strategies, reservations, recalculation
    │
    ▼
Phase 9: Timeline (v0.7 ✓)
    │  Unified chronological view of all committed events,
    │  significance tiers, filtering, rewind from timeline
    │
    ▼
Phase 10: Location Context (v0.7 ✓)
    │  Recordings know WHERE they start/end (body, biome, situation)
    │
    ▼
Phase 11: Resource Snapshots (done)
    |  Recordings know WHAT they carry
    │
    ▼
Phase 11.5: Recording Optimization & Observability (v0.8.x)
    │  Observability + ghost LOD + trajectory/snapshot shrink shipped;
    │  remaining follow-up is synthetic stress benchmarking/tuning
    │
    ▼
Phase 12: Rewind to Separation (v0.9 ✓)
    │  Rewind Points at multi-controllable splits, Unfinished Flights
    │  group, append-only supersede, broad reviewed-career tombstones.
    │  Independent of
    │  Phase 13 — both consume Phase 11 resource/inventory/crew manifests.
    │
    ▼
Phase 12.5: Stable Leaves + Re-Fly Hardening (v0.9.1 ✓)
    │  STASH, Fly/Seal/Stash, slot-aware stable leaves, linear supersede,
    │  quickload/visibility/relative-playback hardening
    │
    ▼
Phase 13: Logistics (Supply Routes) (v0.10.0 ✓)
    │  Stock-first Supply Routes from proven dock/transfer/undock Supply Runs
    │  (v0 cut: docking/delivery/single-stop/same-body; pickup, multi-stop, round-trip,
    │   non-KSC origins, claw and inter-body routes followed in v0.10.1-v0.10.3, M1-M6)
    │
    ▼
Phase 14: Cooperative Async Multiplayer (DEPRECATED 2026-11-14, not planned)
    │  (archived design: docs/dev/done/design-coop-async-multiplayer.md)
    │
    ▼
v1.0.0 - v1.0.6: public releases (CKAN)
    │  Phase 17 text Mission Profile, Mission Rewatch, far ghost watch,
    │  map lines by section, smaller saves; single-player finishing work
    │
    ▼
Phase 15: Multiplayer - the Space Race (in development on its own branch; version 1.1.0)
    │  New game mode, four KSC sites, rivals as ghosts only, shared folder,
    │  milestone board with a points ladder
    │  (design: docs/dev/design-competitive-multiplayer.md)
    │
   ···
Phase 16: Mod Compatibility (ongoing alongside every phase, not a step of the chain)
       Visual, parts, planet and launch-site mods, StageRecovery, Better Time Warp done;
       off-world construction, other star systems and overhauls not supported yet
   ···
Standalone Gloops Mod (if demand exists)
       Separate repo, content packs, standalone UI, custom meshes
```

---

## Phase 16: Mod Compatibility (ongoing)

Owner statement (V, 2026-12-16): mod compatibility is ongoing work and a lot of it has been done.
It is not a phase that waits for the others: a mod is handled when a play test or a report shows
a problem with it. Mods are detected by loaded assembly name and read through reflection, with
no reference to the mod, and Parsek degrades with a log line when a mod is absent or its shape
differs. Per-mod contracts and status: [`docs/dev/mod-compatibility-notes.md`](dev/mod-compatibility-notes.md).

**The rule (owner, 2026-12-28): Parsek supports only mods whose source is public, so that it can be
read before the mod is installed or tested.** A mod that comes only as a closed download is not
downloaded, tested or supported.

Done:

- **Visual and parts mods on ghosts** - Waterfall (and Stock Waterfall Effects; from 1.0.6 the
  replayed engines draw the Waterfall plume itself), ReStock and
  ReStock+, Firefly reentry flames (from
  1.0.6 Firefly's own, with its smoke), B9PartSwitch subtypes, Utility Weight, PicoPort, KSPCommunityFixes.
- **Scorch marks, soot and dust** (1.0.7) - Losket's marks grow on a replayed ship along its flight.
- **Skins and paint** - the texture sets and colours of Textures Unlimited show on replays, as with
  ReStock Recolour, and paint changed in flight changes on them too; so does the Technicolor paint of
  ReStockPBR's parts (1.0.7).
- **Robotics, links and stations** - Infernal Robotics Next arms move, walk and spin on replays; KAS links and
  docks are recorded as KSP sees them; its pipes, cables and hoses and the lines and cables of KSP
  Tethers are drawn on replays (1.0.7); ships and motors that
  Dock Rotate turns do so on replays; Station Science needs nothing; the MEP-825 lab of Orbital
  Material Science moves its platform and arm on replays (1.0.7); the shots of Impact!'s gun fly
  on replays and its large spectrometer unfolds (1.0.7).
- **Balloons** (1.0.7) - KerBalloons Reinflated: a replayed balloon fills, grows as it climbs, and
  is let out or bursts.
- **Stages** - a stage StageRecovery recovers ends recovered; a dropped stage under RealChute
  or Ferram Aerospace Research chutes counts as landed.
- **Time and rotation** - Better Time Warp, PersistentRotation; with RemoteTech, which turns
  CommNet off, ghost CommNet stands down.
- **Part packs and part looks** (1.0.6) - TweakScale sizes, RealChute canopies (and from 1.0.7
  Ferram Aerospace Research's, with its flaps and spoilers), Station Parts
  Expansion Redux, the Near Future packs, SystemHeat, DMagic Orbital Science, Kerbal Planetary
  Base Systems, the aircraft packs (Mk2 and Mk3 Expansion, OPT, Airplane Plus, Mark IV), the rocket
  packs (Bluedog Design Bureau, Tantares, SpaceY, Tundra Exploration, Kerbal Reusability
  Expansion), the looks picked with B9PartSwitch, Firespitter or Interstellar Fuel Switch, and the
  shapes made with Procedural Parts, Procedural Fairings and B9 Procedural Wings (from 1.0.7 also
  the shrouds and the sized decoupler of Decoupler Shroud, and the tiles of Procedural Tiled
  Heatshield with their reentry glow and soot, and the workshops, variants and lamps of
  MOLE, Pathfinder and Mk-33). Since 2026-12-25
  also Kerbal Atomics, Cryo Engines, Cryo Tanks, Far Future Technologies, B9 Aerospace, SXT
  Continued, Ven's Stock Revamp, HabTech2, Shuttle Orbiter Construction Kit, Planetside Exploration
  Technologies, Universal Storage 2, USI Exploration Pack, Freight Transport Technologies,
  Karbonite, Kerbal Foundries, Buffalo 2, DSEV and Airships, and Firespitter's own flaps, slats, air brake and tilting engines. In
  1.0.7 also Sunk Works Maritime, REKT, Recycled Parts, Retro Future, PLANA, Critter Crawler, Stockalike Mining Extension, Sterling Systems, Modular Launch Pads, Raidernick's seven packs, FASA, Knes, Fuel Tanks
  Plus, Munar Industries, Rational Resources Parts, Asteroid Recycling Technologies, Malemute, USI
  Nuclear and Sounding Rockets, HabTech Robotics, Kerbal Aircraft Expansion, Mk2 Lobes, Moldavite
  Machines, Tea Kettle RCS, Impulse Party (without Blueshift), Heat Control, KARE, Kerbonov, Lithobrake
  Exploration Technologies, NRAP's test weights, Starship Expansion Project and Starship Launch
  Expansion, the KIU Pack with its launch tower and booster net, ReStock's ore converters and RealPlume's engine plumes. The parts were compared with
  their ghosts; no whole flight with these
  packs is recorded yet.
- **Planets and launch sites** (1.0.6) - Outer Planets Mod and Minor Planets Expansion, with looped
  missions and supply routes at their bodies, Kronometer's calendar, Kerbal Konstructs launch sites,
  KSC Switcher; KSC Enhanced, JNSQ and larger stock systems (Sigma Dimensions, 2.5 times) since 1.0.7.
- **Faster terrain** (1.0.7) - BurstPQS builds the ground; landed ships and replays on it were
  flown on the Mun. Together with Parallax it is not flown yet.
- **Production while you are away** (1.0.7) - Background Resource Processing: routes read a far-away
  ship's tanks as they are now, and a time jump makes nothing. BonVoyage: replays show the drives
  rovers and boats made while nobody flew them.
- **Watching** (1.0.6) - V steps through HullcamVDS Continued's hull cameras, Camera Tools Continued
  films the watched ship in a Mission Rewatch and a far watch, and Trajectories is off in a watch.
- **Lights** (1.0.7) - Aviation Lights flash on replays as they did, each lamp of Surface Mounted Lights
  switches on its own, and Engine Lighting Relit's engines and decouplers light what is around them.
- **Played beside Parsek, no known problems** - MechJeb, Community Tech Tree, Scatterer, EVE, Parallax,
  TUFX, Deferred, Distant Object Enhancement, PlanetShine, Chatterer and Lonapse. Watch and Mission
  Rewatch got fixes for the ground of Parallax and the skies of Scatterer, EVE and Deferred.
- **Kerbal Engineer Redux** - its "Switch to Target" button follows Parsek's switch rules (1.0.6), and in a far watch
  and a Mission Rewatch it shows the ship on screen (1.0.7).
- **Physics Range Extender** - your recording stays on the ship you fly while the mod loads far ships,
  and its long range is off while the camera is away in a far watch or a Mission Rewatch (1.0.7).
- **Easy Vessel Switch** - its click on another ship follows them too (1.0.7).
- **Kerbal Alarm Clock** - so does its "Jump to Ship" button, a rewind keeps its alarms and a time jump stops at them (1.0.7).
- **Seamless** - its camera moves stay, but for the loads that cannot wait (1.0.7).
- **Loading Screen Manager** - works beside Parsek as it is (1.0.7).
- **Haystack and Tracking Station Evolved** - both ship lists show replays as the Tracking Station does,
  and Haystack's Go and Terminate follow the rules of the stock controls (1.0.7).
- **Career** - rewards a mod pays are kept once across a rewind. The science Kerbin Environmental
  Institute pays for the space center is one of them, booked without a long stop (1.0.7).
- **KRASH** - a practice flight stays off the timeline, and only its price stays in the career
  (1.0.7).
- **SCANsat** - scanners unfold on replays, and after a rewind each part of a map returns on the
  date it was scanned (1.0.6). The shared part serves any mod that keeps its own progress.
- **ResearchBodies** - after a rewind a found planet is hidden again until the date it was found,
  replays find none, and the mod's money is counted once (1.0.6).
- **Strategia / ReStrategia and contract packs** - after a rewind a strategy or a contract you take
  later on the timeline keeps its place, and what the mods pay is counted once (1.0.7).
- **State Funding, Bureaucracy and Mission Controller 3** - what they pay and charge for one budget
  period or one event is counted once after a rewind (1.0.7).
- **ScrapYard** - used parts and build counts return on their dates after a rewind, and a part a
  later flight uses waits for that flight (1.0.7).
- **Orbit decay** - Space Weather and Atmospheric Orbital Decay, Orbital Keeper and Orbital Decay -
  Next leave replays on the map alone (1.0.7; flown with the first of them).
- **DeepFreeze, and the CryoTank of USI Life Support** - a frozen kerbal counts as aboard and is still
  frozen in his ship when it comes back (1.0.7).
- **Konstruction and Extraplanetary Launchpads** - a ship built at a base in orbit is recorded from the
  build, with the base, so a rewind cannot spend the parts twice (1.0.7; pads on the ground not flown).
- **Kaboom!** - a part taken out with its glue leaves the ship whole on the replay (1.0.7).
- **Startup notices** - a failed Harmony patch or a wrong install folder is reported once.
- **Test installs** - `modded-compat`, `modded-restock`, `modded-realchute`, `modded-parts`,
  `modded-planets`, `modded-sites`, `modded-discovery`, `modded-planes`, `modded-rockets`, `modded-bluedog`, `modded-procedural`, `modded-nertea`, `modded-b9aero`, `modded-stations`, `modded-usi`, `modded-sterling`, `modded-raidernick`, `modded-realplume`, `modded-terrain`, `modded-strategia`, `modded-starship`, `modded-range`, `modded-lights`, `modded-background`, `modded-wildblue`, `modded-rescale`, `modded-cryo`, `modded-avalanche`, `modded-kiu`, `modded-seamless`, `modded-funding`, `modded-paint`, `modded-buffalo`, `modded-pbr`, `modded-scrapyard`, `modded-jnsq`, `modded-wheels`, `modded-sunkworks`, and `steam-mirror`, a copy of
  the owner's own modded game.

Picked by the owner on 2026-12-28, not built yet: 12 more jobs from a sorting of all CKAN mods for KSP 1.12
(section 8 of the part list below).

Later, no date: the other building and colony mods, other planet packs and star systems,
interstellar engines.

On hold: KSP Retooled, the fan continuation of KSP itself (owner, 2026-12-28), because its game code is closed.

Not supported yet: the README's table "Not supported yet" is the player's list, with the reason for each group. The
owner, 2026-12-28: "we may support them in the future but not yet". But for the rescaled systems, nothing is built or
tested for these, and each waits for the owner's word:

- **Other star systems and planet packs** - ranked in the planet list.
- **Interstellar** - KSP Interstellar Extended, Kerbal Powers Interstellar.
- **Warp drives and burns in time warp** - Alcubierre, Blueshift, FTL Drive, Persistent Thrust, Background Thrust.
- **Building and colonies away from the space center** - except what is picked above.
- **Moving or spawning ships by hand** - VesselMover, HyperEdit. Also Kerbal Konstructs hangars, unless players ask.
- **KIS**, and OSE Workshop, which needs it - Parsek stays close to stock systems.
- **Weapons** - BDArmory, Kerbal Powers Armory.
- **Overhauls** - Realism Overhaul with RP-1 and Real Fuels, Kerbalism, Kerbal Construction Time, Principia.
- **Mods that do a job Parsek does** - other multiplayer mods, other supply mods, FMRS.

Life support mods work, but a rewind puts their timers back.

The ranked lists with the reasons:
[parts](dev/plans/part-mod-support-priority.md),
[launch sites and colonies](dev/plans/launch-site-mod-support-priority.md),
[planets](dev/plans/planet-mod-support-priority.md).

Not tried yet:

- **CustomBarnKit** - its building levels and costs are handled in code, with unit tests only. Strategia
  needs it, and flew with its stock number of levels.

---

## Phase 17: Mission Profile (done; graphic profile dropped)

Status: done. Designed 2026-11-22 (`docs/dev/design-mission-profile.md`); the recorded delta-v snapshots, the phase analyzer, the Profile button and the Profile window (the text report below as a tree of phases and events) shipped in 1.0.3. The section edges asked for on 2026-12-03 are built (burns at most 120 s apart are one maneuver, stays and legs, descents read back from the landing, the Rendezvous read back from the dock, an orbit measured from the flight path; design 4.8); the Recordings table groups each vessel's rows under the Profile's sections (4.9), the map and Tracking Station lines follow the sections (4.10), and split rule version 4 cuts new flights' rows at every maneuver that changes the kind of orbit, so they line up with the sections (`docs/dev/design-split-rule-v4.md`; old flights keep their rows).

Owner ruling (V, 2026-12-16): the graphic profile will not be built ("i like the text one its
useful enough, no need to invest there more"). The phase is closed: the steps the design listed
after the text profile are done by the work above (owner, 2026-12-16), and nothing further is
scheduled. The "later as a graph with visuals" part of the description below is kept as history
only.

Read every recording of a mission from launch to its last ending and produce a NASA / Apollo-style mission profile: first as a text report, later as a graph with visuals (a phase diagram of the flight path with numbered events, like the classic Apollo mission profile charts). (Written before the design; the text report is the shipped Profile window.) Foundation notes from the 2026-11 recording split / merge review (why optimizer rows cannot be the profile elements, a recommended shared phase analyzer, vessel-line walker, recorder stamps and role table, orbit-kind model): `docs/dev/done/research/mission-profile-foundation-notes-2026-11-21.md`.

Typical contents of a real mission profile, all derivable from Parsek recordings:

- **Phases** in order (launch, ascent, orbit insertion, transfer, capture, descent, landing, surface stay, ascent, rendezvous and docking, return, reentry, splashdown or landing), each with start / end time and body.
- **Sequence of events**: a mission-elapsed-time table (staging, engine start / cutoff, fairing and decoupler separations, docking / undocking, EVAs, parachutes, crashes).
- **Burns**: each maneuver with time, duration, engine, delta-v, and the orbit before and after (Ap / Pe / inclination).
- **Delta-v budget**: per-phase and total delta-v spent and left (no planned figure, owner decision 2026-11-22).
- **Vessels and stages**: the vessel tree (separations, which stage became what), parts and crew per vessel, and how each piece ended (recovered, landed, crashed, in orbit).
- **Key numbers**: maximum altitude, speed, max-Q / reentry heating peaks if recorded, mission duration.

References:

- [Apollo 10 Operational Trajectory, Vol. 1: Mission Profile (NASA)](https://www.nasa.gov/wp-content/uploads/static/history/afj/ap10fj/pdf/a10-sc-op-traj-rev1-vol1-mission-profile-1969-05-17-launch-19690326.pdf)
- [Apollo 13 Review Board, chapter 3: mission description and sequence of events (NASA)](https://webarchive.library.unt.edu/eot2008/20080920012314/http:/history.nasa.gov/ap13rb/ch3.pdf)
- [Delta-v budget (overview)](https://wikiwand.com/en/articles/Delta-v_budget)

---

## Deferred

### Planetarium.right drift compensation for long orbital segments
KSP's inertial reference frame may drift over very long time warp durations. This could cause ghost orientation mismatch for interplanetary transfer segments. Needs empirical measurement first — if drift is sub-degree for typical segment lengths, no fix needed.

### Crash-safe pending recording recovery (partial)
Commit crash window closed (sidecar files flushed immediately). Remaining gap: stashed-but-not-yet-committed recordings (merge dialog pending) still live only in RAM. Solution: write a pending manifest file when a recording is stashed, auto-recover on next load if the recording wasn't committed or discarded. Low priority — remaining gap is stash→commit only.

### Additional part event coverage
- Two-phase engine startup (spool-up animations on some engines)

### Ghost LOD follow-up
Distance-based ghost LOD shipped in `0.8.1`, including the hidden-tier ghost unload/rebuild follow-up. Particle pooling for engine/RCS FX is not scheduled; the Phase 11.5 outcome there was observability/measurement only. Storage-side optimization is also now shipped, so the remaining Phase 11.5 follow-up is synthetic stress benchmarking/tuning.

### ~~Kerbal reservation refactor (T44)~~ - done
Shipped in 0.6.2: reserved kerbals keep their natural roster status and a Harmony patch handles the VAB/SPH crew dialog, which removed both workaround patches. In 0.10.5 the dialog shows reserved kerbals greyed out with the reason instead of hiding them.

---

## Out of Scope

- **Lap timing or vehicle races** (the Space Race of Phase 15 is a race to milestones, not a timed course)
- **AI playback or autopilot**
- **Real-time multiplayer synchronization** — Parsek's multiplayer model is async (Phase 15). No shared physics simulation, no lockstep networking.
- **Taking control of recorded vessels mid-playback** — jumping into a live ghost while it is playing out creates unresolvable paradoxes (recording future events, reserved crew, applied resource deltas). The complexity is not worth the payoff. **Note:** the narrower "Rewind to Separation" feature (see above) does allow re-flying a sibling vessel from a past split event — that works because it rewinds UT to the split moment and replaces the sibling's BG-crash via append-only supersede, rather than hijacking an in-flight ghost.
- **Timeline branching or alternate histories**
