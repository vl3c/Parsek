# TODO & Known Bugs

Older entries archived alongside this file:

- `done/todo-and-known-bugs-v1.md` — 225 bugs, 51 TODOs (mostly resolved, pre-#272).
- `done/todo-and-known-bugs-v2.md` — entries #272-#303 (78 bugs, 6 TODOs).
- `done/todo-and-known-bugs-v3.md` — everything through the v0.8.2 bugfix cascade up to #461. Archived 2026-04-18.
- `done/todo-and-known-bugs-v4.md` — the v0.8.3 cycle plus the v0.9.0 rewind / post-v0.8.0 finalization / TS-audit closures (closed bugs #462-#569 and the small remaining closures carried over from v3 during its archival). Archived 2026-04-25.
- `done/todo-and-known-bugs-v5.md` — the v0.9.1 / v0.9.2 cycle: Re-Fly Phase D wrap-up, debris-rendering PR stack through PR 3c and the always-shadow follow-up, Phase 11.5 storage and observability follow-ons, the multi-debris explosion-audio fix, and the carrying-over numbered items #570-#640. Archived 2026-05-10.
- `done/todo-and-known-bugs-v6.md` - the v0.9.2 / v0.9.3 bug-closure wave and the first half of the v0.10.0 cycle: Re-Fly supersede / anchor-propagation / co-bubble-retirement closures, the watch-mode W-cycle + chain-seam fixes, the schema generation-3 reset, the Missions window (tab + looping + periodicity + zero-drift reschedule), re-aim interplanetary transfers, the Map/TS render-tracer MVP (PR #1005), and the debris-rendering / switch-fly auto-record closures. Archived 2026-06-05.
- `done/todo-and-known-bugs-v7.md` - the v0.10.1 / v0.10.2 / v0.10.3 finish-up: logistics milestones M1-M6 (non-KSC origin, mod resources / harvest, pickup, multi-stop / multi-origin / round-trip, inter-body, legibility) + the claw producer; missions M-MIS-1..6 / 8 / 9 and the re-aim / periodicity / phasing solver stack; the Map/TS render rewrite cutover; the career-economy bug wave (BUG-A..H, the records-milestone recalc storm, contract-discard desync); and the ledger ground-truth audit closures. Archived 2026-07-09.
- `done/todo-and-known-bugs-v8.md` - the v0.10.4+ automated-testing buildout and the 2026-08 finding wave: the M-A5/M-A6/M-B1/M-B2/M-C1/M-C2 module records and the whole B1-B30 / EVA / BDOCK / CL / GS / V-lane flight-forensics ledger, the M-A7 render-composition Phases 1-2 closures, the interplanetary-program measurement records (Eve/Dres/Moho/Jool/Eeloo/moon-to-moon/B29 Kerbin return), the watch-mode entry-refusal family, the ledger/career capture-fix wave, the 2026-08-29 hygiene pass closures (#426 rejected-by-design, #428 won't-build), and every other struck entry through 2026-08-29. Archived 2026-08-29.
- `done/todo-and-known-bugs-v9.md` - the 0.10.5 cycle through 2026-10-06: the stock-screen reservation layer (R&D, Mission Control, Administration, Astronaut Complex, VAB/SPH crew dialog, facility menus) and the UI refresh (Real Spawn Control, Logistics + Route History, Missions, Mission Log, Kerbals, the Timeline Career view, Recordings, Settings; the Career window and recording deletion removed), the KSP-settings audit fixes, the Re-Fly / rewind / recording correctness closures, the GUI census / mirror / state-gallery buildout, and the harness flight-efficiency and post-flight dialog work. Archived 2026-10-06. It is a full snapshot: every entry still open at archival was carried into this file, together with 16 struck entries whose body still names an open residue.
- `done/todo-and-known-bugs-v10.md` - the 0.10.6 cycle through 2026-10-24: load restores the save (F9 and the Load menu put Parsek back exactly as the save was), the Re-Fly ledger safety rules and the committed-value rule (reserve, floor and debt for funds, science and reputation; contract outcomes held), logistics without money, the rewind / Re-Fly / Discard vessel holds and foreign board / seat / EVA claims, GC-7 vessel names, the recorded-velocity seed and orbit fixes, the mining / lab / ISRU fixes, and the GUI P-item wording fixes. Archived 2026-10-24. It is a full snapshot: every entry still open at archival was carried into this file, together with 52 struck entries whose body still names an open residue (an owed lane, an unfixed follow-up or a pending ruling).
- `done/todo-and-known-bugs-v11.md` - the 0.10.7 / 1.0.0 cycle through 2026-11-06: the stable 1.0 save format and its freeze, the ledger event identity (nothing paid twice across rewinds) and the rewind ledger campaign RW-1..RW-24, the scripted campaign to the Mun (CS-0..CS-7), the replay-theory audit and career-settings fixes, Re-Fly / revert / load correctness, the flag timeline, the Real Spawn Control time-jump move, the GUI census tooling closure, the pre-Parsek backup hold and the harness warp and coast speed-ups. Archived 2026-11-06, after the 1.0.0 public beta. It is a full snapshot: every entry still open at archival was carried into this file, together with 32 struck entries whose body still names an open residue (an unbuilt lane, an unfixed follow-up or a deliberately left-open edge). Struck entries whose only residue was a flight of an existing lane were discharged by the 2026-11-06 full run (all 537 lanes on main).
- 2026-11-06 (owner: this file keeps only work still to do): 59 entries with nothing left to do were moved out; their text is in `done/todo-and-known-bugs-v11.md`. They were report-only findings, accepted limitations, answered questions, recorded rulings, fixed entries whose remaining notes are not work, shipped features, and parked or unscheduled plans (PLAYER-LOOPING-REMOVAL on hold, GLOOPS-EXTRACTION not scheduled, CHILD-BRANCH-SINGLE-SLOT-OVERWRITE left until a player-visible defect shows). A struck header still in this file is fixed but its body names remaining work.
- 2026-11-07 (1.0.1 preparation): 13 more entries finished since the rotation (the three supply route fixes and the harvest edge frame from the MINE lanes, the CS-7 lander, the Re-Fly recovery stamp, the Missions header cell and the six GUI audit rulings GUI-D5 / D6 / D8, GUI-EXPOSURE-4 / 46 and GUI-I) were moved to the end of `done/todo-and-known-bugs-v11.md`, under "Moved out 2026-11-07".
- `done/todo-and-known-bugs-v12.md` - 2026-12-14, before the 1.0.5 cut: 570 finished entries moved out (the 1.0.1 to 1.0.5 cycle and older entries that finished in it): fixed and proven bugs, shipped features and fixes across far watch, Mission Rewatch, map icons, the cheat menu, supply routes and rewind, closed lanes, answered questions and recorded rulings. An entry that still names remaining work stayed here, struck or not, and so did a finished entry whose id `harness/partparity/accepted.toml` still names.
- `done/todo-and-known-bugs-v13.md` - 2026-12-22, the todo close-out: every entry was checked against the code, the flights and the owner's rulings. About 360 entries with nothing left to do, or not worth building, were moved out, each with a line saying why (finished, no longer true, or not worth building), and the full text of 31 entries that are only partly done or whose fix still owes a flight, which stay here under the same id with what is left. A finished entry whose id `harness/partparity/accepted.toml` names moves too now: its gate reads the archive volumes as well. Second pass 2026-12-23: the finished entries other work had left here (about 50) followed; the flights some of them still owe are one table here, FLIGHTS-OWED-BY-FINISHED-FIXES. Third pass 2026-12-23: 32 finished entries, and the full text of 10 that are only partly done.

When referencing prior item numbers from source comments or plans, consult the relevant archive file.

---

## ~~CAMERA-TOOLS-IN-WATCH~~: Camera Tools Continued films the watched ship in a Rewatch and a far watch [BUILT 2026-12-24 (1.0.6), branch `agent/project-thread-sqcpa4`; owner request and decision; CAM-1 to CAM-3 green]

Owner, 2026-12-24: "we need to check if we can add support for "Camera Tools continued"; some players which make videos for youtube probably would benefit from it"; then picked "Rewatch and distant watch". Built (`design-far-watch.md` 7.10, `mod-compatibility-notes.md` "Camera Tools Continued"): the mod runs while the camera drone is the active vessel and stays off in a near watch. Chase and path cameras are put on the watched ship; a standing camera is held by the planet, because the mod cannot see the drone's shifts of the scene's origin. `CameraToolsWatchTests` cover the rules and the reading of the mod. Green: CAM-1 (a fly-by in orbit, the chase camera, V and End, the near watch), `2026-12-25_0132`. HUL-1 stays green with the change (`2026-12-25_0228`). CAM-3's first flight (`2026-12-25_0223`) showed a standing camera straying 21.6 m by float rounding over 340 km; its place is held as a double now. The second (`2026-12-25_0258`) showed 7.3 m in the frame where the warp ended; the mod's speed limit is now read from the ship's speed, not from a distance per time. Green with both: CAM-2 (a launch), `2026-12-25_0414`, and CAM-3 (a distant watch: a camera path, the chase camera in a warp, the next copy of a loop, the hand-back), `2026-12-25_0409`.

## ~~LOOP-MATRIX-READS-ANOTHER-LANDING-MODE~~: the matrices of loops and routes are read in a landing mode the game never uses [FILED and FIXED 2026-12-25, test tooling; found by OPM-3 `2026-12-25_0040`]

- The game builds every loop and route with `ParsekSettings.LandingBodyAlignmentMode` (Loose). `LoopFlight` builds with the builder's own default (Tight), so rows of flights that LAND on a body they travel to are read with too little slack for its ground.
- Measured by switching it (`LoopFlight.Mode`): 9 of about 4,700 cases read differently, all with a landing. In the game's mode launch 2 of `duna-station-landing-recorded` waits 92,219 s at Duna's edge (row: 4,460) and launch 3 of `kerbin-ground-duna-station-base` 113,242 s; `minmus-station-mun-base` and `kerbin-station-minmus-base` leave rarely (430 and 363 years apart); `eeloo-ground-slate-landing` reaches Slate 0.35 of its sphere off (row: 0.02); `tal-ground-polta-landing` is better than its row.
- The two Duna faults are FIXED with LOOP-STATIONS-OF-TWO-PLANETS (2026-12-25): in the game's mode the wait at the edge is made for the station and the ground together, and such a flight was never asked whether its way in can be turned to both (`MissionLoopUnitBuilder.HoldForTheStationAlone`). `StationsOfOtherPlanetsTests.DownFromAStation_InTheGamesLandingMode...` reads five such flights in the game's mode.
- The two moon bases and Slate are FIXED too: PR 3711 times the way down from a station of Kerbin to a base on Minmus, and `MoonTour` (LOOP-MOON-TOUR-DRIFTS) times the flights between two moons.
- Fix: `LoopFlight.Mode` takes the game's mode, so every row reads what the player gets. Only the row of `tal-ground-polta-landing` changed with it (LOOP-MOON-OF-A-MOON-LANDING-JUMPS). New made-up flight `minmus-station-kerbin-base`, down from a moon's station to a base on its planet.

## LOOP-MOON-OF-A-MOON-LANDING-JUMPS: a loop from a moon of a moon to a landing on another moon jumps before it comes down [FILED 2026-12-25; loops, low, Outer Planets only]

- `tal-ground-polta-landing` (Tal goes round Wal) leaves Wal up to 0.44 of its sphere off, and jumps up to 1.7 km where its last orbit round Polta ends and the recorded way down begins: the ground of Polta is up to five degrees off there (`TransitedBodyRotationMode.Loose`). It launches every 6.06 million seconds, where the stricter mode left 21 years between two launches.
- No tour covers a start from a moon of a moon (`MoonTour`), so whole periods time it.
- A way out was built and measured, and left out as no other flight of the matrices needs it: pin the launches to what the ship touches and turn the way in to the ground (commit b15c299c80 of PR 3739, `MissionLoopUnitBuilder.WayIn.cs`).

## ~~ROUTE-SHIPS-SENT-TO-A-STATION-THAT-WILL-BE-FULL~~: supply routes send ships to a station that is full or that ships on the way will fill [FILED from the owner's words of 2026-12-24 and FIXED 2026-12-24 (1.0.6); supply routes, medium; computed with the production tick, no flight yet]

- A run was checked only at its first dock, against the room of that moment. Nothing was checked at the launch, so two routes to one station, or a second ship of one route, left for the same room. No cargo was lost: the ship that came to a full station delivered nothing and its depot paid nothing.
- ~~Fix:~~ each launch is checked in the tick's run queue (`RouteOrchestrator.Launches.cs`) against the room less what the ships on the way will put there; a held launch uses up its run at its first dock. At the source, what earlier ships still have to load is kept for them, and reservations are per run. A launch that the search of a flight's launches finds after its time (a big time warp) is checked when it is found. Rules: design doc 6.5 rules 4 and 7.
- Changed for a single route too: its ship stays home when the station is full as it leaves, also when room appears on the way. A station that is filled to the top just before a launch is served by the launch after that one.
- Left for the thread that builds several ships of one route in the air at once: the cycle id `cycle-(completed + skipped)` names two multi-stop runs under way the same, and the span clock gives one dock at a time. The counts here go by cycle already. What the scenes draw goes by the route's newest launch (`RouteLaunchGate`); the held launches are kept each by its own UT.
- The start station is asked at the launch too: with less than the stops have room for, the ship stays home (rules file, "start station empty").
- The ship of a held launch is not drawn in any scene (design 10.4), and the countdown passes over its dock. "Send once" to a full station pauses at the launch instead of days later.
- In the real game: H60's sixth cell `launch-waits-for-room` (two Space Center routes, one live station), green 2026-12-24 (`2026-12-24_1508`, 6 of 6).
- Flown green 2026-12-24 for the rule and its hold: H60, RVR-2, RVR-13, RVR-16, GUI-22. Flights owed. Lanes whose station was full, changed so that a ship leaves: V18T, TP-7, V27M, H59. Same lines expected: RVR-3, RVR-14, RVR-20, RVR-22, RVR-24, IR-6b, LSD-8.

---

## LOOPS-SHIP-AT-EVERY-WINDOW: a flight between planets that is longer than its window skipped windows [FILED 2026-12-24 as planner step 7; loops BUILT the same day, supply routes too; lanes FFL-28, FFL-29 and FFL-30 green 2026-12-25; FFL-50 to FFL-52 (routes) owed]

- Before: a flight longer than the time between two transfer windows left at every 2nd (Dres), 3rd (Jool) or 5th (Eeloo) window, with one ship at a time. Owner, 2026-12-24: one ship for each window, at most 20 of one flight at once, only for trips from one planet to another.
- Loops: BUILT. Every further ship is a loop unit of its own on rows of its own after the committed ones (`MissionLoopUnitBuilder.Ships.cs`, `PlaybackRows`, `docs/dev/plans/plan-ships-at-every-window.md`). A ship whose build disagrees leaves the flight with one ship and a `keeps ONE ship` line. The flight matrix judges the recorded, the second and the last ship of every looped flight.
- Cost, measured on the cloud machine with 18 ships of 12 rows each: about 0.5 ms for a pass of the loop clock over all rows, about 0.4 s for a rebuild of the units (switching the loop on or changing it, a commit). FFL-30 (a made-up flight from Moho to Eeloo, 19 ships of 7 rows) reads the frame times in the game.
- Waits seen in FFL-30 (6.05 s at the switch-on, 4.89 s at a jump), FIXED 2026-12-25: a start from the ground of a slowly turning planet (Moho) asks each launch for 31 hours, about 0.33 s for each ship, and 19 ships overflowed the 512 kept answers, so every build of the units solved them all again. Room for 8,192 now, and a window that cannot have left yet is not worked out. A build after the first takes 0.05 s (`LoopShipsTests.TheMadeUpFlightToEeloo_HasTheMostShipsUnderWay`).
- OPEN, small: the first build of such a loop in a session still takes about 0.33 s for each ship (6 s for the 19 of the made-up flight), and the Missions window's next launch as much again once. Starts from Kerbin do not ask this: 5 ships to Eeloo build in 0.01 s, their first windows in 0.1 s.
- FFL-29's red frame, FIXED 2026-12-25: in the frame a marker is placed the Director has no seed yet, and the faithful map check then measured the low orbit its window had turned by 153 degrees against the recorded one. It now asks the map for the launch's own orbit (`GhostMapPresence.TryGetOwnLegOfTheLaunch`). The picture was right.
- A loop that changed its timing while a run was under way: a further ship on its window's own path could leave up to 23 days before the hand-over and appear in the middle of its flight. FIXED 2026-12-25, it leaves at its next window (`LoopThatRanBefore_NoShipLeavesEarlyOnItsWindowsOwnPath`).
- A real station at the other planet that was moved or is gone: every ship flies to the recorded one, like the recorded ship (`StationsAsFlown`, `TourShipsTests.EveryShipToAMovedStation_FliesToTheRecordedOne`).
- A real station at the other planet that stands a little later or earlier on its orbit (every docking shifts it): each ship on its way finishes its own run, then leaves again at its own window (`MissionLoopUnitBuilder.TryBuildShip`, `FinishesItsRun`, `StationsOfOtherPlanetsTests.AStationThatIsLaterOnItsOrbit_EveryShipOnItsWayFinishesItsRun`). Before 2026-12-25 only the recorded ship did, and the others were gone until its flight was over. A flight merged after such a shift moves the further ships' rows, and the kept runs with them (`LoopUnit.WithRowsMoved`).
- OPEN, one made-up flight (`minmus-station-bop-station`): on the window of its fourth ship no turn is found, so the ship leaves on whole orbits of Minmus while its station stands on the other side of it, and steps 158 km just after the undock. Same cause as that flight's step at Jool's edge (`LOOP-STATIONS-OF-TWO-PLANETS`).
- Left as it is: a flight past several planets keeps one ship, because each of its launches is searched for by itself and has no fixed window.
- Supply routes: BUILT (part 2 of the plan). A route from one planet, or one of its moons, to another sends a ship at every window. Its clock counts the launches of all its ships (`RouteLoopClock`), each launch is checked for room with every ship under way counted, and a ship that stays home is not drawn until its own next launch. "Every N" counts the windows of all ships. "Send once" and a pause after this run send no further ship while one flies. Everything round one planet, two of its moons too, keeps one ship at a time.
- A route that ran with one ship until now finishes the ship under way; the further ones leave from `Route.ShipsFromUT` on (saved key `shipsFromUT`), and no window is paid twice.
- ~~Two older faults of an "Every N" change on a route between planets, fixed with it.~~ Changed between two docks of a run that was not flown, it started a run at the second stop with nothing aboard. Changed while a run was under way, it lost the windows after the change under high warp; they are owed now (`Route.CursorSeedFromUT`).
- The start station elsewhere on its orbit than when a launch was held (a dock, a jump in time), FIXED 2026-12-25 before any release: every launch then moves by up to one of its laps, held launches were found again by their time within a minute, and the ship that stayed home appeared on its way and brought its cargo. A launch within a quarter of a window is the held one now (`MissionLoopUnitBuilder.HeldLaunchTolerance`; `RouteTimelineLaneTests.AShipThatStayedHome_IsNotDrawnAndBringsNothing_WhereverItsStartStationIsByThen`, and the same for a route with one ship).
- A station off its orbit for a moment (over 2 m/s), FIXED 2026-12-25: the loop was timed without the start station meanwhile, its docks came up to 2.6 million s earlier, and a dock still ahead read as passed and its run as lost. The route keeps the clock it had until the station is back (`RouteOrchestrator.KeepsClockInPlace`), also when a flight is committed or "every N loops" changed meanwhile. OPEN, rare: a save loaded while the station is off its orbit has no such clock, so a dock due in the next weeks is still lost, and the window count can shift by one.
- Its runs may be between their stops in any mix: ROUTE-STOPS-FAR-APART-SKIP-WINDOWS, built with it.
- Route lanes FFL-50, FFL-52 and OPM-3 flown 2026-12-25. Owed flights: FFL-51, FFL-52 once more with its new times, and nineteen older loop lanes whose patterns now judge the recorded ship by itself (`docs/dev/autotest-status/2026-12-24-ships-at-every-window.md`).

## ~~ROUTE-STOPS-FAR-APART-SKIP-WINDOWS~~: a supply route between planets with stops far apart left transfer windows out [FILED and BUILT 2026-12-24 with the route part of LOOPS-SHIP-AT-EVERY-WINDOW]

- What happened: such a route flew every window only when all its stops lay within about three quarters of a window; else every 2nd or 3rd one, or it kept one ship. It never was in a release.
- Why: a run had no name of its own but the next number, `CompletedCycles + SkippedCycles`, so docks of two runs in turns would have mixed the two up. The ships were kept apart instead.
- Fix: the route keeps a list of its runs under way (`Route.OpenRuns`, saved as `OPEN_RUN` nodes), each with its launch and its run id (`RouteOrchestrator.OpenRuns.cs`). A window at a later stop belongs to the run in the list with that launch; a launch that was not sent has none and passes. Where the cursors are renumbered (another clock, another interval) every run keeps the stops it still owes.
- Started over (Activate, Send, a lost station found again), the next runs take the ids of the dropped ones (`Route.DroppedRunIds`, saved as `droppedRun`), so what those had loaded is still brought, once.
- Tests: `RouteShipsTests` flies runs mixed between their stops at normal speed and under warp, over a save and a load at any moment, a pause, a changed interval, a full station and a restart, and 60 random mixes of all of them. Lane FFL-52 (owed): three runs between a stop round Kerbin and one at Jool.

---

## ~~TEST-COPIES-WITH-SOUND~~: the modded test copies played sound although their volume is 0 [FILED and FIXED 2026-12-24, branch `silent-copies`; test tooling; owner request]

- Measured on steam-mirror (MRW-11, `2026-12-24_1545`): peaks up to 1.46 of full scale for 18 s after the flight loaded, at `MASTER_VOLUME = 0`. A stock copy measured exactly 0.
- Lonapse marks its sources `ignoreListenerVolume`. Most of the noise came after Lonapse had stopped; RocketSoundEnhancement, which plays through its own mixer, is the likely source (not proven).
- Fix: `run.py` mutes every KSP it starts in Windows' volume mixer until it exits (`harness/tools/audio_mute.py`). The owner's own installs are other programs to Windows and keep their sound.

## LOOPS-FOLLOW-STATIONS: looped missions leave when their stations are where the flight needs them [FILED 2026-12-24, plan-one-launch-planner.md step 2b; mission loops, high; PARTLY BUILT, six lanes green]

- Rules: `docs/dev/route-and-loop-rules.md`, `ground-to-station`, `station-to-station`, `next-station`. One named setting holds all of it, `LaunchSettings.LoopsFollowStations`.
- BUILT, ground to a station: a loop is timed by `MissionLoopUnitBuilder.TimeByStationOverhead` like a route, its launches counted from its own switch-on. LSD-13's loop leaves at 37087.64 (was 44519.10 with two laps added), LSD-1's at 9203.52 (was 86587.75), LSD-2's at 20220.17 (was 65039.35). No loop of a committed fixture adds a lap any more.
- BUILT, Station A to Station B: `MissionLoopUnitBuilder.TimeLoopByBothStations` over `StationLadder.TryBuildLoopSchedule`. A pair that can take more than 20 Kerbin years to line up (`StationLadder.LoopLongestWaitSeconds`) flies the closest launch of the next 20, with Station A in place (`StationLadderInput.LoopTakesClosest`, `StationLineUp.ClosestStep`; owner ruling 2026-12-24 11:15). Refused: `copies-overlap` for an interval the player set shorter than the flight, `more-than-two-stations-to-meet` for a moon on the way (a landing: STATION-GROUND-STATION); the destination alone then times the loop, or nothing does, as before. The pairs of `bdock-redock-transfer-recorded` (up to 1.35 years) and `station-trio-recorded` (1.1 years) are waited for too.
- BUILT, from the ground over A to B: the ground launch's own passes, then the waits of `ReadWayOn`'s kind for B, read turned like a route's (`ReadGroundLegOn`), no circling and no launch refused for B. `kerbin-ground-two-stations` docks at B 52 m off instead of 1,440 km, after up to 6.8 hours docked at A.
- BUILT, the late side: a launch takes a station behind its place only by as much as the ship is on its final approach, like a route (`StationLadderStrict.HalfWidthSeconds`), so the ship is within 200 m of the port when the run says docked. Before, it vanished up to 3.3 km short.
- BUILT, the hand-over: a loop already running when the update arrives, or when a save of 1.0.5 or before is loaded, finishes its run on the old launches and takes the stations' from the next one (`MissionLoopUnitBuilder.HandOver`, `LaunchSettings.FollowsEarlierRules`, the same date as the transfer windows').
- BUILT, on to Station C: `MissionLoopUnitBuilder.ReadWayOn`, the waits of a route's run on (docked at B, laps of the coast to C) without circling. The docked wait is read by `DockedOrbitReader`, which supply routes use too. Stations after C and ways back since then too (ROUTE-LATER-STATIONS-NOT-TIMED). Between undock and dock the ship is drawn on its own; a long docked wait at B shows only the station.
- Chosen 2026-12-24, the owner may change it: an interval nobody set (10 s, Auto 30 s) asks for no copies, so the stations time an untouched loop too. `MissionLoopUnitBuilder.UntouchedIntervalAsksForCopies`.
- BUILT, a loop with Station A's own row left in, which is what the player gets when he loops such a flight without touching its rows: it begins in space, docks with A and flies on. `MissionTrip.FromFirstStation` reads it as a start at A, for loops alone (a route's drawn part begins at its start), so the same schedule times it, and `StationApproachPlanBuilder.TryBuildStart` docks it with the real A and hides what the recording has of A and of the docked pair, also when the drawn part begins docked or right at the undock. The four `station-*-recorded` loops missed by up to 1,400 km; `station-direct` and `station-phasing` now dock at both and stand 34 km beside B at the undock (LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP), `station-stay` 6.9 km beside A after the way back, `station-trio` misses C on some launches (below).
- BUILT 2026-12-24: the docked wait at B (`ReadWayOn`) holds for every pair, also one that never lines up; B alone timed the loop there before, and nothing waited for a third station.
- OPEN, small: `station-trio-recorded` docks with C on its first launches, then misses it by up to 988 km (1,400 km on every launch before). Its three stations stand on almost one orbit, where no whole laps docked at B or on the coast after it bring C, so that leg is flown as recorded.
- BUILT, from a base to a station round the same body: timed by the station's passes like a launch from the pad (`mun-base-mun-station`, 433 km off before).
- BUILT with the two moved-station lines below: a flight that starts at a station and only lands, or goes on to a base, leaves in step with that station (`mun-station-landing` 493 km, `kerbin-station-landing` 1,500 km, `mun-station-mun-base` 291 km off before). The pair it undocks from is no live vessel (its name was the ship's), so nothing timed the loop; its recorded orbit does now, which is the station's own. Not covered: a station moved along its orbit since is left where the recording had it.
- OPEN: with a moon or a landing after the first station (`kerbin-ground-station-mun-station` and the same on to a base) the flight needs more than two things in place, nothing times it, and it misses the first station by up to 1,480 km. A supply route of the same flight leaves on that station's passes. Proposed: the same for loops, with the moon left to plan step 5.3.
- BUILT 2026-12-24, owner ruling: a loop never waits or stops because of the real station. `Missions/StationsAsFlown.cs` is the one place a loop's build asks for its stations. In place (`StationOrbitMatch` Match) the real one times the loop and is docked with; moved, gone or unreadable, the station's recorded orbit times it and it is drawn with recorded ghosts alone. The launches of the pad, two-station and three-station fixtures are the same to 0.1 s before and after the move (`StationsAsFlownTests`). Removed: the stop of LOOPED-DOCK-LIVE-STATION step 6, its two screen messages and its hover reason. Supply routes hold as before. Text: `design-mission-phasing-alignment.md` 5.8.
- BUILT, the ship a lander comes back to round another body: it came along in the same flight, so when the real one is gone nothing waits for it and the landing keeps its aimed way in (`StationsAsFlown.CameAlong`).
- BUILT, a move that does change the launches (the station stood out of step with the recording and then left its orbit): the run under way is finished on the clock it was started with (`MissionLoopUnitBuilder.FinishesItsRun`, `StationLaunchCommitment.LoopRun`). Known limit, small now: a load in the middle of exactly such a run forgets it, and the ship moves once to the new clock. The same without a finishing run, seen in the game on LSD-25's first flight (2026-12-25_0117): the station had been moved 1,868 s along its orbit with the looped ship on its way. The session kept the launch (UT 1062057.70); the load into the Tracking Station cleared `StationLaunchCommitment` and planned it for the station's new place, 2,043 s earlier (1060014.47), so a ship 2.5 min before its end was already there. OPEN, small: keep the launch in the air over a load (as a route does by its chain's base), or accept the one move.
- Cost: the first question to an old pad loop takes 3 to 4 ms whatever its age (it was 25 ms after 10 Kerbin years): its launches are kept in stretches of 256 spacings instead of 4,096, and only the stretches that touch the question are worked out. The Missions window builds its loops again only when `MissionLoopUnitBuilder.BuildSignature` moves, as the scenes do (the same lines as PR 3628) (0.05 to 0.3 ms a frame); it built them every frame.
- BUILT 2026-12-24, the last coast before a dock ends where and when its station is, for loops and routes (`StationApproachCoast`, plan 4.3 item 7). Before, a launch that fits its station within seconds let the ship slide the rest, or run out of time: 52 to 236 m short of the port when the run said docked, up to 15 km beside a stretched orbit (LSD-2). Each launch aims the coast before the approach (an earlier one too when the last is too short, at most four) at the station's place at that second; what was flown between the coast and the dock moves along with the station. At most 100 m/s for all of it, never lower than the recorded coast or the air, and only from the last parting of the ship on; otherwise the approach takes up the rest as before (log `coast to the station: ...`). Of the 17 flights of the situation tables it touches, 13 dock with no miss and 1 keeps 50 m, the recording's own offset.
- OPEN, small: a second or third dock of a launch with laps added on the way is not aimed (`kerbin-ground-two-stations` 52 m, 5.4 s early; `kerbin-station-long-stay` 143 m, 10 s early).
- Flown green 2026-12-24: LSD-1, LSD-2, LSD-3, LSD-9, LSD-13 and the new LSD-23. On to a third station has no lane: the stations of `station-trio-recorded` line up too rarely.

---

## LOOP-STATIONS-OF-TWO-PLANETS: looped missions and supply routes between planets leave and meet the real stations [FILED and BUILT 2026-12-24, plan-one-launch-planner.md step 5, item 2 of 4.3; mission loops and supply routes, high; PARTLY BUILT, FFL-34 to FFL-38 green 2026-12-25]

- What the player saw: a looped ship from a station round Kerbin to one round Duna left from an empty place, waited at Duna's edge and docked with a station up to 1,007 km away.
- Now: it leaves the real station less than one lap from the window, and arrives up to one lap of the other station later, its whole way in turned to where that one is (`docs/parsek-missions-design.md` 7.5, "A station at either end"; `Reaim/LaunchStation.cs`, `Reaim/StationLap.cs`, `Reaim/OrbitArrivalTurn.StationArrival.cs`, `Missions/StationApproachGuide.cs`). Also from a station round the Mun or Minmus.
- Still at the edge of the other planet, or not timed:
  - a station there on an orbit more than about 2.5% stretched (`station-off-the-turn`), and one tilted by more than about 2 degrees when the flight also lands there: the landing place turns about the pole, the station does not. Such a flight keeps its older timing: the landing in its place, and either a jump at the edge or a dock beside the station;
  - a start at a station on an orbit more than about 2.5% stretched: it leaves on whole laps, and more than half of the launches jump by the whole space of the launch planet at its edge. The same for some launches from a station tilted by more than about 60 degrees that the ship turned hard away from;
  - a third station at the other planet (the second one is met: LOOP-TWO-STATIONS-THERE), and a station on a tilted or stretched orbit round the moon the flight starts at;
  - a flight that comes up from the ground to a station first (built 2026-12-24: it launches when the station passes over its site and waits docked for the window) and docks twice before it leaves the planet, comes down there again, has its way up and way on in one recording, or goes to a station that passes too rarely over its site to wait for before the next window: the log says which, and it keeps its older timing.
- FFL-34 flew green on its first flight, `2026-12-25_0210`. IR-16 is green on its new dock times, `2026-12-25_0233`. FFL-35 is green, `2026-12-25_0251`. FFL-36 is green, `2026-12-25_0400`, after a first flight that was red at the dock (LOOP-LAST-KILOMETRE-AFTER-AIR-BRAKING). FFL-38 is green on its first flight, `2026-12-25_0511`, and FFL-37 on its second, `2026-12-25_0519`. Owed: a new flight of IR-18.

---

## ~~LOOP-MOVED-FIRST-STATION-NOT-DRAWN: a loop between planets that starts at a station the player has moved since does not show the recorded station at the start~~ [FILED 2026-12-25 from the rule tests, with LOOP-STATIONS-OF-TWO-PLANETS; mission loops, small; FIXED 2026-12-25]

- The launches and the ship were right, but the recorded station's own pieces stayed hidden as if the real one stood there, so the ship left an empty place.
- Cause: `ApproachesBetweenPlanets` built the start station's plan as if every one is in its place. Fix: it takes what the launch's station was read as (`LaunchStation.AsRecorded`).

---

## ~~LOOP-LAST-KILOMETRE-AFTER-AIR-BRAKING: a looped ship that brakes in the air of another planet and then docks there passes 1.1 km beside the station~~ [FILED 2026-12-25 from FFL-36's first flight `2026-12-25_0259`, with LOOP-STATIONS-OF-TWO-PLANETS; mission loops and supply routes, medium; FIXED 2026-12-25]

- The timing was right and both edges clean, but the last stretch did not take the ship onto the live station (`dock reached ... ghostToStation=1096.65m recorded=n/a`); up to 6.3 km on later launches, and a ship that stays docked drifted off by hundreds of km.
- Cause: the pass through the air splits the recording, and a later piece of a landing hands out every stretch recorded beside a vessel as one over the ground (`OrbitArrivalTurn.ReadRelativeOverTheGround`), the one beside the real station too, so the approach found nothing recorded against it.
- Fix: such a piece keeps the stretches beside the station the arrival is timed to while that one stands in its place (`ReaimMissionPlan.IsBesideTheArrivalStation`). One that was moved or is gone is met as recorded, over the ground as before.
- The rule tables did not see it, because `ReplayProbe` read the recording's own sections; it now reads those of the piece the engine draws.
- FFL-36 is green with it, `2026-12-25_0400`: each dock at 0.00 m. Its landing is now watched from the pad (a far watch hands back to a vessel within 200 km of the ship).

---

## LOOP-MAP-MARKER-OFF-A-GUIDED-WAY-IN: near a station of another planet that the recording did not see, the map shows the looped ship up to 12 km from where it is drawn [FILED 2026-12-25 from `MarkerMatrixTests` with LOOP-STATIONS-OF-TWO-PLANETS; map view and Tracking Station, low; OPEN]

- Only for the last quarter of a lap before the dock (about 15 minutes at Duna), and only when the recording holds no station beside the ship. In flight the ship is led onto the real station (`StationApproachGuide`); the map's line, icon and marker stay on the ship's own turned orbit and end at the dock.
- `BesideStationPaths` moves recorded samples, but most of such a way in is a coast, which the map draws as an orbit. Moving the few samples between the coasts alone would make the marker step 10 km there and back, so nothing is moved.
- Fix: a coast on a guided way in is drawn from samples made for it, placed along the live station's orbit as the flight scene places the ship.

---

## LOOP-TILTED-STATION-THEN-GROUND: a looped flight that docks at another planet's tilted or stretched station and then lands there is not timed to the station [FILED 2026-12-24 with LOOP-STATIONS-OF-TWO-PLANETS; mission loops and supply routes, medium; OPEN]

- The station has to be tilted by more than about 2 degrees, or its orbit stretched by more than about 2.5%. The landing place goes round the planet's pole and the station round its own orbit's normal, so no one turn of the way in puts both in place (`MissionLoopUnitBuilder.LeavesNoTurnToTheGround`). The flight keeps the timing it had before stations were met: it lands on its place, and docks beside the real station or jumps at the planet's edge.
- A station that goes round nearly in step with the ground (the first turn takes more than 4 laps) is refused the same way.
- Fix idea: a way in turned to the station, then a wait in the station's orbit until the landing place has come round, as after a dock at the launch planet (`Reaim/ClimbToStation.cs`).

---

## ~~LOOP-STATION-THEN-ITS-MOON: a looped flight to a station of another planet that goes on to a moon there is not timed to the station~~ [FILED 2026-12-24 with LOOP-STATIONS-OF-TWO-PLANETS; mission loops and supply routes, medium; BUILT 2026-12-24, lane FFL-39 green 2026-12-25]

- Fix: it meets the station as every other flight does, then stays docked until the moon stands where the turned way to it leads (`OrbitWaitArrivalAim.TryReadDocked`, `GhostPlaybackLogic.SecondWait.cs`; `docs/parsek-missions-design.md` 7.5 "From the station on to a moon there"). Measured on ten made-up flights, 12 launches each (`StationThenItsMoonTests`): the dock, the way into the moon's space and the landing fit within 3 m.
- On a station orbit stretched by 0.1 to 1.5% the ship is 5 to 35 km off the real station just after the undock, however long it waited (LOOP-LEAVES-A-STRETCHED-STATION-ACROSS); round, it is beside it. The docked pair goes round at the pace of the real station (`LowOrbitWait.ReadShare`), not of the circle through its place.
- Left with the earlier timing, with one log line: a station tilted by more than 2 degrees or stretched by more than 2%, one that goes round too slowly, two moons, a moon passed before the dock, the ground of a moon that turns by itself (Gilly), a flight that also goes through the planet's air or lands there.
- A supply route holds while that station is moved or gone, and the run under way keeps its times: without the recorded station in its place the clock lost the docked wait at once and the moon's cargo was handed over up to a lap of the moon early (`RouteStationAwayTests`).
- A second dock at the station on the way back from the moon comes within 7 km by itself, because the two stand to each other as recorded from the undock on; the last stretch is ROUTE-LATER-STATIONS-NOT-TIMED.
- A station round the planet and one round its moon in the same flight (Duna, then Ike; `ike-station-recorded`): BUILT 2026-12-25, lane LP-17 re-timed, flight owed. The first one was missed by up to 1,120 km. The docked wait now ends when the moon is in reach and the station round it is in its place too, at most 20 laps of the moon (`MeetsBothStations`, `LandingTurnHold.PlaceAtMoon`). Both docks fit within 5 m over 12 launches each of six made-up flights and on the recorded one, loop and route (`StationThenItsMoonsStationTests`); the recorded flight waits 2 hours to 13 days. Example 73 of the simulator, in its Today's game too.
- Left: that flight with a landing on the moon as well, or with a third station; the station round the moon alone is timed then, or the first one and the moon.

---

## ~~LOOP-TWO-STATIONS-THERE: a looped flight that docks with two stations round another planet misses the second~~ [FILED and BUILT 2026-12-25; mission loops and supply routes, medium; lane FFL-42 green 2026-12-25]

- What the player saw: every launch docked with the real first station and then, 1,020 to 1,100 km from the second one, with nothing (`duna-two-stations-recorded`).
- Fix: the ship stays docked at the first station until the second one stands where the flown way on leads, the same second wait as for a moon (`Missions/NextStationAim.cs`, `Reaim/StationMetNext.cs`, `OrbitWaitArrivalAim.TryReadDocked`; `docs/parsek-missions-design.md` 7.5 "From the station on to a second station there"). Both docks fit within 3 m on nine made-up flights, 12 launches each (`TwoStationsThereTests`), and on the recorded one. Example 72 of the simulator, in its Today's game too.
- Two stations that go round nearly together come by each other seldom: at the recorded pair (340 m apart in height, both a little stretched) a launch waits docked for 23 to 68 days.
- Left with the first station alone, with one log line: a second station tilted by more than about 2 degrees or stretched by more than about 2.5%, a first one tilted by more than 2 degrees or stretched by more than 2%, two on one orbit (or a wait too long for the next launch), a flight that comes back to the first one after the second, or that also comes down to the planet's ground. A third station is flown to as recorded.
- A supply route holds while either station is moved or gone, and the run under way keeps its times (`RouteStationAwayTests`); a loop goes on with a ghost of it.

---

## LOOP-PROBE-LEFT-AT-KERBIN-STOPS-THE-TURNS: a looped flight to another planet that lets a probe go in its parking orbit jumps at the edge of Kerbin's space, and at the target's [FILED 2026-12-24 from `StationThenItsMoonTests`; computed on a made-up flight, not looked at in the game; mission loops and supply routes, medium; OPEN]

- What the player sees: every launch leaves Kerbin the recorded way and jumps by the size of Kerbin's sphere at its edge; without the probe the way out is turned and fits.
- Cause: the undock of the flight's own probe reads as one from a station (`OrbitDepartureTurn`, log `departure turn not eligible reason=launch-station at=Undock@...`), and a probe recorded past the arrival as another ship at the target (`orbit-arrival turn not eligible reason=member-at-target`; the turns of a landing and of a dock with a station do not have this).
- Proposed: an undock counts as a station only when one side of it is not of this flight; the probe goes on round Kerbin untouched, as one left behind does where laps are left out.

---

## LOOP-LEAVES-A-STRETCHED-STATION-ACROSS: a looped ship that undocks from a slightly stretched station drifts 25 to 38 km across to its own path [FILED 2026-12-24 with LOOP-STATIONS-OF-TWO-PLANETS from its unit tests; computed, not looked at in the game; mission loops, low; OPEN]

- The same at the station the flight starts from or goes up to: 27 to 34 km across about 10 s after the undock, from one stretched by 1 to 2% or tilted by 1 degree.
- On an orbit 2% stretched the station stands lower or higher than the turned recording has it. The approach takes that up before the dock; after the undock `StationLeaveBlend` spreads it over the recorded stretch beside the station, which is short. Same cure as LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP.

---

## LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP: a looped ship that undocks from the second station of its flight steps 8 to 50 km onto its own path [FILED 2026-12-24 from the situation tests; computed, not looked at in the game; mission loops, low; OPEN]

- What the player sees: docked, the ship is at the real Station B. At the undock it stands beside it by as much as the launch missed the line-up, 8.6 to 34.4 km on `station-direct-recorded` and `station-phasing-recorded`.
- Cause: the launch has Station A exactly in place and B within a tolerance of seconds. `StationLeaveBlend` takes the ship from the live station to its own path over the stretch recorded beside it. These two recordings have no such stretch at B (time warp from the undock on), and on `kerbin-ground-two-stations` the station is 50.05 km from its place on one launch, past `StationLeaveBlend.MaxGapMeters` (50 km).
- Proposed: for a stretch with no samples beside the station, let the ship leave on the station's own phase and take the error out over the next lap, as the approach does in the other direction. A supply route's run ends at its last dock and never shows it; at a stop before that one the wait has brought the next station into place, not this one.
- Round a moon the step is smaller: 1.4 km at a station round the Mun, 1.0 km round Minmus. Rows: `LeavesB` in `SituationMatrixTests` and `ForgedMatrixTests`.
- Measured 2026-12-24: from a stretched second station a loop steps about 10 s after the undock too, by 54 km round Eve (eccentricity 0.01) and 131 km round Kerbin (0.03).

---
## ~~MAP-LINE-FLASH-AT-A-DOCK~~: a replayed ship's whole orbit flashes on the map for 3 to 4 frames as it docks [FILED and FIXED 2026-12-24 (1.0.6), PR 3718; map view and Tracking Station, low; found by LP-17 `2026-12-24_2245`, gone in its flight `2026-12-24_2326`]

- What happened: the piece of a flight from a dock (or an undock) on starts at the branch point, and its first sample follows 0.02 to 0.06 s later. In that gap `ChainSampler` answered "gap", the Director had no earlier decision to hold, and the line patch fell to its `terminal-visible` branch: the full orbit the piece ends on. At 1x that is 3 to 4 frames, then the flown path took over. The `line-blink` check was right.
- Not new with PR 3718, and not only with the map closed: any replayed dock at 1x does it. LP-17 is the first lane that watches one from a far watch at 1x.
- Fix: before its first phase, when that is a traced one at most 0.5 s ahead, a piece is already on it (`ChainSampler.TrySampleTracedLeadIn`). A piece that starts on an orbit keeps the old answer: its orbit has no bounds at that instant, so claiming it would turn the line off instead.
- Tests: `ChainSamplerTests.PhaseChain_JustBeforeItsFirstPhase_IsOnItOnlyWhenTraced`, `FarMoonStationTests.TheDockedShip_IsOnItsFlownPathFromItsFirstInstant` (LP-17's own recording).

---
## ~~IVA-VIEW-IN-WATCH~~: V shows the cabin (IVA) of the watched ship [BUILT and FLOWN 2026-12-24 (1.0.6), PR 3681; watch and rewatch, owner request; IVA-1 green `2026-12-24_1345`]

Owner, 2026-12-24: "investigate if there is any way to add support for IVA view", then "build IVA view in parallel now". Built: after the hull cameras, V shows each crewed cabin from its first seat (`design-far-watch.md` 7.9). Stock's own IVA always shows the active vessel, so Parsek copies the part's interior prefab without its scripts (`GhostCabin`), seats the snapshot's crew, drives the instruments from the recording (`GhostCabinInstrument`) and draws it with a camera of its own over the flight picture (`WatchCabinView`). The owner accepted the limits the same day: no fuel gauges or warning lights, a mod's cockpit screens stay blank, the other crew sit still. (A kerbal who changed parts showed in the old one until CREW-SEATS-IN-CABIN-VIEW.) `GhostCabinRulesTests` cover the list, the speed switch and the gauges; the in-game category `CabinView` holds the cabin against stock's own IVA.

## ~~CREW-SEATS-IN-CABIN-VIEW~~: the cabin view shows each kerbal in the seat they had, and their moves inside the ship [BUILT and FLOWN 2026-12-24 (1.0.6), PR 3689; recorder and watch, owner request; IVA-2 green `2026-12-24_1459`]

Owner, 2026-12-24: "should we record kerbal transfers on the ship so that kerbal positions in seats are accurate?", then the ruling: an internal change like pumped fuel that must not push the recording's end, kept in "an alternative recording system for kerbal transfers, which is only used for their positions for IVA and does not affect anything else; should be a small system". Built: `Recording.CrewSeatings` (`CREW_SEATS` node), written by `CrewSeatingTracker` and read by the cabin view alone; design `parsek-flight-recorder-design.md` 4.15 and `design-far-watch.md` 7.9. `CrewSeatingTests` cover it, with a gate on the files that may name the list. `IVA-2-kerbal-changes-cabin` flies two moves, an idle visit with a third, and the rewatch from both cabins.

## ~~STEAM-MIRROR-WROTE-INTO-STEAM~~: every test flight on the steam-mirror copy rewrote two files in the owner's Steam install [FILED and FIXED 2026-12-24, branch `steam-mirror-apart`; test tooling; owner's rule: nothing writes to the Steam install, the same content counts too]

- Seen: `Squad\squadcorefx.ksp` and `Squad\KSPedia\squadcorefx.ksp` in the Steam install carried the time of the boot of MRW-11 (`2026-12-24_0830`), content unchanged. KSP rewrites both at every start, and the copy's Squad and SquadExpansion were junctions into Steam. 47 runs flew there since 2026-12-03.
- Also shared: 2669 hard links, among them 1.4 GB under PluginData folders and 24 part pictures under `Parts\@thumbs`, which the editor saves again. No sign that a flight changed one.
- Fix: the two stock folders come from the dev install, as on every other copy, and every other file is a real copy; nothing is linked to Steam any more. For every copy, provisioning refuses a junction that leads out of the harness's own folder before it writes anything, VERIFY fails on any junction or hard link that does, and `run.py` refuses to fly such a copy (`lib/outsidelinks.py`, `design-autotest-stack-setup.md` "No copy leads out of the umbrella").
- The dev install shared 804 mod files with Steam through hard links as well (ReStock, Waterfall and five more, most likely made by CKAN). They were replaced by its own copies on 2026-12-24; the Steam files kept their size, date and checksum.

## ~~FIRESPITTER-WINGS~~: Firespitter's wing flaps and slats, air brake and tilting engines stand still on replays [FILED and FIXED 2026-12-24 (1.0.6) on the owner's words ("do it so we offer full support"); mods, ghosts, medium; PP-70 and PP-71 green 2026-12-25]

Four parts Firespitter moves by code, with no animation clip: the F-86 wing (`FSwing`: flap and slat), the air brake (`FSairBrake`) and two tilting engines (`FSVTOLrotator`, also on B9 Aerospace's VS1 and VA1). Built: a new family `ModPartStateFamily.Pose` in `ModPartModuleTable`, one event per new target (`PartEventType.ModulePoseSet = 52`), the run there computed on the ghost (`GhostModPose`), both recorders, snapshots, seeds and hand-overs. The slat, which the wing works by speed, counts as no player action. The part parity sweep has a family for it (`module-pose`, `design-part-ghost-parity.md` D.13). Behaviour of the modules and known gaps: `mod-compatibility-notes.md`, the part packs section.

Flown 2026-12-25: PP-70 (17 of 18 cases pass) and PP-71 (8 of 8), the pictures of every pose looked at, real part and replay match. The eighteenth case is no finding: the bomber wing extender has a `ModuleControlSurface` and no surface on its model, so nothing moves on the real part either and the sweep waits in vain. PP-30 and PP-31 fly again on this build as a regression check.

## B9-SXT-VEN-PARTS: support B9 Aerospace, SXT Continued and Ven's Stock Revamp [FILED 2026-12-24 on the owner's go ("start work on these"); mods, ghosts, medium; PP-58 to PP-61 flown 2026-12-25, their findings fixed; PP-59, PP-60 and PP-61 green, repeat of PP-58 owed]

Install profile `modded-b9aero` (B9 Aerospace 6.6.0 with HX and Legacy, SXT Continued 0.3.31.1, Ven's Stock Revamp 1.16.1). Read from the configs and the decompiled plugins on 2026-12-24, not yet seen in game. Most parts use stock modules, B9PartSwitch and the Firespitter modules `ModPartModuleTable` already knows. Built from that reading (`docs/dev/mod-compatibility-notes.md`, "B9 Aerospace, SXT Continued and Ven's Stock Revamp"):

- B9's engine plumes: the SmokeScreen effect node `MODEL_MULTI_SHURIKEN_PERSIST` (`GhostSmokeScreenPlume`, `GhostSmokeScreenEmitter`), read nowhere before.
- B9AnimationModules: the F119 nozzle, the heat glow of three jets and an HX engine, the plugs and doors of four intakes (`GhostB9ClipDrive`).
- `FXModuleConstrainPosition` (stock, unread before): the F119's nozzle plates, the S3 cockpit's visor, the wheel of Ven's rover.
- `SXTRotatingMk2Ring`: an `FSanimateGeneric` with a looping clip, which replayed as one turn.
- In-game cells `B9AeroParts` (4) at the end of PP-59.

PP-60 (`2026-12-25_0317`, 222 cases: 169 pass, 15 warn, 28 fail, 10 error; the picture of every warn and fail was read). Fixed from it, seen right in the repeat (`2026-12-25_0450`, PASS, 188 pass, 13 warn, 11 fail, 10 error, every picture read):

- A nozzle glowed orange on the ghost where the real one stays dark (Ven's Twitch `smallRadialEngine`, SXT's Commodore and Vernier 885): their `ModuleAnimateHeat` clip targets nothing the model has, and the ghost fell back to generic heat colours. It now shows the clip's own colours or nothing.
- Eight lamps shone on the ghost and not on the real part (Ven's four lamps, SXT's truck cabins): the models hold a light of range or intensity 0, which the ghost raised. The lane's own lamp control took such a lamp as its subject and made the run INVALID; it now takes one that reaches something.
- The thrusters of SXT's MEM and X-405 drew no puffs: they are a plain `ModuleRCS`, which stock gives its own prefab and no EFFECTS node.
- The flame of Ven's bare LV-T15 stood 0.69 m too low: the ghost read `localOffset`, a key stock ignores on that node.
- B9's flames of short-lived particles were up to a quarter thinner in space: SmokeScreen emits after Unity's particle step there, the ghost before it.

Known limits from the same pictures, left as they are:

- A thruster fired at under a fifth of its power (Ven's `heavyRCS`, SXT's `rcsBoonExt`) shows a faint puff on the ghost where the real one shows next to none.
- At low throttle a flame is a few large particles, so two pictures of it never match exactly (nine burn-low warnings, the same look on both sides).
- The lens of Ven's docking port lamps stays dark on the real part while the light shines, and lights on the ghost (cause under PP-59).
- Ven's bare aerospike glows orange at two spots of its top rim, which the ghost lacks (the fails of its two burns); a tank above it hides them.

The sweep's, not the ghost's: the six docking port lamps read different brightness on the plate because their light takes about three seconds to come up (0.3 a second) and the sweep takes the picture on the way (real at 0.48 to 0.81, ghost at 0.36 to 0.70, the ghost that starts lit at 1). The eight lamps without light read `plate-not-lit` on both sides, which is right.

PP-59 (`2026-12-25_0347`: 237 states, 221 pass, 4 warn, 11 fail, 1 error; 117 motions, 104 pass, 7 fail, 6 error; the picture of every warn and fail was read). Fixed from it, seen right in the repeat:

- Ven's toroidal aerospike stood without its shroud: its rule switches off the stock model's `Fairing`, and the ghost matched names without their case, so Ven's own `fairing` went too. Stock compares exactly.
- `SXTRotatingMk2Ring` made one turn and stopped: a clip that ends where it began had since become a deploy of its own, which took the ring from the loop.
- SXT's folding wing folded up on the ghost when its flap went down: the recorder writes no event for an animation beside a control surface, and the ghost gave the flap's event to the fold.
- The lane was INVALID by two controls. Ven's gives the tanks and pods a skin with another model, so `ctl-wrong-skin` now takes two skins that show the same objects; Ven's Communotron 16 is too thin for the pixel test, so `ctl-motion-real-vs-real` takes the first candidate with a stock model.

Known limits from PP-59's pictures, left as they are:

- The doors of Ven's shielded and inline docking ports (`dockingPort1`, `dockingPortLateral`) stand closed on the ghost and open on the real part until the player first uses them: the model is built open, and the bumper clip Ven's adds stops the clip that would close it. The same clip keeps the lens of its docking port lamps dark on the real part while the light shines; the ghost lights both.
- The deflectors of B9's stack separator (`B9.Structure.StackSeparator.MSR`) open without the small lights under them: a stock animation that moves and colours a part replays its movement only.
- The head of Ven's orbital scanner turns all the time; the ghost's stands at another angle of the turn.
- The fold of SXT's folding wing is not recorded, only its flap.
- Four landing legs differ by the give of their foot, which depends on the load.
- Ven's bare aerospike shows faint orange lines on its rim that the ghost lacks.

Not Parsek's, or not a fault: `SXTSolarPanelHex` is a fixed panel, `MEMDescentMod` names a fairing its model lacks, and the timings of `SXTmk2cargoadapter` and the airlock's shade are the sweep's (a bay spawned closed at clip time 1 opens in one frame; a quarter-second clip gives two pictures). The ten control surface timings are the sweep's too: the test craft held the surface level with the centre of mass, where stock's deploy side flips each frame (deflection 0, -1.5, -4, -1.5, 1, .. 10). PR 3699 fixed that in the sweep.

PP-58 (`2026-12-25_0406`: 1,179 parts and skins, 1,165 pass, 8 warn, 6 fail; INVALID by the same `ctl-wrong-skin`; the picture of every warn and fail was read). Nothing to fix. Known limits, left as they are:

- Animations that play by themselves, with no module behind them, stand still on the ghost: the rings inside B9's HX1 generator (`B9.Structure.HX1.G`) and the fan of SXT's two inline intakes.
- Until SXT's ring is first switched on, the live one creeps backwards (a turn in about 8 minutes) with its windows lit; the ghost's stands still and dark.
- Ven's two docking ports with doors, as in PP-59.
- The seven warnings on Ven's landing legs and on wheels are the give of the suspension, which depends on the load, and the eighth (SXT's Mk3 cargo ramp, 119 px) is a line of light on an edge.

PP-61 (`2026-12-25_0526`, PASS; 56 engine cases: 13 pass, 2 warn, 37 fail, 4 error; parachutes: 10 warn, 2 error, motion 10 pass, 2 error; every picture was read). Nothing to fix on the replayed ship: SXT's propellers spin up into their disc, B9's and SXT's jets, their glow and Ven's canopies match. Fixed in the sweep and its judge:

- 24 cases of the propellers and SXT's Lancer failed as "state not modelled": they have no flame or smoke, so the ghost has no exhaust info (`no-exhaust:<route>`, `design-part-ghost-parity.md` D.6).
- The fans of B9's medium jet pod and SXT's lift fan and the propellers of SXT's NK-12M stood at another angle of their turn (`SPIN_TRANSFORMS`).
- Ven's parachute docking port (`ParaDockingPort`) never counted as open: the sweep waited for the port's bumper clip, which is held at speed 0. It now waits for what moves; not flown yet.

With the new rules the same pictures read 40 pass, 5 warn, 7 fail, 4 error. Known limits and causes of what is left:

- B9's SABRE M at full power: a longer smoke trail on the ghost. SmokeScreen allows 1,000 particles over all craft and the four SABREs of the wave stood at that cap (1,041 on the real ones, 1,667 on the ghosts); alone, one SABRE at full stays under it. A real craft over the cap has thinner smoke than its replay.
- F119 and turbojet without afterburner: a grey puff flickers at the real nozzle (about one particle of zero life at a time) and not on the ghost, which skips particles without life.
- Ven's `size0PulseJet`: the smoke of a craft held still drifts away on the ghost (owner ruling 2026-11-24, `WorldSpaceEmitterFloorSpeed`).
- B9's small jet pod: its fan at another angle; its meshes have no name, so the judge cannot excuse the angle.
- F119 with afterburner: a slightly different glow inside the nozzle (about 400 px).

Not measured: SXT's mini jet (`ModuleEngines.ThrustUpdate` throws on the real part in this install, so it does not run there) its nuclear ramjet (it does not light on a craft held still), and its electric fan `SXTeFan`, which needs air but is planned for the orbit lane, where it never lights.

Open:

- The repeat of PP-58, and PP-61 once more for the parachute docking port. PP-14 (`2026-12-25_0502`, 89 pass, 1 warn) read INVALID(parity-instrument) on the known SP-10C frame (PARTPARITY-P7-MATCHED-RENDER-TOLERANCE) and flies once more. PP-59's repeat (`2026-12-25_0431`) is green: the shroud, the ring and the wing are right, what is left is on the lists above. The stock gear `SmallGearBay` carries `FXModuleConstrainPosition` as well; PP-3 and PP-14 show it right.
- `FSVTOLrotator`: the holder of B9's VS1 and VA1 engines, which the player tilts. Built with Firespitter's own wings, not here.
- `SXTAlouetteI` has four solar panel modules. Those with a clip of their own are recorded since SECOND-DEPLOYABLE-NOT-RECORDED; not checked on this part.

Not installed, so not looked at: the landing gear of B9 Legacy, which exists only beside KSPWheel, and the unofficial B9 6.6.1 for KSP 1.12 (not on CKAN).

## KER-SWITCH-TO-TARGET-SKIPS-GATES: Kerbal Engineer's "Switch to Target" button skips Parsek's switch rules [FILED 2026-12-24 from reading the source of Kerbal Engineer Redux 1.1.9.5 (jrbudda/KerbalEngineer 54b8b73) after the owner's question; not tried in game; mod support, low]

- What it does: the mod's Target Selector readout has a "Switch to Target" button (`TargetSelector.DrawTarget` -> `FlightEngineerCore.SwitchToVessel`), and the next `Update` calls `FlightGlobals.SetActiveVessel(vessel)`. Parsek's rules sit at the stock controls, not in `SetActiveVessel` (`ReFlySwitchGate`), so this path meets none of `MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch`: during a Re-Fly it can leave the re-flown vessel, and with a recording running the merge / discard step before the switch does not run and no switch intent is armed.
- What already holds: a target that is a replay opens the watch (`GhostVesselSwitchPatch`), and in a far watch the switch waits for the ship and then takes the normal rules (`CameraDroneSwitchTokenPatch`).
- Fix: a Prefix on `KerbalEngineer.Flight.FlightEngineerCore.SwitchToVessel(Vessel, ITargetable)`, found by name like the HullcamVDS patches (absent mod = no patch), that asks `PrepareOwnedVesselSwitch` with its own path name. Decide whether the mod's own hand-over of the target (the old ship becomes the target) is kept.
- The rest of the mod was read and nothing else conflicts: no Harmony patches, nothing written to the save, and it only reads the active vessel, the target and the vessel list. In a far watch or a rewatch the active vessel is Parsek's camera, so its readouts show the camera's numbers, or hide in a career whose access comes from an Engineer or an Engineer part.

## ~~MOD-PART-GLOW-THROW-AND-CLIP-SLOTS~~: a mod part module that throws could cost position samples, and two modules on one part shared clip slots [FILED and FIXED 2026-12-24 (1.0.6) from the mod support review; recorder, low, no case known; unit tests only]

- `ModPartModulePoll.TryReadGlow` read the mod's `IScalarModule.GetScalar` without a catch. The part poll runs before the trajectory sample in `FlightRecorder.OnPhysicsFrame`, so a radiator that threw would have cost that frame's position. Fix: caught, one rate-limited WARN, the glow keeps its last state.
- A `ModuleClipPlayed` event carries the part and the clip slot, not the module. The recorder wrote the clips of every deploy module on a part and the ghost builds only the first one's, so a second module's clip could play as the first one's, and two held levels in one slot overwrote each other at every poll. Fix: only the part's first deploy module that has clips records them (`ClipHolder`, which the ghost builder asks too), with one log line for the other.
- `AModulesClipSlots_StartAsTheyWereSaved` pins the saved clip slots of every row on main.

## MOD-UPDATE-CHECK-AT-START: after a mod update Parsek can silently stop recording or showing something of that mod [FILED 2026-12-24 from the mod support review, by code read; mod support, medium; starts after the part mod threads of 2026-12-24 have merged; OPEN]

Only a missing state field of a `ModPartModuleTable` row warns. A missing spin, broken, veto, presence or held-level member is dropped with no line (`ModPartModulePoll.BuildEntry`), a renamed module is never matched, renamed TweakScale keys read as an unscaled part, and a changed type or size of SCANsat's `Coverage` is skipped while the log says its maps are kept. "ResearchBodies not loaded" and the Contract Configurator line are also written when the mod is there and only its type was renamed.

Fix: one check at startup per supported mod that finds its assembly and logs one WARN naming what is gone, optional row members included. It replaces the seven hand-written loaded-assembly scans (`FarWatchTerrainReset`, `StageRecoveryCompat`, `WaterfallCompat`, `GhostVisualBuilder.WaterfallLightFx`, `ScanSatProgress`, `GhostAeroFxRenderer`, `FlightRecorder.StartRecording`), which do not match names alike: KSP overwrites `LoadedAssembly.name` with the KSPAssembly name, so both `name` and `dllName` are to be read. With it: a test that every row with clips has its slots pinned. No new player-facing message.

## ~~LOOP-WINDOW-PATH-ARRIVAL-SIDE~~: a window's path could arrive on a side the recorded way in cannot be turned to [FILED and FIXED 2026-12-24 (1.0.6), computed; found by the Minor Planets flight `edas-ground-kerbin-orbit`]

- What happened: a small planet's orbit is tilted by 11 degrees and its flights reach Kerbin slowly, so some windows come in steeply from above and others from below. The recorded way in turns about the pole only. On launches 3 and 4 the ship stepped from one side of Kerbin's space to the other, and was not drawn for 20 seconds.
- Fixed: such a window takes the best path that comes in on the right side, within the same 20% and the same price limit (`Reaim/ArrivalSide.cs`, `WindowPaths.Settle`). At the stock planets no pair of planets needed it in 20 launches each, but for one launch from Eve to Jool.
- OPEN: a window with no such path still steps (one of the first six from Edas).
- Tests: `WindowPathsTests`.

---

## ~~LOOP-WINDOWS-FLY-THEIR-OWN-PATH~~: every launch between planets flew the recorded flight time at the average window, whatever that cost [FILED and FIXED 2026-12-24 (1.0.6) for flights that start at a planet, loops and routes; rule G7, owner 2026-12-24 11:04; computed, test flights owed]

- Fixed: each window has its own day and flight time, the cheapest path within 20% of the recorded time (`Reaim/WindowPaths.cs`, `Ghost/WindowPathLaunches.cs`, `docs/parsek-missions-design.md` 7.5 "Each window's own path").
- Fixed with it: a fast trip on a path that leaves the Sun (`jool-fast-trip-recorded`, TOF-2) lost its path on three launches of five and stepped 96 to 255 spheres at Kerbin's edge. Such a path is kept now.
- Fixed with it: a loop switched on between a window's average day and that window's own launch waited for the next window.
- Harness: RC-HOLD of the render check cannot tell a longer flight from a wait, so it counts a unit with own paths as not judged (`hold-window-paths`).
- OPEN, these keep the recorded time at the average window, each with one log line (`... on the even step reason=...`): a start on a moon or at a station round the planet it leaves (`starts-at-a-moon` for both, they share the launch's timing); a burn or a stop round the Sun; a landing timed from a parking orbit round the target; a flight against the planets or over one lap round the Sun; no room between two launches.
- Fixed after it: a window with no affordable path in its room flew the cheapest path of any flight time, up to 48% off the recorded one (KiKi and Archae of Minor Planets Expansion). It keeps within 20% now. Of the stock and Outer Planets test flights only the seventh launch of `moho-orbit-recorded` moves.
- OPEN, a long trip that starts again soon after it ends has only days to leave in, so its path can cost far more than the recorded one (home from Lint Mikey: 2.55 times on the first launch), and a few windows have no path at all and fly the recorded one (Geito). One more window between two launches would close both.
- OPEN, a stage left round the Sun stands still while a longer flight holds the clock.
- OPEN, older than this: how laps round the target are cut before a landing depends on the day of the first arrival (`DestinationLoiterTrim`), so a lander let go there can lose its turned way in for some switch-on times. An earlier start is not taken when it would cause that.
- Tests: `WindowPathsTests`, `WindowPathLaunchesTests`, `ReplayLaneSpecTests`. About 35 lanes re-timed, the list is in `autotest-status.md`; their re-flights are owed.

---

## ~~HULLCAM-CAMERAS-IN-WATCH~~: V steps through the HullcamVDS Continued cameras of the watched ship [BUILT and FLOWN 2026-12-24 (1.0.6), PR 3676; watch and rewatch, owner request; HUL-1 green `2026-12-24_1258`]

Owner, 2026-12-24: "we need to add support for Hullcam during Watch / Rewatch; we would switch through the cameras using V key". Built: V goes Free, Horizon, each hull camera on the watched ghost, Free, in the near watch, the far watch and a rewatch (`design-far-watch.md` 7.8, `mod-compatibility-notes.md` "HullcamVDS Continued"). `WatchMountedCameraTests` cover the order, the view decision, the zoom and the module reading. HUL-1 presses V through a docking port's NavCam in a rewatch and in a near watch: the picture stood 0.000 m and 0.00 degrees from the camera's place each time, and the mod's own view agrees with it. PP-51 / PP-52 compare the mod's 21 parts with their ghosts (24 of 24 cases pass). Not flown: a camera inside the far watch of a current flight, a zooming camera, and a picture with the planet in it (the port faced the sky).

## ~~TRAJECTORIES-OFF-IN-WATCH~~: the Trajectories mod stayed on, and could be switched on, during a Watch and a Rewatch [BUILT 2026-12-24 (1.0.6), PR 3694; owner request; TRJ-1 green `2026-12-25_0137`]

Owner, 2026-12-24: "for trajectories - check in a thread that it can't be turned on during ghost watch/rewatch". It could, three ways: it stayed on when a watch began with it on, its toolbar button (left click the line, right click the window) worked, and so did its keys, which it reads itself, so no input lock stops them. What it drew belonged to the ACTIVE vessel: the player's own unattended ship in a near watch, the invisible camera drone in a far watch and a rewatch, never the ship on screen.

Built: its per-frame step is skipped while a watch or a rewatch runs, its lines, window and navball marks are hidden through its own code and its toolbar button takes no click (its icon looks the same); its settings are never written, so the first step after the watch shows everything as the player had it (`TrajectoriesWatchOff`, `TrajectoriesWatchPatch`; `mod-compatibility-notes.md` "Trajectories"). `TrajectoriesWatchOffTests` cover the decision and the member reading.

TRJ-1 on `modded-parts`, which now pins the mod: on, a rewatch, back on, a near watch in flight and on the map, back on. Green `2026-12-25_0137`, on the stored log after a wrong count in the lane was corrected; the pictures show neither window nor line in the rewatch. Not flown: a far watch from a flight, and a key press in a watch.

## ~~REWATCH-ENDS-AT-A-WARPED-UNDOCK~~: a rewatch warped over an undock ends within seconds although the ship flies on for hours [FILED 2026-12-24 from lane MRW-16 `2026-12-24_1139` on `ab95babb1a`; Mission Rewatch; FIXED 2026-12-24 (1.0.6), branch `agent/project-thread-p7991l`; MRW-16 green `2026-12-24_1234`]

- Seen: "Mun 9 - CL2", the watched lander taken at 125x over its dock (3402852) and its undock (3402957). The camera follows the lander's own piece `1bcae28b`, which lasts 10 s and stays in orbit. The ship `bce61cff` flies on to 3430615.
- `NextShip none source=approach step=EndRewatch why=none-flying ... candidates=32 watched=1 debris=5 noGhost=26 ... rate=125`, then `State Watching -> Ending (end:MissionEnded)`, all within 0.04 s of the undock.
- Cause: the next ship is picked among ships with a DRAWN ghost (`RewatchDecisions.NextShip.cs`, design-mission-rewatch 14 item 2). At 125x the warp hide builds only the watched ghost and its successor, so the ship that flies on counts as not flying. 14 item 8 keeps a LOST watch alive in the same place (`its ship still flies`); this path does not ask that question.
- The lane met it because this run was fast enough to build every short recording's ghost. In the green run of 2026-12-15 (`2026-12-15_2240`) two were skipped and the watch was lost, so item 8 caught it. The outcome depends on the frame rate.
- Fix: a ship that flies at the clock but has no placed ghost yet is no longer read as gone: time drops to 1x and the pick waits for the ghosts, 3 s at 1x at most (design-mission-rewatch 14.1 rule 2). In the same family, a next-ship count too late for a jump before the watched ship's end ended the rewatch too: it now runs on past that end while the watched ship's real spawn waits for the camera to leave (rule 3). Tests: `MissionRewatchNextShipTests` S1c and S15.
- The lane's verdict is INVALID(driver-verdict-mismatch): its warp step raises the rate again every frame while the end countdown lowers it, so it never arrives (9216 ledger recalculations in 9 minutes). A player cannot do that, his warp keys are locked during the countdown. `WarpToUT` now asks for no rate while a rewatch count holds 1x, and MRW-16 requires the camera on the ship after the undock and forbids the rewatch ending by itself.

## ~~H40-SHORT-SOURCE-TEST-FULL-STATION~~: the in-game test of a route with one empty depot failed because its station was full [FILED and FIXED 2026-12-24 from lane H40 `2026-12-24_0821`, branch `backlog-night-docs`; supply route tests, low]

`MultiOrigin_OneSourceShort_HoldsNamingSource` failed (34 of 35 tests of the lane passed): the hold named `LiquidFuel` (destination full), not the empty depot. The station of the test has no room, and since PR 3557 (owner ruling 2026-12-23) a run whose cargo fits nowhere is held as "destination full" and no depot is asked. The rule is right; the test now makes room first, as its sibling tests do. Green `2026-12-24_1132`.

## ~~ROUTE-INTERVAL-KEPT-AFTER-HAND-OVER~~: "every N loops" set on a route whose old run is still finishing never reached the route's stored interval [FILED 2026-12-24 from lane IR-18 `2026-12-24_1023` at `3801b513f`, FIXED 2026-12-24 with ROUTE-INTERVAL-CHANGE-PAYS-A-RUN-AGAIN; supply routes, low]

- Seen: `interbody-route-recorded`, the Duna route, whose run under way still finishes on the timing it was started with. Route off, every 2nd loop, on. `routecommand complete action=set-cadence ... cadence=2 intervalBefore=8527534.18 intervalSeconds=8527534.18`, and the save at the end of the lane still had `cadenceMultiplier = 2` with `dispatchInterval = 8527534.18` (17055068.36 wanted). The deliveries were right all the same: between planets the windows are counted by N, not by the interval.
- Cause: `RouteCadence.ApplyMultiplier` kept the interval while an earlier run was finishing, and `RouteOrchestrator.SettleHandOver` was to set the new one. Turning a route on starts its loop over, which drops the earlier run, so the settling never came.
- Fix: a route that is off with no run to finish takes the interval with the press; starting the loop over (`RestartLoopObservation`) sets an interval that still waited. `RouteTimingHandOverTests.FewerTripsAskedForAroundASwitchOffAndOn_TheIntervalIsTheNewOne`; IR-18 green `2026-12-24_1229`.

## ~~TWO-STATION-LAPS-BESIDE-A-LANDER~~: a trip from one station to another changed laps while a tug or a kerbal was away from the ship [FILED from reading the code and FIXED 2026-12-24 (1.0.6); seen in made-up flights (`MotherShipTests`); lane FFL-61 (route) green; loops and routes, low]

Seen in computed supply routes round the Mun: a tug lets go of its ship on the way from Station A to Station B, goes to a higher
orbit and docks again. The launches that left laps out to meet B left out the tug's trip too; a spacewalk was lost the same way.

Cause. All ships of a launch play on one clock. A trip between two stations changes it in five places (laps of the coast there,
a hold on a coast shorter than a lap, laps while docked, laps on the way back or on, circling), each read from one ship's orbits.

Fix. One question, `MissionLoopUnitBuilder.ShipsBeside(request, row)`: what do the other drawn ships do meanwhile
(`LapsBesideOtherShips`, null without one). The stations of the trip are left out of it, whatever identity an undock gave them, and
so is the ship before and after each dock. Whole laps are changed only where a ship met again is back within 100 m after the most
laps that place may add (30 on a coast, 1,024 docked); circling, whose lap is its own, only where no such ship waits. The answer comes
from the recording alone, so a run under way keeps it. The legs to later stations (`.FurtherLegs.cs`) ask it too. Log: `laps of <row> asked beside <ship> free [...]`.

Tests: `ALanderLetGoBetweenTwoStations_MeetsItsShip` (13), `AWalkBetweenTwoStations_IsShownWhole` (4), `TheDockedPair_IsNoOtherShip`
(2); with the question switched off four of the first 17 fail.

A stop of a route on the ground asks too, as a loop's does: its docked time stays whole while another drawn ship of the launch
drives, flies, comes or goes (`MissionStayCuts.AnotherShip`, `Docked stay cuts: ... another-ship-moves ship=<row>`,
`AnotherShipDuringTheStay_KeepsItWhole`).

Left: a loop from a station that lands on the way to another station is not timed (`method=none`, `station-not-usable`), and the
same trip as a route misses its Mun liftoff by up to 223 km, with one ship as with two.

## ~~LOOP-CUTS-A-LANDING-BESIDE-ITS-MOTHER-SHIP~~: a loop to another planet leaves out the lander's landing when its mother ship waits in orbit [FILED and FIXED 2026-12-24 from made-up flights (`MotherShipTests`), 1.0.6; lane FFL-23 green; loops and routes, high]

Seen in a computed flight: Kerbin to Duna, the lander lets go of its ship in the last lap before the landing, stays 1,000,000 s
and docks with it again. Every launch left out 1,013,428 s: the landing, the stay and the climb of the lander, and the mother
ship jumped to the dock.

Cause. All ships of a launch play on one clock, and a lap left out is left out for all of them. Which laps may go was read from
the recordings of one ship alone, the one that flew the transfer: for the mother ship the whole wait is laps of one orbit.

Fix. `LapsBesideOtherShips` (`Missions/`) keeps of each run of laps only the parts in which every other drawn ship does
nothing that would be skipped or shown twice: it is not there, it stands on the ground for good, or it goes round one orbit;
a ship that is met again also has to be back in its place after those laps, within 100 m. A lander on the ground that lifts off
again allows none, because the ground turns under the mother ship's orbit. Read by the cuts of a trip between planets, the laps
kept before a landing, a launch from a moon, and the laps added or left out to meet one station or a moon; since
the same day also by a trip that meets two stations (todo TWO-STATION-LAPS-BESIDE-A-LANDER), and not by a flight past several planets,
which refuses such a cut by its own check (`MissionTour`, `ReasonCutsAnother`). Where other ships leave the wait before a landing in parts, the
part with the most laps (counted up to ten) is timed for the landing and the others keep one lap (`PartToRetime`). One log line, `laps round X a..b laps=n may change only in [...] beside <ship>`.
A mission of one ship, or whose other ships are only dropped stages, is timed as before (the rule tables did not move).

Tests: `LapsBesideOtherShipsTests` (the pure rule), `MotherShipTests` (44 made-up missions at 7 bodies, four launches
each, drawn distance against the recorded one; a satellite let go or a walk before a landing), two flights in `ForgedMatrixTests`, example 37 of the simulator.

Also fixed, found by the lane's first flight (2026-12-24_1223): the check for jumps on the map (`SeamCrossingTracker`) wrote no line
for launches 2 and 3. The marker of the docked ship is kept, hidden, into the next launch, and while the loop's clock stood it
passed for the ship of the new one and took its flight over. A marker that is not drawn now takes none over. The drawn path was right.

Left as they are: a ship left behind in orbit that is never met again still steps along its orbit where laps are left out; a
stay on the ground of a planet or a moon is not shortened when the ship flies on after it (plan-one-launch-planner 4.3, step 5).

## ~~ROUTE-GROUND-SECOND-STATION-NOT-TIMED~~: a supply route from the ground to station A and on to station B docks at B up to 1,941 km from it [FILED and FIXED 2026-12-24, found by the forged flight matrix; supply routes, high; no flight yet]

- The turned ground launch was only for a route with one stop, so with two the launch was timed to A alone and B was wherever it happened to be.
- ~~Fix:~~ B has passes of its own, because the place where the flight meets it turns with the planet too. Every launch gets the wait that meets B: whole laps docked at A, laps of a recorded coast, or circling with at most 2% extra fuel. A pass of A without such a wait is left out; with B gone or moved no run leaves (`StationLegOn`, `MissionLoopUnitBuilder.ReadGroundLegOn`, `MissionRelaunchSchedule.LadderResolveOverhead`; sums in `plan-route-catch-up-hop.md` section 9).
- `GroundChainTests` (forged flights through the product, level, tilted by 3 degrees and backwards): both docks within 1 m, except on launches where the ship is up to 30 s early at B: that run ends before the dock, up to 600 m from it (ROUTE-ENDS-BEFORE-ITS-DOCK). A save and a load keep the waits and the next launch.
- The step after it leaves A went with LOOP-LEAVING-A-STATION-ENDS-IN-A-STEP, by the same approach plans.
- Open: no lane, no committed recording has the shape (`station-trio-recorded` and `station-stay-recorded` start docked). To record: from the pad to a station at about 150 km, dock, give something, stay docked for more than one lap (about 40 minutes), undock, dock at a second station 100 km or more higher and give something. The lane is then a copy of `LSD-18` with `turns with Kerbin: ... next=[<pid of B> every=` required.

---

## ~~ROUTE-GROUND-LAUNCH-ON-THE-OTHER-PASS~~: a ground launch also leaves when a tilted station crosses the meeting point the other way, and the ship steps 199 m [FILED and FIXED 2026-12-24, found by the forged flight matrix; supply routes, medium; no flight yet]

- About half a turn of the planet after the recorded launch the turned meeting point lies on the other side of the station's orbit. A station tilted by 30 degrees is there in place and in time, but goes north where the ship comes in southward: 2 km/s apart, taken on in one step.
- ~~Fix:~~ `StationOverhead.SlantLimit`: the station's velocity at the pass may be off the turned one by a tenth of its speed (about 6 degrees). What it costs: at 30 degrees one launch every 11.5 hours instead of 6.9. Below that it depends on where the ship meets the station (computed, 100 to 500 km): nowhere anything up to a tilt of 2 degrees; from 3 degrees on every second launch when they meet over the equator, none up to 10 degrees when they meet farthest north or south. A station at 150 km and 5 degrees loses about one launch in three. The launches left out at 5 degrees docked with a step of 29 to 34 m.
- Owner question, in `route-and-loop-rules.md` section 2: is 6 degrees right?

---

## ~~ROUTE-LATER-STATIONS-NOT-TIMED~~: a supply route flies to its fourth place and later ones as recorded, up to 3,000 km from the real station [FILED and FIXED 2026-12-24 (1.0.6); supply routes and mission loops, medium; routes LSD-18 and LSD-14 green 2026-12-25, no lane with a fourth station]

- Before: two docks of a run were timed (ground, A, B or A, B, C). The next ones were flown the recorded time after the last timed dock, and a run that comes back to a station (A, B, C, A or ground, A, B, A) did not wait for the station between.
- Fix: every dock after the first later one is a leg of its own (`MissionLoopUnitBuilder.FurtherLegs.cs`, `StationLadderInput.FurtherLegs`). After the launch is settled each leg takes the fewest laps, docked at the station before it or on the way, that bring its station in (`MissionRelaunchSchedule.LadderFurtherLegs.cs`), starting from the error the last one left. A launch from the ground on which a later station passes too far off is left out (tilted by 10 degrees: 31 launches in 100 days instead of 174). One no wait brings in is flown as recorded. Ways back are legs like the others; when a dock before one has nowhere to wait, the run makes no wait at all.
- Each later station has its own reading, so any that is gone or moved holds the route, and its own approach plan. Loops use the same code. Log: `further=[...]` on the `station ladder:` line, `furtherErr=[...]` on each launch.
- Tests: `GroundChainTests` (19 routes and 11 loops of up to five docks over 4 launches: every dock within 1 m, a gone station holds the route, a save during a run keeps every wait), `StationLadderNextStationTests.TheUnit_ThatComesBackWithNowhereToWait_FliesAsRecorded`, `RouteDockedStaysTests`.
- Left: ROUTE-NEXT-STATION-ROUND-ANOTHER-BODY.

---

## ROUTE-NEXT-STATION-ROUND-ANOTHER-BODY: a route or loop that flies from a station to one round another body docks up to 1,020 km from the real second one [SPLIT 2026-12-24 from ROUTE-LATER-STATIONS-NOT-TIMED; supply routes and mission loops, medium; not built]

- The next leg is timed round one body alone, so Station B round the Mun after Station A round Kerbin is flown to as recorded. Seen on `duna-two-stations-recorded` (1,020 km) and the made-up flights `kerbin-ground-station-mun-station` and `-base` (440 km). Rows `Owner.SecondStation`.
- What it takes: the wait docked at A has to bring the moon or the window and Station B into place together, which is the planner's step 5.2.

---

## ~~LOOP-LEAVING-A-STATION-ENDS-IN-A-STEP~~: a replayed ship that leaves a station jumps a minute and a half after the undock [FILED from the situation tests and FIXED 2026-12-24 (1.0.6); mission loops and supply routes, medium; no flight yet]

- Seen in the replay tests: 84 to 108 s after the undock the ship stepped 0.3 km (`station-direct-recorded`), 5.8 km (`station-stay-recorded`) and 8.4 to 10.9 km (`station-trio-recorded`).
- Cause: beside a station of its own flight the ship is drawn beside the live station, and after that stretch on its own recorded path. The live station is never exactly at its recorded place, and only an arrival was blended.
- Fix: `StationLeaveBlend` runs the arrival's hand-over backwards: from the last instant within 200 m of the station, at least 20 s, to the end of the stretch, the anchor goes over from the live station to the ship's own body-fixed samples. It is made where the anchor is bound (`TryResolveRecordedRelativeAnchorPose`), so the drawing, the far watch and the distance checks read one place. A station more than 50 km from its recorded place is kept to the end, as before. Log: `[StationApproach] leaving a station:`.
- Tests: `StationLeaveBlendTests`, `ReplayProbeTests.LeavingAStation_TheShipComesOntoItsOwnPath` (worst unevenness of the way 0.2 to 1.3 m per 0.1 s).
- To fly: LSD-12, LSD-14, LSD-18 (they undock); a `gap=` of the size above, then no step.

## ~~ROUTE-RETURN-TO-START-STATION-OLD-PHASE~~: a route ship back at Station A is drawn 6.5 km beside it for 180 s before the dock [FILED from the situation tests and FIXED 2026-12-24 (1.0.6); supply routes, medium; no flight yet]

- Cause: the drawing moves Station A by its phase at the undock (-3.1 s on `station-stay-recorded`). The undock itself had changed A's orbit, so at the return the phase is 0.0004 s.
- Fix: `StationLadderInput` keeps the return's own reading (`StationOriginLock.ReadReturn`) and `MissionRelaunchSchedule.TryGetLadderStartStation` answers with it for the return dock and later. That is the one place that chooses, for every launch schedule that times a start station.
- Test: `ReplayProbeTests.BackAtStationA_TheShipIsDrawnBesideTheStation`: 93 m from the station 170 s before the dock, recorded 110 m.
- To fly: LSD-14 (round trip).

## ~~LOOP-MAP-MARKER-OFF-BESIDE-A-STATION~~: the map marker of a looped ship beside a station stands up to 1,400 km from the ship [FILED from the situation tests and FIXED 2026-12-24 (1.0.6); map view, Tracking Station and Space Center, medium; no flight yet]

- Cause: a stretch beside a station the loop is timed to turns with the loop. The list of those stations knew them by vessel pid only, and a station of the flight's own tree is named by its recording id, so its stretch stayed over the ground.
- Fix: `GhostPlaybackLogic.FillLoopTurnBackDrawnWith` maps the recording id of a locked station too, when that recording is not drawn on a loop clock of its own.
- Left: the map draws the recorded place and the flight scene the live station's side, so they differ by how far the live station is from its recorded place: at most 48 m (`station-direct-recorded`), 7.8 km (`station-stay-recorded`) and 11 km (`station-trio-recorded`).
- Test: `ReplayProbeTests.BesideAStationOfTheSameFlight_TheMarkerStandsWithTheGhost`. To fly: LSD-12, LSD-14 or LSD-18 with a map geometry dump after the undock.

## ~~FAR-WATCH-READS-ANOTHER-PLACE-IN-A-WAIT~~: during a wait the far watch reads the looped ship at another place than it is drawn [FILED from the situation tests and FIXED 2026-12-24 (1.0.6); far watch, zone distances, medium; no flight yet]

- Cause A: a wait at the edge of a planet's space holds the clock on the joint of two orbits. The drawing takes the later orbit, the read place took the earlier one, round the Sun, and stayed behind by more than the planet's sphere in the 56,697 s wait of `duna-one-recorded`. `TryResolveOrbitWorldPosition` now asks `FindOrbitSegmentIndex` first, like the drawing.
- Cause B: a ship that circles inside its approach to a station is drawn carried round its orbit, but the read asked `HasCircledAwayFromStation` first and took it as standing still. `ResolveQueryCircling` now returns what `TryGetCirclingOrbit` says.
- Tests: `ReplayProbeTests.HeldAtTheEdge_TheReadPlaceIsTheDrawnOne` (0 m) and `CirclingDuringAnApproach_IsReadAsCircling`.

## ~~LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP~~: a loop docks 5 to 32 km beside a station of the same flight [FILED from the situation tests and FIXED 2026-12-24 (1.0.6); mission loops, medium; no flight yet]

- Cause: the plan that lines a looped dock up with the live station was built only for a station of another mission (`FindForeignDocks`). A route finds its destination by the dock's time, so it had one for the same flight.
- Fix: `StationApproachPlanBuilder` falls back to `StationMeetingDiagnostic.TryFindDockWithStation`, by time as for a route. As on a route the live station stands in for the docked pair and for its own piece after the undock, and the ship is drawn again when it flies on. Nothing in a save changes; the timing of the launches is as before.
- Numbers (`RuleAudit`): the loop of `depot-route-recorded` 31,809.5 -> 41.6 m; the Mun trip of `interbody-route-recorded` 12,172.8 -> 86.1 m on launch 0 and at most 18.9 m on the next four.
- Left: when the ship is late, a timing-only dock hides it for the rest (28 s on launch 0 of that Mun trip), as on the route. And until the dock the station's own recorded piece is drawn too, as before, so a second Depot flies up to 11 km beside the live one on `depot-route-recorded`.
- Tests: `ReplayProbeTests.ADockWithAStationOfTheSameFlight_IsMadeAtTheLiveStation`, `RouteDestinationLockTests` (Q6), `MissionLoopAddedLapsLaneTests`. To fly: LSD-13, whose pins are the new numbers.

## ~~ROUTE-PAUSED-ROW-SHOWS-RUN-LENGTH~~: a paused route on launch windows shows N times its run length in the Every cell [FILED and FIXED 2026-12-24 (1.0.6); Logistics window, cosmetic]

- Cause: the row read what times the launches only for a route that runs, so a paused one fell back to the plain interval. Its row also took a typed interval, which means nothing on launch windows.
- Fix: the row of a route that does not run reads the unit it last ran on, or was looked at with when it was paused, loaded or given a new "every N loops" (`RouteOrchestrator.UnitOfItsRow`). It shows `window` / `2nd window`, the window's name and the time between two runs, like an active one, and builds nothing for it.
- Also: a route tick asks for the loop unit once instead of two or three times (`RouteStaySwitch.SwitchRunning`), and a whole signature is worked out each time. A route that leaves out docked time still asks twice.
- Tests: `RouteWindowBasisPresentationTests.APausedRoute_NamesTheWindowsItWillRunOn_AndCountsToNone`, `RouteLeadStayTests.PausedRoute_ShowsItsWindowsAfterATick_AndTheGapOfItsNewCadence`, `ATick_AsksForTheUnitOnceAtMost`.

## ~~LOOP-SHIP-BLINKS-BESIDE-A-STATION~~: about 3 s after an undock a replayed ship stands km away for a frame or two [FILED from the situation tests and FIXED 2026-12-24 (1.0.6); mission loops and supply routes, low; not looked at in the game]

- Cause: about 3.3 s after an undock the recorder loses the station for one frame and writes 0.02 to 0.04 s of the ship's own path between two stretches recorded beside that station. The replay drew that piece on the recorded path, 0.3 to 13 km from the live station. The committed fixtures hold 34 such pieces.
- Fix: `StationLeaveBlend.DrawnSectionAt`. A piece of own path no longer than `LoopStationAnchor.RunGapToleranceSeconds` (1 s) between two stretches beside the same station is drawn by the nearer stretch, held at its end. The flight scene, the map marker and the far watch ask the same function (`GhostPlaybackEngine.DrawnSectionIndex`). A lap flown away from the start station keeps its own path, and with no station to be found the samples around the piece place the ship (`TryGetSamplesAcross`), so it does not vanish.
- The recorder still writes the piece. It would have to hold the station for a frame it cannot read it, which leaves body-fixed samples inside a station-relative stretch; the replay rule covers old and new flights alike.
- Not changed: the Space Center view, where an orbiting station is not in sight.
- Tests: `StationLeaveBlendTests`, `ReplayProbeTests.AFrameOnItsOwnPathBesideAStation_IsDrawnBesideTheStation`.

## ~~SUN-ORBIT-COAST-STARTS-A-RECORDING~~: a ship that only coasts on a round orbit, a level one or round the Sun starts a recording by itself [FILED and FIXED 2026-12-24 from lane SUN-1 `2026-12-24_0811`, branch `fix-round-orbit-auto-record`; recorder, auto-record after a switch, medium]

Seen: a ship put on a round level Sun orbit of 25,000,000 km. `Post-switch orbit baseline moved to
the new body` and, 4 ms later, `Post-switch trigger accepted ... trigger=OrbitChange
decision=StartFreshRecording`, with nobody touching the ship.

Cause. `HasMeaningfulOrbitChange` compared the elements with fixed limits: 5 m of semi-major axis,
1e-6 of eccentricity, 0.01 degree of LAN and of argument of periapsis. The periapsis of a round
orbit and the node of a level one point anywhere, round any body, which is most likely what SUN-1
met (that build logged no elements). In a low orbit the eccentricity did the same: when the active
ship changes, every loaded ship's orbit steps by about half a physics step of gravity (0.07 m/s in
low Kerbin orbit, eccentricity 3.1e-5). In lane DKN-4 (`2026-12-23_0051`, `2026-12-23_0633`) three
idle ships started `OrbitChange` 41 ms after their baseline that way.

Fix. The plane is compared as a direction. The size (semi-major axis) and the shape (eccentricity
and periapsis as one vector) also have to be worth a change of speed: 1 mm/s, and one physics step
of the local gravity (0.14 m/s in low Kerbin orbit), both where the baseline was taken and where the
ship is now, because a step taken low is worth more by the same measure once the ship has climbed.
Smaller pushes of engines, RCS and staging have their own triggers. The values are in the log when
it fires (`Post-switch orbit change: pid= from=(...) to=(...)`). `PostSwitchPassiveChangeTests`;
SUN-1 requires `startrecording ... already=false`.

## ~~ROUTE-INTERVAL-CHANGE-PAYS-A-RUN-AGAIN~~: changing "every N loops" on a running supply route to a moon delivered its last run a second time, at once [FILED 2026-12-24 from the dry run of lane IR-18, FIXED 2026-12-24; computed with the production tick; routes, high]

Every press of + or - in the Logistics window's Every cell delivered one full run within a tick, dated at the last dock, with no ship at the station: 1 to 2 and back paid twice, on a route from the Space Center out of nothing. `RouteCadence.ApplyMultiplier` set the cursors to -1 and marked the seed pending, so the newest dock, already delivered, was owed again under a new cycle id that the duplicate check cannot see. It also moved the ship that was in the air. Hit were the routes on the zero-drift launch list (to a moon) and on the flat clock; transfer windows and a station ladder keep their cursors. The same double pay came from going back to a save from before such a press: the store kept the player's N and reset the cursors.

**Fixed:** `RouteIntervalSwitch` starts the loop over at the launch of the run under way (or flown last) with the new interval, and counts the cursors from there: that ship flies on, its dock is paid once, the next launch keeps the new distance. While that cannot be done (an earlier timing is finishing, a window is owed, a ship in the air would move, no loop unit) the route keeps its old interval beside the new N, also in its save, and asks again at the end of every tick (`Route interval: ... keeps ... for now (reason)`). After a rewind over the press the route takes the save's interval and cursors, and the next tick moves it (`RouteLoadReconcile.TakesTheSavesInterval`). Since the routes to a station round a moon are timed to that station (todo MOON-TURN), the Mun route is on a station ladder too and keeps its cursors.

Tests: `RouteTimelineLaneTests.ChangingEveryNLoopsOnARunningRoute_DeliversNothing` (the old pin turned round) and `...WithAShipOnItsWayToTheMun_ItDocksWhenItWasDue`, `RouteStaySwitchTests` (Interval), `RouteRewindLoopPositionTests`. In game: IR-18 changes N there and back on its running Mun route, green `2026-12-24_1229`.

---

## ~~LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT~~: a loop that docks with a base on the ground and leaves it again waits for neither the pad nor the moon [FILED from made-up flights (`ForgedMatrixTests`) and FIXED 2026-12-24 (1.0.6); mission loops, high; flown green 2026-12-24]

- Seen in the made-up flights: a loop from the KSC to a Mun base missed the Mun by 4.7 of its spheres and jumped 1,360 km; to a Minmus base 20 to 24 spheres; to a Kerbin base up to 872 km.
- Cause, corrected against the recorded rover and miner flights: the recorder takes no landed vessel for an anchor, so the way down to a base is written over the ground. But two ships that undock on the ground push each other up and count as flying for about a second, and that second is written relative to the base's own row (`rover-relay-c-recorded` 212.6 to 213.6). It made the base a vessel to meet, `MissionPeriodicity` found no orbit of it and refused the whole flight, with the pad, the moon and the landing place it had already found. A route ends at the dock, before that second, so routes to a base round one planet were timed all along.
- Fix: `MissionPeriodicity.LeaveOutBases` (`Missions/MissionPeriodicity.Bases.cs`). A vessel met standing on the ground asks for nothing beyond the ground it stands on. The recording alone decides (either side landed there, the docked stack stood there and the vessel was part of it, or it kept its place under a ship flying low), so a base moved or destroyed since changes no launch time. A vessel that was also met in orbit stays a station. The station lock leaves docks at bases out of its choice too (`StationLoopCancel.IsGroundMeeting`). A ship that comes straight down onto the port never stands itself; the docked stack tells there (before, such a loop could stop as if its station was gone). A loop that already ran finishes its run on the old clock (`LoopUnit.LeavesOutBases`), except one whose ships overlap: like every loop handed over in 1.0.6 it has no one run to finish, so its ships in the air go when the save is first loaded. Log: `met on the ground, no constraint: pid=`.
- The made-up flights had the ship beside the base all the way down, and called every stretch low over a moon an approach; `ForgeWriter` now writes what the recorder writes (stock calls a closed orbit ORBITING however low it is). The lanes FFL-2 and FFL-4 fly such flights; both flew green again on 2026-12-24.
- Tests: `BasesOnTheGroundTests` (the four recorded saves and built shapes), every `-base` row of `ForgedMatrixTests`.
- Left, with other owners: a route from a station round Minmus to a Mun base still steps 12.7 of the Mun's spheres (planner step 7), and flights that start at a station keep that station's gaps.
- A loop that docks at a station round the Mun and then at a base on it left only every few years once its base was no longer a vessel to meet: the docked time at the base can be left out of a run, and `MissionLoopUnitBuilder.TimeByMoonMeeting` declined every such run. It now plays that time in full (`stay cuts refused: station-ladder`) and leaves about every 9 hours. Test: `MoonStationTests.DockedTimeAtABaseAfterTheStation_IsPlayedInFull_AndTheLaunchStaysTimed`.
- Flown: a loop to a base on Minmus's ground and back up (FFL-19) and the supply route to it (FFL-20), both green on their first flight, 2026-12-24, and again on the final build (`_2229`, `_2232`); a loop to a station round the Mun and then a base on it (FFL-16), green on its first flight (`2026-12-24_2227`).

## ~~ROUTE-ENDING-AT-A-BASE-NOT-AIMED~~: a supply route to a base on another planet waits at that planet's edge and comes in with a step [FILED from made-up flights (`ForgedMatrixTests`) and FIXED 2026-12-24 (1.0.6); supply routes, medium; flown green 2026-12-24]

- A route's run ends at its last dock, so the ship's line ends `Docked` and not `Landed`, and the way in was not aimed at the ground: it waited at the edge (40,900 s at Duna, 1.14 million s at Moho) and entered one sphere off.
- Fix: `OrbitArrivalTurn.LineEndsOnTargetSurface` takes a line that ends docked there on the ground, or while still coming down onto the port, for a landing. Docked in orbit it stays none.
- Tests: `LandingTurnTests.Eligibility_ADockWithABase_IsALanding`, the `-base` route rows of `ForgedMatrixTests` at Duna and Moho.
- Flown: the supply route to a base on Duna's ground (FFL-24), green on its first flight (`2026-12-24_2236`), and again on main with the times of windows that each fly their own path (`2026-12-25_1034`).

## ~~LP-8-ICON-JUMP-AFTER-TS-LOAD~~: a looped ship's map icon jumps once, two frames after the Tracking Station opens [FILED 2026-12-24 from lane LP-8 `2026-12-24_0512` at `f4288d9b9` (PR 3631), FIXED 2026-12-24 (1.0.6), LP-8 green `2026-12-24_0754`; map, loops, low]

Loop A of LP-8 (tree 400394de, on its way from Kerbin to the Mun) moved 1382 km in one frame at 1x, two frames after the load into the Tracking Station (`icon-teleport`), and was right from then on. V24W reads the same kind on main and tolerates it. For the player it is one frame at the wrong place.

Cause: the Tracking Station made the map vessel of a re-aimed launch on the recorded orbit, not on that launch's own, and the first refresh kept it there because the orbit's start and end times were the same. Now it is made on the launch's own orbit, as the flight map does, and a looped ship's orbit is set again at every refresh (`GhostMapPresence.TrackingStationLifecycle.cs`, cell `TrackingStationRefreshPhaseTests.Segment_OfALoop_ReappliesWithTheSameBounds`).

Seen again by LP-10 (`2026-12-24_0603`, 2 icon-off-orbit and 1 icon-teleport), V14T, V15T and V16T.

Cause (read by the flights thread): in the single frame that creates the ghost's map vessel, its icon is drawn once without the loop's clock shift. The fix is in its own PR. LP-8 and LP-10 allow no anomaly, so both prove it: LP-10 green on the fix (PR #3650) `2026-12-24_0705`, LP-8 `2026-12-24_0754`. The two line blinks of LP-8's flight were the lane's: at 100000x a frame of the Tracking Station is 2000 s, as long as the 2011 s orbit the line was on; the long warp now runs at the Space Center.

---

## ~~FAR-WATCH-LAST-DRONE-COUNTS-MISSING~~: the camera drone's counts of a watch's last seconds were not in the log [FILED and FIXED 2026-12-24 from lane FW-6 `2026-12-24_0317`, branch `far-watch-drone-summary`; far watch, diagnostics, low]

The drone's tick summary (`[CameraDrone] ticks= ... floorClamps=`) prints at most every 5 s, and nothing printed it when the watch ended. FW-6 went down to the Mun at 100x and 50x, so the landing came after the last line and the lane could not see whether the drone had been held above the ground (PARSEK-FAIL on its `floorClamps` pin alone). Only the log was short; the floor code is unchanged.

**Fix:** the hand-back prints the summary once more, outside the rate limit, with ` at=watch-end`. `FarWatchFix2Tests.HandBack_PrintsTheFinalTickSummaryOutsideTheRateLimit`. Flown: FW-6 red without it on main (`2026-12-24_0350`), green with it (`2026-12-24_0414`, `floorClamps=29`).

## LOOP-MOON-TOUR-DRIFTS: a looped flight between two moons leaves one of them further behind on every launch, and a Mun to Minmus loop can wait 17 years [FILED 2026-12-24 from the headless replays of the recorded flights (`ReplayLaneModel`); computed, not looked at in the game; mission loops and supply routes, medium; plan-one-launch-planner.md step 7 replaces this timing; BUILT 2026-12-24 for flights round one planet (two made-up tours flown green the same day: FFL-25, FFL-26), with stations and bases too, and from another planet; the other flights owed]

**Built (2026-12-24), the same for loops and routes.** `MoonTrip` reads every moon of the flight, `MoonTour` tries every pair of them (or the planet's ground and one of them) and takes the pair with the most launches: the ship leaves each time those two stand to each other as recorded, the whole path is turned to where they are, and `MoonBends` aims the coast before each moon that is not exactly there. No drift: each launch is worked out from its own time. A stretch of more than 20 years without a launch (Laythe, Vall and Tylo leave their 1:2:4 after about a hundred years) may use a dearer burn, 200 and then 900 m/s more. Mun to Minmus leaves every 15 days (Kerbin days of 6 hours), Laythe to Vall every 5 days, Tylo to Bop after 0.1 to 0.3 years, and each computed launch at 0, 10, 60 and 200 years meets every moon.

**Built (2026-12-24), from another planet to several of its moons, loops and routes alike** (`Missions/MoonsArrivalAim.cs`). Within a window the ship arrives later, up to one lap of the slowest moon, at the first time when one turn of the way in lets `MoonTour` / `MoonBends` aim every coast; nothing stands still at the planet's edge. Computed for the first 20 launches (`FarMoonTourTests`), every moon met within a few metres:

- `jool-tour-recorded` (Laythe, Vall, Tylo): none waits at the edge; 7,650 to 203,700 s later (a lap of Tylo is 211,924 s), at most 36 m/s more on arrival, 0 to 99 m/s on a coast (limit 100).
- `jool-laythe-bop-recorded`: 18 arrive later, by up to one lap of Bop (544,507 s); launches 6 and 16 wait at the edge (377,000 and 381,000 s), turned, because arriving later costs over 100 m/s. Up to 100 m/s on the coast to Laythe and 675 m/s on the one to Bop (limit 676).

What is left there: 10 of the 20 Jool tours come in from the far side of Jool, where a path cannot begin at the turned place without crossing Jool's space (`not-inbound`): the ship still arrives at the right time, but its icon jumps at the edge to the turned way in. Of the launches of a tour's further ships (LOOPS-SHIP-AT-EVERY-WINDOW) a few do so where the path bends by 77 to 89 degrees, just under the 90 the rules allow. A tour keeps the old wait, with one `the moons of ... are not aimed at reason=` line per build, when a lap of its slowest moon does not fit between two launches (Kerbin to Bop, then a landing on Tylo; no launch window is given up for the room, as is done for one moon), when it touches the air or ground of the planet itself, or when it starts at a moon.

**Built with stations and bases (2026-12-24).** A base stands on the ground of its moon, so its landing was exact already; the flight was only refused. The part of the flight at a moon with a station turns by the station's own lap (`MoonTour.StationClock`: the angle that brings the recorded meeting point beside the real station), as the part at a moon it lands on turns with the ground, and `MoonBends` takes up the angle to the rest of the path within its limits (45 degrees at the edge). The launches are counted in laps of one station; a launch is offered when every station passes within its miss and slant limits (`StationOverhead`) and every moon can be aimed at. From the planet's ground `MoonMeeting` waits out the rest in the low orbit, less than a lap. Every station is read: the start, the destination and one more; one that is off its recorded orbit holds a route. A loop is timed the same way by its stations as it was flown (`StationsAsFlown`: the real one while that is on its recorded orbit, else the recorded orbit); where they cannot time it, it leaves by the moons alone and never stops. After its last dock it may step 1 to 3 km onto its own path (LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP). Computed, in Kerbin days, over 40 launches: a Mun station to a Minmus station every 59 on average (the longest 104), a Minmus station to a Mun station tilted by 19 degrees every 77 (148), a Minmus station to a Mun base every 15, a Laythe base to a Vall station every 6 (10), from the ground to a Mun station and a Minmus station every 109 (303), a Slate station to a Tekto station every 247 (1,018). Tests: `TourStationTests`, the `moon-to-moon` rows of the matrices, `ReloadTests`, and `TourRouteTickTests` for the deliveries. First flight owed: `FFL-57-mun-station-minmus-station-route`.

**Limits of the station tours:** (1) a flight that STARTS at a station tilted by more than a few degrees finds few launches, since a ship leaves right beside it and has no way to move across: at 3 degrees about 1 lap in 50 fits, before the moons and the other station are asked, and with none in 40 Kerbin years the flight keeps its windows. A way out is to let the coast start from the station's real plane. (2) Two stations round one moon, a station and the ground of the same moon, a station round the planet itself, and a third station after the destination are refused (`stations-not-timed`, `station-out-of-reach`) and keep their windows. (3) Docked time is left out of such a run only on the ground after its last station, since the later stations are timed to its whole length: the Mun and Minmus row still waits 44,963 s at its first dock (step 5's docked stays). (5) Working out such a route again, which every change of one of its stations' orbits asks for, takes about 0.2 to 0.4 s (measured under mono). (4) The dearer burns after 20 years without a launch are only rated for 40 Kerbin years from the recording for such a run (its steps are station laps, too many to rate further ahead). Laythe's base to a station tilted by 4 degrees round Vall finds its last launch in year 74; with 200 m/s more it would find 56 to 72 a year until after year 100 (computed).

**Still on the old timing:** a flight from another planet to several moons that also stops at a station; a flight between a moon and the moon of a moon (Outer Planets' Tal to Polta).

**Found on the way, fixed:** a fast pass of a very small moon can have an orbit whose |a| is under 1 m (Hale, a = -0.12 m). `TrajectoryMath.HasUsableOrbitSegmentElements` refused it, so the ghost was drawn on a straight line between two points. A hyperbola is now judged by its lowest point.

**Found by lane FFL-25's first flight (`2026-12-24_1250`), fixed:** an aimed way home can point under the planet's ground when the ship burns before it gets there. The map leaves such an ellipse to the recorded samples, but none follow an aimed coast, so the ship stood at Minmus until its next recorded sample. A coast aimed for a launch is now drawn as an orbit for as long as it stays above the ground (`OrbitSegment.isAimedCoast`), for one moon and for several. The recorded ellipse keeps its old rule.

**Found by lane FFL-57's first flight (`2026-12-25_0045`), fixed:** the line was right and the map check was not. Where a ship passes from one orbit to the next, the map draws the old one for that one frame, and the check knows the frame by the old orbit's epoch. An aimed coast that leaves a moon had the epoch of the recorded coast it replaces the start of, so the check took the frame for a wrong line (`parity-drift`, once at the burn). An aimed coast now has its epoch in its own middle (`MoonBend.TryWriteSegment`).

**Limits, computed (fresh review 2026-12-24):** some tours stop launching for good once their moons are too far out of line even for the dearest burn: Laythe, Vall and Tylo after about 320 Kerbin years, Tylo to Vall, Bop and Pol after 138, a landing on all five moons of Jool after 168. The loop then shows no ship.

What it was before:

The launch schedule of a flight between two moons takes whole periods of one moon and lets the other slip as long as it stays inside its tolerance, which is about the width of that moon's sphere. How far the ghost then ends beside the moon, in spheres of it:

- `vall-transfer-recorded` (Laythe to Vall, every Vall orbit): Laythe 0.0001 on launch 0, 0.050 after 2 Kerbin years, 0.249 after 10, 0.497 after 20, 0.994 after 40, 1.242 (a `jump`) after 50. Vall stays at 0.0002. Two Laythe orbits are 0.33 s short of one of Vall, and nothing takes it back.
- `vall-tylo-recorded` and `laythe-tylo-recorded`: Tylo 0.179 and 0.232 after 10 years, 0.709 and 0.923 after 40.
- `mun-minmus-recorded`: the Mun 0.162 on launch 0, then 0.162 more on every launch, 0.972 on launch 5 (year 2.3). Launch 6 comes at +177,756,236 s, 17 Kerbin years after launch 5, and is 0.904 off. `minmus-mun-recorded` reads the same 0.162 a launch.
- `jool-tour-recorded` (Kerbin, Laythe, Vall, Tylo): the wait at Jool's edge keeps Vall (0.0004) and loses Laythe by 0.082 and Tylo by 0.058 a launch: 0.491 and 0.350 on launch 5. These read `jump`.
- `jool-laythe-bop-recorded`: no wait for the moons at all; Laythe is 13.7, 9.4 and 7.3 spheres away on launches 0 to 2, Bop 205, 98 and 124.
- `tylo-bop-recorded`: Tylo 0.584, 0.823, 0.240, 0.344 and 0.928 on launches 0 to 4, up and down and not steadily; Bop 0.0003.
- Two moons of Havous (Minor Planets Expansion, computed): `kal-ground-kiki-orbit` 0.983 and `kiki-ground-kal-landing` 1.53 spheres, the second with a step of 3.1 km more. Both meet every rule since PR #3674.

One moon from the planet's own ground has the same cause (added 2026-12-24, matrix rows of `SituationMatrixTests` and `RuleAudit`): the launch counts days of the pad, and the moon may be off by the time it takes to cross its own sphere (`MissionPeriodicity.ToleranceSecondsFor`, `Missions/MissionPeriodicity.cs:2156-2162`, read by `TryFindNextScheduleK`). The step is at the moon's edge, map and flight scene alike; the ship then flies on right beside the moon.

- `mun-orbit-recorded`, loop: 0.485, 0.969, 0.706, 0.222 and 0.264 of the Mun's sphere on launches 0 to 4, up to 2,350 km. `interbody-route-recorded` (the Mun trip), loop and route: 0.222, 0.264, 0.927, 0.653, 0.432.
- `mun-landing-recorded`, loop: 0.004 to 0.019 at the edge, then a step of 1.8 to 9.4 km 38 s later.
- `minmus-orbit-recorded`, loop: 0.0196, then 0.0196 more on every launch (50 days of the pad are 160 s longer than one Minmus orbit).
- `duna-one-recorded`, loop: Ike 0.0004, then 0.0003 more on every launch. The wait at Duna counts Duna's days (65,517.859 s) and not Ike's orbits (65,517.862 s), `Reaim/ArrivalHoldPlanner.cs:230`. The 0.078 seen in the dry lanes is that second a launch after the 580 years the fixture's save is old; nobody sees it in a career.
- Smallest fix: the turned Mun path of routes for loops too (plan step 2) and the whole path turned from the planet to its moon (plan 4.3 item 3), so no launch depends on where the moon stands. A smaller tolerance alone only makes the waits longer.

Not this bug, checked 2026-12-24: the 0.026 spheres at Pol are the test bodies (`SplitRuleV4` rounds Pol's eccentricity to 0.171; with 0.17085 two recordings meet to 233 m), and the 0.009 to 0.023 at Moho and 0.0058 to 0.0064 where a trip to Eeloo leaves Kerbin are a change of speed, not a step: the paths meet to 3 m, and the crossing census compares them up to 180 s after the edge. Tests: `LoopDefectPinsTests` (tolerance, Duna's days, Pol).

Lane LP-3 reads the first line in the game on launch 0 and after ten years.

## TURNED-APPROACH-NOT-LED-AT-A-LATER-DOCK: an older flight comes in to a station of a later stop in its last seconds alone [FILED 2026-12-25 from the review of LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH point 6, by reading; loops and supply routes, low; OPEN]

- Only the first dock's approach gets an aimed coast or the way along the station's orbit (`MissionLoopUnitBuilder.AddLaterApproach` gives neither). At a later dock of a flight recorded the old way round, a station that is some km from its recorded place is reached in the last 8 to 28 s. No recorded flight shows it: at the second docks of the fixtures the ship comes in to 1 to 4 m.
- The same where the docking recording starts at the approach, so that there is no coast to aim (`minmus-station-recorded` closes its last kilometre in 20 s).
- Also by reading: a flight that lands on a moon and docks in orbit round it turns its aim by where the moon runs ahead of its mean place (`MoonMeeting.TurnRadians`), and the path there is drawn without that. Nothing at the Mun; up to some 400 m at Minmus, whose orbit is tilted.

---

## LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH: a ship the player keeps flying is recorded on its own path when it leaves a station, and the station relative to it [FILED 2026-12-24 from the owner's answer of 12-24 11:17; recorder, loops and supply routes, medium; points 1 to 3 FIXED 2026-12-24, point 6 2026-12-25, points 4 and 5 OPEN]

- What the player sees: a loop or route ship comes in beside the real station, but leaves on its recorded path, off by whatever the real station is off (up to some km).
- Cause: inside one flight a recording may be stored relative only to one with a lower `TreeOrder` (`AnchorDetector.IsRecordingAnchorDAGOrderEligible`), and an undock added the half the player kept first (`ParsekFlightSplitBrancher.CreateSplitBranch`). So it was right only when the player stayed with the station. Wrong in `bdock-relative-recorded`, `duna-two-stations-recorded` (leaving Station II) and `minmus-station-recorded`.
- ~~(1) The recorder~~: fixed for new recordings. `Recording/UndockStationHalf.cs` decides which half is the station, and that half joins the tree first, in the focused and the background recorder. Evidence, first match: the dock's partner that was no vessel of the flight; vessel type Station or Base; the origin a docked start was bound to; the order the dock itself had; the heavier half. One Info line per undock, `undock station half ... rule=`. `UndockStationHalfTests` runs it over every undock of the recorded flights.
- ~~(2) Flights already recorded~~: fixed on replay, the recordings never change. `Ghost/StationLeaveInversion.cs` finds the undock the ship's recording was born at (through the pieces the optimizer cut), turns the offsets the station's piece has from the ship into the ship's from the station, and lays them over the ship's own sections in a copy. While the station is in the world the flight scene draws and reads the ship from that copy, bound to the live station and handed back by `StationLeaveBlend` as in a new recording; without it, on its own samples as before. The same for loops, routes and a plain replay. Not turned, each with its reason logged: the kept half was the station, nothing but the mass could tell (the read side has no masses), on the ground or in the air, the station's samples start over 1 s after the undock or are fewer than two. Never turned: debris and parts that came off at a decoupler or a broken joint.
  - Which flights: `bdock-relative-recorded`, `duna-two-stations-recorded` (leaving Station II), `minmus-station-recorded` and `ike-station-recorded`, no other of the fixtures (`StationLeaveInversionTests` sweeps them all). With the live station moved 3 km the ship was 3 km from its place beside it, now under 1 cm; in the loops of `bdock-relative-recorded` and `minmus-station-recorded` it undocks 3.0 m from the real station, as recorded (16.6 km and 9.8 m before).
  - A station the loop does not meet: the whole stretch beside it is drawn on the ship's own path, like what comes before and after, because beside the real one the ship would jump there and back (up to 1,590 km in the made-up flights). Coming in at another mission's station the loop keeps no time with, the ship's samples also turned with the ground instead of with its orbit (1,100 km off at Duna Station II, then a jump at the dock): `FillLoopTurnBackDrawnWith` maps such a station to the loop now. Rules: `parsek-ghost-trajectory-rendering-design.md` 7.10.1, "Leaving a station".
  - The recorded station stays drawn while the real one takes no part. Before, it was hidden as a double of the real one, and at Duna Station II ship and station would have blinked every second frame, each bound to the other's real vessel (`FarStationKeepsItsGhostTests`).
  - Left, no recorded flight has it: a loop that starts at a station 200 m to 50 km from its recorded place, its first stretch cut in two by the optimizer. The second piece does not know the loop began beside the station (`StationLeaveBlend.StretchStartUT` reads one recording) and goes over to its own path in one frame.
  - Log: `[StationApproach] station leave turned round:` or `station leave drawn as recorded: ... reason=` when a recording is first drawn, `[StationApproach] station leave drawn beside the live station:` while it is.
  - Flown green: LSD-24 (`minmus-station-recorded`), LSD-1, LSD-14 and IR-17 (2026-12-24 and 25). LSD-18 too, from `main`; to fly from there: LSD-2, LSD-7, LSD-10, FFL-1. The routes of these flights end at their last dock; the loops of `bdock-relative-recorded` (LSD-1, whose flight ends a second after the undock) and `minmus-station-recorded` show it.
- ~~(3) Docked~~: fixed. From the dock to the undock the docking recording's own ghost stands on the real station at its last recorded offset, engines off, for loops and routes alike; the merged ghost stays hidden. `Missions/StationDockedHoldBuilder.cs` says how long (over every piece the ship is docked in) and which recording is the ship afterwards, `Ghost/GhostPlaybackEngine.StationDockedHold.cs` holds it and hands over, also the watch. Design: `parsek-ghost-trajectory-rendering-design.md` 7.10.1, "Docked". Tests: `LoopRules/DockedHoldTests`, `StationApproachPlanTests.DockedHold.cs`. Not flown yet. What is left:
  - A flight with no place beside the station at all (timing only): the ship is still gone while docked, and the log says so once per launch. Older flights that hold the station relative to the ship are turned round and stand on the port too (point 6).
  - Not on the map, in the Tracking Station or at the Space Center: the real station has its own icon there.
  - A loop launch that runs late skips its last seconds at the dock and so jumps onto the port (5 km in `kerbin-ground-station-stretched`, 1.2 km and 250 m in two more made-up flights); before, it vanished that far out. The clock's part is step 2 of the loop plan.
- ~~(6) Coming in, flights already recorded~~: FIXED 2026-12-25 on replay, the recordings never change. A flight whose station belongs to its own tree, recorded before the station joined the tree first, holds the ship on its own path and the station relative to it for the last seconds before the dock (7.8 s in `depot-route-ground-stop-derived`, 28 s in `interbody-route-recorded`). `Missions/StationApproachInversion.cs` turns those samples round, and the plan becomes `LiveApproach` (`IsTurnedRound`): the ship's own path goes over to them, and it docks and stands on the port. The samples are few, so what comes before must already lead there:
  - round the planet it launches from: the aimed coast (`StationApproachCoast`), as for any other flight;
  - round a moon: the launch aimed at the moon kept the moon's coasts alone, so the ship slid 7 km sideways in its last 20 s at the Mun. `AimedApproach.After` flies the aim at the moon first and the aim at the station after it;
  - round another planet, or on a schedule that changes the laps of every launch: guided along the station's orbit (`StationApproachGuide`), then led onto the turned samples (`LoopStationAnchor.TryResolveAlongOrbit`). At Duna it slid 6 to 9 km in 20 s before.
  - Tests: `StationApproachInversionTests` runs seven loops and routes to three docks each and holds the distance to the station and the speed of the way in. Log: `station approach plan: mode=LiveApproach ... reanchoredFrom=station recording ... turned round from ...`, or `approach drawn as recorded: ... reason=`. Flown green 2026-12-25: LSD-13, LSD-15, LSD-19, IR-5, IR-16, IR-18.
  - Left as it is: `minmus-station-recorded` closes its last kilometre in 20 s, because its docking recording starts 1.9 s before the approach and so has no coast to aim.
- (4) A station with neither crew nor a command part gets no recording of its own at the undock (`ParsekFlight.ShouldRecordAsOwnBranch`), so there is nothing in the flight to record the leaving ship against, and it stays on its own path.
- (5) Not seen, by reading: a mission trimmed so that it starts at the undock has two members with the same start, and `MissionLoopUnitBuilder` then takes the one with the lower committed index as the owner, whose orbits the parking-lap correction reads. That can be the station (it could be before too, when the player stayed with it).

---

## ~~OPTIMIZER-SPLIT-POINT-MIXES-TWO-BODIES: cutting a recording between samples of two planets makes a sample that belongs to neither~~ DONE 2026-12-24 (filed 2026-12-24 by code read; recordings, low)

- Was: `RecordingOptimizer.SplitAtSection` filled a cut with no sample on it by blending the ones before and after without comparing their bodies, or whether they are metres beside a vessel or degrees over the ground. No recording is known that holds such a sample (147 joints in 71 committed saves).
- Fix: `CanBlendSamplesAcrossCut` allows the blend only between two samples of one body and one kind of position (read from the sections, `FlatPointFrameDispatch`); otherwise each half ends at its own last sample, and the cut logs why.
- Tests: `LoopDefectPinsTests.ACutAtTheEdge_NeverBlendsTheSamplesOfTwoBodies`, `ACut_BlendsOnlySamplesOfOneKind`.

---

## ~~LOOP-HIDES-ITS-SHIP-AT-THE-FIRST-DOCK~~: a looped ship stays hidden for the rest of its flight after its first dock with a live station [FILED 2026-12-24 from the headless replays of the recorded flights; FIXED 2026-12-24 (1.0.6), no lane flown; mission loops, medium]

- Cause: for a loop `StationApproachPlanBuilder` hid every member that descends from the dock while the station lives, so a ship that undocked and flew on to another station, or landed, was never seen again. A supply route already drew it.
- Fix: one rule for both. Hidden while the station lives: the docked pair, also through a further dock, a boarding or a switch, and the stack left when only a kerbal goes out; and every piece that carries the station's own identity. The ship that undocked is drawn. `CollectAfterDockMembers` / `StaysDocked`; no setting tells loops and routes apart there.
- The watch: a camera on the docking ship stays on it while it stands on the port and goes on with it at the undock (LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH, point 3). Where nothing stands there (timing only) it ends at the dock and goes to the next copy; `DecideWatchedLineEndStep` had to be told so, because the ship now has a later row and the watch would have stayed on an undrawn ship.
- Tests: `StationApproachPlanTests` (after-dock members, the pair split by a kerbal, the watch), row `bdock-recorded` of `SituationMatrixTests`. Owed: LSD-1 and LSD-2, whose last seconds are after the undock, have not flown with it.

---

## LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS: a looped or route ship is hidden for the time nobody recorded it, between two of its recordings [FILED 2026-12-24 from `duna-two-stations-recorded` (lane DSS-1); computed, not looked at in the game; loops and supply routes, low, a question for the owner; OPEN]

- What the player sees: 45 s after it leaves the first Duna station the ship is gone, and 188 s later it is back on its orbit.
- Cause: the flight was committed there and taken up again later with Fly or Switch-To. Between the two recordings (UT 72353312.46 to 72353500.04) no recording holds the ship. `CoastBridgePlayback` spans a hole inside one recording, not one between two.
- The same hole keeps the landing-side trigger off (`Reaim/DescentTrigger.cs`, contiguous=False), so this flight does not wait at Duna's edge as `duna-second-station` does.
- To decide: draw the orbit it left on across the hole when both sides lie on one orbit, or leave it hidden. "Never leaves a part out" is about flown parts; this one was flown and not recorded.
- Rows: `NobodyRecorded` in `SituationMatrixTests` (loop and route).

---

## ~~ROUTE-LOW-STATION-READS-AS-GROUND~~: a supply route to a station in a very low orbit round an airless body is not timed to it [FILED 2026-12-24 from `mun-low-two-stations` (Mun, 20 km) and `slate-station-long-stay`; FIXED 2026-12-24 (1.0.6), lane FFL-2 green; supply routes and mission loops, medium]

- What the player saw: with the station 20 km over the Mun the ship docked 19 km beside it. At 40 km the same flight docked exactly.
- Cause: a stay under the approach height carries the label Approach, which counted as ground. The turn of the body became a second thing to wait for, and the station ladder wants the station alone (`no station ladder: constraints=2`).
- Fix: Approach only names a height over a body without air. It belongs to the ground only on the way up from it (the recording began below orbit) or down to it (it is falling when it ends), also when the piece on the surface is cut off and not looped (`GhostPlaybackLogic.ReadGroundEnds`), or where another recording of the mission touches that ground. The scheduler (`MissionPeriodicity.IsOnlyPassedLow`) and the playback (`BuildLoopTurnBackBodies`) read the same rule, so a mission waits for the ground of the bodies its samples are kept on and of no other. One exception, as before: at a planet reached from another planet the arrival still waits at the edge of its sphere for the ground, so a low burn there replays over the recorded ground and every orbit turns by the same angle (`MissionPeriodicity.IsPlanetReachedRoundTheSun`, `GhostPlaybackLogic.UnitGroundTarget`). This also closed the moon trips Laythe to Vall to Tylo and Vall to Tylo (`vall-tylo-recorded`), and REAIM-LOW-BURN-DRAWN-OVER-THE-GROUND.
- Lanes: FFL-2 was turned round before its first flight (two exact docks) and is green (`2026-12-24_1149`, `_1439`). V43M pins two constraints now instead of three and needs a new flight.

---

## ~~ROUTE-ENDS-BEFORE-ITS-DOCK~~: a route ship can be gone up to about a minute before it reaches its station [FILED 2026-12-24 from `tekto-two-stations`; FIXED 2026-12-24 (1.0.6); computed, not looked at in the game; supply routes, low]

- What the player saw at the destination: the ship vanished 1.1 km short, 42 s before the dock.
- Cause: the ladder takes a launch that meets the station within a tolerance (67 s there). A station ahead of its recorded place only makes the ship wait at the port. One behind it makes the ship late, and the run still ended when its clock said "docked".
- Fix: a station may be behind by no more than the time the recorded ship was on its final approach, the last 200 m (`StationApproachPlanBuilder.ReadFinalSeconds`, `PhaseConstraint.StationFinalSeconds`, `MissionPeriodicity.LateLimitSecondsFor`), so at the dock the drawn ship is at least on that approach. A launch already announced keeps the whole tolerance.
- Second half, seen at Slate: where the docking recording starts on the approach itself there is no way to blend in, the approach plan was dropped and the ship drawn at its recorded place. The plan is kept now with no lead (`StationHasNoLead`): the ladder takes only launches within 1 s and the ship is drawn on the live station from the start of that recording.
- Left: the plain schedule (no ladder, a looped mission with one station) still takes an error to both sides.
- Tests: `StationLateLimitTests`, rows `tekto-two-stations` and `slate-station-long-stay`.

---

## ~~LOOP-CUT-TRANSFER-NEVER-AIMED: a looped trip between planets whose way there is recorded in several rows is not aimed at its target~~ DONE 2026-12-24 (1.0.6; filed the same day from `moho-ground-kerbin-orbit` and `kerbin-jool-burn-round-the-sun`; flown in the game with FFL-13; mission loops, medium)

- What the player saw: the ship flew the recorded path round the Sun while the planet was somewhere else, and jumped to it at the edge: 319 of its spheres.
- A take-off from an airless planet straight into the transfer: the label Approach lasts to the edge of its space, so the split rules cut there. `MissionLoopUnitBuilder.TryReadCutTransfer` reads the transfer over consecutive rows of one ship when no single row holds it. A committed flight is never re-cut. Only between planets: between two moons the periods time the flight as recorded. From Eeloo every rule is met; Moho and Plock have entries of their own below.
- A stop in an orbit round the Sun far out on the way to Jool, Sarnus or Urlum: cut at its burns, so the way round the Sun is in three rows. The rows that hold it share one plan (`ReaimMissionPlan.FlightRows`, `Reaim/ReaimFlightRows.cs`): each builds its window from the whole flight and draws its own part, so the burn, the map lines and the ship agree; the last of them is the transfer member.
- The last orbit of such a flight, and of one home from Tekto, Plock or past Wal, is a row too: it turns with the arrival (`OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceSet)`), where the whole arrival was refused before (`member-at-target`).
- Tests: `CutTransferTests`, `LaterPieceTurnTests`, the rows `kerbin-jool-burn-round-the-sun` (its long wait is step 5.4 of the plan) and `kerbin-sarnus-burn-round-the-sun`. Lane: `FFL-13-kerbin-jool-burn-round-the-sun` (green on its first flight, `2026-12-24_0853`).

---

## ~~NERTEA-PARTS-2~~: Kerbal Atomics, Cryogenic Engines, Cryo Tanks and Far Future Technologies replay as built [FILED 2026-12-24, owner request; DONE 2026-12-25 (1.0.6), flown on PP-53 to PP-56; ghost parts]

Read from the mods' configs and decompiled plugins. The engines, tanks and radiators of the first three packs use modules Parsek already covers; SpaceDust and Far Future Technologies bring their own.

- Done: the install `modded-nertea` and the picture lanes PP-53 to PP-56 (stowed, deployed, effects, motion). The sweeps press a mod's own deploying module when its table row names the button (family `mod-deploy`, `design-part-ghost-parity.md` D.1). SpaceDust's harvester (and its fan), scanner and telescope are recorded and replayed.
- Done: Far Future Technologies' six pulsed engines (flash, plume, moving nozzle and lasers run the mod's own pulses from the recorded throttle), the bell and throttle glow of its `ModuleColorAnimator`, the lamps of its antimatter tanks, reactors and fusion engines. Contract and known gaps: `mod-compatibility-notes.md`, "Far Future Technologies".
- PP-54 flown 2026-12-25 (run 2026-12-25_0159): 53 pictures pass, 3 warn, none fail, and all three warned parts look the same as their replays. Four of the five `NerteaParts` cells were red on the test's own reading of the mods (a black flare counted as lit, a fan sampled once a whole turn, a tank with no lamps, a bell and a clip that do nothing in the mod either); the cells are corrected, the replays needed no change.
- PP-54 green (run 2026-12-25_0310, 52 pass, 4 warn, none fail, 5 of 5 cells). PP-53 green (run 2026-12-25_0313, 391 pass, 41 warn, none fail). PP-55 flown (run 2026-12-25_0318, 71 pass, 3 warn, 4 fail, 28 cases not lit). The Harrier's fails were a real fault (EFFECT-NODE-SCALE-IGNORED, fixed); the Orion's are its plate caught at another moment of its stroke. The 28 are the nine engines that need a charge or a running reactor before they light; the sweep now prepares them (`PartParityFxEngineCharge`).
- PP-56 green (run 2026-12-25_0343, 4 pass, 2 warn, none fail). Every warned part of PP-53, PP-54 and PP-56 looks like its replay: the flag names a B9 look that changes no mesh, but for the smallest Kerbal Atomics engine's thin rods (not Parsek's, see the notes) and the fan of a SpaceDust processor caught elsewhere in its turn.
- PP-55 green again with both changes (run 2026-12-25_0355, 84 pass, 13 warn, 9 fail, every engine lit, both Harrier cases pass). Eight of the nine fails are the pulsed engines and the Orion: ship and replay flash and move alike, a few frames apart, so one picture catches them at two moments (the known gap in the notes). The ninth is the magnetic mirror engine at low throttle in its first mode, a flame of about 25 dim pixels in which two of the mod's own surfaces flicker through each other. The warns: the B9 flag, flames of few or flickering pixels, a flame length read 20 to 25% longer in one view.

---

## ~~EFFECT-NODE-SCALE-IGNORED~~: an engine flame whose config gives it a size replays at the size of its model [FILED and FIXED 2026-12-25 (1.0.6) from PP-55 run 2026-12-25_0318; ghost effects; seen fixed on run 2026-12-25_0355]

- What the player saw: on the replayed Harrier of Cryogenic Engines a blue haze stood round the top of the engine, from four steering flames drawn five times too large. The same `localScale` sits on the flames of eight methane engines of the pack; seven of them show it only without Waterfall, whose patch drops those flames (on the Harrier the patch misses, so the game draws both).
- Cause: `EngineFxBuilder` never read the `localScale` of an EFFECTS particle node, which stock multiplies onto every instance (`ModelMultiParticleFX`, `ModelParticleFX`, `PrefabParticleFX`, decompiled). The RCS builder did.
- Fix: the scale travels with the node's curves (`GhostEngineFxCurves.localScale`) and both the model and the prefab path apply it.
- Tests: `GhostEngineFxPowerTests.Curves_CarryTheNodesScale`, `Wiring_TheNodesScaleReachesModelsAndPrefabs`.

---

## LOOP-START-STILL-WAITS-AT-THE-EDGE: a few looped launches from the ground still wait beside their planet [FILED 2026-12-24 with step 5.1 of `plan-one-launch-planner.md`; mission loops and supply routes, low; OPEN]

- What the player sees: the ship lifts off up to a day early and stands beside its planet, just inside its edge, until the window. The owner wants no such wait (2026-12-24 11:12 and 11:15). A start straight from the ground no longer does it: it lifts off at the hour that points it the right way (`Reaim/GroundLaunch.cs`, `plan-reaim-moon-launch.md` 19).
- Left, each named in the log (`ground launch ... keeps whole days: reason=`): a flight that meets a station (`launch-station`) or passes a moon (`launch-moon`) of the launch planet on its way out, one with something recorded there after the ship left (`launch-data-after-exit`), one with a dropped stage that still falls when the mission ends (`fall-past-span`), and one that would skip a window for want of the day of room it needs (`no-room`). A flight from Moho's ground with its big burn round the Sun is not aimed at all (`loop=refused reason=launch-launch-day`). The run an older loop still finishes keeps its old times by rule.
- Fix: the first needs the station or the moon in the choice of the hour (as the starts at two moons have it), the last a stage that falls on past the end of the mission.
- Tests: `GroundLaunchTests.AStartThatCannotTurnWithItsHour_KeepsWholeDays_AndSaysWhy`.

---

## SEAM-CENSUS-LATE-FRAME-ON-A-LONGER-WINDOW: the log can call a clean start from Moho a jump under warp [FILED 2026-12-24 from FFL-27's dry flight; log only, low; OPEN]

- What happens: nothing the player sees. The `seam-crossing` line reads the gap on the frame after the edge. The ship turns a corner there (14 to 63 degrees from Moho), so the gap grows by up to 2.8 km a second; read 180 s late it is 0.03 to 0.05 of the sphere and the line says `verdict=jump`.
- Cause: `SeamCrossingTracker.MeasureReaimed` goes back to the instant of the edge only on a launch that does not arrive later than its even step (`ArrivesLater`). That guard is meant for the target's edge, where the clock stands; it also holds at the start.
- Fix: ask it only at the edge of the target. FFL-27 crosses the edge at 1x and is not affected.

---

## ~~LOOP-LAUNCH-FROM-A-SLOW-PLANET~~: a looped launch from the ground of Moho leaves at an angle to its transfer [FILED 2026-12-24 from `moho-ground-kerbin-orbit`; FIXED 2026-12-24 (1.0.6); live-proven, lane FFL-27; mission loops, low]

- What the player saw: at the edge of Moho's space the ship stepped by one sphere and the path bent 30 to 141 degrees.
- Cause: the launch moved in whole days of the pad's planet, so that the climb fits the ground. Moho's day is 56 Kerbin days, so the launch was up to 28 of them from the best date, and the turn of the way out refused it (`launch-day`: the ship would stand at the edge for as long).
- Fix: where the day is too long to wait for, the launch time is the turn, as at a moon. The climb stays over its ground, which has turned by the launch hour, and everything drawn up to the edge turns with it. Of the hours up to 0.3 of a day from the best one, the launch takes the one whose path bends least (`Reaim/GroundLaunch.cs`, `MissionLoopUnitBuilder.GroundLaunch.cs`; `plan-reaim-moon-launch.md` 19). No wait at the edge, a launch at every window, and corners of 14 to 63 degrees over the first five. A corner over 90 degrees is refused.
- Not covered: a stop at a station or a moon of that planet, a dropped stage whose orbit cannot turn with the ship (the unit keeps whole days, `keeps whole days: reason=`), and a slow planet other than Moho in a recorded flight.
- Tests: `GroundLaunchTests`, `OrbitDepartureTurnEligibilityTests`, rows `moho-ground-kerbin-orbit` and `moho-base-kerbin-station` of the matrices. Lane: `FFL-27-moho-ground-kerbin-orbit`, green on its first flight (`2026-12-24_1446`). There the 31 hours of the first window took about 107 ms, once, when the loop was switched on; each later window is asked once and kept.

---

## LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT: a looped or supply ship stays docked at a middle station for as long as the player did [FILED 2026-12-24 from the situation tests; computed, not looked at in the game; mission loops and supply routes, low; OPEN]

- What the player sees: a ship that was docked for 60 hours before it flew on to the next station stays docked for 60 hours on every launch.
- Rule (section 15 of `route-and-loop-rules.md`): a loop stays about one lap of the station, a route 10 seconds; more only where the next station needs it.
- Size, loops: `havous-station-long-stay` 242,181 s, `slate-station-long-stay` 230,000 s, `kerbin-station-long-stay` 240,000 s (recorded: 216,000 s); `zore-three-stations` waits 226,772 s in orbit for its third station.
- Size, routes: `havous-station-long-stay` 11,791 s, `slate-station-long-stay` 6,250 s, `kerbin-station-long-stay` 5,360 s, `zore-three-stations` 26,519 s. A route already leaves out whole laps, so this is what is left.
- Rows: owner `S5Stay` (`plan-one-launch-planner.md` 4.3 item 6). Stops of a route in orbit are planned in ROUTE-DOCKED-TIME-IN-RUN; loops have no plan of their own yet.

---

## LANDING-FROM-ORBIT-WAITS-TOO-MANY-LAPS: a looped ship circles two to three laps before it lands, where one is enough [FILED 2026-12-24 from the situation tests; computed, not looked at in the game; mission loops, low; OPEN]

- What the player sees: a ship in a level low orbit flies the recorded laps again on every launch before it comes down.
- Rule (owner, 2026-12-23 23:15Z): from a level orbit it lands within one lap, on the first pass over the landing place.
- Size: `ervo-orbit-landing` 9,430 s (2.7 laps), `kerbin-orbit-landing` 4,780 s (2.4), `mun-orbit-landing` 5,470 s (2.0), `tekto-orbit-landing` 7,330 s (2.0). The landing place itself is met.
- Rows: owner `S5Landing` (`plan-one-launch-planner.md` 4.3 item 12).

---

## LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT: a looped trip home from Plock loses its path at the fourth launch [FILED 2026-12-24 from `plock-ground-kerbin-orbit`; computed, not looked at in the game; Outer Planets Mod and Minor Planets Expansion, low; OPEN]

- What the player sees: three launches, 24 years apart, are aimed. By the fourth Plock is much farther from the Sun than on the recorded date, the ship would need a path out of the Sun's system to be home in the recorded time, and the window falls back to the recorded path: 1,700 spheres off.
- Cause: the time of a trip is held within 6 to 20% of the recorded one, by how oval the TARGET's orbit is. The start is not looked at, and a trip that takes longer is not drawn later either: letting the start widen the band moves the jump from Plock to Kerbin and closes nothing.
- The rule it waited for is there (G7, 2026-12-24: within 20% of the flown time, at a limited price). What is left are windows without any path: two of the first five to Geito. In a trial they all had one when the loop had one window more between its launches.
- Rows: `OvalPlanet` in `OuterPlanetsMatrixTests` and in `MinorPlanetsMatrixTests`. In the second the TARGET is the odd one: Geito (stretched by 0.967, going round backwards). Crokslev is met at every launch since each window chooses its own path, and Ervo on the way there. The ways home from Geito and from Ervo miss Kerbin at their fifth launch (45 and 855 of its spheres) since a start from the ground leaves at the hour of its ground (#3719): that launch flies the recorded path, unaimed.

---

## ~~REAIM-LOW-BURN-DRAWN-OVER-THE-GROUND~~: at a target whose arrival is turned, a burn close over the ground is drawn hundreds of kilometres from the orbit [FILED 2026-12-24 from `kerbin-past-tekto-slate`; FIXED 2026-12-24 (1.0.6) with ROUTE-LOW-STATION-READS-AS-GROUND; computed, not looked at in the game; mission loops, medium]

- What the player saw: at the braking burn the ship jumped 1,230 km and back.
- Cause: a burn under the approach height was drawn over the ground (label Approach), while the orbits before and after it are turned.
- Fix: a low pass that no recording of the mission lands from turns with its orbits (`GhostPlaybackLogic.MeetsTheGround`).

---

## ~~MAP-ICON-ON-THE-RECORDED-TAIL~~: at fast warp the icon of a looped ship jumps as its burn away from a planet ends [FOUND by FFL-30 `2026-12-25_0333`, FIXED 2026-12-25 (1.0.6), computed on 436 loops and routes; FFL-30 green `2026-12-25_0418` at `190c490cf9`; map look, low]

- What the player saw: ship 16 of a loop from Moho to Eeloo, in the Tracking Station at 1000x. For a quarter of a second after its last sample the icon stood 2,193 km from its orbit line, then jumped onto it. At 1x a quarter of a second is too short to see. Every loop between planets whose way out is turned did it, one ship or many.
- Cause: for a quarter of a second after the line of the climb has gone the icon is placed by `GhostMapPlacementResolver`, not by the stock orbit. There `OnAimedOrbit` replaced the recorded samples with the orbit this launch flies and left the orbit after the last sample as recorded, 99 degrees off for that ship.
- Fix: the orbit after the last sample is read from the launch's own orbit too, the one the flight ghost, the line and the stock icon use.
- Tests: `MarkerMatrixTests` now also reads the placed icon, and looks at the start and the middle of the orbits after each piece's last sample (50 of 436 rows red before the fix); `GhostMapPlacementResolverTests`.

## ~~MAP-MARKER-OFF-THE-AIMED-COAST~~: over samples recorded on a coast that is aimed again, the map marker sits on the recorded path [FILED 2026-12-24 by the Outer Planets work, computed: 56 to 175 km off for Pol and Bop; FIXED 2026-12-24 (1.0.6), computed on 354 loops and routes, not looked at in the game; map look, low]

- What the player saw: where a ghost has no orbit icon (a small burn, or the few samples on the way between a planet and its moon), its marker stood on the path of the recorded flight. On a trip round the Sun that is up to the width of a planet's orbit away from the ship.
- Fix: `GhostMapPresence.AimedOrbitAt` gives the orbit the launch in the air flies at that time, and `GhostMapPlacementResolver.OnAimedOrbit` puts the marker on it in place of the recorded samples: the plain marker and each overlapping copy (on its own launch) in the flight map and the Tracking Station, and the stock icon's placement. A launch drawn as recorded, and a climb, burn or landing, read the samples as before.
- A second cause, stations at Bop and Ike the loop is not timed to: past an arrival timed for a moon the ship's later pieces read a relative stretch over the ground and turn it, the marker read the recorded stretch unturned (71 and 9 km off). The marker's turn-back now does the same (`LoopTurnBack.WithLaunchTurn`).
- Tests: `MarkerMatrixTests` holds the marker to the ship within 1 km at 60 instants of every row of the three situation matrices, as a loop and as a route; `GhostMapPlacementResolverTests`, `ReaimTurnedArrivalBurnTests`.

---

## ~~GHOST-FAST-ESCAPE-FROM-A-TINY-MOON~~: a ghost that leaves a very light moon fast is drawn thousands of kilometres off [FOUND by `MarkerMatrixTests` on `hale-ovok-eeloo` and FIXED 2026-12-24 (1.0.6); computed, not looked at in the game; ghosts, low]

- What the player saw: from the end of the burn to the edge of the moon's space (10 s at Hale of the Outer Planets Mod) the ghost ran along a straight line to the next planet's first sample, up to 19,000 km away.
- Cause: `TrajectoryMath.HasUsableOrbitSegmentElements` refused every orbit with a semi-major axis under 1 m. On an escape that is mu / v^2: 0.12 m at 2.1 km/s from Hale, on a path 18 km from its centre. Gilly needs 2.9 km/s for it.
- Fix: an open orbit is measured by its periapsis distance too. The row also loses its jump at Hale (EdgeJump 506 to 9.5 spheres).
- The same refusal hid ships at the lightest bodies of Minor Planets Expansion, coming and going: 0.89 m at Edas, 0.7 mm at Lint Mikey, also Geito, Kal and Flake (no ship and no line for 295 s at Edas). Held by the rows of `MinorPlanetsMatrixTests`; lanes OPM-10 and OPM-12.

---

## ~~MARKER-BESIDE-A-STATION-THAT-MOVED~~: beside a station that no longer stands where the recording left it, the map line, icon and marker of a looped ship are not at the ship [FILED 2026-12-24 from the same comparison; FIXED 2026-12-24 (1.0.6); map look, low]

- Was: the ship is drawn from the live station; the map read the recorded place, up to 1,485 km away (`kerbin-station-long-stay`, `mun-two-stations`, `duna-two-stations-recorded` and about 60 more rows; in the last seconds of an approach up to 15 km).
- Fix: `Ghost/BesideStationPaths.cs` puts each body-fixed sample of such a stretch where the flight scene draws the ship at that sample's time, and `GhostPlaybackLogic.DrawnRecording` hands every map surface that path, so line, icon and marker move together. The choice between the station and the ship's own path is one function for both scenes, `StationLeaveBlend.Settle`. It covers the docked and leaving stretches, the hand-over and final stretch of an approach (also one recorded against another station), copies, turned launches, and a route ship that waits in extra laps.
- A new path means a new line, so a path is kept while the station stays within 100 m of where the path has it; on an approach it moves with the 0.25 s steps of `ResolveStationApproachMapUT`.
- Tests: `MarkerMatrixTests` holds the marker to the ship within 1 km on every situation row, these stretches included now (the worst is under 300 m); `ReplayProbeTests.BesideAStationOfTheSameFlight_TheMarkerStandsWithTheGhost` reads 1,500 moments of three routes (500 m, was 18 km).
- Flown green 2026-12-25: LSD-25, the same minutes as LSD-24 seen from the Tracking Station (its dry run is `MarkerMatrixTests.Lane_Lsd25_SeesThePathBesideTheStation`).
- Left: the Space Center draws the recorded place, where no such ship is in sight.

---

## ~~LOOP-FROM-A-MOON-NOT-TIMED~~: looped flights from three kinds of moon to another planet leave without waiting for it [FILED 2026-12-24 from `minmus-ground-duna-orbit`, `ike-ground-kerbin-orbit`, `tekto-ground-kerbin-orbit`; FIXED 2026-12-24 (1.0.6); lanes FFL-7, FFL-8, FFL-17 and FFL-18 green; mission loops, medium]

- From the ground of a moon that turns, with no orbit before the transfer (Minmus): 293 spheres off at Duna. Fixed: only a window that does not turn needs an orbit to wait in, so the flight is timed when its windows turn (`MoonPadWait.WithoutParking`). `minmus-ground-duna-orbit` meets Minmus and Duna within 5 m on every launch.
- From a moon no turn carries along: a stretched orbit (Ike, Gilly, Bop, Pol, Outer Planets' Tekto), or a tilted one over ground a tilted turn would move. It launched on whole laps of the moon and jumped by one sphere at the planet's edge. Fixed: the way past the planet turns about the planet's pole, and each ship is aimed on the way from the moon's edge to the planet's by one course change (`Reaim/MoonLaunchAim.cs`, on `MoonBends` of todo MOON-TURN). Plan `plan-reaim-moon-launch.md` 18, rules file section 16.
- Three faults of the first build, found by 48 computed flights of 150 launches each: a third of the launches from Bop to Dres still jumped (their step at Bop's edge is up to 0.87 of the ship's speed, the limit was 0.75, now 1); a launch could lie 0.54 of a lap from its best day and overlap the one before it; a launch that keeps a whole lap lost the aimed way in of its landing.
- The map icon jumped away for one frame at a sphere's edge (FFL-17, 2026-12-24_1008): the recorder ends one orbit a physics frame before it starts the next, and the ship was drawn at the recorded samples in that hole. Older than this fix: every re-aimed launch had it at its planet's edge, and so did an aimed way back from a moon. The drawn orbits now meet there (`TrajectoryMath.CloseEdgeHoles`).
- Joined with PR 3655 (flights that end at such a moon): two computed flights do both (`ike-ground-gilly-orbit`, `bop-orbit-ike-landing`).
- Gilly's course change is up to 1,660 m/s, far above the limit of the flights to a moon. Why, and what was tried instead: rules file section 16.
- Rows: `ike-ground-kerbin-orbit` and five new flights (`ike-orbit-kerbin-landing`, `gilly-ground-kerbin-orbit`, `gilly-orbit-duna-orbit`, `bop-ground-kerbin-orbit`, `pol-orbit-kerbin-orbit`) read `Meets()`. `tekto-ground-kerbin-orbit` reads `Meets()` too, now that an orbit in a second row turns (PR 3657).
- A flight with a big burn round the Sun on the way is not aimed from such a moon (`it is aimed from its burn round the Sun`) and keeps its whole laps, with one `moon turn not eligible` line.
- The seam census counted a step in the ship's speed at the moon's edge as a jump when the game clock jumped past it; it now reads the two orbits where they meet too (`SeamCrossingTracker.MeasureReaimed`).

---

## OPM-MOON-OF-A-MOON-NOT-TIMED: looped flights to and from Tal, the moon of a moon of the Outer Planets Mod, miss it [FILED 2026-12-24 from `OuterPlanetsMatrixTests`; to Tal, from Tal to a moon of the same planet, and from Tal to another planet BUILT 2026-12-24 (1.0.6), no step at either moon; stations there OPEN; Outer Planets Mod, medium]

- BUILT, to Tal: a body belongs to a planet's system at any depth (`OrbitArrivalTurn.InDestinationSystem`; three places in `DestinationConstraintExtractor` and one in `MissionPeriodicity` looked one level up), so the wait at Urlum counts Wal and Tal. The two never come back together often enough for one fixed wait, so each launch searches for itself (`ArrivalHoldPlanner.TwoPeriods.cs`): Tal exactly, then whole rounds of Tal until Wal is as near as they bring it. `kerbin-tal-landing` meets Tal within 1 m on every launch; it was up to 43 of its spheres off. The same search runs for any two moons whose fixed wait is refused, when the time between two launches has room for it.
- BUILT, from Tal to a moon of the same planet: the launch schedule counts from the nearest body above that holds the whole trip (`MissionPeriodicity.ResolveMoonRootedFrameParent`), here Urlum with Tal, Wal and Polta. `tal-ground-polta-landing` meets all three within 0.262 of a sphere (it was 42); two of its launches lie 21 years apart. Both are the schedule of LOOP-MOON-TOUR-DRIFTS.
- BUILT, no wait and no step on the way in to Tal: the wait above left the ship standing at Urlum's edge and a step of up to 0.55 of Wal's sphere. The ship now arrives up to one lap of Wal later, and the way in is turned and aimed at both moons (`MoonOfAMoonArrivalAim`, one `MoonArrivalAim` for each; `docs/parsek-missions-design.md`, "Arrival at a moon of a moon"). `kerbin-tal-landing` meets both within 1 m, with corners up to 2.5 degrees and burns up to 12 m/s. A flight that cannot be aimed (a stop at a station, several moons) keeps the wait.
- Fixed on the way: a ship let go round Tal that leaves it after the others was taken for one that comes in to Wal from outside, so the whole flight was not aimed (`MoonTrip.ReadNear`); and the crossing census read a moon's edge at the next frame when the recorder's one-frame hole lies there, not at the edge (`SeamCrossingTracker.IsReadAtMoonEdge`).
- BUILT, from Tal to another planet: `ReaimClassifier.ClassifyMoonLaunch` reads the start one level deeper (`MoonLaunchShape.OuterMoon`; its planet is the outer moon's), and `MoonLaunchTiming` counts from two orbits (`MoonOrbits`): a launch is whole rounds of Tal after the first one, and among those within half a round of Wal from the best way home it takes the one that finds Wal nearest its place. `tal-ground-kerbin-orbit` was 306 spheres off at Kerbin; it now meets Kerbin on every launch and leaves Tal without a step.
- BUILT, the way out from Tal: no turn follows two rounds, so each ship is aimed twice, from Tal's edge to Wal's and from there to Urlum's (`MoonLaunchAim.Around`, plan-reaim-moon-launch.md 17), at the launch where the two course changes together cost least (up to 12.4 and 6.2 m/s). Both edges had a step (0.55 and one sphere); now none is above 3 m. The search follows every low sample down: the times that suit both moons come once per round of Tal and are shorter than its step. A second ship that leaves Tal later is aimed too.
- Supply routes at the bodies of the mod: a route between two stations round Tekto and one round Tal are computed and dock on every launch (`tekto-two-stations`, `tal-two-stations`). Lane OPM-2 flies the one round Tekto in the game (green `2026-12-24_1412`): two docks at the live station, the cargo counted. Lane OPM-3 flies one from Kerbin's launch pad to a station round Sarnus (`2026-12-25_0040`): two docks at the computed second, the cargo counted. A route from a station at another planet docks at the real station too since LOOP-STATIONS-OF-TWO-PLANETS (`OuterPlanetsStationDockTests`; the ship was 318 to 13,177 km off); its lane, OPM-4 (Jool to Sarnus), flies it in the game (green `2026-12-25_0530`): the ship leaves the real station, two docks at the live one, the cargo counted.
- OPEN, a flight from Tal that also touched the ground or the air of Wal: it is not aimed and keeps the steps at both edges.
- OPEN, a flight from a moon of one planet down to a moon of a moon of another: that end is refused (`air-or-ground-part-after-the-moon`), so it is not timed; no recorded or computed flight does it.
- OPEN, a station round Wal met on the way out from Tal: not timed, and not refused either.
- OPEN, a station round Tal: both moons are waited for, the station is not (a station round a moon is timed since 2026-12-24 where that one moon is all the arrival waits for, `MoonStationLock`; here it waits for two).
- Between Wal and Tal alone every rule is met; such a flight never leaves Wal, so Wal's own place is not waited for.
- Tests: `MoonOfAMoonTests`, `MoonLaunchAimTests`, `MoonArrivalAimTests`, `MoonArrivalRuleTests`, `OuterPlanetsMatrixTests`. Lanes: `FFL-6-opm-kerbin-tal-landing` (green on its first flight, `2026-12-24_0733`: clean at Tal on three launches; and again with a clean edge at Wal, `2026-12-24_1257`), `FFL-14-opm-tal-kerbin-orbit` (green on its first flight, `2026-12-24_0908`: clean at Tal and Kerbin; and again with clean edges at Wal and Urlum, `2026-12-24_1227`), `FFL-15-opm-tal-orbit-kerbin-orbit` (from an orbit round Tal, green on its first flight, `2026-12-24_1243`).

---

## ~~OPM-STOCK-NUMBERS-IN-LOOPS-AND-ROUTES~~: four places read a stock number or name where the Outer Planets Mod has another [FILED 2026-12-24 by code read; FIXED 2026-12-24 (1.0.6), two of them right as they are; Outer Planets Mod, low]

- `RouteAnalysisEngine.VisitBodyRadiusMeters` took a body's radius from the frozen stock table, so two docks at one base on a mod body were compared without a distance. It asks the running game for a body the table does not know.
- `OrbitDepartureTurn` turned a departure for days of up to 100,000 s; Plock's is 106,310 s. The longest day is now that number or as long as the ship coasts to the edge anyway (`LongestLaunchDay`; four days at Plock).
- Stays: `Recording/SplitRuleV4.Facts.cs` freezes Eeloo as a planet; with the mod it is a moon of Sarnus. That table belongs to split version 4 and may not change.
- Stays: `Missions/MissionStructureList.ScienceData.cs` writes "the Mun" with its article by name; display only.
- Checked and right: no other body name, no body count and no search limit in years stands in the way; launches to Plock are 66 to 67 years apart because two copies of one mission cannot be under way at once (planner step 7).

---

## ~~COLLECT-LOGS-IGNORES-THE-RUN-COPY~~: after a flight that does not pass, the harness collects from the dev KSP install instead of the flown one [FILED 2026-12-23 from MRW-14 `2026-12-23_1659`; FIXED 2026-12-24, branch `collect-logs-run-copy`; test harness, low]

- Cause: `run.py` hands `scripts/collect-logs.py --ksp-dir` a private copy of the run's logs and save. `find_ksp_dir` took a folder only when it holds `KSP_x64_Data/Managed/Assembly-CSharp.dll`, which that copy does not, so it went on to `KSPDIR` or the dev install: `ERROR: Save directory not found` when that has no save of the name (RACE-8 `2026-12-24_0207`, RCI-4 `2026-12-24_0217`, RDK-7 `2026-12-24_0216`), and the wrong logs with no error when it has one.
- Fix: a folder given with `--ksp-dir` is used as it is and an absent one is an error; `run.py` logs the script's last error line, not only its exit code. Tests: `CollectLogsReadsTheRunCopyTests` runs the real script on a copy beside a decoy install.
- A bundle of a red pipelined run made before the fix may hold the dev install's log: read that run's own `KSP.log` from the results archive.

---

## ~~MOON-STATION-DOCK-OFF-WITH-AN-OLD-RECORDING~~: a looped ship docks up to 1.2 km beside its Mun station [FILED 2026-12-24, FIXED 2026-12-25 (1.0.6), IR-5 and IR-18 flown green; loops and routes, low]

- Seen in the computed flights of `interbody-route-recorded` (tree `02382fcd`): the ship arrives on time to a second, and at the dock its ghost is 1.16 km from the real station.
- Cause: the flight is recorded the old way round, the station relative to the ship, so there is no approach to draw beside the real station (`StationApproachMode.TimingOnly`). The path is turned rigidly, and the real station is not exactly where the recording left it.
- Fix: the approach is turned round on replay and the last orbits round the Mun are aimed at the station (LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH, point 6). The ship closes in from about 100 m and docks 3.1 m from the station's centre, as recorded. The Mun route's docks moved to 87715966.41 and 87805824.82.

---

## STATION-GROUND-STATION: a flight from one station by the ground to another round the same body jumped up to 987 km [FILED and BUILT 2026-12-24 (1.0.6), found by the forged flight matrix; mission loops and supply routes, medium; lane FFL-41 green 2026-12-25]

- What the player saw: the loop was timed by nothing (`more-than-two-stations-to-meet`) and missed Station B by up to 1,220 km; the route waited for whole turns of the ground and jumped 170 to 987 km as it left Station A, and round Duna it missed B by 1,237 km.
- Built: row `ground-between-stations` of the launch table (`MissionLoopUnitBuilder.GroundBetweenStations.cs`). A launch stands on a pass of Station A over the recorded ground, so all of the flight up to the climb is flown over that ground and the landing is exact. After the climb the ship goes on round its first round, level orbit until B is in place (`LowOrbitLaunch` with a start station).
- To a B that is tilted or stretched, or without such an orbit, it stands on the ground until B passes as recorded (`GroundWaitLaunch`). A pass of A after which a later one reaches B as soon is left out: the ship waits docked. There is no other limit on the wait; when A hardly ever passes as recorded (more than 20 Kerbin years apart) the flight keeps the timing it had.
- BUILT after the reviews: two stations equally high (they were never left); two tilted stations (a launch about every 13 days round Kerbin while they line up, before years apart); a loop keeps searching past one search without a launch (it left out up to 1,000 days of them); passes that stay away are not asked for again (one question took two minutes).
- OPEN: a Station A that stands still over the ground, or nearly (its height within about 300 m of the synchronous orbit), keeps the timing it had: exact passes would be more than 20 Kerbin years apart, and leaving it a little beside its place jumps by its drift (180 km after half a year at 100 m). Before and after, a loop jumps up to 6,900 km there and a route lands 340 km beside its place. Proposed: turn the whole flight with Station A and let it wait in its low orbit before the landing, as a flight from a planet's edge does (`LandingAfterLaps`). A station a few km off that height is left once in 1 to 20 years, exactly.
- BUILT: a dropped stage in orbit is not drawn on a launch that waits on the ground, where it would turn with the ground (`LowOrbitCompanions.AddComesDown`); a probe left standing on the ground no longer ends the read of the way to the station (`StationPhaseLock.ComputeLeadSeconds`).
- OPEN, small: with another ship of the mission left in orbit during a wait on the ground, the flight keeps the timing it had (`another-ship-in-orbit`). A made-up route whose lander goes down while its ship stays up docks 5.5 km beside Station B on one launch of four and jumps 369 km, as before (`MotherShipTests`, "A Mun B"). Drawing that ship on its own orbit while the rest turns with the ground would lift it. A flight that parted from a ship by an undock no dock was recorded for is not read at all (`undock-without-recorded-dock`).
- On the made-up flights both stations, the landing and the lift-off are met within 2 m (`GroundBetweenStationsTests`, rows `*-station-ground-*station` of `ForgedMatrixTests`).
- OPEN, small: a Station A on a slightly stretched orbit passes the recorded place higher or lower (569 m at an eccentricity of 0.002), one tilted 10 degrees up to 870 m beside it. The ship steps by that much at the undock when nothing was recorded beside the station (LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP).
- OPEN: a landing after B, in a loop, ends its wait up to 4 km beside its way down when the last orbit is stretched (LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP). Laps flown before the landing are kept, however many (plan step 5.12).
- OPEN: not timed when the flight meets a third station or one of the two twice. FFL-41 flies it as a loop on a made-up flight round the Mun (no recorded flight has the shape); as a supply route it is proven by the made-up flights only. The simulator's "Today's game" flies such a trip since 2026-12-24.

---

## LONGER-LOW-ORBIT: a flight from the ground to a high, stretched or tilted station waits in the low orbit it flew [FILED and BUILT 2026-12-24 (1.0.6), owner 10:57Z "Yes, at any point"; loops and supply routes; lane FFL-40 green 2026-12-25]

- Built: `LowOrbitLaunch`, row `longer-low-orbit` of the launch table (`MissionLoopUnitBuilder.LowOrbit.cs`). The ship leaves its first round, level orbit up to a lap later than recorded, when the station is in place; from there the path is turned by one angle, and a landing after it waits for its ground (`LandingAfterLaps`). Taken only where it arrives sooner by more than a lap.
- Shared with a station round a moon (MOON-TURN, `MoonMeeting`): `LowOrbitMeeting`, `LowOrbitWait`, `LowOrbitCompanions`, the turned path (`LoopPathTurn.Between`, `LoopPathLaunch`) and the ladder chain that keeps the launches. The last coast is aimed at the station too (`StationApproachCoast`).
- A launch every 1.7 to 2.4 hours instead of every 6 to 33 on the made-up flights (`LowOrbitLaunchTests`, five rows of `ForgedMatrixTests`).
- Open: a flight that goes on to another station; a low orbit tilted by more than 2 degrees, which keeps its launches; another ship of the mission that burns or docks in orbit during the wait. FFL-40 flies a loop on the made-up high station (no recorded flight has the shape).

---

## MOON-TURN: a flight between a planet and its own moon launches whenever the two stand as recorded [FILED 2026-12-24; BUILT: untilted moons, lanes green; tilted and oval ones, lanes green; stations round the moon and the planet, both ways, lanes green]

- Built: `MoonTrip` (reads the flight), `MoonTurn` (the launch steps and what turns), `MissionLoopUnitBuilder.TimeByMoonTurn` (row `turned-to-moon` of the launch table, one timing for loops and routes), `LoopPathTurn` (the drawing in all four scenes). Plan `docs/dev/plans/plan-route-catch-up-hop.md` section 10. What qualifies is read from numbers: of stock the Mun, Laythe, Vall and Tylo, of Outer Planets Mod Slate, Polta, Wal and Tal.
- Built for tilted and oval moons (Minmus, Gilly, Bop, Pol, Ike; Outer Planets: Hale, Ovok, Eeloo, Tekto, Priax, Thatmo, Nissee): `MoonBends` / `MoonBend` aim the last coast before the moon, or the first one after it, at the recorded place on the edge of its space; `AimedCoast` and `MoonTurn.Drawing` hand the changed coast to all four scenes. Limit per burn: the change of plane plus 100 m/s (rules file section 16).
- Keeps its old windows, each with one `is not turned to a moon: <reason>` line: a landing on a moon whose ground turns by itself, a moon that all but hangs over the planet's ground (Karen), and a loop that flies several ships at once from orbit (Laythe, Tylo, Bop, Pol: one leaves in each of its windows).
- Built 2026-12-24, from the ground to a station round the moon (row `moon-station`, `MoonMeeting` and `LowOrbitWait`; plan section 11): the arrival is timed to the station and the rest, less than a lap, is waited out in the low orbit the ship flew first (owner, 2026-12-24 10:57Z). Loops and routes. `minmus-station-recorded` used to miss Minmus' edge by 0.06 to 0.23 of its space. A loop launch that has left keeps its time and its wait when the station is moved (LP-13's first flight, red). Lanes: new LP-13; LP-13, IR-5, IR-17, IR-18 and LP-8 green at their new times.
- Built 2026-12-24, both ends and both ways (`MoonWay`, `MoonLaunch`, `LoopPathLaunch`; plan section 11): a route that starts or ends at a station round the planet, the way home from a station round the moon or from its ground, and, where no low orbit was flown, a coast up to 5% longer or shorter (owner, 2026-12-24 10:57Z). Seven more route rows of the flight matrix read `Meets()`. A loop from a 1.0.5 save keeps its launches in the air too when its station is pushed. Found on the way: the map drew the last coast to a Kerbin station 100 to 290 km off (`LoopTurnBack.For(OrbitSegment)`, `MarkerMatrixTests`). FFL-63 green on its first flight (`2026-12-24_2357`, `cb949aa09`), LP-13 again (`2026-12-25_0016`). FFL-64's first flight was red on `parity-drift` alone: the line stood right, the check compared the rest of the longer coast with the whole recorded leg, which turns with the moon (`GhostMapPresence.PieceOfLegFlownAt`), and with an orbit the drive had not put on yet, in the one frame after a change of conics on one epoch (`MapRenderProbe.IsSeedNotDrivenYet`). Green on the corrected check: `2026-12-25_0115`.
- Built 2026-12-24, on the station loops (PR 3684) and the ground bases (PR 3686): a loop between a planet's station and one round its moon meets both, and a loop or route from a station round the planet to a base on the moon is timed to that station (to Minmus it waited 4 years or more). Eleven more rows of the flight matrices lost their gap. The same with a landing on the moon between the two stations (`kerbin-station-mun-ground-mun-station`, `kerbin-station-mun-ground-kerbin-station`, `mun-station-mun-ground-kerbin-station`, loops and routes; reported by the mother ship work as not timed and up to 512 km off). And a loop from a station round the planet to the moon, landing or not, and back to the same station (it was up to 1,450 km off at the dock; a route of it is refused, it delivers nothing; a route that brings its cargo to a base there and comes back to the station is timed the same way, `kerbin-station-mun-base-and-back` and `kerbin-station-minmus-base-and-back`). Found on the way and fixed before the merge: a ship on its way home to a station that was moved after it had left was drawn across to it, because the launch only told how late it was for the moon (`MoonMeeting.DocksAtHome`).
- Fixed 2026-12-25: a loop or route between a slow station and one round a moon with a short month never launched (`mracksis-station-flake-station`, Minor Planets Expansion). `MoonMeeting.TryReadLaunch` moved the launch by what the station was off and stopped after 8 steps, while the turned meeting point went on almost as fast as the station: each step took off only a sixth. The step now counts that in (`StationOverhead.CatchUp`).
- Open, rare: two steeply tilted stations line up only every few years (made up: Mun 800 km at 60 degrees to Kerbin 5000 km at 45 degrees, first launch after 12.1 years, the next 40.7 years later). The loop waits for them; the rule's limit, the closest launch of 20 years (rules file section 3), is not built here.
- Open: a station round the planet between two visits to the moon (`minmus-base-kerbin-station-and-back`) or on the way to it; a loop from a station round the moon to its planet, or only down to the moon's own ground, and back to the same station, and one from a planet's station to its ground and back (made up, steps up to 495 km and 1,410 km: `mun-station-mun-base-and-back`, `kerbin-station-kerbin-base-and-back`; a route of these docks exactly but waits until the ground fits, up to 431 Kerbin days between two launches at the Mun and 13 at Kerbin); from one station round a moon to its ground and on to another round the same moon (made up, Mun 50 and 200 km: the loop is not timed and steps up to 376 km, the route waits for whole periods, one launch in 30 days or more, and steps up to 453 km; taken by the one-launch planner, with the station to station launches); circling a moon until its own ground has come round, so a station and then a base on Minmus still misses the base. After a stay docked at a Mun station and a landing on the Mun the ship can step by up to 3 km as it leaves the station (`kerbin-ground-mun-station-base`: the stretch beside the station ends at a recording cut 10 s after the undock, so `StationLeaveBlend.TryFindHandOver` finds no place).
- The flight matrix and the dry lane runs did not try these launches until 2026-12-24: their world (`LoopWorld`) did not give the moons' orbits, so every flight kept its old windows. With the orbits and the aimed coasts in, twelve rows to and from the Mun and Minmus lost their gap and now read `Meets()`.
- Flown green 2026-12-24: V6M V6T V19M V19T V23M V23T TP-1 TP-2 TP-6 FW-5 FW-7 FW-11 FW-28 FW-38 GS-13 RCS-1. The tilted and oval moons, at `9ca735f8c`: V14M V7T V7W TP-3 V14T V15T green (`2026-12-24_0716` to `_0722`), and V7M at `4ff10a9a8` (`_0751`), no icon jump. V15M at `9a2f4f194` (`_0805`); FFL-5 at `4ff10a9a8` (`_0802`), Thatmo, which goes round backwards. Owed, the next time they fly anyway: FW-6 (green on main), GUI-17, WL-2 (a hold lane).

---

## ~~FAR-WATCH-LOOPED-DEBRIS-HELD-AT-END~~: a far watch of a looped mission's dropped stage stands at the end of its path at once [FILED 2026-12-23 from lane V3S `2026-12-23_1551`, FIXED 2026-12-24 (1.0.6), lane FW-39 green; far watch, low]

- Seen: the lane's watch took the dropped stage #3 of the loop; the follow read its clock as the game's (`playbackUT=169166328.84 endUT=66368967.29`) and held it at its end from the first tick, while the ghost flew on.
- Cause: `WatchModeController.ResolveWatchPlaybackUT` knew a mission member's clock and a recording's own loop. A dropped stage has neither: the engine draws it on its parent's clock (`TryUpdateLoopSyncedDebris`). The near watch's entry sync and the W list's body test read the same wrong clock.
- Fix: `GhostPlaybackEngine.TryResolveLoopRiderPlaybackUT` (`GhostPlaybackEngine.LoopRiderClock.cs`), built from the helpers the renderer now shares (shown part of the parent, copies per launch, span clock, fall after the mission's end); the ghost census asks it too and lost its own copy of the rule. Tests `FarWatchLoopedDebrisClockTests` compare it with the UT the renderer draws, on `duna3-landing-stock` too.
- Second half, found by FW-39's first flight (`2026-12-24_0304`): the watch ended 6 ms after it began (`left the loop unit`), because the two places that ask whether a watched row still loops looked at the stage, which is never a member. Both now ask `GhostPlaybackEngine.LoopClockOwnerOf` / `IsDrawnByALoop`: the looping parent answers for its stage, and the watch still ends when the parent leaves the loop.
- Reach: corrected 2026-12-24. The Recordings row's W button is off for a dropped stage (`RecordingsTableUI.IsWatchButtonEnabled`) and the W cycle passes over one, so the far watch reaches it only through the lanes' `FarWatch op=start rec=<recording id>`. Lane `FW-39-far-watch-looped-dropped-stage` (green `2026-12-24_0352`) uses it on the booster of a looped launch, `bdock-relative-recorded`.

---

## ~~ROUTE-GROUND-PAUSE-PER-DOCK: a ground stop with several docks waits 10 s at every dock, not once~~ [FILED 2026-12-23; BUILT 2026-12-24, PR #3617; supply routes and looped missions, low; no flight yet]

- Owner ruling 2026-12-19 (card): the pause of about 10 s comes once per ground stop (visit), not per dock. Step 2 of instant docks was built per dock, so a stop with three docks took about 30 s.
- ~~Fix:~~ `GroundDockPause.SecondsPerStop` (was `SecondsPerDock`) and `GroundDockPause.Stops`, read by loops (`MissionStayCuts`) and routes (`RouteStayCuts`): the stop's first dock keeps the 10 s, because the cargo arrives there; a first dock shorter than that leaves the rest to the next one; every later dock keeps 0.5 s (`TouchSeconds`). Not zero: a recording of a docked half ends or starts up to 0.06 s beside the dock or undock, and a cut may not run into it. The flight between the docks plays as recorded.
- One stop: every dock in a row of the same two ships at one place (100 m). A dock with another ship, or mining, in between starts a new stop, and so does any doubt (it only waits longer). Loops read it from the branch points (`MissionStayCuts.NumberStops`), routes from the cargo windows (`RouteVisits.IsSameStop`). Known difference: a third ship docking with the depot in between ends the stop for a loop; a route sees only its own ship's docks.
- Existing routes: a run under way on the per-dock run ends that way (`RouteStayCutPlan.PausingAtEveryDock`), then `RouteStaySwitch` moves the route to the shorter one. Loops save no plan and are planned again at the load.
- Open: no lane covers it. All committed fixtures were read again on 2026-12-24 and none docks the same two ships twice on the ground. The recording lane that would make one:
  - Host: a copy of `rover-relay-c-recorded` with rover C put at B's port, its Parsek data stripped. No mission script drives a rover: add one shaped like `harness/missions/boat1_water_taxi.py`, whose speed governor drives the wheels instead of the jets.
  - It docks C at B, takes 50 LiquidFuel, undocks, backs off 5 m straight and docks again, takes 50 more, undocks and drives to A (731 m away), docks there and gives the fuel. The transfers and undocks are the seam's `PartAction`, as in `station_pair_dock.py`.
  - Expected in the fixture: two docks with B in a row, then A. The route and the loop then wait 10 s at B once and 10 s at A.

---

## ~~LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING: a loop or route that flies extra laps before it docks, then lands on the same planet, comes down beside its recorded place~~ [FILED 2026-12-23; BUILT 2026-12-24, not flown in the game]

- What happened: everything recorded against the ground after changed laps was drawn turned with them (`ComputeScheduledBodyFixedShiftSeconds`), a landing included. On an authored flight (pad, laps at 100 km, dock, undock, orbit, landing) 343 km beside its place per lap, up to 2,740 km. A Mun landing after changed laps round Kerbin was turned the same way, by the Mun's own turn.
- Fix: `Missions/LandingAfterLaps.cs` + `MissionLoopUnitBuilder.KeepLandingInPlace`. At the end of the last whole orbit before the way down the launch holds its clock (the ladder's coast lead, `LoopInsert.Holds`) until the place where the way down begins is under the ship, within 2% of the orbit's radius; from there every scene draws points and orbits over the recorded ground (`GroundRestoredSeconds`, `ConicsTurnFromUT`). Laps that no wait makes good are not flown. A stay at a moon takes no shift. Contract: `docs/parsek-missions-design.md`.
- The wait ends on a pass that flies the way it was flown: within 5 degrees of the recorded course (`LandingWait.MaxTurnDegrees`). A tilted orbit also passes the place on the other half of its lap; ending there turned the ship by up to 53 degrees.
- A ship or stage left in one orbit that nothing meets again (a depot after the undock) does not forbid the wait: it goes round beside the ship and simply flies on (`LandingAfterLaps.PlaysOn`, `GhostPlaybackLogic.PlayOnLeadSeconds`). A two-station depot route keeps 132 launches in 1,000 days (16 when it was refused, 133 before). A base standing on the ground all the time is drawn on its place throughout (`LandingAfterLaps.Stands`).
- Launches with only their recorded laps, so rarer: no whole orbit after the laps or the last undock, no pass within 24 hours, landings at two bodies, something timed after the landing, a dock or undock in orbit after the landing (it was missed by up to 141 km), another ship beside the wait that burns, docks or comes down. Logged `landing after its laps: ...` (Mission).
- Dropped stages: one that comes down after the laps began, and came off before the wait, is not drawn by a launch that would bring it down beside its place, nor is one that cannot play on beside a wait (`MissionRelaunchSchedule.LeavesOutDroppedStage`; only the flight scene draws loop-synced debris).
- A route that ran on the old launch list keeps delivering: a cursor ahead of the new list comes down to its newest docked launch (`RouteOrchestrator.LowerCursorsAheadOfSchedule`, log `cursors were ahead of its launches`). Before, a route with cursor 39 on day 200 would have waited 2,332 days for its next delivery.
- A run in the air when the player updates is finished without the wait, and the launches after it wait (`MissionLoopUnitBuilder.HandOver.cs`, `IsTimedForItsLanding`). A supply route that already counts its launches from its own saved chain is not handed over: its run under way gets the wait.
- Left: the map line ahead jumps when the wait ends (LOOP-LANDING-WAIT-MAP-LINE-JUMPS). No recorded flight of the shape: a lane needs launch, dock, undock, at least one orbit on rails, landing at home, as a supply route.
- The wait stands 0.01 ms before the orbit's end (`LandingWait.HoldBeforeEndSeconds`, 1 ms at first): a frame in what is left of the orbit draws the ship where it was recorded, up to 1,400 km from where it waited.
- A dropped stage left on several orbits in one recording was turned with the ship's way down from its second orbit on; it now goes on round its own (`GhostPlaybackLogic.UnitConicsTurnFromUT`).
- Tests: `LandingAfterLapsTests`; `LandingAfterLapsLiveStationTests` (the whole loop build with a live station, a rebuild in mid-flight, dropped stages, a depot left in orbit).

---

## ~~ROUTE-DENSER-LAUNCH-LIST-OWES-OLD-LAUNCHES~~: a running route delivers launches that never flew when its launch list becomes denser [FILED from code and FIXED 2026-12-24 (1.0.6); routes with a launch list, low; unit tests only]

- Cause: a route's cursor on a launch list is a place in that list, with no note of which list. When a station's orbit changed and the list got more launches, the launch that was up stood at a later place and the catch-up delivered every place between at once. A change of game version was covered already by the hand-over, and a changed "every N loops" by ROUTE-INTERVAL-CHANGE-PAYS-A-RUN-AGAIN.
- Fix: each tick notes the launch that is up, its time, the last launch that has docked and its own time (`Route.CountedLaunch`, `CountedLaunchUT`, `CountedDock`, `CountedUntilUT`; additional saved keys of the same names, no format step). When the list differs up to that tick, `RouteOrchestrator.MoveCursorsOntoChangedSchedule` moves every cursor by the same number of places (`CaughtUpPlaceOnNewList`), a cursor of -1 (first run, nothing docked yet) too: launches that never flew are not owed, what was owed stays owed, a run in the air docks once, and every launch after that tick is owed, as after a time jump. The same launch moved by less than its flight to the first dock counts as the same one, as a station read anew moves it by seconds. A list with no launch yet leaves the note standing, and one still being searched is read when the search is done.
- The mirror case, found by a headless flight of a route whose station had moved, was worse: when the new list no longer holds the launches already flown, the cursor stayed on a place the next run has, and that run delivered nothing. The same move lowers it.
- A save without the keys keeps its cursors as they are, apart from those ahead of the list (`LowerCursorsAheadOfSchedule`).
- Tests: `RouteStationLadderTests.AListWithMoreLaunches_OwesWhatWasOwed`, `AListWithMoreLaunches_OwesNoneThatNeverFlew`, `AListThatChanges_PaysTheRunInTheAirOnce`, `AListWithNoLaunchForAWhile_LosesNoDock`, `AListThatChangesTwice_LosesNoDock`, `TheCaughtUpPlace_OwesTheRunInTheAirOnce`, `AListThatChangesBeforeTheSeed_MovesBothStopsOrNone`, `TheNotedLaunch_IsDroppedWithTheListItWasReadIn`. No lane: the one host that showed it (the route round Minmus with its station 60 degrees ahead after the first dock) keeps its launch list since PR 3677.

---

## LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP: a looped ship that waits in orbit for its landing place steps up to 14 km as its way down begins [FILED 2026-12-24 from the flight matrix with LONGER-LOW-ORBIT; computed, not looked at in the game; loops and supply routes, low; OPEN]

- Cause: `LandingWait` turns the way down about the planet's axis. That does not turn the tilt of the last orbit, 0.1 degrees for one flown level from the space center, so at the end of the wait the ship is beside its path: up to 2.3 km for one flown level (700 km from the planet's center), up to 14 km after a station on a tilted orbit (measured). The limit in the code is 2% of the orbit's radius (14 km). The landing itself is exact.
- Fix idea: take the step out over the first coast of the way down, as `StationApproachCoast` aims the last coast before a dock.
- Row: `LandingStep` in `ForgedMatrixTests` (`kerbin-ground-orbit-stretched-station-landing`, loop).

---

## ~~LOOP-LANDING-WAIT-MAP-LINE-JUMPS~~: the map line of a way down moves to its place only when the wait before it ends [FILED 2026-12-24, read from code; FIXED 2026-12-24 (1.0.6), branch `agent/project-thread-43jrfa`, computed, not looked at in the game; map and Tracking Station, visual, low]

- What happened: after changed laps a loop or route ship waits in its last orbit until its landing place is under it. Until the wait was over, the map line pieces ahead of it, on the way down, were drawn with the shift the ship had then, so beside the place; when the wait ended they jumped onto it.
- Fix: `GhostPlaybackLogic.ResolvePieceClock` gives the forward pass the instant such a piece is flown at (`LaunchTimings.ExtraSecondsToGroundPiece`: what is left of the wait). The piece's shift, its turn to the seam and the orbits of the way down are read there, so the line stands still in space from the last orbit on.
- Also fixed: the burn that leaves the last orbit was hung on the place where the recording left that orbit, in and after the wait. As that burn's seam the orbit now turns with the way down (`LoopTurnBack.ForSeamsOf`); the orbit's own line stays as recorded.
- Tests: `LandingAfterLapsTests.TheLineOfAWayDown_StandsStillFromTheLastOrbitOn`.

---

## ~~GHOST-ICON-OUT-ONE-FRAME-AT-BURN-END~~: a ghost's map icon and line are missing for one frame where a burn ends and the orbit begins [FILED 2026-12-23 from the log of WATCH-MAP-ZOOMS-OUT-AT-SOI; FIXED 2026-12-24 (1.0.6); map, visual, low]

- What the player saw: 17 times in an 11 minute rewatch, 26 to 120 ms each. The path had no leg there and the fallback marker was refused (`checkpoint-section`), so nothing drew the ghost.
- Cause: the decision of that frame is the orbit already. The stamp of the last burn frame stays fresh for `ShadowRenderDriver.SeedFreshnessFrames` (2) frames and the readers ask for it first, so `director-traced-path-suppress` still turned the stock line and icon off. The fixes of PR 3650 (icon at the edge) and PR 3663 (holes between orbits) are other causes.
- Fix: `ShadowRenderDriver.StampIntent`: a conic takes the traced stamp of the frames before it away. The other way round nothing has to go, since the traced stamp wins over an older seed.
- Tests: `ShadowRenderDriverTests.StampIntent_*`, at the very instant the orbit starts and a frame past it.

---

## ~~REWATCH-SPAWN-CHECK-ONE-SECOND-STALL~~: one frame of a rewatch took a second in the check whether a recording's ship should be spawned [FILED 2026-12-23 from lane MRW-15 `2026-12-23_1628`; seen once; CLOSED 2026-12-24: nothing in the check can take a second except writing its own log line, and such a write is now reported from 0.1 s]

Between that recording's leaf check line and the next one's there is no file read, node parse, reflection or contended lock, only in-memory lookups; the snapshot read comes before the line. Stock writes KSP.log on the same thread and flushes it every 20 lines, so a busy disk holds the game inside the leaf line's own write. The stall (985.5 ms) sat just under the 1 s limit of the `Log write stalled` line; the limit is now 0.1 s, so a repeat says so.

---

## ~~GHOST-STANDS-STILL-AT-A-SECTION-END~~: past a section's last sample the ghost stood still over the ground for up to 3 seconds, then jumped [FOUND 2026-12-24 with MarkerMatrixTests; FIXED 2026-12-24 (1.0.6); ghosts, low]

- What the player saw, in a loop and in a plain replay: far from a planet the ground swept the ghost sideways (up to 167 km near Jool), in low orbit it fell behind (5.3 km in `depot-route-recorded`, 7.6 km at Eve in `eve3-landing-stock`), then it jumped onto the next piece. The map marker went on and was right.
- Cause: an Absolute section borrowed one sample of the next one. It found none when an orbit checkpoint came next, and one still seconds before the section's end when the two overlapped. A re-aimed window also had no place for the ship in the hole of about a second between a section and the orbit after it.
- Fix: `ParsekFlightGhostPositioner.FramesPastSectionEnd` lends samples until the section's end is covered and, before an orbit, moves the last sample on as the recorded orbit moves (`TrackSection.recordedCheckpoints` keeps it on a piece turned for one launch, whose samples are not turned with its orbits); `ReaimedTrajectory.TryFindLandingTurnSection` gives a hole under 8 s to the section before it. Recordings do not change.
- Left: a recording's own last section still holds its last sample to its end (1 to 3 s in about 40 fixture recordings), and a stretch of 8 s or more without samples before an orbit is still held (one old debris recording, 22 s).
- Tests: `SectionEndFramesTests`; `MarkerMatrixTests` reads every such stretch of every row and holds the ship to the speed it came in with.

---

## ~~GHOST-TAIL-LEFTOVERS: places where a ghost could still vanish for a moment past a section's last sample~~ DONE 2026-12-24 (filed 2026-12-23 with GHOST-BLINKS-IN-RELATIVE-SECTION-TAIL; ghosts, map, low)

- The end of a recording, and a section followed by an orbit-only one: with no sample to draw towards, `DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam` carries the ghost on along the section's last stretch, for at most the 0.5 s the seam rule already allows.
- The map icon and the Space Center ask the same rule now (`RelativeEdgeSeamSamples`, read by `GhostMapPlacementResolver.Plan` and `ParsekKSC.SelectKscInterpolationFrames`). A longer hole still hides the ghost. Debris and probes recorded beside their parent keep their own rule (`IsOnAuthoredSectionSeam`).
- Tests: `ParentAnchoredSectionSeamTests` (the three `..._CarriesOnAlongTheLastStretch`, `MapIcon_IsPlacedAcrossTheSeam...`, `SpaceCenter_DrawsAForeignAnchoredSectionAcrossTheSeam` cells). No flight of its own: MRW-23 flies the flight-scene half.

---

## REWATCH-UNEXPLAINED-SHORT-STALLS: 63 stalls of 0.1 to 0.35 s in an 11 minute rewatch that no log line explains [FILED 2026-12-23 from the log of WATCH-MAP-ZOOMS-OUT-AT-SOI; cause unknown; the log names the side since 2026-12-24 (1.0.6); OPEN: read the next rewatch log; performance, low]

- Seen: about 4 to 5 a minute on the owner's modded install, with and without a test copy of KSP running (`logs/2026-12-23_1747_steam-duna-landing-rewatch` on his PC). The long freezes of that rewatch belong to other mods (Parallax, EVE, Scatterer).
- Read 2026-12-24: no periodic Parsek work that could cost 50 ms was found, but every slow-pass line started above these stalls (flags pass 250 ms, log write 1 s, frame gap 2 s).
- Built 2026-12-24: the `Frame gap:` line also reports a frame over 0.1 s that is at least 3 times the usual frame (one per 5 s, the rest counted), with the time `ParsekFlight` itself took (update, playback, late update, windows), and `Log write stalled` starts at 0.1 s.
- Left: read those lines in the next rewatch log. Large `parsekFlight` numbers name the Parsek part; small ones with no `Log write stalled` line and no slow ledger walk mean stock, another mod or the PC, and this closes.

---

## ~~FIREFLY-ON-GHOSTS: ghosts burn with Firefly's own flames, sparks, debris and smoke~~ DONE 2026-12-25 (1.0.6, PR 3701; owner request and ruling 2026-12-24)

- Owner, 2026-12-24: build "Flames, sparks and smoke", and "lets build it and see how it behaves, i like the long smoke trails; we can remove effects depending on speed of warp if needed; we're limited to 100x max in atmo anyway". Replaces the ruling of 2026-12-02 (stock-style flames on ghosts with Firefly) wherever Firefly is usable; the stock-style fire stays the fallback.
- Built: `GhostAeroFxRenderer.Firefly.cs` draws the installed Firefly 1.0.6's material and particle prefabs on the ghost's meshes, bound by reflection (`FireflyCompat.cs`), with its numbers in `GhostFireflyFx.cs`. `design-part-ghost-parity.md` "Firefly's flames on ghosts" has the design, `mod-compatibility-notes.md` the player's view.
- Found on the way: Firefly's flame shapes (`atmofx_envelope` meshes its patches and some part mods add to shuttle and Apollo parts) would show as a second hull on a ghost, because Firefly hides them on real vessels only. They are hidden on ghosts now.
- PP-73 flew green 2026-12-25 (a real ship beside its ghost, the smoke's life, the flame shapes): flames, sparks and smoke match in the picture.
- PP-76 flew green: one burning ghost costs about 0.5 ms a frame, four with full trails 2.0 to 2.6 ms, on the owner's PC. PP-75 flew green: no flame shape shows on the 75 Apollo parts.
- PP-74's pictures (`2026-12-25_0256`) match too. Found by its warp leg and fixed: at 25x the smoke stayed on the ghost for over 7 real seconds after the fire, because particles live by Unity's clock; it runs with the warp now, up to 10x.
- PP-74 flew green 2026-12-25 (`2026-12-25_0346`): the smoke is gone 0.9 to 1.0 s after the fire at 25x, 8.5 to 10.9 s after it at 1x.

---

## GHOST-HEAT-GLOW-LIGHTS-CABIN-WINDOWS: the windows of a mod pod shine white while its ghost burns [FILED 2026-12-25 from PP-73's pictures; ghost visuals, low; OPEN]

- What the player sees: during a replayed reentry the cabin windows of Bluedog's Apollo pod are lit bright white (`firefly-apollo-entry.png`). The same with stock-style flames, since the glow is older than Firefly's flames.
- Cause: the ghost's heat glow raises `_EmissiveColor`, and the pod's emissive map is its windows. Stock heats a hull through another property. Pods whose cabin light is a colour changer are left alone already (`DecideReentryGlowMaterial`).
- Proposed: glow such a material by its tint alone.

---

## GHOST-STOWED-LAMP-LENS-LIT: the lens of a folded lamp shines on its ghost [FILED 2026-12-25 from PP-75; ghost visuals, low; OPEN]

- What the player sees: Bluedog's Apollo EVA floodlight, folded and off, has a dark lens; its ghost's lens is white. Deployed it matches (PP-35).
- Cause: the part's one clip turns the arm and also drives the lens colour. A clip that moves transforms is left to the pose sampling (`skippedMovesTransforms=1`, `colorsWritten=0`), so the folded lens colour is never written and the ghost keeps the model's own. Not from Firefly.
- Proposed: write the colours of such a clip at rest too, and move them with the pose.

---

## ~~SPLIT-OFF-OPEN-FLAP-WRONG-SIDE: a flap already open on a ship that splits off and is flown at once could replay opened to the other side~~ DONE 2026-12-24 (taken over 2026-12-23 from PART-PACK-SUPPORT; ghosts, low)

Real: the first event list of a ship that splits off is a difference against its snapshot, and an open flap is no difference, so nothing named its side. `PartStateSeeder.AddUnrecordedSurfaceSides` now writes the signed deploy angle for every open flap or airbrake the recording has no event for yet. Test: `SurfaceDeployMotionTests.Promotion_OfASplitOffShip_WritesTheSideOfAnOpenSurface` (red without the call). Recordings made before keep the side the part's config names.

---

## FLIGHTS-OWED-BY-FINISHED-FIXES: finished fixes the game has not shown yet [FILED 2026-12-23 from the todo close-out; test flights only, low]

Each fix below is on main with unit tests, and no flight log archived 2026-12-10 to 2026-12-24 shows it at work (the last three days read again on 2026-12-24). None is known to be broken. The full entries are in `done/todo-and-known-bugs-v13.md` under the same ids. When a lane, or a player's log, shows the line, delete the row; a flight that contradicts one files a new entry.

| Fix | What to fly | Proof in KSP.log |
| --- | --- | --- |
| DOCK-MARK-SURVIVES-UNDONE-DOCK | lane DKN-8, first flight (stock-minimal, 2 to 3 min) | `OnLoad PlainRewind: ... vessel='DKN Tug' is no longer superseded by`, then `Tracking-station handoff spawned ... "DKN Tug"` |
| CUT-BRINGS-BACK-REMOVED-PARTS | lane EVA-25 written, owes its first flight (stock-minimal, about 5 min): on `eva2-lko-descent` engineer Bill goes out unrecorded, the recording starts on him, he takes two panels off the Kerbal X, and the ship falls through 70 km, where the commit cuts its recording. The earlier hand recipe (record the ship, then Bill goes out) would not show the fix: a ship recorded before the EVA writes the lost part as `Decoupled`, not `InventoryPartRemoved` (read from the code, `ForeignInventoryTransfer.Evaluate`) | `Seeded 1 removed part(s) at the cut` naming the second panel, and on the replay `[GhostPartEvents] apply family=InventoryPartRemoved` for it on both halves' ghosts |
| SAME-FRAME-SEPARATION-DROPPED | lane DKN-9, first flight (stock-minimal, 2 to 3 min) | `Feeding 1 unprocessed decouple capture(s) to coalescer (CreateSplitBranch:Undock)`, four recordings |
| SPAWN-BELOW-ZERO-ALTITUDE | lane TSS-4, first flight (stock-minimal, 2 to 3 min) | `Clamped altitude for LANDED spawn ... (Basin Lander)` with a negative `pqsTerrain`, the lander settles LANDED |
| MAP-COPY-BOOKKEEPING | lane FW-41, first flight (stock-minimal, 3 to 4 min; needs a DLL with `MapCamera recording=`) | `Planetarium camera retargeted off dying ghost ... before overlap-cycle-expired` as the copy ends, `protoGhosts=1` after it and `protoGhosts=0` once the loop is off |
| WATCH-MODE-EASE-SNAPS-ROLL | lane FW-40, first flight (stock-minimal, 2 to 3 min) | `Watch camera roll ease started: ... context=soi-turn farWatch=True` with `upStepDeg` under 3 |
| ABANDONED-STAGE-REALCHUTE-LOADED | lane ASR-11 written, owes its first flight (modded-realchute, 2 to 3 min; needs a DLL whose `PartAction button=chute` presses RealChute's button) | `RealChute read: ... source=loaded-reflection ... openModules=6`, then `reason=predictedTouchdown` for the booster |
| ROUTE-LONG-LAST-STAY-CUTS-HOP | lane RVR-31 written, owes its first flight (stock-minimal, about 2 min) | `MissionLoopUnit: mission='relay-c' ... spanDur=162.74`, `pickedUp=1 delivered=1` in one run |
| REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK | lane LCO-2 written, owes its first flight (stock-minimal, about 11 min) | `destination loiter re-timed for the landing at=<UT>, not the part over the ground of Dres before its cut` and `target parking orbit cut by`, no `drone follow target jumped kind=SameBody` |
| LOOPED-DOCK-LIVE-STATION | LSD-1 again (7 min; it now dumps the map just before and after its dock). LSD-2 is done: `speedFrom=SectionSamples` in `2026-12-22_2249` | `protoGhosts=0 ... markersDrawn=0` right after the dock, the icon on the station in the picture before it |

---

## ~~SECOND-LEVEL-RUNWAY-NAME-IS-NOT-A-LAUNCH-SITE~~: a plane standing on a career's second-level runway is not known to stand on a launch site [FILED 2026-12-23 from the measuring flight of RUNWAY-CIRCLE-MISSES-LOWER-LEVEL-START-SPOTS; name measured; FIXED 2026-12-24 (1.0.6), branch `agent/project-thread-43jrfa`, not flown; supply routes, career, low]

- Measured (`2026-12-23_1141`, stock-minimal): a ship rolled out on the second level of the Runway has `landedAt = KSC_Runway_09`; on the first and third level it is `Runway`. `LaunchSiteRegistry.StockNames` knows only `Runway`, so a plane that read LANDED there (after a revert or a reload) got no launch site and its flight did not count as starting at the Space Center.
- Fix: `LaunchSiteRegistry.StockSiteOfLandedAt` reads every `KSC_Runway*` ground tag as `Runway`, the way stock's own `MiniBiome.ConvertTagtoLandedAt` does. Tests: `LaunchSiteFollowupTests`.

---

## HARNESS-LANE-BOOT-COST: every lane pays about 60 s outside its own work [FILED 2026-12-21; three parts built and flown 2026-12-22, no tier uses the shared boot yet; test harness, medium]

- Measured (December 2026 runs): KSP boot 31 s, each verifier `dotnet test` 18 s, an injected or ledger-seeded lane 15 to 19 s more before launch.
- Built: kRPC's documentation XML hidden for the boot (`harness/lib/krpcdocs.py`, expected 4 s a boot); the three `dotnet test` scripts discover only the class they run (`PARSEK_TEST_ONLY_CLASS`); several lanes in one KSP process behind `run.py --shared-boot`, default off (`harness/lib/sharedboot.py`).
- Also fixed there: a verifier script whose test filter matched nothing exited 0 and read as a pass; the scripts now fail on it.
- Flown 2026-12-22 on the PC, two other KSPs running: the analyzer and log verifiers took 8.5 s and 8.2 s (18.0 and 17.4 in December). Eight lanes in one KSP all PASS in both orders, with the same recording counts shared and alone and no leak suspect: 317 s and 258 s of wall, 16 to 26 s for a lane that joins the running KSP against 59 to 102 s alone. KSP's working set peaked at 3.96 GB with no steady growth.
- The first try timed out on 9 of 14 menu returns. The menu was up in about 1 s, but its "main menu settled" line, where the harness cuts KSP.log, stayed in stock's write buffer; the seam now flushes the log at that line.
- By design VN-7 flies again alone when an earlier lane of the boot printed a line it forbids.
- Owed: a boot time on a quiet PC, then a wider shared-boot flight over the eligible lanes (`docs/dev/plans/plan-harness-shared-boot.md` section 8) before a tier uses the flag.

---

## LANE-REVIEW-LEFTOVERS: small items the 2026-12-22 lane review left [FILED 2026-12-23; OPEN: six report-only save blocks; test lanes, low]

- Done 2026-12-24: the census lanes GUI-9 (`2026-12-24_1208`) and GUI-10 (`2026-12-24_1211`) are green at `windows=13` and MRW-6 is green (`2026-12-24_1157`); 23 save blocks of 17 lanes gate now, each off two matching runs named in its spec (green, except that SPL-1's `2026-12-22_2117` was red on its recording count alone).
- Left, report-only: DBR-1, LFH-1 and PHC-0 have one green reading each; the structure blocks of ASR-3, ASR-4 and ASR-8 were last read before split rule 4. Compare `observed` in the next green result with the block, then set `gating = true` and add the lane to `ARMED_ALLOWLIST`. No flight of their own is needed.
- The results archive misses some flights: about 35 `.<runId>.archive-tmp` folders since 5 December are copies whose rename Windows refused. `run.py` now tries six times; `archive_results.py --from <results>` copies an older run in.
- Boot sharing between batch lanes is HARNESS-LANE-BOOT-COST.

---

## PARTPARITY-SETTLE-LOOPING-ANIMATION: a part whose animation never stops holds its whole sweep wave for 5 s [part parity sweeps, test speed, low; OPEN: PP-1 owes one flight]

- An animation held at speed 0 no longer waits (`PartParityAnimationHold`, `design-part-ghost-parity.md` 4.1). Flown on 2026-12-25 by PP-3 (`2026-12-25_0436`: `heldReleases` 4 to 8, probe `cases=4 released=2 wrong=0 maxCoverageDelta=1 maxShapeDelta=0 maxColorDelta=198 rendererDiffers=0`) and PP-7 (`2026-12-25_0447`: `heldReleases` 3 to 6, probe `cases=2 released=2 wrong=0 maxCoverageDelta=10 maxShapeDelta=0 maxColorDelta=0 rendererDiffers=0`), both PASS with `gate=ok`.
- Owed, stock-minimal, one flight: PP-1 (about 11 minutes). It must PASS with `gate=ok` against its baseline, show `heldReleases=` above 0 on the wave lines, and log `settle probe step label=<label>: cases= released= wrong= max...Delta= rendererDiffers=`.
- Then: with `wrong=0`, `rendererDiffers=0` and deltas inside the drift tolerances on all three, let the settle end on a look unchanged for 0.2 s; else keep the 5 s cap. Either way take `settleProbe` out of the three specs and close this.

---

## DESIGN-REVIEW-2026-12-23: the review of the design docs and gameplay rules, and what it filed [FILED 2026-12-23 on the owner's request; tracking entry, PAUSED by the owner 2026-12-23: 20 bugs and the full-station rule FIXED and merged; every open rule NEEDS THE OWNER'S DECISION, see `docs/dev/plans/plan-design-review-2026-12-23.md`]

- Every design doc was read against main 141c21762 as a player would live it, and each finding was checked a second time at e771fcc79 by a reviewer who did not write it. All by reading, the stock side in the decompiled game; nothing was flown. The docs that no longer matched were corrected in the same change. Write-ups and second checks: project files, `design-review-2026-12-23/` (`findings/`, `verify/`; `verify/` wins where they differ). Ids below are theirs. Paths are under `Source/Parsek`.
- Decided or known already, do not file again: a landed depot replaced by a newer ship (S7-G6), the Log follows the loop checkboxes (S9-G5), no ghost switch in Basic (S12-G2), reserved money cannot pay for the same upgrade earlier (S3-G4) nor for a launch after a rewind, also when the timeline could repay it (S3-G3; owner ruling 2026-12-23: no purchase or launch takes funds below 0), and the price of a rolled-out ship that a rewind removes stays charged (X2-G3: a saved purchase is never taken off the timeline).

Bugs: the game does not do what a ruling or a doc promises

- Career and crew
  - X2-G1: a Re-Fly can save a kerbal who has already flown again, so he is in two places and the later ship comes back with an empty seat. The 2026-11-30 seal is built for vessels only (`Rewind/SlotInteractionSeal.cs`). Not built with the bugs: the 2026-11-30 ruling names contacts only, so sealing on "has flown again" is the owner's to decide.
- World and spawning
  - S2-G2, second half: a lander whose spot is taken near the player is not placed at all (its path is too short to walk back). Side step instead. Not built with the bugs: it is the same placement function and the same rulings (2026-09-23, 2026-10-01) as the base-module question under Rules, so it waits for that answer.
- Routes and loops
- Messages, watch and Profile

Left by bugs that are fixed and archived (small)
- S4-G5: the crew shown in the Missions window and the Mission Profile still names the owner, not the stand-in; the names must be handed to the mission model, which may not read the crew module.
- S3-G1: a lab visit the player discards by hand, or flies with nothing recording, is still paid again after a rewind.
- S2-G1: partial damage (recorder design 12.9.6) and the crew holds of the lost base; a base whose last piece is destroyed in a later stay in flight is not written as lost, and a put-back one can then come back beside its piece; the recovery and termination rows find a put-back copy only while its spawn pid is known.
- S14-G1: a rescue pod with missing parts is dropped from its hold.
- S1-G1: a lone kerbal on EVA flown again from the Tracking Station still starts no recording.
- X1-G1: a route already stopped before the rewind stays stopped; the message when a surface end's own ship is back still says "X not found, now delivering to X"; a looped mission may still say its station is gone while it is held.
- S12-G5: "Recording discarded - idle on pad" can still be lost.
- S11-G2: a hop of over 3 s, likely in low gravity, still takes the Drive rows on both sides of it.
- S8-G2, second half, needs the owner's decision (plan row 32): a linked route still waits for a partner that is held by a full or empty station.
- S7-G1: no committed fixture has a stop that receives stored parts only; no lane pauses a route between two stops.

Flights for the bugs fixed on 2026-12-23 (the others are proven by unit tests)

- Proven in the game 2026-12-23, build 37e191239d: S1-G1 and S14-G1 (CI-13's first act), S3-G1 (LAB-15), S6-G1 (MRW-4), S9-G4 (LF-2), S12-G5's losses line (CL-4; the supply route offer half is unit-tested only). LAB-5, LAB-11, MINE-5a and MINE-15, which switch off the auto-record S1-G1 restored, are green.
- S2-G1: PROVEN 2026-12-23, CI-13 `2026-12-23_0700`. No lane finds the lost ship in a save that holds an older copy of it (`Destroyed ship found by its recording`), nor a base that loses its last piece.
- S12-G1: PROVEN 2026-12-23, SPW-2 `2026-12-23_0705`: after the rewind the orbiting ship's own craft is launched again, `... suppression lifted ... (otherLaunchesOfCraft=1)`, and the first ship still comes back at Duna.
- S10-G1: PROVEN 2026-12-23, W1 `2026-12-23_0756`: the near watch's input lock holds the wheels' throttle and steering.
- X2-G2: PROVEN 2026-12-23, RW-5 `2026-12-23_0623` with one more launch and recovery before its rewind; the `Rewind:`, `Re-Fly:` and `DiscardReFly:` `launch counter` lines each keep the higher number.
- X1-G1: PROVEN 2026-12-23, `IR-15-route-end-held-for-saved-flight` `2026-12-23_0858` (the route's destination is flown, committed and rewound; the run that comes due is held with the date, the next one delivers), after `_0846` was red on a real miss. RS-2, whose depot and silo are now found by their link rows, is green (`2026-12-23_0841`). The same in orbit has no lane.
- S4-G1: PROVEN 2026-12-23, `RW-29-standin-retired-dismissed-across-rewind` `2026-12-23_0918`: the stand-in's flight is filed under him and its recovery ends his booking, not the original kerbal's. S4-G4 and S4-G5 have unit tests only.

Rules: the game does what was decided; the owner chooses. NONE of the open ones below is approved. The numbered questions, with today's behaviour, the proposed rule, what speaks against it and the code it touches, are in `docs/dev/plans/plan-design-review-2026-12-23.md` (38 items, X2-G1 and the second half of S2-G2 included); write his answers there and here.

- X1-G2 a rewind empties tanks routes had filled; S2-G3 time jumps make no ore, fuel or lab science for ships that are really there (a ship that appears during the jump keeps the ruling of 2026-10-17); S5-G1 a cargo flight is not offered while its tanker could be re-flown; S5-G2 your own ship is listed as left behind after a station visit; S9-G1 a loop starts with 20 copies; S9-G2 flying a looped ship again stretches its loop; X1-G3 and X1-G4 alarms across rewinds and jumps; S11-G1 a docked trip is one "Docked" section; S4-G2 and X1-G5 when a stand-in is given and at what level; S7-G2 a route comes back paused; S2-G2 base modules moved 15 m apart; S14-G2 ghost kerbals do not move their limbs; S8-G5 closed tanks; S6-G2 a revert after a test teleport stays off the timeline.
- Low: S1-G2, S2-G4, S4-G3, S5-G4, S5-G7, S8-G4, S9-G3 (the typed period of a window-locked loop cannot be edited), S8-G6 (one drift limit for both checks), S10-G3, S11-G6, S15-G1, X1-G6, X2-G4.

Texts, small: S2-G6, S4-G6, S5-G5, S5-G8, S6-G3, S7-G4, S9-G7, S10-G2, S11-G4, S11-G5, S12-G3, S12-G4, S12-G6 (red only), S13-G1, S13-G2.

---

## PROJECT-REVIEW-2026-12-22: the whole-project review and what it filed [FILED 2026-12-22 on the owner's request; tracking entry, OPEN until the small items are done or dropped]

- 28 areas were read at main 43cb1a1 and the serious findings checked again, many with a failing headless test. Nothing was flown, no fix was built. The write-ups (`findings/`), the second checks (`verify/`, they win where the two differ) and one failing-test patch per tested id are kept on the owner's PC in `docs/handoff/done/project-review-2026-12-22/`. "Test `X`" below is `verify/X.patch`, which fails on main. Paths are under `Source/Parsek`, line numbers are about, at 43cb1a1.
- Filed as entries: CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI, DOCK-MARK-SURVIVES-UNDONE-DOCK, CLAW-GRAB-OF-HEAVIER-SHIP-NOT-RECORDED, TWO-OTHER-SHIPS-DOCK-ENDS-RECORDING, BG-RELATIVE-FRAME-LOST-AT-ENV-CHANGE, LEFT-SHIP-CRASH-PREDICTED-LATE, SAVE-LOCKED-FILE-DROPS-FLIGHT, LOAD-UNREADABLE-FILE-DROPS-RECORDING, FOLDER-NAME-DOUBLE-SLASH, REFLY-DIALOG-ESC-LOCKS-CONTROLS, MERGE-DIALOG-ESC-EMPTIES-VESSEL-IDS, TS-FLY-SKIPS-SCENE-SETUP, LOOK-AT-SHIP-STOPS-ITS-RECORDING, FLY-INTENT-EXPIRES-ON-SLOW-LOAD, SPAWN-BELOW-ZERO-ALTITUDE, CREWLESS-EVA-SPAWN, SPAWN-BOX-IGNORES-ROTATION, ROUTE-SHORT-PART-PICKUP, LOOP-TIMED-FROM-REPLACED-ATTEMPT, SPLIT-FILES-FALSE-VESSEL-BUILD, ONE-DEATH-PENALTY-PER-FLIGHT, PRE-PARSEK-SCIENCE-FORGOTTEN, CLEANUP-RECOVERY-PAYS-PLAYER, CONTRACT-CLOSE-SKIPS-CLEANUP, WARP-LOSES-DEADLINE-PENALTY, REWIND-LOSES-OPEN-CREW-XP, REWATCH-COPY-EDGE-CASES, MISSING-MOD-DISABLES-REWIND-POINT, REWIND-SAVES-REREAD-EACH-MINUTE, CONTRACT-SNAPSHOTS-LEFT-BEHIND, REWIND-FAILURE-LEFTOVERS, SECOND-REFLY-SHOWS-FIRST-ATTEMPT, DATE-LINE-LONGITUDE-AVERAGED, CUT-BRINGS-BACK-REMOVED-PARTS, EDIT-FIELD-CLICK-AWAY, LOGISTICS-LOCKS-CAMERA, TIMELINE-ROWS-NOT-FOUND, PLAYER-TEXTS-DEVELOPER-WORDS, WATCH-CAMERA-ON-NEWEST-COPY, MAP-COPY-BOOKKEEPING, MAP-COPIES-ON-NEWEST-ORBIT, REAIM-MAP-LEG-TURN-LEFTOVERS, TS-MARKER-CLICK-DOES-NOT-FOCUS, LOOP-RESET-KEEPS-OLD-COLOURS, PER-FRAME-COSTS-2026-12-22, RECORDINGS-WINDOW-SLOW-REFLY.
- Wrong or intended, do not file again: REC1-4 (stock puts the saved throttle back at unpack), GUI-10 (a refused jump says nothing: the no-message-for-a-no-op rule), REC4-5's player impact (no reader shows it; `RecordingFinalizationCacheApplier.cs` 797 is worth a test). Already accepted: REC2-4 (see PART-ACTION-RECORDING-COVERAGE).
- Correction to LAUNCH-SITE-WOUND-LONGITUDE (done v12, a frozen file): the 2,686 fixture longitudes "outside 180" are metres of Relative sections, not degrees; no wound longitude is known. Its wrap is harmless; do not extend it.

Closed 2026-12-23, the reasons and tests are in `done/todo-and-known-bugs-v13.md` under this id: PAT-2, PAT-5, SCN-5, GPE1-4, GPE2-3, MAP1-6, MAP2-5 and GAP4-1 fixed (PAT-5: `S0.14` drives that switch and must stay green); LED2-5, LED2-6, REC1-2, SCN-4, RWD2-5, GPE2-4, REC2-7, PERF-8, REC1-3, FLT-5, GUI-7 and PERF-4 not worth it.

Closed 2026-12-24: GPE1-7 (the loop-anchor walk of a debris ghost allocates nothing per frame) and GUI-14 (a typed loop period no longer lands on another recording when the rows move) fixed; the eight route findings LOG1-1 to LOG1-4 and LOG2-1 to LOG2-4 fixed by the supply route PRs, each with its own archived entry; SCN-2 (a throw in an in-session load skips the restore loop) not worth it, no input that throws there is known; REC1-5 seen in the game (`Recording started on rails on the surface (sit=LANDED)` right after a save was loaded, QL-4 `2026-12-24_1213`).

Small items, listed only here ("once" = read once, not checked again):

- Left by small items that are fixed and archived
  - Engine burns across a recording seam (GAP3-1): split rule 4's `EngineFirings` keeps its unstable sort, which is frozen; it waits for a rule version 5.
  - Flights owed: FLT-2 (F5 while a kerbal holds a part, F9; `Held part: released` with `reason=quickload-resume`; lane EVA-26 written, owes its first flight, about 2 min); REC2-3 (a collision in which both ships shed pieces; `piece already recorded by the same separation` or `came off another vessel`) and REC2-5 (crash a background ship near you; `small crash fragment not recorded`): lane COL-1 written for both, owes its first flight, stock-minimal, about 3 min; REC2-6 (lane DKN-10 written, owes its first flight, about 5 min; `Parent continuation snapshot: ... hasSnapshot=true` and `Ghost built: N/28 parts with visuals` in the rewatch); SCN-1 (lane CI-15 written, owes its first flight, about 5 minutes: Rewind-to-Launch with a claimed ship, then a Re-Fly, `Rewind-save copies dropped: ... reason=refly-start` and ghost `from=despawn`; `Rewind-save copies dropped` itself was seen on cold loads, MRW-21 `2026-12-23_0158`); PAT-4 (lane KSG-1 written, owes its first flight, stock-minimal, about 2 min; one `its build made no ghost` line over several laps); GPE2-5 (lane KSG-2 written, owes its first flight, about 4 min; needs a DLL with the in-game category `OneFailingRecording`, whose summary line per scene is the proof).
- Windows and upkeep
  - From GUI-14: the 26 px period field of a looped mission needs a look in the game; `RecordingsTableUI.ScrollToRecording` has only test callers and goes with the dead code.
  - ARC-3 (once): the old flight preview can never start; see DEAD-CODE-TEST-ONLY-METHODS-PARKED. ARC-4 (once): this file and `autotest-status.md` need a scripted rotation. Refactors: `findings/ARC.md`.

---

## ~~LOOP-TIMED-FROM-REPLACED-ATTEMPT~~: after a Re-Fly the loop timing, the Missions tab and the Mission Log still use the replaced attempt [FILED 2026-12-22 from the project review, findings MIS-1 and MIS-2; FIXED 2026-12-24 (1.0.6), lane LX-3 green; missions, low-medium]

- What: a looped mission waits for minutes when the lost attempt was the longest part. The tab still says Destroyed; the log shows a second Launch and the old crash.
- Cause: `MissionLoopUnitBuilder.ComputeTrimmedMemberWindows`, `MissionStructureBuilder.Build` and `MissionEventDigest` (about 181, 408) do not drop superseded recordings.
- Proof: tests `MIS-1`, `MIS-2` (fixture `refly-split-crewed-merged`).
- Fix: one filter step, `MissionCountingFlight`, built from the raw structure and the merged supersede rows (the predicate playback hides by; a running Re-Fly has no row, so it changes nothing before its merge). The loop takes its members and riders from it and is timed by it, and the rows of a looping tree are in `BuildSignature` (a tree no row touches keeps its signature). The Missions tab, the Log and the digest read the same step and show one `Flown again from here` where the new attempt starts. `MissionStructureBuilder.Build` and every interval key stay raw, so saved unticked boxes and route keys keep their meaning. A probe or lander that left the replaced attempt and was not flown again stays in the mission.
- Routes: a route whose loop gets a shorter interval this way owes no launch the new clock would have flown since its last delivery (`RouteLoopClock.OldestCursorAfterClockChange`; before it, such a route was paid for all of them at once on the first load).
- Tests: `MissionCountingFlightTests`, `MissionReflownFixtureTests`. Lane `LX-3-loop-after-merged-refly` (on `refly-split-crewed-merged`, green `2026-12-24_0349`) plays one loop run past the re-flight; `ReflightLoopLaneSpecTests` checks its numbers and patterns against the real loop unit.
- Left: `LOOP-PARTNER-REFLOWN-NOT-FOLLOWED`.

---

## ~~LOOP-PARTNER-REFLOWN-NOT-FOLLOWED~~: a looped mission that takes a docked partner along does not show the partner's re-flown part [FILED 2026-12-24 while fixing LOOP-TIMED-FROM-REPLACED-ATTEMPT, read in the code; FIXED 2026-12-24 (1.0.6), branch `agent/project-thread-43jrfa`, not flown; missions, low]

- What: with a `Docked partner:` row ticked, a part of the partner's flight that was flown again was left out of the loop and the new attempt was not added, so the partner's ghost was missing for that stretch.
- Fix: `MissionCrossTreeDock` walks the partner's flight that counts (`PartnerTreeView` over `MissionCountingFlight`), and where a leg was flown again it goes on with the new attempt. The row in the Missions window reads the same view. The keys a mission stores stay the raw ones, and `MissionStore.ReconcileSelections` keeps the keys of both shapes, so a mission saved before the Re-Fly loses no tick. Tests: `MissionCrossTreeDockTests`, `MissionStoreCrossTreeTests`.
- The Mission Profile's "Docked / Undocked by another mission" rows read the same flight (`MissionProfileLineBuilder.AddOtherMissionDocks`): the undock of the new attempt, and no dock of a flight that was flown again from before it.

---

## ~~DMAGIC-ASTEROID-CORRECTION-UNTAGGED~~: DMagic's asteroid science correction is a fixed row no flight owns [FILED 2026-12-22 from reading the mod and the ledger for DMAGIC-SCIENCE-REPLAY; FIXED 2026-12-24 (1.0.6); mods, ledger, low; unit tests only]

- What the mod does: `DMagic.Scenario.DMRecoveryWatcher.RecoveryWatcher` (Space Center and Tracking Station) hears `OnScienceRecieved` and, for a subject on its asteroid list, calls `AddScience(-(sci - DMScience), ScienceTransmission)`, so science goes down or up inside stock's award.
- The gap: Parsek filed the difference as an untagged `StockPoolAdjustment` that never changed. When a Re-Fly replaced the flight, or a rewind and an earlier flight left the award less than it paid, the award shrank and the correction did not, so science was lost (or left behind).
- Fix: `Patches/DMagicScienceCorrectionPatch.cs` opens a correction scope with the subject around the mod's handler. The recorder files the query's own science input as a strategy-shaped science row with the award as its cause, the award's flight as its owner and `awardCorrection = True`, so the existing conversion-leg walk scales it with the award and a Re-Fly retires both. Its ScienceChanged event is dropped: when the mod's handler ran before Parsek's it cleared the award's capture. Works in both handler orders and both signs. A mod that changes the handler's shape logs one warning and falls back to the old adjustment.
- Tests: `ScienceAwardCorrectionTests`; `StockPoolReferenceTests.AModsScienceCorrectionInsideTheAward_IsFiledOnce_InEitherHandlerOrder` still covers a correction no hook names.

---

## ~~STATION-APPROACH-RUNTIME-DROPPED-BY-REBUILD~~: a loop rebuild 5 s before a looped dock drops the approach's memory although the approach reads the same [FILED 2026-12-22 from lane LSD-11 `2026-12-22_0045`, FIXED 2026-12-24 (1.0.6), LSD-11 re-flight owed; low; looped replays]

The plan lines before and after print the same values and still `dropped 1`: the ship's stretch started again, the dock line's `maxSeamJump=` restarted at 0, and a station lost earlier in that cycle would have been trusted again. The place the ship is drawn never moved.

Cause: `rampStart`. The lead is cut at one lap of the LIVE station (LSD-11: 7916.2 less 1894.1 s), and when the warp ends the station beside the player loads and its physics moves that lap by thousandths to hundredths of a second (3 m of orbit height is 0.012 s), over the 1e-6 s the comparison allowed. Every other value comes from the recording, and the run's launch from the kept launches, to the bit.

Fix: `LoopStationApproachPlan.SameLeadFraction`: two ramp starts within 1 percent of the lead are the same approach. It can move the ship by at most 0.89 percent of the launch's time error while the lead runs and by nothing at the meeting and the dock. A station that really moved has no plan and still drops, and another launch still starts afresh (`StationApproachRuntime.IsCycleOf`). Tests `RouteStationLadderCoastFixtureTests.RebuildBeforeTheDock_WithTheLiveStationsOrbitJittered_IsTheSameApproach` and `StationApproachPlanTests.Engine_RebuildWithAJitteredLead_KeepsTheLostStation`; LSD-11 now forbids a drop named `rampStart`.

---

## ~~ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED~~: a dock whose stay an EVA or another departure split never got its undock recorded, so the flight could not become a route [FILED 2026-12-22 with ROUTE-SPLIT-STAY-FREE-CARGO; FIXED 2026-12-24, xUnit `RouteSplitStayTests`, lane RDK-7 green `2026-12-24_0300`; logistics, medium]

- Cause as filed: the window sits on the dock's merged recording, and only the recording that ends at the undock was looked at. After an EVA, a boarding or another ship's undock that is a later one with no window.
- Fix: `Logistics/RouteSplitStay.cs` walks back from the undock over the branch points to the newest open window whose two part sets it parts and completes that one (rules: `dock-undock-recording-structure.md` 6.2.1). What a ship that left during the stay took with it is no delivery. A part the ship took off the station and released later is not the station: the window stays open unless the other half holds the root part the station had at the dock. The origin bind of a run that starts docked reads the same window, so a delivery at a split stop names no false origin. The analysis, the harvest start and the middle-stop drawing read a window whose undock lies past its recording's end.
- Still refused, each with a log line: a window whose recording is already committed, a window behind a later dock (a third ship docked during the stay), a part that could hold cargo and left unrecorded, and every flight recorded before the fix. The undock of a ship nobody flies was ROUTE-BACKGROUND-UNDOCK-NOT-READ, fixed after it.
- For the owner: a landed split stay is played as recorded and not cut to 10 seconds (`split-stay`); no rule covers it.

---

## ~~ROUTE-BACKGROUND-UNDOCK-NOT-READ~~: the undock of a docked ship the player is not flying closes no dock and reads as no undock [FILED 2026-12-24 with ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED; code read, not seen in a game; FIXED 2026-12-24 (1.0.6), branch `agent/project-thread-43jrfa`, not flown; logistics and missions, low]

- What: when a docked pair in the background undocked (a kerbal outside clicks Undock), `BackgroundRecorder` wrote a `JointBreak` branch point with the cause `UNDOCK` and completed no cargo window, so the flight was refused as a route ("Cargo gained with no recorded source").
- Fix: the background recorder writes what the flown ship's undock writes: type `Undock` with the undocked port, the cargo window closed through `RouteSplitStay.TryCompleteWindowAtUndock`, and the origin of a recording that started docked bound through `RouteSplitStay.TryBindStartDockedOrigin` (shared with the flown ship). Every reader that asks for the type `Undock` therefore sees it, with no second form to accept.
- A port built onto the ship in the editor still writes `JointBreak` + `UNDOCK` in both recorders: no dock came before it. Flights recorded before the fix keep their rows and stay refused (committed recordings do not change).
- Tests: `RouteSplitStayTests.UndockOfAShipNobodyFlies_BothStopsAreOnTheRoute`, `BackgroundSplitTests`. Lane: `DKN-7-undock-of-a-pair-nobody-flies`, green 2026-12-24.

---

## REALCHUTE-SUPPORT: RealChute canopies on replays [OPEN: two canopies on one part, a repack; one canopy proven in a recorded flight 2026-12-25, lane RCH-1]

- FLIGHT, done: RCH-1 (`2026-12-25_0158`, PASS, 249 s, `modded-realchute`) flew B1's pad hop with its Mk16 as a RealChute part. The recorder wrote the canopy's semi event at 15.07 km, the full one at 1007 m and a cut at the touchdown, and the rewatch ghost built and opened the canopy. Its first flight (`2026-12-25_0129`) was INVALID: kRPC 0.5.4's deploy does nothing on a RealChute part (it looks for "Deploy chute", the event is "Deploy Chute"), so the lane opens the chute by staging.
- Left: two canopies on one part, a repack, and a cut seen on the replay (xUnit only today; needs a craft with the two-canopy cone), and the read of a loaded dropped stage, row ABANDONED-STAGE-REALCHUTE-LOADED (lane ASR-11 written, owes its first flight).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## CHUTE-LANDING-ESTIMATE-WHILE-OPENING: a stage left in the seconds its canopies open to full is predicted to crash [FILED 2026-12-25 from RCH-1 `2026-12-25_0158`; OPEN; recordings, low]

- Seen: at the full opening of a RealChute canopy the prediction read `canopy=Deployed startAlt=1006.7 verticalSpeed=-207.55 terminal=Destroyed`; the ship landed at 9 m/s. The prediction is only an ending when Parsek stops watching the ship in those seconds, so an abandoned stage then ends as a crash where it would have landed. RCH-1's own recording is right.
- Cause, by code reading: `ParachuteDescentPlanner.EstimateFullCanopyRate` scales the measured fall speed by open area now over full area, and `ParachuteProtoModuleRead.TryReadRealChuteCanopyArea` counts a DEPLOYED canopy as fully open at once. RealChute grows its drag from the half open area to the full one over `deploymentSpeed` seconds (6 on the Mk16; `Parachute.UpdateParachute`, decompiled), so the first second's 207 m/s is taken as the landing speed. With the half open area (0.8 m against 20.7 m across) the same estimate gives about 8 m/s.
- Stock chutes are counted the same way (`OpenChuteTally.AccumulateChuteDrag` takes `fullyDeployedDrag` as soon as the state is DEPLOYED); check in the decompiled `ModuleParachute` how its drag grows before deciding for them.
- Fix idea: while a canopy is opening, read its drag now as the share it has reached (time since its full event over its opening time), and let the predicted path slow down over that time instead of keeping the measured speed to the ground. The planner's rules are owner rulings (Q4, Q11, 2026-11-21), which this keeps: the landing speed is still the full canopies' speed.

## ~~REALCHUTE-OPEN-CANOPY-PARITY: an open RealChute canopy on a ghost sits at another place along its lines than on the real part, and the cone.double drogue cluster is mirrored~~ DONE 2026-12-25, nothing to fix (filed 2026-12-21 from PP-16; mods, ghosts, cosmetic, low)

- Measured by PP-16 `2026-12-25_0135` (`RealChute canopy poses`, both sides at the capture frame, 22 cases), and every picture looked at. The canopy hangs from the same point on both sides (under 1 mm in every case), no clip of the real part was running, and each ghost shows the right model, texture and stage.
- The ten cases of the five converted stock chutes: same size, 1 to 4 degrees of sway apart (one turned 6 degrees about its line). That sway is RealChute's own noise, not replayed.
- The twelve cases of RealChute's own parts: the real canopy is 5% shorter to 10% longer along its lines and up to 9% wider or narrower. That is the difference that was filed. RealChute hangs its library model unturned in the world, so the real canopy keeps a share of the part's uneven MODEL scale that depends on how the ship faced at flight start (both canopies of RC.cone.double keep the same share, about 0.7). No recording carries it; the ghost draws the even size RealChute's diameter asks for (`RealChuteLibraryLooks.TryLibraryRootLocalScale`).
- The cone.double cluster is not mirrored: it is turned 180 degrees about its line. Its first aim has no roll of its own (`aim seed: ... roll=undefined`), so the clock position is chance in RealChute too. The radial and stack canopies are turned about 90 degrees; they are round with a repeating pattern, so it does not show.

---

## ~~REAIM-LANDING-CONTROLLED-CHILD-TURN: a looped direct landing that releases a controlled child (probe, lander) at the target keeps the SOI-edge jump~~ DONE 2026-12-24 (filed 2026-12-20; re-aim, loops, map, medium)

- Fix: every other ship of the mission at the target turns with the landing through the set of the later pieces (`Reaim/OrbitArrivalTurn.Companions.cs`; `docs/parsek-missions-design.md`, "Other ships at the target"): a probe or relay, a lander and the ship it leaves, two ships that both land, a kerbal outside, a lander that comes back up and docks, a stage dropped at the capture. `LoopRules/LandingCompanionTests` flies them at Duna, Eve, Dres, Moho and Eeloo, under 1 m apart and off the ground.
- Two recorded flights changed: `duna-park-recorded` (a stage dropped at the capture) and `moho2-landing-stock` (a stage that leaves Moho again) now meet every rule of the matrix. Flight owed: LH-3-reaim-switched-on-after-launch.
- Not covered: several ships that all stay in orbit (REAIM-LANDING-ARRIVAL-TURN).

---

## REAIM-LATER-PIECE-TURN: a ship parked at the target and flown again later is not turned with a looped arrival [the landing half BUILT and flown green, V3L2 `2026-12-22_0006` and `2026-12-23_1105`; OPEN: the re-fly half and a Moho lane; re-aim, loops, map, medium]

- Since 2026-12-24 a later row that holds orbits alone turns with the arrival (`OrbitArrivalTurn.HoldsOrbitsAlone`): the last orbit of a flight that was cut, or a parked ship that only coasted.
- Left: the re-fly use with samples is off (`ParkedReflyPieceSwitch`, owner Q5: wait for a recorded flight). Before it goes on, a re-fly piece's point velocities must turn with its longitude (a state-vector reseed from a shifted point would build a wrong orbit).
- Left: a Moho lane. It needs a Moho landing that departs from a Kerbin orbit (or the multi-rev solar park rule) and a transfer stage that stays at Moho or is not recorded leaving it.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## REAIM-LANDING-ARRIVAL-TURN: some looped landings still jump about one SOI radius where they enter the target [direct landings BUILT 2026-12-20 and flown green (V3L `2026-12-21_1301`, V3L2 `2026-12-22_0006`, M2 `2026-12-23_0822`); OPEN: the arrivals below; re-aim, loops, medium]

Since 2026-12-24 a landing that can turn does not wait at the edge of a planet that turns slower than once in 24 hours (Moho), nor on a window where waiting costs more than 100 m/s: its recorded way in is turned to its landing place (`Reaim/LandingAim.cs`; `docs/parsek-missions-design.md`, "Turned way in"). What is left there by the owner's ruling is a corner at the edge, or one jump where the path would pass through the planet's space. Flown green: V3M-moho-landing-loop, `2026-12-24_0218`.

~~REAIM-LANDING-ARRIVES-LATER~~: the other planet landings do not wait at the edge either since 2026-12-24. The path round the Sun arrives up to one day of the target later, when the landing place has come round (same design doc, "Arrives later"). Flown green 2026-12-24 on 9488a1b619: V3L2 `2026-12-24_0320`, V3A `_0329`, V3L `_0340`, LCO-1 `_0341`, M2 `_0349`, V3P `_0353`. A stage left in orbit round Kerbin flickered on the map during the wait, to the other side of its orbit and back twice a second (LH-3 `2026-12-24_0442`): its drawn orbit was dropped at every refresh. Fixed 2026-12-24 with the entry below.

These arrivals do not turn and keep today's look:

- a landing after a parking path round the Sun in an older loop or a route (A3), or at a station;
- a landing on a moon of the target that turns less than twice per lap without keeping one side to it (`moon-spins`; none in stock), a flight to several moons with no room for a lap of the slowest between two launches (`several-moons`; the others: LOOP-MOON-TOUR-DRIFTS), or one that also touches the air or ground of the target itself (`touches-target`). Every other flight to one moon turns since 2026-12-24 (`Reaim/OrbitArrivalTurn.MoonArrival.cs`, `Missions/MoonArrivalAim.cs`; design doc, "Arrival at a moon of the target"); Ike, Bop, Pol and Gilly flown green 2026-12-24 (LP-9 `2026-12-24_0932`, LP-5 `_0943`, LP-10 `_1008`, V31T, V32T, V36M, V37M). A landing on Gilly, or on Minmus from another planet, takes a turn that has its ground in place too (2026-12-24, `LandingTurnHold.Ground.cs`; Gilly flown green, FFL-21). A few launches still wait at the edge, turned (`landing place: ... way=edge-wait`): they cannot arrive as late as the moon needs. ~~A window that arrives late got no new path at all when that path bent after the recorded arrival~~ (2 of 15 launches from Duna to Gilly, 1 of 10 from Duna to Minmus, computed: a jump of 15 to 24 million km at the edge). Fixed 2026-12-24: the bend is chosen within the recorded leg (`ShellInputs.LatestFoldSeconds`);
- a flight to one moon by way of a round, level orbit round its planet waits for the moon in that orbit since 2026-12-24 (`Missions/OrbitWaitArrivalAim.cs`, `Missions/LowOrbitWait.cs`; design doc, "Waiting for the moon in an orbit round its planet"; owner answers 12-23 20:36 and 12-24 10:57). Computed over 12 launches each of made-up flights to Ike, Gilly, Laythe, Vall, Tylo, Bop and Pol: no wait and no jump at the edge (at most 56 m), waits of up to one lap of the orbit (Ike 5.7, Bop 16, Gilly 84 laps where the near sides are out of its burn's reach). OPEN: the same with a station round that moon and with a moon that turns by itself (both need a second wait), and with another ship of the flight left in that orbit;
- a dock at a station round a moon of the target is met since 2026-12-24 (`Missions/MoonStationLock.cs`; design doc, "A station round a moon of the target"). Measured over 10 launches, loop and route: 183 to 380 km beside the station before, 2 m after for the recorded flight `ike-station-recorded`; 5 to 1245 km before, under 1 m after for made-up flights to Ike, Laythe, Tylo, Bop and Gilly, level, tilted, stretched and backward. OPEN there: (1) a launch whose own way in is over 120 degrees round still jumps at the planet's edge, by 1.4 to 2 spheres (1 of 10 of the recorded flight, up to 4 of 10 with an orbit round Duna first; its waits are at the edge too); (2) with a landing on that moon in the same flight (`station-and-ground`) only the moon is timed, and with a second moon only the moons are; (3) a station round the planet on the way to one round its moon is not timed (the recorded flight still misses its depot round Duna by 80 to 1100 km): the two have their own clocks, and one turn cannot have both; (4) where the recording of the whole trip also holds the last way to the station (no split since the arrival, a low station with the braking burn below the approach height), the ship is not drawn for that last stretch, 150 s in the test flight to Slate of the Outer Planets Mod; the same gap as at a station of the planet itself (plan step 5.2); (5) one of the first ten launches of `ike-station-recorded` (the sixth, computed) still jumps at Duna's edge: the path chosen for that window (rule G7) meets Duna 3.3 degrees out of the flown plane, more than a turn may keep (`landing turn declined: ... reason=tilt-repin`); it docks all the same;
- a landing whose other ship the turn does not reach: it visits a moon of the target, came to the target by itself, or leaves it again;
- several ships that all stay in orbit at the target (`member-at-target`, `debris-at-target` of the orbit turn);
- a low pass over a planet with no air, a pass of a moon of the target, and a flight straight from the Mun or Minmus that touches air or ground at the target.

~~The ship also stood still at the target through every burn of a launch that does not turn~~ (the capture at Jool of the several-moons flights 469 s and up to 12 later burns of 53 to 240 s, `duna-one` 85, 29 and 23 s): fixed 2026-12-24, loops and routes alike. Such a launch hands the engine its orbits and no samples, and only a turned arrival named its recorded sections. Now every window with its arrival on the recorded clock names them (`ReaimPlaybackResolver.SampledArrivalBodies`), at the target and at each moon of it, and the ship is placed on them where they join its orbits (`LoopTurnBack.StandsWhereItWasInSpace`): the flight only goes round the body, or its ground stands as recorded. Open: a flight that lands on a planet whose ground is not lined up, because its wait is for a station there (`duna-station-landing-recorded`), still stands still, since its samples go with the ground and its orbits do not (plan step 5.2). Open: a launch whose capture is moved in time (`captureShiftSeconds`, a parking path round the Sun in a route or an older loop) still stands still through those burns; its sections need the same shift. The dock at Duna of `interbody-route-recorded`, which had no place before, now reads 18 m off its station on every launch (plan step 5.2). Tests: `LoopDefectPinsTests.ABurnAtTheTarget_IsDrawnInFlight_AsOnTheMap`.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~MAP-LINE-DARK-AFTER-A-BURN~~: a ghost's orbit line and icon come back up to half a second after every burn [FILED and FIXED 2026-12-25 from lane FFL-41 `2026-12-25_0028`, PR 3734 (1.0.6); map, every ghost, low]

FFL-41 went red on three `line-blink`, one at each 20 s burn between two orbits. Over a burn the ghost stands on its flown points and has no applied orbit, so its orbit line is out by design and the flown path is drawn. The reseed on the crossing frame (LOOP-MAP-LINE-DARK-AT-JOIN) reads applied orbits only, so at the end of a burn it never asked: the next orbit was applied by the half-second timer, and until then neither line showed. For every ghost, at any warp, in flight and in the Tracking Station (a quarter of a second there).

Fix: a state-vector update notes when the ghost's next orbit starts (`GhostMapPresence.NoteNextConicStart`) and `AnyGhostHeadReachedItsNextConic` asks for the reseed on that frame, once. Test `GhostMapObservabilityTests.AnyGhostHeadReachedItsNextConic_AfterABurn_FiresOnceAtItsStart`. The lane passes its burns at 10x: at 1000x a burn is one frame, and one rightly dark frame reads as a blink.

---

## ~~LOOP-MAP-LINE-DARK-AT-JOIN~~: a looped ship's map line goes out for up to half a second at each join of its path at 1x [FILED and FIXED 2026-12-23 from lane LH-3 `2026-12-23_2022`, branch `claude/orbit-start-turn-1798051577` (1.0.6); re-flown green `2026-12-23_2038`; map, loops, low]

LH-3 went red on one `line-blink`: the ship's line dark for 7 frames (0.12 s) where the leg before its burn round the Sun meets the aimed path, watched at 1x. The line patch hides a line whose applied orbit ended before the head (`stale-segment-awaiting-reseed`), and the reseed ran only on its half-second timer: the reseed on the crossing frame (MAP-GHOST-ORBIT-APPLIED-ON-A-TICK) skipped every loop-shifted ghost, because a loop clock held at an orbit's end moves that end with the live clock and would ask for a reseed every frame. Older than the branch, at any join of any loop; under warp the reseed already ran at once.

Fix: `GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge` answers for a loop-shifted ghost too, once, and is armed again only when the head is over a second inside an applied orbit, which a held clock never is. The Tracking Station reads the same answer. Tests `GhostMapObservabilityTests.AnyGhostHeadCrossedAppliedSegmentEdge_LoopMember_FiresAtEveryJoin` and `_HeldLoopMember_FiresOnce`.

---

## ~~GHOST-ICON-WRONG-CLOCK-WHEN-PLACED-AGAIN~~: when a looped mission starts its next launch, a ghost's map icon stands far off its line for one frame [FILED and FIXED 2026-12-24 from lanes LP-10 and V24W, branch `ghost-icon-placed-again`; flown green 2026-12-24: LP-10 `_0705`, V7M `_0707`, V24W `_0708`, LH-3 `_0717`, S1.6 `_0701`, S1.7 `_0703`; map, loops, low]

LP-10 and V24W raised `icon-off-orbit` on the frame a kept map vessel was placed again: all 6 second placements in three logs of 2026-12-24, and none of the 6 creations. It came with PR #3593 (the fix of MAP-LINE-OF-KEPT-STAGE-OLD-ANGLE-ONE-FRAME below) and was never in a release.

Cause: the refresh of a kept vessel still drives once with the Director's seed of the last frame, which leaves the last launch's leg on the orbit with the loop shift in its epoch. The placement then dropped the seed, so its own drive read that orbit at loop time and took the shift off twice. The leg alone would not have been enough: stock's `Orbit.UpdateFromUT` turns the position by the body's rotation at the time it is given while the body's frame rotates (`Planetarium.ZupAtT`), so a recorded epoch driven at loop time is off by the rotation over the shift. A new vessel had that error too, but stock's `OrbitDriver.Start` drives it again in the same frame; a kept one has no `Start`.

Fix: `GhostMapPresence.ForceImmediateIconDrive` puts the leg just applied on the orbit with the shift in its epoch and drives it at the live clock, as the Director does (`SeedOrbitOnLiveClock`), for loop-shifted ghosts only, at all five placements in flight and in the Tracking Station. The orbit's own epoch now says which clock it is on (`IsOrbitOnLiveClock`): the icon drive, the line's clip and the probe's fallback read it, so an orbit the Director leaves behind when its seed expires is not shifted twice either. Tests `LoopGhostFirstDriveTests`, `IconRevealDriveTests.PlacingAMapVesselAgain_...` and the in-game `LoopGhostCreationFrameIconTest`, which had skipped on this error since 2026-06.

Not changed: a refresh outside a placement stores the recorded epoch, and a ghost the Director does not seed that frame is still driven at loop time, off by the rotation in a rotating frame.

---

## ~~MAP-LINE-OF-KEPT-STAGE-OLD-ANGLE-ONE-FRAME~~: when a looped mission starts its next launch, the map line of a stage still in orbit is drawn for one frame at the last launch's angle [FILED and FIXED 2026-12-23 from lane LH-3 `2026-12-23_2000`, branch `claude/orbit-start-turn-1798051577` (1.0.6); re-flown clean `2026-12-23_2022` and `_2038`; map, loops, low]

LH-3 went red on one `parity-drift` (1,274 km, tolerance 3.8 km) at the time jump into the second launch, on the probe left in Kerbin orbit. The deviation is the angle between the two launches' turns to 0.1 km (88.15 and -174.95 degrees). The loop keeps the stage's map vessel and places it again for the new launch; the first icon drive right after (`GhostMapPresence.ForceImmediateIconDrive`) still found the Director's seed of the frame before and put the last launch's orbit back, until the next physics tick. Older than the branch: any stage that outlives a launch and turns with it.

Fix: the placement drops a seed of an earlier frame first (`ShadowRenderDriver.DropStockConicSeedOfEarlierFrame`), and since 2026-12-24 puts the orbit just applied back on the vessel (GHOST-ICON-WRONG-CLOCK-WHEN-PLACED-AGAIN above: the drop alone left the last launch's orbit there, read on the wrong clock). Test `IconRevealDriveTests.PlacingAMapVesselAgain_DropsTheSeedOfAnEarlierFrame_BeforeTheFirstDrive`.

---

## REAIM-SUN-STAY-CUT: a looped flight that waited whole turns round the Sun before its big burn waits them again on every launch [BUILT 2026-12-24 (1.0.6), branch `agent/project-thread-ctg775`; flown green: LH-1, LH-3, LP-6, LP-15, FFL-3, FFL-13; re-aim, loops and routes, medium]

Owner 2026-12-23: round the Sun only the last part of a turn stays. Step 5 of `plans/plan-reaim-two-arc-trips.md`: the whole turns are cut out of the loop clock in the middle of the coast (`Reaim/KeptFirstLeg.cs`), the windows move with them, and the cadence is counted from what is played. The Moho lander launches every 3 windows instead of 18, `duna-park-recorded` every one instead of every second. Also fixed on the way: a route that changed its "every N" counted its docked runs from the recorded distance to the dock, turns left out included (`RouteLoopClock.PlayedSecondsToDock`).

Step 6, the same day: a trip of more than a turn with no burn on the way (`duna-slow-trip-recorded`, 1.61 turns, until then not aimed at all and 322 of Duna's spheres off) is kept up to the end of its whole turns, which are left out, and aimed from there (`KeptFirstLeg.WholeTurnsOfTransfer`). It leaves at every window and meets both edges within a metre (lane LP-15).

First flights, 2026-12-24: LH-3 (`2026-12-24_1336`, PARSEK-FAIL) found that a probe left in orbit round Kerbin moved 2,554 km on the map at the instant the turn was left out; what the ship left behind now flies on from where it is (`LeftBehindShips.RunOnOverTheCuts`). LP-6 (`2026-12-24_1325`) failed only on the last digit of the left-out time its own pattern asked for. LP-15 is green on its first flight (`2026-12-24_1456`: the edges of three launches are 8 m at Kerbin and at most 0.0015 of a sphere at Duna), and so are LH-1 (`2026-12-24_1503`), FFL-3 (`2026-12-24_1505`), FFL-13 (`2026-12-24_1509`) and, with that pattern loosened, LP-6 (`2026-12-24_1516`).

LH-3's second flight (`2026-12-24_1448`, PARSEK-FAIL) kept the probe on its orbit but drew its icon 1,066 km (52.41 degrees) off for one frame, the one in which the turn is left out. There the map vessel's clock and orbit change together, so the refresh drops the Director's seed of the frame before, and its own drive then read the orbit at loop time. That is the fault of GHOST-ICON-WRONG-CLOCK-WHEN-PLACED-AGAIN at another place: with a ship on Kerbin the frame turns, and stock's `Orbit.UpdateFromUT` turns the position by the body's rotation at the time it is given, here 2,808,302,678 s too early. Fix: `GhostMapPresence.ReplaceSeedOfAnotherClock` puts the applied orbit on the live clock when it drops the seed. LH-3 is green with it (`2026-12-24_2201`). Test with the flight's numbers: `ReaimKeptFirstLegTests.WhereTheClockJumps_TheIconOfTheProbeStaysOnItsOrbit`.

Open: a wait with a small course correction in it flies up to two part turns; waits round one planet; a ship left behind with no orbit round the launch planet (a probe at the Mun) still moves at the cut (LEFT-BEHIND-SHIPS-MOVE-AT-A-LAP-CUT).

---

## ~~LEFT-BEHIND-SHIPS-MOVE-AT-A-LAP-CUT~~: a probe left round the launch planet moves on the map when a loop leaves out laps of the target's parking orbit [FOUND by review of PR 3678 and FIXED 2026-12-24; re-aim, loops and routes, small]

Every ship of a mission shares the loop clock. Laps left out of one ship's parking orbit are no whole laps of another ship's orbit, so the other ship jumps at that instant: 2,157 km for the probe of `duna-park-recorded`. Its orbit now runs on over every cut of the loop clock, laps and turns round the Sun alike (`Reaim/LeftBehindShips.cs`, stamped cuts `ReaimMissionPlan.ClockCuts`). LH-3 stops over that instant and is green (`2026-12-24_2309`). Open: a ship left with no orbit round the launch planet (a probe at the Mun); points recorded between two pieces of the same orbit after a cut (a visit to the probe) are where they were recorded; loops that are not aimed anew (to the Mun) are not covered; a loop clock that stands (a wait at an edge) stops every ship of the loop; a dropped stage whose predicted fall spans a whole cut would end above the ground (no fixture does).

---

## FLYBY-SEAM-CENSUS-MISSES-JUMPS: some looped trips with a big burn round the Sun, or that start in orbit round the Sun, are still not aimed and jump at each planet [the census part DONE 2026-12-22; trips with one big burn round the Sun BUILT 2026-12-23, orbit and landing, lanes V20M, V20T, V20K, OC-2 and V3S green; steps 5 and 6, whole turns left out, BUILT 2026-12-24, see REAIM-SUN-STAY-CUT; step 7, open paths, BUILT 2026-12-24; OPEN: plan step 8; re-aim, map render tracer, medium]

- Built 2026-12-23, step 4, the flight that parks round the Sun first (`duna-park-recorded`): in a loop switched on from 1.0.6 on it flies its orbit round the Sun turned with Kerbin and takes the recorded time to Duna (33 days were left out before). Kerbin's edge 8 m (20,700 to 167,000 km before), the burn joined, Duna's edge one sphere as before (a crew member stands on Duna, so its arrival may not turn), the landing over the recorded ground, the same launches. Routes and older loops fly it too since 2026-12-24, from their next launch; the run an older loop finishes keeps the parking rule and its descent trigger, guarded by AT-1, TP-4, TP-9 and V25M with the seam's `olderClock`; LH-3 flies the new look. Tests: `ReaimKeptFirstLegTests`, `ReaimKeptFirstLegLaneSpecTests`.
- Left: step 8 of `docs/dev/plans/plan-reaim-two-arc-trips.md`.
- Left, a looped trip past a moon of the planet it starts from, computed for `sarnus-past-tekto-havous` (Outer Planets Mod and Minor Planets Expansion): Tekto is met 2 of its spheres off, and since each window waits for the moon the trip leaves every sixth window (176 years apart, 61 before) and can take 2.8 times the flown time, far over the 20% of rule G7. Rows `PastAMoon` in `MinorPlanetsMatrixTests` and `OuterPlanetsMatrixTests`.
- Slingshots (Eve on the way to Duna), there and back in one recording, and an end round the Sun: BUILT 2026-12-24 for loops (row `tour` of the launch table; design `docs/dev/plans/plan-slingshot-missions.md`; tests `TourPlanTests`, `TourSearchTests`, `MissionTourTests`, `TourPathTests`, `TourReplayTests`, `TourShipsTests`); lanes FFL-9 to FFL-12 fly four of them, first flights owed; the crossing census reads such a launch on its own orbits, at the recorded change. FFL-9's first flight (`2026-12-24_0847`, PARSEK-FAIL) found the map icon 194,000 km off for a frame at Eve on a launch that gets there sooner than recorded: the map had joined the two halves of an arc (`OrbitSegment.aimedClockSeconds`, `TourShipsTests.TheIcon_IsWhereTheFlightSceneHasTheShip`); fixed. FFL-12 flew green on the build before that fix (`2026-12-24_0839`). A stay on the way (standing on the ground, or laps in an orbit) is as long as the way on needs (`TourStay`, 2026-12-24): to Duna and back leaves every 4.2 to 4.4 years, before that up to 12.7 apart. A round orbit on the way is left at any point of a lap (`TourStay.AtARoundOrbit`, 2026-12-24), so the flight time no longer grows by up to 44 percent to find a whole number of laps; the crossing census reads a circling ship on its loop's clock (`SeamCrossingTracker.OnStandingClock`). A pass that turned the path by less than 5 degrees is left out (`TourPlan.LeaveOutWeakPasses`, 2026-12-24). A flight past the Mun on the way out leaves when the Mun is in place (`TourPlan.LowOrbit`, `TourAimer.TryWaitInLowOrbit`, 2026-12-24): the recorded flight past the Mun to Eve (`eve-orbit-recorded`, lanes V8 and V8T, flights owed) meets every edge within 2 m where the Mun was 8.6 of its spheres off; out of a tilted or stretched low orbit it goes round whole laps and the way out is turned a little (`TourPlan.LapsBeforeTheMoon`). A flight that starts round the Sun and goes past a planet is aimed too (`TourPlan.FreeStart`, 2026-12-24). A trip from one planet to another on an open path round the Sun is aimed on a path as fast (`TourPlan.FliesAnOpenArc`, 2026-12-24): `jool-fast-trip-recorded` meets Kerbin's and Jool's edge within 6 m at every window, 255 spheres off before. Left: past the Mun and on to Gilly (`TourPlan.OneTimeSuitsTheArrival`), a moon that has to be met together with a ground or another moon (Ike up to 0.36 of its sphere); the launches found are searched again after each load. A station the flight leaves, or docks with round a planet, is in place at every launch (`MissionLoopUnitBuilder.TourStations.cs`, `TourPiece.Axis`, 2026-12-24), so supply routes fly such flights too; tests `TourDockTests`, lanes FFL-91 and FFL-93 green, FFL-92 flown (its row says why it has to be judged again). Left of the docks: docked time trimmed by a route; a station with a landing or another station at one planet, or on a tilted orbit with a moon there; a station round the Sun or round a moon on the way.
- Fixed on the way (2026-12-24, before any release): a supply route on a searched launch list, or on any list, carries no cursor clock, and that clock was the only sign that it runs today's timing. Every load took it for a route of 1.0.5 and finished its run on that clock, so its ship jumped to another time. The route saves the sign itself now (`Route.RunsTodaysTiming`; `RouteTimingHandOverTests` on `eve-orbit-recorded`).
- Fixed on the way (2026-12-25, before any release, lane FFL-31 `2026-12-25_0018`): where the part of a lap flown again round a planet ends, the map icon stood 646 km ahead on its orbit for one frame. The map vessel is Placed and put on its next orbit in one frame there, and placing it takes its clock away, so the rule that drops the last orbit's seed when the clock moves had nothing to compare. No clock now counts as one that moved (`GhostMapPresence.StoredEpochShift`; `TourReplayTests.WhereThePartOfALapEnds_TheMapIconStaysInItsPlace`).
- Fixed on the way (2026-12-25, before any release): on such a launch a lander recorded relative to the mother ship it came back to was drawn up to hundreds of km away for that stretch, because a ship recorded as an orbit does not take the launch's turn. It is drawn from its own ground-fixed samples now (`GhostPlaybackLogic.IsBesideAShipOfItsTour`; `MotherShipTests.ALanderRecordedAgainstItsShip_ClosesInOnIt`).
- Then the crossing census can gate the lanes that loop these shapes. Test set: the owner's Moho, Dres and Jool-Tylo fly-bys of 2026-12-19 (evidence on his PC only, `logs\analysis\2026-12-19_w1-flyby\report.md`, never upload it). Gravity assists (W3f: Jool-Tylo, Moho by way of another planet) are in scope since 2026-12-23 (`docs/dev/route-and-loop-rules.md` section 14).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~LOOP-PROBE-OFF-A-CARRIER-VANISHES~~: a looped ship that had come off a carrier through a decoupler is not drawn on its way to another planet [FOUND and FIXED 2026-12-24; re-aim, ghost playback, medium]

- A launch aimed anew hands out orbits and no track sections (`ReaimedTrajectory`). The coverage rule for parts off a carrier (`ParentAnchorRecordingId` set, controlled ships included) read that as "nothing recorded here" and took the ghost away on every frame of the coast; the map drew it on the recorded orbits instead of the launch's.
- Fix: an orbit of the launch that covers the instant counts as covered (`GhostPlaybackEngine.TryCoverSectionMiss`, reason `covered-by-launch-orbit`), and the map takes the launch's path for such a ship too (`PhaseFactory.BuildPhaseChain`, `overrideIsLaunchPath`).
- Tests: `TourShipsTests.AProbeOffACarrier_IsDrawnAllTheWay` (a plain flight to Duna, and there and back) and `TheIcon_IsWhereTheFlightSceneHasTheShip`. No recorded carrier flight has been looped in the game yet.

---

## ~~RENDERCOMPOSE-DESCENT-ON-EVEN-STEPS~~: the render manifest check computes a descent trigger from the even step, so a moon launch with a timed landing would read red [FILED 2026-12-23, FIXED 2026-12-24; harness, small]

- `harness/lib/rendercompose.py` counted a descent window from `phaseAnchorUT + cycle * cadence` and did not know the per-window launch of `LoopUnit.PhaseAnchorForCycle`. The manifest did not print it.
- Fix: the `descent-phase` event of a moon launch carries what its window adds to the even step (`detailG`, `LoopUnit.WindowAnchorOffsetSeconds`), and the check counts from there; without the key it is the even step as before. A moon launch with a landing at the target is still refused, so no lane writes the key yet: the PR that turns those landings on proves it in the game.

---

## REAIM-MOON-LAUNCH: a looped mission from the Mun or Minmus that lands at the other planet, and a supply route that starts there, are not aimed [BUILT: launches that end in orbit 2026-12-23, flown green (V49M, V49K, V50M, V49G); every other end and supply routes 2026-12-24; OPEN: their own test flights; missions, re-aim, low]

- ~~Landings, stations and moons at the target.~~ Built 2026-12-24 (plan section 15): the ship leaves with its moon and waits at the target as any other loop, each window by its own arrival. The moon's times are left out only when they would put something out of place that is in place without them (`MissionLoopUnitBuilder.MoonArrivalRefusal`), or when the flight passes a third body on the way.
- ~~Found on the way, for loops from a planet too.~~ A dock at a station and a landing after it dropped the wait for both when no wait of up to 64 station laps suited the landing place, or when the ship had circled there for some laps; the station is now in place. A landing on a moon whose day does not fit its month (Gilly) dropped the wait for the moon; the moon is now in place. Two moons of the target were checked at the wrong spacing when the loop flies every second window or fewer (`alignedWindows=` read too high).
- Left: a recorded flight from a moon that ends in a landing, and one that ends at a station, with their loop lanes. No committed fixture has either.
- Left: two moons of Jool drift apart after about 9 launches from a moon, which a wait cannot mend; the aimed path between moons is decided and not built (`route-and-loop-rules.md` section 7).
- ~~Left: supply routes.~~ Built 2026-12-24: a route takes the per-window launch by the same rule as a loop, and one that already ran finishes its run first (plan section 10). Every route ends at a station or a base, so it takes the line above too.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~ROUTE-COUNTDOWN-IGNORES-EARLY-LAUNCH: a run of an interplanetary route that left early is taken for not yet launched when the route changes to a station ladder~~ [FILED 2026-12-22 by code read while building step P3 of REAIM-SOI-EDGE-DEPARTURE-JUMP; the countdown half FIXED the same day in PR 3449 as ROUTE-REAIM-COUNTDOWN-LATE; the ladder half FIXED 2026-12-24, one case after a load left]

- ~~The Logistics window's next-launch countdown named a time up to a day after the ship leaves.~~ `RouteOrchestrator.TryResolveNextReaimLaunch` takes the window's early launch off, for window 0 and the later ones, moves on to the next window once the ship has left, and `NextRunTransitSeconds` adds the same time to the dock (xUnit `RouteWindowBasisPresentationTests.CountdownPresentation_ReaimWindows_CountsToTheEarlyLaunch`). It reads the unit, so a pad-snapped route that gets an early launch from the departure turn (P5) is counted right too.
- ~~`RouteLadderChain.ResolveForBuild` told a run in flight by the nominal launch of the stored clock, so inside the early-launch stretch it took the run for not yet launched.~~ The clock stamp keeps the unit's launches beside it (`Route.BackingLaunches`, not saved) and `RouteLadderChain.StampedLaunchUT` asks them (xUnit `RouteStationLadderTests.StampedRunInFlight_CountsFromTheLaunchThatLeftEarly`).
- Left, not worth a saved field: a save loaded inside those hours, with the route turned into a ladder before its first tick, still reads the nominal launch. No committed route changes that way.

---

## ~~ROUTE-ARRIVAL-LEFT-OUT-LAPS: the arrival a route shows did not count the laps its next run adds or leaves out~~ [FOUND in step 4 of plan-one-launch-planner.md, FIXED 2026-12-24]

- The run length beside a route's countdown counted those laps only for a station ladder. On a launch list that adds or drops parking laps (`depot-route-ground-stop-derived`) the shown dock was up to 6 hours off. `ListedLaunches.NextExtraSeconds` reads the next launch's own cuts and waits. Only the text was wrong; the cargo moved at the right time.
- Left, small: on a transfer window route the shown arrival counts the early departure, not a lap cut from the parking orbit or a wait at the target's edge.

---

## ~~ROUTE-TIME-BETWEEN-RUNS: the player could not see how often a route delivers before he created it~~ [Design rule 4 of route-and-loop-rules.md, BUILT 2026-12-24]

- The summary line of Create Route and Trim Route ends with "Runs about every X", and "at times only after Y" when the longest gap is over 1.5 times the usual one (`RouteTrimService.FillRunGaps`, `LogisticsRoutePresentation.FormatRunGap`). The Every hover of a running route on launch windows says the same. `MissionTripFixtureTests` compares the text with the launches of the created route on every route flight.
- The gap is that of the first 9 launches of the list. A list with no period or not searched yet has none and the sentence is left out; a slingshot's search (step 6) has to say its own.

---

## ~~GHOST-COAST-CHORD-BOB: a ghost was drawn on the straight line between its samples~~ DONE 2026-12-24 (coasting half 2026-12-23, lane MRW-17; the half under thrust 2026-12-24)

- A burning ghost now follows the curve its recorded velocities give (`CoastArcKick`; flight recorder design 15.11). A pair whose velocities do not fit its positions within 9 percent, or are too slow to read, keeps the line.
- Measured on the committed fixture flights by leaving out every third sample of each burn: the left-out sample is a median 15.7 m from the line and 1 mm from the curve (95th percentile 70 m and 1.0 m), 10,744 of 11,644 triples on the curve. Left out samples stand twice as far apart as real ones. On the pairs as recorded the line cuts a median 4 m inside the curve, 10,383 of 12,254 pairs change.
- Tests: `CoastArcTests.Burn_*`, the measurement itself among them (`Burn_HeldOutSamplesOfTheFixtureFlights_LieOnTheCurve`). Not looked at in the game beside a real ship.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~LEDGER-CLOCK-CROSSING-STALL~~: a slow frame each time the flight clock reaches a committed ledger row [the bursts in a rewatch FIXED 2026-12-23 (branch `claude/project-thread-15tdhl`, lane MRW-15 `2026-12-23_1628` green); the walks outside a rewatch CLOSED 2026-12-24, kept on purpose]

- Fixed: crew names are read once and kept, crew assignment rows are passed without a walk everywhere in flight, and in a rewatch visit the rows that only move a pool or record a world-first wait for the next walk something else needs (game actions design 15.5). A calm walk takes 26 to 30 ms.
- Closed, the walk at each pool or world-first row outside a rewatch: the burst this entry quoted (15 to 20 walks within seconds, worst frame 227 ms) was measured at a jump INSIDE a rewatch (REWATCH-JUMP-LEDGER-WALKS), which the 2026-12-23 fix covers; no entry records one outside. Coalescing there would leave money, science and reputation stale for the window, and stock can save in it: F5 has no warp check, and the pause menu saves while the warp rate stays set. A flush inside Parsek's own save can come after stock wrote the Funding node, so it would need a save hook, a timer and a flush at every live event, for a cost nobody has measured. Reopen only with a log of such a burst outside a rewatch.
- Closed, the silent projection walk (about 5 ms per crossing): it writes derived fields onto the shared rows, so its result cannot be kept safely, and 5 ms is not visible.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~ROUTE-REDOCK-STATION-LEG-DRAWN~~: the station's own leg between two docks at it is drawn over the real station when the station is the dominant vessel [FILED 2026-12-22 beside ROUTE-VISIT-EARLY-DOCK-RENDER, done v13; FIXED 2026-12-24 (1.0.6; cells, not seen in a game); logistics, visual, low]

What: a looped run that docks at a station, undocks, docks there again and flies on to another stop drew the station's recorded leg between the two docks as a ghost over the real station, when the recorded docked stack kept the station's identity. Cutting that leg by its interval key would take the second docked stretch, or the whole flight on, out of the loop, because the keys give a vessel one unbroken window. The same happened for a flight that starts docked at a station and docks back to it before it flies on.

Fix: a window with a hole. The leg is always whole recordings of its own, and a loop's members are recordings, so `RouteBackingMission.RemoveLinesCarryingTransport` collects the station's legs on a line it may not cut (`RouteIntermediateStopRender.HiddenLegRecordingIds`; `CollectOriginDepotLegs` adds the depot the flight starts docked at), `Mission.RouteHiddenRecordingIds` carries them (runtime only) and `MissionMemberWindows.ComputeTrimmedMemberWindows` leaves them out. The windows of the other members and the loop's span do not change, and the unit's build signature holds the ids. The part mask was not used: it hides parts and their sounds only, and a loop member with no visible part keeps its map icon, label, lines, Tracking Station marker, CommNet node and place as a watch target. Every one of those reads unit membership, so a leg that is no member shows nothing anywhere, like the station legs a key cuts. The summary line `IntermediateStopRender:` ends in `hiddenStationLegs=N [ids]`. A vessel the ship itself undocks and picks up again, neither a stop nor the origin, stays drawn. After a merged Re-Fly the docks and legs are read from the flight that counts (`MissionCountingFlight`), so a leg flown again from the undock does not bring the station back. Tests `RouteRedockStationLegTests`.

No fixture has the shape (all read on 2026-12-24): `bdock-redock-transfer-recorded` and `bdock-origin-redock-recorded` dock twice at one station, but their runs hold no such leg (their start, or their last stop, is that station), and `station-stay-recorded` goes A, B, A. The recording lane that would make one:
- Extend `harness/missions/station_pair_dock.py`: let `redockSecondTarget` run together with `returnToFirstTarget` and `thirdTargetName`, which it does not today, so the tug docks with Station A, twice in a row with Station B, then with Station C (STY-1's host `station-trio-rcs-lko` and its return lap).
- Cargo by the spec's seam steps: 20 Ore loaded at A, 5 given at each dock at B, 10 at C. The docked stack at B must keep B's identity, as it does in STY-1. Harvest it unsealed like `station-trio-recorded`.
- The route lane then pins `IntermediateStopRender: ... hiddenStationLegs=1` with that leg's id, and no ghost of Station B between its two docks.

---

## ~~ROUTE-TRIM-REDOCK-STATION-LINE-CUT~~: a trimmed route that docks twice at a station on the way does not draw its ship in the second docked stretch, when the station is the dominant vessel [FILED 2026-12-22 from the review beside ROUTE-VISIT-EARLY-DOCK-RENDER, done v13; FIXED 2026-12-24 (1.0.6; synthetic trees and the fixture `bdock-origin-redock-recorded`, not seen in a game); logistics, visual, low]

What: `RouteBackingMission.CollectSpanOffshoots` (Stop and mining starts, and a Default start whose transport left the origin undock as the peeled child) collects the station's line keys from each undock on with no upper bound. Measured worse than filed: not only the second docked stretch was cut but, through the nesting of the intervals, everything the ship flew after it, so the loop ended at the re-dock whichever vessel was dominant there, and the build refused the route `origin-span-mismatch`. A flight from a depot that docks twice at a station on its way could not become a route, untrimmed either.

Fix: `KeepTransportIntervals` takes back out of the station's keys every interval in which the transport flies or is docked again before the last dock (the intervals split at every dock and undock, so each is the station's or the ship's). It covers the start depot, the stations in the span and the mining start; an undock or merge that cannot be told apart keeps the old cut. The station's legs in between are then left out by the fix above. Saved routes: the stored keys and source refs stay, nothing is added to them, and `ComputeOriginStartExcludedIntervalKeys` leaves the kept stretches out of its plain-or-peeled comparison, because an older build cut them under both rules and a route saved then would otherwise read as plain and lose the ship's own leg. Trimming or creating the route again gives it the whole loop. Tests `RouteRedockStationLegTests`.

---

## ~~ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED~~: a station the player flew during the recorded flight holds its route from the start (DONE 2026-12-24)

- Seen 2026-12-23, lane RDK-6 on `bdock-station-flown-recorded`, run `2026-12-23_1026` PARSEK-FAIL: the ship delivers at Station B and undocks, then the player flies Station B back onto the ship with its thrusters (the T6.6 shape). The route is created (`windows=3 visits=2 folded=1`, net 15 Ore), but its one Send is held as `stop-0-endpoint-station-off-orbit:Moved:speed`: B is 2.52 m/s off, 2.00 allowed, and 113 m off its path, 511 m allowed. Nothing moved.
- Cause: mostly a misread. `StationMeetingPoint.TryStationVelocityAfterDock` lets the first section after the dock decide, here a 0.04 s stub with two samples 0.02 s apart, and that pair gives 2.52 m/s. The section after it gives 1.91 m/s, inside the limit. Every recorded dock with such a stub (six, four fixtures) reads about 0.76 m/s off.
- FIXED 2026-12-23: when that first section holds under 1 s, the coasting section touching it is read too (`TrySettledStationVelocity`), and `StationOrbitMatch.Classify` uses it only where the first reading says the station changed speed, so a route that matches today is unchanged. Tests: `AStationFlownDuringTheRecording_ReadsMatchWhereNobodyMovedItAfterwards`, `AfterDock_*`. RDK-6 green on it: `2026-12-23_1116` (1.91 m/s off, Ore A 50 to 35, B 15 to 30).
- FIXED 2026-12-24, the rest: a station that the recorded flight itself pushed by more than 2 m/s no longer holds its route, and a loop docks with the real one. The live station is compared with the orbit on which the flight's recordings leave it (`route-and-loop-rules.md`, "When a station counts as moved"; `StationLeftOrbit`, `StationMeetingPoint.HasLeft`), read up to the end of the repeated part or 60 s after the undock, so a later Fly of the station still counts as the player's push. The orbit at the dock is asked first and still passes, so nothing that ran before stops. The speed limit is the smaller of 2 m/s and 2% of the station's speed where the station has a piece of its own. The log says ` asLeft=... leftMiss=... leftSpeedDelta=...` where the orbit at the dock did not decide. The gap that such a push leaves is taken up by the coast before the dock (LOOPS-FOLLOW-STATIONS). RDK-6 still passes by the orbit at the dock (1.91 m/s). Owed: a recording with a real push of the docked pair; none has the shape.

## ROUTES-FINISH-1-0-6: finish and prove supply routes as a complete game mechanic (the 1.0.6 work) [FILED 2026-12-16 from the owner's messages of 11:40Z and 12:14Z; OPEN, item A1 planned (`docs/dev/plans/plan-route-warp-catch-up.md`), built and its lanes green 2026-12-22, C3 built and switched on 2026-12-23, the rest is test flights and play; status 2026-12-18: A7 BUILT (PR #3297, plan PRs 0 to 4) AND LIVE-PROVEN (plan PR 5: fixture `bdock-redock-transfer-recorded` from RDK-0 `2026-12-18_2039`, RDK-1 `2026-12-18_2053` and RDK-2 `2026-12-18_2008` green), B1's blocker ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP FIXED (PR #3298, shown fixed by LSD-5 `2026-12-18_1815`; the lane's push LSD5-SEPRATRON-NO-PUSH open), the depot debit over every stop ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY FIXED (PR #3296, plan PR 6; its lane owed, B12); owner decisions of section C taken 2026-12-16; status 2026-12-19: index and plans re-verified on main 12cd82b, owed reviews and cleanups listed in section D, owner cards C7, C3 planned, A1 build started; status 2026-12-20: A1 steps 1 and 2 and C3 steps 1 to 3 merged, Q1 ruled, every remaining step in 1.0.6 by the owner's word, order in `docs/dev/plans/plan-1-0-6-loops-and-routes-sequence.md`; logistics, medium]

What: the owner's scope for 1.0.6 (2026-12-16, 11:40Z): check and validate in practice the advanced supply route features: the route structure and trimming; complete routes that can be watched and that launch in the correct windows and at the correct intervals; delivery that is visually in step with the destination vessel. Plus whatever else is needed "so logistics / routes are fully finished and reliable". This entry is the one list for that work. 1.0.5 was released on 2026-12-16; route entries go under `## 1.0.6` in the CHANGELOG. Every route document, plan, ruling and handoff is indexed in `docs/dev/supply-routes-index.md` (2026-12-17).

Order of the remaining work (since 2026-12-23, loops and routes together): `docs/dev/plans/plan-one-launch-planner.md` section 4. Plans for this area, as detail and history: the one plan of all of it, split into features and tasks, is `docs/dev/plans/plan-routes-1-0-6.md` (rev 3, 2026-12-20; rev 1 Fable-reviewed); the feature plans are the warp catch-up plan for item A1 (`docs/dev/plans/plan-route-warp-catch-up.md`, rev 2, 2026-12-16, not built, every owner question answered, built from the owner's other account), the instant docks plan for item A4 (`docs/dev/plans/plan-route-instant-docks.md`, rev 2, 2026-12-17, paused, built from the owner's other account), and the trim BUILD plan (`docs/dev/plans/plan-route-loop-start-choice.md`, rev 3, every step merged). Item A7 has an analysis and plan (`docs/dev/plans/plan-route-repeated-docking.md`, rev 1, 2026-12-17, every owner question answered): its PRs 0 to 4 are merged (PR #3297, 2026-12-18), its PR 6 (the depot debit over every stop) is PR #3296, and its PR 5 (the fixture `bdock-redock-transfer-recorded` and two lanes) is PR #3311, flown green on the PC on 2026-12-18. C3 (two-station routes) is planned in `docs/dev/plans/plan-route-destination-lock.md` (rev 4, 2026-12-19, the station timing ladder), its steps 1a and 1b merged in PR #3323, step 2a built on branch `claude/route-ladder-2a`; no plan exists yet for the test flights of section B.

### A. Owner rulings of 2026-12-16 (12:14Z)

- A1. Time warp delivers everything that was due. "Warping adds everything that was theoretically delivered in the time interval", and the rule is the same for every kind of route. Today a single-stop loop route fires ONCE per orchestrator tick and snaps `LastObservedLoopCycleIndex` forward (`RouteOrchestrator.LoopCrossings.cs`, the comment "do NOT replay each skipped cycle"), while a multi-stop route replays the lowest owed cycle per pass up to `MaxCatchUpCyclesPerTick`; design 10.7 calls the collapse intended. The ruling replaces 10.7. Plan: `docs/dev/plans/plan-route-warp-catch-up.md` (rev 2, 2026-12-16, not built; every question answered: a Parsek time jump delivers like a warp, up to 3 runs keep their own History rows; built from the owner's other account). Points the plan settles: (1) every missed run of every route is processed in game-time order across routes, so a chain (fuel in, ore out) gives the same totals at any warp speed; (2) each run still passes its own gates at its own time (destination full, origin empty, partner link, station hold), so a run that could not have delivered still delivers nothing; (3) a bound on the work per tick, with the rest carried to the next tick rather than dropped; (4) what the Route History shows for a long catch-up (decided, C1); (5) the same rule for the unloaded and the loaded delivery path (design 7.4); (6) design 10.7 and 0.9 rewritten in the same change. `SkippedCycles` stays for runs a gate refused. Step 1 of the plan (clock and owed windows, pure, no behaviour change) BUILT 2026-12-19 on branch `claude/route-warp-catch-up-step1`: `RouteLoopClock.TryGetDockInstant` (closed form on a flat unit with no cut, hold, schedule or descent trigger, else bisection on the drawn clock; a descent-trigger unit was refused until REAIM-S4-DELIVERY-OFFSET-COLD-CACHE was fixed; since that fix (2026-12-19) it bisects like any other non-flat unit), `RouteOrchestrator.NextOwedWindow`, the persisted sparse flag `Route.CursorSeedPending` (`cursorSeedPending`, additive key) with `MarkCursorSeedPending` / `SeedPendingCursors`, and Activate / Send once / endpoint rescan clearing the flag; nothing in the live tick calls them yet (step 2 wires the queue and files every reset site); xUnit `RouteDockInstantTests`, `RouteOwedWindowTests` (new), `RouteCodecTests.RoundTrip_CursorSeedPending_SparseOmittedWhenFalse`. Step 2a BUILT 2026-12-19 on branch `claude/route-warp-catch-up-2a`: every cursor reset and way back to running filed by kind (plan Appendix B) and the flag set at each anchor-keeping one, still read by nothing (`RouteCursorResetKindTests`). Step 2b BUILT 2026-12-19 on branch `claude/route-warp-catch-up-2b` (the behaviour change): the route tick gathers every ghost-driving loop route's owed windows and flies them in one queue in time order across routes, one window at a time (single-stop one run per window, multi-stop one stop window at a time), each gated at its own instant; rows keep their write UT and carry `runUT` (additive key, the Route History lists the run at it); at most 64 windows or 4 ms per tick (4096 / 250 ms after a Parsek time jump until drained), the rest carried to the next frame, the route tick running every frame while a backlog is open; D5 and M5-1 deleted; `SeedPendingCursors` runs once no run is under way; `RouteLoopClock.TryComputeSecondsToNextDockCrossing` counts a hold unit to the drawn dock instant. Open points of plan Appendix B decided: a run under way finishes before the seed (source recovered, Send once mid-run), a multi-stop Basis Engage owes the cycle whole (the seed wins), the no-unit seed waits for a 60 game-second stretch without a unit (a frame after a load drops nothing), and a 2a save's long-set flag never lowers a cursor. xUnit `RouteWarpCatchUpTests` (new) and the fuzzer invariant `RouteTimelineFuzzerTests.OneBigTick_WritesTheSameLogAsOneSecondTicks`. Owed: IR-6 and IR-6T flights on their step 2b re-pin, and the lanes whose Parsek time jump or warp crosses several runs of an Active route re-read and re-pinned with their next flight (plan section 6); the first flights of step 5's lanes (T1.5, authored 2026-12-22: IR-6b and the second half of RVR-22). Steps 3 and 4 BUILT 2026-12-22 (`RouteRunTable`, `RouteEventRows`, `RouteHistoryBuilder.CatchUps`): from the 4th run of a warp or time jump a route's equal, evenly spaced runs are stored as one row, and the Route History shows more than 3 runs of one catch-up as one row per stop with totals (rulings R5, R8); xUnit `RouteRunTableTests`, and `RouteWarpCatchUpTests` now also pins that every caught-up run's cargo lands at its instant (A2 at warp).
- A2. Cargo arrives at the moment the route's ship is seen to dock. By design it does: a delivery fires at the recorded dock phase of the same loop clock the ghost is drawn on (`RouteLoopClock`, DEL-1 / DEL-2), and, when the route is locked to its destination station (state `Locked`, see A3), the looped approach ends on the live station at the recorded dock instant (`LoopStationAnchor`, the FINAL stretch), within one orchestrator tick (about one second of real time). Without that lock the ghost docks where the station was recorded, which can be far from the live one, while the cargo still arrives. Not proven: no lane and no in-game test watches the ghost and the destination's tanks together with the destination loaded. Owed: one check with the player at the destination (see B6), and under A1 the same check at warp, where several runs land in one tick and only the last one can be seen.
- A3. A route between two orbiting stations is checked by hand, and "looping should be done as close to the original flown route structure as possible". What such a route does today is NOT settled by code read, so the flight (B1) has to show it. Known: (1) the live approach (the ghost closing on where the station IS, `StationApproachPlanBuilder`, `LoopStationAnchor`) is built only when the station lock state is `Locked`; in every other state the approach is drawn from its recorded path, to where the station WAS; (2) a mission whose timing windows hold docks with two different outside vessels gets `StationPhaseLock` state `MultipleStations`: no lock to either, no live read of the destination, the extraction stays as it was, so a moved DESTINATION does not hold the route (`RouteStationOrbitGate` holds only on a `NotMatched` live read) while the start station still does through `StationOriginLock`, which changes no timing; (3) which state a TRIMMED station-to-station route reaches is unverified: the member windows are floored at the span start, so the dock at the start station may fall outside them and the route may read as a one-station route (`Locked`, or `NoConstraint` with a live read). Owed: fly it and read the `StationPhaseLock` line in the log, then build C3 (decided: lock to the destination station). LSD-5's flights of 2026-12-18 (`2026-12-18_1815`, `_1933`) created the trimmed route and ran it before the lane red on its push (LSD5-SEPRATRON-NO-PUSH), so the reading C3 waits on can be taken from their archived KSP.logs (being read 2026-12-19) instead of waiting for a green LSD-5. READ 2026-12-19 from those archived logs (results archive on the owner's PC): both flights built the same route (mid-tree origin Station A pid 2710512000, one stop at Station B pid 2710513000), but the loop's timing differed. `_1815`: `MissionPeriodicity Solve: ... method=unsupported-no-lock ... support=UnsupportedRendezvous` (no lock to either station), while the `StationMeeting` line read Station B from its dock (`source=dock ... class=Match miss=1.4m`). `_1933`: `Station route reading seeded: ... station=2710512000 name='Station A' ... lock=MultipleStations -> the route runs`, then `Solve: ... method=single-vessel-orbital ... lock=yes` and `StationMeeting: ... source=relative station=2710512000 ... phaseLocked=True`: the loop was phase-locked to the START station A, from a Relative section. So today a trimmed two-station route is never timed to its destination, and which lock it gets depends on what the recording holds (a dock-sourced B, or a relative-sourced A). C3 must make the destination the lock in both shapes; its plan starts from these two lines.
- A4. Instant docks (ROUTE-DOCKED-TIME-IN-RUN): ground stops built 2026-12-22 on branch `claude/instant-docks-local` (plan section 9.3), stops in orbit open. Ground stops of looped missions that are not routes built 2026-12-23 on branch `claude/mission-stays-local` (plan section 9.5, lane LSD-16 green). Before that it was paused work in progress in another account of the owner's. Plan `docs/dev/plans/plan-route-instant-docks.md` rev 2 carries the owner's seven answers of 2026-12-16 (O5 to O11: about 10 s pause at a ground stop, the station's lap in orbit, every route shortens at once, a stay that cannot be skipped is replayed and flagged, one up-front schedule over every wait place, routes first and looped missions later). Its step 1a code is on branch `claude/route-docked-stays-1a` (main merged in, the Fable review's three blockers fixed, 2026-12-19; PR owed). Not built from this entry; whoever resumes it should read A1 first, because both change how a run is counted (both plans now carry a section "A1 x A4": whichever lands second owns the closed form with cuts, folding of run rows on cut units and the O8 re-baseline under `CursorSeedPending`). C5's "waiting cuts" are largely this work by another name (see C5).
- A5. Pause then Activate: confirmed as intended. After Activate the route launches at once when its launch window is valid, and otherwise waits for the next aligned window (`RouteOrchestrator.TryActivate` -> `RestartLoopObservation` sets `LoopAnchorUT` to the press; `MissionLoopUnitBuilder` then phase-locks to the pad, station or transfer window where one applies). No backlog is delivered for the paused time, and A1 does not change that: a paused route was not due. Known and accepted: the schedule is counted from the press, so a rewind that replays the press at another time shifts it (design 0.9).
- A6. Coverage comes from play: test flights get built, and the owner creates missions and routes by hand in his career play test. The lists in B are what that play should touch.
- A7. Repeated docking at one stop (owner note 2026-12-17, "so I don't forget"): routes must analyse a player who docks and undocks the transport several times at the same stop. ANALYSED and PLANNED 2026-12-17: `docs/dev/plans/plan-route-repeated-docking.md` (code read on main `b7fad44`, nothing run). BUILT (PR #3297, plan PRs 0, 1, 2, 2b, 3 and 4; design `docs/parsek-logistics-supply-routes-design.md` 5.5.1) and FLOWN GREEN (PR #3311, plan PR 5, 2026-12-18): `Logistics/RouteVisits.cs` groups the windows into visits and the default analysis builds one stop per visit with the net cargo, at the first dock; an empty visit at another vessel is not a stop; a run whose every stop is at its own origin vessel is refused; a trim start or end and a Trim window row name a whole stop by any of its docks; the loop ghost renders every dock of a middle stop like a middle stop, and the plan's D3 (below) is FIXED (the transporter's line follows only the transport's parent at a two-parent re-dock; without the re-dock's target pid it stays as before, logged `unresolvedMerges=1`). xUnit `RouteVisitsTests`, `RouteTrimVisitsTests`, `RouteVisitStopRenderTests` (new), `RouteAnalysisEngineTests` (the `RD_*` cells, re-pinned from the PR 0 characterization). Plan PR 5 as built (the plan's LiquidFuel 100 / 40 became Ore 75 / 30 on LSD-5's host `station-pair-lko`, net 45): seam `PartAction button=transfer` takes an optional `amount=` cap; mission `station_pair_dock` gains an opt-in re-dock of the second station (`redockSecondTarget`, `secondTransfer*`); `RDK-0-redock-transfer-record` records the fixture (A loads 75, B receives 75, re-dock at B takes 30 back, commit unsealed); `RDK-1-redock-route-net-delivery` gates one stop at B with `netDelivery=[Ore:45]`, the route's dock UT equal to the visit's first dock and a Send of 45; `RDK-2-redock-bounce-route-offered` gates the bounce (an empty dock at B, then the real one: eligible, one stop of 75, a Send of 75); the two negatives (`rover-relay-c-recorded` still gives two stops, `bdock-second-dock-recorded` still gives one) are xUnit `RouteVisitsFixtureTests` over the committed fixtures. LIVE-PROVEN 2026-12-18: RDK-2 `2026-12-18_2008` PASS (one stop of 75, eligible, one FIRED cycle); RDK-0 `2026-12-18_2039` PASS on its fifth flight, harvested at once into the fixture (ten recordings, three docks), after two mission fixes in `station_pair_dock` (the back-off spun the tug and the second dock passed the spin to Station B: opt-in `stabilizeAfterUndock` SAS holds; then the empty tug's back-off threw it 275 m out: 4 s back-off and 900 s per dock for RDK-0); RDK-1 `2026-12-18_2053` PASS on it (`netDelivery=[Ore:45]`, the run ending at the first dock, A 150 -> 105, B 45 -> 90). Not built: a re-dock at a START-DOCKED (M1) depot is not folded into the origin (it stays a pickup or delivery stop there, as before). The plan's D6 (a re-dock flown from the station's half became a second stop at the transport ship itself) is FIXED 2026-12-22 on branch `claude/route-small-local` after the owner ruling of 2026-12-20 "Same station stop" (plan `plan-routes-1-0-6.md` T6.6): two windows whose part sets are crossed (each one's transport is the other's endpoint) are the same two vessels flown from different halves (`RouteVisits.FindFlipped`); which half is the ship is read from the flight's other docks, then the recording it starts on, then the side that flew more docks, then the earlier dock; the analysis reads the flipped window through a copy with its sides swapped and the station's identity (`RouteVisits.SwapSides`, `RouteAnalysisEngine.ReadFromTheShipsSide`) before it groups visits, walks the mining line, checks gains or charges the depot, so it folds into that station's stop with the net cargo, and mining between still makes two stops, both at the station. The readers of the recorded windows follow (`CollectFlippedWindowIds`): the transporter's line, the station parts a docked stretch hides, the mining start's carrier line, and the endpoint resolver's list of the route's own ships (`RouteEndpointTransfer.CollectTransportIdentities`). Recordings, windows and saved stops are untouched. A single dock flown from the station's half has no second window to be compared with and stays as recorded. Limit found in review (2026-12-22, failing test first): a ship that left a module on the station at the undock, then the station flown back onto the ship, was offered with its one stop at the player's own ship. The undock is not booked there (`CompleteRouteConnectionWindowAtUndock` refuses a split whose sides are mixed), and `CameFromOpenDock` read the station with the module as a pair that never parted. It is now refused as a dock with no recorded undocking, because a part of the ship is on the other side of the later dock; so is a flight that carried a payload on and docked to a stage it had dropped, which the part ids cannot tell from it (`RouteUnclosedStayTests.ModuleLeftOnTheStation_*`). Two complete docks whose transports share a part stay as recorded (design 5.5.1). Pinned by the `RD_*Flipped*` cells of `RouteAnalysisEngineTests.RepeatedDocks.cs`, the flipped rows of `RouteDepotDebitTests.Default_MidTreeDepotOrigin_RepeatedDocks_DrawReadsVisits` (the depot pays the same in both directions) and of `RouteVisitStopRenderTests`. Not flown: owed, a recorded flight on which the player switches to the station after the undock and flies it back onto the tanker, and a dispatch lane on it checking one stop with the net cargo. A route stored before this build keeps its stops, and its Trim window greys Apply while the ticks are unchanged, so re-creating the route is the way to get the single stop. The text below is the analysis as filed. Today every dock and undock pair is its own cargo window and its own stop; one dock that moved nothing refuses the whole flight with "No delivery" (pinned by `AW_KscRun_EmptyFirstDockWindow_NotExempt`); cargo is counted per dock, so 100 in and 40 taken back is "deliver 100, pick up 40". The plan folds consecutive cargo windows at one vessel into one visit when the route is analysed (recordings, windows, stored routes and proof hashes untouched; no save format change). Owner decisions of 2026-12-17 (decision cards, plan section 7): one stop, all its cargo arrives at the FIRST dock and a last stop ends the run there; the cargo is the net total; only a dock at another vessel or mining in between starts a new stop, with no time limit; a dock that moved nothing at another vessel is ignored instead of refusing the flight; routes created before the build stay as they are. Three rare shapes keep two stops as today, as engineering fallbacks (plan 5.1): a port dock and a claw grab at one vessel, a re-dock flown from the other half, a vessel that is somewhere else at the second dock. Build plan: PR 0 (characterization tests, and distinct endpoints in the synthetic multi-window test helpers, which all share one endpoint today) to PR 6, plan section 6. Found on the way, each read and not run (plan section 3): the depot debit bug ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY (own entry above, fixed 2026-12-18), D3 (the station's own leg between the undock and the re-dock may be drawn as a ghost over the real station, `RouteBackingMission.cs` intermediate stop render), D6 (a re-dock flown from the station half flips which side is the transport; fixed since, see above).
- Recording lanes for three missing flight shapes, AUTHORED 2026-12-22, all green 2026-12-22 and 2026-12-23 (each records a fixture, no route): `RDK-3-origin-redock-record` (T6.1: two docks in a row at the station the route starts from; fixture `bdock-origin-redock-recorded`), `RDK-4-station-flown-redock-record` (T6.6: the station flown back onto the ship; fixture `bdock-station-flown-recorded`) and `STY-0-station-stay-round-trip-record` (T5.0c: five laps docked at the second station inside a round trip; fixture `station-stay-recorded`; three INVALID flights on 2026-12-22 by the mission's own fault, green once reworked). One mission, `station_pair_dock`, with one opt-in third leg each; host `station-pair-rcs-lko` is new for the last two. Fixtures harvested; route lanes RDK-5, LSD-14 and RDK-6 green 2026-12-23 (RDK-6 after the fix of ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED).
- A to B to a different C (R8), BUILT 2026-12-23, flown green the same day (LSD-18; the round trip A to B to A is LSD-14): the ship waits docked at B, with no cap, until C lines up; C has its own reading and holds the route when it is gone or moved. `docs/dev/plans/plan-one-wait-schedule.md` 4.4. The ship closes on live C, and on a round trip on live A at the return dock.
- T5.0b, the three-station recording lane: green 2026-12-23 on its second flight. `STY-1-three-station-stay-record` loads at Station A, delivers at Station B, stays docked there three laps on rails and flies on to Station C with the rest (STY-0's mission with the new parameter `thirdTargetName`; new host `station-trio-rcs-lko`, Station C 8 km behind on the same orbit). Harvested into `station-trio-recorded`; LSD-18 flies on it.
- T5.0d and T5.7b, the flights with stations round other bodies, recorded 2026-12-24 (each a fixture, no route): `DSS-1-second-duna-station-dock-record` (`duna-two-stations-recorded`: Kerbin's ground, a Duna station, a second Duna station, the first recorded trip between planets with two docked stops) and `MDK-0-minmus-docking-ship-record` (`minmus-dock-ship-recorded`: a ship with a free docking port in Minmus orbit). `DSI-1-duna-station-ike-orbit-record` (`duna-station-ike-recorded`: the Duna station flight on to Ike; looped, it misses Ike by 1.2 to 6.1 spheres, planner step 5.1). `MDK-1-minmus-station-dock-record` (`minmus-station-recorded`: Kerbin's ground to a station round Minmus). `DSL-1-duna-station-landing-record` (`duna-station-landing-recorded`: that Duna station flight down to Duna's ground; looped, it lands on its recorded spot every time). Played through the rules headless (`SituationMatrixTests`), the Duna flight as a route delivers at both stations but is timed to neither: its ship docks up to 1,022 km from the live second one (planner step 5.2, ROUTE-GROUND-SECOND-STATION-NOT-TIMED), and is hidden for 188 s between them (LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS). `DSI-2-ike-station-dock-record` (`ike-station-recorded`: the Ike flight docks there with a station too; as a loop and as a route it meets Ike and is timed to neither station, up to 1,007 km off at Duna and 352 km at Ike, planner step 5.2).

### B. Built but never proven in a real game (test status 2026-12-19, main 12cd82b)

Green today: rover routes on Kerbin (RVR lanes, with the middle-stop render RVR-22 and the proof across a cold load RVR-23), depot-start and mining-start trim by seam command (RVR-24, RVR-25, MINE-16), reload / revert / Re-Fly / rewind through surface routes (IR-1, IR-2, IR-3, IR-12, IR-13, RS-2, H58), a KSC to Mun route delivered with the player at the Space Center (IR-5), warp across many runs (IR-6, IR-6T), the claw (AST-3), one modded in-game batch (MC-6), the sealed split chain gate (SSC-1), repeated docking at one stop (RDK-0, RDK-1, RDK-2, 2026-12-18), the looped dock to a live station (LSD-0, LSD-1, LSD-2). LSD-5 (B1) has been green since 2026-12-19. Not green: V18T (re-aimed 2026-12-13, not re-flown), GUI-25 and GUI-26 (B4).

- B1. A trimmed route between orbiting stations. DONE, LSD-5 is green (`2026-12-19_1702`). History: it first stopped on ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP, fixed by PR #3298 (the epoch-shift jump in a rotating frame turned the unpacked station's orbit with Kerbin) and shown fixed in game by the re-flight `2026-12-18_1815`; that flight then stopped on the lane's own push (LSD5-SEPRATRON-NO-PUSH: the Sepratron burned out and Station A did not move), so the origin hold is still not seen in game. The forward jump (the FF button, warp to a time) did the same to loaded orbiting ships: FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS, fixed 2026-12-19 (not yet seen in game). Re-aimed 2026-12-19 (branch `claude/seam-move-station`): LSD-5 now moves Station A with the new seam verb `SetVesselOrbit` and puts it back. LIVE-PROVEN `2026-12-19_1702`: the origin hold and its resume are seen in game (B1 done; B2's start-station half done, its destination half waits on C3).
- B2. A route that holds when its station is moved and resumes when the station is back, start station and destination both.
- B4. The Trim window itself: Apply (RVR-30) and Create Paused (RVR-26) are pressed and green; GUI-26 owes a re-flight.
- B6. The route ship docking on screen as the cargo arrives, with the destination loaded (A2).
- B7. A planet-to-planet route (Duna) flown through real warp to a real delivery, as a gated lane. Its launch windows are gated by an in-game cell only (H34); IR-5's early flights saw the KSC to Duna route fire and deliver, unpinned. The remainder of FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH (a Minmus depot route, a Duna or Ike station route, a career twin of the inter-body fixture) is part of this item; since 2026-12-24 there is a recorded flight to two Duna stations (`duna-two-stations-recorded`) and a flight to a station round Minmus (`minmus-station-recorded`), whose route lane is IR-17 (live-proven 2026-12-24, `2026-12-24_1120`: two deliveries, the first watched from the station). Proposed order (index, "Build order"): after the trajectory solver's W1 landing step, which moves delivery times, and after REAIM-S4-DELIVERY-OFFSET-COLD-CACHE. DONE for Duna 2026-12-24: lane IR-16 is live-proven (`2026-12-24_0753`), two deliveries of the save's Duna route, the first watched from the station; headless (`RouteTimelineLaneTests`) both land whole at whole turns of the station, and the drawn ship is about 21 m from the live station at the dock (5 m as recorded, the rest a steady 0.03 s of the wait round Duna, which has no approach plan to take it up).
- B8. A linked round-trip pair actually dispatching in turn. Lane IR-16 (live-proven `2026-12-24_0753`) links the Duna and the Mun route of one save and each flies twice, in turn. "Every N loops" live: lane IR-18 (first flight `2026-12-24_1023` red: the Duna route's interval stays at every loop while an earlier run is still finishing; it flies again on the fix). Owed: a true pair, A to B and B back to A. No fixture holds two flights between the same two stations in opposite directions, so it needs a recording.
- B9. Routes on the modded installs beyond MC-6, and on the copy of the owner's own game.
- ~~B10. Rewind, Re-Fly, F9 and a cold load through a running ORBITAL route.~~ DONE 2026-12-24, all green. F9 and cold load: lane LSD-17 green 2026-12-23. Rewind to Launch: lane LSD-20 green `2026-12-24_0741`; headless (`RouteTimelineLaneTests`) the later deliveries come again once, at the same instants, for a launch in a wait and in a run. Re-Fly and merge: lane LSD-21 green `2026-12-24_0744`; the same headless cells pass.
- ~~B11. The clamp half of the mining start (ROUTE-LOOP-TRIM): a launched miner that delivers more than it mined gets only the mined part.~~ DONE 2026-12-24: lane MINE-17 (`2026-12-24_0808`), 3 Ore of the 43 on board; its save is `miner-launch-recorded`.

Old test-program entries to re-read against this list before anyone works on them, because part of each is already done: INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER, HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND, FIXTURE-CAREER-ROUTE-WITH-REWIND-POINTS, FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH (IR-5 flew the Mun half), FIXTURE-DUNA-PARK-RECORDED-LANE-PENDING. Also open in this area: LOOPED-DOCK-LIVE-STATION (leftovers), and the cleanups and reviews of section D. ROUTE-LOOP-TRIM was closed on 2026-12-17; its owed lanes are B1 (LSD-5), B4 (a lane that applies a trim through the window) and B11 (the mining-start clamp).

### C. Owner decisions of 2026-12-16 (decision cards, 12:54Z to 13:07Z)

All six questions this entry opened with are answered. Nothing here waits on the owner.

- C1. Route History after a long warp under A1: one row per run while the runs are few, and one summary row with the exact totals when a single catch-up covers many. Up to 3 runs of one catch-up keep their own rows, more become one summary row (owner card 13:07Z; plan `docs/dev/plans/plan-route-warp-catch-up.md` 4.8).
- C2. A source that runs dry under A1: the run delivers nothing. The stock rule the owner kept on 2026-12-12 stands (a refinery makes nothing while the player is away), each run still passes its own gates, and a run with nothing to take counts as held.
- C3. Two-station routes (A3): lock the route to its DESTINATION station: the launch is timed to it, the approach closes on the live station, and the route holds when that station is moved (owner ruling 2026-12-16). Owner rulings of 2026-12-19 (cards and words; plan `docs/dev/plans/plan-route-destination-lock.md` rev 3 section 2): the station timing is a per-run FALLBACK LADDER, "Ladder, all four steps": rung 1 fly exactly as recorded when both stations line up (start station exact, destination within its tolerance); rung 2 free extra whole laps on a coast the ship already flew (same burns, same fuel, up to about 30 laps); rung 3 a solver near-copy within +10% delta-v or 5 m/s, whichever is larger (in 1.0.6 since the owner's word of 2026-12-20; its extra fuel CHARGED to the route's source); rung 4 after about 2 Kerbin days with no earlier rung, timed to the destination only (the ship leaves from where the start station was recorded; the earlier Q4 card is superseded, that look is the last rung only). So the start station now also times the launch (rung 1), not only holds it. Also ruled: Q3 no route ship while the destination is moved; Q5 existing routes take the new timing at once, even where waits grow; Q6 looped non-route missions that start in orbit and dock with one station change the same way in 1.0.6. Ruled 2026-12-20 14:43Z (card "Wait docked at B"): Q1, a route A to B to C leaves A when B lines up, waits docked at B whole laps of B until C lines up, then flies B to C as recorded, each leg on its own ladder, with instant docks' docked wait. Ruled 2026-12-20 14:57Z (card "Yes, at one planet only"): F3, rung 3a may fly a solver-made transfer between two stations round one planet, moon systems keep the "no per-leg Lambert" ban. Ruled 2026-12-19 23:33Z: R-1 the 2 Kd cap is a LOOKAHEAD (no rung 1 or 2 launch in the next 2 Kd: the run flies at once on rung 4), R-2 the EARLIEST of a rung-1 and a rung-2 launch is taken (no strict rung order). Done: plan rev 2 and step 0 cells (`RouteDestinationLockTests`) merged in PR #3317; the station-moving seam `SetVesselOrbit` and LSD-5 green in PR #3319. Step 1a (the destination lock and its hold) MERGED in PR #3323 (e08c66c21a; LSD-6 green `2026-12-20_0001`), with the plan's R-4 (`RouteBackingMission.ChooseDestinationStopIndex` names the FIRST orbital stop that is not the start station, so A to B to C and A to B to A are both timed to B; a later station has no reading of its own until step 6) and step 1b (every station reading line, `Station loop ...`, `Station route reading ...`, `Station route origin reading ...`, ends its tokens with ` lock=<State>`) on the same PR; lane `LSD-6-route-destination-lock` hold half authored (it pins `lock=Locked` / `lock=NotMatched` on Station B's reading lines). Its first flight (`2026-12-19_2244`, PARSEK-FAIL(expectations)) held and released correctly but the route never ran after the restore: the loop clock changes with the station lock (Locked: timed to B, cadence 1957 s; Moved: the plain clock, cadence 165 s) and the cursor the held crossing snapped on the plain clock (22) was carried verbatim onto the locked one. Fixed on the same PR: the route stamps the clock its cursors count on every lattice unit (keys `backingCadenceSeconds` / `backingPhaseAnchorUT`, additive, now written for every ticked loop route) and `RouteOrchestrator.ReconcileCursorClock` converts the cursors at any clock change, both ways (cells `StationLoopCancelTests.RouteHold_ClockChangesWithTheStation_ResumesAtTheNextDueWindowOnce` / `RouteHold_WindowDeliveredBeforeTheMove_NotOwedAgainAfterTheReturn`); a route saved before the stamp (1.0.5, its cursors counted on its old clock, Q5) has its cursors clamped at its first tick into the current cycle of the clock it loads on, so it owes at most the current window and never stalls (`RouteOrchestrator.ClampUnstampedCursorsToLoadClock`, cells `RouteReservedCadenceTests.UnstampedOldSave_*`); a pad-to-station route is left open as ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE; the lane gates the conversion line. Step 2a (rung 4 alone and Q6, routes untouched) BUILT 2026-12-20 on branch `claude/route-ladder-2a`: a looped mission that is not a route and whose only constraint is one locked station (it starts in orbit and docks with one station) builds the lone station schedule (`MissionPeriodicity.TryBuildLoneStationSchedule`: the station the only pinned anchor, leftover 0, never pending; `MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule` keeps a route's backing mission on the station-period lattice until 2b; xUnit `LoneStationScheduleTests`, the flipped `RouteDestinationLockTests.OneOrbitStartConstraint_LockedBuildsTheLoneStationSchedule_UnlockedNone` and the Q6 host cells); `bdock-redock-transfer-recorded` hosts the Q6 shape (its tug leg, Station B relative-sourced, no approach plan until gap 9), lane `LSD-9-lone-station-loop` authored, never flown. Step 2b part 1 (the pure station ladder, no route wired) BUILT 2026-12-20 on branch `claude/route-ladder-2b`: `Missions/StationLadder.cs` and `MissionRelaunchSchedule.Ladder.cs` (the origin constraint and station roles, S the forced anchor, the strict list, rung 1 = the earliest S-grid launch with every strict station in tolerance inside the 2 Kd lookahead, else rung 4 on D's grid, the rolling base, the per-cycle commitment; xUnit `StationLadderScheduleTests`). Step 2b part 2 (the route wiring) BUILT 2026-12-20 on branch `claude/route-ladder-2b-wire`: a route between two orbiting stations whose start station reads Match and whose destination lock is on runs the ladder (`MissionLoopUnitBuilder.TryApplyStationLadder`, ahead of the Solve gate; the start station's bias in `SO:` and the chain base in `LB:`); the route stores the chain's base and announced launch in sparse keys `ladderBase*` / `ladderNext*` (`RouteCodec`, additive), records them on every ladder tick (`RouteOrchestrator.RecordLadderBase`, never past the smallest cursor + 1) and copies them into the backing mission (`RouteBackingMission.CopyLadderChain`); an existing route switches at once from its cursors (a stamped cursor whose old-clock launch of the next cycle has passed gives a real base, the run in flight keeps its launch; any other a virtual base at the build; `RouteLadderChain.ResolveForBuild`); every cursor reset clears the base, the load reconcile restores the save's, a unit that leaves the ladder clears it with one Info line; the dock instant on a ladder unit is the launch plus the recorded launch-to-dock time (`RouteLoopClock.TryComputeLadderDockInstant`, checked against the drawn clock, else the bisection); ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE fixed with it; xUnit `RouteStationLadderTests`, `RouteStationLadderFixtureTests` (over the LSD-6 host); lane `LSD-6-route-destination-lock` re-pinned for the ladder; its first ladder flight (`2026-12-20_0622`, PARSEK-FAIL(expectations)) ran the route right (cycles 23, 24, 25 FIRED, A 15, B 180) but red two over-tight pins: the derived-base line prints in the 8000 jump's catch-up, before `lsd6-held`, and cycle 24 flew on rung 4 at 8300.26, not rung 1, because the flight read Station A out of step with B from its first build (no A launch of the lookahead had B inside its tolerance; reproduced by `RouteStationLadderFixtureTests.Lsd6Restore_StartStationOutOfStep_Cycle24FliesOnRung4AtOnce`, A 5 s ahead of the save), re-pinned to take rung 1 or 4, re-flight owed; the start-station reading moved because the lane's TimeJumps move the clock with the loaded, focused Station A frozen, so A reads (jump mod T_S) seconds behind after each jump (`biasS=-298.18s` after the 300 s jump to 4200; LSD-6 keeps its jumps and its two-rung pins, the step 3 lanes warp on rails instead). Step 3 BUILT 2026-12-20 on branch `claude/route-ladder-3`: the seam op `SetVesselOrbit op=phase dDeg=<deg>` (a station moved along its own orbit, every other element kept; its own commit); gap 9, the approach plan docks at the dock the route's destination lock chose (`StationLockResult.HaveDock` / `Dock`, read by `StationApproachPlanBuilder`; a route whose destination dock is in-tree, the redock fixture's second visit, had none); gap 7, an active pad + station route whose station schedule has found no launch yet shows the existing recheck line ("Tries the held run again on <date>", the date the rolling scan looks again, `MissionRelaunchSchedule.TryGetNoLaunchRecheckUT`) instead of "No run scheduled"; lanes `LSD-10-route-ladder-timing` (the timing half with B6: rung 1, the approach plan, Station B loaded at the first dock, a save / load mid-wait, B moved along its orbit mid-wait and back), `LSD-7-route-stations-out-of-step` (rung 4 from the first launch, no hold) and `LSD-8-route-ladder-warp-vs-jump` (on the redock fixture: `station-pair-lko` holds no route flight), every number from `RouteStationLadderFixtureTests.LaneLsd*`, first flights owed. Read, by design (plan 4.6 item 3): after the destination moves and comes back, every rung-4 launch the moved build published (8 on that host) stays rung 4, so for up to 8 runs the route ship leaves from where the start station was recorded (about 1.35 s, about 3 km, off the live one) while both stations are in step again. Step 3 MERGED in PR #3356 (880c1965f9); its lanes green: LSD-10 `2026-12-20_1047`, LSD-7 `2026-12-20_1124`, LSD-8 `2026-12-20_1035`. Steps 1a to 2b merged in PRs #3323, #3349, #3351 and #3353. Step 4 (rung 2: a run may fly up to 30 more whole laps, or fewer, of a coast recorded on rails, when that makes it meet the destination; and a round trip A to B to A counts a launch only when A is at the recorded place for the return dock too, R-3) BUILT 2026-12-21 on branch `claude/project-thread-3n1blr`: `StationLadderCoast` / `StationLadder.MaxExtraLaps`, the laps in `LadderLaunch.Laps` and the route's saved `ladderBaseLaps` / `ladderNextLaps`, the longer run in the span clock, the dock instant and the "arrives" text, `StationOriginLock.ReadReturn`; found on the way and fixed: a run with extra laps parked one rounding step before the span end, so a route whose dock is its last instant never delivered. xUnit `StationLadderExtraLapsTests`, `RouteStationLadderCoastFixtureTests`; lane `LSD-11-route-extra-laps` on `station-phasing-recorded`. R-2 ASKED AGAIN 2026-12-22, THE OWNER'S ANSWER IS PENDING: taking the EARLIEST LAUNCH picks runs with about 27 extra laps on that fixture and delivers no more often than waiting (about every 16.4 h either way). Built meanwhile, as recommended: "docks soonest" (`LadderLaunchRule.DocksSoonest`): when the next 2 Kerbin days hold a good launch, the smallest launch + changed laps x coast lap over all start-station laps, a lap left out counted like a lap added; there the runs then fly 0 or 1 extra lap (61666, 120380, 179094, 237808). `StationLadder.LaunchRule` is the one line to set back to `EarliestLaunch`; LSD-11 pins only the first launch, the same under both. If the answer is to send ships between line-ups as well, rung 4 needs a new case in `MissionRelaunchSchedule.LadderScan`. Not built (plan 4.6 item 7 b): a station moved while a run is under way and put back before that run docks does not give the run back; the route's stored launch is cleared while the station is off (`RouteOrchestrator.ReconcileCursorClock`), so the route is timed anew from there (rung 1 runs were already like that; an extra-laps run is longer, so it is easier to hit). Owed for 1.0.6, all of it by the owner's word of 2026-12-20 14:45Z ("these all look like things we can work during the next few days and integrate in this version"): step 5 (rung 2 on a coast under one lap; BUILT 2026-12-22, `StationLadder.DirectHopLapsEnabled` on: the clock waits in the middle of the coast and flight, map, Tracking Station and Space Center draw the ship on round its orbit by the coast lead (the Space Center's 25 km cull hides it there), a launch that counts laps keeps its coast when a new station reading crosses the useful-laps limit (`StationLadder.RunningCoastLapSeconds`; the save keeps that coast's lap since the review), xUnit `CoastLeadDrawingTests`, `RouteStationLadderDirectFixtureTests`; review blocker FIXED 2026-12-22: when an announced launch no longer lined up after a small change of a station's orbit, the search for a new one started at the run before it and could find one in the past (a ship in mid-flight and a delivery owed at once for a run nobody saw; on LSD-12's orbits 59763 became 57805 and 67592 became 10831). It now starts at the clock of the build (`Mission.RouteLadderBuildUT`, `MissionRelaunchSchedule.LadderEarliest`), launches that have flown stay as they were, and runs a long warp jumped over are still owed (plan 4.6 item 4, xUnit `StationLadderRebuildClockTests`: 3768 rebuilds); not seen in game yet; second review blocker FIXED 2026-12-22: with the approach correction growing inside the extra lap, the map sampled the ship up to 0.125 s off the held time, so its coast lead read 0 and the map icon stood still, up to about 360 s of orbit from the 3D ghost, until the hold ended (on LSD-12's numbers). The map, Tracking Station and markers now sample the held time exactly and carry the correction in the lead (`CoastLeadClock`, `GhostPlaybackLogic.ResolveStationApproachMapUT`; xUnit `EverySurfaceDrawsTheShipWhereTheFlightGhostIs_ThroughTheWholeHold`: every surface, second by second, ramps before, in and after the hold and no approach); the Space Center still draws the ship without the correction; not seen in game yet; found by the same review and FIXED 2026-12-22: changing the cadence of a two-station route forgot its chain base but kept the old loop anchor, so the chain started over in the past (a ship in mid-flight and one delivery at once). The chain now goes on: cursors and base stay, and the next launch is searched from the clock of the build (`RouteCadence.ApplyMultiplierToLadder`; xUnit `RouteStationLadderTests.CadenceChangeOnALadder_KeepsWhatFlew_AndLaunchesNothingBeforeTheChange`); lane `LSD-12-route-direct-hop-laps` authored 2026-12-22 on PHC-1's fixture `station-direct-recorded` (numbers from `RouteStationLadderDirectLaneTests`), owed: its first flight, which must show the ship on its orbit half way through the extra lap, `coast extra lap: ... mapGapKm=` small in flight and in the Tracking Station, a load in the middle of it, and the dock on time), step 6 (A to B to C per leg, waiting docked at B, after instant docks' docked wait), step 7 (rung 3); order in `docs/dev/plans/plan-1-0-6-loops-and-routes-sequence.md` (R3, R4, R8, R9). RULED 2026-12-23 11:31Z (card "Yes, extra fuel up to 2%"): rung 3 is no solver transfer. Every route between two stations round one body circles whole laps between the two parts of its departure burn until its destination is in place, free wherever the two orbits leave room and for at most 2% of the start station's orbital speed elsewhere, charged to it; rung 4 only where no such orbit exists (this replaces R-1, the +10% or 5 m/s and F3 for these routes; plan `docs/dev/plans/plan-route-catch-up-hop.md`). The pick, its save node and the drawing in every scene are BUILT 2026-12-23 and switched on (`StationLadder.CirclingEnabled`; xUnit `CirclingDepartureTests`, `StationLadderCirclingTests`, `RouteStationLadderCirclingFixtureTests`, `CirclingOrbitDrawingTests`). The way back and the leg on to a third station circle too (same test classes; round trip LSD-14 with B 180 degrees on: 15 laps instead of 807). RULED 2026-12-23 14:00Z: the same rule for routes between planets and moons, after these (plan section 8). Station A pays the extra fuel once a run (`RouteCirclingFuel`, row `RouteFuelDebited`; `RouteCirclingFuelTests`, `RouteRoundTripStayLaneTests`). Owed: the test lanes, one of them with a start station that has a tank for the ship's fuel (Station A of the LSD fixtures has no monopropellant tank, so those runs charge nothing). Lane finding 2026-12-23: a seam TimeJump leaves the focused station where it is on its orbit, so a jump that is not a whole number of its laps puts the two stations out of step and the ship circles; the station lanes now jump whole laps or warp.
- C4. Limits that are final for 1.0.6: no crew delivery; one route per recorded flight; ElectricCharge is never route cargo; a deleted route loses the cargo it has taken (owner ruling 2026-11-20); a run in flight cannot be cancelled (Pause keeps taking effect after the current run); a route connects by docking port or claw only (no fuel line, crossfeed or mod hose).
- C5. The two items the trim plan marks "later" are both IN 1.0.6: cutting waiting time out of a loop, and a flight that qualifies as a route only once trimmed. "Waiting cuts" is option D of the owner's 2026-12-12 trim analysis (its decision 6, then "later"): docked and landed waits inside a loop collapse automatically, orbit waits are cut in whole station orbits, and it could later shrink a mining wait to its real drill time. That is largely A4 (instant docks) by another name, so the two should be planned together (proposed 2026-12-19, not an owner ruling; `docs/dev/plans/plan-route-loop-start-choice.md` section 3, `docs/dev/plans/plan-route-instant-docks.md`). The trimmed-only half is BUILT 2026-12-22 (end of this item). The owner said on 2026-12-16 that the work starts in the owner's other account ("here we just get organized"); on 2026-12-19 he asked for route work to start in this project, and who builds it waits on his card. Found while planning the trimmed-only half and FIXED first (2026-12-22): an earlier end could skip the untracked-gain check that refused the whole flight. The check runs only when the walk back from the last kept dock resolves, so a flight refused for free cargo at its last dock, cut back to a dock whose walk falls back, read eligible and would deliver that cargo for nothing. `RouteAnalysisEngine.AnalyzeDefaultStartWithEnd` now refuses an unchecked early end `untracked-gain-in-flight` when the whole flight fails that check, or the flow closure (`FlightGainRefuses`; cells `RouteTwoDropFlowTests.EarlyEnd_*`). A review the same day found it asked only the flight's last dock: with docks A, B, C where B proves the gain and C's own check cannot run, the end at B was refused and the end at A offered. It now asks every dock after the chosen end, each read as if the flight had ended there (`EarlyEnd_GainProvenAtAMiddleDock_Refused`). No player could reach it before the trimmed-only offer: a trim was open only to a flight that qualified whole. BUILT (trimmed-only half, 2026-12-22, plan row T4.2): a flight refused as a supply route of which a part qualifies is a Candidate in the Logistics window; its hover says only part of it can be a route, and the Create Route window opens with that part ticked. `RouteTrimService.TrimOfferSearch` tries the starts in time order and for each the ends from the last back, at most 60 choices and 4 dry builds per refresh, and `TrimOfferCache` remembers the answer until the committed recordings change; the rows of a refused flight come from `RouteAnalysisEngine.DescribeRecordedRun`. The commit prompt still speaks only of whole flights. Design 6.8, cells `RouteTrimOfferTests`. Open: lane RVR-26 flew green on 2026-12-22 (`2026-12-22_1815`). Owed: a really flown flight of this kind (A6), and the waiting cuts.
- C6. Every item of B gets a test flight: lanes for B1 to B10 (B11 was already owed as a lane). The owner's play (A6) is extra coverage, not a replacement for any of them.
- C7. Owner cards of 2026-12-19 (route plans audit): A1 and A4 are built in this project, A1 first, and C5's waiting cuts are built with A4 (card "Warp first, then instant docks"); the never-built `Re-target` and `Revalidate` route actions are dropped, a route whose endpoint is gone or whose source changed is created again (design 6.1, 6.6, 10.1, 10.2, 10.15, 10.16); depot routes with several stops made before #3296 keep their old charge and the 1.0.6 changelog says to create them again (ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY); route PR descriptions keep the "Requested by" line.

### D. Owed reviews and cleanups (listed 2026-12-19 by the route docs audit; each is owed work already promised, not a new ruling)

- Left by items of B and D that are done and archived: a look in game at the Logistics rename field losing focus (D7); a lane whose transport refines on the way to a depot stop (D12); a lane for a trimmed leg that ends just short of its last dock, and an untrimmed route of that shape is still created (D13); RVR-26's pin on `Endpoint named by a recording`, not flown (D14); the next run of the in-game middle-stop part mask test (D6); a forced stop (`FlightRecorder.ForceStop`) forwards no harvest windows its recorder still holds, code read only, unchecked (D3).
- ~~Supply routes to another planet drift off the true transfer window~~ (REAIM-PAD-ALIGNED-WINDOWS-DRIFT, archived). DONE 2026-12-24 for routes and for loops switched on before 1.0.6, from their next launch, with no new key (owner ruling 2026-12-23 21:04): the run on its way at the first load is finished, and paid out, on the clock it was started with (missions design 7.5a, logistics design 8.2a). Tests `RouteTimingHandOverTests`, `LoopTimingHandOverTests`, `LoopHandOverLaneSpecTests`. Known limit, not fixed: a save flown in 1.0.6, then 1.0.5, then 1.0.6 again makes the ship under way jump once. FIXED 2026-12-24: whether the true windows have room was asked with a day of the target planet for every arrival, also at its moons and stations. A flight to Gilly with room for one lap (388,587 s) but not for a launch day beside it took the true windows and then launched only every second one; a flight to a station 15,000 km over Eve (136,733 s round) had its wait cut short and jumped 10,000 km; Hale of Outer Planets Mod (23,555 s against Sarnus's 28,500 s) was refused windows that fit. Both room checks now read one wait (`LongestArrivalWait`). No launch of the 183 units built from the recorded and made-up flights moved. Tests `RoomToWaitTests`. Left: a landing on a moon that turns by itself is counted with one lap although it waits longer when its arrival may not turn, which is only known later; a flight that starts at a moon keeps its own sum (`LongestWaitAtTarget`).
- D4. Rebuild the logistics design PDF on the PC (`python scripts/build-design-pdfs.py parsek-logistics-supply-routes-design`): the design doc changed after its last build (#3296, #3297, #3306 and the 2026-12-19 docs pass).

Done when: A1 is built to its plan and its lanes are green, A2 and A3 are checked in the game, C3 is built, every item of B has a green lane, the two C5 items have landed, section D is done, and the owner has flown routes at stations, between moons and to another planet in his career without filing a new route bug.

---

## ~~STATION-PACKS~~: HabTech2, Planetside Exploration Technologies, Shuttle Orbiter Construction Kit and Universal Storage 2 in replays [FILED 2026-12-24 from the owner's request ("start work on these"); modules BUILT 2026-12-24; PP-62 to PP-65 green and CLOSED 2026-12-25, PRs 3688, 3699 and 3749; the known gaps below stay; mods, ghosts, medium]

Install `modded-stations`, lanes PP-62 (stowed), PP-63 (deployed, then the in-game cells `StationParts`), PP-64 (motion) and PP-65 (plumes, heat glow, lamps). What the configs and decompiled plugins show, and what is built:

- Shuttle Orbiter Construction Kit has no plugin of its own and stock modules only: expected to work.
- HabTech2: the ISS solar trusses and the triple radiator carry three to six stock deployables each (each recorded since SECOND-DEPLOYABLE-NOT-RECORDED); the parity sweep now presses each as a case of its own (`deployed-m<index>`). The roll-out array mounts of four parts (`ModuleHabTechSolarPanel`) show only while the array is stored in that slot.
- Planetside: `ModulePETTurbine` is a row of `ModPartModuleTable`: unfolding, breaking, and a rotor that turns while the real one's speed is above 0.01. The head faces the way it was saved (`PoseWindTurbineHead`).
- Universal Storage 2: `USAnimateGeneric` (both clips, each to the part's own opening limit), `USSimpleScience`, `USAdvancedScience` (one clip per sample) and `USDecouple` (from the moment its clip runs; the flag follows after a wait) are rows. A clip plays on every animation of the shapes the part shows (`everyAnimation`). `USMeshSwitch`, `USSolarSwitch`, `USModuleGreeble` and the experiments' own details are rules of `GhostMeshSwitches`.
- The picture sweeps press the packs' own modules by the button their row names (family `mod-deploy`, from NERTEA-PARTS-2).
- Known gaps: the wind's strength is not recorded, so a rotor turns at one rate, and a head does not follow a turn of the wind; the roll-out array itself stays rolled up (its panel is a module the mod adds at run time); a returned sample stays drawn; the two micro satellites have a stock antenna, so their doors and instruments are not recorded beside it; the life support wedge's containers, on a door reversed halfway, jump to the bag's place in the clip (the bag's clip is longer; `ClipFraction` places a clip by the direction it runs).
- Tests: `StationPackModuleTests`; in game `StationParts` (6 cells).

First flight, PP-63 (run `2026-12-25_0204`, 135 cases: 115 pass, 7 warn, 4 fail, 9 not opened; `StationParts` 5 of 6), every picture looked at:

- Two decouplers (`USACDLarge`, `USACDSmall`), whose clip ends where it began, did not move: a part sampled on several animations kept the clip's two end poses and lost its shape. FIXED (`GhostVisualBuilder.AddSampledAnimation`); every other clip sampled that way now moves in the clip's own shape too, not in a straight blend.
- Nine Universal Storage parts never read as open: `USAnimateGeneric` sets its animations to `BasedOnRenderers`, and Unity holds such a clip still while no camera shows the part. A matter of the sweep, FIXED there (`PartParityStateDriver.AnimateUnseen`).
- The three ISS solar trusses and the triple radiator failed as `pose-not-sampled` on their first deployable: its clip opens a lock and moves nothing, the ghost turns with the sun as the part does. FIXED in the sweep (`PartParityStateRules.DeployablePoseShown`, which asks the real part whether anything moved).
- Left as they are: the shuttle's landing gear hangs lower on the real part (suspension droop, not modelled by the owner's ruling); the two HabTech2 radiators match, their warn is the length switch's coolant setting (`skin-not-modelled:b9`); three Universal Storage parts are one pixel off, a clip's last frame.

First flight, PP-64 (run `2026-12-25_0216`, 102 cases: 68 pass, 7 warn, 15 fail, 12 not timed; `INVALID(parity-state-press)`), the film of every warn and fail looked at:

- Fourteen Universal Storage covers, decouplers and the life support wedge opened at an even speed over the whole clip while the real ones ease, wait and swing: the lost clip shape of PP-63's decouplers, FIXED with it. Also FIXED: the wedge's two containers rise in 1.67 s beside a bag that takes 2.46 s; each animation of a part now runs at its own length, out and back (`GhostPlaybackLogic.SpanInMotion`).
- The two probe cores timed out off camera (fixed for PP-63).
- The shuttle's elevons, rudder and body flap: the test craft held each on its centre line, where stock picks the deploy side by the sign of zero and the surface shook between both. A craft built in the editor carries the side. FIXED in the sweep (`PartParityMotionRules.SurfaceSideUndecided`).
- HabTech2's antenna hinges moved right in the replay, but the sweep looked for them by the wrong number; its mobile transporter ran out of charge after 5 m of its 100. FIXED in the sweep (`ServoIndex`, `ServoChargeAmount`, `PistonSweepMaxSeconds`).
- The locks of the ISS trusses and the triple radiator move nothing, so there is no motion to time: left out as `no-pose`.
- Left as they are, the films match frame for frame: the accelerometer wedge (both doors) and the single radiator warn because the real part is photographed every 0.4 to 2 s and a cable's wriggle or a latch that opens and closes between two pictures is not seen there.

PP-62 (run `2026-12-25_0230`, 768 cases: 756 pass, 11 warn, 1 fail), every warn and fail looked at, nothing to fix:

- `USRadialTanks` (fail): the mod lists four of the model's six tanks in its switch, so the food and the water tank always stand inside the oxygen tank, on the real part and the ghost alike; which of the three labels wins a pixel is chance.
- `Benjee10.MMSEV.wheelLinear`: suspension droop, as on the shuttle's gear. `USDoubleProbeCore`: a strip a pixel wide.
- Nine warns are HabTech2 parts whose length or shutter switch also changes a module (`skin-not-modelled:b9`); the pictures match.
- `ht2_BEAM`, `ht2_truss_Z1_v2` and `ACDSmall`, which were to be looked at here, pass.

PP-63 again with the fixes (run `2026-12-25_0304`, 135 cases: 127 pass, 6 warn, 2 not opened; `StationParts` 6 of 6), every picture looked at, nothing to fix in the replay:

- The shuttle's two gears: suspension droop, as before. The 1.25 m to 1.875 m shroud and the accelerometer wedge: slivers a pixel wide on an edge and on a cable.
- `ht2.saw.radiator` and `ht2.radiatorsingle`: the length switch again (`skin-not-modelled:b9`); the panels match but for a hair of sun tracking.
- The two probe cores timed out: their door is one of the details `USModuleGreeble` hides while nothing hangs on the node `attach`, so on a lone part neither the real part nor the ghost has a door to open. The sweep now puts a neighbour on such a node (`PartParityStateModule.ModDeployNode`); PP-64 shows the two doors.

PP-64 again with the fixes (run `2026-12-25_0412`, 98 cases: 94 pass, 4 warn, no fail; `INVALID(parity-instrument)`), the film of every warn looked at, nothing to fix in the replay:

- `usaccelgravwedge`, `ht2.radiatorsingle` and `usadaptorshroud1250` (time measures) and `ht2.saw.radiator` (the length switch, `skin-not-modelled:b9`): the films match frame for frame, as above. Both probe cores open their door.
- The verdict: `scout-render-disagree` on one frame each of `usadaptorshroud1500` and `usgoobaywedge`. A door swings quickly, then back slowly past the same pose (0.007 and 0.02 degrees off in the mod's clips); the sweep looked for the picture's pose from the nearest point downhill and ended 0.2 s away. FIXED in the sweep (`PartParityMotionMetrics.ProgressOnScout`: a pose that lies between the two points around it is read there).

PP-65 (run `2026-12-25_0424`, 28 cases: 22 pass, no warn, no fail, 6 not lit; `INVALID(parity-state-press)`): every thruster, plume, lamp and glow that was lit matches. The six are the three engines of `USAdvancedMicroSatWedge`: `USEngineSwitch` keeps every engine off but the one chosen in the editor, and on a bare part none is. FIXED in the sweep (`PartParityFxEngineCharge.AuthorEngineChoice`, with the engine's nozzle and tank).

PP-65 again with the fix (run `2026-12-25_0510`, green, 28 cases: 24 pass, 4 fail): the micro satellite's MonoPropellant and Ion engines, at full and low throttle, showed no flame on the ghost; its LiquidFuel engine matched.

- Its config carries three EFFECTS nodes, one per engine. Stock loads each of them into the part's one list (`PartLoader` calls `Part.LoadEffects` per node); the ghost read the first alone, so an engine whose effect sits in a later node had none. FIXED (`PristinePartFxResolver.ReadEffectsNode`: every EFFECTS node of the part, merged as stock merges them; engines, RCS and the Waterfall fallback read it). No other part of the four packs has more than one. Tests: `EngineFxBuilderTests`.

PP-64 green (run `2026-12-25_0516`, 98 cases: 92 pass, 6 warn), the film of every warn looked at, nothing to fix: the four parts of run `2026-12-25_0412` (the accelerometer wedge with both doors) and `USACDMedium` (time measures; a cover that flicks open and shut between two pictures). The films match frame for frame.

PP-65 with that fix (run `2026-12-25_0541`, green): 28 of 28 pass, the two flames among them.

## ~~SECOND-DEPLOYABLE-NOT-RECORDED~~: a part with two stock deployables records only the first [FIXED 2026-12-24 (1.0.6); PP-35 green 2026-12-25 (`2026-12-25_0308`)]

- Was: recorder, seeds, promotion facts and ghost builder all took the part's first `ModuleDeployablePart`, so five Bluedog parts lost a panel, an antenna or an axis on the replay, and the folded second wing of the double Skylab panel turned with the sun as soon as the first was out.
- Fix: every further deployable that names a clip of its own (`PartStateSeeder.IsFurtherDeployable`) is recorded as a clip by its module index (`PartStatePoller.PollFurtherDeployables`), seeded, promoted and built as one more clip of the ghost (`GhostVisualBuilder.AddFurtherDeployables`). A sun tracker follows the sun only while its own panel is out (`SunTrackingGhostInfo.moduleIndex`).
- A ghost relay antenna reads only the events of the deployable it waits for (`PartStateSeeder.DeployEventModule`), so a second panel folding on the same part does not switch it off.
- Kept: a further panel that BREAKS is not recorded (a break has one event per part). Older recordings keep the first one only.
- Tests: `SecondDeployableTests`. FLIGHT: PP-35, whose `PartPacks` cell now plays the event of the second deployable of four Bluedog parts (`PartPacks second deployable:`).
- PP-35 flight 1 (`2026-12-25_0150`) PARSEK-FAIL on that cell, and the fault is the cell's: three of the four parts moved, and the Voyager scan platform (`bluedog_voyagerMarsOrbiter_PSP`) did not. The clip of its second axis moves nothing; it only lets that axis turn to the planet the ship is at. The log shows no closed gate and no unresolved aim for it, so the tracker had no target: the cell's ghost never names its planet, which a replayed ship does every frame. The cell names it now and prints the tracker's state, and a tracker held for want of a target logs `Sun tracking held (no target)`. Flight 2 (`2026-12-25_0308`, 452 s) is green: that axis turns to the planet (`module=1 moved=1 tracker=CURRENT gate=open`).

## PART-MOD-SUPPORT-PRIORITY: support the next popular part mods, in the owner's order [FILED 2026-12-16 from the owner's request ("make a priority list of what other parts mods are popular that would be nice for us to support"); PAUSED by the owner 2026-12-16 ("we pause this for now, will come back to it later"); rank 3 built 2026-12-20 on the owner's request (REALCHUTE-SUPPORT, REALCHUTE-VAB-LOOKS); ranks 1 (TWEAKSCALE-SUPPORT), 5 (MOD-PART-MODULE-REPLAY) and DMagic of rank 4 (DMAGIC-SCIENCE-REPLAY) built and flown green 2026-12-22, rank 7 (KPBS-BASE-MODULES) built the same day, rank 9 (SCANSAT-SCANNERS-AND-MAPS) and rank 10 (INFERNAL-ROBOTICS-REPLAY) built 2026-12-23, rank 2 (KAS-LINK-READS-AS-DOCK) and Station Science of rank 4 checked the same day with nothing to fix, rank 8 (GHOST-WATERFALL-PLUMES), rank 6 and rank 11 without Textures Unlimited (PART-PACK-SUPPORT) built and flown green the same day, rank 12 (PROCEDURAL-PART-SUPPORT) built 2026-12-23 on the owner's go; left: Textures Unlimited, and Kerbal Atomics, Cryo Engines and Cryo Tanks of rank 5, which no test install has (found 2026-12-24); mods, ghosts, medium]

What: the ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/part-mod-support-priority.md`. Order: 1 TweakScale, 2 KAS check, 3 RealChute canopies on replays, 4 DMagic Orbital Science and Station Science, 5 the Near Future family with Nertea's other packs, 6 part packs (measure only), 7 Kerbal Planetary Base Systems, 8 Waterfall-style engine plumes on replays, 9 SCANsat, 10 Infernal Robotics Next, 11 skin and recolour switchers, 12 procedural parts. KIS is not supported (owner ruling 2026-12-16: "we will stay close to the stock systems").

Next step when resumed: one test install with TweakScale, the Near Future family, SystemHeat, Station Parts Expansion and a few part packs, then the existing part parity sweeps, to turn ranks 5 and 6 into measured gaps (plan section 6).

Progress 2026-12-22: the test install is written as the harness profile `modded-parts` (`harness/provision/profiles/modded-parts.toml`): modded-restock plus eleven pinned mods, TweakScale Rescaled 3.3.2.1, Station Parts Expansion Redux 2.0.11, SystemHeat 0.9.1 and the eight Near Future packs; kRPC ports from 50140. Its lanes are PP-20 to PP-25: Station Parts Expansion Redux (PP-20 stowed, PP-23 states), Near Future Construction, Launch Vehicles and Spacecraft (PP-21, PP-24), and the other Near Future packs with SystemHeat (PP-22, PP-25), part verdicts report-only. All flown green 2026-12-22 with PP-18. Gap in what they measure: `PartParityStateRules` plans stock deploying modules and their subclasses only, so the mods' own modules (`ModuleDeployableHabitat`, `ModuleDeployableCentrifuge`, `ModuleAdjustableLeg`, `ModuleCurvedSolarPanel`, `ModuleMultiJettison`, `WBIPropSpinner`, `ModuleDeployableEngine`, `ModuleMultiStateEngine`, `ModuleAdvancedColorChanger`) get no state case and no exclusion line; the `ModPartModules` cells of PP-23 cover those the ghost replays. A twelfth pinned mod, DMagic Orbital Science 1.4.3, and its lanes PP-26 / PP-27 joined the same day (DMAGIC-SCIENCE-REPLAY). The provisioner now installs a bare `.dll` a pin declares and refuses two owners of one GameData entry (`docs/dev/design-autotest-stack-setup.md`, "Pinned optional mods").

---

## LAUNCH-SITE-MOD-SUPPORT-PRIORITY: support launch-site, build-anywhere and colony mods, in the owner's order [FILED 2026-12-16 from the owner's request ("launch sites and bases anywhere, colonies, launch-site mods"); list settled 2026-12-16 ("we will see later what we build"); ranks 1 and 2 BUILT 2026-12-22 on the owner's word ("ok, start work on them"), branch `claude/project-thread-cmumzh` (1.0.6); mods, launch sites, logistics, medium]

What: the ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/launch-site-mod-support-priority.md`. Order: 1 Kerbal Konstructs launch sites and site packs, 2 KSC Switcher, 3 Extraplanetary Launchpads and Simple Construction, 4 colony mods (MKS / Konstruction, Pathfinder, Kerbal Colonies), 5 Kerbal Konstructs facilities, 6 Ground Construction, 7 3D printing. Rulings: a launch site on another world is a free cargo source for supply routes like the KSC; a ship built at a base is its own new flight with the base as a claimed member; Kerbal Konstructs hangars only if players ask (README line until then); VesselMover not supported (later maybe detect it); in multiplayer the KSC may not be moved, only extended or replaced for all players.

Ranks 1 and 2, built 2026-12-22 (plan section 9; `docs/parsek-flight-recorder-design.md` 13.1 "Which launch sites", `docs/parsek-logistics-supply-routes-design.md` "Launch sites"). Gaps as confirmed in the code: a ship parked on a Kerbal Konstructs pad came back as a real vessel on it after a rewind and its replay stood on the pad; the pad and runway circles were constants, so a moved KSC had none; a run launched from a pad on another world had no free cargo source; a ship that started from the ground of another world could carry the last launch's site name. Fix: `LaunchSiteRegistry` (the game's own list, `PSystemSetup.LaunchSites` and `SpaceCenterFacilities`), `LiveHomeSpaceCenter` (the live pad and runway spawn points), circles per body in `LaunchSiteExclusionZones` and `LaunchSiteOnlyGhost`, `IsLaunchSiteStart` for the route origin, `Route.OriginSiteName` for its label. xUnit `ModdedLaunchSiteTests`, `HomeSpaceCenterTests`, `LaunchAreaTests`; in-game `ModdedLaunchSites`; lanes KKS-1 and KSW-1 on the new install `modded-sites`, both red on main and green on the fix (2026-12-22, `_2205` and `_2303`).

Not measured: a Kerbal Konstructs site that is a runway, a site pack with many sites (KerbinSide Remastered), and Real Solar System with KSC Switcher.

Next step when it resumes: rank 3, one test install with Simple Construction and a lane for a build at a base followed by a rewind.

## ~~TIMELINE-BREAK-FORGETS-WHICH-TIMELINE-THE-SAVE-CAME-FROM~~: a mod reward earned after two rewinds can be taken back as a repeat [FILED 2026-12-23 by the review of RESEARCHBODIES-SUPPORT; FIXED 2026-12-24 (1.0.6); career, mods, small; unit tests only]

Two launches at UT 50 and UT 250, a mission or mod reward of 1000 at UT 200. The player rewinds to the first launch, lets the clock run past 250, then rewinds to the second launch, whose save already holds the reward of UT 200, and earns the same reward again at UT 300. Stock paid it, and `LiveOnlyIncome.DecideAbsorb` took it back: a `TimelineBreak` held only the UT it loaded, not the timeline that save was made on, so `IsOnTimeline` counted the reward of UT 200 as another timeline's. The mirror was wrong too: a reward earned between the two rewinds, which the second save never held, counted as in it and was paid twice. `StockShadowTakeBack.IsWitnessForgotten` read the breaks the same way for stock's own rewards.

Fix: a break records which timeline the loaded save was made on (an optional fourth part of `timelineBreak`, read off the number of breaks in that save's own ledger; a plain rewind reads it from the rewind save before the session's ledger is copied over it, `RewindContext.RewindSaveLedger`), and both rules go back through that lineage (`TimelineBreak.IsOnTimeline`). A break of an older build names none and reads as before. Tests: `StockShadowTakeBackTests` (lineage, note, round trip, a rewind save after the copy), `ModIncomeKeepCountOnceTests.ARewindToASaveFromBeforeAnEarlierRewind_*`.

## ~~MOD-CONTRACT-ACCEPT-FEE-NOT-HELD-BACK~~: the fee of a contract that charges for accepting it is held back twice after a rewind and named nowhere [FILED 2026-12-23 by the review of RESEARCHBODIES-SUPPORT; FIXED 2026-12-24 (1.0.6); career, mods, small; unit tests only]

Contract packs charge for an accept with a negative advance (Contract Configurator's `advanceFunds`; ResearchBodies' research contracts take 50,000 or 100,000 funds). `FundsModule` did not charge it on purpose: stock takes the money and the stock pool reference files what it took as a kept `StockPoolAdjustment`, so the total was right. The entry said the fee was not held back after a rewind; the check found the opposite. The projection counted the accept row's negative advance and the adjustment row, so between a rewind and the accept's date the player had the fee twice less to spend. The fee was no cost row either, so later purchases did not see it as money already promised, and the Timeline did not name it.

Fix: the accept row carries what stock took (`GameAction.AcceptFeeCharged`, optional key `acceptFeeCharged`), read off stock's own `ContractAdvance` funds change, which `Contract.SetState` makes right before it fires `onAccepted`; `Funding.AddFunds` stops at 0, so a pool the fee emptied paid only what it held. The walk charges that as a cost row like a purchase (`FundsModule.HasAcceptFee`, `AcceptFunds`), no adjustment row is filed beside it, and the Timeline row's hover names it. A row with a negative advance and no key (an older save, or a change Parsek did not see) moves nothing by itself, in the projection too: its adjustment row is the fee. Tests: `ContractAcceptFeeTests`.

## ~~MOD-CONTRACT-FEE-SPENDS-RESERVED-FUNDS~~: accepting a contract that charges a fee is not refused when a later purchase on the timeline needs the money [FILED 2026-12-24 while fixing MOD-CONTRACT-ACCEPT-FEE-NOT-HELD-BACK; CLOSED 2026-12-24, not a bug; career, mods]

Filed on the belief that the fee could take money a later purchase needs. It can not: the funds the game shows after a rewind already leave out what the timeline spends later (`KspStatePatcher.PatchFunds` writes the lowest projected balance), and stock's `Funding.AddFunds` stops at 0, so a fee takes at most what is free and the later purchase stays paid. The row carries what stock took (`GameStateRecorder.ResolveAcceptFee`). A contract accepted with less than its fee costs what the player has, exactly as in stock without a rewind, so an Accept stays never refused (owner ruling 2026-12-09). Only a career started with negative funds allowed can go below 0 this way, which is what that setting means in stock.

---

## ~~KK-SITE-OPENING-PAID-TWICE-AFTER-REWIND~~: opening a Kerbal Konstructs launch site is paid again after a rewind to before the purchase [FILED 2026-12-22 from the code reading for LAUNCH-SITE-MOD-SUPPORT-PRIORITY; CLOSED 2026-12-24, not a bug: the site stays open; career, mods, small]

Filed on the belief that the mod's record of the open site rolls back with the save. It does not: `KerbalKonstructsSettings.OnLoad` (Kerbal Konstructs 1.12.3.0, `src/Career/CareerScenario.cs`) returns at once while the game is running, because it reads the save only when `KerbalKonstructs.gameTime` is -1, which only the main menu sets. Every Parsek rewind loads its save inside the running game, so a site that was open stays open and its Open button does not come back; the next save writes it open. An older save loaded from the main menu closes the site and brings that save's own ledger, without the charge. So the price is paid once.

What a player sees: after a rewind to before the purchase the site is open early, its price leaves on its original date, and the Timeline shows the charge as a cheat row (the mod charges with `TransactionReasons.Cheating`). Only a player who also closes the site after the rewind and opens it once more pays for it again, as the mod would charge without Parsek.

---

## ROUTE-DOCKED-TIME-IN-RUN: time docked at a middle stop is replayed by a supply route and counted in one run's length and its cadence [FILED 2026-12-13 from owner ruling R15 (plan `docs/dev/plans/plan-route-loop-start-choice.md`); GROUND STOPS DONE 2026-12-22 on branch `claude/instant-docks-local` (flights owed), stops in orbit OPEN; plan `docs/dev/plans/plan-route-instant-docks.md` rev 2 (2026-12-17, the owner's answers of 2026-12-16 folded in); step 1a (the docked-stay reader, no behaviour change) built on branch `claude/project-thread-y3qgsm`, Fable-reviewed 2026-12-19, merged with main and its three review blockers fixed on branch `claude/route-docked-stays-1a` (task T3.0 of `plan-routes-1-0-6.md`), clean review and PR owed; built from the owner's other account; logistics, medium]

What: a route that keeps the legs on both sides of a middle stop replays the time the transport spent docked there: the ghost sits docked, the run's transit and the dispatch interval include it. Owner ruling 2026-12-13 ("Legs now, instant docks next"): docks are instant events, docked time must not count. The Trim window already treats docked time as waiting time (ROUTE-LOOP-TRIM, R15) and its result line says how much of a run is docked ("35s of it docked at Depot A"), but the engine still waits.

Needs: loop time cuts over each middle stop's docked window on the same-body route path (the backing loop, the route clock, transit and interval derivation, the ghost's playback over the cut), and for a stop in orbit a cut of whole station orbits so the ghost meets the station at the same phase. The plan (`docs/dev/plans/plan-route-instant-docks.md`) has the steps and the owner's rulings O1 to O11; the stored trim choice and the save format should not need to change.

Built (step 1a, the docked-stay reader, branch `claude/route-docked-stays-1a`; no behaviour change): `Logistics/RouteDockedStays.cs` lists every docked stay inside a built route's run (a window on the analysis' path, or any dock of a stop's visit, docked at or after the run's start and undocked before its end; the last stop with all its later docks and a start depot are outside, as is a window docked after the run or undocked before it whatever its other end) with its stop (every dock of a visit reads the visit's stop and net cargo; an empty visit at another vessel and an empty claw grab are no stop, `cargo=no`), window id, dock and undock UT, landed or in orbit and the body, the docked vessel's period from its recorded orbit segments, what the rest of the run does, the section 4 row and what that row keeps, or "cannot tell" with a reason (a station stay before a stop at another station is `other-station-search-not-built`). `RouteBuilder.BuildRoute` writes one `[Route] Docked stays:` Info line per real build (create, Trim Apply); suppressed builds (the Trim window's previews and probes) neither read nor log. xUnit `RouteDockedStaysTests` (every row, every reason, the run's ends, visits, two committed fixtures read through `FixtureCorpus`: `rover-relay-c-recorded` holds one 56.72 s landed stay at rover B, keep 0; `bdock-redock-transfer-recorded` holds none inside its run, its re-dock at Station B being the last visit's later dock, and its three orbit stays read `no-orbit-data`, flown in physics). Findings and the Fable review's fixes in the plan's section 9.1; its notes for step 2's brief in section 7.

Built 2026-12-22 (step 2's inert half, branch `claude/instant-docks-local`; no behaviour change, plan section 9.2): the reader over a stored route (`RouteBackingMission.ReadDockedStays`), the 5 s graze tolerance, the on-rails stretch of an orbit stay, and `Logistics/RouteStayCuts.cs`, which cuts a landed stay before a ground run to 10 s per dock and keeps every other stay with a reason (one `[Route] Docked stay cuts:` line per build). xUnit `RouteStayCutsTests`, `RouteDockedStaysTests`.

Built 2026-12-22 (same branch, inert): the clocks accept cuts on a flat unit (`GhostPlaybackLogic.StaticCuts.cs`): every overlap check compares the cadence with the played run, and the dock instant, the countdown and the folding of warp runs stay exact. xUnit `RouteStaticCutClockTests`.

Built 2026-12-22 (same branch, inert): the loop builder takes the cuts from the new transient `Mission.DockedStayCuts`, which nothing sets, on flat units only, and refuses them on scheduled and re-aimed ones with the unit's own timing kept. xUnit `RouteStayCutBuilderTests`, `MissionPeriodicityTests.Build_RouteStayCuts_*`.

Built 2026-12-22 (same branch, THE SWITCH-ON, plan section 9.3; players see this): a supply route's run leaves out the docked time beyond 10 s per dock at every middle stop on the ground whose remaining run stays on the ground. `RouteBackingMission.BuildMission` plans the stays (cached on the route by the source tree's signature, one `[Route] Docked stay cuts:` line per derivation) and hands them to the loop while the route has a run length (`Route.RunLengthSeconds`, new sparse save key `runLength`; absent = the recorded run). `Logistics/RouteStaySwitch.cs` sets it, with the interval at the same multiple, only after a dry build of the loop unit took the cuts (`[Route] Route run length:` lines): a new, trimmed, paused or just activated route at once, a running one at the start of its next run, so the run under way docks as it would have and the change itself delivers nothing (O8). `RouteLoadReconcile` puts the save's run length back before the clocks are compared, so going back before the change replays the same runs. A docked pair that drove more than 2 m from where it docked or turned more than 5 degrees keeps its stay (`moved-while-docked`), as does one whose place was not recorded (`movement-unread`). The save keeps the recorded run's `dispatchInterval` (the cut run's is derived from `runLength` on load), so an older 1.0.x build does not overlap its ghosts, and a loop route stored with a shorter interval and no `runLength` gets the recorded one on load. A stay read that throws cuts nothing (one Warn), a body that never resolves is looked up each frame but read again only once it is there, and an exception for one route no longer stops the ghosts of the others. xUnit `RouteStaySwitchTests`, `OldGroundRouteLaneTests`, `RouteStayCutsTests.GroundStayThatMoved_IsKept`, `RouteStaticCutClockTests.DebrisStillFallingAtTheRunsEnd_FallsOnFromThere_InEveryLaunch`. Lanes: RVR-27 and RVR-28 authored, IR-12, RCN-1, RS-1, RSF-1, RVR-9 and RVR-22 re-timed, all predicted; their flights are owed. The Trim window (`RouteTrimService.Preview` over the same plan and dry loop build) shows the run as it is flown, says how long the route waits at a dock (`The route waits 10s here.`), counts only kept waits as docked time, and marks a wait the route has to keep (`waiting time, kept`) with an amber line (`The route keeps the recorded wait at Depot B (56s).`, O9). xUnit `RouteStaySwitchTests.TrimWindow_*`, `RouteTrimPresentationTests.KeptStayLine_CountsOnlyTheKeptWaitsInsideTheRun`. The candidate rows' `Transit` cell, a part offered of a refused flight included, shows the same run (the recorded one until 2026-12-22; `CandidateRunLengths`, xUnit `CandidateRunLengthsTests`, `RouteStaySwitchTests.CandidateRow_*` / `OfferedPart_*` / `CountdownAndArrival_*`, `RoverRelayCTrimmedOnlyFixtureTests.OfferedPart_HoldsNoWait_AndRunsAsRecorded`). The core for a wait docked at the far station of a round trip between two orbiting stations is built and inert (2026-12-22, plan section 9.4, `Missions/StationLadderStay.cs`, xUnit `StationLadderStayTests`); switching it on needs the recorded fixture T5.0c. Open: stops in orbit (step 3; ground stops before a flight to orbit were built 2026-12-23, below); a stage dropped before a stop and still falling while the docked time is left out jumps ahead in its fall by that time. A route timed to a station is never built dry: that build replaced the launches the live one had announced (found in the merge with the direct hop, 2026-12-22).

Follow-up 2026-12-22 (branch `claude/loop-checks-local`): a cadence change on a route timed by the station ladder set its interval from the recorded run (`TransitDuration`) where every other branch counts the run the route flies (`Route.RunSeconds`). No route can reach it today (a ladder unit takes no cuts, so its route has no run length); aligned so it stays right when one does. xUnit `RouteStationLadderTests.CadenceChange_OnACutRun_CountsTheRunTheRouteFlies`.

Built 2026-12-23 (branch `claude/wait-plan-local`, inert; sequence step R7, plan `docs/dev/plans/plan-one-wait-schedule.md` commit 1): one search that picks every wait of a launch together, coast laps, laps docked at each station, a ground stop and the hold at a planet's edge (`Missions/WaitPlan.cs`, `Missions/WaitPlanSolver.cs`). It gives today's station ladder launch for launch (200 launches on 15 shapes), and a round trip between two different orbits meets the start station again on all twelve traced runs where a docked wait alone loses nine. The clock takes several waits per launch (commit 2) and the station ladder picks the docked wait and the laps of the way back for each launch, saves them with the route and keeps an announced departure (commit 3, first half). Second half: a route that goes from one station to another and back hands them in, so it is switched on for those; its lane waits for the fixture `station-stay-recorded`. Ground stops before a flight to orbit (commit 4): next paragraph. xUnit `WaitPlanSolverTests`, `WaitPlanOracleTests`, `LaunchInsertsTests`, `StationLadderStayTests`, `RouteWayBackCoastTests`.

Built 2026-12-23 (branch `claude/ground-lead-local`, plan `plan-one-wait-schedule.md` 4.5; players see this; lane LSD-15 green): a ground stop on a route timed to a launch window waits 10 s per dock too. A route that drives to a depot and then flies to a station or a moon starts later by the time left out, so the flight and the meeting happen at the instants its schedule already had; a stop after the flight only ends the run sooner. Kept as recorded, each with its reason in the log: a ground stop between two flights (`flight-before-and-after`), one whose run before it cannot be read (`run-before-unread`), re-aimed routes and station ladders. An existing timed route switches before its first run or between two runs. xUnit `ScheduleStayCutsTests`, `RouteLeadStayTests`. Lane `LSD-15-route-ground-stop-then-station` (green 2026-12-23) on the derived fixture `depot-route-ground-stop-derived`, whose ground stop is written into `depot-route-recorded`, not flown; times pinned by xUnit `RouteGroundStopFixtureTests`. Owed: its first flight, and a flown recording with a ground dock before a launch to a station (the derived one cannot show the docked pair on the ground).

Built 2026-12-23 (branch `claude/mission-stays-local`, plan step 5 and its section 9.5; players see this; lane LSD-16 green): a looped mission that is not a supply route leaves out the docked time beyond 10 s per dock at a ground stop too. Planned in the loop-unit builder every scene shares (`Missions/MissionStayCuts.cs`, line `[Mission] Docked stays of the loop:`), only over time in which everything the loop draws stands still on the ground. The loop's period must be at least the shorter run: a shorter one, the 10 s a new loop starts with and Auto's 30 s included, keeps overlapping copies of the recorded run (`stay cuts refused: overlapping-copies`). Kept as recorded: stays in orbit, re-aimed loops, a mission that ends docked, a stop between two flights, and a stop before a flight on a loop with no launch window. Nothing new is saved. xUnit `MissionStayCutsTests`. Lane `LSD-16-mission-loop-ground-stop` (green 2026-12-23). Open: orbit stays, and overlapping copies.

---

## PARTPARITY-REGEN-MODULE: part parity as one module [OPEN: lane PP-12 owes one green flight]

- The dust half of PP-12 is dropped: a dust picture cannot repeat within the measure's 16 frames (`design-part-ghost-parity.md` G.7, X7 as built).
- Owed: PP-12 (stock-minimal, operator, about 8 minutes, budget 1600 s) must PASS with `label=pp12burst done=true ... crashed=0 ... controls=ok` on its last step and 0 recompute mismatches.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~PROFILE-SECTION-EDGE-UNKNOWN-ORBIT~~: a Mission Profile section starts late when the burn that opens it is followed by another burn before any time warp [DONE 2026-12-24]

- The last owed flight, CS-7, is green (`2026-12-23_0350`, attempt 2, on `f2adafa6f`, which has the split rule 4 and the 2026-12-22 parachute and warp-step changes).


Full history: `done/todo-and-known-bugs-v13.md`.

---

## LIVE-GHOST-REENTRY-FX-NO-VIEWER-2026-11-23: the reentry glow of a real flown recording is not proven in flight yet [FILED 2026-11-23; OPEN: RFX-1's first flight]

- Lane RFX-1 (stock-minimal, about 75 seconds) runs the category `LiveGhostReentryFx` on a looped descent that comes down to the landed pod it was flown with; the cell watches the ghost itself. Proof: `BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=LiveGhostReentryFx scene=FLIGHT` with `hotLit` above 0 in its summary line.

---

## ~~ABANDONED-STAGE-MANY-BOOSTERS-COST~~: the cost of many abandoned boosters at once was not measured in the game [FILED 2026-11-18 (review edge case "Many staged boosters"); MEASURED and FIXED 2026-12-24 (1.0.6)]

- Measured in the game (102 scene exits archived since 2026-12-20): one guess takes 4.9 ms at the median, 11.9 ms at p95, 30.7 ms at most. Headless it was 0.05 to 1.1 ms; the rest is the live vessel, the terrain and the first call of a session.
- Boosters dropped together came due on the same frame every 5 s, so eight of them could cost 40 ms at once. A periodic refresh now waits for the next physics step when its step already carried one (`RecordingFinalizationCacheProducer.PeriodicRefreshWaitsForNextStep`); a changed situation, body, atmosphere or thrust is never delayed.

---

## ABANDONED-STAGE-LANES-OWED: one lane for the abandoned-stage work owes its flight [FILED 2026-11-21; OPEN: ASR-10's first flight]

- Left: fly ASR-10 (stock-minimal, about 3 to 4 minutes): a stage committed as a predicted crash whose chutes open after the commit and which stock lands in physics range must end Landed. Proof: `Predicted crash contradicted by stock: ... vessel='GS1 Auto-Chute Booster Probe' ... newTerminal=Landed`.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## PLANET-MOD-SUPPORT-PRIORITY: support planet packs, other star systems and interstellar engines, in a ranked order [FILED 2026-12-16 from the owner's request; Outer Planets Mod (rank 1) and calendar mods (rank 2) DONE 2026-12-22; Minor Planets Expansion (rank 1) DONE 2026-12-25; the rest waits for the owner; mods, medium]

What: the ranked list is `docs/dev/plans/planet-mod-support-priority.md`. Next on it: RSS alone with KSC Switcher, then GPP and rescales. Bottom: interstellar engines that change an orbit while on rails (PersistentThrust, Alcubierre warp), which break the on-rails recording model.

- Ghost solar panels and smoke lighting read `Planetarium.fetch.Sun`, wrong in another star system; a few "Kerbin" fallbacks remain.
- Minor Planets Expansion (owner request 2026-12-24, with loops and routes): install `modded-minor-planets`, `MinorPlanetsTable`, 46 made-up flights (`MinorPlanetsFlights`, `MinorPlanetsMatrixTests`); what the mod is and its own faults are in the plan, section 3. Lanes OPM-10 to OPM-13 (three loops, one supply route) flew green 2026-12-25.
- Read what RSS DateTimeFormatter prints.
- Not flown: a recording made around a body of the pack.
- Found and not fixed for Outer Planets Mod (rows and stored points only, no replay stands wrong): `SplitRuleV4.BodyOf` / `IsParentOf` (`Recording/SplitRuleV4.Facts.cs`) read a frozen stock table, so a burn around a body of the pack is never cut and an SOI change into or out of one does not count; the same table keeps Eeloo as a planet of the Sun. A fix is a new rule version.

Next step: the owner reviews and reorders the list; then the small fixes.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## B7-DUNA-FLYBY-IKE-EJECTION: B7's Duna flyby entered Ike's SOI and lost its first attempt [OPEN: one or two more green flights]

- Re-aimed to 10,000 km on 2026-12-13 and green on attempt 1 (`2026-12-13_1116`), one reading so far (archive read 2026-12-24). Not a Parsek defect. Left: one or two more flights of B7 (about 14 minutes), then archive.


Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~REFLY-ANCHOR-EPSILON-1300KM~~: Re-Fly render anchors in RW-5 / RW-6 / RW-7 carried offsets of 64 km to 22,820 km [DONE 2026-12-24]

- Cause found and fixed on 2026-11-12, with headless tests, and each lane got a forbid line (RW-5 562, RW-6 682, RW-7 708). All three flew green with their forbid lines: RW-5 `2026-12-23_0623`, RW-6 `2026-12-24_0040`, RW-7 `2026-12-24_0041`.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## NEXT-TESTS-TO-BUILD-2026-11-11: the ranked list of tests worth building [OPEN: three lanes to fly, one optional test; no known defect]

- Without KSPCommunityFixes: built 2026-12-24, never flown. Owed: provision `stock-nofixes` (`provision.py --profile stock-nofixes`, same worktree as stock-minimal), then fly NCF-1 (ghost playback, about 2 minutes), NCF-2 (strategies, about 1 minute) and NCF-3 (Database reload, about 3 minutes); each `BATCH_COMPLETE ... failed=0`. The boot time there is not measured. Then pin the splits and pick a tier.
- Career reward sliders: the behaviour is fixed and ruled (REPLAY-AUDIT-T2-TOP-UP), but no lane changes a slider. Left, optional: a lane plus a seam step that sets a career multiplier.
- The route row of the list is item B8 of ROUTES-FINISH-1-0-6 and the looped mission work, not here.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## RESIDUALS-OF-ENTRIES-ARCHIVED-2026-11-07: small follow-ups left inside finished entries [OPEN: two owed flights; the bug FIXED 2026-12-24 (1.0.6)]

- Resume a real spawn, commit, dock a second launch, rewind: the ship could stand twice or show a second ghost, because four places compared launch ids without the spawn link (`TreeCommitService.IsDockMergeAbsorbedLeaf`, `ShouldMarkSupersededTerminalSpawn`, `ClaimedVesselHoldGhost.CoveredByRecording`, `ParsekFlightSpawnHost.IsChainOwnRecording`). All use `GuidsConclusivelyDifferAllowingLinks` now; `DockIntoResumedSpawnLinkTests` holds each with its unlinked mirror.
- Lane CI-14 written, owes its first flight (operator, stock-minimal, about 5 minutes): on `dkn-drift-dock-lko` the tug drifts onto the station by itself, so no docking mission is needed. Proof: `terminal spawn for recording 'rsd-resumed-tug' ... match=baked-pid` at the dock, then after the rewind `covered-by-recording-node` for `chain:2710524000`, the tug's stand-in ghost only after UT 355.5, and one `Chain tip spawn complete` for the docked stack.
- Routes: RVR-24 runs the cell that skips in RVR-1, H35, H38, H39, H40, H73, H76 and H78. Owed: one flight (nightly, about 2 minutes) with `PASSED: LogisticsRouteProducerRuntimeTests.RouteOriginProof_StartedDockedToNonKsc_ProducerLandsProof`.


Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~TEST-GAP-AUDIT-2026-10-31-RESIDUE~~: what the 2026-10-31 test gap audit still left open [CLOSED 2026-12-24]

- Everything outside the routes is built or closed. The two rows left ask for route lanes and are held by ROUTES-FINISH-1-0-6.


Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER~~: supply routes were tested almost only in isolation [FILED 2026-10-06 from the integration-coverage research; CLOSED 2026-12-24, the rest is on the roadmap]

- Research: `docs/dev/research/integration-coverage-gaps-2026-10-06.md`. Flown green: IR-1, IR-2, IR-3, IR-5, IR-6, IR-6T, IR-6b and IR-12 to IR-18; IR-7 and IR-9 inside MINE-4, IR-10 inside H60. IR-11 was dropped.
- Never built, listed in `autotest-roadmap.md` and `supply-routes-index.md`: IR-8 (needs a surface base with a neighbour within 500 m) and the campaign lanes IC-1 to IC-4.

---

## ~~FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH~~: no moon or inter-body route had ever dispatched live [FILED 2026-10-06 for the logistics integration program (C5); DONE 2026-12-24]

- Routes to the Mun (IR-5, last green `2026-12-24_1326`) and IR-16, IR-17 (`2026-12-24_1321`) and IR-18 dispatch and deliver live.
- Optional, not planned: a career twin of the inter-body save, item B7 of ROUTES-FINISH-1-0-6.

---

## ARCH-GHOSTMAPPRESENCE-SPLIT: GhostMapPresence is the biggest type left, one static class over 16 files with 63 static fields [FILED 2026-11-14 from the Atlas opportunity row 5 ("GhostMapPresence: source-resolver type, then the static state"). PARKED by the owner 2026-11-14 as later work, not part of the refactor pass (closed 2026-11-15 after the folder move, the cold load leftovers, the six-edge ledger cut, the really-dead removal and the positioner file cut); re-measure planned mid-December 2026. Architecture debt, no behavior defect]

Measured at main 24abf0dba (2026-11-14, Debug): `GhostMapPresence` is 16 files, 16,575 lines,
408 methods, 34,331 IL instructions, and 63 static fields that are not constants (27
reassignable, 36 `static readonly` collections whose contents change; the IL facts of
`scripts/arch/ilfacts.py`). The Atlas row calls it the largest hub inside the residue after the
ledger and the type with the most static fields; its size estimate is 3 to 5 PRs.

Done already, all in place (no new type), on main since 1.0.2:

- W5a (2026-11-07): the static-state map,
  `docs/dev/research/ghostmappresence-static-state-map-2026-11-07.md` (every field with its
  writers, readers, reset paths and lifetime; the 13 index-keyed stores all shifted by
  `ShiftIndexKeyedPresence`; outside production code writes two fields and reads three).
- W5c / W5c2 (2026-11-08): `ResolveMapPresenceGhostSource` (603 lines) and the flight map
  deferred-create and orbit-reseed passes split into named units in the same files, each pinned
  first by a characterization golden (`MapPresenceSourceResolveCharacterizationTests`,
  `FlightMapPassCharacterizationTests`).
- W5d1 / W5d2 (2026-11-10): `RefreshTrackingStationGhosts` (484 -> 25 lines) and
  `UpdateGhostOrbitFromStateVectors` (410 -> 87), pinned by
  `TrackingStationRefreshCharacterizationTests` and `StateVectorOrbitUpdateCharacterizationTests`.
- W5b (a separate source-resolver type) was dropped on 2026-11-08: a plain MOVE raises the
  replayed residue by one (263 -> 264 then), because the resolver's call set reaches five members
  of the knot (`ParsekFlight.BodyFixedPrimaryCoversPlaybackUT`,
  `GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain`, `EffectiveState.EffectiveTipRecordingId`,
  `ParsekScenario.Instance`, `RecordingStore.CommittedRecordings`).

Still open: (1) the source-resolver type as a DECOUPLE, the five knot answers passed in as
delegates or values, plus a decision on the `TrackingStationGhostSource` enum that 25 files spell
as `GhostMapPresence.TrackingStationGhostSource` (the static map's count); (2) the static state:
moving the stores into holders or owner types, keeping the two lifetimes the map records (the
ghost-pid and Tracking Station stores die with the ghosts, the flight per-frame stores only in
`ClearFlightMapPresenceState`), the re-entrancy depth counters inside one try / finally, and the
index-keyed stores on the committed-list contract.

Proof: a characterization golden before each step, `il_compare.py --fold` for any pure move, the
semantic ratchet for the residue, then map flights. Lanes whose specs pin `[GhostMap]` lines
(measured by grep at 24abf0dba): CI-2, CN-5, GUI-6, GUI-9, V5-ts-loop-arrival, V6T, V7T. The
map picture lanes TP-1..TP-9 and the standalone-loop map lanes SLM-1, SLM-1T and SLM-2 fly
ghost map presence too.

Multiplayer (2026-11-14): not needed for multiplayer. `RivalMapPresence` (R3W-18) is a new type
built only on the `GhostMapVessels` primitive that P3-01..P3-05 carve out
(`docs/dev/plans/multiplayer/r0b-prep-map-watch-codec.md`); everything keyed by recording index,
chain, overlap cycle or own render state stays in `GhostMapPresence`, and rivals never run it.
Leave this parked for multiplayer's sake. If it is done anyway: make P3-01..P3-05 its first PRs
so the primitive is not extracted twice, land P3-02 after P2a-07 (both touch
`GhostMapPresence.StateVectors.cs`), and never run it concurrently with P3.

---

## ~~FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING~~: a supply route on the flight map [DONE 2026-12-24]

- V18M is not needed. LSD-19 flies `depot-route-recorded` with its route running and the flight map open: map dumps with the ship's ghost and its line, two pictures, the dock and the delivery (green `2026-12-23_1911`). The separate route line V18M was to count was retired on 2026-11-12.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~M-A7-RENDER-COMPOSITION-PHASES-3-AND-4~~: what the render-composition manifest still owed [CLOSED 2026-12-24, both questions answered]

- Tolerances: V24W's one `loop-seam-teleport` is the looped Duna landing's jump of about 42,447 km at the edge of Duna's space (the log says `orbit-arrival turn not eligible reason=landing`). When the landing no longer jumps there, take the token out of V24W; its spec says so.
- Dwells with a time jump: 18 archived manifests of the jump lanes were replayed with the frame step alone. V24W turns red (6,390 s of a 35,444 s hold drawn, the rest jumped over) and so does one V6M flight (0.04 s), both correct flights. The rule keeps the width of the jump.


Full history: `done/todo-and-known-bugs-v13.md`.

---

## TODO - Missions feature completion milestones [OPEN: one lane owes its flight]

- Several satellites released at once: lane SAT-1 (stock-minimal, about 5 minutes) owes its first flight. Proof: 5 recordings on one stage press, `MISSIONMARK label=sat1-spawned-count-5-true-true-true-true-true-end`, `LeafPlacement summary: scene=FLIGHT compared=5 ok=5`, and four `Ghost: Kerbal X Probe` map vessels in the loop.
- Loops that start on a moon's surface are flown and green (FFL-7 `2026-12-24_1110` and others).


Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~Post-cutover map/TS render backlog~~ [CLOSED 2026-12-24]

- Its one large piece, the arrival of looped flights between planets, was built with the loop work of December 2026 (`docs/dev/route-and-loop-rules.md`); what is left there has its own entries.
- The rest was optional or below what a player sees, with no report since the cutover: the tracer's second cut, the proto swap gap, a one-frame create transient that is hidden, the debounce overlap, two test names, and the no-conic fallback as its own treatment. File a new entry when one of them is seen.

---

## ~~TODO — Compatibility~~: a level bought after the rewind point did not come back by itself, with a mod that changes how many levels buildings have [FIXED 2026-12-24 (1.0.6); unit tests only]

- The harm was stopped on 2026-12-22: on a building without three levels a recalculation never undoes a paid level.
- **Fix:** the upgrade row of such a building also stores the building's own level and level count (`levelIndex`, `levelCount`; absent = the three-level rule, so stock rows and older saves are unchanged). The facility patch raises the building to exactly that level when the timeline reaches the row and the building has that many levels; it writes nothing otherwise and never lowers it. The purchase rule compares the exact level, because buying level 4 of 5 earlier after a rewind used to make the timeline's level 5 count as already bought. The Timeline and the reservation texts name the level the player sees. A level bought before this update has no keys and behaves as before.

Full history: `done/todo-and-known-bugs-v13.md`.

---
