# Plan: trimming a supply route's loop (depot start, mining-site start, Trim window)

Status: PLAN rev 3, 2026-12-12, on main d7d79fd. Owner rulings of 2026-12-12 are binding (section 1).
Progress: DONE 2026-12-17. Steps A to D merged (#3179, #3184, #3193, #3204), the start-station pause (R14) #3202, the dropped-stop render #3211, the depot-start fix #3222, Step E lanes #3233 (RVR-24, RVR-25, MINE-16 green; LSD-5 not green: its blocker ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP was fixed by #3298 on 2026-12-18, and its re-flights `2026-12-18_1815` / `_1933` are red on the lane's own push, todo LSD5-SEPRATRON-NO-PUSH), Step F docs #3212 and PDFs #3223 / #3237, the window as legs (R15) #3236. Owed lanes moved to todo ROUTES-FINISH-1-0-6 (B1, B4, B11); the follow-up is `plan-route-instant-docks.md`. Index: `docs/dev/supply-routes-index.md`.
Status 2026-12-18: still DONE; two later merges change what parts of it read, and nothing here is
redesigned. (1) PR #3297 (todo ROUTES-FINISH-1-0-6 A7, design 5.5.1): a trim start or end, a
harvest start and a Trim window row name a whole STOP, which is a visit (consecutive docks at one
vessel); a stop start takes the start stop's net load and the loop begins at its LAST undock, an end
keeps every dock of its stop, and the window draws one docked row per stop (R15's "docked row at each
stop a leg leaves again" is per visit). A stored trim still names one window id, and any dock of a
stop names the whole stop. (2) PR #3296 (todo ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY, design 6.5): the
provenance clamp of section 2.3 also pays a DEFAULT-start route's docked depot origin over every stop,
with two differences: its origin pool is the cargo aboard at the first stop's first dock less the
plausible harvest before it, and each delivery draws on pickups and harvest before that pool (origin
last); the stop start keeps the origin-first order of R2.
Analysis for the owner: https://claude.ai/artifact/HHP4D7sHptsDWPVVtrzr9M

## 0. Problem

A supply route recorded as "launch T, load at depot D1, deliver at depot D2, leave" loops from the
LAUNCH to the last dock. Players want the loop to run only from D1 to D2. The same holds for
"launch miner M, mine and refine, deliver at station D, park": the loop should not repeat the
flight out from Kerbin.

What exists (verified in code):

- End trim: always. The span ends at the LAST dock (`RouteBackingMission.ComputeExcludedIntervalKeys`).
- Start trim: M-MIS-5 P2b (`ComputeStartExcludedIntervalKeys`, span from the origin UNDOCK,
  `Route.RecordedOriginUndockUT`), but only when the tree root is neither a KSC launch nor
  start-docked (`RouteAnalysisEngine.ResolveMidTreeDockedOrigin` is gated on `IsUndockedStartOrigin`).
  A ship launched under Parsek keeps a KSC-rooted tree, so it never reaches the lift.
- A KSC-launched miner is a KSC-origin route: cargo free, never harvest-origin, delivery unclamped,
  span from the launch (`RouteBuilder.TryResolveRouteOrigin` checks KSC first).
- An optimizer split voids `RouteRunManifest` and `RouteHarvestWindows` on both halves
  (`RecordingOptimizer.TransferTerminalFieldsToSecondHalf`, design D13). A real launched miner is cut
  at orbit / SOI / landing boundaries at commit, so its harvest data is gone after commit.
  (Step A changes this: the windows now survive, each on the half holding its StartUT.)
  Connection windows survive a split (partitioned by UT, `Recording.cs` ~1491).
- The player has no control: `RouteBuilder.BuildRoute` has one production caller
  (`RouteCreationService.CreatePausedFromCandidate`), the create dialog
  (`ParsekLogisticsCreateRouteConfirm`) has no options, and a route's span, stops and manifests are
  frozen at creation.
- The loop unit is built from per-member trimmed windows (`MissionLoopUnitBuilder.ComputeTrimmedMemberWindows`,
  `rStart = max(winStart, rec.StartUT)`), so a member window can start mid-recording. The ghost's
  part-event cursor starts at 0 and catches up to the playback UT.

## 1. Owner rulings (2026-12-12)

- R1. Build start pickers at stops AND a mining-site start.
- R2. Provenance rule: "the player is responsible for the trim - we deliver what we got from each
  route start point, so what came before that is not taken into account". A route delivers only
  cargo taken on (loaded or mined) AFTER its start point. A start depot gives only what it loaded.
- R3. Mining start: stops and restarts of mining / refining and hops in between are all part of the
  route ("up to the player to be time efficient"). The start is the FIRST mining start or first
  refining start that began adding resources to the tanks that get delivered. Mining time stays in
  every loop.
- R4. The mining stretch plays as a ghost in every loop ("we can see actual miners and refiners
  working before the transports").
- R5. The miner may be separate from the refiner: route 1 extracts ore and delivers it to a
  refinery, route 2 takes fuel from the refinery. Must work naturally.
- R6. A new route starts at the LAUNCH by default (today's automatic origin): the Trim window
  opens at creation with everything ticked (R10).
- R7. A ship left docked at the delivery depot gets no route (an undock is still required). The
  list of missions that cannot become routes says the mission did not end with an undocking.
  Keep it simple.
- R9. Trim UI (14:37Z): "use the start-end checkbox system to trim like we have for Mission loops,
  probably in a separate window and a Trim button in the route dropdown". The owner sees the
  planned UI before it is built. Mock: https://claude.ai/artifact/H4TrG7iqKeBVy1dT1a1GKj . Card
  answered 15:14Z: "Start and end" (the last stops can be dropped too).
- R10 (15:23Z). "put Trim below Log; and we should show the Trim window when we create the route
  so the player can choose exactly what shape they wants the route to be". Create route opens the
  window in create mode; it replaces the `Create Supply Route?` confirm box (supervisor reading,
  shown to the owner in the mock).
- R11 (15:26Z). "the docked segments - this is dead time, should be grayed out and enabled only if
  previous section is selected; otherwise it makes no sense to start a route with a docked
  segment". A docked row is never the first ticked row. REPLACED by R15.
- R12 (2026-12-12). Create flow: "Trim window only". The Create Route window (the Trim window in
  create mode) is the only way to create a route; the `Create Supply Route?` confirm is gone (built,
  #3204).
- R13 (2026-12-12). A refinery that ran dry while the player was away: "Keep the stock rule". Stock
  converters run only while their vessel is loaded and catch up the time away when it next loads
  (C13); Parsek adds no production, so a route started at a refinery depot waits on its source until
  the refinery has the fuel. No new system.
- R14 (2026-12-12). Start station moved off its recorded orbit: "Pause it too". The route pauses like
  a route whose destination station moved, and resumes by itself (built, #3202; design 7.2).
- R15 (2026-12-13, 19:28Z-19:38Z, replaces R11). Section names should be like "Load from docking",
  "Deliver and unload by docking at X" (a section is the journey up to the docking); "it makes no
  sense to have Docked at gaps as selectable sections"; "the docked gaps can be grayed out like we
  do for the end after-undocking sections" (no checkbox). Option picked: "Legs now, instant docks
  next". The player rule: a supply route is a chain of journey legs; a leg is one flight of the
  transport that ends by docking or grappling somewhere to load or deliver cargo (the first leg may
  begin at the launch; mining is a leg that loads by mining). The player picks a run of legs next
  to each other: the first is where the route starts, the last where it ends, and the last must
  deliver. Time spent docked is waiting time: it has no box and is never chosen. A route that
  starts with a leg leaving a depot makes that depot its start depot, which gives the route's cargo
  each run. This change is the window only: the stored `RouteTrimChoice`, `Preview` / `Apply`, the
  analysis, the route clock and the save format are unchanged, so the time docked at a middle stop
  is still replayed inside a run until the separate "instant docks" engine change (todo
  ROUTE-DOCKED-TIME-IN-RUN). The owner, 2026-12-13 19:45Z: "Load from base" is the launch leg.
- R8. Opus agents implement, a clean-context Opus agent reviews every PR, Fable supervises and
  reviews the finished work.
- Standing: logistics has no money; committed recordings are immutable; no time paradoxes; the Trim
  window is a new owner-requested window (R9) and is recorded as an exception in
  `.claude/CLAUDE.md` (and its `AGENTS.md` mirror) in the PR that adds it.

## 2. Model

### 2.1 Start choice

```
enum RouteStartKind { Default = 0, Stop = 1, Harvest = 2 }
sealed class RouteStartChoice { RouteStartKind Kind; string WindowId; }   // WindowId: Stop only
```

- `Default` is exactly today's analysis and build: the automatic origin (KSC launch, start-docked
  proof, P2b mid-tree lift for non-KSC roots, harvest origin, pickup origin). Byte-identical. Every
  existing caller passes no choice.
- `Stop(W)`: the loop starts at the UNDOCK of cargo window W (a docking-port window on the source
  path). W becomes the route ORIGIN, P2b semantics: not a stop, span starts at `W.UndockUT`.
- `Harvest`: the loop starts at T = StartUT of the earliest CONTRIBUTING harvest window (2.4).
  The route is harvest-origin shaped (display-only origin at that window's location, empty
  `CostManifest`).

`RouteAnalysisEngine.AnalyzeTree(tree, logMode, RouteTrimChoice trim = null)`, where

```
sealed class RouteTrimChoice { RouteStartChoice Start; string EndWindowId; }  // EndWindowId null = last dock
```

An END choice names the cargo window whose dock ends the run: windows after it are ignored (their
deliveries and pickups do not happen), the span ends at its dock, and it must keep a non-empty
delivery or load after the clamp (R9: the owner picked "Start and end").

Creation (R10): the candidate list is unchanged (a tree is a candidate exactly when the Default
analysis is eligible; since 2026-12-22 also a tree that is only eligible when trimmed, design 6.8), but
`RouteCreationService.CreatePausedFromCandidate` takes an optional `RouteTrimChoice` (null =
today) so the window in create mode can create the trimmed shape directly. The seam's
`action=create` gains the same optional `start=` / `end=` args as `action=trim`.

Trimming an EXISTING route is `Logistics/RouteTrimService.cs` (new, pure except for the store
write in Apply):

- `BuildSections(route, tree)` returns the ordered rows the Trim window draws
  (`RouteTrimSection { Kind, StartUT, DurationSeconds, WindowId, Load, Delivery, CanStartHere,
  CanEndHere, AlwaysExcluded, Label inputs }`, kinds `LaunchLeg`, `DockedStop`, `Flight`,
  `Mining`, `Tail`). One row per stretch of the cargo carrier's own line: the leg from the tree
  root to the first dock, a docked row at each stop a leg leaves again (never the last stop), each
  flight between docks, the mining stretch (from T of 2.4 to the departure that follows it; a
  `LaunchLeg` / `Flight` row is cut at T), and the tail from the last dock (always excluded, drawn
  greyed). Each leg (`LaunchLeg`, `Flight`) carries the load, delivery and connection kind of the
  stop it arrives at (R15). Rows come from the DEFAULT analysis of
  the tree plus the start options, never from the route's current trim, so every trim can be
  undone.
- Row rules (R15, replacing R11). The rows the player chooses are the legs and the mining stretch:
  `LaunchLeg`, `Flight`, `Mining`. A `DockedStop` row is waiting time: drawn greyed with no
  checkbox, never ticked; the `Tail` likewise. `IsTickable` is true exactly for the legs and the
  Mining row; `NormalizeTicks(sections, ticked[], changedIndex)` only clears any tick on a docked
  row, the tail or an always-excluded row (pure, tested).
- `SelectionToChoice(sections, ticked[])` maps ticked rows to a `RouteTrimChoice` or a refusal.
  Only the rows with a box count: the ticked ones must be an unbroken run among them (a docked row
  between two ticked legs is no gap; a ticked docked row or tail is refused). First ticked row:
  the launch leg (or the flight leaving a mid-tree Default origin) = Default; another `Flight`
  row = Stop start at the depot that flight DEPARTS from (the docked row before it, drawn as
  "Start depot: <depot>"; refused with a sentence when that depot cannot start a route: no load
  there, a grapple, nothing delivered after the clamp); the `Mining` row = Harvest. The END is the
  stop the last ticked leg arrives at; when that is the last stop of the recording the END choice
  is null. A selection whose last ticked row is `Mining` or a leg with no stop is refused. Reasons
  are short player sentences (shown in the window's hover strip).
- `Preview(route, choice)` runs the analysis and `RouteBuilder.BuildRoute` into a scratch `Route`
  (no store write) and returns origin, stops with clamped manifests, transit, and what is no
  longer delivered compared with the Default run.
- `Apply(route, choice)`: refused unless the route is Paused, not Send-armed or Pause-armed, with
  no run under way (the backend predicate behind `LogisticsRoutePresentation.IsRunInFlight`), not
  dormant, its source tree effective and its proof current, and (when linked) the round-trip link
  still valid for the new origin and destination (else `trim-breaks-link`: unlink first). It
  builds the scratch route, then copies the DEFINITION fields onto the stored route and keeps the
  IDENTITY and RUNTIME fields (id, name, priority, cadence multiplier, run counters, history,
  link, created UT). Endpoint part adoption (`Add docked modules`) is kept for endpoints that
  remain and dropped for endpoints that leave. The route stays Paused; its clock (epoch, next
  dispatch, loop anchor) is re-derived on the next Activate or Send as for a new paused route.
  One `RouteEventLog` row `Trimmed` (additive kind) records the new start and end for the Route
  History. A reflection test classifies EVERY `Route` field as Definition, Identity or Runtime
  (unclassified field = red), so a field added later cannot be silently left stale by a trim.
- Trimming back to everything ticked restores the Default route byte-for-byte in its definition
  fields (test).

### 2.2 Stop start: eligibility

Window W is offered as a start when all hold:

1. W is a completed DockingPort window (same test as `IsSupportedMidTreeDockedOrigin`: undock
   precedes the next dock). Grapple windows are never a start (claw design 4.1).
2. W has endpoint proof and a non-empty load manifest (resource or inventory).
3. A committed tree exists and at least one later window keeps a non-empty delivery after the
   provenance clamp (2.3).
4. W is not already the Default origin (no duplicate option).

Windows before W are dropped from the run: their deliveries and pickups do not happen in the loop.
W's own delivery side (a mixed window) is dropped; only its load counts.

### 2.3 Provenance clamp (R2)

Pure function over the windows at and after the start, in DockUT order, per resource name and per
inventory payload kind key:

```
originPool = W.load                       (Stop start; empty for Harvest start)
otherPool  = 0
for each later window S in order:
    otherPool += plausible harvest between previous point and S.DockUT   (only with harvest data)
    otherPool += S.load                    (a pickup at S; S's own debit is unchanged)
    d  = S.delivery
    d' = min(d, originPool + otherPool)    (draw originPool first)
    originDraw += drawn from originPool
    S.delivery = d'
```

- A stop left with no delivery and no load is dropped. If the LAST stop drops, the span end is the
  last remaining stop's dock. If no delivery remains, the option is not offered.
- Stop start: `CostManifest` = originDraw (never more than the witnessed load; transit fuel stays
  free, the existing docked-origin contract). Pickup stops keep debiting their witnessed load.
- Harvest start: `CostManifest` empty; deliveries are clamped to plausible harvest after T plus
  later loads. This reuses `ClampDeliveriesToPlausibleHarvest` semantics (one budget across stops,
  plausibility margin and edge slack unchanged).
- Default start: unchanged. The KSC launch stays free. The existing non-KSC P2b route keeps its
  rule (origin pays the delivery manifest): only explicit choices use the clamp.
- The clamp REPLACES the gain-check rejects for explicit starts: an untracked gain or a flow that
  does not close is simply not delivered. It never invents cargo: every delivered unit is at most
  the recorded delivery and at most what was witnessed coming aboard after the start.

### 2.4 Harvest start: the contributing window (R3)

Inputs: harvest windows on the source-path recordings (non-cheat, StartUT before the last dock,
not opened while docked inside a connection window).

```
needed = resource names delivered at the stops (before the clamp)
repeat until no change:
    for each window H with a positive plausible delta for a resource in needed:
        mark H contributing; add H's consumed resources (negative deltas) to needed
T = min StartUT over contributing windows
```

- ElectricCharge is never in `needed` and never pulls a window in (a fuel cell at ascent must not
  move T to the launch). Use the resource filter the route manifests already apply if one exists;
  otherwise exclude ElectricCharge by name and pin it with a test.
- Offered only when at least one contributing window exists and at least one delivery survives the
  clamp.
- Cargo windows with DockUT < T are dropped.
- A window opened at recording start on a later chain piece (rails entry, reload) continues the
  same mining: T is the earliest contributing window in time order across the source path. Bridged
  boundary gains (D5) count only when both legs are at or after T.

### 2.5 Span, trim and ghosts

- Stop start: P2b plumbing. `spanStartUT = W.UndockUT`, `RecordedOriginUndockUT = spanStartUT`,
  start exclusion keys from `ComputeStartExcludedIntervalKeys`, `TryComputeSelectionSpan` check.
  New for launch-rooted trees: vessels that separated from the transport BEFORE the start (dropped
  stages, a transfer stage left in orbit) are excluded whole, whatever their end UT, so the loop
  draws only the vessel that carries the cargo from the start plus anything that separates from it
  after the start. The legacy P2b (Default on a non-KSC root) keeps its fail-closed behaviour.
- Harvest start: T is not a structural boundary (interval keys exist only at separations and
  dock / board merges). New sparse `Route.SpanStartFloorUT` (default -1). The route's backing
  mission carries it as a non-persisted `Mission.SpanStartFloorUT`; the loop unit builder clips
  every member window to start at or after it and drops members that end before it (one small
  helper beside the existing end clip in `MissionLoopUnitBuilder`). Player missions never set it.
  Intervals ending at or before T and pre-T offshoots are also excluded structurally.
- The ghost appears at T in its recorded state: landed, drills out, converters running (R4). The
  part-event cursor catches up from 0; one-off FX (decouple puffs, explosions) of events before T
  must not fire at spawn. Verify, and fix in the spawn path if they do.
- `TransitDuration = lastDock - spanStart`; `DispatchInterval = N x TransitDuration`; epoch, next
  dispatch and loop anchor from the span start, as P2b.

### 2.6 Persistence (additive, no format bump)

`Route`: `StartKind` (sparse, omitted for Default), `SpanStartFloorUT` (sparse, -1), plus the
existing `RecordedOriginUndockUT`, `IsHarvestOrigin`. `RouteCodec` reads missing keys as defaults.
`Route_EveryFieldRoundTrips` covers new fields by reflection. No `FormatGolden` folder changes.
Mirror the new clock field in `RouteLoadReconcile.ClockDefinitionMatches`,
`ComputeAutoExcludedNewIntervalKeys` (M-MIS-9 start prong) and `RenderCompositionManifest`.

### 2.7 UI: the Trim button and the Trim window (R9)

Built after the owner has seen the mock (R9, R10, R11 are his changes to it; R15 of 2026-12-13
replaced R11 and renamed the rows).

- Create mode (R10): `Create route` on a candidate row opens the window titled `Parsek - Create
  Route: <default name>` with every leg ticked, a `Route:` result line, and
  the buttons `Create Paused`, `Create and Activate`, `Cancel`. It replaces the
  `ParsekLogisticsCreateRouteConfirm` dialog: remove the dialog, its `raise popup=createroute`
  seam row and its design-gui-inventory row in the same PR (22 dialogs -> 21), and keep the
  summary facts the dialog showed (origin, destination, cargo, picks up, transit) in the result
  lines.
- Route detail block (`LogisticsWindowUI.Detail.cs`): a new full-width single `Trim...` on its own
  line under `Log` (both modes; `Add docked modules` and `Link round-trip...` move down one line). Greyed
  with its reason on hover when Apply would be refused for a standing reason (`Pause the route to
  trim it`, `A run is under way; trim after it has delivered`, `The mission this route was built
  from no longer exists`). Hover otherwise: `Choose which part of the recorded flight this route
  repeats.`
- Window `Parsek - Trim Route: <route>` (`UI/RouteTrimWindowUI.cs`, in the log-table chrome
  `LogTableWindowFrame`: header row, body box, hover strip). Columns `Use` (checkbox), `Section`,
  `Starts`, `Takes`, `Cargo`. Rows are `RouteTrimService.BuildSections`, each leg named by what it
  does where it arrives (R15): `Launch from <site>, load by docking at <depot>`, `Deliver by docking
  at <depot>`, `Deliver and load by docking at <depot>` (`by grappling <vessel>` for a claw), `From
  <depot>, ...` / `Mining, then ...` for a depot or harvest Default origin, `Fly to the mining site`
  for the part before a mining stretch, `Load by mining on <body>` (`makes ...`); a leg's Cargo cell
  is what it loads and delivers there. Grey lines with no box: `Docked at <depot>` (`waiting time`;
  `Start depot: <depot>` / `gives <cargo> each run` above the first ticked leg of a stop start, when
  that leg can start a route) and
  `After docking at <depot>` (`always left out: a route ends at its last dock`).
- Under the rows: `Now: <from> -> <to>. Delivers ... One run takes ...` (with `, <time> of it docked
  at <depot>` / `at stops` while a run still waits at a middle stop, R15; counted over the docked
  rows inside the previewed route's real span, `SpanStartUT` to `SpanEndUT`, so an end the
  provenance clamp derives before the last ticked leg leaves the later docks out), `After trim: ...` (the
  preview, green label), and one amber line naming cargo that is no longer delivered or, for a
  mining start, that the ghost shows the miner working. An invalid selection replaces `After
  trim:` with the refusal sentence and greys `Apply`.
- Buttons `Apply` and `Cancel`. Apply calls `RouteTrimService.Apply`, closes the window and posts
  no screen message (the route row, the detail block and the Route History show the result).
- One window at a time; it closes when its route is deleted, goes dormant or leaves Paused. Hidden
  in a Mission Rewatch edit lock like the other per-save edits (PR 3139).
- Docs in the same PR: `.claude/CLAUDE.md` exception + `cp .claude/CLAUDE.md AGENTS.md`,
  `docs/dev/design-gui-inventory.md` (14 windows, the detail block line order), the user guide,
  `TooltipEchoBudgetTests` / `LogisticsWindowUISourceFiles.SplitFileNames` for a new partial,
  `ParsekUiScale` window host rules, the seam's `UiAction` window table and its hlib mirror.

### 2.8 Automation seam

`RouteCommand` gains two actions, and `action=create` gains the optional `start=` / `end=` args (absent = today):

- `action=trim route=<id> start=default|stop:<n>|mining [end=<n>]` (n = 1-based index among the
  cargo windows of the Default analysis in DockUT order). Calls `RouteTrimService.Apply`. Refusals:
  `trim-arg-invalid`, `trim-not-eligible`, `trim-route-not-paused`, `trim-run-in-flight`,
  `trim-source-missing`, `trim-breaks-link`. OK payload: `start=`, `end=`, `spanStartUT=`,
  `spanEndUT=`, `stops=`, `transit=`.
- `action=sections route=<id>` (read-only): one line per section with kind, window, startUT,
  canStart, canEnd.

Update the hlib mirrors (`GuiCensusSeamVerbTests` reads `TestCommandRouteCommand.cs`
`KnownActions`) in the same commit.

## 3. Edge cases and their handling

Cargo

- C1 Ship arrives at the start depot with cargo from Kerbin: ignored (R2); delivery clamped to the
  depot's load.
- C2 Depot loaded more than was delivered (fuel burned on the way): depot debited only what is
  delivered; transit fuel free (existing docked-origin contract).
- C3 Mixed start window (loads and delivers at W): W's delivery dropped.
- C4 Later pickup stop: its load joins the pool at its dock; it debits its witnessed load as today.
- C5 Origin and a later pickup are the same vessel: keep today's per-provenance gating
  (todo ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW, item a); add a test.
- C6 Every stop is the origin vessel itself (load, undock, redock, unload): not offered.
- C7 Inventory cargo (stored parts): same clamp per payload kind key.
- C8 Miner launched with full tanks, mines, delivers more than it mined: clamped to plausible
  harvest after T (R2).
- C9 Ore mined then refined on the same ship: window deltas net out per resource; the closure of
  2.4 walks from the delivered fuel back to the drill window, so T is the first drilling.
- C10 Fuel cell or science lab running during ascent: never contributing (2.4).
- C11 Cheat windows (`FreeInputsCheat`): excluded, as today.
- C12 Mining while docked to an endpoint (composite vessel): not the transport's harvest; excluded.
- C13 Separate miner and refinery (R5): the ore route is a Harvest start delivering Ore to the
  refinery; the fuel route is a Stop start at the refinery. The refinery converts only while
  loaded: stock `BaseConverter.GetDeltaTime` (KSP 1.12.5, Assembly-CSharp) takes
  `min(now - lastUpdateTime, ResourceUtilities.GetMaxDeltaTime())` per physics frame and advances
  `lastUpdateTime` by it, default cap `ResourceGameSettings.defaultMaxDeltaTime = 21600` s, so a
  refinery left switched on catches up when the player next loads it and does nothing while
  unloaded. The fuel route's all-or-nothing source gate holds it until the refinery has the fuel.
  Parsek does not simulate the refinery (design 19.4 M2 non-goal). Resolved by R13: keep the stock
  rule. Note the cap is per step: each physics frame advances `lastUpdateTime` by at most 6 hours,
  so a loaded refinery works through a longer absence in 6-hour steps as far as inputs and storage
  allow (decompiled `BaseConverter.GetDeltaTime`); the player wording is design 5.6.

Timing

- T1 Launch-site rotation constraint must drop out when the launch member is trimmed off; verify
  the periodicity extraction reads only the trimmed members.
- T2 Station orbit gate with two outside stations (start depot and destination): hold when either
  is off its recorded orbit; verify against the existing P2b orbital shuttle behaviour and keep
  one rule.
- T3 Inter-body routes starting in a parking orbit: the re-aim path (`BuildLaunchSideKeepOneCuts`,
  arrival hold) must not assume a launch member. If the unit cannot be built for a choice, the
  preview refuses it (dry-build the loop unit in `Preview` for non-Default choices only).
  BUILT 2026-12-21 (`Logistics/RouteTrimService.LoopProbe.cs`): the unit of a parking-orbit
  start does build (re-aimed, or on the flat interval when the transfer cannot be, as the
  untrimmed route does), so it stays offered. Refused, `trim-loop-not-buildable`: a loop with no
  member, and a loop that ends before a stop's dock (the builder accepts an end up to 1 s short,
  `RouteLoopClock.IsDockUTInSpan` does not, so that stop would never be delivered to).
- T4 Cadence: N x TransitDuration of the trimmed span; the stepper only lengthens.
- T5 Mining time, pauses and hops are inside the loop (R3). No waiting cuts in this build.
- T6 A window straddling an optimizer cut: stays whole on the half holding its StartUT (step A).
- T7 Recordings committed before step A have no harvest windows after a cut: no mining start
  option for them (committed recordings are immutable).

Ghosts

- G1 Stop start: ghost appears at the undock beside the depot; the docked stretch is not drawn.
- G2 Harvest start: ghost appears landed and mining (R4); no FX burst at spawn.
- G3 Pre-start offshoots excluded whole (2.5); post-start separations still drawn.
- G4 Watch / Go to (PR 3175) follow the trimmed span.
- G5 Map presence, CommNet relay and loop unit signature read the same trimmed windows.

Lifecycle

- L1 Default byte-identity: pins `AnalyzeTree_KscOrigin_ShuttleShape_AdmittedByteIdentical`,
  `Build_KscRooted_OriginUndockUTStaysDefault`, every RVR / IR / H / MINE lane.
- L2 One route per tree stays. A promoted tree offers no further candidates.
- L3 Stale window: Apply re-runs the analysis; a choice that is no longer eligible is refused
  (`trim-not-eligible`, logged) and the route is left untouched (Apply is all-or-nothing: the
  scratch route is built completely before any stored field changes).
- L3b A trim never runs while a run is under way, so no in-flight cargo is re-priced; counters and
  the Route History keep the old runs as they were recorded.
- L3c Rewind / F9 across a trim: the trim lives on the in-memory route, which every in-session
  load (F9, a stock revert, a rewind, a Re-Fly start) keeps, so the trim survives it; the reconcile
  only resets the loop cursors when the save's clock definition differs. A cold load reads the
  route from the save, trimmed or not (no ledger rows, logistics has no money).
- L3d Round-trip link: re-validated in Apply (2.1).
- L3e `Add docked modules` adoption survives for endpoints that remain (2.1).
- L4 Source refs: every recording from the tree root to the last dock stays a source (a Re-Fly of
  the launch still changes what followed), plus the origin carrier, as P2b.
- L5 Rewind, load reconcile, dormant routes: unchanged rules; the new clock fields join the
  clock-definition comparison.
- L6 Docked-forever ship (R7): no route; near-miss clause names the missing undock. Check the
  existing clause text first and reword only if it does not say so.
- L7 Round-trip link: unchanged.
- L8 Performance: nothing new runs in the 1 Hz candidate poll (since 2026-12-22 it also looks for a
  part of each refused flight, at most 60 choices and 4 dry builds a poll, and remembers the answer;
  design 6.8). Sections are built when the Trim
  window opens (and on the seam call); a preview runs once per checkbox change, in Quiet log mode.
- L9 Logging: one Diag line per option verdict; build logs the start kind and span start.

Later, now in 1.0.6 (owner 2026-12-16, todo ROUTES-FINISH-1-0-6 C5): waiting cuts (not built, no plan
yet); a candidate that is eligible only when trimmed (built 2026-12-22). (Trimming at creation was built in Step D, R10 /
R12.) "Waiting cuts" is option D of the owner's 2026-12-12 trim analysis (decision 6, then "later"):
docked and landed waits inside a loop collapse automatically, orbit waits are cut in whole station
orbits, and it could later shrink a mining wait to its real drill time. That is largely the instant
docks work (todo ROUTE-DOCKED-TIME-IN-RUN, `plan-route-instant-docks.md`, todo item A4) by another
name, so the two should be planned together (proposed 2026-12-19, not an owner ruling).

Open points (from the 2026-12-12 trim build, not owner rulings, nothing decided):

- `PadAlignLaunch` snaps the launch to the launch body's day even when no ascent is left in the
  trimmed span.
- A Default-start END at a pickup-only stop is accepted.

## 4. Build steps

Each step is one PR: Opus builder in a sibling worktree, `scripts/cloud-test.sh` green, one
clean-context Opus review (merge-blocking problems only), CI green, then auto-merge. CHANGELOG,
todo and design docs move with each commit (`.claude/CLAUDE.md`).

- Step A, harvest windows survive optimizer cuts (revise D13): partition `RouteHarvestWindows` by
  StartUT at a split like connection windows; `RouteRunManifest` stays voided, so the Default
  analysis of a cut tree is unchanged (legacy path). Check `CanAutoMerge`, the tail trim reader,
  the proof hash and the split-rule-v4 path. Independent of every other step.
- Step B, trim core, no UI: `RouteStartChoice` / `RouteTrimChoice`, the Stop start on any tree
  (2.2, 2.3, 2.5), `RouteTrimService` (sections, selection, preview, apply), codec keys, the
  `Trimmed` history row, seam `action=trim` / `action=sections`, xUnit. Default untouched. The END
  choice is a separate commit. New in-game tests go in a NEW category so the pinned Logistics
  batch tallies do not move (regenerate `docs/dev/flight-profiles.md`).
- Step C, mining-site start (needs A and B): 2.4, `SpanStartFloorUT` and the member clip,
  harvest-origin build, the `Mining` section row, ghost spawn check.
- Step D, the Trim window and button (2.7) after the owner approves the mock; near-miss wording
  for R7; user guide; design-gui-inventory; CLAUDE.md exception.
- Step E, lanes on the PC: `RVR-22-rover-relay-c-depot-start` on `rover-relay-c-recorded`
  (create, `action=trim start=stop:1`, dispatch, depot B debited, depot A credited by the clamped
  amounts); a runway-launched miner rover lane for the mining start (live-recorded host, modelled
  on MINE-5b). Dry-check every log pattern against a sample line before the first flight.
- Step F, design docs (`docs/parsek-logistics-supply-routes-design.md` 0.3, 0.8, 5, 19.2 to 19.4;
  missions design for the span floor), PDFs, final Fable review of all PRs. Docs BUILT 2026-12-13
  (branch `claude/route-trim-docs`): logistics 0.3 (the segment is the player's choice), 0.8 (the
  launch -> dock limit lifted), 5.1 / 5.4 (the Create Route window is the create flow, R12), new 5.6
  (the player story: starts, ends, what cargo counts, what the ghost draws, the pauses, the
  refinery rule R13), 19.2.1 / 19.2.2 / 19.2.4 (trimmed starts in the provenance model, clamp not
  reject), 19.3 row 9, 19.4 (M2 non-goal reaffirmed, the post-M6 loop trim entry); missions 6.1
  (route-owned runtime fields, the span floor), 7.3 (member clip, signature), edge case 17, status
  row; user guide (mining start, cargo rule, start-station pause, refinery rule). Owed: ~~the PDF
  rebuild on the PC~~ (done, #3223 / #3237) and the final review (still owed 2026-12-19: todo
  ROUTES-FINISH-1-0-6 D1, before the C5 work builds on the trim).

## 5. Test plan (xUnit, by step)

Step B: sections on the KSC shuttle shape (launch leg, stop, flight, stop, tail), on a
single-delivery KSC tree, on a three-stop tree and on a non-KSC P2b tree; selection truth table
(gap, bad first row, bad last row, all ticked = Default); clamp truth table (C1 to C7);
apply refusals (Active, Send-armed, run under way, dormant, source missing, link broken);
apply then re-apply Default restores the definition fields; the field classification gate;
`Build_StopStart_*` mirror of the nine `Build_MidTree*` cells on a launch-rooted tree with a
dropped stage and a parked transfer stage; codec round trip of the sparse keys; seam arg parsing
and refusals; Default byte-identity cells re-asserted with an explicit `Default` choice.

Step A: split a recording with harvest windows before, after and across the cut; windows land by
StartUT; run manifest still voided; merge refusal and tail trim unchanged; v4 commit pass on a
launch-land-mine-ascend synthetic keeps the windows.

Step C: closure truth table (C8 to C12); T across chain pieces; member clip at T; harvest-origin
build from a KSC-rooted tree; Default on the same tree still KSC-free and unclamped.
