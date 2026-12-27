# Plan: repeated docking at one supply route stop (todo ROUTES-FINISH-1-0-6 item A7)

Status 2026-12-19 (main 12cd82b): PRs 0, 1, 2, 2b, 3 and 4 DONE, merged as PR #3297 (as built:
`docs/parsek-logistics-supply-routes-design.md` 5.5.1). PR 6 DONE as PR #3296 (todo
ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY; the default depot origin pays the clamp's draw over every stop,
read over the visits; its lane is owed, todo ROUTES-FINISH-1-0-6 B12: no fixture has a depot and two
delivering stations). PR 5 DONE as PR #3311, flown green on the PC on 2026-12-18: the fixture
`bdock-redock-transfer-recorded` from RDK-0 `2026-12-18_2039`, RDK-1 `2026-12-18_2053` and RDK-2
`2026-12-18_2008` (as built: Ore 75 / 30 on `station-pair-lko`, net 45; see PR 5 below). Index:
`docs/dev/supply-routes-index.md`. Found while building PR 6
(filed by #3296): ROUTE-VISIT-ORIGIN-REDOCK-SPAN (a mid-tree depot origin with two docks built no
route; fixed 2026-12-21) and ROUTE-VISIT-EARLY-DOCK-RENDER (a skipped dock before the first stop may not render like a
middle stop).
Not built from this plan: the fold of a re-dock into a START-DOCKED (M1) origin (it stays a stop at
the depot, as before). D6 was ruled 2026-12-20 and built 2026-12-22 (end of section 6). Written as analysis and plan, rev 1, 2026-12-17. The four owner questions were answered on
2026-12-17 (section 7). The analysis was read on main `b7fad44`; nothing in it was run (see the
evidence tags). A line number below is that commit's.

The owner's note (2026-12-17): "for routes we will have to analyze the case in which a player
repeatedly docks and undocks; these have to probably be merged into a single event with unified
transfer inventory".

How to read the evidence tags:

- `[test]` an existing committed xUnit test pins the behaviour (green in CI; not run in this pass).
- `[lane]` a harness lane recorded as live-proven in `docs/dev/autotest-status.md` (not flown in
  this pass).
- `[scan]` a read-only scan of the committed fixture saves, run in this pass.
- `[read]` read from the source at the cited file and line; NOT run. The cloud build was not
  available (no `/workspace/ksp-refs`, the private clone was refused twice), so no scratch test was
  written and no test was run. Every `[read]` claim is "read, not run".
- `[doc]` a statement of a repo document (a decompile fact recorded there, or an owner ruling).
- `[unverified]` a stock-game assumption nobody in this pass checked.

Source paths are relative to `Source/Parsek/` unless they start with `docs/`, `harness/` or
`Source/Parsek.Tests/`.

## 1. Summary

1. Today every dock/undock pair is its own cargo window and its own route stop. Nothing is merged
   at capture or at analysis. Two docks at one station make a route with two stops at that station.
2. The worst outcome today is a refusal: one dock where nothing moved (a bounce, a re-seat, a
   changed mind) makes the WHOLE flight ineligible with "No delivery", even when another dock at
   the same station moved cargo. An existing test pins this.
3. Cargo is counted gross, not net: put 100 in, take 40 back becomes "deliver 100, then pick up
   40". The station must have room for 100, and the 40 taken back vanishes unless a later stop
   takes it.
4. The looped ghost replays the undock/redock stretch on every run, and (read, not run) the
   station's own recorded leg between the undock and the re-dock is drawn as a ghost on top of the
   real station.
5. The owner's hunch is right in substance, with one correction: merge at ANALYSIS time, never in
   the recording. Recordings stay as flown; the route layer folds consecutive docks at the same
   vessel into one "visit".
6. Recommended rule: one visit = consecutive cargo windows at the same vessel with no other vessel
   and no mining between them. The visit moves the NET of its docks, fires at its FIRST dock, and
   as a route start begins at its LAST undock. A real A, B, A trip stays three stops.
7. No save format change, no stored hash change, no new UI. Existing routes keep their stored
   shape; only newly built or re-trimmed routes use visits (owner decision 4).
8. Adjacent finding (read, not run, needs a test first): a route that starts at a depot and has
   more than one stop debits the depot only for the FIRST stop's delivery. Repeated loading docks
   make this easy to hit. The visit fold removes the same-depot case; the general case is its own
   fix.
9. No committed fixture holds two COMPLETE cargo windows at one vessel `[scan]`, so a new recorded
   fixture and lane are part of the plan (lane SD-1's re-dock mission is the base).
10. The owner's decisions of 2026-12-17 are in section 7: one stop, all its cargo at the first
    dock; the net total; only another dock or mining ends a visit; a dock that moved nothing at
    another vessel is ignored; existing routes stay as they are. Everything else is settled by
    earlier rulings (section 8) or is engineering.

## 2. What happens today

### 2.0 The mechanism (applies to every shape)

Capture:

- A dock (`onPartCouple`) creates a merged child recording and ONE `RouteConnectionWindow` on it:
  `ParsekFlightSplitBrancher.cs:1110-1185`, `mergedChild.RouteConnectionWindows = new List<...>
  { window }` `[read]`. The TRANSPORT side is the vessel being recorded at the couple
  (`stoppedRecorder?.CaptureAtStop?.VesselSnapshot`, line 1112); the ENDPOINT is the partner.
  The window id is `dock-<dockUT>-target-<targetPid>` (`RouteProofCapture.BuildWindowId`).
- An undock completes "the latest incomplete window" on the recording that is active at the
  undock, and only for a real Undock branch: `ParsekFlightSplitBrancher.cs:351-357`,
  `RouteProofCapture.cs:2697-2729` `[read]`. A decoupler or a joint break never completes a window
  (comment at `ParsekFlightSplitBrancher.cs:341-350`, design 19.2.2).
- Completion needs the two post-undock halves to separate the recorded transport part set from the
  recorded endpoint part set (`RouteProofCapture.cs:2743-2759`); otherwise the window stays
  incomplete with a Warn `[read]`.
- A window stores four corners (dock/undock x transport/endpoint) for resources and stored parts.
  What moved is the corner difference: delivery = min(endpoint gain, transport loss), load =
  min(endpoint loss, transport gain), per resource (`RouteAnalysisEngine.cs:1905-2032`) `[read]`.
  So opposite flows INSIDE one docked stretch already net; flows in DIFFERENT docks never do.
- After the first undock the station half is a background member of the same tree, so a re-dock is
  a Dock branch point with TWO parents `[lane]` SD-1-same-tree-redock (live-proven 2026-09-24,
  `docs/dev/autotest-status.md:3218`; stock ports do re-dock in one flight).

Analysis:

- `AnalyzeTree` collects every COMPLETE window on the active leaf's ancestor recordings (all
  parents of every branch point), sorts by dock time, and rejects only duplicate or NaN dock times
  (`RouteAnalysisEngine.cs:361-423`, `2509-2576`) `[read]`.
