# Supply routes: the one index

Start here for anything about supply routes (Logistics). This page only points: the design doc,
plans and todo entries it names are the authority for what they say. Each ruling below is one line
with a link to where it is written in full.

Last verified: 2026-12-18 against main 295080b, written as if PR #3296 (depot debit over every stop) has merged.

## 1. Where things stand

- Shipped in 1.0.5: routes on the Missions loop engine, every milestone M1-M6, loop trim (depot
  start, mining start, end trim), the Create Route / Trim Route window as journey legs, the station
  holds (destination and start station moved off orbit), route Watch / Go to / Log / Add docked
  modules, the multi-stop fixes.
- 1.0.6 is the "finish and prove routes" release. The one work list is todo
  `ROUTES-FINISH-1-0-6` (`docs/dev/todo-and-known-bugs.md`): section A rulings, section B features
  never proven in game (each owes a test lane), section C the owner's decisions.
- Built in the owner's other account, not in this project's threads (owner 2026-12-16): the warp
  catch-up (A1), instant docks (A4), and the two postponed trim features (C5: cutting waiting time
  out of a loop, routes that qualify only once trimmed).
- Not started: two-station routes locked to the destination (C3), the test lanes of section B.
- Built 2026-12-18, not flown: repeated docks at one stop folded into one stop (A7; plan
  `plan-route-repeated-docking.md` PRs 0 to 4, PR #3297; PR 5, the fixture
  `bdock-redock-transfer-recorded` and two lanes, needs the PC).
- Fixed 2026-12-18, not flown: a depot route with several stops pays the depot for every stop's
  cargo, not only the first stop's (`ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY`, plan PR 6, PR #3296; its
  lane is owed).
