# Supply routes: the one index

Start here for anything about supply routes (Logistics). This page only points: the design doc,
plans and todo entries it names are the authority for what they say. Each ruling below is one line
with a link to where it is written in full.

How this page is kept (owner choice 2026-12-17, decision card 16:12Z, "New index page in the
repo"): this is the one index for supply routes; every new route doc, plan, owner ruling or
handoff gets a line here in the same change that adds it.

Last verified: 2026-12-23 against main e771fcc79 (states of plans, lanes and rulings; the route docs
audit before it, 2026-12-19, has its working notes in the project files, `routes-audit-2026-12-19/`,
outside git).

## 1. Where things stand

- Shipped in 1.0.5: routes on the Missions loop engine, every milestone M1-M6, loop trim (depot
  start, mining start, end trim), the Create Route / Trim Route window as journey legs, the station
  holds (destination and start station moved off orbit), route Watch / Go to / Log / Add docked
  modules, the multi-stop fixes.
- 1.0.6 is the "finish and prove routes" release. The one work list is todo
  `ROUTES-FINISH-1-0-6` (`docs/dev/todo-and-known-bugs.md`): section A rulings, section B features
  never proven in game (each owes a test lane), section C the owner's decisions, section D owed
  reviews and cleanups.
- On 2026-12-16 the owner set the warp catch-up (A1), instant docks (A4) and the two postponed trim
  features (C5: cutting waiting time out of a loop, routes that qualify only once trimmed) to be
  built from the owner's other account. On 2026-12-19 the owner moved them to this project (card
  "Warp first, then instant docks"): the warp catch-up is built first, then instant docks, and C5's
  waiting cuts are built as part of instant docks. Status 2026-12-23: the warp catch-up is built and
  its lanes are green (IR-6b `2026-12-22_0502`, RVR-22 `2026-12-22_0508`), instant docks step 1a is merged
  (PR #3320, no behaviour change) and the rest is in PR #3469, and the trimmed-only half of C5 is built (2026-12-22,
  design 6.8).
