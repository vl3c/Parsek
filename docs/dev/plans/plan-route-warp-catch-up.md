# Plan: a time warp delivers every supply route run that came due

Status 2026-12-22: steps 3 (run-length rows) and 4 (History summaries) BUILT, sequence step R5; as built in
the design doc 10.7. Differences from 4.7: the accessor is an expanded view (`RouteEventRows`) behind the
log's existing readers, so no reader had to change; held rows that repeat evenly fold with their runs; the
write UTs are run-length marks. From 4.8: `held N times` counts held runs by their cycle
numbers, not hold rows. Step 5 (lanes) is green: IR-6b `2026-12-22_0502`, RVR-22 `2026-12-22_0508`.
Status 2026-12-19 (step 2b): the run queue in the tick BUILT on branch `claude/route-warp-catch-up-2b`
(Appendix C, "Step 2b as built"): warp and Parsek's time jump fly every owed run; the open points of
Appendix B are decided there. Steps 3 (run-length rows), 4 (History summaries) and 5 (lanes) are owed.
Status 2026-12-19 (step 2a): the cursor reset audit and the flag at every kind-2 site BUILT on branch
`claude/route-warp-catch-up-2a` (Appendix B), inert until step 2b reads the flag.
Status 2026-12-19 (later): step 1 (5) BUILT on branch `claude/route-warp-catch-up-step1`, not merged; the
descent-trigger bisection was refused until REAIM-S4-DELIVERY-OFFSET-COLD-CACHE was fixed; that fix (2026-12-19, branch
`claude/reaim-turn-provider-1797695123`) lifts the refusal, and such a unit now bisects to its rendered dock instant.
Status 2026-12-19 (main 12cd82b): still not built. Index of all route material:
`docs/dev/supply-routes-index.md`. Two prerequisites found since: todo
REAIM-S4-DELIVERY-OFFSET-COLD-CACHE for the descent-trigger path of 4.1 (below), and the overlap with
instant docks (section "A1 x A4" at the end).
Status 2026-12-18: still not built; nothing here is redesigned. Three merged changes move what this
plan reads, and the build reads them as follows:
- A stop is a VISIT (PR #3297, todo A7, design 5.5.1): consecutive docks at one vessel with no dock
  elsewhere and no mining between are one `RouteStop` with the net cargo, fired at the visit's FIRST
  dock. So "one window per stop" below is one window per visit, its instant is that first dock's
  phase, and a visit's later docks owe nothing; the cursors (`RouteStop.LastFiredCycleIndex`) are
  per visit already, because the route stores one stop per visit (a route created before that
  build keeps one stop per dock, and the queue treats it as it stands).
- The depot origin of a Default-start route with several stops pays for every stop (PR #3296, todo
  ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY, design 6.5): the dispatch debit of each caught-up run is the
  whole-run `CostManifest`, now larger on such routes, so R6's per-run origin check (a dry depot
  holds the run) gates on that total; nothing else in the run queue changes. A route created before
  that build keeps its stored (short) debit.
- The epoch-shift time jump no longer turns a loaded station's orbit (PR #3298, todo
  ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP), so R7's jump no longer holds station routes on a false
  Moved reading. The forward jump (FF, warp to a time) may still do so: todo
  FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS; a catch-up lane that crosses it should take the
  rails warp or check that entry first.

Status as first written: PLAN rev 2, 2026-12-16, on main bdf17f1. Not built. Todo ROUTES-FINISH-1-0-6 item A1.
Owner rulings of 2026-12-16 are binding (section 1); every question is answered (section 8). Rev 2
takes in a clean review of rev 1 (section 9). The owner builds it from another account (12-16 13:04Z:
"the work will be started in the other account, here we just get organized").

## 0. Problem

Today a time warp skips supply route runs. The route tick runs once per second of game time
(`RouteTickClock`, `RouteOrchestrator.TickIntervalSec = 1`), which under warp is once per frame,
and one frame at 100000x covers about 1700 s of game time:

- A single-stop route fires ONCE per tick for the newest dock cycle that passed and snaps its
  cursor forward (`RouteOrchestrator.LoopCrossings.cs`, `ProcessLoopRoute`, the comment "do NOT
  replay each skipped cycle"; pinned by `RouteLoopDeliveryFireTests.WarpJump_FiresOnce_SnapsForward`).
  A route that comes due three times in one frame delivers once.
- A multi-stop route loops over owed cycles (`ProcessMultiStopCrossings`, at most
  `MaxCatchUpCyclesPerTick = 32` passes), but each stop's owed crossing is already collapsed to the
  newest passed cycle (`RouteLoopClock.TryGetOwedDockCrossing`), so in practice it also delivers
  once per frame (the M5-1 comment in `ProcessMultiStopCrossings` says so; pinned by
  `RouteMultiStopFireTests.WarpPastCyclesAndWindows_FiresEachDueWindowOnce_BumpsOnce`).
- Under the inter-body residual cadence (`ReaimWindows`, every Nth window), a warp fires once for
  the highest deliverable window (design 19.4 M5, "D5").
- Design 10.7 calls this intended ("Delivered totals over a warp therefore depend on how far the
  warp jumped, by design"). Measured in IR-6 (`2026-11-01_0029`): at 10000x a 50 s rover route
  logged 176 `warp jump=` lines (2, 3 and 4 cycles per frame) over 690 fires.

So the cargo a route moves depends on the warp speed, and two routes that feed each other (fuel
in, ore out) give different totals at different speeds.

## 1. Owner rulings (binding)

- R1 (2026-12-16 12:14Z): "warping adds everything that was theoretically delivered in the time
  interval", with one rule for every kind of route. Replaces design 10.7.
- R2 (12:14Z): cargo must arrive at the moment the route's ship is seen to dock (todo A2). This plan
  keeps the existing dock-phase timing (DEL-1 / DEL-2) and adds nothing to it.
- R3 (12:14Z, todo A5): Pause then Activate restarts the schedule at the press; no backlog for the
  paused time. A paused route was not due.
- R4 (12:14Z, todo A4): instant docks (ROUTE-DOCKED-TIME-IN-RUN) are paused work elsewhere. Not
  planned here; whoever resumes it reads this plan first, because both change how a run is counted.
- R5 (12:54Z, card, todo C1): the Route History keeps one row per run when a catch-up covers a few
  runs, and shows ONE summary row with exact totals when it covers many ("Runs 13 to 60: Delivered
  19,200 LiquidFuel"). The threshold and wording are this plan's to propose (section 4.8). Accepted:
  a single held run inside a summary is not listed on its own.
- R6 (12:56Z, card, todo C2): a source that runs dry during a warp: "The run delivers nothing".
  Each caught-up run is gated on what its source really holds at that run's time; a run with nothing
  to take delivers nothing and counts as held. The stock rule of 2026-12-12 stands (a refinery makes
  nothing while the player is away). Accepted: a long warp can leave a refinery-fed chain stalled,
  and it only advances while the player visits the base. A mining-start route is not affected (it
  delivers what its own flight mined).
- R7 (13:07Z, card, Q1): Parsek's own time jump delivers every run in the skipped time, the same
  as a warp.
- R8 (13:07Z, card, Q2): a catch-up of up to 3 runs keeps one Route History row per run; more than
  3 become one summary row.

## 2. The rule, in player words

Every run a route would have flown while time passed is flown, in time order, whatever the warp
speed. Each run is checked at its own moment, as if the player had watched at 1x: a full
destination takes nothing, an empty source sends nothing, a moved station holds the route, a linked
partner must have finished its run. The totals after a warp are the same as after the same time at
1x. Time the route was not running (paused, stopped on a lost endpoint, before it was created) owes
nothing.

## 3. Definitions

- A route's RUN k is cycle k of its loop clock (the index `RouteLoopClock.TryGetRouteLoopState`
  returns). A multi-stop run has one WINDOW per stop, each at that stop's recorded dock phase (a
  stop is a visit since #3297; its dock phase is the visit's first dock).
- A window's INSTANT is the game UT at which the loop clock, as drawn, reaches that window's dock
  phase in cycle k. It is the moment the ghost docks there (DEL-2), and it is the run's time for every
  check and every row.
- A window is OWED when its instant is at or before the tick's UT and its cursor has not passed it
  (`Route.LastObservedLoopCycleIndex` for a single-stop route, `RouteStop.LastFiredCycleIndex` per
  stop for a multi-stop route). These cursors already persist, so "owed" is never stored: it is
  recomputed from the cursors and the clock at every tick, and it survives a save, a scene change
  and a reload unchanged.
- A CATCH-UP of a route is its runs flown while the game clock moves faster than 1x (stock warp,
  physics warp, a Parsek time jump (R7)), plus any runs still owed when the warp ends.

## 4. Design

### 4.1 A window's instant (the clock, inverted)

New pure `RouteLoopClock.TryGetDockInstant(unit, recordedDockUT, cycle, loUT, hiUT, out double ut)`:

- Flat unit with no loiter cuts, no schedule and no descent trigger (every v0 same-body route, and
  every rover route): closed form, the same arithmetic `TryComputeSecondsToNextDockCrossing` already
  uses (`PhaseAnchorUT + k * clampedCadence + (recordedDockUT - SpanStartUT)`).
- Every other unit (relaunch schedule, re-aim loiter cuts, arrival holds, descent trigger): bisection
  on `TryGetRouteLoopState` over `[loUT, hiUT]` for the first UT whose
  `ComputeDockCycleIndex(...)` reaches `cycle`, to 1 ms or 60 steps. This reads exactly the clock the
  ghost is drawn on, so no second clock can drift from the render (the trap
  ROUTE-DELIVERY-CLOCK-OMITS-THE-HOLD-ARGS fell into).
- Precondition, proven by tests: the dock cycle index is non-decreasing in UT for every unit kind.
  The descent re-anchor is built never to drop below what the loiter showed
  (`ResolveDescentDeliveryLoopUT`), and the inter-cycle tail parks at `SpanEndUT`. A property test
  samples each unit kind and asserts it; a unit where it fails falls back to the tick UT for that
  window and logs one Warn (fail-safe: the run is still flown, only its instant is approximate).
- Cost: bisection runs only on inter-body and other non-flat units, whose runs are days to years
  apart, so it is a handful of runs per warp. (Instant docks step 2 puts cuts on flat ground routes,
  which would move them onto this path: section "A1 x A4".)
- Prerequisite of the descent-trigger path (added 2026-12-19): todo
  REAIM-S4-DELIVERY-OFFSET-COLD-CACHE. On a descent-trigger unit `TryGetRouteLoopState` reads the
  arrival re-stitch offset through a per-window cache that is filled only when the window is drawn;
  a cold cache reads 0, so the cargo can arrive before the ghost lands. A catch-up evaluates windows
  that were never drawn, so it meets the cold cache far more often than live play. Fix that entry
  before this bisection runs on such units.

### 4.2 Which windows a route owes

New pure `RouteOrchestrator.NextOwedWindow(route, unit, tickUT)` returns the earliest owed window
(cycle, stop, instant) or none:

- Single-stop: cycle `LastObservedLoopCycleIndex + 1`, owed when its instant is at or before
  `tickUT` and the dock is inside the span (`IsDockUTInSpan`, unchanged).
- Multi-stop: for each stop, cycle `LastFiredCycleIndex + 1`; the earliest instant wins, ties by
  dock order. The existing cycle machinery (dispatch once at the cycle's first window, escrow for the
  later windows, completion at the last dock, all-or-nothing at dispatch) is kept and is now fed one
  window at a time instead of "every window of the lowest owed cycle".
- Cursor resets come in two kinds, and the plan treats them differently (rev 1 had one rule, which
  the review showed wrong; section 9):
  - Resets that also MOVE the anchor to the press (`RestartLoopObservation`: Activate, Send once,
    endpoint rescan). Cycle 0 of the new anchor starts at the press, so every cycle from 0 is really
    owed: a cursor of -1 owes cycle 0 on, with no seeding. A route activated and then warped at once
    delivers every run of the warp. R3 holds because the anchor moved, not because of the cursor.
  - Resets that keep the old anchor (`RouteCadence.cs` for a cadence change with no loop unit; with one,
    the change counts from the last launch since 2026-12-24,
    `RouteRewindClassifier.cs` ~148 when `RouteLoadReconcile.RestoreLoopPositionFromSave` does not
    restore the save's cursors, the Engage re-baseline floor in `RouteOrchestrator.LoopCrossings.cs`
    ~1082) and the tick that finds NO resolvable loop unit (`ProcessLoopRoute`'s early return,
    `LoopCrossings.cs` ~93: while it returns, the cursors would otherwise fall behind and read as a
    backlog once the unit comes back). These set a new sparse persisted flag
    `Route.CursorSeedPending`; the first tick with a unit seeds every cursor to the newest passed dock
    cycle minus one (so that newest crossing is the one owed, today's first-observation result) and
    clears the flag. A cadence change and a rewind therefore owe no backlog, and neither does time
    without a unit.
  Step 2 audits every `LastObservedLoopCycleIndex = -1`, every `LastFiredCycleIndex` reset and every
  return to a ghost-driving status (`TransitionTo(RouteStatus.Active, ...)`, eight sites today) and
  files each under one of the two kinds, so no way back to running leaves a stale cursor that would
  read as years of owed runs. -1 stays the ordinary state of a route before its first dock.
  The audit is done (step 2a, 2026-12-19): Appendix B lists every site with its kind.
- Runs owed only while running: a route that is not ghost-driving owes nothing and advances no
  cursor (today's status gate). A HOLD is not a stop: held runs are still owed and are each checked
  (they are cheap, section 4.4).

### 4.3 The tick: one queue, in time order, across routes

`RouteOrchestrator.Tick` keeps its pre-pass (escrow re-establish), its sort and its error isolation,
and replaces the per-route loop-route call with a run queue:

1. For every ghost-driving loop route, resolve its unit once (as today) and push its
   `NextOwedWindow` into a small min-heap keyed by (instant, the existing tick order:
   `CompareRoutesForTick`, i.e. priority, then id).
2. Pop the earliest window and fly it with today's code, called with the window's INSTANT in place of
   the tick UT: eligibility (`RouteDispatchEvaluator.CheckEligibility`), the hold row, the dispatch
   and origin debit, the pickup, the delivery, the escrow, the armed-pause tail, the partner
   alternation. Every row keeps `RouteEvent.UT` = the tick's write UT, as today, because the rewind
   retire (`RouteEventRetire.ShouldRetireAtRewind`, strict `e.UT > cutoffUT`), the replay backstop
   and the chain-tip cargo match (`ChainTipRouteCargo.CaptureRetiredRouteCargo`, `row.UT <=
   CaptureUT`) all rely on "a row's UT is when it was written". The run's instant goes into a new
   additive key `runUT` on the row, read by the Route History, the ordering of rows within one tick
   and the logs. (Rev 1 stamped rows with the instant; section 9 shows the double delivery that
   causes.)
   Multi-stop: the existing machinery is fed one window at a time; two pieces of it are tick-scoped
   today and are re-read per window: `cycleLastDockReached` (`LoopCrossings.cs` ~723, compares the
   TICK's loop phase with the cycle's last dock) is computed from the window's instant, and the
   blocked-cycle snap (~762, every stop not yet fired snapped to the blocked cycle) stays per cycle,
   so a blocked cycle still skips all its windows at once.
3. Ask that route for its next owed window and push it back. Repeat until the heap is empty or the
   tick's budget (4.4) is spent.

Because every check reads the state left by all earlier windows of all routes, a chain of routes
gives the same totals at 1 s ticks and at one 1700 s tick. The non-loop legacy path
(`!route.IsLoopRoute`; every route built since v0 is a loop route) keeps its own sequential catch-up
and is not touched.

What a window does NOT re-read at its own instant (accepted, logged in the design doc):
- Stock processes on a LOADED endpoint (a converter running on a vessel near the player at warp) run
  per frame, so within one frame all of them count as before the frame's runs. Unloaded endpoints
  produce nothing (R6), so nothing differs there.
- The loop unit is the one resolved at the tick. A unit rebuild (a station move, a cadence edit)
  happens at the tick that sees it, as today.

### 4.4 The bound per tick and the carry-over

- Budget per tick: at most 64 windows and at most 4 ms (a `Stopwatch` read between windows), both
  constants with one Verbose line when hit. What is left stays owed (the cursors lag) and the next
  tick continues from the earliest window, still in time order. Nothing is dropped, and a save in
  between saves the lagging cursors, so a reload continues the same backlog.
- Today's `MaxCatchUpCyclesPerTick` per-route cap and its Warn go away (the queue replaces them).
- After a Parsek time jump (R7) the budget is raised to 250 ms per frame until the jump's backlog is
  drained, so the runs land within the first frames after the jump, before the player can act.
- Scale, for the record: a 50 s route at 100000x owes about 33 windows per frame, a 10 min route
  about 3, a Kerbin-orbit route (one day or more) less than one. Long warps keep up in normal play;
  a time jump of months with short routes drains over a few seconds after it (section 7, risk 1).
- Held runs are cheap but not free (each reads the endpoints). When a route's run was held and no
  window of any route touched that route's endpoints since, the next run of that route gets the same
  verdict without a fresh read (an endpoint change counter on the tick, cleared every tick, so a
  player action between frames is always seen). IR-6's phase C (about 1176 held runs at 10000x) is
  the lane that measures it.

### 4.5 What each run checks (unchanged gates, now per run)

Exactly today's `CheckEligibility` order, at the window's instant: sources valid in ERS, every stop
endpoint resolves, the station orbit hold (`RouteStationOrbitGate`), origin cargo (R6: a dry source
is a held run), destination capacity (10.4: a full destination is a held run, no debit), the partner
alternation last. A multi-stop cycle is gated once at dispatch (owner ruling 2026-10-25 and 10.13,
unchanged); its later windows take what fits. `SkippedCycles` counts every held run, as today.

### 4.6 Cases that change or need care

- Residual cadence N on inter-body routes (19.4 M5): each window is decided on its own; a
  deliverable window delivers, a modulo-skipped one advances the cursor only. D5 ("fire once for
  the highest deliverable window") and the multi-stop M5-1 retarget are deleted, because nothing is
  collapsed any more. Anchor adoption (D3) and the basis-flip re-baselines (D6) are kept as they are.
- Linked round trips (section 9): each partner's run is gated at its own instant, so A, B, A, B holds
  even when one frame covers both dock phases. The "accepted same-tick degeneracy" paragraph of
  section 9 is deleted.
- Armed pause and Send once: the run that honors the pause ends the route's run list for that tick
  (the route stops being ghost-driving), as the multi-stop loop does today.
- Loaded and unloaded endpoints (design 7.4): every window goes through the same delivery and debit
  writers as today, so a loaded endpoint uses `Part.TransferResource` / the stock inventory API and an
  unloaded one edits the snapshot, per run. Nothing is batched across runs at the writers.
- Seen docking (R2, todo A2): at 1x nothing changes (one window per tick, within a second of the
  ghost's dock). Under warp several runs land in one frame and only the last can be seen; their rows
  carry their own instants.
- Rewind, F9, Re-Fly, cold load: no change in kind. Rows keep their write UT (4.3), so a cutoff
  retires exactly what was written after it, and the reload continues from the save's cursors. Test
  (step 2): tick at T0 owing a run whose instant is T0+0.2, save at T0+0.5, the next tick at T0+1
  delivers it, an in-session load with cutoff T0+0.5, tick again: delivered exactly once. Same with
  65 owed windows and the save between the 64th and the 65th.
- Parsek time jump (`TimeJumpManager.ExecuteJump`, `Planetarium.SetUniversalTime`), R7: no cursor
  rebase; the next ticks see every window of the jumped interval as owed and fly them all, under the
  raised budget of 4.4.

### 4.7 Storage: run-length rows

Delivering every run makes the route event log grow with game time instead of with frames: a run
writes two to four rows (Sent, origin debit, pickups, Delivered), each an `EVENT` node of a few
hundred bytes, so a 10 minute rover route over one Kerbin year (about 15,000 runs) would add
megabytes to the save. Folding is therefore needed for storage, not only for the History.

- New route-only event type `RouteRunTable = 102` (route-only types start at 100; 100 and 101 are
  taken). One row is RUN-LENGTH: a route's consecutive COMPLETED runs of one catch-up that moved
  identical amounts (the common case: a full load every run). It holds the first cycle id, the count,
  the per-run amounts once per stop and row kind, the write UTs as (tick UT x count) pairs, and the
  run instants as first instant + period on a flat unit. A run that moved other amounts starts a new
  row. Runs on a non-flat unit (schedule, loiter, descent re-anchor) never fold. Held runs write no
  per-run rows today and still write none (the hold row is one per episode). A multi-stop cycle joins
  a row only once its last window is done; a cycle in progress keeps its ordinary rows. (Rev 1 had a
  delta-encoded per-run table; the review found run-length simpler with the same size.)
- When: the first three runs of a catch-up are written as ordinary rows. The fourth run converts them
  and itself into a table; later runs of the same catch-up are appended to it. The catch-up closes
  (the next run starts ordinary rows again) when the route writes any other row (Paused, Activated,
  Trimmed, Depot configuration, Stopped), when the warp is back at 1x with nothing owed, or when the
  route's ordinary rows would be needed again (a rewind split, below).
- One accessor reads a table back as the per-run rows it stands for
  (`RouteEventLog.ExpandRunTable`, no allocation for the common counts), and every consumer that
  needs runs reads through it: the rewind retire (`RouteEventRetire`: a table is split at the cutoff,
  the later part retired and handed to `ChainTipRouteCargo.CaptureRetiredRouteCargo` as per-run rows,
  so its per-row UT match is unchanged), the counter rebuild (`RouteRewindClassifier.ReconstructCycleCounters`),
  the replay backstop (`IsDispatchAlreadyLogged`: a cycle id inside a table is logged), the window
  retire on a save load inside a rewind window (`RetireUnheldWindowRows`), the ListHandles seam, the
  Logistics window's last-delivery lines and flow display. Step 3 greps every `RouteEventLog.Events`
  and `RowsForRoute` / `RowsForCycle` reader (15 files on main) and names each one's decision in the PR.
- Save format: an additive event type, no bump (`docs/dev/design-save-format-policy.md`). An older
  build drops the unknown rows at load (`RouteEventLog.LoadFrom` drops unreadable events), which on
  a downgrade loses those runs' History rows only: cargo is in the vessels, cursors and counters are
  on the route node. A golden round-trip test pins the node.
- Size target: 10,000 runs at about 3 per tick under 100 KB in the save; pinned by a test.

### 4.8 The Route History (R5)

- A catch-up of 3 runs or fewer shows today's rows ("Run 13: Sent", "Run 13: Delivered ...")
  (R8).
- More than 3: one row per catch-up and stop, at the `runUT` of its last run:
  `Runs 13 to 60: Delivered 19,200.0 LiquidFuel` (amount first, as every cargo text in the window),
  with `, held 4 times` appended when runs inside it were held, `(cost 9,600.0 Ore)` when the origin
  paid, and the Location / Vessel columns of that stop. A multi-stop route gets one such row per stop
  that took or gave cargo, because one row cannot name several places. Pickups read
  `Runs 13 to 60: Picked up ...`. Run numbers count dispatched runs only, as today (a held run has no
  number).
- The threshold is the owner's (R8); the wording is this plan's.

### 4.9 Logging

- One Info line per tick that flew windows: `Route catch-up: flew N window(s) for M route(s)
  ut=... first=... last=... held=H carried=C budget=hit|ok ms=...` (summary, not per run).
- Per run: today's lines stay (`FIRED full cycle`, `BLOCKED kind=`, `dispatch fired`, `last dock
  reached`), so the 15 specs that key on them keep reading them; each gains `runUT=`. The
  `warp jump=` and `firing ONCE and snapping forward` lines are deleted; IR-6 / IR-6T are re-pinned
  (section 6).
- The table writer logs open / append-batch / close per catch-up (one line each, counts).

## 5. Build steps

Each step is its own PR with its own tests, CHANGELOG / todo / design doc lines in the same commit
(CLAUDE.md "Documentation updates"), and one clean review before merge.

1. Clock and owed windows (pure, no behaviour change): `TryGetDockInstant`, the monotonic property
   test per unit kind, closed form equals bisection on flat units, `NextOwedWindow`, the two kinds
   of cursor reset and `CursorSeedPending` (4.2). xUnit only.
2. The run queue in the tick (the behaviour change): single-stop and multi-stop fed one window at a
   time, rows and gates at the instant, D5 / M5-1 deleted, the budget and carry-over, the cursor-reset
   audit. Tests: rewrite `WarpJump_FiresOnce_SnapsForward` and
   `WarpPastCyclesAndWindows_FiresEachDueWindowOnce_BumpsOnce` to deliver every run; extend
   `RouteTimelineFuzzerTests` with the invariant "same event log at 1 s ticks and at one big tick"
   over random route sets, including a chain (route A fills the depot route B starts from) and a
   linked pair; a destination that fills mid-warp (later runs held, no debit); a dry source mid-warp
   (R6); the budget (65 windows owed: 64 now, 1 next tick, same totals); a reload in the middle of a
   backlog; the save/load-between-ticks cases of 4.6 (delivered exactly once); Activate at A, a tick
   at A+1, one tick at A+10 periods: 10 runs; a cadence change and a rewind reset owing no backlog;
   no loop unit for N periods owing no backlog; a time jump draining under the raised budget (R7).
   `runUT` written and read back. Design doc 10.7, 0.9,
   9 and 19.4 M5 rewritten in the same commit; user guide "Supply routes" gains one sentence on warp;
   one CHANGELOG entry (under 1.0.6).
3. The run-length rows (storage): type 102, the fold rule, `ExpandRunTable`, every consumer from 4.7, the
   codec, the golden and size tests, the rewind split test (cutoff inside a table: retired runs reach
   the chain-tip capture one by one; counters rebuilt equal to an unfolded log).
4. The Route History summary rows (`RouteHistoryBuilder`): threshold, wording, multi-stop per stop,
   tests on the pure builder.
5. Lanes on the PC (section 6), then the todo A1 entry closed.

Who builds: the owner starts this work from another account (12-16 13:04Z). This plan is the brief;
the build follows its steps and reads section 9 first.

Steps 3 and 4 can be built in parallel after step 2. Step 2 is the risky one (shared tick, every
route); it gets the full review.

## 6. Lanes

- IR-6 (re-pin, `rover-route-recorded`): phases A and B unchanged (one window per tick); phase C
  now expects every run of the warp flown and held (`skippedCycles` equal to the runs in the
  interval, computed from the measured period, not 688), no `warp jump=` line, the tank unchanged.
- IR-6T (Tracking Station twin): same re-pin.
- IR-6b `IR-6b-route-warp-runs-folded`, FLOWN GREEN `2026-12-22_0502`. Not on IR-6's host: its
  destination has six inventory slots and a run takes three, so two runs fit, and a warp of at most
  three runs keeps ordinary rows. On `bdock-redock-transfer-recorded` with the origin's Ore tanks
  full and the destination's empty (new `liveState` words `full` / `empty`), five runs of 45 Ore
  fit. A 50x warp over N = 4 runs, a cold load, one time jump over the same four from the save
  before them (the R7 lane, folded in), and run 5 at normal speed. Numbers from
  `RouteWarpLaneFixtureTests`.
- The multi-stop warp is a second half of RVR-22 (2026-12-22, green `2026-12-22_0508`): two runs, four
  windows, the most `rover-relay-c` holds; a multi-stop fold stays in `RouteRunTableTests`.
- IR-5 (Mun route) and H34 / H77 (inter-body) re-read 2026-12-22 against the stored run rows: IR-5
  arms one send-once run and H34 / H77's in-game cells fire one cycle and read the expanded rows,
  so no pin changes.
- A chain lane (route A feeds the depot route B starts from) only if the fuzzer leaves a doubt; no
  committed host has two linked depots today.

- Lanes whose Parsek time jump or warp crosses several runs of an ACTIVE route now fly every run
  (R7) where they pinned one fire: re-read and re-pin with their next flight. From the specs
  (2026-12-19 grep of `RouteCommand` activate followed by `TimeJump` / `WarpToUT`): IR-1 and IR-2
  (forbid `BLOCKED kind=DestinationFull` and pin `skipped=0` after a jump of about 12 periods: under
  2b the first run delivers and the rest hold DestinationFull), H59, V27M, RCN-1, RS-1, RSF-1,
  GUI-20, IR-12, LSD-5 (the jump to 10000) and H58 / H79 / IR-13 (Activate after the jump re-anchors,
  so likely unchanged). Send-once lanes (RVR-2, RVR-7, RVR-16) fly the OLDEST owed run instead of
  the newest and then pause: the same cargo, a lower cycle number; their patterns are regexes.
  The log literals the lanes match were dry-checked against the C# with Python `re` (Appendix C):
  every line a spec matches keeps its old text, new fields only after it, except the retired
  `warp jump=` / `firing ONCE` / `highest deliverable window` lines (IR-6 / IR-6T re-pinned) and
  lines no spec matches (the multi-stop `firedWindows=` wording, the `DOCK CROSSING confirmed`
  fields).

## 7. Risks

1. Lag after a very long jump: a time jump of months with very short routes leaves a backlog that
   drains in the first frames after the jump under the raised budget (4.4), each row carrying its
   run's `runUT`.
   If a recording of an endpoint were committed during that drain, its snapshot would miss cargo
   whose rows say it was delivered earlier (`ChainTipRouteCargo` matches by UT). The player cannot
   fly during a warp, and the drain is seconds long; step 2 logs a Warn if a commit happens while a
   backlog is open, so a real case is seen.
2. The monotonic clock assumption (4.1): if a unit kind breaks it, those windows use the tick UT
   (one Warn), so runs are still flown but their order across routes may be off by a frame.
3. Per-run cost of loaded endpoints: `Part.TransferResource` per run is heavier than a snapshot edit;
   the time budget caps it.
4. Save growth before step 3 lands: steps 2 and 3 should ship in the same release.
5. Downgrade to a build before step 3 drops folded rows (4.7): History only.

## 8. Questions for the owner (asked on cards 2026-12-16, all answered)

- Q1. Does Parsek's own time jump (Real Spawn Control's jump to a vessel's moment) deliver every run
  in the skipped time, like a warp? ANSWERED 13:07Z: "Yes, same as warp" (R7).
- Q2. How many runs of one catch-up keep their own rows before they become one summary row?
  ANSWERED 13:07Z: "Up to 3 runs" (R8).

Settled earlier and not asked again: R5 (summary row when many) and R6 (a dry source delivers
nothing), answered on cards at 12:54Z and 12:56Z.

## 9. Review of rev 1, and what rev 2 changed

One clean review (a fresh agent, the code on main bdf17f1). Its findings and what changed:

1. Blocking: rev 1 stamped each row with its run's instant. The rewind retire, the replay backstop
   and the chain-tip cargo match all assume a row's UT is when it was written. A run whose instant
   is before a save but whose tick is after it would survive a load to that save and then be flown
   again: delivered twice. Fixed: rows keep the write UT; the instant is the additive `runUT` key
   (4.3), with the save/load test of 4.6.
2. Blocking: rev 1's "seed -1 to newest minus one" rule was wrong both ways. Only
   `RestartLoopObservation` moves the anchor; seeding there drops the runs of a warp that starts
   right after Activate. The resets that keep the old anchor need the seeding. Fixed: two kinds of
   reset and `CursorSeedPending` (4.2), with the Activate-then-warp test.
3. Gap: a tick with no resolvable loop unit kept the cursors, which would read as a backlog later.
   Fixed: it sets `CursorSeedPending` (4.2).
4. Multi-stop: `cycleLastDockReached` and the blocked-cycle snap are tick-scoped; named and ruled
   (4.3).
5. Storage: run-length rows are simpler than a delta-encoded table at the same size (4.7).
6. Second opinions on the two questions: agreed with both recommendations, and suggested draining a
   time jump's backlog before the player can act (the raised budget, 4.4). The owner then picked
   both recommendations.

## A1 x A4: the warp catch-up and instant docks touch the same code

Proposed 2026-12-19 by the route docs audit, not an owner ruling. Both plans change how a run is
counted (`plan-route-warp-catch-up.md` R4, todo ROUTES-FINISH-1-0-6 A1 and A4), and neither plan
says what the other does to it:

- The closed form. Warp catch-up 4.1 takes the closed form (`PhaseAnchorUT + k * cadence + dock
  phase`) only for a flat unit with no loiter cuts, and bisects every other unit (up to 60 steps a
  window), counting on such units being few and their runs far apart (4.1, "Cost"). Instant docks
  step 2 puts cuts on exactly the flat ground routes (the first cuts on the FlatInterval basis), so
  after it every ground route with a middle stop leaves the closed form; at 100000x a 50 s route
  owes about 33 windows a frame (warp catch-up 4.4), each one a bisection.
- Folding. Warp catch-up 4.7 never folds the runs of a non-flat unit into a run-length row, the
  storage its risk 4 exists for; after instant docks step 2 those ground routes stop folding.
  Instant docks section 2 rule 4 (the computed wait can differ from run to run) also breaks the row's
  "first instant + period" encoding of run instants.
- Cursor resets. Warp catch-up 4.2 files every cursor reset as either a move of the anchor to the
  press or a `CursorSeedPending` reset. Instant docks step 2's O8 re-baseline (existing routes
  shorten at once, loop cursors re-baselined with no fire) is a new reset that keeps the anchor and
  changes the cadence; unless it sets `CursorSeedPending`, the warp queue reads the shorter cadence's
  cycle indices as an owed backlog on the first tick after the load (warp catch-up section 9,
  findings 2 and 3).
- The countdown. `RouteLoopClock.TryComputeSecondsToNextDockCrossing`, whose arithmetic warp
  catch-up 4.1 reuses for the closed form, is on instant docks' 9.1 list of readers that refuse a
  unit with cuts.

Rule: whichever of the two lands second owns (a) the closed form for a unit with cuts, (b) folding
of run rows on a unit with cuts, and (c) the O8 re-baseline filed under `CursorSeedPending`.
Proposed order (`docs/dev/supply-routes-index.md` section "Build order"): warp catch-up steps 1 and
2 before instant docks step 2, so instant docks adds one reset kind to a list the warp build has
already audited.

## Appendix B. The cursor reset audit (step 2a, 2026-12-19)

Step 2a (todo ROUTES-FINISH-1-0-6 A1, task T1.2a of `plan-routes-1-0-6.md`) files every write of a
loop cursor (`Route.LastObservedLoopCycleIndex`, `RouteStop.LastFiredCycleIndex`) and every way back
to a ghost-driving status under the two kinds of 4.2. Kind 1 moves the loop anchor to the press and
clears `Route.CursorSeedPending`; kind 2 keeps the anchor and sets it through
`RouteOrchestrator.MarkCursorSeedPending` (one `seed pending (<reason>)` Info line per flag change).
Nothing reads the flag in the tick yet: step 2b's queue seeds on it (`SeedPendingCursors`). Lines are
on branch `claude/route-warp-catch-up-2a`; files are under `Source/Parsek/Logistics/`. Cells:
`RouteCursorResetKindTests` (one per site), `RouteStoreValidationTests.Revalidate_Missing*Seed*` /
`*LeavesTheFlagClear`, and `RouteOwedWindowTests.Activate_MovesTheAnchor_AndClearsAPendingSeed`.

Cursor resets:

| Site (file:line) | What it does | Kind | Flag |
|---|---|---|---|
| `RouteOrchestrator.cs:314` `RestartLoopObservation` (from Activate :277, Send once from Paused with no run under way :161, endpoint rescan to Active :429) | cursors -1, `LoopAnchorUT` = press | 1 | cleared (:331) |
| `RouteCadence.Running.cs` `ApplyMultiplier`, flat clock or launch list (2026-12-24) | between runs: cursors -1, anchor moved to the earliest next launch. With a run in the air: anchor at its launch, a dock it has made at 0, the others -1 | 1 | cleared |
| `RouteCadence.cs` `ApplyMultiplier`, no unit or no live UT | cursors -1, anchor kept | 2 | set, loop routes only (`cadence-change`) |
| `RouteCadence.cs:301` `ApplyMultiplier`, windowed (ReaimWindows) | cursors re-baselined to the current dock cycle, anchor kept | 2 (already re-baselined) | set (:320, `cadence-change-windowed`); the seed moves nothing |
| `RouteRewindClassifier.cs:148` `ResetCycleStateForRewind` | cursors -1, anchor kept | 2 | set, loop routes only (:163, `rewind-reset`); not counted in its return |
| `RouteLoadReconcile.cs:433` `RestoreLoopPositionFromSave` | the save's cursors, anchor and flag together (:410, :436) | restore | the save's own; a route not restored (missing, clock changed (anchor goes back to the save's, cursors stay -1), save newer than the cutoff) keeps the rewind reset's flag |
| `RouteOrchestrator.LoopCrossings.cs:1088` `ApplyWindowBasisTransition` (Engage, its -1 floor, Decline) | cursors re-baselined into the other index space, anchor kept | 2 (already re-baselined) | set (:1096, `basis-engage` / `basis-decline`); the seed moves nothing after a Decline or a single-stop Engage, and after a multi-stop Engage raises a stop whose dock this cycle has not passed by one cycle (Engage owes that stop's previous window, the seed owes the cycle whole; step 2b picks one) Step 2b: the seed wins, the cycle is owed whole (Appendix C) |
| `RouteRewindClassifier.cs:673` `ResetToFreshForMaterialize` | cursors -1, anchor -1, status Paused | 1 (no anchor; Activate / Send once restart) | cleared (:676) |
| `RouteBuilder.cs:604` creation | cursor -1, anchor = creation | 1 | default false |
| `RouteTrimService.Apply.cs:459` | copies cursors, anchor and flag together (Paused route, no run under way) | copy | copied |
| `RouteOrchestrator.OwedWindows.cs:267-296` `SeedPendingCursors` | the seed itself | - | clears |
| `RouteOrchestrator.LoopCrossings.cs:314, 360, 403, 686-689, 785-788, 890, 920` | the tick's fire and snap advances | not a reset | untouched (step 2b rewrites them) |

The station ladder base (lock plan `plan-route-destination-lock.md` 4.6 item 4, step 2b part 2,
branch `claude/route-ladder-2b-wire`): a two-station route's cursors count the ladder chain's
absolute cycles from a base the route stores (`Route.LadderBase*`, `Route.LadderNext*`), so every
site above that moves the cursors names it too:

| Site (file:line) | What it does to the base |
|---|---|
| `RouteOrchestrator.cs:320` `RestartLoopObservation` (Activate, Send once from Paused, endpoint rescan) | cleared with the cursors |
| `RouteCadence.cs` `ApplyMultiplier`, no unit or no live UT | cleared |
| `RouteCadence.cs` `ApplyMultiplierToLadder`, station ladder unit | kept with the cursors (no seed); only the announced launch is cleared |
| `RouteCadence.cs:321` `ApplyMultiplier`, windowed | cleared (the windowed unit is no ladder) |
| `RouteRewindClassifier.cs:160` `ResetCycleStateForRewind` | cleared |
| `RouteLoadReconcile.cs:442` `RestoreLoopPositionFromSave` | the save's, with its cursors |
| `RouteRewindClassifier.cs:681` `ResetToFreshForMaterialize` | cleared |
| `RouteTrimService.Apply.cs:473` | the scratch route's (none: cleared) |
| `RouteCodec.cs:494` load | a half-written or invalid point dropped |
| `RouteOrchestrator.LoopCrossings.cs:778` `ReconcileCursorClock` | cleared when the unit is no ladder (one Info line); recorded on a ladder unit (`RecordLadderBase`) |
| `RouteOrchestrator.OwedWindows.cs` `SeedPendingCursors`, `RouteOrchestrator.LoopCrossings.cs` `ApplyWindowBasisTransition` | untouched: the seed raises cursors inside the chain the base already numbers; a windowed unit is never a ladder, so the next tick clears the base there |

Ways back to a ghost-driving status (the eight `TransitionTo(RouteStatus.Active` sites, and one
more the plan's count missed: `RouteStore.cs:1763` `TransitionTo(next)` in `RevalidateSources`):

| Site (file:line) | From | Kind | Flag |
|---|---|---|---|
| `RouteOrchestrator.cs:284` Activate | Paused | 1 | cleared |
| `RouteOrchestrator.cs:175` Send once, no run under way | Paused | 1 | cleared |
| `RouteOrchestrator.cs:175` Send once, run under way | Paused | 2 | set (:170, `send-once-run-under-way`); see the open point below |
| `RouteOrchestrator.cs:434` endpoint rescan | EndpointLost | 1 | cleared (Paused baseline: stays Paused, flag untouched) |
| `RouteRewindClassifier.cs:173` rewind reconcile | InTransit (running) | within the rewind reset | set by :163 |
| `RouteRewindClassifier.cs:399` rewind status derivation | Paused | within the rewind reset | set by :163, then the save's on restore |
| `RouteStore.cs:1763` source recovery (new finding) | MissingSourceRecording | 2 | set when the new status is ghost-driving, loop routes only (:1772, `source-recovered`) |
| `RouteOrchestrator.Delivery.cs:138, 158, 526` delivered | InTransit / Active (running) | not a way back | untouched |

Left unmarked on purpose: the tick's pre-anchor / degenerate early return
(`RouteOrchestrator.LoopCrossings.cs:136`). Before the phase anchor every cycle from 0 is really
owed (the anchor sits at the press), so a seed there would drop the runs of a warp that starts right
after Activate. A degenerate span that later recovers would leave stale cursors; step 2b decides
whether that case can arise. Step 2b: a degenerate span (zero or broken) counts as a stretch with no loop unit, so it
sets the flag after the same 60 game-second grace (Appendix C); the pre-anchor return stays unmarked.

Open points for step 2b:
- Send once on a route paused mid-run sets the flag, but `SeedPendingCursors` raises every cursor
  to the newest first-window cycle minus one, which would drop the rest of the run under way (debited
  at its dispatch). The seed must let that cycle finish first (today's tick finishes it at the next
  crossings), or this site needs its own rule.
  DECIDED in step 2b (Appendix C, item 1 and 2): the seed waits while a run is under way.
- The no-unit tick sets the flag on the first frame a route has no unit. If the unit is missing for
  a frame after every load (the mission not built yet), the seed would then drop a backlog owed
  across a save and load; check how often the no-unit return fires on a load before wiring the seed.
  DECIDED in step 2b (Appendix C, item 4): the flag is set only after 60 game-seconds without a unit.
- Instant docks' O8 re-baseline (section "A1 x A4") joins the kind-2 list and calls
  `MarkCursorSeedPending`.

## Appendix C. Step 2b as built (2026-12-19)

Branch `claude/route-warp-catch-up-2b` (task T1.2b of `plan-routes-1-0-6.md`). Files under
`Source/Parsek/Logistics/` unless named.

The tick (`RouteOrchestrator.Tick` -> `PrepareLoopRoute` per loop route -> `RunLoopRouteQueue`,
`RouteOrchestrator.CatchUp.cs` and `RouteOrchestrator.LoopCrossings.cs`):
- Preparation per ghost-driving loop route: resolve the loop unit (none: `NoteNoLoopUnit`), the hold
  observation, the clock arguments, the window basis and its transition, then the seed
  (`TrySeedPendingCursors`). The route enters the queue with its first owed window
  (`NextOwedWindow`), or not at all.
- The queue flies the earliest window across all routes (its dock instant; ties in the tick's route
  order), one at a time: `FlySingleStopWindow` (one run) or `FlyMultiStopWindow` (one stop window:
  the dispatch at the carrier stop, a delivery at each later stop, the cycle closed at the last).
  After each window the route's next owed window is read again (after a seed if one is pending);
  a window that left the route not ghost-driving (an armed pause consumed, EndpointLost) drops the
  route for the tick with one Info line (`left ghost-driving`).
- Rows: written at the tick UT as before, with the run's instant in the additive `runUT` key
  (`RouteEvent.RunUT`, `HistoryUT` falls back to `UT`; `RouteEventLog.BeginRunStamp` /
  `EndRunStamp` bracket one window). The Route History lists a run at `HistoryUT`.
- Budget: 64 windows or 4 ms per tick (the clock is checked only after a window is flown, so a tick
  always flies one), 4096 windows or 250 ms after a Parsek time jump (`NoteTimeJump`, called by
  `TimeJumpManager` after the jump) until that backlog drains. While a backlog is open
  `ParsekScenario.Update` ticks every frame (`RouteOrchestrator.CurrentTickIntervalSec` = 0). One
  summary line per tick (`Route catch-up: flew N window(s) for M route(s) ... held= carried=
  budget=`), rate-limited to one line per 5 s: Info when it flew more than one window, Verbose
  otherwise; each run keeps its own FIRED / BLOCKED line. A tick that finds no committed route
  closes an open backlog and a time jump's raised budget.
- Deleted: the single-stop `warp jump=` collapse, D5 (`RouteLoopClock.ComputeHighestDeliverableWindow`)
  and the multi-stop M5-1 retarget and catch-up passes. A multi-stop route never stops in the middle
  of a cycle except where 1x does (EndpointLost at the first window leaves the later windows to the
  next tick that finds the route running again).
- `RouteLoopClock.TryComputeSecondsToNextDockCrossing` on a unit that carries hold args counts to
  the drawn dock instant (`TryComputeSecondsToNextDockInstant`, bisection on the drawn clock) instead
  of the flat phase.
- Session state reset at every routes load (`RouteStore.LoadRoutesFrom` -> `ResetCatchUpSessionState`),
  which also drops a test clock override. The elapsed-time test seam (`CatchUpElapsedMsForTesting`)
  is null outside a test: `RouteStore.ResetForTesting`, which in-game tests call inside KSP, sets it
  back to the live clock; the xUnit fixtures whose ticks fly several windows install the frozen
  clock themselves (`FreezeCatchUpClockForTesting`), and the in-game tests whose one tick flies
  several windows tick through `TickWithFrozenCatchUpClockForTesting`, which restores it after
  the call.

The open points of Appendix B, decided:
1. Source recovered with a run under way (`RevalidateSources` restoring a ghost-driving status with
   the flag set): the seed waits while `IsLoopCycleUnderWay` (a multi-stop cycle whose dispatch was
   logged and whose stops disagree); the queue finishes the debited cycle, then seeds in the same
   tick. Test: `RouteWarpCatchUpTests.SourceRecovered_WithARunUnderWay_FinishesTheRunThenSeeds`.
2. Send once on a route paused mid-run: the same rule; the cycle under way finishes and its last
   window honors the armed pause, so the route pauses after it. Test:
   `SendOnce_PausedMidRun_FinishesThatRunAndPauses`.
3. Multi-stop Basis Engage: the seed wins; the cycle whose dock the Engage re-baselined is owed
   whole, applied the same tick after the basis transition. Test:
   `BasisEngage_MultiStop_TheSeedWins_TheCycleIsOwedWhole` (the 2a cell
   `RouteCursorResetKindTests.BasisEngage_MultiStop_TheSeedRaisesTheStopNotYetDocked` stays).
4. A tick with no loop unit right after a load: the flag is set only after a stretch of 60
   game-seconds with no unit (or a degenerate span); a unit that comes back sooner keeps the backlog.
   Tests: `NoLoopUnitForAFrameAfterALoad_KeepsTheBacklog`, `NoLoopUnitForManyPeriods_OwesNoBacklog`,
   `RouteCursorResetKindTests.NoLoopUnitTick_SetsTheSeedOnceAfterTheGrace_MovesNoCursor`.
5. A 2a-build save with a long-set flag: the seed never lowers a cursor, and a 2a cursor lags the
   current window by at most one, so nothing due is dropped and nothing is flown twice. Tests:
   `FlagFromA2aSave_OverCurrentCursors_DropsNothing`, `FlagFromA2aSave_OverCursorsOneRunBehind_KeepsThatRun`.

Other tests (section 5 step 2): `RouteWarpCatchUpTests` (destination full and dry source mid-warp,
two routes interleaved, a linked round trip alternating in one big tick, 65 owed, a reload and saves
between ticks, the time jump drain, Activate then ten periods, the kind-2 resets, `runUT` and the
History, the hold-unit countdown), `RouteTimelineFuzzerTests.OneBigTick_WritesTheSameLogAsOneSecondTicks`
and the chained fuzzer (route A feeding route B's depot) ordered by run instant,
`RouteLoopDeliveryFireTests.WarpJump_FliesEveryOwedRun_NotTheDockAhead`,
`RouteMultiStopFireTests.WarpPastCyclesAndWindows_FliesEveryWindowOfEveryCycle`,
`RouteInterBodyFireTests` (each residual window decided on its own), `RouteTickScalingTests`.

Not built here: the held-run verdict cache of 4.4 (each window runs its gates), the run-length rows
(step 3) and the History summary rows (step 4); a long catch-up writes one row per run until step 3.

Log literals the lanes match (dry-checked 2026-12-19 with Python `re` against a line built from the
C# format, for every spec under `harness/scenarios`): `BLOCKED kind=... - no run, holdRow=`,
`FIRED full cycle (dispatch+debit+delivered) at ut=...; snapped lastObserved=N completedCycles=N`,
`cMin=N dispatch fired (carrierStopIndex=0)` and `SKIPPED by cadence modulo (N= anchor= basis=) -
marker advanced, nothing emitted` keep their text and gain a trailing `runUT=`. The multi-stop
`dispatch already logged - firing only the due window(s), no re-gate` (IR-12, RCN-1) keeps its text
and gains a trailing `stop=N`; the single-stop `no dock crossing (dockCycleIdx=N) - ut=...` (V18T)
keeps its text, `dockCycleIdx` the cycle whose dock most recently passed; the route event log's
`Added event: ... ut=... total=N` (MINE-16, RVR-24, RVR-25) gains a trailing `runUT=` only on a row
a run writes. xUnit cells hold the lane regexes (`RouteMultiStopFireTests.SecondWindow_DispatchAlreadyLoggedLine_MatchesTheLanePattern`,
`RouteLoopDeliveryFireTests.PreDockTick_DoesNotFire_ThenFiresAtDockPhase`, the H34 cell in
`RouteInterBodyFireTests`). `cMin=` now names the window's own cycle. Changed with no spec
matching it: `DOCK CROSSING confirmed` (now `dockCycleIdx= runUT= instant= recordedDockUT=`). Gone:
`warp jump=`, `firing ONCE`, `highest deliverable window`, `hit max catch-up passes`, the multi-stop
`firedWindows=` wording.