- `AnalyzeWindows` (`RouteAnalysisEngine.cs:595-711`): build per-window manifests, drop empty
  GRAPPLE windows, check endpoint proof, resolve a mid-tree docked origin, run-level gain check,
  `CheckWindowDirections`, flow closure, then `BuildStops`: ONE stop per window
  (`RouteAnalysisEngine.cs:1395-1419`) `[read]`.
- `RouteBuilder` copies stops 1:1; each stop fires at its own recorded dock phase; the run is
  [start .. LAST stop's dock] (`RouteBuilder.cs`, design 19.4 M4a) `[read]`.
- Nothing compares two windows' endpoints to decide "same stop". The only same-vessel helper is
  `RouteAnalysisEngine.IsSameEndpointVessel` (`RouteAnalysisEngine.Trim.cs:382-387`: root part id
  when both known, else vessel pid), used by the trim path only.

Existing routes are stored as built. Analysis runs at candidate listing, creation, the Trim window
and Trim Apply only (`RouteCandidateFinder.cs:206,334`, `RouteCreationService.cs:124`,
`RouteTrimService.cs:155,440-480`, `RouteTrimService.Apply.cs:112-116`); nothing re-analyses a
route on load `[read]`.

### 2.a Dock, transfer, undock, re-dock on the same port, transfer, undock, leave

- KSC start: eligible. The route has TWO stops at the same station; stop 1 delivers window 1's
  amount at dock 1, stop 2 delivers window 2's amount at dock 2 `[read]`; the two-stop shape for
  two windows is pinned by `AW_KscTwoWindowTree_StopAndScalarFields`
  (`Source/Parsek.Tests/RouteAnalysisEngineTests.AnalyzeWindows.cs:478`) `[test]` (that test's two
  windows share one synthetic endpoint, pid 9001, so it IS this shape).
- The run ends at dock 2, so every cycle replays the docked stretch of dock 1 and the
  undock/redock flight. The Trim window lists: launch leg, a grey docked row, a second "flight"
  leg from the station to the same station carrying window 2's cargo, then the tail
  (`RouteTrimService.cs:207-216`) `[read]`.
- The dispatch capacity check sums both windows against the one station (gross):
  `LiveRouteRuntimeEnvironment.cs:478-549` `[read]`.
- Route History writes a row per stop firing (`RouteEvent.RouteStopIndex`,
  `RouteEvent.cs:98`) `[read]`.
- Station timing is not disturbed: a two-parent re-dock is not a "foreign dock"
  (`Missions/StationPhaseLock.cs`, `FindForeignDocks` requires one parent) `[read]`.
- Visual defect D3 (section 3) applies.

### 2.b Second dock on a different port of the same station

Same as 2.a. A window carries no port identity; the endpoint is the vessel `[read]`. The recorded
part sets are the same two vessels' parts, so nothing distinguishes the port. The only difference
is where the ghost sits on the station.

### 2.c Bounce or re-seat docks with no transfer, then the real dock

- The whole flight is REFUSED with `NoDeliveryManifest` naming the empty window:
  `RouteAnalysisEngine.cs:1082-1093` `[read]`, pinned by
  `AW_KscRun_EmptyFirstDockWindow_NotExempt`
  (`Source/Parsek.Tests/RouteAnalysisEngineTests.AnalyzeWindows.cs:457`) `[test]`.
- The same check runs for an empty window AFTER the real one (the loop covers every index)
  `[read]`.
- Exempt today: an empty GRAPPLE window (dropped as a structural grab) and the first window when
  it is the mid-tree origin (`AW_MidTreeOrigin_ParkedEmptyOriginWindow_Eligible`, same file, line
  433) `[test]`.
- A dock that moved only ElectricCharge, IntakeAir or an undefined resource counts as empty
  (those are excluded from manifests) `[read]`.
- In a trimmed (stop start) run the same check runs before the provenance clamp
  (`RouteAnalysisEngine.Trim.cs`, `CheckWindowDirections(built, midTreeDockedOrigin: true, ...)`),
  so only the start window is exempt `[read]`.
- Design 10.9 states "No cargo transferred during connection: validation fails" for the
  single-dock case. With several docks it kills a valid route, and it contradicts the direction of
  ruling O7 (section 8).

### 2.d Opposite-direction transfers across docks

- Load 100 in dock 1, take 40 back in dock 2: two stops; stop 1 delivers 100, stop 2 PICKS UP 40
  from the same station `[read]` (a later pickup at an already used depot staying its own stop is
  pinned for the trim path by `Analyze_StopStart_LaterPickupAtTheSameDepot_StaysAPickupStop`,
  `Source/Parsek.Tests/Logistics/RouteTrimTests.cs:443`) `[test]`.
- Consequences per run: the station needs room for 100, not 60; a depot origin is debited for 100
  (or less, see D2); the 40 picked up rides the ghost and is delivered nowhere unless a later stop
  takes it. Net effect on the world: station +60, 40 destroyed. Conservative, never free cargo,
  but not what the player did.
- Delivery in dock 1 and pickup of another resource in dock 2: two stops, one per direction. One
  stop can already hold both directions (a single window with both passes;
  `MixedPickupDelivery` now fires only for an unwitnessed stored-part gain,
  `RouteAnalysisEngine.cs:1043-1066`) `[read]`.
- The run-level gain check passes: gains are measured at the LAST window against the run start,
  covered by harvest plus the load summed over all windows (`RouteHarvestAnalysis.cs`,
  `ComputeFullRunGains`) `[read]`.

### 2.e A real A, B, A itinerary

Three stops. The trim case (start at B, dock A, re-dock B) is pinned by
`Source/Parsek.Tests/Logistics/RouteTrimRedockStartDepotTests.cs` `[test]`. This must stay three
stops; the line is "another vessel's cargo window lies between the two docks at A".

### 2.f The composition changes between docks

- A module left behind at the station (a part of the recorded transport set stays on the station
  side): the undock halves no longer separate the two recorded part sets, so the window is NEVER
  completed (`RouteProofCapture.cs:2743-2759`, Warn "split snapshots do not separate") and that
  dock is invisible to analysis `[read]`. If it was the only dock, no route.
- A module taken from the station (an endpoint part leaves with the ship): same failure, mirror
  direction `[read]`.
- A part added or removed by EVA construction that does not cross the seam: the window completes
  with a "part-set drift" Warn and the cargo is counted over the originally listed parts
  (`RouteProofCapture.cs:2882-2925`) `[read]`.
- After such a change the NEXT dock records fresh part sets from the pre-couple snapshots, so
  window 2's sets can differ from window 1's `[read]`. Any merge that subtracts window 1's dock
  corner from window 2's undock corner would be wrong here. This rules out corner-to-corner
  merging (section 4).
- A different half re-docks (the player flies the STATION half back onto the ship): the window's
  roles flip, because transport = the vessel being recorded at the couple
  (`ParsekFlightSplitBrancher.cs:1112`). Nothing in the analysis checks that two windows share a
  transport (`grep TransportPartPersistentIds` in `RouteAnalysisEngine*.cs` finds only the harvest
  start path) `[read]`. What the analysis then does (a refusal on the gain check, or a stop whose
  endpoint is the ship itself) is NOT traced; see D6. The repo records that stock can leave focus
  on the partner half after an undock (`docs/dev/dock-undock-recording-structure.md:281`,
  "measured 2026-09-03 ... KSP held focus on B") `[doc]`, so this is reachable in ordinary play.
- "Add docked modules" (endpoint part adoption) is keyed by the endpoint, and the endpoint's
  recorded part set is already the UNION of every window that docked to it
  (`RouteEndpointPartScope.cs:613-664`) `[read]`. Two stops at one station already share one part
  scope; a merge changes nothing there.

### 2.g Claw grapple and release, repeated

- An empty grapple window is dropped as a non-stop; a cargo-bearing one is a stop; a grapple
  window is never an origin or a start (`RouteAnalysisEngine.cs`, `DropEmptyGrappleWindows`,
  `IsSupportedMidTreeDockedOrigin`; `docs/dev/design-logistics-claw-producer.md` 4.1) `[read]`.
  So repeated empty grabs are already harmless; repeated cargo grabs are separate stops like 2.a.
- The claw cannot re-grab until it has moved 1 m away
  (`docs/dev/research/claw-grapple-coupling-internals.md:113`) `[doc]`.

### 2.h Repeated docks at the origin, a middle stop, the destination; a mining start

- Destination (last stop): 2.a. The run ends at the LAST dock.
- Middle stop: each dock is a middle stop; the middle-stop station ghost render handles each on
  its own (`RouteBackingMission.cs`, `ComputeIntermediateStopRender`) and D3 applies between them.
- Origin, default start, tree starts undocked away from KSC ("mid-tree docked origin"): the FIRST
  window is lifted as the origin; a second loading dock at the same depot becomes a PICKUP STOP at
  the route's own origin (`IsSupportedMidTreeDockedOrigin`, `RouteAnalysisEngine.cs:1439-1461`)
  `[read]`. Cargo accounting is then wrong, see D2.
- Origin, recording starts docked (M1 proof): the origin is bound at the first undock; a re-dock
  to the same depot is a window, hence a pickup stop at the origin, same as above `[read]`.
- Origin, trimmed stop start: the chosen window is the origin and a later loading dock at the
  same depot stays a pickup stop `[test]` (RouteTrimTests line 443). Choosing the SECOND loading
  dock as the start loses the first dock's load under ruling R2 (only cargo taken on after the
  start counts) `[read]`.
