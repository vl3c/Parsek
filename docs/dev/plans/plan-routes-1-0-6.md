# Plan: the 1.0.6 supply route work, split into features and tasks

READ FIRST (2026-12-23): HISTORY of what was built. The order of everything still open, for loops and
routes, is `plan-one-launch-planner.md` section 4, and only there. A row or task below that is not
marked built is carried over there. Owner decisions: `docs/dev/supply-routes-index.md` section 5.

Rev 3, 2026-12-20 (the states in the task tables are kept up to date, last 2026-12-22). Rev 2,
2026-12-19, on main 59c45e928 (rev 1 had a Fable review the same day, SOUND WITH CHANGES;
rev 2 takes in every change it asked for, listed in section 10). Section 3 (F2) and the
owner questions of section 9 were brought up to date on 2026-12-19 with the owner's station timing
rulings (the fallback ladder, `plan-route-destination-lock.md` rev 3). The owner asked for "a clear plan split in features and
tasks, then a Fable review of the whole plan, then start working on it with opus agents"
(2026-12-19 13:39Z). This page is that plan: one list of every 1.0.6 route feature, its tasks, what
each task waits on and its state. It does not redesign anything: each feature keeps its own plan
document, which stays the authority for the how. The work list it is built from is todo
`ROUTES-FINISH-1-0-6` (`docs/dev/todo-and-known-bugs.md`, sections A to D); the index of every
route document and ruling is `docs/dev/supply-routes-index.md`.