- Two-station routes (C3, `plans/plan-route-destination-lock.md` rev 4, 2026-12-19): steps 1 to 3
  merged (#3323, #3349, #3351, #3353, #3356; lanes LSD-7, LSD-8, LSD-10 green 2026-12-20); the owner
  ruled the station timing a per-run fallback ladder on 2026-12-19 (as recorded when both stations
  line up, else free extra laps, then a solver near-copy, past about 2 Kerbin days timed to the
  destination only); on 2026-12-23 he replaced it by one method, circling until the station is in place
  (section on rulings below; built, switched off); Q1 (A to B to C) ruled 2026-12-20: wait docked at B until C lines up. Step 4 (extra laps of a flown coast) built 2026-12-21, lane LSD-11. Every
  remaining step is in 1.0.6 (owner, 2026-12-20); the order is
  `plans/plan-1-0-6-loops-and-routes-sequence.md`. Section B: B1 (LSD-5) green `2026-12-19_1702`, B2
  (LSD-5, LSD-6) and B6 (LSD-10) green 2026-12-20, half of B4 (RVR-26) green 2026-12-22; the other B
  lanes are not started.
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

- Opus agents implement; a Fable session the owner opens plans, supervises and does the final
  review (owner 2026-12-12 14:21Z for the trim build, 2026-12-13 19:43Z for instant docks; no agent
  launches Fable itself, `.claude/CLAUDE.md`).
- Every PR gets a review by a clean-context Opus agent (2026-12-12 14:21Z).
- Test flights before merge (2026-12-11), and a lane for every section B item (C6, 2026-12-16).
- While a question waits on the owner, a Fable agent gives a second opinion (the owner's project
  rule, which overrides `.claude/CLAUDE.md`'s "no agent names fable" for this) on the recommended
  answer (2026-12-12 08:44Z); "lets fix things the right way, no risks, no bugs" (2026-12-18
  13:30Z); a Fable second opinion before implementing (2026-12-18 23:16Z).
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
  looped docking decisions, the live approach, the loop stop and the route hold (numbers and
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

Plans:

| Plan | Status |
| --- | --- |
| `docs/dev/plans/plan-1-0-6-loops-and-routes-sequence.md` | 2026-12-20, the ORDER of all remaining 1.0.6 route, path-solver and mission loop work (tracks R, S, L) and the owner questions still open. |
| `docs/dev/plans/plan-routes-1-0-6.md` | rev 3 (2026-12-20; rev 1 Fable-reviewed), the ONE plan of all 1.0.6 route work: features F1 to F7, their tasks, what each waits on, the first wave of build agents and the owner questions Q1 to Q8. Each feature keeps its own plan below for the how. |
| `docs/dev/plans/plan-route-warp-catch-up.md` | rev 2, every step built 2026-12-19 to 12-22, the step 5 lanes green (IR-6b `2026-12-22_0502`, RVR-22 `2026-12-22_0508`). Status notes 2026-12-18 (stops are visits, depot draw over every stop, the time jump fix) and 2026-12-19 (prerequisite REAIM-S4-DELIVERY-OFFSET-COLD-CACHE for its descent-trigger path; section "A1 x A4"). Todo A1. |
| `docs/dev/plans/plan-route-instant-docks.md` | rev 2 (2026-12-17, the owner's seven answers folded in). Step 1a merged (#3320). Step 2 (ground stops wait about 10 s per dock) built 2026-12-22, RVR-27 and RVR-28 green (PR #3469). Step 3 (stops in orbit): the round trip core built 2026-12-22, inert, waiting for fixture T5.0c. Section "A1 x A4". Todo `ROUTE-DOCKED-TIME-IN-RUN`, A4. |
| `docs/dev/plans/plan-route-destination-lock.md` | rev 4 (2026-12-19), the owner's station timing rulings recorded: a per-run fallback ladder (rung 1 as recorded, rung 2 free laps, rung 3 a solver near-copy, rung 4 timed to the destination past about 2 Kd); Q1, Q3, Q5, Q6, R-1, R-2 ruled (Q1 2026-12-20: wait docked at B). Steps 0 to 4 built (#3317, #3319, #3323, #3349, #3351, #3353, #3356; step 4's lane LSD-11 green `2026-12-22_0045`); step 5 built 2026-12-22, LSD-12 green `2026-12-22_2353`; steps 6 and 7 open, all in 1.0.6 (owner, 2026-12-20). Todo C3, A3. |
| `docs/dev/plans/plan-route-loop-start-choice.md` | rev 3, every step merged (trim). Leftovers: `ROUTES-FINISH-1-0-6` B4, B11 and two open points (section 3). Since 2026-12-18 a trim names whole stops (#3297) and the clamp's origin draw also pays a Default depot origin (#3296). |
| `docs/dev/plans/plan-route-repeated-docking.md` | rev 1 (2026-12-17), the owner's four answers in its section 7. PRs 0 to 4 MERGED (#3297), PR 5 DONE and flown green (#3311), PR 6 (depot debit) #3296 with its lane owed (B12). D6 ruled 2026-12-20 and built 2026-12-22. Todo A7. |
| none of their own | The waiting cuts of C5 are in the instant docks plan, its trimmed-only half is built (design 6.8); the section B lanes are `plan-routes-1-0-6.md` section 7. |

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

Open:

- `ROUTES-FINISH-1-0-6`: the 1.0.6 list (above).
- `ROUTE-DOCKED-TIME-IN-RUN`: instant docks; ground stops built 2026-12-22, stops in orbit open (round trip core built, inert).
- ~~`ROUTE-VISIT-ORIGIN-REDOCK-SPAN`~~: a depot origin docked to twice before leaving built no route
  (`origin-span-mismatch`); filed with #3296, fixed 2026-12-21 (73af523d). Its lane is owed and needs a fixture whose transport docks twice
  at its depot origin (none committed).
- ~~`ROUTE-VISIT-EARLY-DOCK-RENDER`~~: fixed 2026-12-21, the second docked stretch kept 2026-12-22.
- `ROUTE-REDOCK-STATION-LEG-DRAWN`: the station's leg between two docks at it is drawn over the real
  station when the station is the dominant vessel.
- `ROUTE-TRIM-REDOCK-STATION-LINE-CUT`: a trimmed start still loses the second docked stretch there.
- ~~`ROUTE-LAST-LEG-CUT-BY-NEAREST-UNDOCK`~~: fixed 2026-12-22 as `ROUTE-LONG-LAST-STAY-CUTS-HOP`.
- ~~`REAIM-S4-DELIVERY-OFFSET-COLD-CACHE`~~: fixed 2026-12-19 on branch
  `claude/reaim-turn-provider-1797695123` (the re-aim resolver builds an undrawn window's answer on
  demand); the warp catch-up's descent-trigger refusal is lifted there.
- ~~`LSD5-SEPRATRON-NO-PUSH`~~: closed 2026-12-19 (PR #3319): lane LSD-5 moves Station A with the
  seam verb `SetVesselOrbit`; green `2026-12-19_1702`.
- `FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS`: the forward jump turned loaded orbits in low orbit (the FF button's twin of the time jump fix); built 2026-12-19 (T6.3), not yet seen in game.
- `LOOPED-DOCK-LIVE-STATION`: steps 1 to 7 merged; leftovers of the live-station approach routes use.
- ~~`LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED`~~: built 2026-12-22 (step L2), not yet flown
  (lane LSD-13).
- ~~`WATCH-LANE-BDOCK-APPROACH-RECORDED-ABSOLUTE`~~: closed 2026-12-22 (a new recording of the
  approach is station-relative, fixture `bdock-relative-recorded`).
- ~~`ROUTE-CREATION-TREE-IDS-UNREAD`~~: fixed 2026-12-22 (the unread field and its save key are gone).
- Route items inside umbrella entries: `NEXT-TESTS-TO-BUILD-2026-11-11` (linked round-trip routes and
  the "every N loops" cadence, live, which is B8; a live claw grab of a derelict and a route through
  it), `TEST-GAP-AUDIT-2026-10-31-RESIDUE` (route render lanes that still pin counts; fixes proven
  by xUnit only, such as `ROUTE-DELIVERY-IGNORES-DESCENT-TRIGGER`; the C1 remainder, per-resource
  conservation), `RESIDUALS-OF-ENTRIES-ARCHIVED-2026-11-07` (`ROUTE-ORIGIN-PROOF-PRODUCER-UNREACHABLE`,
  lane owed), `HARNESS-RESOURCE-ORACLE-AND-INVARIANT-RULES` (the route row term).
- Older test-program entries, to re-read against B before work: `INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER`,
  `HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND` (the route half is moot since 2026-10-21; at most a
  route-cutoff check over `ROUTE_EVENT_LOG` remains), `FIXTURE-CAREER-ROUTE-WITH-REWIND-POINTS`,
  `FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH` (its remainder is B7), `FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING`
  (only V18M owed). `FIXTURE-DUNA-PARK-RECORDED-LANE-PENDING` is a mission-loop render subject, not
  a route item.

Closed recently (struck in the todo file): `ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP` (2026-12-18,
#3298, LSD-5 green 2026-12-19), `ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY` (2026-12-18, #3296,
lane owed, B12), `ROUTE-LOOP-TRIM` (2026-12-17),
`ROUTE-ORIGIN-PEELED-TRANSPORT-REFUSED`, `ROUTE-ENDPOINT-DEPOT-LEG-COUNTED-AS-TRANSPORT`,
`ROUTE-STATION-SPEED-CHECK-FALSE-MOVED`, `ROUTE-MIDDLE-STOP-STATION-GHOST` (its foreign-station
lane is B13), `CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE`, `ROUTE-DELETED-MID-CYCLE-LOSES-CARGO`.

Lanes: `docs/dev/autotest-status.md` is the status authority. Route lanes are the RVR, IR, MINE,
LSD, RS, RDK and AST rows, GUI-25 / GUI-26, and RCN-1, RSF-1, SSC-1, H57, H58, H59, H76, V18T,
V26T, V27M, LX-1, LX-2 and MC-6. Not green today: V18T
(re-aimed 2026-12-13, not re-flown), GUI-26
(reshaped 2026-12-12, not re-flown). GUI-25 was re-flown green on 2026-12-18 (PR #3311 body,
"Green re-flights"); its `autotest-status.md` row still says not re-flown and is owed an update.

## 5. Owner rulings, one line each

Standing:

- 2026-10-21: logistics has no money; a route only moves resources. Todo `LOGISTICS-WITHOUT-MONEY` (closed, in the done todo volumes),
  design header "Route money removed".
- 2026-11-20: a deleted route loses the cargo it has taken (warned in the dialog).
- 2026-11-15: a route that mines an asteroid or comet is unlimited, like ground ore, and never drains the
  real rock (design 19.3 row 4).
- 2026-12-03: committed recordings are immutable; a route never rewrites one.
- Older rulings kept in the design: proximity transfer of a lost surface endpoint (2026-09-04,
  10.1), its 100 m radius (2026-12-13, 7.1); the harvest plausibility cap (2026-10-06, 19.4 M2);
  adopted endpoint parts (2026-10-07, 7.1); room checked once at dispatch for a multi-stop run
  (2026-10-25, 10.13); a mission spanning a route tree is route-bound (2026-10-31, 0.6); route
  overview lines retired (2026-11-12, 17); a route seals the Re-Fly of its destination
  (2026-11-30, 5.3); a Re-Fly of a route's source is refused (Q17, 10.16).
- 2026-12-16 (launch-site thread, 14:52Z): a launch site on another world (a Kerbal Konstructs site
  on the Mun) counts as a free cargo source for routes, like the KSC.
  `docs/dev/plans/launch-site-mod-support-priority.md` section 1; built 2026-12-22
  (`LaunchSiteRegistry.IsLaunchSiteStart`).

Loops, stations and layout (2026-12-10 to 12-12):

- Looped docking to another mission's station waits for the live station, approaches it live, and
  stops while the station is off its recorded orbit (position within about 500 m scaled by orbit,
  speed within 2 m/s); routes hold the same way, with one paused and one resumed screen message
  each (wording: phasing doc 5.8 and 5.9). `LOOPED-DOCK-LIVE-STATION`, design 7.2.
- 2026-12-12 18:27Z: no second Fable review of the looped-docking PRs ("I agree with the 'No'"),
  which settles the owner's 2026-12-11 request for a full review of every PR; the review of
  2026-12-12 ran and its fixes are #3168 and #3172.
- Send on a paused route restarts the run at the press; a phase-locked route waits for its window.
- Route row: Go to | Watch; details: Rename | Delete, Log, Add docked modules (confirm window listing
  the changes), Link round-trip.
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
  to the destination; A5 Pause then Activate has no backlog; A6 the owner plays routes by hand too.
- C4 final limits: no crew, one route per flight, no ElectricCharge, deleted route loses its cargo,
  no cancel of a run in flight, docking port or claw only.
- C5 waiting-time cuts and trimmed-only candidates are in 1.0.6. The waiting cuts are option D of
  the trim analysis (docked and landed waits collapse automatically, orbit waits in whole station
  orbits, later perhaps a mining wait shrunk to its drill time), which is largely A4 by another
  name; the todo's A4 and C5 point at each other.
- C6 every item of section B gets a test lane.

Two stations, how the ship is timed (design doc 8.3 and 8.4, plan `plan-route-catch-up-hop.md`):

- 2026-12-23 11:31Z: every route between two stations round one body circles whole laps after it left the real start
  station until the destination is in place, at most 2% extra fuel. Replaces "lookahead, fly at once" and "+10% or 5 m/s"
  of 2026-12-19.
- 2026-12-23 19:12Z: one planner for loops and routes; a loop keeps the shape it was flown in and is only shifted or turned,
  a route may fly a cleaner path for at most 2% extra speed; launches, docks and landings stay exact (design doc 8.2a).
- 2026-12-23 14:00Z: the same rule for routes between planets and moons, built after the same-planet routes.
- 2026-12-23 13:50Z: one ship at a time per route, except a trip longer than the wait for its window (2026-12-20).

Instant docks (plan `plan-route-instant-docks.md` section 1, O1 to O11):

- 2026-12-13: docked time does not count in a run, loading is instant; the window change first;
  docked time is a wait place the schedule may use.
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

## 6. Build order (owner card 2026-12-19)

The order of everything still open (2026-12-20) is `plans/plan-1-0-6-loops-and-routes-sequence.md`,
track R; the task detail is `plans/plan-routes-1-0-6.md`; this section keeps the feature-level order
as it was set on 2026-12-19.

No document gave an order across the open items. The audit proposed this order on 2026-12-19 and
the owner confirmed its core on a card the same day ("Warp first, then instant docks": both built
in this project, A1 first, C5's waiting cuts folded into A4); the rest stands as proposed:

1. Docs first (this page and the plans brought up to date, 2026-12-19).
2. A1 warp catch-up steps 1 and 2 before A4 instant docks step 2: the two touch the same code
   (closed form, run-row folding, cursor resets; both plans' section "A1 x A4"), and in this order
   instant docks adds one reset kind to a list the warp build has already audited.
3. C3 planned now and built after the trajectory solver thread's W1 orbit-arrival PR merges: both
   change `Missions/MissionLoopUnitBuilder.cs` (W1 merged as #3315; step 1a built on #3323; the
   ladder of plan rev 3 follows it). The A3 reading it waited on is taken from LSD-5's
   archived logs of 2026-12-18 (todo A3): today the route is never timed to its destination.
4. The section B lanes for surface and station routes at any time.
5. B7 (Duna) after the solver's W1 landing step, which moves delivery times
   (`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`), and after
   `REAIM-S4-DELIVERY-OFFSET-COLD-CACHE`.
6. A4 step 4 (one up-front schedule over every wait place) coordinated with the solver work, which
   owns the same scheduling.
7. C5's waiting cuts with A4 (they are largely the same work); the trimmed-only candidates after
   the final review of the trim build (D1).

## 7. Owner notes not yet analysed

None. The 2026-12-17 note on repeated docking is analysed and planned (todo `ROUTES-FINISH-1-0-6`
item A7, plan `plan-route-repeated-docking.md`).

## 8. Handoffs and threads

- Instant docks: `docs\handoff\trim-instant-docks\HANDOFF.md` in the umbrella folder on the
  owner's PC (outside git). Its rulings and next steps are now in `plan-route-instant-docks.md`
  rev 2. Step 1a is merged (PR #3320); the next steps are in PR #3469.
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
