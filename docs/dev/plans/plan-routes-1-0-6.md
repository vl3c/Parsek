# Plan: the 1.0.6 supply route work, split into features and tasks

Rev 2, 2026-12-19, on main 59c45e928 (rev 1 had a Fable review the same day, SOUND WITH CHANGES;
rev 2 takes in every change it asked for, listed in section 10). The owner asked for "a clear plan split in features and
tasks, then a Fable review of the whole plan, then start working on it with opus agents"
(2026-12-19 13:39Z). This page is that plan: one list of every 1.0.6 route feature, its tasks, what
each task waits on and its state. It does not redesign anything: each feature keeps its own plan
document, which stays the authority for the how. The work list it is built from is todo
`ROUTES-FINISH-1-0-6` (`docs/dev/todo-and-known-bugs.md`, sections A to D); the index of every
route document and ruling is `docs/dev/supply-routes-index.md`.

## 0. How the work is run (owner rules, unchanged)

- Opus agents build; a Fable agent reviews each proposed solution before it is built and gives the
  final review of a feature. Every PR gets one clean-context review before it merges.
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

| Feature | What the player gets | Plan | Todo | State 2026-12-19 |
|---|---|---|---|---|
| F1 Warp catch-up | A warp or a Parsek time jump delivers every run that came due | `plan-route-warp-catch-up.md` rev 2 | A1, C1, C2 | step 1 built, not merged |
| F2 Destination lock | A two-station route is timed to its destination and closes on the live station | `plan-route-destination-lock.md` rev 2 | C3, A3 | planned, Fable-reviewed, owner questions open |
| F3 Instant docks and waiting cuts | Docked waits leave a route's run; orbit waits cut in whole station orbits | `plan-route-instant-docks.md` rev 2 | A4, C5 (first half), `ROUTE-DOCKED-TIME-IN-RUN` | step 1a on an unmerged branch |
| F4 Trim follow-ups | A flight that qualifies only once trimmed is offered as a route | none yet (task T4.2 writes it) | C5 (second half), D1, D3, D5 | not started |
| F5 Proving lanes | Every route feature flown green in a real game | this page, section 7 | B1 to B13, A2, A3, C6 | partly green |
| F6 Route bugs | Known route defects fixed | the todo entries | section 6 below | open |
| F7 Close-out | Docs, PDFs, the owner's career play | this page | A6, D4 | owed at the end |

Order between features (owner card 2026-12-19 "Warp first, then instant docks", index section 6):
F1 steps 1 and 2 land before F3 step 2; F2 step 1a waits for the trajectory solver thread's W1
orbit-arrival PR to merge; F3 step 4 and lane B7 are coordinated with the solver thread. F4, F5 and
F6 tasks run alongside where they touch other files.

## 2. F1 Warp catch-up (A1)

Owner rulings R1 to R8 (plan section 1): a warp, and Parsek's own time jump, deliver every run that
was due, one rule for all routes; up to 3 runs of one catch-up keep their own Route History rows,
more become one summary row; a dry source delivers nothing; a paused route owes nothing.