- All windows at one vessel on a mid-tree run (load at a depot, re-dock, put it back): today an
  eligible route from the depot to the same depot `[test]`
  (`AW_MidTreeOrigin_ParkedEmptyOriginWindow_Eligible` has exactly this synthetic shape).
- Mining start: the harvest start path anchors on the LAST window's transport part set
  (`RouteAnalysisEngine.HarvestStart.cs:348`) `[read]`. Repeated delivery docks after mining are
  separate stops like 2.a. Mining BETWEEN two docks at one station is two deliveries whose second
  part did not exist at the first dock; this matters for the merge rule (section 5.1).

### 2.i The recording is cut between the undock and the re-dock, or between dock and undock

- Scene exit while docked, later flight undocks: the first flight's tree is committed with an
  incomplete window (never a stop there, ruling R7); the later flight starts docked and binds the
  station as its ORIGIN at the undock (M1 proof). Two flights, two trees, at most one route each.
  Consistent with "one route per recorded flight" `[read]` + `[doc]`.
- The undock is recorded by a LATER recording of the same vessel than the one holding the window
  (a switch continuation after a map Switch-To away and back): completion looks only at the
  recording active at the undock (`ParsekFlightSplitBrancher.cs:351`), and no switch-segment code
  carries windows forward (`grep RouteConnectionWindows` in the switch-segment files: none), so
  the window would stay incomplete `[read]`, NOT traced end to end. An in-bubble `[` / `]` switch
  promotes the same recording and is not affected `[read]`.
- An optimizer split of the docked recording moves the window with its half
  (`Recording/Recording.cs:1496-1509`) `[read]`.
- Split rule version 4 treats docks and separations as fences for maneuver grouping
  (CLAUDE.md "Split rule versions"). It cuts recordings, never windows; analysis reads windows from
  every ancestor recording, so chain pieces do not change the window list `[read]`.
