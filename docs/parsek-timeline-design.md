# Parsek - Timeline System Design

*Comprehensive design specification for Parsek's unified timeline view - a chronological, read-only query layer across recordings and game actions that gives the player a single place to see everything that has happened and will happen on the committed timeline.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document specifies how the timeline aggregates and presents data from the flight recorder system (see `parsek-flight-recorder-design.md`) and the game actions system (see `parsek-game-actions-and-resources-recorder-design.md`).*

**Version:** 1.0 (Implemented in v0.7)
**Status:** Complete. Kept current with each change: the window layout in section 5 covers the Rewind/FF, Re-Fly and Career views (the Career view with its contract / strategy slot counts replaced the removed Career window), the six-button time range, Unfinished Flight Fly / Seal rows and the row hovers.
**Out of scope:** Recording, playback, ghost visuals, vessel spawning. See `parsek-flight-recorder-design.md`. Resource tracking, ledger, recalculation engine. See `parsek-game-actions-and-resources-recorder-design.md`. Vessel-level telemetry (part events, segment events) - these remain in the Missions window's Recordings tab.

---

## 1. Introduction

Parsek has two existing views of committed data:

- The **Recordings tab** of the Missions window is vessel-centric: a list of recordings with per-recording controls (enable/disable, rewind, loop, group). It answers "what vessels did I record?"
- The **Game Actions window** (replaced by the timeline) was resource-centric: a flat list of ledger actions and legacy game state events with sorting and deletion. It answered "what resource transactions happened?"

Neither answered the question the player actually has: **what happened, and what will happen, in chronological order across all systems?**

The timeline is a unified, chronological view that pulls from recordings and game actions, normalizes them into a common entry shape, and presents them sorted by universal time (UT). It replaced the Game Actions window entirely.

### 1.1 What the timeline is

The timeline is a **read-only query layer**. It does not own data. Recordings remain in `RecordingStore`. Game actions remain in the `Ledger`. The timeline does not read those raw stores directly - it feeds from `EffectiveState.ComputeERS()` and `EffectiveState.ComputeELS()`, the re-fly supersede/tombstone-filtered effective state, so superseded recordings and tombstoned ledger actions are already excluded before the builder runs. From that effective state it constructs a flat list of entries and presents it.

This is analogous to a database view: it computes a result set from underlying tables. If a recording is committed or rewound, the timeline rebuilds. If a ledger action is added (facility upgrade, tech unlock), the timeline rebuilds. The timeline never modifies the data it reads.

### 1.2 What the timeline shows - and what it doesn't

The timeline shows **career-level events**: when missions launched and where vessels spawned, what milestones were achieved, what resources changed, when contracts completed, when the KSC was upgraded. These are the events that shape the player's career progression.

The timeline does **not** show vessel-level telemetry: engine ignitions, staging events, parachute deployments, solar panel toggles, RCS pulses. That detail belongs in the Recordings tab. A decoupler firing or an engine throttle change is not a career event - it's a flight detail.

The dividing line: **if it changed a resource, a contract, a milestone, a kerbal, or a facility - it's in the timeline. If it only changed a vessel's physical state - it's in the Recordings tab.**

### 1.3 What the player sees

The player sees the full committed history at all times. The timeline has a **current-UT marker** that divides the list into two visual halves:

- **Above the marker** (past): events that have already played out. Full color.
- **Below the marker** (future): events that will play out when the player advances time. Dimmed but not hidden.

There are no branches and no hidden future - the player recorded that future and committed it.

| Situation | What the player sees in the timeline |
|-----------|--------------------------------------|
| Three recordings committed | All three recordings' career events interleaved chronologically - launches, spawns, milestones, science, contracts, all sorted by UT |
| Rewind to before a recording | That recording's events appear below the current-UT marker (future), dimmed. |
| Active flight in progress | Uncommitted events are not shown - they join the timeline on commit. |
| Facility upgrade at KSC | The upgrade action appears instantly in the timeline at the current UT. |
| Contract completed during a recording | The completion action appears at the UT it occurred, interleaved with other career events. |

### 1.4 How the timeline differs from the Recordings tab

| Aspect | Recordings tab | Timeline |
|--------|-------------------|----------|
| Organized by | Vessel (one row per recording) | Time (one row per event) |
| Shows | Recording metadata, playback controls, chain/loop config, part events | Career events from all systems, interleaved chronologically |
| Controls | Enable/disable, rewind / fast-forward, loop, group, archive, re-fly | Rewind/FF, re-fly, watch, filters, warp to time, Go to cross-link |
| Answers | "What recordings do I have? What did this vessel do?" | "What happened at UT 5000? How did my career progress?" |