| Task | Content | Waits on | State |
|---|---|---|---|
| T1.1 | Plan step 1: dock instant (closed form on flat units, bisection elsewhere), `NextOwedWindow`, the two kinds of cursor reset, `CursorSeedPending` (saved as an optional key). Pure, no behaviour change, xUnit. | nothing | BUILT, branch `claude/route-warp-catch-up-step1` (d36ba881b), 32 new tests green; owes its clean review and PR |
| T1.2a | Plan step 2, inert half: set `CursorSeedPending` at every kind-2 reset (the cadence change, a rewind not restored, the Engage floor, the no-unit return) and audit the 8 `TransitionTo(Active)` sites. Nothing reads the flag yet, so no behaviour change. | T1.1 merged | BUILT, branch `claude/route-warp-catch-up-2a`, inert; table in the warp plan's Appendix B (one more way back to running found: source recovery in `RevalidateSources`) |
| T1.2b | Plan step 2, the behaviour change: the run queue in the tick for single- and multi-stop routes; rows and gates at each run's instant (`runUT` key, rows keep their write UT); the budget and carry-over; delete D5 / M5-1; the fuzzer invariant "same event log at 1 s ticks and at one big tick"; check `TryComputeSecondsToNextDockCrossing` on hold units; design 10.7, 0.9, 9, 19.4 M5, user guide, CHANGELOG. In the same PR, because it deletes the `warp jump=` collapse they pin: the IR-6 and IR-6T phase C re-pin and one flight of each. Full review (the risky step). | T1.2a merged | BUILT 2026-12-19, branch `claude/route-warp-catch-up-2b` (no PR yet); IR-6 / IR-6T re-pinned, their flights owed (a PC turn); the open points of the warp plan's Appendix B decided there; other lanes whose time jump or warp crosses several runs of an Active route are listed in the warp plan's section 6 for a re-read |
| T1.3 | Plan step 3: run-length rows (type 102), fold rule, `ExpandRunTable`, every consumer, codec, golden and size tests, the rewind split test. Ships in the same release as T1.2b (plan risk 4). | T1.2b | not started |
| T1.4 | Plan step 4: Route History summary rows in the pure `RouteHistoryBuilder` (threshold 3, wording, multi-stop per stop). Stacked on T1.3, which also edits `RouteHistoryBuilder`; the summary reads the expanded runs. | T1.3 | not started |
| T1.5 | Plan step 5, the rest of the lanes: new IR-6b (roomy destination, N computed before the first flight, one summary row), a multi-stop warp lane on `rover-relay-c` (RVR-22 host), a lane for R7 (Parsek's own time jump delivers like a warp), re-read IR-5, H34, H77. Flown before T3.2a, which re-pins the same host. Then todo A1 closed. | T1.2b to T1.4 | not started |
| T1.6 | A2 at warp (todo A2: "under A1 the same check at warp"): the cargo of each caught-up run lands at its run's instant; an xUnit over the queue plus one lane reading after a warp. | T1.2b | not started |
| T1.7 | `REAIM-S4-DELIVERY-OFFSET-COLD-CACHE`, owned by the solver thread; F1's descent-trigger path is enabled once it is fixed (one small PR here). | the solver thread | fixed 2026-12-19 on branch `claude/reaim-turn-provider-1797695123`, which also lifts the refusal |

Known gaps carried into the tasks: the descent-trigger path of plan 4.1 was refused until
`REAIM-S4-DELIVERY-OFFSET-COLD-CACHE` was fixed (fixed 2026-12-19, refusal lifted on the same
branch, T1.7); units with hold arguments also use
bisection, and `TryComputeSecondsToNextDockCrossing` may share that gap (T1.2 checks it). A
catch-up lane should use the rails warp, not the forward jump, until
`FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS` (T6.3, built 2026-12-19) is seen fixed in game.

`REAIM-S4-DELIVERY-OFFSET-COLD-CACHE` (an A2 defect: a looped landing route's delivery can read its
arrival re-stitch offset as 0) is owned by the trajectory solver thread, which filed it and is
changing the same code (W1). This plan asks that thread for it and tracks it as T1.7; if it is not
fixed when F1 ships, landing routes use the fallback instant, which is an owner question (section
3, Q8).

## 3. F2 Destination lock (C3)

Owner ruling C3 (2026-12-16): a route between two orbiting stations is locked to its DESTINATION
station; the start station only holds it. Plan rev 1 plus the Fable review of 2026-12-19 (to be
folded into the plan as rev 2 by T2.0): P1, a destination the tree docked with earlier is not
"foreign" (`StationMeetingDiagnostic.FindForeignDocks` drops a same-tree dock), so the route-mode
lock must pick the Dock branch point by the stop's dock UT and read the meeting from the in-tree
station recording, as `StationOriginLock` does for the undock; P2, a non-focus anchor that fails to
resolve must be ignored, not reject the rendezvous.

| Task | Content | Waits on | State |
|---|---|---|---|
| T2.0 | Plan rev 2 with the review's P1, P2 and step split; characterization cells (both LSD-5 shapes, destination docked earlier in the tree, a non-focus anchor that fails to resolve). Cloud work. | nothing | DONE on branch `claude/route-destination-lock-step0-r` (PR #3317) (plan rev 2, `RouteDestinationLockTests` 7 cells green), not merged |
| T2.0c | Read the `_1815` `ExtractConstraints` reject reason in LSD-5's archived log (results archive on the owner's PC: a PC session, not a cloud agent). | a PC turn | not started |
| T2.0b | A test-command seam that moves a non-active station, and LSD-5 re-aimed to use it (closes `LSD5-SEPRATRON-NO-PUSH`, unblocks B1 and B2). | nothing | done 2026-12-19: PR #3319, LSD-5 green `2026-12-19_1702` |
| T2.1a | Route names its destination to the backing mission (runtime fields, nothing saved); the extraction and the lock consider only that station; lock by dock UT including an in-tree destination; the reading and the hold on a moved destination. Check that W1's station-visit exclusion keys on the dock the lock chose (lock plan section 8). Fly the hold half of a new lane LSD-6 only: the timing half waits for T2.2, which replaces the fixed-cadence path. | W1 orbit-arrival PR merged (both edit `MissionLoopUnitBuilder.cs`); owner answers to Q1, Q2, Q4 | not started |
| T2.1b | The ` lock=` field of `FormatReading` in its own commit (six captures and committed LSD patterns change). | T2.1a | not started |
| T2.2 | A lone locked station builds a station-locked schedule; the approach plan uses the destination's dock (carry the dock's branch point id on `StationLockResult`); launch commitment. Fly LSD-6 timing and B6 together. | T2.1a | not started |
| T2.3 | Lock plan step 3: a route with stations at several stops and the round trip, per the owner's answers to Q1 and Q2 (whether a moved middle station holds the route is Q1's second half; the trim plan's rule T2 covers the start depot and the destination only). Needs the three-station fixture of T5.0b and its own lane. | T2.1a, Q1, Q2, T5.0b | not started |