- The partner is a Parsek-recorded vessel or a plain stock vessel: the first dock is a
  single-parent Dock either way (partner outside the active tree); from the first undock on, the
  partner half is a background member of the transport's tree in both cases `[lane]` SD-1.
- EVA: an EVA grab is suppressed as a couple partner
  (`docs/dev/dock-undock-recording-structure.md:96`) `[doc]`; crew is never cargo.
- If the station half is NOT a background member at the re-dock (a reload between), the re-dock is
  a single-parent Dock and its target pid can differ from the first dock's (the half that does not
  keep the merged pid gets a fresh one, `docs/dev/dock-undock-recording-structure.md:29`) `[doc]`.
  Windows written since 2026-09-06 carry the launch-unique root part id, which survives this;
  older windows carry only the pid. Whether station timing then reports two stations was not
  traced `[unverified]`.

## 3. Defects, ranked by what the player loses

D1. An empty dock refuses the whole route. HIGH. Evidence: `[test]`
`AW_KscRun_EmptyFirstDockWindow_NotExempt`; code `RouteAnalysisEngine.cs:1082-1093`. A player who
bumps a port, undocks to re-align and docks again gets no route and the reason "No delivery".

D2. A depot origin is debited for the first stop only. CONFIRMED by test and FIXED 2026-12-18 (todo
ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY, xUnit `RouteDepotDebitTests`; the lane of PR 6 is still owed).
As filed: HIGH if confirmed; `[read]`, not run, and
adjacent to A7 rather than caused by it. `RouteBuilder.cs:1047-1052` builds the origin debit from
`analysis.ResourceDeliveryManifest`, which is the FIRST stop's delivery
(`RouteAnalysisEngine.BuildEligibleResult`); the supply-deficit cap counts shortfalls only
(then `RouteOrchestrator.SupplyDeficit.cs`, since 2026-12-23 `RouteRunCargo.cs`). On a default-start route from a depot with two delivering
stops (50 + 50), the depot loses 50 and the stations gain 100 per run. Worst with repeated
loading: load 60, re-dock, load 40, deliver 100: the first stop is the pickup at the origin, has no
delivery, the debit is empty; the depot loses only the 40 the pickup takes and the station gains
100. KSC origins are unaffected (free). Trimmed stop-start routes are correct (they use the
provenance clamp's origin draw). No existing test covers a non-KSC default route with two
delivering stops (`grep 'CostManifest\['` in the tests: single-stop and trim cases only). This
breaks "no free cargo" and needs a characterization test before anything else.

D3. A station ghost is drawn over the real station between the undock and the re-dock. MEDIUM,
visual, `[read]` not run. `RouteBackingMission.cs:2028` builds the transporter's line with
`CollectAncestorRecordingIds(tree, lastDock.ParentRecordingIds)`, which follows BOTH parents of a
two-parent re-dock, so the station's own leg counts as the transporter and is not excluded. The
start-trim code in the same file already has the correct walk (`ResolveTransporterLine` /
`PushTransportParents`, lines 941-1017: at a two-parent dock follow only the non-target parent).

D4. Gross instead of net. MEDIUM. Section 2.d: room for the gross amount is required at dispatch;
cargo taken back is destroyed; a depot origin pays gross.

D5. The loop replays the undock/redock stretch; the run is longer than the trip. LOW today. It
grows with the instant-docks plan: every docked stay at an orbital station costs a wait of up to
one station orbit (ruling O6), so two docks at one station would cost two waits per run.

D6. A re-dock flown from the station half flips the window's roles. UNKNOWN severity, `[read]`
of the capture only; the analysis outcome is not traced. Needs one characterization test.

D7. A dock whose undock leaves a module behind, or whose undock is recorded by a later recording,
never becomes a stop. LOW; partly by design (ruling R7, design 19.2.2). Reported for completeness.

D8. Untidy presentation: two stops, an extra "flight" leg from a station to itself in the Trim
window, two Route History rows per run. LOW.

Not defects: station timing (2.a), endpoint part adoption (2.f), split rules (2.i), the stored
proof hash (section 4.3).

## 4. Options compared

Terms: a VISIT is a run of consecutive cargo windows at one vessel. "Net" is, per resource, what
the docks delivered minus what they loaded.

### 4.1 Option (i): merge at analysis time (derived; recordings untouched)

- Same stop means: section 5.1.
- Net or gross: net, computed as the SUM of the per-window manifests with sign (delivery minus
  load), not from the first dock corner and the last undock corner. The sum uses only numbers the
  analysis already computes per window, so fuel burned between the docks, a different port and a
  changed part set cannot enter it. The sign problem (put 100 in, take 40 out) resolves to
  "deliver 60"; a net of the other sign becomes a pickup.
- Instant: the FIRST dock of the visit. Ruling A2 says cargo arrives when the ship is seen to
  dock; ruling O1 says loading is instantaneous. Firing at the last dock keeps the dance inside
  the run for nothing; firing at an undock contradicts A2.
- The loop ghost: when the visit is the LAST stop the run ends at its first dock, so the
  undock/redock stretch is never drawn. When the visit is a MIDDLE stop the recorded stretch is
  replayed as flown until instant docks skip it; the station-ghost render must then cover every
  dock of the visit (fixes D3 on the way).
- Trim (R7, R15): the visit is the unit. One leg arrives at it; one grey docked row spans first
  dock to last undock; a start at the visit begins at its LAST undock (R7: an undock is still
  required); an end at the visit ends at its first dock. Stored trim ids keep resolving (any
  member window's id names its visit).
- R2 and the provenance clamp: the origin visit's net load is the origin pool; later visits enter
  the clamp with their net amounts. Totals are unchanged whenever cargo is conserved (worked in
  section 5.3). Two loading docks at the start depot now both count as the start's load.
- Instant docks plan: a visit is one docked stay [first dock .. last undock]. Its step 1a reader
  takes the analysis stops, so it reads visits with no extra rule; a stay whose two ends are on
  different ports is a few metres apart at the cut, which ruling O9 already covers ("kept as
  recorded" when no safe skip exists).
- Warp catch-up plan: unchanged rule; a run simply has fewer windows.
- Station holds and station timing: the final dock is the visit's first dock, a simpler target
  than today's re-dock.
- Round-trip links: endpoints are unchanged; no interaction found (read from the index only).
- Endpoint part adoption: unchanged (already per endpoint, union of windows).
- Route History: one row per visit per run.
- Recordings, window ids, stored proofs, hashes: untouched.

### 4.2 Option (ii): merge at capture time

Re-open the previous window at the re-dock and rewrite its undock corners at the next undock.

- It writes data from a later recording's events into an earlier recording's window, and the
  window would span two recordings.
- It destroys the per-dock numbers, so no later rule can be different, and it bakes the fuel
  burned between the docks and any part-set change into one corner difference (2.f).
- It covers only flights recorded after it ships. Every existing recording, and every pair of
  windows a reload separated, still needs the analysis-time fold. Two behaviours forever.
- It changes what new recordings hash to and makes old and new flights of the same shape differ.
- Conflicts with "the recording is the faithful record; derive on read" (the 2026-12-03
  immutability statement and the instant-docks plan's section 8).

Rejected.

### 4.3 Option (iii): keep each dock as its own stop, fix presentation only

- Does not fix D1 (refusal), D4 (gross), D5 (run length, the doubled station wait), and leaves D2
  and D3 as they are.
- Needs summing in the UI anyway, so the fold exists but only where the player looks, while the
  engine does something else. The window and the cargo would disagree.

Rejected.

### 4.4 Option (iv): what is better than a bare merge

Option (i) plus three companions, each its own change:

1. A visit that moved nothing in total is not a stop and never refuses a flight that has another
   stop. Inside a visit this is automatic (the empty dock is absorbed). An empty dock at a
   DIFFERENT vessel is dropped as a non-stop (owner decision 3).
2. Fix D2 on its own: the depot pays what all stops receive from it (the stop-start path already
   computes this as the clamp's origin draw; use the same for the default depot origin).
3. Decide D6 after a characterization test: either map a role-flipped window into its visit by
   part set, or keep it as a separate window (today's behaviour).

### 4.5 A variant considered and dropped

"Keep only the last dock as the stop and read the visit's cargo from first-dock and last-undock
corners." Same player result in the clean case, but wrong when fuel is burned between docks, when
the port or the part sets differ, and it fires at the last dock. Dropped for the sum in 4.1.

### 4.6 Stored data and the hash

`RouteProofHasher.ComputeRouteProofHashFromRecording` hashes each recording's own windows (count,
id, dock and undock time, target pid, kind, part sets, the four corners; root ids deliberately not
hashed; `RouteProofHasher.cs:84-140`) `[read]`. A derived fold reads those windows and writes
nothing, so no stored hash changes and no route flips to "source changed". A route stores its
stops (`RouteStop.RecordedDockUT`, manifests) and its trim (`startWindowId`, `endWindowId`,
`RouteCodec.cs:218-221, 428-429`). A merged stop needs no new key: its dock time is the first
dock's, its manifests are the net.

## 5. Recommendation

Build option (i) with companion 1 for the same-vessel case. Treat D2 and D6 as separate items.

### 5.1 The merge rule

After the windows are ordered by dock time and the empty grapple windows are dropped, two
ADJACENT windows W1 (earlier) and W2 belong to one visit when ALL of these hold:

1. Same vessel. Both carry a root part id and the ids are equal; or at least one lacks it and the
   target vessel pids are equal AND the two endpoint part sets intersect. (Old windows carry only
   the pid `[scan]`: most committed fixture windows have no root id. A pid that changed across the
   re-dock on such a window means "not merged", which is today's behaviour.)
2. Same connection kind (port with port, claw with claw).
3. W1 is complete and `W1.UndockUT <= W2.DockUT`.
4. The transport is the same craft: the two transport part sets intersect. A role-flipped window
   does not merge (D6 stays as it is until decided).
5. Nothing else happened between them: no cargo window at another vessel (true by adjacency) and
   no contributing mining window overlapping `(W1.UndockUT, W2.DockUT)` (one that started before
   W1's undock and ran on counts too).
6. The vessel is in the same place: same body, same surface/orbit flag, and for a surface vessel
   the recorded positions agree within the tolerance the endpoint resolver already uses for
   "the craft standing at the recorded dock spot".

No time limit (owner decision 2).

Clauses 1 and 5 are the owner's rule (decision 2: only a dock at another vessel, or mining, in
between starts a new stop). Clauses 2, 4 and 6, and the "in doubt" half of clause 1, are
ENGINEERING FALLBACKS, not part of what the owner was asked: in three rare shapes the fold cannot
be trusted, so the two docks stay two stops exactly as today, with one Info line naming the clause
(`Route visits: not folded window=<id> reason=<clause>`, the clause one of kind, transport, place,
identity):

- kind: a port dock and a claw grab at the same vessel (the claw has its own rules: never an
  origin or a start, an empty grab is dropped);
- transport: another craft docked there (a second dock flown from the other half is the same
  stop since 2026-12-22, D6);
- place: the vessel docked to is somewhere else at the second dock (a base that drove away, a
  station on another orbit), where one delivery spot for both docks would be wrong;
- identity: an old window without a root part id whose vessel pid changed across the re-dock.

A fallback never makes cargo: an unfolded pair is today's two gross stops. If play shows one of
them splitting stops the owner expects merged, that clause is the thing to revisit.

A visit's cargo, per resource: `net = sum(delivery_i) - sum(load_i)` over its windows; above the
existing 1e-9 epsilon it is the visit's delivery, below minus epsilon its pickup, else nothing.
Stored parts: the same netting on counts per payload kind key (the key the per-window manifests
already match on).

A visit's times: it fires at `first.DockUT`; as the last stop the run ends there; as a start the
loop begins at `last.UndockUT`; its docked stay is `[first.DockUT .. last.UndockUT]`.

A visit's identity: its first window (window id, endpoint, source recording). Any member's id
resolves to the visit.

Where the folds apply:

- Leading windows at the ORIGIN vessel fold into the origin (the mirror of the destination fold):
  on a mid-tree docked origin the first VISIT is the origin; on a start-docked (M1) origin the
  windows at that same vessel before any other vessel join it; on a stop start the chosen VISIT is
  the origin. The origin's load is the visit's net load.
- An empty dock at the same vessel as a real one is absorbed by that visit and refuses nothing.
- A visit with no net cargo at all (every dock empty, or put in and taken back in full) is
  normally at a different vessel than its neighbours (at the same vessel only when a fallback
  clause above kept two docks apart). Either way it is dropped as a non-stop,
  like an empty claw grab today (owner decision 3). The recorded flight still docks there, so the
  route ship is still seen to dock there on every run unless the dock comes after the last stop
  (the run ends at the last stop's dock) or instant docks skip the stay. A flight whose every
  visit is empty still has no route ("No delivery").
- A run whose every window is one visit at the origin vessel is refused (the route goes nowhere).
  The `EveryStopIsOrigin` refusal exists today on the trim path only
  (`RouteAnalysisEngine.Trim.cs`); the default path gains the same refusal. Today that shape
  builds a depot-to-itself route.
- A START visit is judged by its net like any other: when its docks net to a delivery of a
  resource (deliver 100 at dock 1, load 50 of the same resource at dock 2), the start has no load
  of that resource. If nothing else was loaded, a trim that starts there is refused with the
  existing "start has no load" reason, where today a start at the second dock alone is accepted
  (origin load 50). Rare (the same resource both ways at the start depot), conservative, and the
  same as how one docked stretch already nets; pinned by a test in PR 3.

### 5.2 Where the code goes and what it reads

- New pure file `Logistics/RouteVisits.cs` (module Logistics): `Group(orderedWindows,
  harvestWindows)` returning visits (member windows, first, last), and `Net(visit,
  perWindowManifests)`. It reads only `RouteConnectionWindow` fields that exist today
  (`EndpointAtDock`, `EndpointRootPartUId`, `TransferTargetVesselPid`, `TransferKind`, `DockUT`,
  `UndockUT`, the two part sets) and the per-window manifests the analysis already builds.
- `RouteAnalysisEngine.AnalyzeWindows` and `AnalyzeTrimmed` / `AnalyzeStopStart`: group after
  `DropEmptyGrappleWindows`. The PHYSICAL window list keeps feeding every proof gate (endpoint
  proof, run-level gain check, unwitnessed stored-part gain, flow closure). The VISIT list feeds
  origin resolution, the "moved nothing" check, the provenance clamp and `BuildStops`.
- `RouteAnalysisStop` gains the member window list (an in-memory field, not stored).
- `RouteBuilder`: no rule change; stops, span and per-stop dock times come from the analysis.
- `RouteTrimService.BuildSections` / `UI/RouteTrimPresentation`: rows per visit; the docked row
  spans first dock to last undock; choice comparison by visit.
- `RouteBackingMission.ComputeIntermediateStopRender`: for a middle visit, mask the station in
  every docked stretch of the visit and exclude the station's own legs between and after, using
  the existing `ResolveTransporterLine` walk instead of `CollectAncestorRecordingIds`.

Untouched: capture (`RouteProofCapture`, `ParsekFlightSplitBrancher`), every recording and window,
`RouteProofHasher`, `RouteCodec` (no new key), the orchestrator's firing, the capacity and origin
probes, part adoption, station timing, split rules, the ledger (routes write no ledger rows).

### 5.3 Checks of the mirror directions

- Delivery and pickup: the signed sum treats them alike. Deliver 100 then take 40 = deliver 60;
  take 40 then deliver 100 = deliver 60; take 100 then give 40 back = pick up 60.
- Provenance totals are preserved. Start depot gives 100; at A deliver 100, re-dock, take 40; at C
  deliver 40. Gross today: depot -100, A +100 -40, C +40. Net: A +60, C +40, depot draw 100.
  Reversed order at A (take 40, then deliver 100): gross A +60, 40 of A's fuel reaches C, depot
  -100; net A +60, C +40, depot -100. Same world in both.
- Origin and destination: both fold (5.1). The origin fold also removes the same-depot variant of
  D2 (load 60 + 40 at the depot, deliver 100: one origin visit loading 100, one stop delivering
  100, debit 100).
- Initiator and target: NOT symmetric today (the transport is whoever was being recorded). The
  rule refuses to merge a flipped window rather than guess. D6 decides later.

### 5.4 Constraints

- Committed recordings immutable: nothing is written to them.
- Save format: no key added, renamed or removed. No format number moves.
- Existing routes and hashes: stored stops are not re-derived on load; hashes read unchanged
  windows.
- No new UI surface: rows and wording inside the existing Trim window and Route History only.
- No money: no ledger or funds path is touched.
- No retroactive loss: past deliveries are history rows and stay; only routes built or re-trimmed
  after the change use visits.
- One route per recorded flight, ports and claw only, no crew, no ElectricCharge: unchanged; the
  rule reads only existing cargo windows.

## 6. Build plan

Small PRs, each with its tests. Status 2026-12-19: PRs 0, 1, 2, 2b, 3 and 4 DONE (#3297), PR 6 DONE
(#3296, lane owed), PR 5 DONE (#3311, flown green 2026-12-18), D6 open as a decision.

PR 0 (DONE, #3297). Tests only, no behaviour change.
- Characterization tests for today's behaviour at one vessel: 2.a (two stops), 2.c (refusal),
  2.d (deliver + pickup), the mid-tree double loading dock (D2 worst case: assert the cost
  manifest), a role-flipped second window (D6: record what the analysis returns).
- `AW_KscRun_EmptyFirstDockWindow_NotExempt` has both windows on the shared endpoint, so by
  identity it is the SAME-vessel bounce. Split it into two cells here: empty dock at the same
  vessel (folds in PR 2) and empty dock at another vessel (changes in PR 2b).
- Give the synthetic multi-window helpers DISTINCT endpoints where a test means "different
  stops". Today the helpers share pid 9001 and one `Endpoint()`
  (`Source/Parsek.Tests/RouteAnalysisEngineTests.AnalyzeWindows.cs:41-58`,
  `RouteAnalysisEngineTests.cs:158, 547, 683, 734, 1037, 1056, 1164, 1778`), so every existing
  multi-stop cell is, by identity, a repeated dock at one vessel and would fold in PR 2. This is
  the largest mechanical cost of the change; do it first and separately.

PR 1 (DONE, #3297). `RouteVisits` (pure) + xUnit for every clause of 5.1 and every shape a to i, plus one Info
line per analysis (`Route visits: windows=N visits=M folded=K`), no consumer. Read the line on the
committed fixtures to confirm nothing folds there (`[scan]` predicts none: no fixture has two
complete windows at one vessel).

PR 2 (DONE, #3297; the M1 origin fold was not built, see the status). The default analysis path consumes visits (stops, the "moved nothing" check, mid-tree and
M1 origin folds). Re-pin the PR 0 characterization cells: the diff of those pins IS the behaviour
change. CHANGELOG entry; design doc.

PR 3 (DONE, #3297). The trim paths and the Trim window rows (start visit, end visit, id resolution, choice
comparison). Re-pin `RouteTrimTests` cells that use two windows at one depot (line 443 becomes
"both loading docks are the start's load"). Pin the start visit that nets to a delivery (5.1).

PR 4 (DONE, #3297; D3 fixed). The middle-visit station render and the transporter-line fix (D3). xUnit over the two-parent
tree shape `RouteTrimRedockStartDepotTests` already builds; an in-game or lane check of the map
geometry dump that no second station is drawn.

PR 5 (DONE, #3311, flown green 2026-12-18). As built, the plan's LiquidFuel +100 / -40 became
Ore 75 / 30 on LSD-5's host `station-pair-lko`, net 45: `RDK-0-redock-transfer-record` recorded the
fixture (`2026-12-18_2039`, harvested at once: ten recordings, three docks), `RDK-1-redock-route-net-delivery`
gated one stop with `netDelivery=[Ore:45]`, the run ending at the first dock and a Send of 45
(`2026-12-18_2053`), `RDK-2-redock-bounce-route-offered` gated the bounce (one stop of 75, a Send of 75,
`2026-12-18_2008`); the two negatives are xUnit `RouteVisitsFixtureTests` over the committed fixtures.
The plan as written: Fixture and lane. Record `bdock-redock-transfer-recorded`: mission = SD-1's `d5_redock`
plus `bdock_dock_transfer`'s transfer steps (dock, +100 LiquidFuel, undock, re-dock, -40, undock).
Lane 1: create the route, assert one stop, net 60, run ends at the first dock, a Send once
delivers 60. Lane 2 (bounce): dock with no transfer, undock, re-dock, transfer; assert the route
is offered. Negative: `rover-relay-c-recorded` (two windows at different vessels `[scan]`) still
gives two stops. `bdock-second-dock-recorded` (second window incomplete `[scan]`) still gives one.
Follow the fast-lane checklist in `harness/README.md`.

PR 6. D2, on its own: the default depot origin pays the clamp-style draw over all stops (BUILT
2026-12-18, todo ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY; the lane is still owed). Own
todo entry, own lane (a depot route with two delivering stops; depot loss equals station gains).

PR 2b (DONE, #3297). The empty visit at another vessel is dropped as a non-stop (owner decision 3). Re-pin the
other-vessel cell PR 0 split out of `AW_KscRun_EmptyFirstDockWindow_NotExempt`: the flight becomes
eligible with the delivery stop only. Keep a cell for "every visit empty" still refusing. Check
that the mid-tree origin exemption still holds (a parked empty ORIGIN window is the origin, not a
dropped visit), and that an empty visit BETWEEN two visits at one vessel does not let those two
fold (another vessel's dock lies between; the fold rule reads the windows before the drop).

D6, BUILT 2026-12-22 (`RouteAnalysisEngineTests.RepeatedDocks.cs`
`RD_RoleFlippedRedock_IsThatStationsStop`): a re-dock flown from the station half became a second
stop whose endpoint was the transport ship's own pid. RULED 2026-12-20 14:57Z (owner card "Same station stop"): the
flipped window maps into its station's visit by part set (a stop at the transport ship itself is
wrong); plan `plan-routes-1-0-6.md` T6.6. Its recording lane `RDK-4-station-flown-redock-record` is
green (2026-12-22, fixture `bdock-station-flown-recorded`).

Coordination: the instant-docks step 1a reader lives on an unmerged branch
(`claude/project-thread-y3qgsm`); whoever resumes it reads visits, not windows, as stays. The warp
catch-up plan needs no change.

Docs to change with the code: `docs/parsek-logistics-supply-routes-design.md` 5.2 to 5.5
(analysis), 6.8 (Trim window rows), 10.9 (no-cargo dock), 10.10 (stale: it still says multiple
windows fail validation), 10.13 (per-stop amounts become per-visit), 19.4 M4a (run end, middle-stop
render); `docs/dev/done/plans/plan-route-loop-start-choice.md` (R15 rows, R7 at a visit);
`docs/dev/plans/plan-route-instant-docks.md` section 7 step 1a (a stay is a visit);
`docs/dev/supply-routes-index.md` section 7 ("Owner notes not yet analysed") and `docs/dev/todo-and-known-bugs.md` A7 (status, and
new entries for D2, D3, D6); `docs/dev/dock-undock-recording-structure.md` (one paragraph: windows
are per dock, visits are derived); `docs/dev/autotest-status.md` for the lanes; `CHANGELOG.md`.

Risks:

- Test churn (PR 0) is large and easy to get subtly wrong; keep it behaviour-neutral and separate.
- A wrong "same vessel" answer folds two real stops. Mitigation: root part id first; the pid
  fallback also requires intersecting part sets; when in doubt, no fold (today's behaviour).
- Netting hides a mid-visit transient: the station never needs room for the gross amount in a
  route run even though the recorded flight did. This is the intended meaning of "instantaneous".
- A middle visit still replays the dance until instant docks land.
- Old routes and new routes built from the same kind of flight differ until re-trimmed (accepted,
  owner decision 4).
- D2 is read, not run. If the characterization test shows the debit is already correct by a path
  this pass did not read, PR 6 and the D2 wording are dropped.

## 7. Owner decisions (2026-12-17, decision cards, 17:56Z to 17:58Z)

Asked in the project thread "Analyze repeated docking on supply routes". Nothing here waits on the
owner.

1. Several docks at one station in one flight: ONE stop, and all its cargo arrives when the ship
   FIRST docks. When that station is the last stop the run ends there, and the undock and re-dock
   are never shown. (Card "One stop, at the first dock". Not chosen: one stop with the cargo at the
   last dock; two stops as today.)
2. What makes a second dock a new stop: only a dock at another vessel, or mining, in between. A
   ship that comes back to the same station is the same stop however long it was away. No time
   limit. (Card "Another dock or mining". Not chosen: a limit of about 10 minutes; always one stop
   even after mining.)
3. A dock that moved nothing at another vessel (dock at station A, move nothing, deliver at
   station B): the dock is ignored and the route is made (launch to B). The route ship still docks
   briefly at A because the flight did. (Card "Ignore the empty dock". Not chosen: keep refusing
   the flight.)
4. Routes created before this is built: left as they are. A route with two stops at one station
   keeps them; creating the route again, or applying a trim, gives the single stop. (Card "Leave
   them as they are". Not chosen: convert when the save loads.)

Not asked, engineering: the three rare shapes where two docks at one vessel stay two stops as
today (section 5.1, the fallback clauses: a port dock and a claw grab, a re-dock flown from the
other half (ruled the same stop 2026-12-20), a vessel that is somewhere else at the second dock).

Taken from the owner's note, not asked: "unified transfer inventory" is the NET total. Put 100 in,
undock, dock again and take 40 back: each run delivers 60 and the station needs room for 60. Said
back to the owner in the thread on 2026-12-17; no objection so far.

## 8. Already settled (not questions)

- Recordings are never rewritten; a committed row is fixed at its commit (owner statement
  2026-12-03, CLAUDE.md "Split rule versions"; instant-docks plan section 8). So: analysis time.
- Cargo arrives when the route's ship is seen to dock (todo ROUTES-FINISH-1-0-6 item A2). So: a
  dock instant, not an undock.
- Docked time does not count in a run; loading is instantaneous (instant-docks O1, 2026-12-13).
- A dock where no cargo moved is treated like any other stop when skipping stays (O7, 2026-12-16).
- A station stop waits for the station's lap, a ground stop about 10 s (O5, O6); a stay that
  cannot be skipped is replayed as recorded (O9).
- A route start still needs an undock (R7); the Trim window lists journey legs with grey docked
  rows (R15); a route delivers only cargo taken on after its start (R2)
  (`docs/dev/supply-routes-index.md` section 5, "Trim").
- Each stop gets its recorded amount; room is checked once, at dispatch (owner ruling 2026-10-25,
  design 10.13). Under visits "stop" reads "visit"; the ruling's meaning is unchanged.
- No crew, one route per flight, no ElectricCharge, no money (index section 5, "1.0.6 scope", C4).
- Ports and claw only; a decoupler never ends a cargo window (design 19.2.2).
- No new windows, dialogs or panels (CLAUDE.md hard rule); the Trim window exception covers its
  own rows and wording.
- Save format: additive only without a format step (`docs/dev/design-save-format-policy.md`). The
  recommendation adds nothing.

## 9. Unverified, and what was actually run

Run in this pass: `git status` / `git log` (main, clean, `b7fad44`); two clone attempts of the reference
DLL repo (both refused); one read-only scan of `harness/fixtures/saves` for route windows.
Scan result: windows exist in bdock-recorded (1), bdock-relative-recorded (1),
bdock-second-dock-recorded (2 at one target pid, the second INCOMPLETE), depot-route-recorded (1),
interbody-route-recorded (2, different targets), rover-relay-recorded (2, different targets),
rover-relay-c-recorded (2, different targets), rover-route-recorded (1), plus career twins. No
fixture has two complete windows at one vessel. Most windows carry no root part id.

Read, not run (every `[read]` tag above). The ones the recommendation leans on:

1. One stop per window, no same-vessel comparison in the default path (2.0).
2. An empty dock window after the real one also refuses (2.c); only "empty first" is test-pinned.
3. Gross capacity summing at dispatch (2.a) and the lost take-back cargo (2.d).
4. D2: the depot debit is the first stop's delivery only on a default non-KSC multi-stop route.
   A second, independent read (the PR's review) found the same and no other origin debit path;
   still not run.
5. D3: the station's leg between undock and re-dock is not excluded from the loop render.
6. A module left behind or taken makes the undock fail to complete the window (2.f).
7. Window roles follow the recorded vessel, so a re-dock flown from the station half flips them;
   the analysis outcome of a flipped window is not traced (D6).
8. A switch continuation between dock and undock leaves the window incomplete (2.i).
9. Nothing re-analyses a stored route on load (2.0).
10. The proof hash reads only stored window fields (4.6).
11. The endpoint part scope is the union of windows by root part id (2.f).
12. The instant-docks reader consumes analysis stops (from the plan's section 9.1; the unmerged
    branch was not read).

Documented in the repo, not re-checked: the undock event order and that the non-dominant half
gets a fresh vessel pid (CLAUDE.md, `docs/dev/dock-undock-recording-structure.md:29, 45-48`);
stock may leave focus on the partner half after an undock (same doc, line 281); the claw's 1 m
re-engage distance (`docs/dev/research/claw-grapple-coupling-internals.md:113`); SD-1 live-proven
(`docs/dev/autotest-status.md:3218`).

Unverified stock assumptions (no decompile available in this session):

- How far a docking port must separate before it can dock again, and whether a slow drift back
  re-docks by itself (the likely source of accidental bounce docks).
- Whether part persistent ids are regenerated per part when two vessels from one craft file are
  alive together (the pid fallback in rule 1 leans on the vessel pid being unique among live
  vessels, which CLAUDE.md states for the vessel pid).
- Which half stock makes active after an undock in each configuration (decides how often D6 is
  reachable).
- Whether a single-parent re-dock after a reload makes station timing report two stations (2.i).