Rev 3, 2026-12-20, on main 8c707d52d: task states brought up to date (sections 1 to 6), section 9
rewritten. The owner ruled the A to B to C question (Q1, card 2026-12-20 14:43Z "Wait docked at B")
and moved every remaining route step into 1.0.6 (2026-12-20 14:45Z: "these all look like things we
can work during the next few days and integrate in this version"), lock plan steps 6 and 7 and
instant docks step 5 included. The order of all remaining 1.0.6 route, solver and loop work is
`plan-one-launch-planner.md`; this page keeps the per-task detail.

## 0. How the work is run (owner rules, unchanged)

- Opus agents build; every PR gets one clean-context review before it merges. A Fable review runs
  only when the owner asks for one (owner, 2026-12-20 14:34Z; this replaces the earlier rule of a
  Fable review of each proposal and of each feature).
- Each task below is one PR unless it says otherwise, built in its own worktree and branch, with
  its CHANGELOG, todo and design doc lines in the same commit (`.claude/CLAUDE.md`).
- A task that adds or changes in-game behaviour is flown on the owner's PC before it merges (lanes
  under the owner's standing approval; the coordinator hands out PC turns). A failed flight is
  filed in the todo, never re-run away.
- Owner questions go on decision cards, with a Fable second opinion; work on the recommended
  answer continues where it is small and easy to drop (project speed rule 1).
- Done items are crossed out in the todo; the route docs and plans are updated after each fix.
- Route PR descriptions keep the "Requested by" line (owner card 2026-12-19, todo C7).
- One owner for lane merges: every lane PR regenerates `docs/dev/flight-profiles.md` and edits
  `docs/dev/autotest-status.md`, so lane PRs merge one at a time, each rebased on the last. The same
  holds for `scripts/arch/facts_pins.toml`: re-pin after the rebase, one merge at a time.

## 1. Features at a glance

| Feature | What the player gets | Plan | Todo | State 2026-12-22 |
|---|---|---|---|---|
| F1 Warp catch-up | A warp or a Parsek time jump delivers every run that came due | `plan-route-warp-catch-up.md` rev 2 | A1, C1, C2 | steps 1 to 5 and A2 at warp built (#3316, #3321, #3336, 2026-12-22), lanes green (IR-6b `2026-12-22_0502`, RVR-22 `2026-12-22_0508`) |
| F2 Station timing (destination lock and ladder) | A two-station route leaves the live start station and docks at the live destination, with a fallback ladder so no route stops for good | `plan-route-destination-lock.md` rev 4 | C3, A3 | steps 1 to 3 merged (#3323, #3349, #3351, #3353, #3356; LSD-7, LSD-8, LSD-10 green), step 4 built 2026-12-21 (LSD-11 green `2026-12-22_0045`); step 5 built 2026-12-22 (LSD-12 green `2026-12-22_2353`); steps 6 and 7 open, all in 1.0.6; Q1 ruled 2026-12-20 |
| F3 Instant docks and waiting cuts | Docked waits leave a route's run; orbit waits cut in whole station orbits | `plan-route-instant-docks.md` rev 2 | A4, C5 (first half), `ROUTE-DOCKED-TIME-IN-RUN` | step 1a merged (#3320), step 2 (ground stops) built 2026-12-22 (RVR-28 green `2026-12-22_2211`); steps 3 to 5 open, all in 1.0.6 |
| F4 Trim follow-ups | A flight that qualifies only once trimmed is offered as a route | design 6.8 | C5 (second half), D1, D3, D5 | D3 and D5 merged (#3318); T4.1d built 2026-12-21; T4.2 built 2026-12-22, lane RVR-26 green `2026-12-22_1815` |
| F5 Proving lanes | Every route feature flown green in a real game | this page, section 7 | B1 to B13, A2, A3, C6 | partly green |
| F6 Route bugs | Known route defects fixed | the todo entries | section 6 below | T6.3 merged (#3332); the rest open |
| F7 Close-out | Docs, PDFs, the owner's career play | this page | A6, D4 | owed at the end |

Order between features (owner card 2026-12-19 "Warp first, then instant docks", index section 6):
F1 steps 1 and 2 land before F3 step 2; F2 step 1a waited for the trajectory solver thread's W1
orbit-arrival PR (merged, #3315); F3 step 4 and lane B7 are coordinated with the solver thread. F4, F5 and
F6 tasks run alongside where they touch other files.

## 2. F1 Warp catch-up (A1)

Owner rulings R1 to R8 (plan section 1): a warp, and Parsek's own time jump, deliver every run that
was due, one rule for all routes; up to 3 runs of one catch-up keep their own Route History rows,
more become one summary row; a dry source delivers nothing; a paused route owes nothing.

| Task | Content | Waits on | State |
|---|---|---|---|
| T1.1 | Plan step 1: dock instant (closed form on flat units, bisection elsewhere), `NextOwedWindow`, the two kinds of cursor reset, `CursorSeedPending` (saved as an optional key). Pure, no behaviour change, xUnit. | nothing | DONE, PR #3316 |
| T1.2a | Plan step 2, inert half: set `CursorSeedPending` at every kind-2 reset (the cadence change, a rewind not restored, the Engage floor, the no-unit return) and audit the 8 `TransitionTo(Active)` sites. Nothing reads the flag yet, so no behaviour change. | T1.1 merged | DONE, PR #3321 |
| T1.2b | Plan step 2, the behaviour change: the run queue in the tick for single- and multi-stop routes; rows and gates at each run's instant (`runUT` key, rows keep their write UT); the budget and carry-over; delete D5 / M5-1; the fuzzer invariant "same event log at 1 s ticks and at one big tick"; check `TryComputeSecondsToNextDockCrossing` on hold units; design 10.7, 0.9, 9, 19.4 M5, user guide, CHANGELOG. In the same PR, because it deletes the `warp jump=` collapse they pin: the IR-6 and IR-6T phase C re-pin and one flight of each. Full review (the risky step). | T1.2a merged | DONE, PR #3336 |
| T1.3 | Plan step 3: run-length rows (type 102), fold rule, `ExpandRunTable`, every consumer, codec, golden and size tests, the rewind split test. Ships in the same release as T1.2b (plan risk 4). | T1.2b | BUILT 2026-12-22, sequence step R5 |
| T1.4 | Plan step 4: Route History summary rows in the pure `RouteHistoryBuilder` (threshold 3, wording, multi-stop per stop). Stacked on T1.3, which also edits `RouteHistoryBuilder`; the summary reads the expanded runs. | T1.3 | BUILT 2026-12-22, sequence step R5 |
| T1.5 | Plan step 5, the rest of the lanes: new IR-6b (roomy destination, N computed before the first flight, one summary row), a multi-stop warp lane on `rover-relay-c` (RVR-22 host), a lane for R7 (Parsek's own time jump delivers like a warp), re-read IR-5, H34, H77. Flown before T3.2a, which re-pins the same host. Then todo A1 closed. | T1.2b to T1.4 | FLOWN GREEN `2026-12-22_0502`: `IR-6b-route-warp-runs-folded` (warp, cold load, time jump, next run at normal speed) and a second half of RVR-22 (two multi-stop runs under warp); IR-5, H34, H77 re-read, no pin changed; sequence step R5 |
| T1.6 | A2 at warp (todo A2: "under A1 the same check at warp"): the cargo of each caught-up run lands at its run's instant; an xUnit over the queue plus one lane reading after a warp. | T1.2b | xUnit BUILT 2026-12-22 (`RouteWarpCatchUpTests.Warp_EveryRunsCargoLandsAtItsInstant_AsAtNormalSpeed`); the lane reading rides T1.5: IR-6b's `runUT` pins and its tank reads after the warp |
| T1.7 | `REAIM-S4-DELIVERY-OFFSET-COLD-CACHE`, owned by the solver thread; F1's descent-trigger path is enabled once it is fixed (one small PR here). | the solver thread | DONE, fixed 2026-12-19 on branch `claude/reaim-turn-provider-1797695123`, which also lifts the refusal |

Known gaps carried into the tasks: the descent-trigger path of plan 4.1 was refused until
`REAIM-S4-DELIVERY-OFFSET-COLD-CACHE` was fixed (fixed 2026-12-19, refusal lifted on the same
branch, T1.7); units with hold arguments also use
bisection, and `TryComputeSecondsToNextDockCrossing` may share that gap (T1.2 checks it). A
catch-up lane should use the rails warp, not the forward jump, until
`FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS` (T6.3, built 2026-12-19) is seen fixed in game.

`REAIM-S4-DELIVERY-OFFSET-COLD-CACHE` (an A2 defect: a looped landing route's delivery can read its
arrival re-stitch offset as 0) is owned by the trajectory solver thread, which filed it and is
changing the same code (W1). This plan asks that thread for it and tracks it as T1.7. Owner ruling
Q8 (2026-12-19): landing routes get the warp catch-up only with that fix, never on a fallback
instant.

## 3. F2 Station timing: destination lock and the fallback ladder (C3)

Owner rulings (lock plan section 2): C3 (2026-12-16) locks a two-station route to its destination;
on 2026-12-19 the owner ruled the station timing a per-run FALLBACK LADDER ("Ladder, all four
steps"): rung 1 as recorded when both stations line up (start exact, destination within its
tolerance); rung 2 free extra whole laps of a coast the ship already flew (up to about 30); rung 3
a solver near-copy within +10% delta-v or 5 m/s, extra fuel charged to the route's source (in
1.0.6 since the owner's word of 2026-12-20, was after 1.0.6); rung 4 after about 2 Kerbin days with no earlier rung, timed to the destination only. Also
ruled 2026-12-19: Q3 (no route ship while the destination is moved), Q5 (existing routes switch
at once, even where waits grow), Q6 (looped non-route orbit-start missions with one station change
too, in 1.0.6); the earlier Q4 card is superseded by the ladder. Ruled 2026-12-19: R-1 (the cap is a lookahead), R-2; R-3 and R-4 taken as technical defaults (lock
plan section 3). Ruled 2026-12-20 14:43Z: Q1 (A to B to C), wait docked at B whole B laps until C
lines up, each leg on its own ladder, with instant docks' docked wait (card "Wait docked at B").
Ruled 2026-12-20 14:57Z: F3, rung 3a may fly a solver-made transfer between two stations round one
planet (card "Yes, at one planet only"); moon systems keep the ban.

| Task | Content | Waits on | State |
|---|---|---|---|
| T2.0 | Plan rev 2 and the step 0 characterization cells. | nothing | DONE, merged PR #3317 |
| T2.0r3 | Plan rev 3: the owner's rulings of 2026-12-19 and the ladder's build. | nothing | DONE, PR #3339 (rev 4) |
| T2.0c | Read the `_1815` `ExtractConstraints` reject reason in LSD-5's archived log (a PC session). No longer changes the design (the route focus ignores it). | a PC turn | not started, low; sequence step R12 |
| T2.0b | The seam verb `SetVesselOrbit`, LSD-5 re-aimed on it. | nothing | DONE, PR #3319, LSD-5 green `2026-12-19_1702` |
| T2.1a | Lock plan step 1a: the route names its destination, the extraction and the lock consider only it, dock by UT (in-tree too), the hold on a moved destination. R-4 made (the first-leg station, Q1 default). Owed: its clean review, LSD-6's hold half flown. | nothing | DONE, PR #3323 (e08c66c21) |
| T2.1b | Lock plan step 1b: the ` lock=` field of `FormatReading` alone. | T2.1a | DONE, PR #3323 |
| T2.2 | Lock plan step 2, pure: rungs 1 and 4 (the start station emits a timing constraint and is forced as the exact anchor, two strict stations, the equal-lap rule for a station pair, the 2 Kd cap, rung 4's lone-destination schedule), the ladder log line, xUnit and mutation checks. | T2.1a | DONE: step 2a PR #3349, step 2b PRs #3351 and #3353 |
| T2.3 | Lock plan step 3: the builder wiring, the approach plan on the lock's dock, Q6's lone-station path, the no-launch state in the Next cell; lanes LSD-6 timing half with B6, new LSD-7 (stations out of step: a new `SetVesselOrbit op=phase`), a Q6 lane. | T2.2 | DONE, PR #3356 (880c1965f9): LSD-10, LSD-7, LSD-8 green 2026-12-20; fixed on the way: ROUTE-LADDER-START-STATION-LIVE-PHASE |
| T2.4 | Lock plan step 4: rung 2 on recorded whole-lap coasts (the phasing knob without a pad, route limit 30 laps, strict rung order, the A to B to A return constraint). Lane on fixture T5.0f. | T2.3, T5.0f | BUILT 2026-12-21 on `claude/project-thread-3n1blr`, lane LSD-11 live-proven 2026-12-22; sequence step R3 |
| T2.5 | Lock plan step 5: rung 2 on a coast under one lap (the direct transfer). Last 1.0.6 step; may slip without harm (rung 4 covers). | T2.4 | BUILT 2026-12-22 on `claude/route-direct-hop-local`, lane `LSD-12-route-direct-hop-laps` authored, first flight owed; sequence step R4 |
| T2.6 | Lock plan step 6: A to B to C per leg, every station's hold, the ship waiting docked at B (Q1). | Q1, T3.4, T5.0b | IN 1.0.6 (owner 2026-12-20); Q1 RULED 2026-12-20 "Wait docked at B"; BUILT 2026-12-23 (`plan-one-wait-schedule.md` 4.4), its lane LSD-18 green 2026-12-23; sequence step R8 |
| T2.7 | Lock plan step 7: rung 3 (catch-up hop, then the bent transfer), extra fuel charged to the source. Design pass first. | T2.5, the solver thread | IN 1.0.6 (owner 2026-12-20); 3b first, then 3a (F3 ruled yes 2026-12-20, one planet only); OWNER RULING 2026-12-23 11:31Z (card "Yes, extra fuel up to 2%"): instead of 3b and 3a every such route circles whole laps between two part burns until its destination is in place, `plan-route-catch-up-hop.md`; G1 to G5 and the way back built and switched on 2026-12-23, G6 (lanes) open; sequence step R9 |
| T2.8 | Routes between planets and moons fly by the same rule (owner ruling 2026-12-23 14:00Z): `plan-route-catch-up-hop.md` section 8. | T2.7, track S | OPEN; sequence step R9b |
| T2.9 | Routes from the ground to a station round the same body leave whenever the station passes (owner ruling 2026-12-23 17:31Z): `plan-route-catch-up-hop.md` section 9. | T2.7 | BUILT 2026-12-23, lanes V18T and LSD-19 green; looped missions: see `docs/dev/route-and-loop-rules.md`; sequence step R9c |

T4.1e (the PadAlignLaunch day snap for orbit starts) moved under F2 but is not part of the lock
plan's steps: it stays an open item here.

## 4. F3 Instant docks and waiting cuts (A4, C5 first half)

Owner rulings O1 to O11 (plan section 1): docked time does not count in a run; a ground stop pauses
about 10 s; a station stop waits for the station's lap; every existing route shortens at once; a
stay that cannot be skipped is replayed and flagged amber in the Trim window; one up-front
deterministic schedule over every wait place; routes first, looped missions later. C5's "waiting
cuts" (option D of the 2026-12-12 trim analysis) are this feature (owner card 2026-12-19).

| Task | Content | Waits on | State |
|---|---|---|---|
| T3.0 | Todo D2: Fable review then clean review of step 1a (commit 3fdfcaa, branch `claude/project-thread-y3qgsm`); merge main into it (keep main's plan copy, todo keep-both); PR. | nothing | DONE, PR #3320 (todo D2) |
| T3.1 | Step 1b: probe seam applying a cut list, two probe flights (ground stop cut to 10 s, station stop whole-orbit cut plus a non-whole control). | T3.0 | replaced 2026-12-22 by headless cells on the relay fixture (plan 9.2); the first lanes of T3.2a and T3.3 are the in-game proof; sequence step R6 |
| T3.2a | Step 2, the cut: a cut per landed stay whose remaining run stays on the ground, leaving the 10 s pause (O5); run length, repeat interval, the countdown (counting across cuts) and History times read the shortened run; the O8 re-baseline of existing routes filed as a `CursorSeedPending` reset; RVR-22 re-pin; new two-stop lane on `rover-relay-c-recorded`; RVR-7 / RVR-24 / RVR-25 as regression. | T1.2b, T1.5, T3.1 | BUILT 2026-12-22 (plan 9.2, 9.3): no `CursorSeedPending` reset, the switch waits for the next run; lanes RVR-27 (sent once) and RVR-28 (old save mid-run) authored, IR-12, RCN-1, RS-1, RSF-1, RVR-9, RVR-22 re-timed, flights owed; sequence step R6 |
| T3.2b | Step 2, the Trim window: drop "N of it docked" for a skipped stay, the grey line, the amber line for a stay that cannot be skipped (O9). ~~The depot named by its vessel~~ (DONE 2026-12-22, todo ROUTES-FINISH-1-0-6 D14). | T3.2a | BUILT 2026-12-22 (plan 9.3); the depot and the stops named by their vessels (todo ROUTES-FINISH-1-0-6 D14); sequence step R6 |
| T3.2c | The A1 x A4 items this plan owns because it lands second: the closed form for a unit with cuts and the folding of run rows on such a unit (`plan-route-instant-docks.md` and `plan-route-warp-catch-up.md` section "A1 x A4"). | T3.2a, T1.3 | built 2026-12-22 (plan 9.2), in use since T3.2a; sequence step R6 |
| T3.3 | Step 3: whole-orbit cuts at stations, whole-day cuts on the ground before a flight to orbit. | T3.2c, T5.0c (fixture); F2's T2.0b seam helps | the core for a round trip between two orbiting stations built 2026-12-22, inert (plan 9.4); the switch-on waits for T5.0c, ground stops before a flight to orbit not started; sequence step R6 |
| T3.4 | Step 4: the flexible wait, a design pass first (one deterministic schedule over launch, parking orbits, docked stays, SOI waits); needs an interplanetary fixture with a docked stop (T5.0d). Coordinated with the solver thread, which owns the same scheduling. | T3.3, T5.0d, the solver thread | not started; sequence step R7 (one design pass with the solver track S6) |
| T3.5 | Step 5: looped missions that are not routes (O11). | T3.4 | IN 1.0.6 (owner 2026-12-20); not started; sequence step L5 |

## 5. F4 Trim follow-ups (C5 second half, D1, D3, D5)

| Task | Content | Waits on | State |
|---|---|---|---|
| ~~T4.1~~ | Todo D1: Fable final review of the whole trim build (`plan-route-loop-start-choice.md` R8 / Step F); fixes it finds become tasks here; it also settles the trim plan's two open points (its section 3: the PadAlignLaunch day snap, a Default-start END at a pickup-only stop). | nothing | done: the review ran 2026-12-19; its findings are T4.1a to T4.1d and T4.5 below, the day snap moved under F2 (T4.1e); how an untrimmed route picks its end (the pickup-only END) stays an owner question, untouched by T4.1b |
| ~~T4.1a~~ | Converter output delivered free: cargo a transport's converter made from an input it carried is delivered with no charge for the input. Owner card 2026-12-19: "Charge the converted input". Todo D12. | nothing | done 2026-12-19, branch `claude/route-converter-input-charge`: the input a converter used is charged to the route's depot (start depot on a stop start), a harvest origin or mining start that did not mine it is refused; only inputs of converters that make route cargo count (a fuel cell's fuel never does), and flights recorded before the build are not charged |
| ~~T4.1b~~ | Review D-2: a row's start probe ended at the flight's last stop and the selection refused on it whatever end was ticked (a stop or mining start before a last stop that only loads). Todo D8. | nothing | done 2026-12-19, branch `claude/route-trim-review-fixes` |
| ~~T4.1c~~ | Review D-3 (Apply live on a choice that settles to the current trim, writing a history row) and D-4 (the last hold kept across a trim). Todo D9, D10. | nothing | done 2026-12-19, branch `claude/route-trim-review-fixes` |
| ~~T4.1d~~ | The trim plan's T3 dry build of the loop unit in `Preview` for non-Default choices (`plan-route-loop-start-choice.md` section 3), never built: a trim whose loop unit cannot be built (an inter-body route starting in a parking orbit) is not refused by the preview. | nothing | BUILT 2026-12-21 (`RouteTrimService.LoopUnitRefusal`, sequence step R10; no lane yet). The named example is not a failure: that unit builds, re-aimed or on the flat interval like the untrimmed route. The real gap was a loop that ends up to 1 s before a stop's dock, which the route builder accepts and the loop clock never delivers |
| T4.1e | The PadAlignLaunch day snap for orbit starts (the trim plan's section 3 open point), moved under F2 (destination lock, `plan-route-destination-lock.md`). | F2 | moved to F2 |
| ~~T4.2~~ | Plan and build the trimmed-only candidates (a flight that qualifies as a route only once trimmed, C5). | T4.1 | BUILT 2026-12-22 (sequence step R10): first the gain check an early end could skip (`untracked-gain-in-flight`), then the offer (`RouteTrimService.TrimOfferSearch` / `TrimOfferCache`, design 6.8); xUnit `RouteTrimOfferTests`; no owner question came up. The launch start is offered first (R6), one row per flight (C4), no commit announcement for such a flight |
| T4.2b | Lane `RVR-26-rover-relay-c-trimmed-only` on a derived fixture (one unfinished dock edited into the rover C relay; no committed recording qualifies only once trimmed). | T4.2 | flown green 2026-12-22 (`2026-12-22_1815`); a really flown such flight stays with the owner's play (A6) |
| T4.3 | Todo D3: `ApplyCapturedLogisticsMetadataToRecording` replaces a row's harvest window list when a recorder resumes it (code read): characterize, then fix. | nothing | DONE, PR #3318 (todo D3) |
| T4.4 | Todo D5: delete `RouteCreationFormatters.BuildSummaryBlock` and the one-argument `FormatRejectMessage` with their tests (the two-argument one is live). | nothing | DONE, PR #3318 (todo D5) |
| ~~T4.5~~ | `ParsekScenario.TrimRecordingPastUT` (the quickload-resume trim) did not trim `RouteHarvestWindows`, so mining from the abandoned future stayed on the row and, since PR #3318 merges a resumed recorder's windows into it, would be credited (follow-up of #3318). Todo D11. | #3318 | done 2026-12-19, branch `claude/route-trim-review-fixes` |

## 6. F6 Route bugs

| Task | Todo | Content | State |
|---|---|---|---|
| ~~T6.1~~ | ~~`ROUTE-VISIT-ORIGIN-REDOCK-SPAN`~~ | A route from a depot the transport docked to twice before leaving could not be created. | FIXED 2026-12-21 by the station-ghost fix (73af523d: the depot's own line is cut in every new Default route), pinned 2026-12-22 with recorded-shape ids; a flight that docks twice at its depot origin recorded 2026-12-22 by `RDK-3-origin-redock-record` (fixture `bdock-origin-redock-recorded`), route lane RDK-5 green 2026-12-23; sequence step R11 |
| ~~T6.2~~ | `ROUTE-VISIT-EARLY-DOCK-RENDER` | A dock skipped before the first stop, or on a one-stop route, may not draw like a middle stop. | FIXED 2026-12-21 with `ROUTE-SECOND-VISIT-DESTINATION-STATION-GHOST` (one cause); sequence step R11; no lane yet |
| T6.3 | `FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS` | The forward jump in low orbit turned loaded ships' orbits, the active vessel's included (confirmed by code and decompile read; characterization cell). Fixed per vessel: an orbit that holds stays on rails under the unpack hold and stock places it at its first fixed update; vessels already on rails before the jump too. Gates T5.10 and steers T1.5 and T3.3. Owner Q7: yes, in 1.0.6. | DONE, PR #3332 |
| ~~T6.4~~ | D6 | Multi-stop middle-stop part mask never un-hides on a unit-set change and is not in `BuildSignature` (#3177 review). | FIXED 2026-12-22: the ghost remembers what the mask hid and shows it again, and the signature carries the mask when there is one; sequence step R11 |
| ~~T6.5~~ | D7 | GUIClip error on defocusing the Logistics rename field (owner logs 2026-12-12); reproduce first. | FIXED 2026-12-22 from the code (not reproduced): a rename's commit waits for the next Layout pass (`EditFieldClickAway.TakeCommitOnLayout`), in the Recordings and Missions windows too; sequence step R11 |
| ~~T6.6~~ | A7's D6 | A re-dock flown from the station half became a second stop, at the transport ship itself. | RULED 2026-12-20 "Same station stop"; BUILT 2026-12-22: the flipped window is mapped to its station by the crossed part sets and folds like any re-dock there (`RD_RoleFlippedRedock_IsThatStationsStop`); such a flight recorded 2026-12-22 by `RDK-4-station-flown-redock-record` (fixture `bdock-station-flown-recorded`), route lane RDK-6 green 2026-12-23; sequence step R11 |
| T6.7 | ~~`ROUTE-CREATION-TREE-IDS-UNREAD`~~ (fixed 2026-12-22), ~~`LOOPED-DOCK-LIVE-STATION` leftovers~~ (closed 2026-12-22, step L4: two fixed, the rest moot or accepted; flights owed), ~~`LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED`~~ (built 2026-12-22, step L2), ~~`WATCH-LANE-BDOCK-APPROACH-RECORDED-ABSOLUTE`~~ (closed 2026-12-22) | Re-read against F2; close what F2 makes moot, keep the rest. | re-read done 2026-12-22; sequence step R11 |

## 7. F5 Proving lanes (section B; owner card C6: every item gets a lane)

| Task | Item | Lane | Waits on |
|---|---|---|---|
| T5.0a | fixture | Record a depot-and-two-stations fixture. DROPPED 2026-12-24: STY-1's `station-trio-recorded` holds it, and its reader T5.12 is green on it (LSD-18) | none |
| T5.0b | fixture | Record a three-station fixture (two station stops) for T2.6 (the A to B to C route) and B13 if one fixture serves both. DONE 2026-12-23: `STY-1-three-station-stay-record` on the new host `station-trio-rcs-lko` (load at A, deliver at B, three laps docked there on rails, a one-lap flight to Station C 8 km behind, the rest delivered at C), harvested into `station-trio-recorded` | a PC turn |
| T5.0c | fixture | Record a station stay of several orbits for T3.3. DONE 2026-12-23: `STY-0-station-stay-round-trip-record` (load at A, deliver at B on the same orbit, five laps docked on rails, a one-lap return, cargo at A again), harvested into `station-stay-recorded` | a PC turn |
| T5.0d | fixture | Record an interplanetary flight with a docked stop for T3.4: lanes DSL-1 (goes on to land on Duna) and DSI-1 (goes on to Ike), authored 2026-12-24, both from `duna-depot-undocked`; DSS-1 (docks with a second Duna station, `duna-second-station`) RECORDED 2026-12-24, `2026-12-24_0416`, fixture `duna-two-stations-recorded`; DSI-1 RECORDED 2026-12-24, `2026-12-24_0623`, fixture `duna-station-ike-recorded`; DSI-2 (that ship docks with a station round Ike, `ike-first-station`) RECORDED 2026-12-24, `2026-12-24_1129`, fixture `ike-station-recorded`; DSL-1 RECORDED 2026-12-24, `2026-12-24_0827`, fixture `duna-station-landing-recorded` | - |
| T5.0e | fixture | DONE 2026-12-24: a miner that starts as a launch, lane MINE-17 (`2026-12-24_0808`), harvested as `miner-launch-recorded` | - |
| T5.0f | fixture | Record two stations on different orbits round Kerbin with a recorded whole-lap phasing coast between them (and a direct-hop flight) for T2.4 and T2.5. The phasing flight: DONE 2026-12-20, `PHC-0-station-phasing-coast-record` green `2026-12-20_1335`, harvested into `station-phasing-recorded` (T2.4 can start). The direct-hop flight for T2.5: DONE 2026-12-22, `PHC-1-station-direct-coast-record` green `2026-12-22_0559`, harvested into `station-direct-recorded` | nothing |
| T5.1 | B1, A3 | LSD-5 green (trimmed route between two stations, origin hold): DONE 2026-12-19 `2026-12-19_1702` | T2.0b |
| T5.2 | B2 | A station route that holds when either station moves and resumes when it is back (start half: LSD-5 green; destination half: LSD-6 hold half): DONE, LSD-6 hold half green `2026-12-20_0001` | T2.1a |
| T5.3 | B3 | A route ended at an earlier stop (end-only trim). DONE, green `2026-12-23_0934`: `RVR-29-route-ended-at-earlier-stop` on `depot-route-ground-stop-derived` (its ground stop is edited in, not flown) | a PC turn |
| T5.4 | B4 | The Trim window's own Apply pressed by the seam (if it needs a new seam op, it touches `TestCommands/` and the hlib verb sets like T2.0b: merge one after the other). DONE: lane RVR-30 green 2026-12-23 (`_1417`) | nothing |
| T5.5 | B5 | Watch and Go to on a route row. DONE: lane RVR-30 green 2026-12-23 (`_1417`) | nothing |
| T5.6 | B6, A2 | Route ship seen docking as the cargo lands, destination loaded (LSD-6's last phase): DONE, in LSD-10, green `2026-12-20_1047` | T2.3 |
| T5.7a | B7 | Duna route through real warp to a real delivery, gated. DONE: IR-16 live-proven 2026-12-24 | solver W1 landing step, T1.7, T1.2b |
| T5.7b | B7 | A Minmus depot route. Recorded in two flights: MDK-0 (green 2026-12-24, `2026-12-24_0250`, harvested as `minmus-dock-ship-recorded`) brings a ship with a free port into Minmus orbit; a station built onto its port by `build_second_station.py` then docks by drift (MDK-1, green 2026-12-24, `2026-12-24_0816`, harvested as `minmus-station-recorded`). The route lane on it: IR-17, live-proven 2026-12-24, `2026-12-24_1120` | - |
| T5.7c | B7 | A Duna or Ike station route | T5.7a, T2.3 |
| T5.7d | B7 | A career twin of the inter-body fixture | T5.7a |
| T5.8 | B8 | A linked round-trip pair dispatching in turn ("every N loops" cadence live). The turns: IR-16, live-proven 2026-12-24. "every N loops": IR-18, live-proven 2026-12-24. Owed: A to B and back, which no fixture holds, and the cadence | T1.2b; a fixture may be owed |
| T5.9 | B9 | Routes on the modded installs: re-fly MC-6 and the route lanes of RVR-7, IR-5 and LSD-1 on `modded-compat` and `modded-restock`, and RVR-7 plus one station lane on `steam-mirror` (the copy of the owner's game) | T1.2b, so the pins hold |
| T5.10 | B10 | Rewind, Re-Fly, F9 and a cold load through a running ORBITAL route. The F9 and cold-load half: DONE, green `2026-12-23_0941`, `LSD-17-route-orbital-f9-and-cold-load`, on LSD-10's host with no jump. Rewind: `LSD-20-route-orbital-rewind-to-launch` on the same host, green `2026-12-24_0741`. Re-Fly and merge: `LSD-21-route-orbital-refly-merge`, green `2026-12-24_0744`. DONE | - |
| T5.11 | B11 | DONE 2026-12-24: the clamp half of the mining start, lane MINE-17 | - |
| T5.12 | B12 | Depot route with two delivering stops (depot loss equals the stations' gain). DONE: lane LSD-18 green 2026-12-23 | T5.0a |
| T5.13 | B13 | Multi-stop route whose middle stop is a foreign station. DONE: lane LSD-18 green 2026-12-23 | T5.0b |
| T5.14 | GUI-26, V18T, V18M | Re-fly the lanes still owed a flight | nothing |
| T5.15 | index section 4 | A live claw grab of a derelict and a route through it; the `ROUTE-ORIGIN-PROOF-PRODUCER-UNREACHABLE` lane; a lane for `ROUTE-DELIVERY-IGNORES-DESCENT-TRIGGER` (proven by xUnit only) | T1.2b for the last |

Before T5.7, T5.10 and T5.12 start: re-read `INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER`,
`HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND`, `FIXTURE-CAREER-ROUTE-WITH-REWIND-POINTS`,
`FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING` and `FIXTURE-DUNA-PARK-RECORDED-LANE-PENDING`, because
part of each is done. Every new lane follows the fast-lane checklist (`harness/README.md`) and is
dry-checked before its first flight (speed rule 5).

## 8. F7 Close-out

- T7.1 The design doc, user guide and roadmap reflect each feature as built (per PR; a Fable
  final review only if the owner asks for one, 2026-12-20).
- T7.2 Todo D4: rebuild the logistics design PDF on the PC after the last design doc change; also
  the autotest-status GUI-25 row.
- T7.3 The owner's career play (A6) at stations, between moons and to another planet; any bug it
  files joins F6.
- Release prep (CHANGELOG cleanup, version) only when the owner says so.

## 9. What comes next (rev 3, 2026-12-20)

The first wave of rev 2 (T1.1, T2.0, T2.0b, T3.0, T4.3, T4.4) is merged. The order of everything
left is `plan-1-0-6-loops-and-routes-sequence.md`, track R (routes), steps R1 to R13; it also
places the route work against the trajectory solver and loop work it shares files and lanes with
(the one-schedule design of T3.4, the solver's W4).

Owner questions:
- ~~Q1~~ RULED 2026-12-20 14:43Z (card "Wait docked at B"): a route A to B to C leaves A when B lines
  up, waits docked at B whole B laps until C lines up, then flies B to C as recorded, each leg on
  its own ladder (lock plan step 6, task T2.6, now in 1.0.6).
- ~~R-1~~ RULED 2026-12-19 23:33Z (card "Lookahead, fly at once"; replaced 2026-12-23 by circling, at most 2% extra fuel); R-2 ruled the same night (lock
  plan section 2).
- ~~Q7~~ ANSWERED 2026-12-19: the forward jump fix (T6.3) is in 1.0.6; merged as #3332.
- ~~Q8~~ ANSWERED 2026-12-19 (card "Wait for the solver fix"): the warp catch-up for landing
  routes ships only with the solver thread's delivery-offset fix; no fallback instant.
- ~~F3~~ RULED 2026-12-20 14:57Z (card "Yes, at one planet only"): rung 3a may fly a solver-made
  transfer between two stations round one planet; moon systems keep the "no per-leg Lambert" ban.
- ~~T6.6~~ RULED 2026-12-20 14:57Z (card "Same station stop"): a re-dock flown from the station
  half is the same station; the flipped window maps to it by part set and folds like any re-dock.
  Built 2026-12-22.

## 10. Changes from rev 1 (Fable review 2026-12-19)

T2.3 no longer claims a ruling (it waits on Q1 and Q2); all six lock-plan questions are asked, Q6
included; T1.2 split into a and b with the IR-6 / IR-6T re-pin inside b; T1.4 stacked on T1.3;
T1.5 flown before T3.2; T3.2 split into a, b, c with c waiting on T1.3; fixture tasks T5.0a to e;
T5.7 split; T5.9 named; T5.8 and T5.10 wait on T1.2b (T5.10 also on T2.2); T1.6 (A2 at warp) and
T1.7 (`REAIM-S4`) added; T2.0c (the PC log read) split from T2.0; LSD-6's hold half only in T2.1a;
T6.3 given a first step and an owner question; index section 4 items tasked (T5.14 V18M, T5.15,
T6.1 lane, T6.7); the "Requested by" rule and one lane-merge owner in section 0; questions Q7 and Q8.
The trim plan's two open points (its section 3: the PadAlignLaunch day snap, a Default-start END at
a pickup-only stop) go to T4.1's review.