Owner questions (lock plan section 9, cards after T2.0's Fable second opinion; all six are asked,
some with a short framing so the cards stay quick):
- Q1 two station stops: time to the last stop; does a moved middle station hold the route.
- Q2 round trip A to B to A, reworded: time to B (timing to A is larger later work, not a like
  option, review P1).
- Q3 no ghost while the destination is moved (as built for one-station routes).
- Q4 stations on different orbits: the ghost leaves from where the start station was (option "only
  when both line up" marked as against the ruling "the start station only holds the route").
- Q5 existing routes take the new timing at once (nothing is stored; the other answer needs a saved
  flag).
- Q6 may 1.0.6 also change looped missions that are not routes and start in orbit with one station
  (the lone-station schedule reaches them by construction; they move from a fixed cadence to a
  schedule and need their own lane).

## 4. F3 Instant docks and waiting cuts (A4, C5 first half)

Owner rulings O1 to O11 (plan section 1): docked time does not count in a run; a ground stop pauses
about 10 s; a station stop waits for the station's lap; every existing route shortens at once; a
stay that cannot be skipped is replayed and flagged amber in the Trim window; one up-front
deterministic schedule over every wait place; routes first, looped missions later. C5's "waiting
cuts" (option D of the 2026-12-12 trim analysis) are this feature (owner card 2026-12-19).

| Task | Content | Waits on | State |
|---|---|---|---|
| T3.0 | Todo D2: Fable review then clean review of step 1a (commit 3fdfcaa, branch `claude/project-thread-y3qgsm`); merge main into it (keep main's plan copy, todo keep-both); PR. | nothing | not started |
| T3.1 | Step 1b: probe seam applying a cut list, two probe flights (ground stop cut to 10 s, station stop whole-orbit cut plus a non-whole control). | T3.0 | not started |
| T3.2a | Step 2, the cut: a cut per landed stay whose remaining run stays on the ground, leaving the 10 s pause (O5); run length, repeat interval, the countdown (counting across cuts) and History times read the shortened run; the O8 re-baseline of existing routes filed as a `CursorSeedPending` reset; RVR-22 re-pin; new two-stop lane on `rover-relay-c-recorded`; RVR-7 / RVR-24 / RVR-25 as regression. | T1.2b, T1.5, T3.1 | not started |
| T3.2b | Step 2, the Trim window: drop "N of it docked" for a skipped stay, the grey line, the amber line for a stay that cannot be skipped (O9); the depot named by its vessel. | T3.2a | not started |
| T3.2c | The A1 x A4 items this plan owns because it lands second: the closed form for a unit with cuts and the folding of run rows on such a unit (`plan-route-instant-docks.md` and `plan-route-warp-catch-up.md` section "A1 x A4"). | T3.2a, T1.3 | not started |
| T3.3 | Step 3: whole-orbit cuts at stations, whole-day cuts on the ground before a flight to orbit. | T3.2c, T5.0c (fixture); F2's T2.0b seam helps | not started |
| T3.4 | Step 4: the flexible wait, a design pass first (one deterministic schedule over launch, parking orbits, docked stays, SOI waits); needs an interplanetary fixture with a docked stop (T5.0d). Coordinated with the solver thread, which owns the same scheduling. | T3.3, T5.0d, the solver thread | not started |
| T3.5 | Step 5: looped missions that are not routes (O11). | T3.4 | later in 1.0.6 or after, owner's call |

## 5. F4 Trim follow-ups (C5 second half, D1, D3, D5)

| Task | Content | Waits on | State |
|---|---|---|---|
| ~~T4.1~~ | Todo D1: Fable final review of the whole trim build (`plan-route-loop-start-choice.md` R8 / Step F); fixes it finds become tasks here; it also settles the trim plan's two open points (its section 3: the PadAlignLaunch day snap, a Default-start END at a pickup-only stop). | nothing | done: the review ran 2026-12-19; its findings are T4.1a to T4.1d and T4.5 below, the day snap moved under F2 (T4.1e); how an untrimmed route picks its end (the pickup-only END) stays an owner question, untouched by T4.1b |
| ~~T4.1a~~ | Converter output delivered free: cargo a transport's converter made from an input it carried is delivered with no charge for the input. Owner card 2026-12-19: "Charge the converted input". Todo D12. | nothing | done 2026-12-19, branch `claude/route-converter-input-charge`: the input a converter used is charged to the route's depot (start depot on a stop start), a harvest origin or mining start that did not mine it is refused; only inputs of converters that make route cargo count (a fuel cell's fuel never does), and flights recorded before the build are not charged |
| ~~T4.1b~~ | Review D-2: a row's start probe ended at the flight's last stop and the selection refused on it whatever end was ticked (a stop or mining start before a last stop that only loads). Todo D8. | nothing | done 2026-12-19, branch `claude/route-trim-review-fixes` |
| ~~T4.1c~~ | Review D-3 (Apply live on a choice that settles to the current trim, writing a history row) and D-4 (the last hold kept across a trim). Todo D9, D10. | nothing | done 2026-12-19, branch `claude/route-trim-review-fixes` |
| T4.1d | The trim plan's T3 dry build of the loop unit in `Preview` for non-Default choices (`plan-route-loop-start-choice.md` section 3), never built: a trim whose loop unit cannot be built (an inter-body route starting in a parking orbit) is not refused by the preview. | nothing | not built |
| T4.1e | The PadAlignLaunch day snap for orbit starts (the trim plan's section 3 open point), moved under F2 (destination lock, `plan-route-destination-lock.md`). | F2 | moved to F2 |
| T4.2 | Plan the trimmed-only candidates (a flight that qualifies as a route only once trimmed, C5): an Opus proposal, a Fable review, owner questions if any, then the build as T4.2b. | T4.1 | no plan |
| T4.3 | Todo D3: `ApplyCapturedLogisticsMetadataToRecording` replaces a row's harvest window list when a recorder resumes it (code read): characterize, then fix. | nothing | not started |
| T4.4 | Todo D5: delete `RouteCreationFormatters.BuildSummaryBlock` and the one-argument `FormatRejectMessage` with their tests (the two-argument one is live). | nothing | not started |
| ~~T4.5~~ | `ParsekScenario.TrimRecordingPastUT` (the quickload-resume trim) did not trim `RouteHarvestWindows`, so mining from the abandoned future stayed on the row and, since PR #3318 merges a resumed recorder's windows into it, would be credited (follow-up of #3318). Todo D11. | #3318 | done 2026-12-19, branch `claude/route-trim-review-fixes` |

## 6. F6 Route bugs

| Task | Todo | Content | State |
|---|---|---|---|
| T6.1 | `ROUTE-VISIT-ORIGIN-REDOCK-SPAN` | A route from a depot the transport docked to twice before leaving cannot be created; the fix owes a fixture and a lane. | open, low |
| T6.2 | `ROUTE-VISIT-EARLY-DOCK-RENDER` | A dock skipped before the first stop, or on a one-stop route, may not draw like a middle stop. | open, low, code read |
| T6.3 | `FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS` | The forward jump in low orbit turned loaded ships' orbits, the active vessel's included (confirmed by code and decompile read; characterization cell). Fixed per vessel: an orbit that holds stays on rails under the unpack hold and stock places it at its first fixed update; vessels already on rails before the jump too. Gates T5.10 and steers T1.5 and T3.3. Owner Q7: yes, in 1.0.6. | built 2026-12-19, branch `claude/forward-jump-rotating-frame`, not yet seen in game |
| T6.4 | D6 | Multi-stop middle-stop part mask never un-hides on a unit-set change and is not in `BuildSignature` (#3177 review). | open |
| T6.5 | D7 | GUIClip error on defocusing the Logistics rename field (owner logs 2026-12-12); reproduce first. | open |
| T6.6 | A7's D6 | A re-dock flown from the station half becomes a second stop (`RD_RoleFlippedRedock_StaysASecondStop`): an owner decision whether that is right. | owner question |
| T6.7 | `ROUTE-CREATION-TREE-IDS-UNREAD`, `LOOPED-DOCK-LIVE-STATION` leftovers, `LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED`, `WATCH-LANE-BDOCK-APPROACH-RECORDED-ABSOLUTE` | Re-read against F2; close what F2 makes moot, keep the rest. | re-read owed |

## 7. F5 Proving lanes (section B; owner card C6: every item gets a lane)

| Task | Item | Lane | Waits on |
|---|---|---|---|
| T5.0a | fixture | Record a depot-and-two-stations fixture (RDK-0 pattern: a recording lane, harvested at once and committed) | a PC turn |
| T5.0b | fixture | Record a three-station fixture (two station stops) for T2.3 and B13 if one fixture serves both | a PC turn |
| T5.0c | fixture | Record a station stay of several orbits for T3.3 | a PC turn |
| T5.0d | fixture | Record an interplanetary flight with a docked stop for T3.4 | a PC turn |
| T5.0e | fixture | Record a pad-launched miner under Parsek for T5.11 | a PC turn |
| T5.1 | B1, A3 | LSD-5 green (trimmed route between two stations, origin hold): DONE 2026-12-19 `2026-12-19_1702` | T2.0b |
| T5.2 | B2 | A station route that holds when either station moves and resumes when it is back | T2.0b, T2.1a |
| T5.3 | B3 | A route ended at an earlier stop (end-only trim) | nothing |
| T5.4 | B4 | The Trim window's own Apply pressed by the seam (if it needs a new seam op, it touches `TestCommands/` and the hlib verb sets like T2.0b: merge one after the other) | nothing |
| T5.5 | B5 | Watch and Go to on a route row | nothing |
| T5.6 | B6, A2 | Route ship seen docking as the cargo lands, destination loaded | T2.2 |
| T5.7a | B7 | Duna route through real warp to a real delivery, gated | solver W1 landing step, T1.7, T1.2b |
| T5.7b | B7 | A Minmus depot route | T1.2b |
| T5.7c | B7 | A Duna or Ike station route | T5.7a, T2.2 |
| T5.7d | B7 | A career twin of the inter-body fixture | T5.7a |
| T5.8 | B8 | A linked round-trip pair dispatching in turn ("every N loops" cadence live) | T1.2b; a fixture may be owed |
| T5.9 | B9 | Routes on the modded installs: re-fly MC-6 and the route lanes of RVR-7, IR-5 and LSD-1 on `modded-compat` and `modded-restock`, and RVR-7 plus one station lane on `steam-mirror` (the copy of the owner's game) | T1.2b, so the pins hold |
| T5.10 | B10 | Rewind, Re-Fly, F9 and a cold load through a running ORBITAL route | T1.2b, T2.2 (or pins timing does not move), T6.3 for any lane that jumps |
| T5.11 | B11 | The clamp half of the mining start | T5.0e |
| T5.12 | B12 | Depot route with two delivering stops (depot loss equals the stations' gain) | T5.0a |
| T5.13 | B13 | Multi-stop route whose middle stop is a foreign station | T5.0b |
| T5.14 | GUI-26, V18T, V18M | Re-fly the lanes still owed a flight | nothing |
| T5.15 | index section 4 | A live claw grab of a derelict and a route through it; the `ROUTE-ORIGIN-PROOF-PRODUCER-UNREACHABLE` lane; a lane for `ROUTE-DELIVERY-IGNORES-DESCENT-TRIGGER` (proven by xUnit only) | T1.2b for the last |

Before T5.7, T5.10 and T5.12 start: re-read `INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER`,
`HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND`, `FIXTURE-CAREER-ROUTE-WITH-REWIND-POINTS`,
`FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING` and `FIXTURE-DUNA-PARK-RECORDED-LANE-PENDING`, because
part of each is done. Every new lane follows the fast-lane checklist (`harness/README.md`) and is
dry-checked before its first flight (speed rule 5).

## 8. F7 Close-out

- T7.1 The design doc, user guide and roadmap reflect each feature as built (per PR, checked at the
  end by the Fable final review of each feature).
- T7.2 Todo D4: rebuild the logistics design PDF on the PC after the last design doc change; also
  the autotest-status GUI-25 row.
- T7.3 The owner's career play (A6) at stations, between moons and to another planet; any bug it
  files joins F6.
- Release prep (CHANGELOG cleanup, version) only when the owner says so.

## 9. What can start now, in parallel (first wave)

Without waiting on the solver thread, on owner answers or on each other:

1. T1.1: its clean review and PR first; T1.2a starts once it merges (stacked on its branch only if
   the review is clean, accepting a rebase).
2. T2.0 (plan rev 2 and characterization cells) and T2.0b (the station-moving seam, LSD-5 re-aim).
3. T3.0 (the owed reviews of instant docks step 1a, branch merge, PR).
4. T4.1 (Fable review of the trim build) alongside; T4.3 and T4.4 as one agent.
5. Lanes that wait on nothing: T5.3, T5.4 (after T2.0b if both add seam ops), T5.5, T5.14, as PC
   turns allow, under one lane-merge owner.

Production files are disjoint across T1.x (`RouteOrchestrator*`, `RouteLoopClock`, the route
codec), T3.0 (`RouteBuilder.cs`, `RouteDockedStays.cs`), T4.3 (`ParsekFlight.RecorderSession.cs`,
`RouteProofCapture.cs`) and T4.4 (`RouteCreationFormatters.cs`); the shared files are
`facts_pins.toml` and the lane docs (section 0). At most six build agents at once.

Owner questions to ask now: Q1 to Q6 (section 3), and
- Q7: is the forward jump fix (T6.3) in 1.0.6?
- Q8: may the warp catch-up ship with landing routes on the fallback instant if the solver
  thread's delivery-offset fix is not in by then?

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