Both windows can be open simultaneously. The `Go to` button on timeline entries opens the Missions window on the recording's mission (section 5.4).

**Recordings tab grouping - a folder per mission.** In the Recordings tab a group (folder) is the UI abstraction for one mission, i.e. one launch / one committed tree. Every committed tree gets its own auto-generated folder, **including single-recording launches** - a lone launch is still its own mission and renders as its own folder, not a bare root row. Folder names come from the vessel name and are de-duplicated with a `#N` suffix (`RecordingGroupStore.GenerateUniqueGroupName`), so flying the same craft twice produces two separate folders (`GDLV3`, `GDLV3 #2`) instead of merging both launches into one. Debris and EVA crew of a mission nest in `.../ Debris` and `.../ Crew` subfolders under their mission's folder. Auto-grouping runs at commit (`RecordingGroupStore.AutoGroupTreeRecordings`); the orphan-adoption helper only folds genuinely tree-less, time-overlapping split-segments into a mission folder and never adopts a separate prior mission that merely reused the same vessel id.

### 1.5 Data sources

**1. Recordings** (`EffectiveState.ComputeERS()` over `RecordingStore.CommittedRecordings`)

Each committed recording contributes:
- A **launch event** at `rec.StartUT` with vessel name and MET duration. EVA recordings show `EVA: Kerbal from Vessel (MET 5s)`.
- A **spawn event** at `rec.EndUT` with vessel situation context: `Spawn: Vessel (Landed on Mun)`. Boarded EVA kerbals show `Board: Kerbal (Vessel)`.
- A **crew death entry** per dead kerbal (bug #229) at `rec.EndUT`, read from `Recording.CrewEndStates`: `Lost: Bob Kerman (Vessel)`. The end states are keyed by the owner of each seat; the row names the kerbal who sat there (`KerbalsModule.WhoSatInSeatOf`: a stand-in's death is the stand-in's, and the respawn it names is his), and the crew in a launch row's hover are the kerbals who flew.
- A **separation entry** at the staging split point. A listed Unfinished Flight (crashed, falling, or a landing only predicted; rewind design 1.9) emits an `UnfinishedFlightSeparation` row (`Unfinished Flight: Booster`) that carries Fly/Seal buttons so the player can re-fly the sibling or close the slot directly from the timeline. A ship left safely in orbit or on an escape path whose slot is still open emits a plain `Separation` row (`Separation: Probe`) that carries the same Fly/Seal (`TimelineEntry.OffersReFly`); it is a Details row, and the Re-Fly view shows it. A post-merge or non-re-flyable split emits a plain `Separation` row with only `Go to`. A split point is a branch point where a part came off (`JointBreak`, `Undock`, `Breakup`; `TimelineBuilder.IsSeparationBranchPointType`): a switch continuation, a dock, a board, an EVA or a placed part is not one and draws no plain `Separation` row (a row with Fly/Seal follows the Unfinished Flight classifier alone).
- Debris recordings and hidden recordings are skipped.

**2. Game actions** (`EffectiveState.ComputeELS()` over `Ledger.Actions`)

Each ledger action is a single timeline entry, except the kinds section 3.3 names. Display text is humanized: science subjects split and spaced (`Crew Report @ Kerbin Launchpad`), tech nodes capitalized (`Basic Rocketry`), milestones with spaces (`First Launch`), strategy names as stock shows them (`Aggressive Negotiations`). Crew assignments include vessel name (`Assign: Jeb (Pilot) on Mun Lander`). EVA self-assignments (kerbal assigned to own EVA vessel) are filtered out. A kerbal's assignment shows once per vessel per mission: every recording of a flight (optimizer sections, chain segments, switch continuations) books its crew again, so only the earliest listable row of a crew stay (the mission's tree, else chain, else the recording; the vessel's launch guid, else persistent id; the kerbal) is listed (V 2026-12-05).

Game actions are classified as either **Actions** (deliberate player choices: tech unlock, build, hire, contract accept/cancel, facility upgrade/repair, strategies) or **Events** (gameplay consequences: milestones, science earned, contract complete/fail, reputation changes, crew assignment/rescue).

**3. Legacy events** (`MilestoneStore.Milestones`)

Committed `GameStateEvent` entries in `MilestoneStore` that no ledger row duplicates are shown here (`TimelineBuilder.CollectLegacyEntries`); no load-time migration converts them into ledger rows. Uncommitted events are **not** shown.

---

## 2. Design Philosophy

### 2.1 Read-only, not read-write

The timeline displays data. It never modifies it. Rewind and fast-forward are operations on the game state (loading a quicksave, advancing UT), not on the timeline's data.

### 2.2 Time-centric, not vessel-centric or resource-centric

The timeline groups by **time**. This reveals causal chains:

> UT 600: Milestone: First Orbit +5000 funds
> UT 800: Upgrade Launch Pad -> Lv.2 -18000
> UT 900: Complete: Orbit Kerbin +8000 funds

The player sees that the milestone funded the runway upgrade.

### 2.3 Career events, not vessel telemetry

The timeline shows things that change career state. It does not show what a vessel did physically - that's the Recordings tab's job.

### 2.4 Full visibility, no hidden future

Both past and future events are always visible. Future events are dimmed but never hidden.

### 2.5 Significance filtering

Two tiers: **Overview** (mission structure) and **Details** (all transactions). Default is Overview.

### 2.6 The timeline replaces the Game Actions window

The timeline lives in `UI/TimelineWindowUI.cs`, replacing `UI/ActionsWindowUI.cs`. Same extracted-window pattern as the other UI classes: constructor takes `ParsekUI` parent, `DrawIfOpen(Rect)` entry point, `IsOpen` property, `ReleaseInputLock()`.

---

## 3. Architecture

### 3.1 Coupling to other systems

```
RecordingStore --+
                 +-- EffectiveState.ComputeERS() / ComputeELS() --reads--> TimelineBuilder <--reads-- MilestoneStore
Ledger ----------+     (supersede/tombstone-filtered effective state)                              (legacy saves only)
```

The builder never reads `RecordingStore.CommittedRecordings` / `Ledger.Actions` directly; it reads the ERS/ELS effective state, which drops superseded recordings and tombstoned actions. Side effects run through the row and footer controls: rewind/FF delegate to `RecordingsTableUI.ShowRewindConfirmation()` / `ShowFastForwardConfirmation()`; the Watch button enters/exits watch mode via `WatchModeController`; Fly/Seal on Unfinished-Flight rows route through `RewindInvoker`; and the Warp-to-time row drives `WarpToTimeController`. The builder itself never mutates the data it reads.

### 3.2 TimelineEntry - the normalized event shape

```
TimelineEntry
    double            UT              - universal time
    TimelineEntryType Type            - discriminator enum (see section 3.3)
    string            DisplayText     - one-line human-readable description
    TimelineSource    Source          - Recording, GameAction, or Legacy
    SignificanceTier  Tier            - T1 or T2
    Color             DisplayColor    - green (earning), red (spending), light blue (player action), pink (cheat), white (neutral)
    string            RecordingId     - source recording ID; null for KSC-only actions
    string            VesselName      - vessel name if applicable; null otherwise
    bool              IsEffective     - false if zeroed by recalculation (duplicate milestone, etc.)
    bool              IsPlayerAction  - true = deliberate KSC action, false = gameplay event
    bool              IsCheat         - the row's ledger row was filed under stock's Cheating reason; drawn pink
    List<GameAction>  CheatActions    - Cheat rows only: the cheat currency rows the row stands for
```

`TimelineEntry` is a **view object** - constructed on demand, never serialized, never persisted.

### 3.3 TimelineEntryType

**Recording lifecycle** (5 types):
`RecordingStart`, `VesselSpawn`, `CrewDeath`, `UnfinishedFlightSeparation`, `Separation`

**Game actions** (23 entry types. Not shown, because the player sees the same event elsewhere or nothing happened: `VesselRecovered`, `VesselTerminated`, `VesselDestroyed`, `StockPoolAdjustment`, `MilestoneKindAchieved`, `MilestoneRecordReached`, and a `FundsSpending` of 0. The rows of an uninstall gap show as one `Parsek resumed: ...` row. The nine reserved supply-route ids never reach the ledger since 0.10.6, when route events moved to the route event log, so the timeline has no route entries). Nine later action types reuse an existing bucket instead of adding an entry type: `ScienceLabEarning` renders as `ScienceEarning`, `ResourceScanUnlocked` and `ModProgress` (another mod's progress with a text, e.g. `Discovered: Duna`; one without a text, such as a SCANsat map, is not shown) as `MilestoneAchievement` (Overview), `ContractParameterComplete` as `ContractComplete` (Overview), `KerbalDismissal` (`Dismiss: <name>`) as `KerbalHire`, `StrategyScienceDebit` / `StrategyScienceCredit` render as `ScienceSpending` / `ScienceEarning`, and `KerbalRecovered` (`Recovered: <name>`) and `KerbalExperience` (`XP: <name> (<career-log entries>)`, e.g. `XP: Jebediah Kerman (Landed Kerbin, Flight Kerbin, Recovered)`) render in the `KerbalAssignment` bucket. The entry types:
`ScienceEarning`, `ScienceSpending`, `FundsEarning`, `FundsSpending`, `ReputationEarning`, `ReputationPenalty`, `MilestoneAchievement`, `ContractAccept`, `ContractComplete`, `ContractFail`, `ContractCancel`, `KerbalAssignment`, `KerbalHire`, `KerbalRescue`, `KerbalStandIn`, `FacilityUpgrade`, `FacilityDestruction`, `FacilityRepair`, `StrategyActivate`, `StrategyDeactivate`, `FundsInitial`, `ScienceInitial`, `ReputationInitial`

**Legacy** (1 type):
`LegacyEvent`

**Cheat** (1 type):
`Cheat` - one row for a run of cheat changes to funds, science or reputation (section 4.4).

**Flag plant** (1 type):
`FlagPlant` - one Details row per flag a kerbal planted (`Recording.FlagEvents`), at the plant's own time: `Flag: Mun Base planted by Jebediah Kerman on Mun` (V 2026-12-09).

Total: 31 types.

### 3.4 Entry collection

`TimelineBuilder.Build()` accepts data sources as parameters for testability. The window passes the ERS/ELS effective state (see 3.1) for the first two arguments:

```
TimelineBuilder.Build(
    IReadOnlyList<Recording> committedRecordings,   // EffectiveState.ComputeERS()
    IReadOnlyList<GameAction> ledgerActions,         // EffectiveState.ComputeELS()
    IReadOnlyList<Milestone> milestones,
    Func<GameStateEvent, bool> isLegacyEventVisible,
    Game.Modes? currentMode = null
) -> List<TimelineEntry>
```

`currentMode` drives mode-based visibility: the initial funds and reputation seeds are hidden in sandbox and mission modes, and in science mode only the science seed shows. Three collectors run, then the merged list is stable-sorted by UT and post-processed: `CompactAdjacentMilestoneEntries` merges same-milestone rows within a 0.1s tolerance, `CompactCheatEntries` folds each run of cheat rows into one (section 4.4), and de-dup passes drop EVA-branch crew-reshuffle actions (bug #228), repeated crew assignments of one crew stay (all but the earliest listable row), legacy `CrewRemoved` events (stock's automatic roster cleanup) and legacy events that already appear as ledger actions.

**Recording Collector** - emits `RecordingStart` (with MET duration, EVA detection, parent vessel resolution) and `VesselSpawn` at EndUT (with terminal state and VesselSituation), plus a `CrewDeath` row per dead kerbal (bug #229) and a `UnfinishedFlightSeparation` / `Separation` row at each staging split point. Skips archived (`Recording.Hidden`) and debris recordings: archive is managed only in the Recordings tab. The one row an archived recording still gets is its `Unfinished Flight:` row, when the ship was lost after it was archived (rewind design 1.9). Chain recordings show full chain duration. EVA detection via `EvaCrewName` or single-crew vessel name match.

**Game Action Collector** - maps every action into its bucket, humanizes display text (science subjects, tech nodes, milestones, strategies, crew assignments with vessel name), classifies as Action or Event via `IsPlayerAction`, demotes ineffective T1 entries to T2, resolves vessel name from RecordingId.

**Legacy Collector** - iterates committed milestones, keeps only events visible to the current timeline (untagged rows plus tagged rows whose recording id is in the committed/pending/active current branch), skips filtered event types and `CrewRemoved`, all entries at T2 except a `TechResearched` row with no ledger twin, which is T1 like its ledger form.

### 3.5 Cache invalidation

Rebuilt on: recording commit, rewind, KSC spending, scene change, warp exit, the clock reaching a committed row (every ledger recalculation). Current-UT divider updates every draw call via `Planetarium.GetUniversalTime()`.

### 3.6 Display text humanization

- **Science subjects**: `crewReport@KerbinSrfLaunchpad` -> `Crew Report @ Kerbin Launchpad` (camelCase split, `Srf Landed`/`Srf Splashed`/standalone `Srf` stripped)
- **Tech nodes**: `basicRocketry` -> `Basic Rocketry`
- **Milestones**: `FirstLaunch` -> `First Launch`, `/` -> ` - ` (body separator)
- **Strategies**: stock's own title (`Outsourced R&D`); if the game cannot answer, the config name split into words without `Cfg`
- **Duration**: `FormatDuration` with KSP calendar (6h days, 426d years), only non-zero components

---

## 4. Significance Tiers

### 4.1 T1 - Overview (default)

| Entry Type | Why T1 |
|---|---|
| RecordingStart (Launch only) | Mission launch - fundamental timeline anchor. An `EVA:` row is T2 (section 4.2) |
| VesselSpawn (not a Board, a controllable vessel) | Vessel materialization with terminal state - the outcome. A `Board:` row (an EVA kerbal that boarded a vessel) is T2; an EVA kerbal left standing somewhere keeps its T1 `Spawn:` row. The `Spawn:` row of a vessel the player cannot control directly is T2 (V 2026-12-11, section 4.2) |
| CrewDeath | Crew fatality (bug #229) - roster loss; permanent, or until the stock crew respawn stamped at the death ("respawns after ...", owner ruling S8) |
| UnfinishedFlightSeparation | Re-flyable staging split - carries Fly/Seal buttons |
| MilestoneAchievement | One-time progression gate, often with large rewards; also an unlocked resource scan and a planet found with ResearchBodies |
| ContractComplete | Mission objective achieved; also a paid objective inside a contract |
| ContractFail | Mission objective failed |
| FacilityUpgrade | KSC progression |
| FacilityDestruction | KSC regression |
| FundsInitial | Career start - baseline reference |
| ScienceInitial | Career start |
| ReputationInitial | Career start |
| Cheat | A cheat changed the career's funds, science or reputation (V 2026-12-09, section 4.4); a not-counted one is T2 like any ineffective row |
| ScienceSpending (tech node unlock only) | A tech tree unlock is a headline career step (V 2026-12-05). The strategy science debit shares the entry type and stays T2; part purchases (`FundsSpending`) stay T2. A legacy `TechResearched` row with no ledger twin is T1 too, and reads and looks exactly like the ledger row (V 2026-12-11): `Tech: Heavy Rocketry -90 sci` (`Tech: <node> (free)` for a free unlock, `Tech: <node>` when the event has no cost), light blue as a player action, filtered by the Actions toggle and listed under Career / Tech. A tech ledger row hides its legacy twin even when it is not counted (researched again after the timeline already holds it earlier): the struck-through ledger row in Details is the only row for that unlock. |

### 4.2 T2 - Detail

The `EVA:` start row and the `Board:` end row of an EVA kerbal (V 2026-12-09): a kerbal stepping out and back in is a common event that changes neither the world nor the career. A planted flag (`FlagPlant`, V 2026-12-09): one row per plant, the same plant carried by two recordings drawn once; a flag of an archived or debris recording draws no row. The `Spawn:` row of a vessel the player cannot control directly (V 2026-12-11): deployed ground science (the Experiment Control Station, the experiments, their solar panels), another placed or dropped part, any vessel whose end snapshot has no part with a command module (`ModuleCommand`, `KerbalEVA`) and no kerbal aboard (`VesselSnapshotOps.IsUncontrollableSnapshot`). Such a vessel is a by-product of an EVA, not a ship the player flies next; a vessel with a probe core or a kerbal in a seat stays T1, and so does a recording with no snapshot. Then all remaining entry types: resource transactions (science/funds/rep earning and spending other than tech unlocks), contract accept/cancel, kerbal hire, crew assignment/rescue/stand-in, plain (post-merge or non-re-flyable) `Separation` rows, facility repair, strategy activate/deactivate, legacy events.

### 4.3 Visibility rules

- **Overview** (default): T1 only.
- **Details**: T1 + T2.
- **Ineffective entries**: demoted one tier (T1 -> T2). Rendered grey.
- **Not listed at all**: stock's automatic roster removals (`CrewRemoved`, `KerbalRoster.Remove`: a tourist leaving after its contract ends, an expired applicant, a dead kerbal off the Lost list). None is a player action; a dismissal is `CrewDismissed` and stays listed (V 2026-12-05).
- **One crew row per flight**: a kerbal's `Assign:` row shows once per kerbal per vessel per mission (the earliest listable row), not once per recording of that flight (V 2026-12-05).

The rule behind both (V 2026-12-05): hide what automation did, keep what the player did.

### 4.4 Cheat rows (V 2026-12-09)

Every cheat change of funds, science or reputation is already its own live-only ledger row
(owner ruling 2026-12-07, `docs/dev/design-cheat-menu-compatibility.md`): an Alt+F12 menu
button press or a debug console `/funds`, `/science`, `/reputation` or `/b4d455` set, a gain or
a loss, at the amount stock applied. A rewind or Re-Fly to before it keeps it and applies it again
when the clock reaches it (owner ruling 2026-12-11); a quickload or a revert to before it undoes it.
The Timeline shows them so
the player sees where the extra money or science came from.

Game rule, as the player sees it:

- **A run of cheats is one pink row in Overview:** `Cheat: +100000 funds +100 sci +10 rep`.
  It sits at the first cheat's time and gives the net change of each currency it touched, in the
  order funds, science, reputation (funds whole, science and reputation to one decimal; a
  currency whose changes cancel out reads `+0`).
- **What makes a run:** cheat rows that come one after the other in the sorted Timeline, with no
  other row between them, each at most 60 s of game time after the previous one
  (`TimelineBuilder.CheatGroupMaxGapSeconds`). Pressing +funds, +science and +reputation in a
  row, or typing three console commands, gives one row; cheating again an hour later, or after a
  launch, a milestone or any other row, starts a new row. Counted and not-counted cheats never
  share a row.
- **Overview, not Details:** a cheat changes the career like a milestone or a tech unlock does.
  It is a player action for the Actions / Events toggles, drawn pink instead of light blue.
- **Other cheat rows stay as they are, drawn pink:** a contract the debug menu completed and a
  kerbal its Create kerbal made keep their own rows and tiers; only funds, science and
  reputation changes are grouped.
- Mission rewards and other mods' unconverted income (`Income (Mission) +500`) are not cheats
  and keep their own rows and colours. A rewind keeps them like a cheat (a future row until the
  clock reaches it); the row shows what the mod paid, while the walk counts a repeat of the same
  reason once (owner ruling 2026-12-11, game-actions design 3.15 item 9).

The rows are built from the effective ledger like every other ledger row, so a rewind to before a
cheat keeps its row as a future row, and loading a save made before the cheat, or reverting the flight it was made in, removes the row with it. The ledger keeps one row per change.

---

## 5. Player Interaction

The measured layout of the window - every button width, hover and empty state - is
`docs/dev/design-gui-inventory.md` section 3.3. This section is the player-level contract.

### 5.1 Window layout

`Parsek - Timeline`, opened from the main window's `Timeline` button (kept in both UI
complexity modes; nothing inside the window is mode-gated except that `Go to` is gated by its
target's key, which is visible in both modes). Zones, top to bottom:

**Zone 1: Filter area** - two or three rows on one six-cell grid; every button has the cell's
width and every row is left-aligned, so a row of fewer than six buttons leaves empty cells on the
right. There is no archive control: recordings archived in the Recordings tab do not appear on the
Timeline, a listed Unfinished Flight apart (section 3).

- Row 1: the one-at-a-time view group - `Overview` / `Details`, the two action views
  (`Rewind/FF`, `Re-Fly`) that restrict the list to rows carrying those buttons, and `Career`.
- Row 2, the selected view's context row, drawn only when the view has one: the source toggles
  (`Recordings` / `Actions` / `Events`) under Overview / Details; nothing under Rewind/FF and
  Re-Fly, where the time-range row moves up under row 1 instead of leaving an empty line; the
  career categories (`Contracts` / `Strategies` /
  `Facilities` / `Milestones` / `Tech`, single-select, the last one remembered) under Career.
  A category view shows every row of that category from both tiers, past and future, and
  ignores the source toggles. Categories come from the ledger action type (section 3), so Tech
  is tech unlocks only and never a strategy's science leg. The Career button and the category
  set follow the game mode: all five in Career, Facilities / Milestones / Tech in Science, no
  Career button in Sandbox. In Career mode the `Contracts` and `Strategies` hovers end with the
  slot counts (`Contract slots: 4 of 7 free now (2 active, 1 reserved for later).`).
- Last row, the time range, always drawn: `Last Day` / `Last 7d` / `Last 30d` / `This Year` /
  `All` / `Custom`, exactly one lit (`All` by default), so the range in force is always on
  screen. `Custom` shows the From / To sliders for an arbitrary UT range; a slider drag lights
  `Custom`, a preset turns `Custom` off and hides the sliders, and turning `Custom` off returns
  to `All`. The range applies in every view, category views included: a Last N range ends at
  the current time, so it hides future rows. The same range filters the Missions window's
  Recordings tab.

**Zone 2: Entry List** - a flat chronological list (no sort controls) with a
`-- <date> (now)` divider at the current UT. Each row is a time label as wide as the widest date (KSP's compact date without its commas, `Y4 D20 01:01`; the column fits the longest date in the list, or the countdown row's label, so the event text gains the room while the window keeps its width), the Funds and Sci columns, the description
and right-aligned action buttons.

The Funds and Science columns (owner request 2026-12-12; placement after the date, owner's
pick over "between the description and the buttons", whose button count varies per row) show
what the player could spend at the row's UT: the running balance there less the deepest dip
the later committed rows take it to, floored at 0 (`SpendableCurve`, built from every ledger
walk: the visible walk's own balances up to the cutoff, the projection's counted deltas after
it, so at the clock it is exactly the stock widget hover's Total less Reserved). In the seconds
after a Rewind to Launch the clock sits behind rows the loaded world already holds (the ledger's
held window, `LedgerHeldWindow`): the hover counts them, so a row ahead of the clock inside that
window reads the curve at the held-through UT, the ledger's now, and shows what the player has
(`TimelineWindowUI.ResolveCellReadUT`; todo TIMELINE-SPENDABLE-LEAD-WINDOW). It is what a
rewind to that row would leave spendable, so it never falls down the list: a purchase's cost
is held back from the start and the purchase row does not lower it. The cells are short and
floored (three significant digits: `950`, `9999`, `12.5k`, `250k`, `1.52m`,
`TimelineResourceColumns.FormatCompact`), right-aligned in columns as wide as the widest cell in
the list or the header; the Sci column gets one more digit of room and is never narrower than a
four-character value (owner request 2026-12-12), and a cell repeating the drawn row above is blank; the first row that can be read and the first
row after the now divider always print. A fixed `Funds` / `Science` header above the list,
outside the scroll view, names the columns (hover: what the number means). Career shows both
columns, Science mode Science only, Sandbox neither. The window opens 940 px wide (820 before
the columns) and its minimum is 730 px, so the description keeps the room it had. Identical rows at the same time draw once with an `(xN)`
count (`TimelineWindowUI.CollapseRepeatedRows`; owner request 2026-12-04, a tourism contract's
per-tourist objectives read four times): same source, type, text, colour and style, less than
1 s apart, on the same side of now, and for recording rows the same recording. The fold is
draw-time only; the entry list and the ledger keep every row. Past entries in full colour (green = earnings, red =
penalties, light blue = player actions, pink = cheats, white = recordings); future entries dimmed; an
ineffective entry grey. In flight, each RecordingStart entry shows a `W` (Watch) button; every
RecordingStart entry shows `R` (past) or `FF` (future) plus `Go to`. UnfinishedFlightSeparation
rows carry `Fly` / `Seal` plus `Go to`; plain Separation rows carry only `Go to`; CrewDeath rows
have no action buttons. The hovered row's details (the not-counted reason, the stock control a
future row holds, the row kind's terms) show in the help strip. Empty state:
`No timeline entries.`

**Zone 3: Warp-to-time row** - a `Warp to time` button and Year / Day / Hour / Minute fields:
it jumps the game clock to the entered date (rewinding first when the target is in the past)
via `WarpToTimeController`, after a `Confirm: Warp to Time` dialog. In flight the warp is
deferred to the next Space Center arrival, so the scene exit saves the live recording first (a
Re-Fly asks its Merge or Discard there). Where KSP refuses to switch ships (in the air, under
thrust, moving over the ground, about to crash, on a ladder) the press shows KSP's own sentence and
does nothing else (owner ruling 2027-01-01, recorder design 14.1). The game is saved before the flight is left (stock's scene load saves nothing),
so the warp starts from the moment of the press; if that save fails, the player stays in flight
and the warp is cancelled with one message.

**Zone 4: Footer** - the single-line help strip, then `Close`.

### 5.2 Entry display examples

```
Launch: Kerbal X (MET 6m, 30s)                     - regular recording
Launch: Mun Landing (Kerbal X) (MET 6m, 30s)       - mission name differs from the ship's
EVA: Jeb from Kerbal X (MET 5s)                     - EVA recording (Details only)
Spawn: Kerbal X (Landed on Mun)                     - vessel materializes at EndUT
Board: Jeb (Kerbal X)                               - EVA kerbal reboarded (Details only)
Milestone: First Launch +5000 funds +2.5 rep         - humanized milestone
Complete: Orbit Kerbin +8000 funds                   - contract
Tech: Basic Rocketry -5.0 sci                        - humanized tech node
Crew Report @ Kerbin Launchpad +5.0 sci              - humanized science
Build -5000                                          - vessel build cost
Assign: Jeb (Pilot) on Kerbal X                     - crew with vessel
Activate: Aggressive Negotiations (25% Funds->Rep)   - full strategy name
Starting funds: 25000                                - career seed
When Parsek started: 1.52m funds                     - career seed, mid-career install
Cheat: +100000 funds +100 sci +10 rep                - a run of cheats (pink, section 4.4)
Flag: Mun Base planted by Jebediah Kerman on Mun     - flag plant (Details only)
Contract objective done: Ferry two tourists ... +1950 funds (x2)  - identical same-time rows, drawn once
```

The Launch row of a tree root names the mission ahead of the ship when the mission's display
name differs from the vessel name (owner ruling 2026-12-04: a mission is a flight, a vessel is a
ship, and a mission rename never renames a ship); EVA, separation, spawn and crew rows keep the
ship name. Contract `docs/dev/design-vessel-and-mission-names.md` section 7.10.

On a career Parsek joined mid-way (the seed rows' install moment is at least one Kerbin day past
UT 0) the three seed rows are drawn at the install moment, not at Y1 D1, and read
`When Parsek started: <amount> funds` (science, reputation), the amount in the compact column
form with its sign; the contracts Active at install, adopted then as Space Center accepts, follow
them at the same moment (both read the one `ParsekStartMoment.TryResolveInstallMoment`; a save
installed before the moment was recorded keeps its rows, and its adopted accepts, at Y1 D1). The
ledger rows keep UT 0. Contract
`docs/parsek-game-actions-and-resources-recorder-design.md` section 4.5.

A contract fail row reads `Expired: <name>` when it lands at or after the deadline of the
accept it closes, else `Fail: <name>`. A facility destruction or repair names the facility,
and one event's per-building rows within 1 s fold into one row.

### 5.3 Row actions

RecordingStart entries show `R` (past recordings with a rewind save) or `FF` (future
recordings); both delegate to `RecordingsTableUI` methods - the same confirmation dialogs and
execution as the Recordings tab. In flight they also show a `W` (Watch) button that enters or
exits watch mode on the recording's live ghost through `WatchModeController`
(`EnterWatchMode` / `ExitWatchMode`). A greyed `R` / `FF` carries the refusal as its hover.

UnfinishedFlightSeparation entries show `Fly` and `Seal` buttons. `Fly` opens the re-fly dialog
(`RewindInvoker.ShowDialog`) on the sibling slot; `Seal` closes the slot. Both resolve the
rewind-point slot through the same `RecordingsTableUI.ResolveUnfinishedFlightRewindRoute` path
the Recordings tab uses.

### 5.4 Go to cross-link

`Go to` on RecordingStart and separation entries opens the Missions window on its Missions tab
and scrolls to the recording's original mission (`RecordingsTableUI.ShowMissionForRecording`
-> `MissionsWindowUI.RevealMissionForRecording`), expanding the mission if it is collapsed. Its
hover is `Show this recording's mission`; a recording that belongs to no mission greys it with
`This recording is not part of a mission`.

### 5.5 Ineffective entries

Demoted one tier (T1 -> T2). Rendered grey. The row's hover says why it was not counted.

---

## 6. Game Mode Considerations

- **Career**: every row type and all five Career categories.
- **Science mode**: fund / reputation / contract / strategy entries never appear; the Career
  view offers Facilities / Milestones / Tech; only the Science column shows (section 5.1).
- Career shows both the Funds and Science columns; Sandbox shows neither.
- **Sandbox**: no Career view and no starting-money rows. Overview shows recordings and destroyed
  buildings; Details also shows crew rows, hires, dismissals and repairs.

---

## 7. What the Timeline Does Not Do

- **Vessel-level telemetry**: part events and segment events - Recordings tab only. A flag
  plant is the exception: it is a Details row (section 4.2).
- **Resource sparkline / graphs**: deferred (the Funds / Science columns, section 5.1, give
  the spendable number per row instead).
- **Individual event deletion**: read-only.
- **Sorting by columns**: always UT order.
- **Uncommitted events**: not shown.
