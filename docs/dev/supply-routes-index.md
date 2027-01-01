# Supply routes and looped missions: the one index

Start here for anything about supply routes (Logistics) and the timing of looped missions. This page
only points: the rules file, the design docs, the plan and the todo entries it names are the authority.

| What | Where, and only there |
| --- | --- |
| The rule for each situation, today and decided | `docs/dev/route-and-loop-rules.md`, with the simulator |
| Every open step and its order | `docs/dev/plans/plan-one-launch-planner.md` section 4 |
| Every owner decision: holds, replaced, open | section 5 below |
| How it works in the game | the design docs of section 3 |
| Handoff | none open; the last one is `docs\handoff\done\one-launch-planner\` on the owner's PC |

How this page is kept (owner choice 2026-12-17, "New index page in the repo"; loops added 2026-12-23 on
his word to centralize): every new route or loop doc, plan, owner ruling or handoff gets a line here in
the same change that adds it.

Last verified: 2026-12-23 against main 4ab0a1540; sections 3 and 4 on 2026-12-26 against 90789c2.

## 1. Where things stand

- Shipped in 1.0.5: routes on the Missions loop engine, every milestone M1-M6, loop trim (depot
  start, mining start, end trim), the Create Route / Trim Route window as journey legs, the station
  holds (destination and start station moved off orbit), route Watch / Go to / Log / Add docked
  modules, the multi-stop fixes.
- 1.0.6 (released 2026-12-27) was the "finish and prove routes" release; what is left goes on in 1.0.7. The one work list is todo
  `ROUTES-FINISH-1-0-6` (`docs/dev/todo-and-known-bugs.md`): section A rulings, section B features
  never proven in game (each owes a test lane), section C the owner's decisions, section D owed
  reviews and cleanups.
- On 2026-12-16 the owner set the warp catch-up (A1), instant docks (A4) and the two postponed trim
  features (C5: cutting waiting time out of a loop, routes that qualify only once trimmed) to be
  built from the owner's other account. On 2026-12-19 the owner moved them to this project (card
  "Warp first, then instant docks"): the warp catch-up is built first, then instant docks, and C5's
  waiting cuts are built as part of instant docks. Status 2026-12-23: the warp catch-up is built and
  its lanes are green (IR-6b `2026-12-22_0502`, RVR-22 `2026-12-22_0508`), instant docks step 1a is merged
  (PR #3320, no behaviour change) and the rest too (PR #3469), and the trimmed-only half of C5 is built (2026-12-22,
  design 6.8).
- Two-station routes (C3): the ship leaves the real start station and circles until the destination is
  in place, at most 2% extra fuel (`plans/plan-route-catch-up-hop.md`), built and switched on
  2026-12-23, lanes green. The station ladder of `plans/plan-route-destination-lock.md` is what is left
  for shapes with no such orbit. A route from the ground leaves when the station passes (PR #3584).
- Since 2026-12-23 one planner and one design rule cover loops and routes. What is open, with the
  section B lanes still owed, is in `plans/plan-one-launch-planner.md`.
- Built and flown green 2026-12-18: repeated docks at one stop folded into one stop (A7; PR #3297,
  plan `plan-route-repeated-docking.md` PRs 0 to 4; PR 5 is #3311: the fixture
  `bdock-redock-transfer-recorded` from RDK-0 `2026-12-18_2039`, RDK-1 `2026-12-18_2053` and RDK-2
  `2026-12-18_2008`, all PASS).
- Fixed 2026-12-18, not flown: a depot route with several stops pays the depot for every stop's
  cargo, not only the first stop's (`ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY`, plan PR 6, PR #3296). Its
  lane (B12) needs a fixture with a depot and two delivering stations, which no committed fixture
  has (`station-pair-lko` has two stations only); #3311 did not build it, though its title names it.
- Fixed 2026-12-18: a Parsek time jump in low orbit no longer turns a loaded station's orbit, which
  held station routes (`ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP`, PR #3298). LSD-5 (B1) is
  green since `2026-12-19_1702`: the origin hold and its resume are seen in game.

## 2. How route work is run

The owner's process rules for this work, each with its date (from the project threads):

- Opus agents implement, and every PR gets one review by a clean-context Opus agent. No Fable review
  unless the owner asks for one (2026-12-20 14:34Z, replacing his rules of 2026-12-12 to 12-18).
- Test flights before merge (2026-12-11), and a lane for every section B item (C6, 2026-12-16).
- "lets fix things the right way, no risks, no bugs" (2026-12-18 13:30Z). While a question waits on the
  owner, the recommended answer is built when it can be undone (2026-12-21 23:02Z).
- A timing change goes simulator, design docs, game (2026-12-23 17:38Z).
- Open questions go to the owner as an interview of decision cards, one gameplay situation each,
  and the answers are written into the plan or the handoff (2026-12-12 22:13Z, 2026-12-17 17:08Z).
- After each route fix, update the route docs and the future-work plans (2026-12-18 15:06Z), and
  "clearly cross out done items in the todo" (2026-12-18 15:07Z).

## 3. Documents

Design and player docs:

- `docs/parsek-logistics-supply-routes-design.md`: the design. Section 0 (routes on Missions) and
  19 (provenance model, milestones) are authoritative; 5.3 validation and one route per flight;
  5.5.1 several docks at one vessel are one stop; 5.6 is the player story of trimming; 6.5 what a
  depot origin pays; 6.6 pause, Activate, Send, cancel; 6.7 hold rows; 6.8 the trim as built; 7.1
  endpoint resolution (100 m radius, adopted endpoint parts); 7.2 the station holds, the time jump,
  the destination lock and the timing ladder (C3); 10.1 a lost surface destination; 10.6 rewind and why
  routes carry no money; 10.7 time warp, as built.
  PDF: `docs/pdf/parsek-logistics-supply-routes-design.pdf` (rebuild owed, todo D4).
- `docs/dev/design-mission-phasing-alignment.md` 5.5 to 5.9: the live station lock, the owner's
  looped docking decisions, the live approach, a loop whose station moved and the route hold (numbers and
  messages).
- `docs/parsek-ghost-trajectory-rendering-design.md` 7.10.1: the looped station dock as drawn.
- `docs/parsek-missions-design.md` 6.1 / 7.3: the route span floor and member clip.
- `docs/dev/design-logistics-claw-producer.md`: the claw as a connection.
- `docs/dev/dock-undock-recording-structure.md` 6.6: windows are per dock, visits (stops) are
  derived.
- `docs/dev/design-gui-inventory.md` 3.6, 3.7 and 3.7c and the 2026-12-12 change notes: the
  Logistics window, Route History, Trim window, depot configuration confirm.
- `docs/user-guide.md`, section "Logistics (Supply Routes)" and "Trimming a route".
- `docs/roadmap.md`: Phase 13 and the 1.0.6 paragraph.
- `.claude/CLAUDE.md`, "Hard rules": the UI exceptions for the Route History window, the Trim
  window and the depot configuration confirm.
- `docs/dev/plans/launch-site-mod-support-priority.md` section 1: a launch site on another world
  as a cargo source (ruling below; built 2026-12-22, design 5.2 "Launch sites").

Plans (a finished one is in `docs/dev/done/plans/`; a plan named without a folder is in one of the two):

| Plan | Status |
| --- | --- |
| `docs/dev/plans/plan-one-launch-planner.md` | THE PLAN: one planner for loops and routes, every open step, its order, open bugs, owed lanes. |
| `docs/dev/done/plans/plan-1-0-6-loops-and-routes-sequence.md` | History: what tracks R, S and L built, by row number. Its open rows are in the plan above. |
| `docs/dev/done/plans/plan-routes-1-0-6.md` | History: the route tasks T1.x to T7.x and their states. Its open tasks are in the plan above. |
| `docs/dev/done/plans/plan-ships-at-every-window.md` | Detail: several ships of one flight between planets (planner step 7). Loops and routes built 2026-12-24, every lane green. |
| `docs/dev/plans/plan-one-wait-schedule.md` | Detail: one schedule over every wait place. Commits 1 to 4 built, 5 and 6 open (planner step 5). |
| `docs/dev/plans/plan-route-catch-up-hop.md` | Detail: circling (built), ground launches (section 9, built), planets and moons (sections 8 and 10, open, planner step 5). |
| `docs/dev/plans/plan-reaim-two-arc-trips.md`, `plan-reaim-moon-launch.md`, `plan-reaim-departure-restitch.md`, `plan-reaim-transfer-plane.md`, and in `docs/dev/done/plans/` `plan-reaim-fixed-vinf-transfer-search.md` | Detail: paths between planets. Open parts are planner steps P, 5 and 6. |
| `docs/dev/plans/plan-design-review-2026-12-23.md` | RESUMED by the owner 2026-12-29: open rules from the design review, some of them on routes and loops. What is not marked decided there is not approved. |
| `docs/dev/done/plans/plan-route-warp-catch-up.md` | rev 2, every step built 2026-12-19 to 12-22, the step 5 lanes green (IR-6b `2026-12-22_0502`, RVR-22 `2026-12-22_0508`). Status notes 2026-12-18 (stops are visits, depot draw over every stop, the time jump fix) and 2026-12-19 (prerequisite REAIM-S4-DELIVERY-OFFSET-COLD-CACHE for its descent-trigger path; section "A1 x A4"). Todo A1. |
| `docs/dev/plans/plan-route-priority.md` | decided 2027-01-01: which route gets the cargo when several share a depot. Simulator tab and game built |
| `docs/dev/plans/plan-route-instant-docks.md` | rev 2 (2026-12-17, the owner's seven answers folded in). Step 1a merged (#3320). Step 2 (ground stops wait about 10 s) built 2026-12-22, RVR-27 and RVR-28 green (PR #3469). Step 3 (stops in orbit): the round trip switched on 2026-12-23, LSD-14 green; loops from station to station leave out all but about a lap since 2026-12-27; other shapes open. Section "A1 x A4". Todo `ROUTE-DOCKED-TIME-IN-RUN`, A4. |
| `docs/dev/plans/plan-route-destination-lock.md` | rev 4 (2026-12-19), the owner's station timing rulings recorded: a per-run fallback ladder (rung 1 as recorded, rung 2 free laps, rung 3 a solver near-copy, rung 4 timed to the destination past about 2 Kd); Q1, Q3, Q5, Q6, R-1, R-2 ruled (Q1 2026-12-20: wait docked at B). Steps 0 to 4 built (#3317, #3319, #3323, #3349, #3351, #3353, #3356; step 4's lane LSD-11 green `2026-12-22_0045`); step 5 built 2026-12-22, LSD-12 green `2026-12-22_2353`; step 6 built 2026-12-23 (LSD-18 green), step 7 replaced by circling (2026-12-23). Todo C3, A3. |
| `docs/dev/done/plans/plan-route-loop-start-choice.md` | rev 3, every step merged (trim). Leftovers: `ROUTES-FINISH-1-0-6` B4, B11 and two open points (section 3). Since 2026-12-18 a trim names whole stops (#3297) and the clamp's origin draw also pays a Default depot origin (#3296). |
| `docs/dev/done/plans/plan-route-repeated-docking.md` | rev 1 (2026-12-17), the owner's four answers in its section 7. PRs 0 to 4 MERGED (#3297), PR 5 DONE and flown green (#3311), PR 6 (depot debit) #3296 with its lane owed (B12). D6 ruled 2026-12-20 and built 2026-12-22. Todo A7. |
| none of their own | The waiting cuts of C5 are in the instant docks plan, its trimmed-only half is built (design 6.8); the section B lanes are `docs/dev/done/plans/plan-routes-1-0-6.md` section 7. |

Done plans and research (history only): `docs/dev/done/plans/*logistics*.md`,
`plan-mmis9-route-branch-freeze.md`, `plan-route-rewind-dormant-visibility.md`;
`docs/dev/done/research/` `logistics-*`, `loop-playback-and-logistics.md`,
`route-funds-vs-cargo-2026-10-21.md`; `docs/dev/research/g10-interbody-route-feasibility.md`,
`claw-grapple-coupling-internals.md`.

Research and test registers that bear on routes:

- `docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`: the trajectory solver's
  weaknesses (W10 is routes), and the source of `REAIM-S4-DELIVERY-OFFSET-COLD-CACHE`.
- `docs/dev/autotest-roadmap.md` (IR-8, IC-1 to IC-4 route interaction lanes) and
  `docs/dev/research/integration-coverage-gaps-2026-10-06.md` (the IR / IC program): the older
  register that section B of `ROUTES-FINISH-1-0-6` is meant to replace.

Owner pages (claude.ai artifacts, readable from the owner's account only; anything load-bearing is
copied into the plans):

- Route loop trim analysis (2026-12-12): https://claude.ai/artifact/HHP4D7sHptsDWPVVtrzr9M (its
  option D, "Cut the waiting inside a loop", is C5's waiting cuts; copied into the trim plan
  section 3)
- Trim window mock (2026-12-12): https://claude.ai/artifact/H4TrG7iqKeBVy1dT1a1GKj
- Earlier analysis for the Trim window: https://claude.ai/artifact/JjUhfC2aRc55v1gQXwDLty
- Instant docks owner doc (2026-12-13): https://claude.ai/artifact/2Lbo2gX2DgdNa2zi5xFEGa
- Looped docking to a live station (2026-12-10): https://claude.ai/artifact/HTd1cHQc8URi3Kq1QL8fvT
- Gameplay map, section "Finishing supply routes": https://claude.ai/artifact/3YxYrbPGLU51VcEXpTBN4j

Project files (outside git):

- `looped-station-docking/plan-2026-12-10.md` and `looped-station-docking/fable-review-2026-12-12.md`
  (cited by todo `LOOPED-DOCK-LIVE-STATION`).
- `handoff/2026-12-12/route-loop-trim/` (section 7).
- `routes-audit-2026-12-19/`: the findings of this page's 2026-12-19 audit.

## 4. Todo entries

The todo file holds only open work; a finished entry is in the newest archive volume that has its id
(`docs/dev/done/todo-and-known-bugs-v14.md` for the 1.0.6 work, `-v13.md` and older before that).
The order to take the open ones: `plans/plan-one-launch-planner.md` 4.2.

- `ROUTES-FINISH-1-0-6`: what is left to build and test for routes.
- `ROUTE-DOCKED-TIME-IN-RUN`, `LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT`: docked time at stops in orbit (loops from station to station, and routes that go on to another station, done 2026-12-27).
- `ROUTE-SHIP-MOVES-WITH-A-PUSHED-PLANET-STATION` (between moons done 2026-12-27), `PUSHED-STATION-LONG-STAYS`: small route bugs.
- Loops and routes together: `LOOPS-FOLLOW-STATIONS`, `LOOPS-SHIP-AT-EVERY-WINDOW`, `MOON-TURN`,
  `LOOP-MOON-TOUR-DRIFTS`, `LOOP-STATIONS-OF-TWO-PLANETS`, `STATION-GROUND-STATION`, `LONGER-LOW-ORBIT`,
  `TILTED-MOON-STATION-FEW-LAUNCHES`, `REAIM-LANDING-ARRIVAL-TURN`, `FLYBY-SEAM-CENSUS-MISSES-JUMPS`,
  and the `LOOP-...` entries.
- `LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26`: the small cases the finished entries left, and the
  recordings nobody has flown yet.
- `NEXT-TESTS-TO-BUILD-2026-11-11`: test ideas.

Lanes: `docs/dev/autotest-status.md` is the status authority. Route lanes are the RVR, IR, MINE,
LSD, RS, RDK and AST rows, GUI-25 / GUI-26, and RCN-1, RSF-1, SSC-1, H57, H58, H59, H76, V18T,
V26T, V27M, LX-1, LX-2 and MC-6.

## 5. Owner decisions

Collected on 2026-12-23 from the plans, design docs, todo, handoffs and project notes, on the owner's
word. Dates are UTC. A new decision gets its line here in the same change, and the line it replaces
moves to 5.2.

### 5.1 Waiting for his answer

Nothing about the timing of loops and routes: the questions of part B2 of `research/route-and-loop-edge-cases-2026-12-23.md` are answered (5.3). The
questions asked later, when their step starts, are at the end of `plans/plan-one-launch-planner.md` section 6; those of the design review are in
`plans/plan-design-review-2026-12-23.md`. The one about routes, the limit for a pushed station, is answered since 2026-12-29 (5.4); it goes on the simulator before it is built.

### 5.2 Replaced

| Older decision | Replaced by |
| --- | --- |
| 12-23 19:11 to 19:23 a rule for loops is not one for routes, each has its own | 12-23 21:04 the same rules everywhere (5.3) |
| 12-23 19:12, 19:23, 19:51 routes start on a cleaner path of their own | the design rule |
| 12-23 19:49 a drop-down per route, as flown or optimized | 12-23 20:45 no drop-down |
| 12-23 19:25 the name "Optimized" | 12-23 20:59 "Ideal" |
| 12-23 20:36 a route to Ike skips the orbit round Duna | the design rule: it keeps that orbit |
| 12-16 a two-station route is timed to its destination only | 12-23 11:31 circling, at most 2% extra fuel |
| 12-19 the ladder of four timings, the 2 Kerbin day lookahead (R-1, R-2), +10% or 5 m/s | the same |
| 12-20 14:57 (F3) a new solver transfer between two stations round one planet | the same |
| 12-19 (Q6) a loop between two stations uses the routes' ladder | 12-23 19:15 it waits until A and B line up |
| 11-07 joins at the edge of a planet's space accepted; 12-22 18:03 wait there up to 6 h | 12-23 20:19 to 20:29: turn, laps, aim, the edge last |
| 10-25 cargo that does not fit on arrival is lost and paid for | 12-23 the source pays for what lands |
| 12-23 12:09 a loop switched on before 1.0.6 keeps its old clock | 12-23 21:04 new timing at once, from the next launch |
| 11-07 no new path between two moons | 12-23 21:05 aimed like between planets |
| 12-23 22:23 (card) a loop waits at most 10 years for a clean launch | 12-23 23:20, 23:21 at most 20 years, 30 for Eeloo |
| 12-23 19:17 a cleaner path from space up to a station ("probably") | 12-23 21:05 the flown path is kept |
| 09-04 a lost surface depot is matched within 500 m | 12-13 100 m |
| 12-13 a lost depot is never replaced by a ship launched after the route was recorded (never built) | 12-29 17:40 (his time) "yes, if we build something there, it can take the route cargo" (5.4) |
| 12-10 (about 500 m in low orbit) and 12-12 (2 m/s) from which a station counts as moved | 12-29 17:36 and 19:55 (his time) always 5 m/s, farther while the ship can reach; built |
| a flight is offered as a route only when all of it is sealed | 12-27 19:45 launch to the last undock is the supply run, offered without Seal (5.4) |
| 11-18 (Q17) no part of a route's flight can be re-flown | 12-27 19:45 only the part up to the last undock the route uses (5.4) |
| slingshots out of scope | 12-23 20:41, 20:44 they loop and can be routes |
| 12-23 20:21 loops fly whole laps of a flown orbit, the rest at the edge | 12-24 10:57 a round, level orbit is left at any point of a lap |
| 12-23 20:36 the cheapest path of each window | 12-24 11:04 the cheapest one within 20% of the flown flight time |
| 12-24 10:59 (card) a route ship to the Mun at every line-up | 12-24 11:03 one ship at a time |
| 12-23 21:04 (card) one ship at a time is for routes, a loop starts a copy at every launch that fits | 12-25 15:24 (card) one ship at a time for loops too, but between planets |
| 12-10 and 12-12 a loop stops, with a message, while the other mission's station is moved or gone | 12-24 11:08, 11:16 it goes on with a ghost of the station; only routes hold |
| 12-10 (Q4) a looped ship docks and disappears | 12-24 11:17, 12-23 20:44 it is drawn at the station coming and going, and flies on to its end |
| 12-23 19:15 when two stations never line up only B is timed | 12-24 11:15 the closest launch of 20 years, with the first one in place |
| 12-22 18:03, 12-23 20:21 when leaving, at the edge of the planet's space for at most 6 hours | 12-24 11:12, 11:15 never when leaving: the wait is worked out before the launch, the rest is a turned way out |
| 12-23 12:09 a loop past the Mun waits beside Kerbin and jumps once | 12-24 11:13 it leaves up to 3.3 days earlier or later (built for loops) |
| 12-23 23:21 30 years for Eeloo | 12-24 11:15 30 years for every pair with a window less often than every 20 |

Only until the new part is built: a trip longer than its window launches at every Nth one (12-20 14:56 rules every window).
Built 2026-12-27, so no longer in force: a landing that passes a moon keeps today's look (12-19). Its way in is turned like
the others (12-23 21:15 and 21:21).

### 5.3 Loops and routes: timing and shape

The rule for each situation is written in `docs/dev/route-and-loop-rules.md`; this is the list of
decisions behind it.

- 12-23 20:43, 20:44 THE DESIGN RULE: the player's own flight is the design. Launch, landing, docks,
  orbits, slingshots and air braking stay in order; Parsek turns the parts, trims or adds waits, aims
  the paths between them, and never drops a part or invents a route. The player sees the time between
  deliveries when creating a route.
- 12-23 20:59, 21:00 the word is "Ideal", not "Optimized": "the direction certain abstract paths can be
  optimized, and we try to adjust the as-flown paths in that direction, per mission segment".
- 12-23 21:02 what may change: "keep the mission profile largely the same but adjust and add/remove
  parameters, correction burns, orbit loiter counts, wait times etc."
- 12-23 21:04 (card) the same rules for loops and routes in every situation (as he said at 17:36), with
  three exceptions (12-24 11:08 adds the fourth and largest: stations): a loop does not circle between stations, stops of 10 s are for routes, and one
  ship at a time is for routes (this third one replaced 12-25 15:24: loops too).
- 12-25 15:24 (card) near one planet a loop flies one ship at a time, as a route does; between planets one for each window.
- 12-23 19:09 one planner. 17:38 simulator first, then design docs, then the game. 19:25 a visible loop
  change the simulator does not show is described to him first. 12-20 14:45 all of it is 1.0.6.
- 12-23 17:10 takeoffs and landings exactly on their recorded ground. 12-19 a landing is never off it.
- 12-23 17:13, 17:31 a ground launch to a station leaves when the station passes, no circling.
- 12-23 21:05 (card) a wasteful flight up to a station is replayed as flown.
- 12-23 11:31 two stations round one body: a route circles, at most 2%; 14:00 also between planets and
  moons; 19:51 the 2% is for such trips only, a new path between planets may cost more or less.
- 12-23 19:15 a loop between two stations waits until they line up.
- 12-24 11:08 GHOSTS FOR LOOPS, REAL SHIPS FOR ROUTES: "a loop always works with ghosts, not real vessels, which means that loops by
  definition don't have to wait; routes on the other hand - they're sending ghosts to vessels which can be real; this is by design, so
  the player can actually use the resources delivered at any time; so the two cases are very different". 11:16 (card) "Real station while it is there": a loop is timed to
  the real station and docks with it while that one is where the recording left it; when it is moved or gone the loop goes on with a ghost of it,
  without a wait, a stop or a message. Built 12-24.
- 12-24 11:17 "for approach and docking to stations we have and should use the relative-coordinate recordings - this meant that the ghost is always
  shown relative to the real station when it comes and goes". Built, coming and going (12-24, the coast after the undock 12-27); what is left is in the rules file.
- 12-24, worked out from 11:11, 11:16 and 11:17, not his words: a station counts as moved only when it left the orbit on which the recordings leave it,
  so a push by the recorded flight itself never holds a route. It replaces the open question for a ceiling (2 or 10 m/s).
- 12-24 11:15 ("for the other ones its yes") at most 20 ships of one flight at once; aiming at a landing place, a launch site or a fixed direction may
  cost 100 m/s; the best path of 30 years for planets with a window less often than every 20; for two stations that
  never line up, the closest launch of 20 years with the first station in place; no waiting at the edge when leaving. On the last one, 11:12:
  "ideally waiting should be calculated before (launch window, loiter orbit)".
- 12-24 11:14 from a tilted orbit a ship waits for its landing place "until we have correct alignment within a margin of error, don't set a "10
  day" hard limit".
- 12-24 11:11 "placement of recordings on on-rails trajectories can be dynamic to generate the correct loop / route": the recorded parts keep
  their shape, the coasting paths between them are made anew. So a big burn round the Sun stays, at a new place and size.
- 12-24 11:13 a flight past the Mun leaves up to 3.3 days earlier or later, without a wait and a jump.
- 12-28 14:30 (card) the limits that are speeds, 100, 700 and 1,000 m/s, grow with the home planet's orbit speed: "Yes, one rule for all three". Stock
  stays the same, and he sees it on the simulator before the game has it (rules file, G9). Built.
- 12-20 14:43 A to B to C waits docked at B until C is in place, without a limit. Built for stations round several moons of another planet too (12-30).
- 12-23 17:08 a planet and its own moon: the whole path is turned to where the moon is now.
- 12-23 20:02 to 20:07 Minmus and back: tilt corrected on the way, at most 41 m/s, no 2% limit. 21:52
  the same burn on the way for Bop and Pol, and Gilly with them. 12-22
  18:03 a loop from Minmus leaves when Minmus is back in place, once per window.
- 12-23 20:19 to 20:29 waits between planets: turn, laps in a flown orbit, aim, the edge last. For
  routes he said never at the edge; the rules file reads that together with "the same rules" (21:04) as
  last resort for both, because no orbit is drawn that was not flown. Not his words.
- 12-23 21:15 a direct landing that cannot be aimed (Moho): the recorded way in is turned to end at its
  landing place, "basically identical to how it was recorded, but rotated to align"; no wait at the edge.
  21:20, 21:21 its corner at the edge is "easy to hide"; no path that goes through the planet.
  21:22 from the opposite side the icon jumps at the edge to where the turned way in begins.
  12-26 12:14, on the list of all jumps of the simulator's trips: "jumps at SOI transitions for cases where we did not
  find a better solution are accepted". 12:15 "make sure the simulator reflects what the code does correctly".
- 12-23 20:36, 20:44 an orbit flown round a planet on the way to its moon is kept.
- 12-23 21:05 (card) a new path may be aimed between two moons, like between planets.
- 12-23 20:39, 20:41 slingshots: trim the loitering, correct the path mid-flight. 23:15 to
  23:21 a loop without a clean launch waits at most 20 years, 30 for Eeloo (since 12-24 30 for every rare pair), then flies the best one of
  those years. For flights that pass another planet or moon, clean is corners of at most 10 degrees and
  speeds within 1,000 m/s; a direct landing flies every window, whatever its corner.
- 12-23 23:15 from a level orbit a ship lands within one lap, on the first pass over its landing place.
- 12-23 21:33, 21:49 ("35-38 look good", examples 35 to 38) from a moon of one planet to a moon of
  another: leave when the first moon is back in place, aim so that the second is in place on arrival. A
  station or ship round the Sun is timed like a planet, with a new path for every window. Two ships of one
  mission that part and meet again stay together as recorded, laps change for both at once. A slingshot
  past a moon needs that moon in place too.
- 12-22 18:03 no jump on leaving the launch planet. 18:04 a small bend on the way to a tilted planet.
- 12-23 19:16 one lap for every kind of wait; round the Sun the last part of a turn, landed about 10 s.
  16:28 route stops 10 s. 16:29 every trip goes forward.
- 12-23 13:50 one ship at a time per route, except a trip longer than its window (12-20). 12-24 11:03 one at a time for the
  Mun too, "it looks better on the map", so only trips from one planet to another overlap; "having one rule for everything is not good" (11:02).
- 2026-12-30 19:36 his time: "for short routes definitely make sure we finish the current one before we send another - i prefer it to be more rare but
  not crowded". Confirms one ship at a time near one planet; planet to planet stays one for each window.
- 2026-12-30 20:15 his time, on a card that offered to wait for dropped stages: "and what if the stage stays in orbit? we don't care about what debris
  does". Stages never delay a launch, as since 11-24.
- 12-24 10:57 (card) a round, level low orbit is left at any point of a lap. 10:58 (card) a pass that turned the path by less than 5
  degrees is left out, the one exception to the design rule. 11:04 (card) the flight time stays within 20% of the flown one, for at most 10% more (built the same day, `parsek-missions-design.md` 7.5).
- 12-23 12:07 nothing flies until the next launch after switching on. 12:09 loops keep to the best
  windows. 21:04 (card) loops and routes that already run take new timing at once, from the next launch.
- 12-16 (O10) all waits are solved once, up front, each in its most natural place.

My reading of the above, not ruled in so many words: a route with a Duna depot and then a landing waits
docked at the depot; the start station pays the extra fuel of an aimed trip; a direct landing on Gilly or
Minmus from another planet turns the recorded way in, as at Moho.

Looped missions:

- 09-24 a copy never starts before the recorded flight has ended. 09-27 looping is only shown; the
  first run is the real one. 10-13, 11-18 it stays a player feature. 11-22 no cloning or deleting.
- 11-21, 11-24 a dropped stage's fall turns with the planet, plays in loops and does not lengthen the
  loop. 12-09 a burn near a body never landed on stays with its orbit.
- 12-23 13:48 looped replays and route ships never offer to become real ships.
- 2026-12-26 11:00 to 11:11, loops and routes: "we have to show the ghost rendered all through the flight, with no gaps [...] if there are jumps, the
  ship should always be rendered, and just jump its position"; where nobody recorded it, on its orbit "just like the finalizer does". 11:22, the
  exception: a paused, stopped, deleted or auto-paused route is "like telling the ship to abort mission; its fine if it disappears", and a watch then
  goes back "to the original anchor". Full words: `route-and-loop-rules.md`, "The ship is always drawn".
- 2026-12-25 18:56: a mission whose probe falls into Jool after its pass launches only every 11 to 12 years, because few launches lead back
  to that fall: "sounds right". A recorded fall stays a part of the loop (`route-and-loop-rules.md`, section 14, point 10).
- 2026-12-29 20:55 his time, loops and routes, on a card: a probe or stage left in orbit at another planet turns with the arriving ship ("Yes, turn
  them together"). Replaces his answer of 2026-12-19, which left dropped ships as they are until a flight needs it (`route-and-loop-rules.md`, section 8).

### 5.4 Supply routes

- 2027-01-01 17:07 his time, on a station that his docking had raised by 3 km: "make sure that in case that blocks the route, we have a clear message about
  why and what the expected orbit parameters are for that route". 17:08: "should be visible as the pause reason but also give more details about
  expected parameters when hovering / expanding the route info". Built: the reason in the Status cell, the expected orbit and the orbit now in its
  hover and in the route's details, the expected orbit in the paused message (design 7.2).
- 2027-01-01 15:37 his time, on a picture of the Create Route window of his Minmus harvester: "create route for the minmus harverster is not good -
  i expected to have more sections so i can start the route from when it started mining landed on minmus and end when it delivered and undocked
  from the station". Built: a flight whose mining record was lost, and a flight saved as several missions, have their mining section; the last line
  reads "Docked at <station>, then undocked" (design 6.8). A run ended there already (12-27 below), and docked time is still not part of it.
- 2027-01-01 01:10 his time, when told to fly the run again to get his route: ":))) no... fix the bug so i get the correct route candidate".
  Built: a flight that was saved as several missions is offered as one candidate, and its recordings stay as they are (design 5.2.1).
- 2026-12-30 18:22 his time, on a picture of the Create Route window: "we already enumerate what cargo we deliver in the list Cargo column entry -
  no need to repeat it at the bottom text". Built for the create and the trim form (design 6.8, "The UI").
- 2026-12-30 18:25 his time, on a picture of a route's row without its buttons: "i want to be able to clock anywhere in this area (excluding buttons from
  Advanced UI mode) to expand the route", "expand and contract, toggle". Built for candidate rows too. 18:26, on the "Next launch window on ..." line
  under the cargo rows: "move that line closer to the top". 20:18, on that line right under "Delivers each
  run": "i think "Delivers each run:" line should be exactly above the cargo list; maybe put the "Next launch window" line at the very top above
  "Delivers.."". Built so: next run, what each run delivers, cargo rows.
- 2026-12-29, the design review (`plans/plan-design-review-2026-12-23.md`, his marks and comments, 17:23 to 17:45 his time):
  - What a route brought to a ship is taken out again when a rewind goes back to before it: "when we rewind, we restore the state of the ship at that
    particular moment - so if it was half empty, it goes back to being half empty, and requires the routes to play out to fill it back up". Built since
    2026-10-07 for fuel and ore and since 2026-12-29 for stored parts (design 10.6).
  - A base built later on the spot of a lost depot takes its route over: "yes, if we build something there, it can take the route cargo". As built.
  - A route comes back running after a plain rewind too, as after a Re-Fly: yes. Not built yet (plan item 15).
  - A flight that only took cargo is not offered as a route; routes that exist keep running: yes. Not built yet (plan item 23).
  - A docking push must not stop a route: "docking pushes the station a bit - this is normal in gameplay". Decided at 19:55 his time in a third document, after two analyses he asked for:
    "A. Always 5 m/s, farther while the ship can reach". Pushes of up to 5 m/s in total never stop a route; beyond that it goes on while the ship can reach the station with at most 100 m/s;
    farther off it waits. Loops use the same limit and never stop. Numbers, arguments and what was not taken: `route-and-loop-rules.md`, "When a station counts as moved". Simulator first, then the build (plan item 24, built 2026-12-30).
- 2026-12-27 19:56Z, on runs that fill a station's inventory with the same parts: "a cargo configurator for the supply route where we can
  select what we leave out of delivery - probably as a list with each item having a toggle.. and a number of inventory spaces that specific
  part can occupy!"
- 2026-12-27 19:57Z: "a route should start with a part type occupying only one inventory slot, and if the user wants more than one they can
  change the route configuration to try to fill more for the parts they need more of, if there's room".
- 2026-12-27 19:59Z: "yes" to five points: (1) the number counts every part of that type on the station, whoever brought it; when one is
  there the route brings no more, and when a kerbal uses it up the next run brings a new one; (2) stacks such as repair kits are topped up first, so
  one slot stays full; (3) when nothing on the list is needed, the ship stays home; (4) with several stations, each has its own list; (5) routes that
  exist already start at one slot per part too, and what is on the station stays there. All built the same day, lane RVR-35 green (design 6.5, rules file
  "What a run brings", todo `SUPPLY-ROUTE-PARTS-FILL-THE-STATION`).
- 2026-12-27 23:50Z, on a picture of the rows: "not "Spaces", "Slots"; and mouse over has to clarify what it means - they're inventory slots; and
  center those numbers between - and +". Built the same night.
- Worked out from these, not the owner's words: the slots that ships under way will fill count too; a change counts from the next dock on; a part left out
  after the ship loaded it at a stop on the way stays aboard; the number goes up to 99.
- 2026-12-27 19:45 WHAT THE SUPPLY RUN IS: "there's the part from launch to undock which is the supply run which should be offered as a candidate
  route; that part is sealed, it ended at the undocking; then there's the second part, from undocking to.. deorbiting and projected crash; I can
  understand that this part of the mission stays re-fly-able, but it does not affect the supply route, its not part of it". Asked again with a
  recommendation to close Fly on the whole flight, 19:46: "no, read what i told you". Built the same day (design 5.3).
- 2026-12-27 22:26 A ROUTE COMES BACK RUNNING AFTER A RE-FLY: asked whether a route that was running switches itself back on when the clock, after
  a Re-Fly of the deorbit, reaches the route's creation again, and one he had paused stays paused: "yes" (design 10.6). 2026-12-29: the
  same after a plain rewind (S7-G2 of the design review): yes. A stock revert follows the same rule.
- 2026-12-29 A FLIGHT THAT ONLY TOOK CARGO: asked whether it stops being offered as a route, with the offer cut at the last delivery when only the
  last stop loads, and routes that exist left alone (S8-G4 of the design review): yes (design 5.3). It replaces the pure pickup route of M3a for new routes.
- Worked out from the 19:45 ruling, not his words: with several stops the run ends at the last undock the route uses; the part before that undock keeps the older
  refusal (Q17), because a Re-Fly there would change the run.
- 2026-12-24 11:10: "we do not deliver crew; a route is defined by docking, transferring resources (not kerbals) and undocking; this is a clear
  rule". A flight beside a station without docking has no stop there. Stored parts count as cargo; a claw counts as a dock.
- 2026-12-27 11:39 (card) "Turn the path at each dock": after a dock at a station in orbit a route's path to the next station is turned with the station it
  leaves, as in loops: "Shorter stops on many routes, rarely 10 seconds; running routes get new delivery times once." Circling to save time stays. Built.
- 2026-12-24 11:09: what a start station gives "depends on what resource we took or delivered; without a tank, we can take inventory parts". Every
  kind that was taken there has to be there; only the extra circling fuel is left out where it has no tank for it (built).
- Read from the 11:10 answer (2026-12-25, not a ruling of its own): cargo is delivered only by a ship that docks. A route with stations round
  several moons of another planet sends no ship at a window where it would miss one of them; its row shows the next ship that leaves.
- 2026-12-25 21:13: a route that ends at the Space Center: "we have to assume that it means that we come back to the space center and dock to some
  kind of depot there". It is timed and delivers like one to a base; the game needs no change for it (rules file, "Rules for every situation").
- 2026-12-24: no ship leaves while the destination is full: "the point of supply routes is to keep it topped up". Read from this: cargo under way counts.
- 2026-12-23: a run delivers until the station is full, checked on arrival, and the source pays for what
  lands, stop by stop (PR #3557).
- 2026-12-19: extra fuel for a better timed trip is charged to the source; the refinery's input is
  charged; no route ship is shown while its destination is moved.
- 2026-10-21: logistics has no money; a route only moves resources. Todo `LOGISTICS-WITHOUT-MONEY` (closed, in the done todo volumes),
  design header "Route money removed".
- 2026-11-20: a deleted route loses the cargo it has taken (warned in the dialog).
- 2026-11-15: a route that mines an asteroid or comet is unlimited, like ground ore, and never drains the
  real rock (design 19.3 row 4).
- 2026-12-03: committed recordings are immutable; a route never rewrites one.
- Older rulings kept in the design: proximity transfer of a lost surface endpoint (2026-09-04,
  10.1), its 100 m radius (2026-12-13, 7.1); the harvest plausibility cap (2026-10-06, 19.4 M2);
  adopted endpoint parts (2026-10-07, 7.1); room checked once at dispatch for a multi-stop run
  (2026-10-25, 10.13; what does not fit is no longer paid for, see 5.2); a mission spanning a route tree is route-bound (2026-10-31, 0.6); route
  overview lines retired (2026-11-12, 17); a route seals the Re-Fly of its destination
  (2026-11-30, 5.3); a Re-Fly of a route's source is refused (Q17, 10.16; since 2026-12-27 only up to
  the last undock, see the top of this list).
- 2026-12-16 (launch-site thread, 14:52Z): a launch site on another world (a Kerbal Konstructs site
  on the Mun) counts as a free cargo source for routes, like the KSC.
  `docs/dev/plans/launch-site-mod-support-priority.md` section 1; built 2026-12-22
  (`LaunchSiteRegistry.IsLaunchSiteStart`).

Loops, stations and layout (2026-12-10 to 12-12):

- Looped docking to another mission's station is timed by the live station and approaches it live while it is on
  its recorded orbit (within what a push of 5 m/s can do, or as far as the ship's last coast reaches, 2026-12-29; before, about 500 m and 2 m/s). The stop outside those
  limits was replaced 2026-12-24 (5.2): the loop goes on with recorded ghosts, without a message (phasing doc 5.8).
  Routes hold, with one paused and one resumed screen message (5.9). `LOOPED-DOCK-LIVE-STATION`, design 7.2.
- 2026-12-12 18:27Z: no second Fable review of the looped-docking PRs ("I agree with the 'No'"),
  which settles the owner's 2026-12-11 request for a full review of every PR; the review of
  2026-12-12 ran and its fixes are #3168 and #3172.
- Send on a paused route restarts the run at the press; a phase-locked route waits for its window.
- Route row: Go to | Watch; details: Rename | Delete, Log, Add docked modules (confirm window listing
  the changes). (Link round-trip stood last until 2027-01-01, see below.)
- Missions window: a mission a route repeats shows a Route button that opens Logistics.
- 2026-12-12 19:24Z (PR #3186): a route's interval in the Logistics window uses the game time
  format y d h m s with zero parts hidden, and the cell drops "every" (the header says it). The
  question whether the details estimate (`2x (~4m 42s)`) keeps its short `~` form was never
  answered; the defaults stayed.
- 2026-12-12 16:50Z: the README leads with the big features, naming "Logistics network with
  automated supply routes" (the README has an "Automated supply routes" section).

Trim (plan `plan-route-loop-start-choice.md` section 1, R1 to R15):

- 2026-12-12 14:05Z, an idea later superseded: trim routes with the Mission Profile / Mission Log
  sections. The analysis recommended start and end pickers in the Profile's words instead, and the
  owner picked "Stop pickers and mining start" (R1).
- R1 build stop starts and a mining start; R2 a route delivers only cargo taken on after its start;
  R3 / R4 mining time stays in the run and plays as a ghost; R5 miner and refinery may be separate
  routes; R6 a new route starts at the launch; R7 an undock is still required; R9 / R10 Trim window,
  also shown at creation, start and end trim; R12 the window is the only create flow; R13 refineries
  keep the stock rule; R14 a moved start station pauses the route; R15 the window lists journey legs,
  docked time is grey and never chosen.
- 2026-12-13 19:45Z: "Load from base" is the launch leg (plan R15).

1.0.6 scope (todo `ROUTES-FINISH-1-0-6` sections A and C, 2026-12-16):

- A1 / R1-R8 of the warp plan: a warp or a Parsek time jump delivers every run that came due, in
  time order across routes, each run checked at its own time; up to 3 runs keep their own History
  rows, more become one summary row; a dry source delivers nothing.
- A2 cargo arrives when the route ship is seen to dock (check live); A3 / C3 two-station routes lock
  to the destination (replaced, 5.2); A5 Pause then Activate has no backlog; A6 the owner plays routes by hand too.
- C4 final limits: no crew, one route per flight, no ElectricCharge, deleted route loses its cargo,
  no cancel of a run in flight, docking port or claw only.
- C5 waiting-time cuts and trimmed-only candidates are in 1.0.6. The waiting cuts are option D of
  the trim analysis (docked and landed waits collapse automatically, orbit waits in whole station
  orbits, later perhaps a mining wait shrunk to its drill time), which is largely A4 by another
  name; the todo's A4 and C5 point at each other.
- C6 every item of section B gets a test lane.

Instant docks (plan `plan-route-instant-docks.md` section 1, O1 to O11):

- 2026-12-13: docked time does not count in a run, loading is instant; the window change first;
  docked time is a wait place the schedule may use.
- 2026-12-19: the 10 s pause comes once per ground stop, not per dock (built 2026-12-24, todo
  `ROUTE-GROUND-PAUSE-PER-DOCK`).
- 2026-12-16: a ground stop pauses about 10 s (chosen over the recommended "leaves at once"); a
  station stop waits for the station's lap; a dock with no cargo is a stop like any other; every
  existing route shortens at once; a stay that cannot be skipped is replayed and the Trim window
  says so; transfer windows: launch late, one up-front deterministic solve over every wait place;
  routes first, other looped missions later.

Repeated docking at one stop (plan `plan-route-repeated-docking.md` section 7, 2026-12-17):

- Several docks at one vessel in one flight are ONE stop that moves the net total (100 in, 40
  taken back = 60), and all of it arrives when the ship first docks; a last stop ends the run there.
- Only a dock at another vessel, or mining, in between makes the second dock a new stop; no time
  limit.
- A dock that moved nothing at another vessel is ignored instead of refusing the flight; the route
  ship still docks there as flown.
- Routes created before this is built stay as they are; creating again or trimming gives the
  single stop.
- Built as decided (#3297). Engineering fallbacks, not owner rulings: a port dock and a claw grab at
  one vessel and a vessel somewhere else at the second dock stay two stops (a re-dock flown from the
  other half is the same stop, owner card of 2026-12-20, built 2026-12-22); a re-dock at a start-docked (M1) depot is not folded into the origin.

Owner cards of 2026-12-19 (route plans audit, PR #3313 and its follow-up):

- Build order: the warp catch-up (A1) and instant docks (A4) are built in this project, A1 first;
  C5's waiting cuts are built with instant docks.
- The never-built `Re-target` and `Revalidate` route actions are dropped: a route whose
  destination is gone or whose source flight changed is created again (design 6.1, 6.6, 10.1,
  10.2, 10.15, 10.16).
- Depot routes with several stops created before the depot charge fix (#3296) keep their old
  charge; the 1.0.6 changelog tells players to create such a route again.
- Route PR descriptions keep the "Requested by" line.

Owner request of 2027-01-01 (17:51 UTC), to check routes by watching them from start to end:

- A route's details have a button `Warp to next...`: "it needs to be a soft time warp like we use for Rewatch,
  stopping at 1x right before the route run starts". Then `Watch` in flight follows the whole run
  (logistics design section 8, "Warp to next..."; todo ROUTE-WARP-TO-NEXT-RUN). Its place (18:30 UTC):
  "put it under Rename / Delete"; `Log`, `Trim...` and `Add docked modules` follow it.

Owner ruling of 2027-01-01 (18:36 and 18:37 UTC), on linking two routes into a round trip:

- "'Link round-trip...' ..do we really need it? usually supply runs are limited by available resources and trip
  cadence; does it have any actually useful functionality except for 'syncing' ghost animations?" It had none
  beyond making one route wait for the other. "ok, remove it": the button and its partner window are gone in
  1.0.7. Pairs in older saves keep taking turns and keep `Unlink`, so nobody's deliveries change with the update
  (logistics design section 9; todo ROUTE-LINK-REMOVED).

Owner ruling of 2027-01-01 (19:27 and 19:48 UTC), on routes that share a depot:

- "if we have a high cadence route which takes all the fuel from a depot.. and a low cadence but important route that never gets to run.. i think priority is
  needed; we should probably show it also in Basic UI mode". On a card he picked "Always": the depot keeps one full load of the more important route all the time,
  a less important ship takes only what is above it. The same card said: routes start at 0, a higher number is more important, equal numbers work as before, paused or
  broken routes keep nothing, and the route that waits names the depot and the other route. Rule: `route-and-loop-rules.md`, "Several routes at one depot". Plan and
  examples: `plans/plan-route-priority.md`. Built 2027-01-01 (logistics design 6.5 rule 9; todo ROUTE-PRIORITY-AT-A-SHARED-DEPOT).

Owner rulings of 2027-01-01 (19:43 and 19:46 UTC), on how a route says how often it runs:

- "i think the Every column is not useful and we should remove it; we let Every in the dropdown area of the route - and I
  think we should show it there in Basic also; but we need to clarify what 2x, 10x etc. means; because it can be
  misinterpreted as 10x more often". Of the wordings offered he chose "Show the time only": `Runs every: 6h (fastest: 2h)`,
  and on transfer windows `Runs every: 2nd window (about 4y 84d)`; no multiple anywhere (logistics design section 0.9;
  todo ROUTE-EVERY-COLUMN-REMOVED).
- On typing that time (21:17 and 21:18 UTC): "we enforce the formatting? make sure to mention it in the hover text", "don't
  accept any other input if not proper formatting, sanitate string", "center that text in the box".
- On a route's priority, the same evening: "i think priority is needed; we should probably show it also in Basic UI mode".

## 6. Build order

`docs/dev/plans/plan-one-launch-planner.md` section 4, for loops and routes together. The feature order
the owner set on 2026-12-19 (warp catch-up, then instant docks) is done apart from the parts carried
over there.

## 7. Owner notes not yet analysed

None. The 2026-12-17 note on repeated docking is analysed and planned (todo `ROUTES-FINISH-1-0-6`
item A7, plan `plan-route-repeated-docking.md`).

## 8. Handoffs and threads

- No handoff is open. The finished ones of the route, solver, landing, planner and simulator threads
  are under `docs\handoff\done\` in the umbrella folder on the owner's PC (outside git); the last is
  `one-launch-planner\`, moved there on 2026-12-26.
- Route loop trim, 2026-12-12: `handoff/2026-12-12/route-loop-trim/` in the project files and on
  branch `claude/route-loop-trim-handoff`. DONE: every step it lists merged by 2026-12-13
  (#3179 #3184 #3193 #3202 #3204 #3211 #3212 #3222 #3233 #3236, PDFs #3223 #3237). Its thread
  stopped on 2026-12-13 before the last steps; other sessions finished them. The final
  review of the whole trim build (plan R8, Step F) ran 2026-12-19 (todo D1, done).
- The project's route threads (trim, multi-stop bugs, route Watch, looped docking, warp plan,
  repeated docking, the 2026-12-18 top-10 fixes) are closed or finished. Their rulings are in
  section 5. Their leftovers were checked on 2026-12-19: the ones found only in the threads (the
  PR #3177 review non-blockers, a GUIClip error on Logistics rename, the foreign-station
  multi-stop lane, the depot two-stop lane, the owed reviews) are now `ROUTES-FINISH-1-0-6` B12,
  B13 and D1 to D7.