- Fixed 2026-12-18, not flown: a Parsek time jump in low orbit no longer turns a loaded station's
  orbit, which held station routes (`ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP`, PR #3298); LSD-5
  (B1) owes a re-flight.

## 2. Documents

Design and player docs:

- `docs/parsek-logistics-supply-routes-design.md`: the design. Section 0 (routes on Missions) and
  19 (provenance model, milestones) are authoritative; 5.5.1 several docks at one vessel are one
  stop; 5.6 is the player story of trimming; 6.5 what a depot origin pays; 6.8 the trim as built;
  7.2 the station holds and the time jump; 10.7 (warp) is replaced by the warp catch-up plan when that
  is built. PDF: `docs/pdf/parsek-logistics-supply-routes-design.pdf`.
- `docs/parsek-missions-design.md` 6.1 / 7.3: the route span floor and member clip.
- `docs/dev/design-logistics-claw-producer.md`: the claw as a connection.
- `docs/dev/design-gui-inventory.md` 3.6-3.7 and the 2026-12-12 change notes: the Logistics window,
  Route History, Trim window, depot configuration confirm.
- `docs/user-guide.md`, section "Logistics (Supply Routes)" and "Trimming a route".
- `.claude/CLAUDE.md`, "Hard rules": the UI exceptions for the Route History window, the Trim
  window and the depot configuration confirm.

Plans:

| Plan | Status |
| --- | --- |
| `docs/dev/plans/plan-route-warp-catch-up.md` | rev 2, every question answered, NOT built (owner's other account); status note 2026-12-18 (stops are visits, depot draw over every stop, the time jump fix). Todo A1. |
| `docs/dev/plans/plan-route-instant-docks.md` | rev 2 (2026-12-17, the owner's seven answers folded in), PAUSED until the owner says go. Step 1a code is on branch `claude/project-thread-y3qgsm`, unmerged; status note 2026-12-18: its reader must read stops as visits (A7). Todo `ROUTE-DOCKED-TIME-IN-RUN`. |
| `docs/dev/plans/plan-route-loop-start-choice.md` | rev 3, every step merged (trim). Leftovers moved to `ROUTES-FINISH-1-0-6` B1, B4, B11. Since 2026-12-18 a trim names whole stops (#3297) and the clamp's origin draw also pays a Default depot origin (#3296). |
| `docs/dev/plans/plan-route-repeated-docking.md` | rev 1 (2026-12-17), analysis and plan, the owner's four answers in its section 7. PRs 0 to 4 MERGED 2026-12-18 (#3297), PR 6 (depot debit) #3296, not flown; PR 5 (fixture and lanes) owed on the PC; D6 open. Todo A7. |
| none yet | C3 two-station routes locked to the destination; the section B lanes. |

Done plans and research (history only): `docs/dev/done/plans/plan-logistics-*.md`,
`plan-mmis9-route-branch-freeze.md`, `plan-route-rewind-dormant-visibility.md`,
`logistics-without-money.md`, `fix-logistics-rewind-determinism.md`; `docs/dev/done/research/`
`logistics-*`, `loop-playback-and-logistics.md`, `route-funds-vs-cargo-2026-10-21.md`;
`docs/dev/research/g10-interbody-route-feasibility.md`, `claw-grapple-coupling-internals.md`.

Owner pages (claude.ai artifacts, readable from the owner's account only; anything load-bearing is
copied into the plans):

- Route loop trim analysis (2026-12-12): https://claude.ai/artifact/HHP4D7sHptsDWPVVtrzr9M
- Trim window mock (2026-12-12): https://claude.ai/artifact/H4TrG7iqKeBVy1dT1a1GKj
- Instant docks owner doc (2026-12-13): https://claude.ai/artifact/2Lbo2gX2DgdNa2zi5xFEGa
- Looped docking to a live station (2026-12-10): https://claude.ai/artifact/HTd1cHQc8URi3Kq1QL8fvT
- Gameplay map, section "Finishing supply routes": https://claude.ai/artifact/3YxYrbPGLU51VcEXpTBN4j

## 3. Todo entries

Open:

- `ROUTES-FINISH-1-0-6`: the 1.0.6 list (above).
- `ROUTE-DOCKED-TIME-IN-RUN`: instant docks; plan above, paused.
- `ROUTE-VISIT-ORIGIN-REDOCK-SPAN`: a depot origin docked to twice before leaving builds no route (`origin-span-mismatch`); filed with #3296.
- `ROUTE-VISIT-EARLY-DOCK-RENDER`: a skipped dock before the first stop, or on a one-stop route, may not render like a middle stop; filed with #3296.
- `FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS`: the forward jump may still turn loaded orbits in low orbit (the FF button's twin of the fix below).
- `LOOPED-DOCK-LIVE-STATION`: leftovers of the live-station approach routes use.
- `ROUTE-CREATION-TREE-IDS-UNREAD`.
- Older test-program entries, to re-read against B before work: `INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER`,
  `HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND`, `FIXTURE-CAREER-ROUTE-WITH-REWIND-POINTS`,
  `FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH`, `FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING`,
  `FIXTURE-DUNA-PARK-RECORDED-LANE-PENDING`.

Closed recently (struck in the todo file): `ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP` (2026-12-18,
#3298, LSD-5 re-flight owed), `ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY` (2026-12-18, #3296, lane owed),
`ROUTE-LOOP-TRIM` (2026-12-17),
`ROUTE-ORIGIN-PEELED-TRANSPORT-REFUSED`, `ROUTE-ENDPOINT-DEPOT-LEG-COUNTED-AS-TRANSPORT`,
`ROUTE-STATION-SPEED-CHECK-FALSE-MOVED`, `ROUTE-MIDDLE-STOP-STATION-GHOST`,
`CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE`, `ROUTE-DELETED-MID-CYCLE-LOSES-CARGO`.

Lanes: `docs/dev/autotest-status.md` is the status authority. Route lanes are the RVR, IR, MINE,
LSD, RS and AST rows and GUI-25 / GUI-26. Not green today: LSD-5.

## 4. Owner rulings, one line each

Standing:

- 2026-10-21: logistics has no money; a route only moves resources. Todo `LOGISTICS-WITHOUT-MONEY` (closed, in the done todo volumes),
  design header "Route money removed".
- 2026-11-20: a deleted route loses the cargo it has taken (warned in the dialog).
- 2026-12-03: committed recordings are immutable; a route never rewrites one.

Loops, stations and layout (2026-12-10 to 12-12):

- Looped docking to another mission's station waits for the live station, approaches it live, and
  stops while the station is off its recorded orbit (position within about 500 m scaled by orbit,
  speed within 2 m/s); routes hold the same way. `LOOPED-DOCK-LIVE-STATION`, design 7.2.
- Send on a paused route restarts the run at the press; a phase-locked route waits for its window.
- Route row: Go to | Watch; details: Rename | Delete, Log, Add docked modules (confirm window listing
  the changes), Link round-trip.
- Missions window: a mission a route repeats shows a Route button that opens Logistics.

Trim (plan `plan-route-loop-start-choice.md` section 1, R1 to R15):

- R1 build stop starts and a mining start; R2 a route delivers only cargo taken on after its start;
  R3 / R4 mining time stays in the run and plays as a ghost; R5 miner and refinery may be separate
  routes; R6 a new route starts at the launch; R7 an undock is still required; R9 / R10 Trim window,
  also shown at creation, start and end trim; R12 the window is the only create flow; R13 refineries
  keep the stock rule; R14 a moved start station pauses the route; R15 the window lists journey legs,
  docked time is grey and never chosen.

1.0.6 scope (todo `ROUTES-FINISH-1-0-6` sections A and C, 2026-12-16):

- A1 / R1-R8 of the warp plan: a warp or a Parsek time jump delivers every run that came due, in
  time order across routes, each run checked at its own time; up to 3 runs keep their own History
  rows, more become one summary row; a dry source delivers nothing.
- A2 cargo arrives when the route ship is seen to dock (check live); A3 / C3 two-station routes lock
  to the destination; A5 Pause then Activate has no backlog; A6 the owner plays routes by hand too.
- C4 final limits: no crew, one route per flight, no ElectricCharge, deleted route loses its cargo,
  no cancel of a run in flight, docking port or claw only.
- C5 waiting-time cuts and trimmed-only candidates are in 1.0.6, built in the other account.
- C6 every item of section B gets a test lane.

Instant docks (plan `plan-route-instant-docks.md` section 1, O1 to O11):

- 2026-12-13: docked time does not count in a run, loading is instant; the window change first;
  docked time is a wait place the schedule may use.
- 2026-12-16: a ground stop pauses about 10 s; a station stop waits for the station's lap; a dock
  with no cargo is a stop like any other; every existing route shortens at once; a stay that cannot
  be skipped is replayed and the Trim window says so; transfer windows: launch late, one up-front
  deterministic solve over every wait place; routes first, other looped missions later.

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
  one vessel, a re-dock flown from the other half, a vessel somewhere else at the second dock stay
  two stops; a re-dock at a start-docked (M1) depot is not folded into the origin.

## 5. Owner notes not yet analysed

None. The 2026-12-17 note on repeated docking is analysed and planned (todo `ROUTES-FINISH-1-0-6`
item A7, plan `plan-route-repeated-docking.md`).

## 6. Handoffs and threads

- Instant docks: `docs\handoff\trim-instant-docks\HANDOFF.md` in the umbrella folder on the
  owner's PC (outside git). Its rulings and next steps are now in `plan-route-instant-docks.md`
  rev 2. When work resumes, merge main into `claude/project-thread-y3qgsm` and take main's copy of
  the plan (both sides add the file).
- Route loop trim, 2026-12-12: `handoff/2026-12-12/route-loop-trim/` in the project files and on
  branch `claude/route-loop-trim-handoff`. DONE: every step it lists merged by 2026-12-13
  (#3179 #3184 #3193 #3202 #3204 #3211 #3212 #3222 #3233 #3236, PDFs #3223 #3237). Its thread
  stopped on 2026-12-13 before the last steps; other sessions finished them. Not found: a record
  of the final review of the whole trim build (plan R8, Step F); it is listed in the todo.
- The project's route threads (trim, multi-stop bugs, route Watch, looped docking, warp plan) are
  closed or finished; their rulings are in section 4 and their leftovers in the todo entries above.
