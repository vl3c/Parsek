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
- `done/todo-and-known-bugs-v13.md` - 2026-12-22, the todo close-out: every entry was checked against the code, the flights and the owner's rulings. About 360 entries with nothing left to do, or not worth building, were moved out, each with a line saying why (finished, no longer true, or not worth building), and the full text of 31 entries that are only partly done or whose fix still owes a flight, which stay here under the same id with what is left. A finished entry whose id `harness/partparity/accepted.toml` names moves too now: its gate reads the archive volumes as well. Second pass 2026-12-23: the finished entries other work had left here (about 50) followed; the flights some of them still owe are one table here, FLIGHTS-OWED-BY-FINISHED-FIXES.

When referencing prior item numbers from source comments or plans, consult the relevant archive file.

---

## COLLECT-LOGS-IGNORES-THE-RUN-COPY: after a flight that does not pass, the harness collects from the dev KSP install instead of the flown one [FILED 2026-12-23 from MRW-14 `2026-12-23_1659`; test harness, low; OPEN]

`run.py` hands `scripts/collect-logs.py --ksp-dir` a private copy of the run's logs and save. `find_ksp_dir` takes a folder only when it holds `KSP_x64_Data/Managed/Assembly-CSharp.dll`, which that copy does not, so it goes on to the dev install: `ERROR: Save directory not found` when the dev install has no save of that name, and the wrong logs with no error when it has one. `run.py` logs only the exit code. The run's own KSP.log and save are still kept under `harness/results/` and in the results archive. Fix: a folder given with `--ksp-dir` is used as it is, and an absent one is an error.

---

## ~~REWATCH-SHIP-SWITCH-CAMERA-TURNS~~: switching from a landed ship to one in orbit turned the camera for 2 s [FILED and FIXED 2026-12-23 from the owner's Steam rewatch; MRW-14 `2026-12-23_1724` green; watch camera, low]

The owner's log (PC `logs/2026-12-23_1747_steam-duna-landing-rewatch`): a step from the landed lander (#505) to the ship in orbit (#531) read the new ship's orbit in the same frame, then eased the angles and rolled the picture by 129.5 degrees over 2 s; the step back rolled 102.4 degrees. The ease on a switch was on purpose (WATCH-STEP-SETS-MODE-AT-CUT, 1.0.5); he now wants a cut.

Fix: a switch to another ship eases nothing, in the near and the far watch: a running ease is finished, a running roll and an SOI turn end, and the first reading's mode change applies at once. Until the camera drone arrives, the picture is turned to the new ship's horizon, so the first picture is right too. A ship's own mode change, V and a segment hand-over ease as before. Design `docs/dev/design-far-watch.md` 7.7; xUnit `WatchCameraRollEaseTests`, `WatchCameraViewCarryTests`, `FarWatchCarryTests`, `FarWatchMunFixTests`; lane MRW-14 item 8 (four steps between a kerbal and a lander on the Mun and the ship in Mun orbit).

---

## ~~FAR-WATCH-FROM-THE-PAD-STOPS-FOLLOWING: watching a ship round the Sun from the launch pad, the camera's ship is taken for lost on every tick~~ FIXED 2026-12-23, flown green on lane V3S `2026-12-23_1710` [FILED 2026-12-23 from lane V3S `2026-12-23_1551`; far watch, medium]

- Was: `drone follow target jumped kind=SameBody` 5,981 times, 79.4 km each tick, and no deviation sample in the whole watch of the burn round the Sun.
- Why: on the pad KSP's world frame turns with Kerbin, and so does the ghost's velocity as the follow reads it: 4 million m/s at 13.6 million km. The first follow write moves the camera's ship to the Sun, which stops the frame. The next tick still expected the ghost to go on turning, read a jump, and a jump keeps the last velocity, so it never recovered. V20M's watch starts from an orbit, where the frame does not turn.
- Fix: the last velocity is put into the frame of now when the frame began or stopped turning since the last tick, or turns with another body (`FarWatchDecisions.LastVelocityInFrame`).
- Tests: `FarWatchFix2Tests.AFrameThatStopsOrStartsTurning_IsNoJumpOfTheTarget` (both directions, V3S's numbers), `FarWatchStep4Tests` (the order in the follow).

---

## ~~MAP-APPROACH-AIMED-UNDERGROUND-HIDDEN: a ship on its way in to a planet, on a path aimed under the ground, has no icon and no line on the map~~ FIXED 2026-12-23, flown green on lane V3S `2026-12-23_1710` [FILED 2026-12-23 from lane V3S `2026-12-23_1551`; residue (2) of MAP-ICON-STOCK-LINE-UNDERGROUND; map view, Tracking Station, medium]

- Was: from Duna's edge to the capture burn (50,000 s, and the loop's wait before it) neither the ship nor its line showed; for a frame or two after a time jump the icon stood on the old orbit round the Sun, billions of metres off.
- Why: an orbit whose low point is under the ground is left to the recorded samples beside it. On an approach from the planet's edge there are none on that side, so the map had a hole there: the Director held the last orbit (the Sun's), and for a looped trip that one is then hidden (`shadow frame ... skipReaim=1`).
- Fix: a recorded hyperbola that stays above the ground for the whole time it was flown is drawn as an orbit, like the predicted tail (`GhostTrajectoryPolylineRenderer.IsRecordedHyperbolaAboveSurface`; `docs/dev/design-map-ts-render-architecture.md`). The stock line shows only the flown part (`lineRule=clipped`). The same holds for a steep escape out to a planet's edge.
- Such an orbit still ahead of the ship ends the map line like any other later orbit (`ResolveDrawStopUT`), so nothing is drawn ahead.
- Tests: `ReaimKeptFirstLegLaneSpecTests.V3S_TheWaitBesideDuna_HasItsOrbitOnTheMap` (the recorded flight, through the Director), `GhostTrajectoryPolylineBuildTests.RecordedApproachAimedUnderground_IsDrawnByItsOrbit_WhileItsSpanStaysAbove` and `RecordedHyperbolaAimedUnderground_AheadOfTheShip_StopsTheLine`.
- Left: the same hole on a closed orbit, a fall from the Mun or Minmus straight at Kerbin's ground. No recorded flight shows it; a closed orbit under the ground usually has samples on both sides, which draw it.

---

## ~~SEAM-CROSSING-UNMEASURED-ON-FADED-APPROACH: the map tracer does not measure a planet's edge when the way in is aimed under the ground and the map looks at another planet~~ FIXED 2026-12-23, flown green on lane V3S `2026-12-23_1710` [FILED 2026-12-23 from lane V3S `2026-12-23_1641`; map render tracer, low, test tooling only]

- Was: `seam-crossing` for the Sun to Duna edge said `unmeasured why=reaimed-seam-instant-unknown` on launch 0 and nothing on launch 1, while the ship waited beside Duna with its orbit on the map.
- Why: stock fades every orbit round another planet than the one the map looks at to nothing (`OrbitRendererBase.SplineOpacityUpdate`, no recompute of the line at opacity 0). An orbit above the ground stays on its conic through that; one aimed under the ground counted as held (`lineRule=held-underground`), so the ghost read as off its orbit for the whole wait. The player sees no difference: both are invisible until the map turns to that planet.
- Fix: a line held only by the fade is named apart (`lineRule=held-faded-out`) and the measure reads the ghost on its orbit (`MapRenderProbe.IsOnConic`).
- Test: `GhostIconPlacementTests.FadedOutLine_IsHeldButStillOnItsConic`.

---

## ~~TRACER-JUMP-FRAME-TURN-FALSE-TELEPORT: the map tracer reports an icon jump on the frame of a time jump from the launch pad~~ FIXED 2026-12-23 [FILED 2026-12-23 from lane V3S `2026-12-23_1551`; map render tracer, low, test tooling only]

- Was: `icon-teleport` with dPos 5.59e6 m and `frameRot=0.0000` on the jump frame: 3.81 degrees at 84,000 km, exactly Kerbin's turn over the 229 s jumped.
- Why: the clock has moved but `Planetarium.InverseRotAngle` follows only on the next fixed update, so the turn the check takes out reads 0. The off-orbit check already skips these two frames.
- Fix: a step that ends on a jump's settle frames in a turning frame is not judged (`MapRenderTrace.IsJumpStepInTurningFrame`); `TimeJumpSettleFrameTests`.

---

## FAR-WATCH-LOOPED-DEBRIS-HELD-AT-END: a far watch of a looped mission's dropped stage stands at the end of its path at once [FILED 2026-12-23 from lane V3S `2026-12-23_1551`; far watch, low]

- Seen: the lane's watch took the dropped stage #3 of the loop; the follow read its clock as the game's (`playbackUT=169166328.84 endUT=66368967.29`) and held it at its end from the first tick, while the ghost flew on.
- Likely: dropped stages ride along their parent's loop clock and are no loop-unit members themselves, and the far watch's clock (`ResolveGhostPlaybackUTForFarWatch`) falls back to the game's. Not traced further.
- Reach: a mission's and a route's Watch button never pick a dropped stage; the W button of its own row in the Recordings tab may. The lanes' `FarWatch tree=` pick takes a ship first since 2026-12-23.
- Next: ask the playback clock of the parent for a dropped stage, with a test on `duna3-landing-stock`.

---

## ~~TS-GHOST-MISSING-FROM-ID-TABLE~~: replayed ships that already fly when the Tracking Station opens miss the rules of their map icon there [FOUND and FIXED 2026-12-23, lane V20T; map, Tracking Station, medium]

- What a player sees: open the Tracking Station while replays are under way. Those ships' icons and list rows kept stock's own behaviour for the whole visit: an icon stayed on the orbit where the ship flies a recorded path (a climb, a landing), and two parts of one flight could both show an icon and a list row. A replay that started during the visit was right.
- Found by V20T `2026-12-23_1212` (a30cd268fa): the ship crossed Kerbin's edge as computed, but every probe line read `probe frame summary ghosts=1 sampled=0 resolveMisses=1`, so no crossing was measured.
- Why: Parsek creates those map vessels in `SpaceTracking.Awake` (the pre-create prefix) or in `ParsekTrackingStation.Start`. Stock `SpaceTracking.Start` then calls `GamePersistence.LoadGame("persistent")`, whose first act is `FlightGlobals.ClearpersistentIdDictionaries()` (decompiled KSP 1.12.5): the vessels stay, their rows in the id table go, and `FlightGlobals.FindVessel` never finds them again. `GhostIconPlacementPass`, the list-hidden count (`GhostListHiddenPatch`) and the map probe all look a ghost up that way.
- Fix: `GhostMapPresence.RefillVesselIdTable`, called by the `buildVesselsList` prefix, which stock's Start runs right after that load, puts the missing rows back and logs `Ghost map vessels put back into KSP's vessel id table: added=`.
- Proven on 610ab0dc5f: V20T `2026-12-23_1345` PASS (the line with `added=1`, the crossing at Kerbin's edge measured clean, 168 m), V26T `_1355` (`added=2`), LF-5 `_1415` (six ghosts, none skipped by the placement pass), FRM-1 `_1426`, FRM-4 `_1438`, V6T `_1453`, V8T `_1501`, V14T `_1508` (`added=1` each), RF-7T `_1510` PASS.

## ~~REAIM-AEROCAPTURE-ARRIVAL-JUMP: a looped ship that brakes in another planet's air and stays in orbit jumps at the edge of that planet's space~~ FIXED 2026-12-23 [FILED 2026-12-23 from weakness W3g (`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`), step S5 of track S]

- Was: the loop is aimed and the pass goes over its recorded ground, but the orbit-arrival turn declines (`landing`) and so did the landing turn (`not-landing`), so the ship and its map line jumped one SOI radius (47,922 km at Duna) at the edge, in every window.
- Fix: the landing turn takes it (`Reaim/OrbitArrivalTurn.AirPass.cs`). The clock waits the window's turn at the edge, the pass replays over its recorded ground, and the approach, the coasts between passes and the captured orbit turn by the same angle and meet it. The later rows of the ship after a cut at the pass are landing pieces. Trace of the two answers and every shape: `docs/dev/plans/plan-reaim-moon-launch.md` section 9.
- Also fixed: after an air pass the re-timer cut whole revolutions of the parking orbit, which moved the planet under everything flown over the ground later. A flight stored in one row that captures in the air, circles and then lands was 2,169 km off its place at the next burn (a flight cut at the pass by the current commit rules was not). A parking orbit flown before the pass was cut too, and the ghost stepped 452 km into and out of its capture burn (review, fixed 2026-12-23). A parking orbit on either side of a pass is played whole (`MissionLoopUnitBuilder.AirPass.cs`).
- Log: `landing turn ELIGIBLE` ends with ` airPassUT=<recorded UT>` for this shape; the one new decline is `cut-at-target` (the loop had no room for the whole parking orbit).
- Tests: `ReaimTurnedArrivalBurnTests.AirPass` (synthetic and recorded flights, windows 0 to 5: the gap at the edge, before, in and after each pass, the map legs, the capture burn before a first parking orbit, the whole parking orbits, a dropped heat shield and stage), `LandingTurnTests.AirPass` (the gate), `ReaimMoonLaunchTests`.
- Not covered, all keep the old look: a flight that landed there and lifted off again, a low pass over a planet with no air, a pass of a moon of the target, a flight straight from the Mun or Minmus (not aimed when it touches air or ground at the target).
- Recorded: B17A flew green 2026-12-23 (`2026-12-23_1218`: one pass, lowest 20.1 km, then 99.6 x 1,470.5 km) and is the fixture `duna-aerocapture-recorded`. Its loop, headless on that recording: `landing turn ELIGIBLE ... airPassUT=9169426.97`, the row of the pass and the orbit turned with the arrival (54.79 and 112.42 degrees on launches 0 and 1), clean at Duna's edge.
- Its loop flew green: lane V3A `2026-12-23_1609` (both launches aimed, Duna's edge 39 m, the ship watched through the pass and the parking burn without a jump).

---

## ~~REAIM-LANDING-CAPTURE-BURN-STEP: a looped ship that brakes into orbit with its engine, circles and then lands steps hundreds of km into and out of that braking burn~~ FIXED 2026-12-23 [FILED 2026-12-23, found beside REAIM-AEROCAPTURE-ARRIVAL-JUMP; missions, re-aim, medium]

- Was: the re-timer cuts whole revolutions of the parking orbit so that the planet stands right for the landing. Until that cut ends the planet is too far on by the time cut, and the capture burn before it is recorded over the ground, while the orbits on both sides of it are turned for the landing.
- How common: of the about 28 re-aimed missions on the committed fixtures, two cut a parking orbit at the target (`duna-park-recorded`, 7,993 s, and `interbody-route-recorded`, 20,304 s). Both time their landing on the descent trigger and never draw their capture burn at that time. The recorded direct landings (Duna, Eve) circle less than twice: no cut, no step. So no recorded flight shows it; a player who circles more than two or three times before landing gets it in every window.
- Measured on the synthetic Kerbin to Duna flight (capture burn at 80 km, 6.5 revolutions, landing; `keepRevs=1/6 cutLen=52990s`), windows 0 to 5: 452 km off on either side of the burn's middle before, at most 6.5 m now; the descent and touchdown at most 9 m from the recorded ground, the join at the edge 5 m. The loop is as long as it was. The map leg was on its orbits before too (under 20 m): it hangs between the two.
- Fix: the mirror of REAIM-CUT-PARKING-BURN-OFF-ORBIT. What is recorded between the arrival and the end of the last cut is turned back by the time still to be cut (`LaunchCutClock.ArrivalCut`, decided once per loop in `GhostPlaybackLogic.DecideArrivalCutShift`); the flight ghost, the position read, the far camera, the map, the Tracking Station and the Space Center all read that one clock. A stage dropped before the cut goes with the ship.
- Keeps the old look, with the reason in the log: something that touches the ground or the air of the target or one of its moons before the cut stays on its recorded ground (`ground-before-cut`; low flight over an airless target counts only for what comes down there before the cut ends), a landing on the descent trigger (`descent-trigger`), a loop that does not wait for the ground (`no-rotation-hold`).
- Log: `[Reaim] MissionLoopUnit: mission='..' target parking orbit cut by <s>s: recorded samples before it shifted to stay on their orbit from arrival=<UT>` (or `drawn as before (<reason>)`) once per build, and `[Engine] target side before a cut parking orbit: #<i> rec=.. cycle=<n> bodyFixedShift=<s>s` when a ghost first takes it.
- Tests: `ReaimTurnedArrivalBurnTests.CaptureBurn`, the `ParkThenLands` rows of `ReaimTurnedArrivalBurnTests.AirPass`, `LaunchCutShiftTests`; `ReaimLandingCensusTests` unchanged.
- Recorded: B17P (B17L with the park raised from 5,700 to 360,000 s) flew green 2026-12-23 (`2026-12-23_1240`) and is the fixture `duna-long-park-landing-recorded`, the only committed flight with the shape. Its loop, headless: `keepRevs=2/24 cutLen=326493s`, `target parking orbit cut by 326492.6s: recorded samples before it shifted`, the cut starting where the capture burn ends (`ReaimTurnedArrivalBurnTests.OnlyTheLongParkLanding_IsShiftedAtItsTarget`).
- Its loop flew green: lane V3P `2026-12-23_1558` (Duna's edge 78 m, the burn turned back by the cut on both launches, at most 28.8 m beside the ship through the capture burn and the cut).
- Left, seen beside it and not changed: a stage dropped at the capture still keeps the landing from turning (`debris-before-loiter-cut`), and in a window that does not turn the ghost stands still through its capture burn (a short stop, not a jump). The same clock set for a low capture burn at a planet with no air: REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK, fixed 2026-12-23.

---

## ~~REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK: a looped landing on a planet with no air jumps on its way down when the ship braked into orbit close to the ground~~ FIXED 2026-12-23, a recorded flight owed [FILED 2026-12-23, found in the review of PR #3551; missions, re-aim, medium; older than that PR]

- Was: on a planet with no air (Moho, Dres, Eeloo) a burn flown low is stored as `Approach` until the ship is in orbit, and the re-timer (`DestinationLoiterTrim`) read it as the first part flown over the target's ground. It lined the wait up with that burn and cut whole turns of the parking orbit after it, so from the cut on the planet stood turned by the cut.
- Corrected: the touchdown itself was never off its recorded spot (what is recorded over the ground is drawn on the ground). The ship stepped between its orbits and what it flew over the ground after the cut: into and out of the deorbit burn, and from its last orbit to the start of the descent.
- Measured on the synthetic Kerbin to Dres flight (capture burn at 10 km, 6.5 revolutions, landing), windows 0 to 5. Before (`keepRevs=1/6 cutLen=160316s`, the planet 141 degrees off): 2,833 km at the deorbit burn, 297 km at the top of the descent, 295 km on the map. After (`keepRevs=4/6 cutLen=64127s`, the solver picks the revolutions with the shorter wait, 2,720 s instead of 8,193 s): at most 5 m everywhere, the capture burn included, 4 m to the recorded ground, 0.2 m on the map, 2.3 m at the planet's edge (as before).
- Which flights: the capture burn and the parking orbit must be in one stored row. The commit gives the burn a row of its own when the engine still runs as the ship gets into orbit, or when the low part lasts 120 s or more; the parking orbit is then not cut and nothing jumped. It shows when the engine stops as the orbit closes (a short burn).
- Fix: `MissionLoopUnitBuilder.ServeTheLanding` (`MissionLoopUnitBuilder.LandingClock.cs`). Where the first part over the ground lies before the cut, the same parking orbit is re-timed for the part after it, the landing, and what was recorded before the cut is turned back as in REAIM-LANDING-CAPTURE-BURN-STEP. For that, a low part (`Approach`) over the target no longer counts as `ground-before-cut` unless the recording comes down there before the cut ends.
- Keeps the old look, with the reason in the log: nothing flown over the ground after the cut (`no-ground-part-after-cut`), something on the ground or in the air before it, a crashed stage and a landing that lifted off again included (`ground-before-cut`), a low pass of a moon of the target before it (the same), a landing on the descent trigger (`descent-trigger`), no room for a whole target day in the loop (`no-room`). An air pass before the parking orbit is REAIM-AEROCAPTURE-ARRIVAL-JUMP's, unchanged. A fly-by has no parking orbit to cut.
- Every loop of this shape gets it, switched on before 1.0.6 or not: launch times stay, the touchdown moves (25 h later in window 0 of the synthetic flight).
- Log: `[Reaim] MissionLoopUnit: mission='..' destination loiter re-timed for the landing at=<UT>, not the part over the ground of <planet> before its cut at=<UT>` (or `re-timed for the first part over the ground of <planet> before its cut at=<UT> reason=<reason>: today's look`), then the `target parking orbit cut by` line of REAIM-LANDING-CAPTURE-BURN-STEP. That line has one new reason, `clock-set-before-cut`: the clock stands the planet right for the part before the cut.
- Tests: the two Dres flights in `ReaimTurnedArrivalBurnTests` (`AirPass` and `CaptureBurn`; in one row and cut by the real commit), `LaunchCutShiftTests`. No committed flight has the shape and none changes (`OnlyTheLongParkLanding_IsShiftedAtItsTarget` asks every one of them).
- Left: a recorded flight. It must brake at Dres, Moho or Eeloo under that planet's approach height in one burn under 120 s that ends as the orbit closes, circle more than twice, land, and be looped; the lane requires the two lines above and the ship on its orbit through both burns.

---

## ~~REAIM-AIRLESS-LOW-CAPTURE-ORBIT-JUMP: a looped ship that brakes low over a planet with no air and stays in orbit jumps at the edge of that planet's space~~ FIXED 2026-12-23, lane LCO-1 green [FILED 2026-12-23, found beside REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK; missions, re-aim, medium]

- Was: the low burn is stored as `Approach` until the ship is in orbit, so the orbit turn declined the flight (`orbit-arrival turn not eligible reason=landing`) and, as it ends in orbit, so did the landing turn (`reason=not-landing`). The ship and its map line jumped one SOI radius at the edge in every window: 32,833 km on a synthetic Kerbin to Dres flight (capture at 10 km, 6.5 revolutions, a burn high up, orbit), windows 0 to 5.
- Fix: a low pass over a target with no air that goes back to space counts as an air pass that does (`OrbitArrivalTurn.LineEndsInOrbitAfterAirPass`), so the landing turn takes the flight: the ship waits at the edge until the planet stands under the burn as it was flown, and every orbit there turns with it. Its parking orbit is played whole where the loop has room (`KeepLoiterAfterAirPassWhole`), so a burn later on stays on it too. After: 0 to 2 m at the edge and at most 5 m from there to the end, in flight and on the map, for a burn that ends as the orbit closes and for one that runs on.
- Not chosen: the orbit turn, which waits for nothing, so the burn would be drawn over other ground than its orbits.
- Keeps the old look: no room for a whole parking orbit in the loop (`cut-at-target`), a flight that lands and lifts off again, and one whose recording never leaves the low pass. A ship whose lander or kerbal comes down while it stays in orbit, and any other flight the landing turn declines, keeps its cut parking orbit too, timed for what lands (`destination loiter stays cut after a low pass over <planet>: ... reason=`).
- A ship flown on later as a second row, and a trip slower than the cheapest one (whose descent trigger is left to the arrival hold), join too: the question asked ahead of the landing turn reads the later rows and the trigger's fence as the turn itself will.
- Tests: `ReaimTurnedArrivalBurnTests.CaptureBurn` (one row, cut by the real commit, flown on later, a slow trip, a lander that comes down) and `.AirPass`.
- Lane LCO-1 loops a computed flight (preset `low-capture-orbit`): no committed transfer stage can brake that low, a 0.34 g stage burns about 480 s. Green `2026-12-23_1831`: both edges within 6 m, beside the ship through both burns. Red on its first flight from a fault of the preset (samples in the air with ground clearance 0 are drawn on the terrain), fixed.
- Every loop of this shape gets it, whenever it was switched on. The recorded Moho, Dres and Eeloo orbits braked high up and keep the orbit turn. Log: the `landing turn ELIGIBLE` line ends in `airPassUT=<start of the low pass>`.

---

## LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING: a looped mission that flies extra laps before it docks, then lands on the same planet, comes down beside its recorded place [FILED 2026-12-23, found by the supply route work, read from code; mission loops, medium; not built]

- What happens: the launch is timed to the pad, the dock to the station with laps added or left out of the parking orbit (`PhasingKnobInput`). Everything recorded against the ground after those laps is turned with them (`ComputeScheduledBodyFixedShiftSeconds`), a landing included, and `MissionPeriodicity.ExtractConstraints` makes one Rotation constraint per body, from its earliest ground part, so nothing asks for the landing place.
- Size: the added time over the planet's day. On lane LSD-13's run (5,582 s, two laps) 93 degrees of Kerbin; that recording does not land.
- Owner ruling 2026-12-23 17:10Z: the start and the end of a flight on the ground stay exact in every replay.
- Fix: a round station over the equator needs no added laps once a loop is launched when the station passes over the pad, path turned (the routes' rule, for loops too since 2026-12-23): pad, station and landing turn together. For any other station: a wait after the dock, docked or in the last orbit, that brings the landing place back (plan-one-wait-schedule.md, `WaitPlanSolver`).
- Wanted: a recorded flight of the shape (launch, dock, undock, land at home) and its loop.

---

## ~~LAUNCH-PIECE-PROBE-MAP-LINE-UNTURNED: a probe that separated at launch is drawn on its recorded orbit on the map while its ghost flies the turned one~~ FIXED 2026-12-23 [FILED 2026-12-23 from flight IR-5 `2026-12-23_0815`; map, re-aim, low]

- Seen: `launch piece turned: piece=5ca48c99 window=0 psi=36.0 segments=46`, then the Warn `PhaseFactory: parent-anchored child ... handed a re-aimed segment override`. The probe's map orbit and icon stood 36 degrees off its flight.
- Cause: `MapRender/PhaseFactory.BuildPhaseChain` refused every replaced orbit list for a recording with a `ParentAnchorRecordingId` (a guard against drawing a solved Sun arc for such a child). Since the launch pieces turn, a separated probe is handed its own orbits turned. The phase chain is what the frame driver bakes on the map vessel, so both the flight map and the Tracking Station were wrong; `ChainAssembler` kept the turned list, which is also a `factory-parity` mismatch.
- Fix: the guard lets a list through that is the recording's own, segment for segment, with only orbits not about the Sun turned (`PhaseFactory.IsOwnListTurned`; a turned launch piece and a turned later piece alike). Anything else is refused with the same Warn.
- Only in this unreleased version (turned launches are new in it), so no CHANGELOG line.
- Tests: `ReaimLaunchPieceTests.ASeparatedProbesMapOrbit_TurnsWithItsFlight_OnBothMaps` (the frame driver both scenes run, three recorded probes in two fixtures, windows 0 to 5), `PhaseFactoryTests.ParentAnchoredChild_TakesItsOwnTurnedOrbits_AndNoGeneratedList`.
- Left: a flight that shows it (IR-5 again: the `launch piece turned: piece=5ca48c99` line and no `handed a re-aimed segment override` Warn).

---

## ~~WATCH-PICKS-ENDED-LOOP-ROW~~: Watch on a looped mission far away followed a part of the flight that was over [FOUND and FIXED 2026-12-23, lane V49G; far watch, missions, medium]

- What happened: a looped flight in several rows, far from the ship. Watch started after the first rows were over could take one of them: the camera went to a hidden ghost and showed nothing (V49G `2026-12-23_0924`: two of three watches took #1, the climb, over since minutes or months; every sample skipped).
- Cause: product, not only the lane. A ghost far away has its visuals unloaded and keeps an empty state. When its row left the loop's window the engine dropped only ghosts with visuals, so the empty state stayed until the next cycle, and `WatchModeController.HasActiveGhost` reads it as a live ghost. The Missions window's Watch, the supply route's and the lane verb's `tree=` pick all take the first row that has one.
- Fix: a row hidden outside its window, or before its first sample, gives up its state with or without visuals (`GhostPlaybackEngine.ShouldDropHiddenUnitMemberGhost`); the watched row keeps its own. No watch rule changed.
- Tests: `LoopFallEndTests.Hidden_AGhostWithItsVisualsUnloaded_GivesUpItsState`. In the game: V49G `2026-12-23_1045` took the flying row #2 in its watch of the burn (and in the one at Duna); the lane requires that second watch on `rec=#2` and forbids a watch with `samples=0`.

---

## ~~WATCH-MAP-ZOOMS-OUT-AT-SOI~~: the map camera jumped far out while a watched ship left for another planet [FILED and FIXED 2026-12-23, owner report on his Steam rewatch of Duna 4 from the map; branch `claude/project-thread-15tdhl` (1.0.6); xUnit `MapCameraZoomTests`, `WatchModeControllerTests`; lane MRW-15 `2026-12-23_1628` green; map, watch, medium]

- What the owner saw: "when vessel goes on a trajectory which exits the SOI, in map view there's an automatic zoom out which I think is too sudden and also the stock game does not do auto zoom out/in during map view events" (2026-12-23; `logs/2026-12-23_1658_steam-map-rewatch` on his PC).
- Cause: `PlanetariumCamera.SetTarget(MapObject)` (decompiled 1.12.5) raises the distance to at least half the target vessel's semi-major axis. Stock calls it for a focus the player picks and for a vessel switch, never at a sphere of influence change. A watch called it 17 times in that rewatch, by itself: at a burn's end the ghost's icon is missing for one frame, the watch moved the focus to the camera drone and back 26 to 120 ms later, and by then the orbit was the transfer's (76,000 km at Kerbin, 69,000 km at Duna). Each pair also printed stock's focus message twice.
- Fix: every focus move of Parsek's own (hand-over, restore, retarget off a dying ghost, drone switch, Tab in a rewatch) writes the player's distance back (`MapCameraZoom`), and the focus leaves a hidden icon only after 0.25 s of it (`WatchModeController.HiddenIconOutlastsGap`). A focus the player clicks keeps stock's behaviour.

---

## GHOST-ICON-OUT-ONE-FRAME-AT-BURN-END: a ghost's map icon and line are missing for one frame where a burn ends and the orbit begins [FILED 2026-12-23 from the log of WATCH-MAP-ZOOMS-OUT-AT-SOI; read in the log, not looked at in the game; map, visual, low]

In the first frame past a burn's end the clock already lies in the orbit segment, while the frame is still decided as the traced path (`director-traced-path-suppress`): the path has no leg there, and the fallback marker is refused (`checkpoint-section`), so nothing draws the ghost for that frame. 17 times in an 11 minute rewatch, 26 to 120 ms each. The map focus no longer reacts to it. Next step: a test on the decision at the exact boundary UT, then let the orbit own the frame its segment starts in.

---

## REWATCH-SPAWN-CHECK-ONE-SECOND-STALL: one frame of a rewatch took a second in the check whether a recording's ship should be spawned [FILED 2026-12-23 from lane MRW-15 `2026-12-23_1628`; seen once, cause not proven; performance, low]

`Playback flags pass slow: total=988.6ms recordings=607 slowest=985.5ms index=418 rec=6a54c6877eae49a99591ef1bbc64dbcb (spawn=985.5ms)`, 95 s into the visit. The gap falls after that recording's leaf check logged and before the next recording's, so not in the one heavy step (the snapshot read, which comes earlier), and no garbage collection ran. A second test copy of KSP and a CI job were running on the PC at that second, so the process being held up from outside is the likely cause, not proven. Next step: none unless the same recording stalls again; the warning names it.

---

## ~~GHOST-BLINKS-IN-RELATIVE-SECTION-TAIL~~: a ghost disappeared for one frame at the end of a Relative section whose anchor recording had already ended [FILED and FIXED 2026-12-23 from the log of the owner's Steam rewatch of the Duna landing in flight view (`logs/2026-12-23_1747_steam-duna-landing-rewatch` on his PC); xUnit `ParentAnchoredSectionSeamTests.TryGetRelativeSectionEdgeSeam_*`, `CoastArcTests.PastARelativeSectionsLastSample_*`; lane MRW-23 green `2026-12-23_1807`; ghosts, watch, low]

- Seen: the watched return craft 966ee34d blinked out twice for one frame (23 and 26 ms, KSP.log lines 161210 and 161584) at 10x, after the kerbal boarded it in Duna orbit. The owner did not notice it.
- Cause: its Relative sections are anchored to the lander stage d53dae04, whose recording ends 56 s before this one starts, so the anchor has no pose and the section's body-fixed samples draw the ghost. Two of the sections close 0.16 s and 0.10 s after their last sample; a frame in that stretch found no surface and retired the ghost. Parent-anchored recordings got their seam rule in DEBRIS-GHOST-BLINKS-AT-SECTION-SEAM (v12 archive); a ship with no parent anchor had none.
- How common: a scan of the owner's c1 career copy found 12 such tails (0.04 to 2.2 s) whose anchor has no pose there, the committed fixtures about 20 (`logs/2026-12-23_relative-tail-scan` on his PC). At 1x a 0.16 s tail is about ten frames; the longest, 34465e0c's fourth in "Mun 8 - CL", hides the ship for 2.2 s, because the coast there is sampled only every 3 to 5 s.
- Fix (playback only): `DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam` finds the body-fixed samples on both sides of the stretch and `ParsekFlightGhostPositioner.TryGetRelativeEdgeSeamSurface` names what draws it. Where the neighbouring section's own samples cover the UT (the recorder starts most sections with the previous one's last sample) the ghost is drawn as the neighbour draws it, coast arc included, so nothing steps at the boundary; else across a gap of at most 0.5 s on a straight line. A longer hole still retires.
- The position query (`TryResolvePlaybackWorldPosition`) answers there too. It refused before, which read as an infinite distance: a ghost the player does not watch was hidden by the zone rule before the draw was asked, and a near watch counted those frames towards leaving.
- What it does not cover is GHOST-TAIL-LEFTOVERS.

---

## GHOST-TAIL-LEFTOVERS: places where a ghost can still vanish for a moment past a section's last sample [FILED 2026-12-23 with the fix above, from lane MRW-23 `2026-12-23_1807`; ghosts, map, low]

- The map icon: `GhostMapPlacementResolver` does not ask `TryGetRelativeSectionEdgeSeam` and refuses the icon there (`Icon placement refused: rec=#254 ... reason=relative-body-fixed-primary-out-of-range`, about 2 s at UT 3322297.8). What the map draws meanwhile was not looked at.
- The end of a recording: Jeb's EVA d6b19daf ends 0.16 s after its last sample at the boarding, with no next section to draw towards. His ghost was hidden about 0.25 s until the ship he boarded took over the watch. `IsOnRowEndSeam` is the parent-anchored answer to the same case.
- A section followed by an orbit-only one (966ee34d's sixth, 0.18 s): no sample to draw towards.
- The Space Center scene: `ParsekKSC.SelectKscInterpolationFrames` refuses a UT outside the section's own samples (read from the code, not seen).

---

## REWATCH-UNEXPLAINED-SHORT-STALLS: 63 stalls of 0.1 to 0.35 s in an 11 minute rewatch that no log line explains [FILED 2026-12-23 from the same log; cause unknown, no Parsek line at them; performance, low]

All 63 fell while a test copy of KSP also ran on the PC: 12 a minute with it, 2.2 a minute without. No garbage collection line stands at them. Counted again 2026-12-23 in the rewatch of the Duna landing (`logs/2026-12-23_1747_steam-duna-landing-rewatch` on his PC): 4.6 a minute with no test copy running and 4.2 with one, so the test copy is not the cause. GitHub's test jobs ran on the PC for most of that time; the 2.5 minutes with neither had no frame over 89 ms, in a calm part of the mission. Next: a rewatch with the PC's job runner idle. The long freezes of that rewatch belong to other mods: Parallax at Duna 3.1 s, EVE at Kerbin 1.9 s and at Duna 0.8 s, Scatterer at Duna 1.0 s.

---

## W1-LOOP-CLOCK-PATTERN-TOO-NARROW: lane W1-watch-distance-cutoff is red on a loop clock reading a tenth of a second later [FILED 2026-12-22 during the merge of main into the multiplayer line; lane only, no product fault known; the fix belongs on main, XS]

- What: the lane requires `Chain-loop unit owner=0 (...) at loopUT=434\.5` for probe A; the game logs `loopUT=434.61`. The jump goes to UT 21984, loop clock 434.575, and the first evaluation lands a few physics frames after it, so the decimals depend on the frame.
- Fix: widen the pattern a little, to `434\.[5-9]`. The member it names stays pinned, and its window (212.20 to 853.72) is far wider. The seed line beside it already accepts `434\.[0-9]`.
- Main at cb16c63c43 does not have the fix.

---

## SPLIT-OFF-OPEN-FLAP-WRONG-SIDE: a flap already open on a ship that splits off and is flown at once may replay opened to the other side [taken over 2026-12-23 from PART-PACK-SUPPORT, "still open" there; code reading, not reproduced; ghosts, low]

The start, rails-span and promotion events carry the signed deploy angle of an open flap or airbrake; the start of a split-off ship's own recording writes no such event, so its replay keeps the side the part's config names. Reproduce it first with a failing test. History: `done/todo-and-known-bugs-v13.md`, PART-PACK-SUPPORT.

---

## FLIGHTS-OWED-BY-FINISHED-FIXES: finished fixes the game has not shown yet [FILED 2026-12-23 from the todo close-out; test flights only, low]

Each fix below is on main with unit tests, and no flight log of the 2,159 runs archived 2026-12-10 to 2026-12-23 shows it at work. None is known to be broken. The full entries are in `done/todo-and-known-bugs-v13.md` under the same ids. When a lane, or a player's log, shows the line, delete the row; a flight that contradicts one files a new entry.

| Fix | What to fly | Proof in KSP.log |
| --- | --- | --- |
| DOCK-MARK-SURVIVES-UNDONE-DOCK | dock with an earlier mission's ship, Revert to Launch, rewind to that earlier mission | `is no longer superseded by`, and the ship is back at the end of its flight |
| CUT-BRINGS-BACK-REMOVED-PARTS | remove a part with EVA construction, fly on from takeoff to space, watch the replay | `Seeded N removed part(s) at the cut` |
| SAME-FRAME-SEPARATION-DROPPED | an action group that fires a decoupler and an undock in one frame | two pieces, one recording each |
| SPAWN-BELOW-ZERO-ALTITUDE | a lander near 35.34, -76.64 on the Mun, rewind, warp past its end | no `Clamped altitude for LANDED spawn`, the lander stands |
| MAP-COPY-BOOKKEEPING | the map focused on the older copy of an overlapping mission loop until that copy ends (FW-31's mission) | the camera moves on and no copy is left behind |
| WATCH-MODE-EASE-SNAPS-ROLL | a far watch in Horizon (V in space) while the ghost reaches the Mun | the picture turns smoothly |
| ABANDONED-STAGE-REALCHUTE-LOADED | a loaded RealChute stage left under its open canopy (RealChute install) | the stage is judged as under chutes |
| ROUTE-LONG-LAST-STAY-CUTS-HOP | a route whose last stay is longer than the hop to it; needs a recorded flight of that shape | both stops deliver in one run |
| REWATCH-EVA-GHOST-HOVER, REWATCH-LANDER-GHOST-FLOATS | LT-1, which needs the PC to itself (GGH-1 and GGH-2 are green) | the `Pipeline-Terrain` batch passes |
| STAND-IN-WHO-FLEW-IS-DELETED | `GUI-28-census-stock-screens`, which needs the mouse and an empty machine | the lane passes |

---

## SECOND-LEVEL-RUNWAY-NAME-IS-NOT-A-LAUNCH-SITE: a plane standing on a career's second-level runway is not known to stand on a launch site [FILED 2026-12-23 from the measuring flight of RUNWAY-CIRCLE-MISSES-LOWER-LEVEL-START-SPOTS; name measured, effect from code reading, not flown; supply routes, career, low]

- Measured (`2026-12-23_1141`, stock-minimal): a ship rolled out on the second level of the Runway has `landedAt = KSC_Runway_09`; on the first and third level it is `Runway`.
- `LaunchSiteRegistry.StockNames` knows only `Runway`, so `FlightRecorder.ResolveLandedAtLaunchSite` answers null there.
- Expected effect: a plane that reads LANDED instead of PRELAUNCH (wheels, after a revert or a reload) and is recorded from that runway gets no launch site, so a supply route made from the flight does not count as starting at the Space Center. A fresh launch is not affected (`prelaunch` / `fresh-rollout` gates).
- Next step: confirm it with a wheeled craft on a second-level runway, reload, record; then read the name as `Runway`.

---

## ~~REAIM-PAD-ALIGNED-WINDOWS-DRIFT~~: a looped trip to another planet leaves further from the true transfer window every time [FILED 2026-12-22, loop solver weakness W12, step S10; BUILT 2026-12-23 for loops switched on in 1.0.6, in one commit of its own on branch `claude/s3-unturned-wait-1797984900`, 1.0.6; owner ruling 2026-12-23: "Yes, for newly switched on loops"; supply routes and older loops still drift; re-aim, loops, low]

Built (design A below), 2026-12-23:

- What a player sees: a loop to Moho, Eve or Duna switched on in 1.0.6 leaves at the true windows for good, so the trip looks the same in every window. Its first launch is the one of today, to a millisecond. It lifts off up to a Kerbin day before its window and waits beside Kerbin, which these loops do anyway since the departure turn (REAIM-SOI-EDGE-DEPARTURE-JUMP, owner ruling 2026-12-22), so the wait this entry asked the owner about is no longer a price.
- What it is worth, through the product's resolver with the turn and the fold (`OnTheTrueWindows_ATripStaysAsItStarted`, committed flights, speed leaving plus arriving in m/s, every fifth window to 200). Moho: 5430 at first; whole days pass 10,000 at window 50 (16 years) and reach 34,712; true windows stay in 5263 to 6517. Eve: 2066; whole days 2450 at window 100 (160 years) and 4488 at 200; true 1934 to 2125. Duna: no gain in 200 windows (426 years): that flight left before the best window and the drift first brings it nearer (2284 at best, 3579 at worst against 3690); it only stays the same trip. The table's Moho row below was measured before the fold and no longer holds.
- How a loop knows: `Mission.LoopTrueWindowsFromUT`, saved as the optional mission key `loopTrueWindowsFromUT`. `MissionStore.SetLoopEnabled` stamps it with the same UT as `LoopAnchorUT`, and it counts only while the two are equal, so a loop an older build switched on again reads as an older loop. No released version writes the key. An F9, revert or rewind that moves the anchor back moves both (`RestampLoopsAheadOfClock`; fixed 2026-12-23, it moved the anchor alone and the loop fell back to whole days). Absent = today's clock. Additive: no format bump, no upgrade step.
- How: `MissionLoopUnitBuilder.TryFlyTrueWindows`, right after `PadAlignLaunch`, puts the spacing back to the synodic period (`ReaimWindowPlanner.KeepTrueWindows`) and marks the pad snap not applied, which engages the launch hold that flies Dres, Jool and Eeloo. No clock reader changed. The first launch sits 1 ms past the whole day, or rounding could read it a day early.
- Which loops keep whole days, with one Info line (`keeps whole-day windows reason=`): `not-asked` (older loop, supply route), `departure-turn-off`, any reason of `OrbitDepartureTurn.DecideEligibility` (the ship could not turn, so an early launch would show as a jump), and `no-room` (the window has no spare launch-planet day beside the arrival's own wait). A landing the room reserve sends to every second window prints its own `landing cadence RESERVED` line instead; those windows do not drift. All ten committed flights that drifted qualify.
- Who sees a change: nobody on load. A saved loop keeps its clock until the player switches it off and on. Supply routes build their own mission without the key and stay bit for bit (`ALoopSwitchedOnAnew_LeavesAtTheTrueWindows_AndNoOtherLoopMoves`: every other committed unit unmoved; `ReaimLandingCensusTests` digests unmoved).
- Proves it live: V3L and V3L2 (window 1 leaves 9,672.5 and 7,378.5 s nearer the true window; both green 2026-12-23, `_0313` and `_0322`), V11A `_0430` and V11 `_0434` green too (V11A `_0309` was red on three numbers of the old departure millisecond), each requiring `Kerbin->Eve|Duna|Moho flies the TRUE WINDOWS: every <period>s`, and V3L / V3L2 `departure turn engaged ... window=1 psiD=146.3 ... advance=3119.5` and `psiD=135.0 ... advance=6087.2`.
- For the Logistics thread: an inter-planet route still drifts. It needs its own key on the route record, stamped at creation, passed to `RouteBackingMission.BuildMission` together with `LoopAnchorUT`; an existing route must not get it (its delivery cursors count windows of the old spacing; `RouteOrchestrator.ReconcileCursorClock` carries them only for the landing reserve).
- Open for the owner: keep it (recommended), or drop the commit and let new loops drift as the old ones do.

Before (measured 2026-12-22):

- Cause: `ReaimWindowPlanner.PadAlignLaunch` rounds the window spacing to whole launch-body days and uses it as the cadence, so window k leaves k rounding errors off. Only loops that fly every window are hit; from Kerbin that is Moho, Eve and Duna. Dres, Jool and Eeloo fly every Nth window on the launch hold and do not drift.
- Measured headless over 100 windows (`ReaimEccentricWindowMeasurementTests.PadAlignedDrift_PerStockPair_Printed`; two-body model, product solver, tilt and time-of-flight search). Off = phase angle against the true window at 10 / 50 / 100 windows; speeds = highest over windows 51 to 100 in m/s, leaving / arriving, today against no drift.

| Trip | Window every | Off, degrees | Today | No drift | Recorded window |
|---|---|---|---|---|---|
| Kerbin to Duna | 2.13 y | 1.4 / 6.8 / 13.5 | 1781 / 1191 | 1152 / 976 | 960 / 783 |
| Kerbin to Eve | 1.60 y | 2.4 / 11.9 / 23.7 | 1050 / 1858 | 1082 / 1270 | 1030 / 1190 |
| Kerbin to Moho | 0.32 y | -11.3 / -56.6 / -113 | 6898 / 14942 | 11573 / 23957 | 3727 / 2597 |
| Duna to Kerbin | 2.13 y | 1.8 / 8.9 / 17.7 | 1444 / 1551 | 1056 / 1072 | 882 / 868 |
| Eve to Kerbin | 1.60 y | -8.8 / -44 / -88 | 4541 / 2392 | 1289 / 1067 | 1232 / 990 |
| Eve to Duna | 0.91 y | -13.8 / -69 / -138 | 7669 / 3143 | 2569 / 1766 | 2188 / 1603 |
| Duna to Eve | 0.91 y | -7.6 / -38 / -76 | 3265 / 5329 | 2166 / 2381 | 1591 / 2188 |
| Moho to Kerbin | 0.32 y | -61 per window | 26336 / 10103 | 11894 / 4968 | 7651 / 3478 |

- No window in 100 fell back to the faithful look, for any of the 18 pairs; one (Dres to Eeloo, window 52) used another time of flight. The transfer always reaches the planet: what grows is the burn and arrival speed the ghost shows. For trips to Moho, and Moho to Eve, Moho's own eccentricity hides the drift (Moho to Eve 119 degrees off at window 100, Eve to Moho 193). The pairs among Dres, Jool and Eeloo, and Duna to Dres, drift 0.3 to 7 degrees in 100 windows; Dres to Duna 15.
- Keeping the remainder (window k at round(k * synodic / day) * day) moves the launch of window 2 (Kerbin to Moho, Eve, Duna) or 4 (Duna to Kerbin) by a whole day, so an existing loop would jump on load.
- Way round for a player: switching the loop off and on starts it again at a window near the true one.

Design, two ways to launch on whole days without drift:

- A (built): the launch hold that already flies Dres, Jool and Eeloo. The cadence stays exactly synodic; each loop starts up to one launch-body day early and waits that time at the sphere-of-influence exit (`GhostPlaybackLogic.ComputeCappedLaunchAdvanceSeconds`). Every clock reader already carries it (engine, Space Center, Tracking Station and map overlap copies, Missions window, `RouteLoopClock`, the resolver through `DepartureUTForWindow`). Cost to the player: a wait of up to a day at the exit, which these loops did not have then. For Moho, whose day is 56 Kerbin days, the start can be capped by the idle time between loops.
- B: per-window launch times, D_k = D_0 + round(k * synodic / day) * day. No wait at the exit, but the loop index is `(now - anchor) / cadence` in every reader above, in the arrival and landing holds (`N * cadence`), in `ReaimWindowDigest` and in the route cursors. Each needs a `launchOf(k)` / `indexAt(ut)` pair. Take it only if S6 / R7's one schedule brings that pair anyway.
- Saves: an existing loop keeps today's clock. A new additive key on the mission (written when the player switches the loop on, where `LoopAnchorUT` is set) selects the new clock; no key reads as today's, no format bump. A supply route needs the same key on its own record (`Logistics/`).

---

## SEAM-REFUSED-LOAD-KEEPS-SAVE-FOLDER: after a refused `LoadGame` the harness saves the running game into the refused save's folder [FILED 2026-12-23 from the space center test flights; test seam only, no player path; S; OPEN]

`NewSaveStarter.LoadSave` sets `HighLogic.SaveFolder` to the asked save before it loads, and `RaceLoadGatePatch`
can turn the start back afterwards (another race's site table, a changed Kerbin). The running game then goes on
under the refused save's folder, so its next save lands there. A player's refused load goes back to the main
menu, where no game runs. Fix: the seam's `LoadGame` puts the old folder back when the start is refused. No
committed lane loads a refused save while a game runs.

## EDITOR-LOAD-FREEZE-SITES-3: KSP froze once while opening the VAB in a race save [FILED 2026-12-23, seen once, cause unknown; OPEN]

- Seen: `2026-12-23_0636_SITES-3-launch-rules`, KILLED on the step budget (build 6c68fcfaf, stock-tree copy 2, two
  other games flying). The first `GoToEditor` of the lane never answered: the game wrote nothing for 178 s and the
  harness killed it. No exception, no error line, no crash folder, no Windows hang event.
- Where: after stock's `HighlightingSystem : Framebuffer depth data is not available` warning and before
  `[UiApp] Awake: EngineersReport`. The same build passed that gap in 3 ms on each of SITES-1's four editor loads
  minutes earlier, and neither green run logs a Parsek line in it. Parsek's race sync starts later (`[RaceSync] own mirror`).
- Not seen again: 13 editor loads on b583515ce the same day (SITES-3 three times, SITES-1 once), one flight beside two
  other games with 2.2 GB of RAM free. A watcher stood by to dump the thread stacks; run it beside SITES-3 again
  when the lane flies next.
- Two of those SITES-3 flights logged stock's `[AlarmClockUIAddPane]: There are no alarm types loaded` and a
  NullReferenceException while the toolbar apps started, the step after the point where the frozen run stopped.
  Stock says so while no `AlarmClockScenario` runs yet. Both flights went on; no link shown.
- Not known: whether stock, Parsek or the machine stood still. KSP.log ends about 60 lines before Player.log, which
  has the real end.

## HARNESS-LANE-BOOT-COST: every lane pays about 60 s outside its own work [FILED 2026-12-21; three parts built and flown 2026-12-22, no tier uses the shared boot yet; test harness, medium]

- Measured (December 2026 runs): KSP boot 31 s, each verifier `dotnet test` 18 s, an injected or ledger-seeded lane 15 to 19 s more before launch.
- Built: kRPC's documentation XML hidden for the boot (`harness/lib/krpcdocs.py`, expected 4 s a boot); the three `dotnet test` scripts discover only the class they run (`PARSEK_TEST_ONLY_CLASS`); several lanes in one KSP process behind `run.py --shared-boot`, default off (`harness/lib/sharedboot.py`).
- Also fixed there: a verifier script whose test filter matched nothing exited 0 and read as a pass; the scripts now fail on it.
- Flown 2026-12-22 on the PC, two other KSPs running: the analyzer and log verifiers took 8.5 s and 8.2 s (18.0 and 17.4 in December). Eight lanes in one KSP all PASS in both orders, with the same recording counts shared and alone and no leak suspect: 317 s and 258 s of wall, 16 to 26 s for a lane that joins the running KSP against 59 to 102 s alone. KSP's working set peaked at 3.96 GB with no steady growth.
- The first try timed out on 9 of 14 menu returns. The menu was up in about 1 s, but its "main menu settled" line, where the harness cuts KSP.log, stayed in stock's write buffer; the seam now flushes the log at that line.
- By design VN-7 flies again alone when an earlier lane of the boot printed a line it forbids.
- Owed: a boot time on a quiet PC, then a wider shared-boot flight over the eligible lanes (`docs/dev/plans/plan-harness-shared-boot.md` section 8) before a tier uses the flag.

---

## ~~LANE-REVIEW-CONFIRM-FLIGHTS~~: confirm the merges and tightened gates of the 2026-12-22 lane review by flight [FILED 2026-12-22, CLOSED 2026-12-23: every changed lane has flown green; PRs 3417, 3464, 3512]

- Flown 2026-12-22: 184 stock-minimal lanes, all green on their last flight (AST-3 after its save was corrected). Of the changed stock-tree lanes RFN-1, RSQ-5, CS-1, CS-2, CS-3, CS-6, RW-25, SCI-1, CPR-1, RW-7 and WR-1 are green, and MC-5 on modded-compat. CS-5 landed but red on its row count alone (18 against 17); the window is corrected.
- Done: 12 lanes merged into hosts, 135 count windows re-pinned, 230 report-only save blocks armed on 169 lanes, seven expectations corrected. Full tables and the list of what was not checked: `docs/dev/research/lane-review-2026-12-22.md`.
- Wrong expectations found: EVA-15, KSS-2, SPW-7, SPW-9 and SPW-10 expected the pad debris of the host save after a Rewind to Launch. Stock deletes it at the Space Center load, so the reload focuses the orbiting Kerbal X Probe, not a landed debris. SPW-7 therefore does not cover a LANDED recorder during an orbital end spawn, and no other lane does.
- B48's count floor was 7 while its fixture now gives 6: the next flight would have failed on a sound build.
- Flown 2026-12-23: CS-5 (1,116 s), CS-6c (1,405 s, was 2,342 s), CS-7 (second try, 4,084 s for both), RW-11 and RW-16 green on their corrected specs. What is left moved to LANE-REVIEW-LEFTOVERS.
- Next saving, not applied: 94 pure batch lanes on 15 shared hosts cost about 63 s of boot and quit each (section 1.3).
- For the owner (section 3): of the three operator lanes over 1,800 s CS-7 is now longhaul, B47 now takes 1,694 s (`2026-12-22_1649`), CS-6c is down to 1,405 s, B16 stays on request (it claims nothing a daily or nightly lane does not), and 19 cheap green operator lanes moved to nightly on 2026-12-22 (28 registry values no daily or nightly lane claimed); DBR-1 and LFH-1 (two more values) wait for a second green flight.

---

## LANE-REVIEW-LEFTOVERS: small items the 2026-12-22 lane review left [FILED 2026-12-23; test lanes, low]

- `windows=13` has not been seen in flight by GUI-2, 3, 5, 7, 8, 9, 10, 12, 15, 17, 18, 19 and 21 (last green at 12, 24 November to 12 December); GUI-1, 6, 13, 14, 20, 22 and 24 are green on it since 22 December. MRW-6 last flew 2026-12-15, green. Read them off the next run that has them; no flight of their own is needed.
- 15 report-only save blocks have a single green reading: arm them after a second one (`docs/dev/research/lane-review-2026-12-22.md`).
- The results archive has small gaps, so "latest run" read from `index.jsonl` can miss a flight: about 35 `.<runId>.archive-tmp` folders since 5 December are copies whose last step, the rename, Windows refused ("Access is denied"). `run.py` now tries that six times (`_replace_dir_patiently`); `archive_results.py --from <results>` copies an older run in. Provisional shared-boot runs are left out of the index on purpose.
- The next saving: 94 pure batch lanes on 15 shared hosts, about 63 s of boot and quit each (section 1.3). `run.py --shared-boot` is built and off by default; a wider flight comes before any tier uses it.

---

## ~~SEAM-ENDPOINT-LENS-READS-A-LEG-LEFT-BY-A-BURN~~: the map's sphere-of-influence check measured a replayed ghost on an orbit it leaves by a burn, and passed over ghosts on an orbit stored in two pieces [FILED and FIXED 2026-12-23 from the lane review; map render tracer (developer check, no player effect), low; flown green 2026-12-23, PR 3512]

- Seen in the first flights of V16M, V29M, V30M (`2026-12-23_0216`, `_0239`, `_0211`) and V8F (`_0212`) since #3427, each red on one seam-endpoint line. Every copy of a looped mission now has its own clock, so most are far from the seam: V30M's copy 2, in its Jool parking orbit two burns before Pol, read `ratio=508`. On the map all copies were on the right orbit.
- Cause 1: `MapRenderProbe.ComputeSeamEndpointGeometry` walked over every later orbit around the same body to find the next body, burns included, and read the orbit of now at that far instant. V8F had pinned such readings since August (its `Kerbin to Mun` raise is the Kerbin parking orbit).
- Cause 2: the recorder can store one coast in two pieces with different epochs; the map joins them (`CoalesceSameOrbitFragments`), the check looked up the single piece. A ghost on the second piece then read `skip.seed-not-at-clock` for good, and the faithful-parity lens (same comparison) passed over it as `reaimed-or-foreign-seed`.
- Fix: both lenses look the leg up among the drawn ones (`MapRenderProbe.DrawnLegs`), and the seam lens skips a recorded leg with another orbit before the seam (`skip.orbit-changes-before-seam`). A re-aimed arc is always measured. Every ghost now waits for the orbit its seed asks for (`skip.orbit-behind-seed`, until now re-aimed ones only): a new copy's first frame carries the stored piece's epoch, and OC-2 read `ratio=319.8` on the orbit of before a clock jump. Tests: `SeamEndpointDrawnLegTests` at the clocks of those flights.
- Lanes: V8F keeps the one raise that was real (copy 0, seamUT 31437181.8 or 182.0), OC-2 raises for copy 0 alone, V16M, V29M and V30M also require the new skip, and those three and V28M wait 6 s at the seam. GS-13 loses its phase-lock allowance pin: it had been read two corrections before the Mun, and the lane never draws the last leg as an orbit; V7M now requires the phase-locked crossing at Minmus measured on all three loops.
- Flown 2026-12-23: V16M, V8F, OC-2, V28M, V29M, V30M, GS-13 and V7M green on their corrected pins, V21M, V4 and V14M as guards.

---

## PARTPARITY-SETTLE-LOOPING-ANIMATION: a part whose animation never stops holds its whole sweep wave for 5 s [FILED 2026-12-22 from the lane review; part parity sweeps, test speed, low; needs one measuring flight; OPEN]

- `PartParitySweepPlan.DecideSettle` photographs a case 0.5 s after it unpacks when no `Animation` plays, else at the 5 s cap (tag `still-animating`). In the last archived runs of PP-1 to PP-10, PP-14 and PP-15, 242 waves waited for the cap, mostly for engines, RCS blocks and docking ports: about 1,000 s over all the sweeps together (PP-1 190 s, PP-2 180 s, PP-3 and PP-7 145 s each), not per sweep.
- Not changed, because the archive cannot prove it: each case is captured once, after the wait, so no log holds a reading at an earlier frame to compare with. A heat animation held at speed 0 also reads `isPlaying`, so many of these poses may be still from the first frame; nothing logged says which.
- A flight must measure, on PP-1 (610 s), PP-3 and PP-7, for every case whose animation still plays at 0.5 s: each `AnimationState`'s name, speed, wrap mode and normalized time; a hash of every transform's local pose and of the material colours at 0.5 s, 0.7 s and 5 s; and the full capture (coverage, `maxShapeBlob`, `maxColorBlob`, `minIou`, missing and extra renderers) at 0.5 s and at 5 s.
- Then the rule may settle on a pose and colours unchanged over 0.2 s if, on every such case, the two captures read the same; a case whose pose does move keeps the 5 s cap. `PP-7`'s light and heat cases also wait for a fade, which has its own cap (`LightSettleFor`) and must not be shortened by this.

---

## ~~SCENE-GHOST-RULE-ONE-PLACE: when a ghost shows and when it becomes a real ship is decided once per scene~~ [FILED 2026-12-22 on the owner's pick; DONE 2026-12-23; ghosts, low]

Flight, the map, the Space Center and the Tracking Station each worked out for themselves whether a recording is history (no ghost, no ship at its end). `SceneGhostRuleTests` puts 16 situations to all four and fails when they disagree without a stated reason. It found ARC-1 (fixed, see PROJECT-REVIEW-2026-12-22) and one more bug:

- A flight cut into pieces with ONE piece set to loop: flight and the map treated every piece as looping, the Space Center and the Tracking Station only that piece. A looping piece is never history and keeps its ghost on its predicted end, so with the launch looped, the last piece of a flight that is still coasting showed a second ghost and map line beside the real ship in flight. Decided: only the looped piece loops (design 12.7). The other pieces play at their recorded time whatever their neighbour does, so counting them as looping never gave them a loop.

Fix: `GhostPlaybackLogic.ResolveReplayScope` is the one place the scenes ask (`GhostReplayScope`: hides the ghost, holds the spawn). The flight flags pass, the map line, the Space Center turn, the Tracking Station's create pass, spawn pass and relay pass, and the crew side of the Space Center retirement read it. The differences left between the scenes are by design: the Tracking Station lists the real ship instead of its ghost and takes that ship over when its flight ends, and boosters that replay with their looping parent do so in flight only (the Space Center has no loop clock for them, so they stay history there). Not covered by the test: mission loop units (their window comes from the mission schedule) and those boosters.

Built beside it (2026-12-22): `RecordingCutAndJoinFieldTests` makes every `Recording` field state what happens to it at an optimizer cut, a Re-Fly cut and a join; `RecordedDataAppend` is the one routine that moves recorded data into a recording (four copies before). Seen while listing the fields, none with an effect a 1.0+ save can meet, so left as they are: `TerminalSpawnSupersededByRecordingId` stays on the first half of a cut, a join drops the later row's `SplitCommitEnd`, the optimizer cut does not copy `ChainBranch`.

---

## DESIGN-REVIEW-2026-12-23: the review of the design docs and gameplay rules, and what it filed [FILED 2026-12-23 on the owner's request; tracking entry, PAUSED by the owner 2026-12-23: 20 bugs and the full-station rule FIXED and merged; every open rule NEEDS THE OWNER'S DECISION, see `docs/dev/plans/plan-design-review-2026-12-23.md`]

- Every design doc was read against main 141c21762 as a player would live it, and each finding was checked a second time at e771fcc79 by a reviewer who did not write it. All by reading, the stock side in the decompiled game; nothing was flown. The docs that no longer matched were corrected in the same change. Write-ups and second checks: project files, `design-review-2026-12-23/` (`findings/`, `verify/`; `verify/` wins where they differ). Ids below are theirs. Paths are under `Source/Parsek`.
- Decided or known already, do not file again: a landed depot replaced by a newer ship (S7-G6), the Log follows the loop checkboxes (S9-G5), no ghost switch in Basic (S12-G2), reserved money cannot pay for the same upgrade earlier (S3-G4) nor for a launch after a rewind, also when the timeline could repay it (S3-G3; owner ruling 2026-12-23: no purchase or launch takes funds below 0), and the price of a rolled-out ship that a rewind removes stays charged (X2-G3: a saved purchase is never taken off the timeline).

Bugs: the game does not do what a ruling or a doc promises

- Career and crew
  - ~~S4-G1, high: a kerbal who is home stays locked because his stand-in is still out, also without any rewind; the crew row is filed under the seat's owner unless the stand-in died. `GameActions/LedgerOrchestrator.CommitRows.cs` `ResolveCrewRowName`, `Crew/KerbalsModule.Walk.cs`. Rule: the flight holds the kerbal who flew it. Goes with STAND-IN-NOT-HELD-FOR-HIS-OWN-FLIGHT.~~ DONE 2026-12-23: a crew row is filed under the kerbal who sat in the seat, for every ending, so a stand-in's flight holds the stand-in and not the kerbal he covers. Rows an older build filed under the owner are not rewritten; every reader reads them as who sat there (`KerbalsModule.RowsByWhoFlew`). A flight with no seat record stays the owner's. This replaces the builder's choice `#337`. `FlightHoldsWhoFlewItTests`. Limit: with the owner and his stand-in aboard one ship, the recording stores one ending for both.
  - ~~S4-G5: the Timeline's `Lost:` row, the launch hover and the Kerbals window name the owner for a stand-in's flight, and "(flown by ...)" can never show. Read the seat record in all four places.~~ DONE 2026-12-23: they read who sat in the seat (`KerbalsModule.WhoSatInSeatOf`); the Flights tab stays grouped per owner, with `(flown by <stand-in>)`. `NamesWhoReallyFlewTests`. Open: the crew shown in the Missions window and the Mission Profile still names the owner; the names must be handed to the mission model, which may not read the crew module.
  - ~~S4-G4: a rewind to before a hire makes a free stand-in for the kerbal who is not hired yet. Skip the slot while the hire row is ahead.~~ DONE 2026-12-23: he is held by his recorded flight but gets no slot and no stand-in until the clock reaches the hire (`KerbalsModule.IsHireStillAhead`); the same holds for a rescued kerbal before his rescue ends. `NotYetHiredKerbalStandInTests`.
  - ~~X2-G2, high: after a rewind a "new station / base / satellite" contract may never count the new ship. Stock compares launch numbers; a rewind turns the game's counter back and the restored contract keeps its high number. Keep the higher counter over the load, and let a returning ship keep its parts' launch numbers (`Controllers/VesselSpawner.Respawn.cs` about 311, `Core/VesselSnapshotOps.cs` about 765). Both halves together.~~ DONE 2026-12-23: Parsek's own time travel (Rewind to Launch, Re-Fly start, Discard Re-Fly) keeps the higher launch counter (`Rewind/LaunchCounterCarry.cs`), and a ship that comes back keeps its parts' launch numbers. F9, a stock revert and leaving a rewatch keep the save's counter. `LaunchNumberAfterRewindTests`. Accepted: a contract already stuck in a save stays stuck until enough launches; a ship launched after the rewind but before the contract's date counts as new.
  - X2-G1: a Re-Fly can save a kerbal who has already flown again, so he is in two places and the later ship comes back with an empty seat. The 2026-11-30 seal is built for vessels only (`Rewind/SlotInteractionSeal.cs`). Not built with the bugs: the 2026-11-30 ruling names contacts only, so sealing on "has flown again" is the owner's to decide.
  - ~~S3-G1: lab science is paid again after a rewind when the visit that sent it was dropped as "nothing happened". `SwitchIntent/SwitchSegmentNoOpClassifier.cs` should read the lab payouts the idle-on-pad check reads.~~ DONE 2026-12-23: both no-op checks keep a visit in which a lab paid science. `LabVisitKeptTests`. Open: a visit the player discards by hand, or flies with nothing recording, is still paid again after a rewind.
- World and spawning
  - ~~S2-G1: a base destroyed by another ship's crash comes back after a rewind, up to three times. Needs a "destroyed" row like the one for Terminate, tagged to the flight that did it.~~ DONE 2026-12-23: the loss of a ship a committed recording left in the world is a `VesselDestroyed` ledger row (47), `lostRecordingId` = the ship's own recording. Read like a Terminate row: never put back, held as a ghost until the loss after a rewind, taken back by a revert, a dropped flight or a Re-Fly that misses. Round 2, same day: the row is tagged to the ship that hit (the running flight's nearest, debris counting as the ship it broke off, `RecordedShipLosses`), also while that flight awaits its merge; the lost ship is found in a restored save by its recording too, whichever copy the save holds; and a ship is lost only when no piece with crew or a command part is left. `VesselDestroyedRowTests`. A put-back ship that breaks up within 5 s of its first physics is still a spawn death. Open: partial damage (recorder design 12.9.6), S2-G4, the crew holds of the lost base; a base whose last piece is destroyed in a later stay in flight is not written as lost, and a put-back one can then come back beside its piece; the recovery and termination rows find a put-back copy only while its spawn pid is known.
  - ~~S12-G1: after a rewind, launching the same craft again keeps the first ship (a one-recording flight) from coming back while the second exists. `Ghost/GhostPlaybackLogic.SpawnDecision.cs` 847-874. Its reason ended with the append-only ruling of 2026-10-19.~~ DONE 2026-12-23: the live-ship check also compares the launch id; an unknown id still holds, and chain links stay held.
  - ~~S14-G1: with a part mod removed, every end spawn opens stock's "Vessel Loading Error" again and marks the crew missing. Ask `RewindInvoker.CollectMissingParts` before both spawn calls.~~ DONE 2026-12-23: the spawn is held before the adoption and the crew rescue, no attempt is counted, one message per ship and game start. `MissingPartsSpawnHoldTests`. Open: a rescue pod with missing parts is dropped from its hold.
  - S2-G2, second half: a lander whose spot is taken near the player is not placed at all (its path is too short to walk back). Side step instead. Not built with the bugs: it is the same placement function and the same rulings (2026-09-23, 2026-10-01) as the base-module question under Rules, so it waits for that answer.
  - ~~S1-G1: driving a parked ship no saved flight owns, after a Fly from the Tracking Station, starts no recording on flat ground; the watch armed at the vessel change is cleared by the flight ready reset (`Controllers/ParsekFlight.cs` about 2809).~~ DONE 2026-12-23: the watch is armed again as the last flight-ready step (`ArmPostSwitchAutoRecordAtFlightReady`), for a ship on the ground, in water or in orbit, and after a quickload of an unowned ship. `FlightReadyWatchTests`. Lanes LAB-5, LAB-11, MINE-5a and MINE-15 switch this auto-record off because they need their ship unrecorded. Open: the same for a lone kerbal on EVA.
- Routes and loops
  - ~~X1-G1: a station Parsek holds back after a rewind reads "destination vessel lost ... delete this route", and a held landed base can lose its route to a neighbour. One shared question "held for a saved flight, until when?" before every "not found". GAP4-1 of PROJECT-REVIEW-2026-12-22 belongs to it.~~ DONE 2026-12-23: `Rewind/SavedFlightHold.cs` answers that question from the committed timeline and the endpoint resolver asks it before every "not found", on the ground and in orbit. The route waits with the date in its row, no neighbour within 100 m takes it over, a run that reaches the held end counts as held, and the ship that came back is found through its identity link row. A station rewound to the start of its own flight is held too: the mark that keeps its ship from being there twice is lifted while the ship is out of the world, as the end spawn does (found by IR-15's flight `2026-12-23_0846`). A ship another flight destroys later, or whose end spawn was given up, is lost, not held. The window's standing hold was written to a struct copy and never shown (GAP4-1). The guard that keeps both ends of a route off one ship knows a ship under its new identity too (`RouteEndpointDepotLegAndOneVesselTests`). `SavedFlightHoldTests`. Not repaired (shapes older than 1.0): a route on a recording without root part ids, whose station got a new number at an undock, reads it as lost while it is held, unless the Logistics window or a due run looked for the station before the rewind save. Open: a route already stopped before the rewind stays stopped; the message when a surface end's own ship is back at its spot still says "X not found, now delivering to X", as before; a looped mission (not a route) may still say its station is gone while it is held.
  - ~~S7-G3 / S8-G3: the lost-destination text names a Re-scan button that is not drawn for a loop route, and the row never turns red.~~ DONE 2026-12-23: `RouteLostEnd` reads the loss from the last hold; the row is red `Broken: destination lost` (or origin), the Logistics button tints, the text says what helps on the ground and in orbit, and Re-scan is named only where it is drawn. `RouteLostEndTests`. Such a route goes on being held at each run.
  - ~~S9-G4: after a rewind a loop stays silent until the date Loop was ticked. `Missions/MissionStore.cs` `SetLoopEnabled` is the only stamp; routes had the same fix.~~ DONE 2026-12-23: a load that puts the clock before a loop's start date moves that date to the loaded clock (`MissionStore.RestampLoopsAheadOfClock`), except a Mission Rewatch's own rewind.
  - ~~S8-G2, first half: a linked route waits for ever for a partner that lost its end.~~ DONE 2026-12-23: the partner gate lets the route go while the partner's last run was held at a lost or moved end; a partner held for a saved flight, or by a full or empty depot, is still waited for. `RouteRoundTripLinkTests`. Second half (the link itself) not built.
  - ~~S9-G6, low: no countdown for a loop without a window, though `ComputeNextRelaunchUT` knows it.~~ DONE 2026-12-23: the mission row counts down to the engine's next relaunch for a free loop and for one that does not line up (with `(!)`). A loop that waits for a station still shows none.
- Messages, watch and Profile
  - ~~S12-G5: messages posted while a flight's end loads the next scene are never drawn: the supply route offer, the Re-Fly losses line (owner, 2026-11-06), "Re-Fly slot sealed", the ledger guard line. `ParsekHarmony.QueueNoticeForSettledScene` exists for this.~~ DONE 2026-12-23: these lines wait in `SettledSceneNotices` for the next settled scene, 6 s each; the route offer counts as made only once seen, and a save keeps an unseen one. `SceneLoadMessageTests`. Open: "Recording discarded - idle on pad" can still be lost.
  - ~~S10-G1: while you watch a nearby ghost, W also drives your parked rover. Add WHEEL_THROTTLE, WHEEL_STEER and THROTTLE_CUT_MAX to `WatchModeLockMask`.~~ DONE 2026-12-23: the near watch, the far watch and the Mission Rewatch locks hold the three controls.
  - ~~S6-G1: Rewatch of a mission whose ghost box is off shows an empty pad.~~ DONE 2026-12-23: a visit switches the mission's own recordings on in memory after the return point was written, and the put-back brings the player's choice back, also after a crash. Rewatch is greyed for a flight that never left the launch site.
  - ~~S5-G3: the Re-Fly question says recovered craft are "back in flight"; since 2026-10-20 they are held. `Rewind/RewindInvoker.Advisory.cs` about 232.~~ DONE 2026-12-23: the question names the date and the ship, and says that ships used or recovered later show as ghosts and keep what they earned.
  - ~~S11-G2: a rover drive from the pad or up to a dock has no Drive row, and a rover that undocks reads as "Flight".~~ DONE 2026-12-23: up to 3 s off the ground between two stretches on it reads as ground (`ReadGroundHops`), and only a drive that touches a landing or a takeoff is a roll. Reading only, no stored row changes. Open: a hop of over 3 s, likely in low gravity, still takes the Drive rows on both sides of it.
  - ~~S11-G3: a vessel's Spent total leaves out a phase whose Spent is unknown instead of showing `-`.~~ DONE 2026-12-23: a phase with an engine burn of unknown Spent is `-`, and so is its vessel; a phase that fired no engine counts as nothing spent. Five fixture totals turn to `-` (duna-ike x3, eve-gilly, jool-laythe).

Flights for the bugs fixed on 2026-12-23 (the others are proven by unit tests)

- Proven in the game 2026-12-23, build 37e191239d: S1-G1 and S14-G1 (CI-13's first act), S3-G1 (LAB-15), S6-G1 (MRW-4), S9-G4 (LF-2), S12-G5's losses line (CL-4; the supply route offer half is unit-tested only). LAB-5, LAB-11, MINE-5a and MINE-15, which switch off the auto-record S1-G1 restored, are green.
- S2-G1: PROVEN 2026-12-23, CI-13 `2026-12-23_0700`. No lane finds the lost ship in a save that holds an older copy of it (`Destroyed ship found by its recording`), nor a base that loses its last piece.
- S12-G1: PROVEN 2026-12-23, SPW-2 `2026-12-23_0705`: after the rewind the orbiting ship's own craft is launched again, `... suppression lifted ... (otherLaunchesOfCraft=1)`, and the first ship still comes back at Duna.
- S10-G1: PROVEN 2026-12-23, W1 `2026-12-23_0756`: the near watch's input lock holds the wheels' throttle and steering.
- X2-G2: PROVEN 2026-12-23, RW-5 `2026-12-23_0623` with one more launch and recovery before its rewind; the `Rewind:`, `Re-Fly:` and `DiscardReFly:` `launch counter` lines each keep the higher number.
- X1-G1: PROVEN 2026-12-23, `IR-15-route-end-held-for-saved-flight` `2026-12-23_0858` (the route's destination is flown, committed and rewound; the run that comes due is held with the date, the next one delivers), after `_0846` was red on a real miss. RS-2, whose depot and silo are now found by their link rows, is green (`2026-12-23_0841`). The same in orbit has no lane.
- S4-G1: PROVEN 2026-12-23, `RW-29-standin-retired-dismissed-across-rewind` `2026-12-23_0918`: the stand-in's flight is filed under him and its recovery ends his booking, not the original kerbal's. S4-G4 and S4-G5 have unit tests only.

Rules: the game does what was decided; the owner chooses. NONE of the open ones below is approved. The numbered questions, with today's behaviour, the proposed rule, what speaks against it and the code it touches, are in `docs/dev/plans/plan-design-review-2026-12-23.md` (38 items, X2-G1 and the second half of S2-G2 included); write his answers there and here.

- ~~S7-G1 / S8-G1 a route holds the whole load for one full tank.~~ DECIDED AND DONE 2026-12-23 (owner: "we should definitely deliver something until B is full", checked when the ship arrives; card "S pays at each stop"): a run fills each stop up to its room at arrival, the origin pays at each stop only for what lands, a pickup gives only what the later stops have room for, and a run is held only when nothing fits anywhere. Rules in the routes design 6.5, code `RouteRunCargo`, tests `RouteRunCargoTests` and `RouteFillUntilFullTests`. With it: Pause between two stops lets the run finish (it stopped the run there, against the ruling "runs finish" of 2026-12-16). Open: no committed fixture has a stop that receives stored parts only, so the hold text naming a stored part has unit tests only; no lane pauses a route between two stops.
- X1-G2 a rewind empties tanks routes had filled; S2-G3 time jumps make no ore, fuel or lab science for ships that are really there (a ship that appears during the jump keeps the ruling of 2026-10-17); S5-G1 a cargo flight is not offered while its tanker could be re-flown; S5-G2 your own ship is listed as left behind after a station visit; S9-G1 a loop starts with 20 copies; S9-G2 flying a looped ship again stretches its loop; X1-G3 and X1-G4 alarms across rewinds and jumps; S11-G1 a docked trip is one "Docked" section; S4-G2 and X1-G5 when a stand-in is given and at what level; S7-G2 a route comes back paused; S2-G2 base modules moved 15 m apart; S14-G2 ghost kerbals do not move their limbs; S8-G5 closed tanks; S6-G2 a revert after a test teleport stays off the timeline.
- Low: S1-G2, S2-G4, S4-G3, S5-G4, S5-G7, S8-G4, S9-G3 (the typed period of a window-locked loop cannot be edited), S8-G6 (one drift limit for both checks), S10-G3, S11-G6, S15-G1, X1-G6, X2-G4.

Texts, small: S2-G6, S4-G6, S5-G5, S5-G8, S6-G3, S7-G4, S9-G7, S10-G2, S11-G4, S11-G5, S12-G3, S12-G4, S12-G6 (red only), S13-G1, S13-G2.

---

## PROJECT-REVIEW-2026-12-22: the whole-project review and what it filed [FILED 2026-12-22 on the owner's request; tracking entry, OPEN until the small items are done or dropped]

- 28 areas were read at main 43cb1a1 and the serious findings checked again, many with a failing headless test. Nothing was flown, no fix was built. The write-ups (`findings/`), the second checks (`verify/`, they win where the two differ) and one failing-test patch per tested id are kept on the owner's PC in `docs/handoff/project-review-2026-12-22/`. "Test `X`" below is `verify/X.patch`, which fails on main. Paths are under `Source/Parsek`, line numbers are about, at 43cb1a1.
- Filed as entries: CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI, DOCK-MARK-SURVIVES-UNDONE-DOCK, CLAW-GRAB-OF-HEAVIER-SHIP-NOT-RECORDED, TWO-OTHER-SHIPS-DOCK-ENDS-RECORDING, BG-RELATIVE-FRAME-LOST-AT-ENV-CHANGE, LEFT-SHIP-CRASH-PREDICTED-LATE, SAVE-LOCKED-FILE-DROPS-FLIGHT, LOAD-UNREADABLE-FILE-DROPS-RECORDING, FOLDER-NAME-DOUBLE-SLASH, REFLY-DIALOG-ESC-LOCKS-CONTROLS, MERGE-DIALOG-ESC-EMPTIES-VESSEL-IDS, TS-FLY-SKIPS-SCENE-SETUP, LOOK-AT-SHIP-STOPS-ITS-RECORDING, FLY-INTENT-EXPIRES-ON-SLOW-LOAD, SPAWN-BELOW-ZERO-ALTITUDE, CREWLESS-EVA-SPAWN, SPAWN-BOX-IGNORES-ROTATION, ROUTE-SHORT-PART-PICKUP, LOOP-TIMED-FROM-REPLACED-ATTEMPT, SPLIT-FILES-FALSE-VESSEL-BUILD, ONE-DEATH-PENALTY-PER-FLIGHT, PRE-PARSEK-SCIENCE-FORGOTTEN, CLEANUP-RECOVERY-PAYS-PLAYER, CONTRACT-CLOSE-SKIPS-CLEANUP, WARP-LOSES-DEADLINE-PENALTY, REWIND-LOSES-OPEN-CREW-XP, REWATCH-COPY-EDGE-CASES, MISSING-MOD-DISABLES-REWIND-POINT, REWIND-SAVES-REREAD-EACH-MINUTE, CONTRACT-SNAPSHOTS-LEFT-BEHIND, REWIND-FAILURE-LEFTOVERS, SECOND-REFLY-SHOWS-FIRST-ATTEMPT, DATE-LINE-LONGITUDE-AVERAGED, CUT-BRINGS-BACK-REMOVED-PARTS, EDIT-FIELD-CLICK-AWAY, LOGISTICS-LOCKS-CAMERA, TIMELINE-ROWS-NOT-FOUND, PLAYER-TEXTS-DEVELOPER-WORDS, WATCH-CAMERA-ON-NEWEST-COPY, MAP-COPY-BOOKKEEPING, MAP-COPIES-ON-NEWEST-ORBIT, REAIM-MAP-LEG-TURN-LEFTOVERS, TS-MARKER-CLICK-DOES-NOT-FOCUS, LOOP-RESET-KEEPS-OLD-COLOURS, PER-FRAME-COSTS-2026-12-22, RECORDINGS-WINDOW-SLOW-REFLY.
- Wrong or intended, do not file again: REC1-4 (stock puts the saved throttle back at unpack), GUI-10 (a refused jump says nothing: the no-message-for-a-no-op rule), REC4-5's player impact (no reader shows it; `RecordingFinalizationCacheApplier.cs` 797 is worth a test). Already accepted: REC2-4 (see PART-ACTION-RECORDING-COVERAGE).
- Correction to LAUNCH-SITE-WOUND-LONGITUDE (done v12, a frozen file): the 2,686 fixture longitudes "outside 180" are metres of Relative sections, not degrees; no wound longitude is known. Its wrap is harmless; do not extend it.

Closed 2026-12-23, the reasons and tests are in `done/todo-and-known-bugs-v13.md` under this id: PAT-2, PAT-5, SCN-5, GPE1-4, GPE2-3, MAP1-6, MAP2-5 and GAP4-1 fixed (PAT-5: `S0.14` drives that switch and must stay green); LED2-5, LED2-6, REC1-2, SCN-4, RWD2-5, GPE2-4, REC2-7, PERF-8, REC1-3, FLT-5, GUI-7 and PERF-4 not worth it.

Small items, listed only here ("once" = read once, not checked again):

- Recording and saving
  - ~~FLT-2 / REC1-1 / ARC-2: an F5 while recording leaves out time-jump, held-part and breakage events, so an F9 loses them; `ParsekFlight.FlushRecorderIntoActiveTreeForSerialization`, `ParkedSplitSaveOverlay`. Trap: a resume must then write a HeldPartReleased. Tests.~~ DONE 2026-12-22: the save flush and the parked-split overlay move the segment events too, and a resume from an F5 writes the release of a part still held there (`HeldPartTrack.CloseOpenHoldAtResume`). `SaveFlushSegmentEventsTests`, `QuickloadResumeTests`. Flight owed: F5 while a kerbal holds a part, F9; expect `Held part: released` with `reason=quickload-resume` and the ghost holding the part up to the F5.
  - ~~REC1-5: a load that resumes a lander standing on an airless body writes a short orbit through the ground; `FlightRecorder.StartRecording.cs` 246.~~ DONE 2026-12-22: the packed start asks the same surface question as the two other rails entries (`RecordingFinalizationCacheProducer.IsSurfaceTerminalSituation`). Source-gated only (`PackedStart_AsksTheSurfaceQuestionBeforeItOpensAnOrbit`). Flight owed: F9 a landed lander on the Mun while recording; log `Recording started on rails on the surface`.
  - ~~REC2-3: a piece of the flown ship is recorded twice when a background ship breaks in the same frame; `BackgroundRecorder.SplitDetection.cs`. Test.~~ DONE 2026-12-23 (branch `other-ship-breakup`): the background scan skips a piece whose decouple origin chain never reaches its parent (the focused rule, `BackgroundRecorder.ClassifyBackgroundSplitScanCandidate`; an unknown origin is kept), and every breakup child creation site (both loops of `ProcessBreakupEvent`, `RegisterBackgroundSeparationChildren`) first asks `BackgroundRecorder.IsPieceAlreadyRecordedBySameSplit`, so whichever window closes second makes no second recording. A BackgroundMap entry counts only for a recording of that pid made by another branch point within one coalescing window (0.5 s) of the split whose launch guid does not conclusively differ (`SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit`); a stale one (recording gone, other vessel, not a split piece, older, other launch) is logged and replaced; a piece destroyed in the window is found in the tree. `SeparationPieceRecordedOnceTests` (both orders through `TickBackgroundSeparationWindows` and the real `ProcessBreakupEvent`, then a save and load: one recording per piece, one parent). Not covered: a piece whose origin chain reaches a vessel the flight does not record is left out, as on the focused side. Also not covered: a controllable piece of unknown origin that a background ship which cannot be controlled itself records first gets no rewind point from either side (the piece is still recorded). AIR-3 re-flown green 2026-12-23 (`2026-12-23_1302`, no vessel recorded twice), but only the drone shed vessels at the impact, so neither guard fired. Flight still owed: a collision in which both ships shed pieces; log `piece already recorded by the same separation` or `came off another vessel`, one ghost per piece.
  - ~~REC2-5: crash fragments of a background ship skip the size filter; ruled 2026-12-12: same size limit, a dropped or crewed piece is always kept, new flights only.~~ DONE 2026-12-22: `BackgroundRecorder.IsSmallCrashFragment` drops a piece under the size limit only when the parent's events prove a break no decoupler fired; crew aboard, a fired decoupler or no such event keep it. New flights only. `BackgroundSeparationShapeTests` (the call is source-gated). Flight owed: crash a background ship near you; log `small crash fragment not recorded`.
  - ~~REC2-6: the rest of an undocked background ship has no start snapshot: a plain sphere ghost; `TryBuildAndAttachParentContinuation`.~~ DONE 2026-12-22: the continuation takes a snapshot of the live ship right after the undock, for the ghost and for the spawn (`BackgroundSplitTests`). New flights only. Flight owed: undock a background ship from EVA and watch the replay.
  - ~~REC3-4 / REC4-4: merging two old-rule rows drops the second row's end biome, situation and route windows; `RecordingOptimizer.MergeInto`. Tests.~~ DONE 2026-12-22: `RecordingOptimizer.CarryAbsorbedEndFields`, which takes the end biome, end situation, scene-exit situation, transfer target, dock mark and route windows of the later row. `MergeIntoEndFieldsTests`. A row merged before the fix stays as it is.
  - ~~REC3-5, GAP4-5 (once): an unknown branch type (Test) or ledger enum value of a newer save is written back as a known one; `RecordingTree`, `GameAction.TryParseEnum`.~~ DONE 2026-12-22: the number is held (`BranchPoint.UnknownTypeNumber`, `GameAction.unknownEnumNumbers`) and written back; in memory the value still reads as before. Tests in `BranchPointExtensionTests`, `GameActionSerializationTests`.
  - ~~GAP3-1: `BuildEngineIntervals` used an unstable sort, so a burn across a recording seam could read as off.~~ DONE 2026-12-22 for the Mission Profile (stable sort, `EngineIntervals_ABurnAcrossARecordingSeam_StaysOn`). Split rule 4's `EngineFirings` has the same sort and is frozen: its half waits for a version 5.
  - ~~GAP3-2 (once): discarding an unchanged switch segment also deletes other ships' separations; `SwitchSegmentAttempts.CollectSessionAuthoredBranchPointIds`.~~ DONE 2026-12-23 (branch `other-ship-breakup`): `TryDiscardActiveSwitchSegmentAttempt` removes only the branch points new since the switch that name a recording it removes (`NarrowSessionBranchPointsToDiscardedRecordings`, the caller narrows; `CollectSessionAuthoredBranchPointIds` keeps its "current minus baseline" contract). Another ship's separation keeps its branch point, links and rewind point, which the commit promotes. A ship that docked to the segment's vessel: the dock names the removed segment, so it goes; that ship's link falls back to the breakup it kept flying past (or none), it is marked to be written again and keeps its Docked ending. A degenerate discard whose segment recording is already gone from the tree still removes the new branch points that name it, and no other new one (before: every new one). `SwitchDiscardKeepsOtherShipSplitTests` (discard, save and load through `SaveTreeRecordings` / `TryRestorePendingTreeNode` and the rewind staging state, `CommitPendingTree`: links intact, `promoted normal staging rp=rpM`; the two dock cases). Live-proven 2026-12-23 by lane S0.17 (`2026-12-23_1315`).
  - ~~GAP3-3 (once): each commit merges rows it then keeps unchanged; `TreeCommitService.ApplySessionMergeToRecordings`.~~ DONE 2026-12-23 (branch `other-ship-breakup`): `SessionMerger.MergeTree` takes the kept ids and skips them before the checkpoint ensure, so a kept row is neither merged nor marked dirty; callers with no ids merge every row as before. `SessionMergerKeptRecordingsTests`, `RouteSourceEpochMetadataRewriteTests.ReCommitOfRouteTree_KeptOrbitalSourceWithoutCheckpointSections_IsNotTouched` (the "known remaining case" of ROUTE-SOURCE-EPOCH-ON-METADATA-REWRITE, closed).
  - ~~SCN-1: a held vessel's stand-in ghost can show the shape from an older rewind.~~ DONE 2026-12-22: `ClaimedVesselHoldGhost.DropRewindSaveVessels` empties the copies on a cold load and at a Re-Fly start (`ClaimedVesselHoldGhostTests`). Owes a flight: Rewind-to-Launch with a claimed station, then a Re-Fly; expect `Rewind-save copies dropped` and a ghost shown `from=despawn`.
  - SCN-2: a throw in an in-session load skips the restore loop. ~~SCN-3: the hydration repair forgets `VesselSnapshotGivenAway`; Test.~~ DONE 2026-12-23 (branch `other-ship-breakup`): both copies in `ParsekScenario.HydrationRepair.cs` (`RestoreCommittedSidecarPayloadIntoActiveTreeRecording`, `CopyCommittedPayloadIntoLoadedRecording`) carry the flag, as `Recording.DeepClone` does; nothing else changed. `HydrationRepairGivenAwayFlagTests`.
- Ghosts, map and Tracking Station
  - ~~GPE1-5: an old loop crash explodes when warp drops.~~ DONE 2026-12-22 (branch `claude/review-small-b`): a loop end more than 2 real seconds past (2 s of game time at 1x, scaled by the warp rate so a crash in view at warp still plays) goes by with no explosion, splash or crash hold, in flight and at the Space Center (`GhostPlaybackEngine.IsCycleEndTooOldForEffects`). Tests `LoopCrashAgeTests`.
  - ~~GPE1-6: the watch host counts mission members in the Auto loop queue.~~ DONE 2026-12-22 (branch `claude/review-small-b`): `ParsekFlightPlaybackHost.TryGetLoopSchedule` and the map's overlap schedule (`TryResolveOverlapScheduleAnchor`, `IsStandaloneOverlapRecording`) leave the loop-unit members out, as the engine and the Space Center do. The host also no longer refills the frame's `cachedTrajectories` to answer, which dropped the re-aimed members from it. Tests `AutoLoopQueueUnitExclusionTests`.
  - ~~GPE2-5, PAT-3, PAT-6 (once): one recording that throws stops the ghosts after it (flight, Space Center) or breaks the Tracking Station (`GhostTrackingStationInitPatch.Prefix`). No known trigger. Tests for the first two.~~ DONE 2026-12-23 (branch `one-bad-recording`): each playback loop guards one recording's turn and pauses a recording that threw for 10 s of real time or until the committed list changes, with one shared rule keyed by recording id (`PlaybackEntryFailurePause`, so a list shift cannot move a pause); the first failure logs a Warn with id, vessel, exception type and stack, repeats are rate-limited per id. Flight: `GhostPlaybackEngine.UpdatePlayback` (the turn-back scope and `frameFlags` reset in a `finally`, the frame tail always runs, and the ghost census and the iteration trace, which read every recording before the events go out (the trace in every Re-Fly session), survive a recording that throws there too), a time-sliced build left half done is destroyed and the ghost hidden while paused, and the frame tail hands out each created / completed event under its own guard (a throwing handler used to lose every later event, so their vessels never spawned); the early debris end queues its completion before its explosion. Space Center: the loop body moved to `ParsekKSC.UpdateKscRecordingPlayback`, and a root `SpawnKscGhost` built is destroyed when its setup throws. Tracking Station: the Awake prefix catches everything (stock Awake always runs), and the startup create and every per-recording loop of the lifecycle tick (`GhostMapPresence.UpdateTrackingStationGhostLifecycle`) guard one recording's turn: the end-spawn decision and the end spawn, the refresh of the ghosts already on the map with its placed switch, chain deferral and removals, the overlap copies and their reaper, and the create loop. A recording paused by one of them is skipped by all of them, and only the last loop with a turn for it forgets it. While it is paused a map ghost it already has stays as it is, on the orbit it has (it is not hidden, unlike in flight and at the Space Center), and so do its overlap copies. `RunOverlapPerInstanceSweep` is shared with the flight map, so its guard holds there too. A retried end spawn builds no second vessel: the spawner catches its own throws and removes the half-built vessel. A retry never sends a completion or plays an ending twice: every latch is set before the step it guards and the containment keeps it (never `DestroyGhost`, which clears the completion mark). Tests `OneFailingRecordingPlaybackTests` (through `UpdatePlayback`, mono), `TrackingStationAwakeContainmentTests` (the prefix, the startup create and the lifecycle tick; the placed switch, the chain deferral and the reaper have source checks only, they cannot be made to throw headless), `SpaceCenterOneFailingRecordingTests` (source checks: `ParsekKSC.Update` cannot run headless), `PlaybackEntryFailurePauseTests`. Not covered: a throw in the frame setup before the per-recording loop (`RebuildAutoLoopLaunchScheduleCache`, `UpdateNearWarpKeep`), a throwing subscriber stops the later subscribers of the same event (the guard is per event), a Tracking Station map vessel half created by a throw is not removed, the steps of the Tracking Station tick that work over all trees or the whole list at once and so name no recording (`NoteMapLoopUnits`, `RefreshGhostProtoNamesIfDisplayNamesMoved`, `GhostChainWalker.ComputeAllGhostChains`, `CurrentTimelineInactiveRecordingIds`, `ComputeMapSuppressedRecordingIds`; a throw there still ends the tick, and the next one tries again), and the flight map passes other than the overlap sweep. Flight owed: none of this has a known trigger; a lane that makes one recording throw (a test-only hook) would check that the others still spawn.
  - ~~ARC-1: the Tracking Station lifts the historical gate for every mission during a Re-Fly.~~ DONE 2026-12-22: the gate in `GhostMapPresence.SourceResolution.cs` asks `IsInReFlySessionTree`, as flight, the map and the Space Center do, so only the re-flown mission is exempt (`SceneGhostRuleTests`, red on the old code). No player path found: leaving flight ends the Re-Fly through Merge or Discard before the Tracking Station loads, so no CHANGELOG line.
  - ~~PAT-4: a loop whose parts are all missing is rebuilt and logged every frame; `ParsekKSC.cs`.~~ DONE 2026-12-23 (branch `one-bad-recording`): a build that made no ghost is remembered by recording id until the committed list changes or the scene reloads, and logged once (`ParsekKSC.ShouldSkipKscGhostBuild` / `RememberFailedKscGhostBuild`); the end-of-flight spawn does not need the ghost and is unchanged. `SpaceCenterOneFailingRecordingTests`. Flight owed: Space Center on a save whose looped craft uses only a part the install lacks; one `its build made no ghost` line, no repeat.
  - ~~PAT-7: the crash check does not wait 10 s after an error; `PredictedCrashReconcilerHost`.~~ DONE 2026-12-23 (branch `one-bad-recording`): the pure `PredictedCrashReconcilerHost.IsPassDue` lets a pass that threw block every trigger (a committed-list change included) until its 10 s retry time; the first failure logs its stack. `PredictedCrashPassDueTests`. No known trigger, no flight owed.
  - ~~STA-2: docking mode on the map drops the watch control lock.~~ DONE 2026-12-22: both watches put their lock back on the next frame (`ReassertWatchModeControlLock`, `FarWatchController.ReassertInputLock`), and so does a Mission Rewatch's end countdown (`RewatchSession.ReassertEndingWarpLock`, unit test only); FLIGHTUIMODE was not added to the masks because it also blocks the maneuver editor. Flown 2026-12-22, lane CN-2: red on c9fba3777 (`watchLockAfterFrames=False`), green on d34aa4a02. ~~STA-3: Esc does not close the Tracking Station ghost popup.~~ DONE 2026-12-22: `ParsekTrackingStation.WasGhostPopupClosedByStock` clears the selection. Flown 2026-12-22, lane H23: red on c9fba3777 (the popup came back), green on d34aa4a02 (`escClosed=true`).
  - Log noise and garbage: ~~GPE1-1~~ (DONE 2026-12-22: `Auto loop queue rebuilt` is written when the queue changes), and once: GPE1-7.
- Career, rewind and routes
  - ~~GAP4-3 (once): experience banked in a lab is not recorded, so a rewind removes it; `ExtractJustArchivedCareerEntries`.~~ DONE 2026-12-22: the recovery takes every career-log run since the kerbal's last recovery or death, so a lab's entries get a row with the recovery's own. `CrewFlightLogSnapshotTests.Recovery_TakesEveryEntryArchivedSinceTheLastFinishedFlight`. A recovery no recording owns still gets its bare `Recover` back after a rewind when a lab visit came before it: `KerbalsModule.LastFlightEntries` judges the last flight only (the lab's own entries of such an unowned trip are not put back, as before). A kerbal who died and respawned keeps his old level in one case (known limit, not touched).

  - ~~GAP1-3: a one-shot strategy can count as active for good after a rewind and block a slot.~~ DONE 2026-12-22: the slot walk of `StrategyReservationPredicates` reads a switch-on and switch-off at one moment as a pair that frees its slot at once (`StrategyReservationTests`).
  - ~~LED2-3: `SuppressionGuard` does not restore the outer guard; Test.~~ DONE 2026-12-23 (branch `other-ship-breakup`): the guard keeps the three flag values it found and `Dispose` puts back its own ones. `SuppressionGuardNestingTests` (same kind, mixed kinds, an inner scope that throws).
  - The eight route findings LOG1-1 to LOG1-4 and LOG2-1 to LOG2-4 are filed by the supply route PRs that fix them.
  - ~~W11 of `docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`: a drifting mission loop stops for good after launch 8192; `MissionPeriodicity.MaxScheduleSteps`.~~ DONE 2026-12-22, see LOOP-SCHEDULE-STOPS-AT-8192.
- Windows and upkeep
  - Done 2026-12-22 (reads checked first): GUI-6, windows open no taller than the room under their top edge (Test Runner, Logistics and Settings keep their minimum height); GUI-11, the greyed "Warp to Next Spawn" says why; GUI-12, folders sort by Launch site and # (not by Phase: a folder has no phase, its cell is blank); GUI-13, a second Diagnostics Report measures the sizes again; GAP4-4, a kerbal stock lists as dead or missing reads `Lost` in the Kerbals window.
  - GUI-14 (once): leftovers.
  - ARC-3 (once): the old flight preview can never start; see DEAD-CODE-TEST-ONLY-METHODS-PARKED. ARC-4 (once): this file and `autotest-status.md` need a scripted rotation. Refactors: `findings/ARC.md`.

---

## ~~ROUTE-SHORT-PART-PICKUP: a route that finds fewer stored parts than recorded still delivers them all~~ [FILED 2026-12-22 from the project review, area LOG2; FIXED 2026-12-23]

- Was "Left open (b)" inside the struck ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW. `RouteDeliveryPlanner.PrepareDelivery` (about 202-288) holds back resources only, and `RoutePickupSourceGate.TryBuildReservations` reserves resources only.
- FIXED with the fill-until-full rule (routes design 6.5): the delivery row names the parts it stored (`RouteInventoryManifest`, an existing optional key), a stop never stores more parts than are aboard (`RouteRunCargo.AboardAt`), and the reservation holds stored parts too. A row an older build wrote names no parts and reads as the recorded parts, as far as they were aboard. Tests: `RouteRunCargoTests`, `RouteOrchestratorDeliveryTests.StoredParts_DeliveredRowNamesWhatWasStored_AndSurvivesASave`.

---

## LOOP-TIMED-FROM-REPLACED-ATTEMPT: after a Re-Fly the loop timing, the Missions tab and the Mission Log still use the replaced attempt [FILED 2026-12-22 from the project review, findings MIS-1 and MIS-2; missions, low-medium]

- What: a looped mission waits for minutes when the lost attempt was the longest part. The tab still says Destroyed; the log shows a second Launch and the old crash.
- Cause: `MissionLoopUnitBuilder.ComputeTrimmedMemberWindows`, `MissionStructureBuilder.Build` and `MissionEventDigest` (about 181, 408) do not drop superseded recordings.
- Proof: tests `MIS-1`, `MIS-2` (fixture `refly-split-crewed-merged`).
- Fix (M): skip ids of supersede rows (not a running Re-Fly's suppression) in the windows and put the supersede version in `BuildSignature`; one shared filter step for the UI readers. Traps: do not renumber interval keys, and do not filter inside `Build` (routes derive saved keys from it). After the merge show only the flight that counts with one row "Flown again from here", as the Mission Profile does (`docs/dev/design-mission-profile.md`, ruling 2026-11-22).

---

## ~~REAIM-MAP-LEG-TURN-LEFTOVERS: on a looped flight to another planet the ship stands still in its capture burn, and a map line can be drawn off its orbit or for the previous window~~ DONE 2026-12-23 [FILED 2026-12-22 from the project review, findings MAP2-1, MAP2-2 and MAP2-3; map, re-aim, low]

Measured headless on the recorded flights to other planets, windows 0 to 2, through the real unit builder, resolver, positioner and map leg code. All three still happened.

| what | before | after |
|---|---|---|
| the ghost of an orbit arrival stands still in its capture burn | 666.5 s moho, 565.0 dres, 242.5 duna-direct, 524.0 eeloo, 816.5 eve, 469.0 jool, 218.5 minmus-duna, 219.0 minmus-kpark, 96.0 mun-duna | 0 s; within 5 m of the recorded path turned with the window |
| MAP2-1: a burn at the target is drawn on the map at the orbits before the turn | duna-direct 960 to 2,824 km, minmus-kpark 919 to 1,696 km, mun-duna 780 to 1,456 km | within 20 m of the turned path |
| MAP2-2: a burn between two turned orbits slides off its path | up to 16.3 km jool, 10.8 km duna-direct-landing, 10.5 km duna-direct, 8.9 km eeloo, 3.4 km moho | at most 12 m |

- Cause: an orbit arrival turns its orbits by the window's angle, but nothing carried that angle to the samples recorded over the ground. The flight positioner refused them, and the map returned the turned orbits only for a landing. The anchor also read the turn as motion along the orbit, so on a tilted orbit it slid the leg.
- Fix, one source for flight, map, Tracking Station and Space Center: the loop unit's clock (`LaunchCutClock`) carries the window's arrival turn (`LaunchSideTurn.AtArrival`, from `MissionLoopUnitBuilder.ArrivalOrbitTurnOf`) next to the launch turn, and `TurnAt` answers for the recorded time read. The recorded sections of an orbit arrival are named as a landing's are (`ReaimPlaybackResolver.MayTurnArrival`), and the map returns the turned orbits for both. `AnchorPoleTurnDegrees` turns a leg about the pole before it is anchored. A later piece that already hands out turned samples (`TurnedConicBody`) does not take the angle twice.
- Bit-identical: a window with no turn, a landing (it waits instead) and every faithful loop carry no arrival turn (`OnlyATurnedOrbitArrival_CarriesAnArrivalTurn`, `ReaimLandingCensusTests`).
- Tests `ReaimTurnedArrivalBurnTests` (35 cases), each red with its part of the fix taken out (six mutations).
- MAP2-3 (two caches keyed a window by number only, so a loop turned off and on showed the old path): DONE 2026-12-22, the Director's chain key and the run arcs' key carry the plan digest (`GhostMapPresence.ResolveReaimWindowDigest`); tests `ReaimWindowCacheKeyTests`.
- Not changed, a general rule of the map: a line that has no orbit on both sides, ahead of the ship, is drawn over the ground and is exact at the ship only.
- Flown 2026-12-23 (V49M `2026-12-23_0810`, build 9ae535b76f): red on `Orbit-turned re-aim ghost placed on its recorded section: ... body=Duna` alone. The lane stopped inside the burn with nothing watching the ship, and a ship out of sight is not placed at all (`hiddenByZone`), so the line could not come. The lane now watches it from 20 s before the burn to 40 s into it: `2026-12-23_0827` PASS, the ship moves through the burn on the turned path.
- The landing's clock is unchanged; its burns between two turned orbits on the map are drawn right too now (eve3-landing-stock: 198 km off before, 0.9 m after).

---

## DMAGIC-ASTEROID-CORRECTION-UNTAGGED: DMagic's asteroid science correction is a fixed row no flight owns [FILED 2026-12-22 from reading the mod and the ledger for DMAGIC-SCIENCE-REPLAY; OPEN; mods, ledger, low]

- What the mod does: `DMagic.Scenario.DMRecoveryWatcher` (decompiled `DMRecoveryWatcher.cs:53`; Space Center and Tracking Station) hears `OnScienceRecieved` and, for a subject on its asteroid list, calls `AddScience(-(sci - num), ScienceTransmission)`. The amount is not multiplied by the career's science gain, and it can also be positive.
- What Parsek does: `GameStateRecorder.OnScienceChanged` (`GameStateRecorder.cs:1149`) sees the change but forwards only `StrategyInput` to the ledger (`:1253`), and `ConvertStrategyExchangeScience` (`GameStateEventConverter.cs:1655`) returns null for `ScienceTransmission`, so there is no named row. The next `KspStatePatcher.PatchScience` (`KspStatePatcher.Science.cs:74`) measures the difference as a leak and `FileStockPoolAdjustment` (`KspStatePatcher.PoolGuards.cs:467`) files one untagged `StockPoolAdjustment`. The pool is right, in both handler orders: `StockPoolReferenceTests.AModsScienceCorrectionInsideTheAward_IsFiledOnce_InEitherHandlerOrder`.
- The gap: that row is fixed and belongs to no recording. When a Re-Fly supersedes the flight that earned the science, or `ScienceModule.ProcessEarning` (`ScienceModule.cs:525`) caps the earning after a rewind, the earning shrinks and the correction does not, so science is lost (a positive correction leaves science behind).
- Not fixed because a right fix ties the correction to its earning row so that both shrink together. It has to hold in both handler orders, for earnings written straight to the ledger and for those waiting in `PendingScienceSubjects`, and for the reconcile that pairs the rows with the pool; that is a ledger design step, not a patch for one mod.
- Confirmed 2026-12-22 on the mod's own source (DMagic1/Orbital-Science, master, `Source/Scenario/DMRecoveryWatcher.cs`): it divides the award by the science gain and calls `AddScience(-(sci - DMScience), ScienceTransmission)`, so both signs happen. Not built.
- To do: decide whether a mod's correction inside stock's award belongs in the earning row's science gain multiplier, then a unit test for supersede and for the cap. Reachable only with the mod, asteroid science and a later Re-Fly or early re-earn.

---

## ~~LOOP-REPLAY-OFFERS-WARP-TO-SPAWN~~: the ghost of a looped mission or supply route could be turned into a second real ship [DONE 2026-12-23, PR #3564, from the owner's request of the same day; ghosts, loops, routes; H23 `_1431`, RSC-4 `_1440` and RSC-1 `_1432` PASS]

- Owner, 2026-12-23: for looped missions and routes, a case that spawns no real vessel at the end of its recordings must not offer to; Set As Target may stay for a player who wants to approach the ghost.
- Tracking Station: Warp to Spawn read only the recording's own end. Once the first run was over and its ship was not in the game any more (lost or removed outside a recorded flight), the button was live on every later replay, and pressing it made a new ship at the recorded end. The automatic spawn pass already refused this; the button skips that gate on purpose.
- Real Spawn Control: it lists only recordings whose end is still ahead, so an ordinary replay never showed. A loop trimmed shorter than its flight did: the row was a replay's, the Warp went to the recording's end. And while copies overlap it measured the distance to the newest copy, not to the first run.
- Fix: one rule, `GhostPlaybackLogic.IsLoopReplay`, asked by the Tracking Station's popup and again at the press, and by the nearby scan behind Real Spawn Control, its notice and Warp to Next Spawn. A live loop unit's member is a replay; a Recordings-tab loop is one after its first run, or when its launch queue moved that run off the recorded dates. While copies overlap each is judged by its own cycle: the Tracking Station's drawn markers carry it with the click (`TrackingStationGhostSelectionInfo.LoopCopyCycle`), and Real Spawn Control lists and measures the first run's ghost while it is out (`GhostPlaybackLogic.ResolveFirstRunGhost`).
- Unchanged: the first run still becomes a real vessel, and before a mission loop's first copy launches its ghosts are ordinary ones and offer it. Set As Target, Focus and Watch stay on every ghost.
- Tests: `LoopReplayNeverSpawnsTests`, `BuildActionContext_LoopedReplay_DisablesMaterialize`, H23's cell `TrackingStationLoopReplayPopup_WarpToSpawnIsGreyed`, lane `RSC-4-loop-replay-not-listed`.

---

## STATION-APPROACH-RUNTIME-DROPPED-BY-REBUILD: a loop rebuild 5 s before a looped dock drops the approach's memory although the approach reads the same [FILED 2026-12-22 from lane LSD-11 `2026-12-22_0045`; low; looped replays; OPEN]

When the rails warp ended, `unit set replaced: kept 0 station approach runtime(s) whose approach is unchanged, dropped 1`, and the approach started again with `stretch None->Final`; the plan lines before and after print the same values (two decimals). The flight before it kept the memory at the same rebuild. Seen effect: the dock line's `maxSeamJump=` restarts at 0; the ship's place did not move (3.26 m before the dock, 0.67 m at it). A station lost earlier in that cycle would also be trusted again. Next: the drop line now names the first value that differs (`LoopStationApproachPlan.FirstDifference`), so the next LSD-11 flight that drops it says which one; then fix that value or its tolerance.

---

## ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED: a dock whose stay an EVA or another departure split never gets its undock recorded, so the flight cannot become a route [FILED 2026-12-22 with ROUTE-SPLIT-STAY-FREE-CARGO; code read, not seen in a game; OPEN; logistics, medium]

- What: `ParsekFlightSplitBrancher` stores a dock's window on the dock's merged recording and completes it at an undock only when that same recording ends there (`RouteProofCapture.TryCompleteLatestRouteConnectionWindow`). After an EVA, a boarding or another ship's undock during the stay, the recording at the undock is a later one with no window.
- Fix direction: at the undock, walk back the same vessel's ancestry to the newest open window whose two part sets the undock now separates, and complete that one with the undock's time and cargo. It helps new recordings only, so the refusal of ROUTE-SPLIT-STAY-FREE-CARGO stays for old ones.
- Owed with it: a flight that docks, sends a kerbal out and in, transfers, undocks, delivers at a second vessel and undocks, then reads the route's two stops in Logistics.

---

## REALCHUTE-SUPPORT: RealChute canopies on replays [OPEN: a recorded flight with a real canopy]

- FLIGHT: `RealChuteLiveRead` has never read a real canopy in a recorded flight; PP-16, PP-17 and `RealChuteGhostVisual` only build ghosts. Left: a craft and a lane on `modded-realchute` (no C#): a two-canopy cone plus a stack chute, drop, deploy, cut, repack; require the per-canopy parachute events in the save and `RealChute canopy deploy:` on the replay. It also gives ABANDONED-STAGE-REALCHUTE-LOADED its owed in-game check.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## REALCHUTE-OPEN-CANOPY-PARITY: an open RealChute canopy on a ghost sits at another place along its lines than on the real part, and the cone.double drogue cluster is mirrored [FILED 2026-12-21 from PP-16-part-parity-realchute-air at 2b95dc5 (PASS; part parity report-only, run 2026-12-21_0057); mods, ghosts, cosmetic, low]

- Seen: every packed RealChute case matches exactly (PP-17: RC.* 4 of 4, converted stock chutes 4 of 4, radial drogue 1 of 1, IoU 1.00). The opened RealChute canopies (pp16) fail every picture: the canopy sits at another distance along the lines and its dome is a little taller or shorter, mostly in the side views (RC.cone.double white main: top views IoU 0.90, side views 0.33; RC.cone semi side 0.44); the cone.double three-canopy drogue cluster shows its canopies mirrored left to right from the top (IoU 0.30). The stack and radial canopies match in shape and colour; the ReStock-canopy stock chutes look the same and fail only the strict per-pixel line (sway and shading, IoU 0.64 to 0.95).
- Not yet known: whether the real part is caught mid-clip (RealChute plays its deploy clip over `deploymentSpeed` seconds and adds `ParachuteNoise` sway), or the ghost's clip end pose or library canopy offset differs. Next step: read both sides' canopy transform (local position along the riser, scale, rotation) at the capture frame from the parity rig, then decide.

---

## REAIM-LANDING-CONTROLLED-CHILD-TURN: a looped direct landing that releases a controlled child (probe, lander) at the target keeps the SOI-edge jump [FILED 2026-12-20 with REAIM-LANDING-DROPPED-STAGE-TURN (owner decision D3: riders only in that change); re-aim, loops, map, medium]

- What happens: a controlled-decoupled child (`ParentAnchorRecordingId` set, `IsDebris` false) is a mission member, not a loop rider, so a child with data at the target after the arrival declines the landing turn (`member-at-target`) and the landing keeps today's jump at the SOI edge.
- Why not built: a child with conics also has a map line and a Tracking Station icon, which the rider turn (flight positioner only) does not reach; a body-fixed-only child would be harmless but was deferred with the rest so the rider change touched riders only (review "For the owner" 3).
- Fix: not designed. Extend the rider rule to members drawn on the unit's clock, and turn their map / Tracking Station surfaces with the same R4b offset, or keep declining.

---

## REAIM-LATER-PIECE-TURN: a later flight piece of the same ship at the target replays unturned against a turned arrival [FILED and BUILT 2026-12-21, W1 step D of the landing build plan (`/mnt/project-files/reaim/W1-landings-build-plan.md`; chain-pieces proposal `W1-chain-pieces-proposal.md` section 4, landings design note section 6); branch `claude/w1-later-piece-17978595395581` (1.0.6); W1 step E2 2026-12-21, branch `claude/w1-e2-landing-pieces-1797866655`: landing use ON, re-fly use off; xUnit `LaterPieceTurnTests`; landing use live-proven by V3L2 `2026-12-22_0006`; re-aim, loops, map, medium]

- What happens: the orbit-arrival turn and the landing turn reach only the transfer member's conics. A ship flown on as later recordings of the same vessel line at the target (version 4 rows: a deorbit, an atmosphere and a surface row; or a ship parked at the target and flown again after a switch back) would replay those pieces' inertial data unturned against the turned arrival, so both turns decline such a unit (`piece-has-conic`, `member-at-target`) and it keeps the SOI-edge jump.
- Built in step D with both uses OFF (the landing use is ON since E2, below):
  - Identification at the unit build, stored data only (`Reaim/OrbitArrivalTurn.Pieces.cs`, `IdentifyLaterPieces`, pure): candidates are the unit's members on the transfer member's vessel line (`IsSameVesselLine`: equal normalized guids; else `VesselLaunchIdentity.RecordingsShareLaunch`; with no guid on either side the same chain; never a bare pid; never an EVA kerbal) with data after the recorded arrival. The use is `Landing` when the line ends Landed or Splashed on the target, else `ParkedRefly`. The whole line is accepted or none of it; the first failing piece and reason are named: `piece-not-later` (starts more than 1 s before the transfer member ends), `piece-unlinked` / `piece-fence:<type>` (not reached forward from the transfer member through sequence links and the vessel's own switch continuation, `MissionLoopUnitBuilder.StepVesselLineForward`: a dock, board, undock or EVA end, or another controlled vessel leaving at the boundary, is a fence; debris is not), `moon`, `leaves-target`, `relative-section`, `piece-coast-hole` (E2 review: a piece holds an unrecorded coast between two in-space sections, which `CoastBridgePlayback` bridges with a conic; a substituted piece does not carry the bridge, and a body-fixed one would draw it unturned while its samples move with the planet, so `HoldsInertialDataAfter` counts it too and the unit keeps today's look; a dropped stage with one is turned like any other inertial rider; no committed fixture has one); for a re-fly also `landing`, `not-in-orbit`, `atmosphere-or-surface`; for a landing `predicted-ground-tail` (playback already turns that tail with the planet). The plan carries the result (`ReaimMissionPlan.LaterPieces`, a `LaterPieceSet`: line, accepted and turned pieces, decline, switch state, digests; not in the window digest). Turned pieces: every piece of a re-fly; the pieces of a landing that hold inertial data at the target (a body-fixed landing piece rides the held clock unchanged). One Verbose `later pieces use= line= accepted= turned= ... switch=` line per build.
  - The two switches: `OrbitArrivalTurn.LandingPieceSwitch` (W1 step E2) and `ParkedReflyPieceSwitch` (owner Q5: wait for a recorded flight), both `const false` at step D; tests flip `LandingPieceSwitchOnForTesting` / `ParkedReflyPieceSwitchOnForTesting`. Switch on: the landing turn skips `piece-has-conic` for the turned pieces (`LandingEligibilityInputs.TurnedLinePieces`); the orbit turn skips the line's pieces in its member scan (`EligibilityInputs.LinePieces`), and a declined line then reads `piece-not-turnable`. A switched-on set whose turn is eligible is substituted (`LaterPieceSet.SwitchOn`, per-piece digests stamped beside the member keys, `MissionLoopUnitBuilder.StampLaterPieceDigests`). Switch off, a unit whose turn failed only on its accepted pieces writes one rate-limited Info line `later-piece switch off: the <use> turn would take N later piece(s) [ids]; today's look`.
  - The per-window turn (`OrbitArrivalTurn.TurnPieceSurface`): target orbit segments (predicted included) and section checkpoints get LAN + psi_N (`ReaimSegmentAssembler.RotateLanForParkRephase`), the terminal orbit LAN is turned by the wrapper; body-fixed data turns by `psi_N - 360 * (W'_N - W_N) / T_rot` (`PieceBodyFixedTurnDeg`): 0 mod 360 for a landing, whose clock waits the turn, so its points and sections are delegated; psi_N for a re-fly (no wait), so flat points, Absolute frames and body-fixed frames on the target take longitude + turn and `srfRelRotation` premultiplied by `AngleAxis(-turn, up)` (`ShiftBodyFixedPoint`; sign pinned against `GhostCoastAttitudePlan.BodyLocalPosition` and the LAN advance through `TrajectoryMath.BoundaryFrame`; the stored velocity is left as recorded). The wrapper `Reaim/ReaimedPieceTrajectory.cs` delegates everything else.
  - Resolver entry (`Reaim/ReaimPlaybackResolver.Pieces.cs`): `ResolvePieceForFrame` / `TryResolvePieceWindowSegments` resolve the transfer member's window first (the same entry every reader shares), then build the piece's turned surface once per (piece, digest mixed with the transfer's, window) in the same cache, caps and failed-build set, one `later piece turned: piece= use= window= psi= bodyFixedTurn=` Info line per build; a set off or not listing the piece, a missed window, or psi 0 hands the recorded piece back.
  - Hooks: `ParsekFlightPlaybackHost.SubstituteLaterPieces` (after the member substitution) and `GhostMapPresence.ResolveEffectiveMapOrbitSegments` (after the member's own resolver miss), both only for a switched-on set.
- Fixtures at step D: no committed landing had a later piece holding a target conic (`duna-direct-landing-recorded` came with E2, below). `eve3-landing-stock` identifies `Landing` with its two body-fixed rows accepted and none turned (the landing switch changes nothing there); the six orbit fixtures have no piece; `interbody-route-recorded` is a re-fly line declined `piece-not-later` (the same-guid ascent row starts before the transfer member), keeping `member-at-target` (switch on: `piece-not-turnable`). The E2 preview is synthetic (`LaterPieceTurnTests.E2Preview_TurnedDeorbitConicMeetsTheFirstBodyFixedSample`: under 1 m turned, over 100 km unturned) plus `eve3-landing-stock` with a conic added to its reentry row: switch off it declines `piece-has-conic` with the would-turn line, switch on it is eligible and substituted.
- E2 (2026-12-21) built:
  - The switch: `OrbitArrivalTurn.LandingPieceSwitch = true` (`ParkedReflyPieceSwitch` stays false); tests force it off with `LandingPieceSwitchOffForTesting`, which wins over the test-only on.
  - The readers: `ReaimedTrajectory.IsReaimWindow` (a transfer window or a turned piece) and `ReaimedTrajectory.UnwrapRecorded` (through any stack of both). `LoopTurnBackBodies.Unwrap` and `GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording` unwrap a piece to its recording (a re-fly piece's turned sections would never match the turn-back bodies' section list; the glow walks the recording's own chain); the `reaim=` flags of the positioner's orbit trace and seam-teleport line read `IsReaimWindow`. `TryPositionLandingTurnSection` stays on the transfer window only: a piece presents its own points and sections and the engine places it on them. The seam handover needs no change: `ReadSeamPairFacts` compares the committed recordings (guid, snapshots), never the wrappers, and a loop-unit member refuses the live handover (`PredecessorIsLoopCopy`), while placement reads the substituted piece every frame.
  - The map: the terminal-orbit synthesis reads a recording's own (unturned) terminal elements, so it is refused for a switched-on piece (`GhostMapPresence.IsSwitchedOnLaterPiece` and the `(idx, traj, loopUnits)` overload of `IsTerminalOrbitSynthesisSafeForLoopMember`, at the flight pending create, the state-vector update, the placed source, the no-segment fallback and the Tracking Station refresh rescue, `turnedLaterPiece`); its segments already came through `ResolveEffectiveMapOrbitSegments` (step D), its points are body-fixed and ride the held clock.
  - Fail closed: `OrbitArrivalTurn.PieceTurnHasRotationPeriod`; a landing set with no finite positive target day is never switched on (`later pieces not switched on: ... reason=rotation-period-unknown`, `SettleLaterPieces`) and the resolver plays such a piece faithful (`later piece not turned: ... reason=rotation-period-unknown`, remembered as a failed build).
  - One vessel line: the landing decision's `LaterLinePieces` reads `IsSameVesselLine` (the old private `SameVesselLine` compared raw guids case-sensitively, and an EVA kerbal or a one-sided guid read differently).
  - The piece link (review of E2): a landing-turn unit leaves `LoopUnit.TransferMemberRecordingId` (the S4 descent-trigger id) unset, so step D's flight substitution and map piece path never ran on one. The unit now carries `LaterPieceTransferRecordingId` / `LaterPieceTransferSegments` (set only for a switched-on set, `MissionLoopUnitBuilder.ResolveLaterPieceTransfer`), read by `SubstituteLaterPieces` and both map piece paths.
  - The polyline anchor (review of E2): `GhostMapPresence.ResolveLandingTurnedMapOrbitSegments` also answers for a switched-on piece on a landing-turned window (the transfer window's decision names the body), so a piece's traced legs anchor on the turned conics the map draws, not its recorded ones (the MAP-REAIM-LANDING-LEG-UNTURNED class for pieces; cell `MapLegAnchor_ATurnedPiece_AnchorsOnItsTurnedConics`).
  - The framed checkpoint (second review of E2): the flight scene draws an on-rails section that holds frames (a coast of 600 s or more, `OrbitalCheckpointDensifier`) from its conic with the loop's planet turn; on a turned piece the conic already carries psi, which IS that turn over the held clock, so the ghost sat at 2 psi. The engine stamps the body a piece's conics are turned on (`GhostPlaybackState.turnedConicBody`, `ReaimedPieceTrajectory.TurnedConicBodyOf`) with the loop turn-back, and `ResolveCheckpointOrbitTurnSeconds` adds nothing there, for the draw and the world-position read alike (cell `ATurnedPiecesCheckpointConic_IsDrawnWhereItWasRecorded_TurnedOnce`).
  - Recorded data, `duna-direct-landing-recorded` (B17L `2026-12-21_2208`): the one committed unit the switch moves. Its deorbit row holds two on-rails Duna conics, so the switch takes it from `piece-has-conic` to ELIGIBLE with that row turned; through the real builder the turned conics meet the recorded samples at both ends in windows of -170 to 170 deg within the recording's own seam (3.3 m), and the unturned ones miss by over 1 km (cell `DunaDirectLanding_DeorbitRowIsTurned_AndItsConicsMeetTheRecordedSamples`). Every other unit reads the same clock digest with the switch off and on (`ReaimLandingCensusTests`, 129 units `b4ad9adfe13b5649`).
  - Recorded data, `moho2-landing-stock` (Moho 2 - PL), as it was before the kept first leg (since 2026-12-23 a loop switched on in 1.0.6 is aimed from its burn, FLYBY-SEAM-CENSUS-MISSES-JUMPS, its arrival still declined as below): the unit stays FAITHFUL, before any landing rule: the transfer member leaves a near-Kerbin solar park of 5 whole revolutions (sma 13037393283 m, e 0.0456, run T 8638544 s), which `IsHeliocentricParkingDeparture` defers (more than `DefaultKeepRevs` 1). Read past that (pure identification at the recorded Moho arrival 199305273.569): use Landing, 4 pieces accepted (fc85fc82 approach, 073f1920 three Moho conics and three checkpoints, f8fbe03c one conic and one checkpoint, bbdc6f08 Landed), 2 turned (073f1920, f8fbe03c). The landing decision then declines `debris-leaves-target` (rider b3f026e6, the transfer stage dropped 2736 s after the SOI entry on a Moho hyperbola that leaves for the Sun; switch off it reads `piece-has-conic`). The geometry holds anyway: in 20 windows (psi -170 to 170 deg) every turned target conic and checkpoint read at the held clock sits within 7e-8 m of where the recorded one sat on Moho, so it meets its neighbouring body-fixed samples exactly as the recording did (16 seam readings per window, 320 in all; 2.21 m, the recording's own seam), and the touchdown row is never turned.
- V3L2's first flight (`2026-12-21_2304`, E2 build) read PARSEK-FAIL(anomaly) on one map `line-blink` that is not the turn's (MAP-LINE-BLINK-POLYLINE-HANDOFF-ONE-FRAME). The turn read as computed in window 0 (ELIGIBLE, the deorbit row turned by psi 55.522); the watch never left the orbit row (FARWATCH-REAIMED-LANDING-NEVER-FOLLOWS, fixed), so that flight did not show the turned conic or the touchdown. In game the line has 4 later pieces, not 3: the save's in-flight copy of the tree commits a one-point surface row at load.
- V3L2's second flight (`2026-12-21_2339`, head 9d2417eaa) showed the whole landing right: no anomaly, both windows turned by the computed angles (55.522 and 113.098 deg), the far watch entered on the orbit row and handed over to the deorbit, reentry and surface rows with no jump of its follow target. It read PARSEK-FAIL(expectation) on one lane pin: `twoBodyGap=0.000m` was required and window 0 solved to 0.001 m. The pin now takes any gap under 1 cm. The third flight (`2026-12-22_0006`, head 9cae8d36e) is green.
- Known and accepted: the Tracking Station's first create of a turned piece applies the recorded conic and the next refresh the turned one (read from the code in review, expected a frame or so, not measured).
- Left: a Moho lane needs a Moho landing that departs from a Kerbin orbit (or the multi-rev solar park rule) and a transfer stage that stays at Moho or is not recorded leaving it.
- Still before the re-fly switch goes on: rotate a re-fly piece's point velocities with its longitude (a state-vector reseed from a shifted point would build a wrong orbit).

---

## REAIM-LANDING-ARRIVAL-TURN: a looped re-aimed direct landing jumps about one SOI radius where it enters the target [FILED 2026-12-19 with the W1 landing plan (step E1; REAIM-SOI-EDGE-ARRIVAL-JUMP left landings out); BUILT 2026-12-20, PR E1 of the W1 landing plan (`/mnt/project-files/reaim/W1-landings-build-plan.md`), stacked on PR C, branch `claude/w1-landing-e1-1797727796` (1.0.6); owner rulings 2026-12-19 (any turn angle, moon passes keep today's look); xUnit `LandingTurnTests`, `ReaimLandingCensusTests`; in-game `LandingTurnInGameTest` (lane M2); not flown; re-aim, loops, medium]

- What happened: a looped direct landing replays its recorded capture from the recorded SOI entry while the re-aimed transfer ends at the target's centre, so the icon and its line jump about one SOI radius at the edge. The orbit-arrival turn (#3315) declined every landing, because turning the arrival conics alone moves them off the body-fixed descent.
- Built: `Reaim/OrbitArrivalTurn.Landing.cs` (`DecideLandingEligibility`, pure; reasons in order `no-transfer-member`, `not-heliocentric`, `solar-park`, `not-landing`, `station`, `drop-mode`, `loop-anchor`, `no-rotation-hold`, `descent-trigger`, `no-room`, `moon-pass`, `leaves-target`, `piece-has-conic`, `relative-section`, `predicted-ground-tail` (REAIM-LANDING-TURN-PREDICTED-TAIL-DOUBLE-TURN), `member-at-target`, then one reason per dropped stage the turn cannot carry (REAIM-LANDING-DROPPED-STAGE-TURN; `debris-in-orbit-at-target` until 2026-12-20)) stamped by `MissionLoopUnitBuilder` on the plan (`ReaimMissionPlan.LandingTurnEligible` / `LandingTurnDecline`, in the window digest), one `landing turn ELIGIBLE` / `not eligible reason=` Info line per build. The resolver solves the shell for such a plan too (`ReaimPlaybackResolver.ShouldSolveLandingTurn`; per-window `landing turn declined: member= window= reason=` Info, `landing turn engaged` Verbose) and turns the target conics by psi_N; `MissionLoopUnitBuilder.BuildWindowTurnSource` gives the unit its `ArrivalTurnSource` (REAIM-LANDING-TURN-SOURCE), answering psi_N from the same cached window entry (0 for a declined, faithful or failed window), so every clock waits psi_N / 360 * T_rot more at the edge and the body-fixed descent lands on its recorded spot. `TransferMemberRecordingId` stays unset (it is the S4 / descent-trigger id). Test seam: `ReaimPlaybackResolver.ArrivalTurnOverrideForTesting`.
- Proof (`LandingTurnTests`, the flight's multi-member shape: transfer member with destination park and deorbit conics plus a body-fixed descent piece and a Landed piece, over duna-direct, eve-orbit (two park lengths), dres-orbit, eeloo-orbit and moho-orbit on its every-second-window cadence; the angle is the headless shell solve): windows 0 to 20, the planet stands within 1e-6 deg of the turned arrival at the touchdown (measured under 1e-10), the turned hold W' in [0, T_rot), the SOI edge gap under 10 cm on every turned window, the map / TS sample, the route clock and the render manifest read the same loop UT, the drawn window's angle equals the clock's; declined windows (Eve 17 of 21, Moho 10 of 21, `vinf-latitude`) read today's clock bit for bit. Also W' at 0 and a nanosecond either side of the wrap, cold / route-first / rebuilt determinism, a failed build giving no turn, and one cell per eligibility reason. Without the source 12 of 27 cells fail; with the source but the clock ignoring it (mutation in `ApplyArrivalTurnToHold`) 9 fail, each naming the planet off the turned arrival by psi. Census: no committed unit is eligible (duna-one `moon-pass`, duna-park `solar-park`, the moon and dock lines `not-landing`), so every committed clock is unchanged (digest pin holds).
- The sign (review follow-up, plan review F4): in the stored element frame (z = the polar axis) a LAN advance of +psi rotates every point of the target conics by +psi about the pole, and a body-fixed sample placed at live UT t sits at inertial longitude `lon + rotationAngle(t)` with `rotationAngle = initialRotation + 360 t / T_rot` (`TrajectoryMath.BoundaryFrame`; stock `CelestialBody.CBUpdate`, decompiled). The recorded arc ends on the recorded descent sample at the recorded descent start t_d; the turned arc ends psi further round, so the sample meets it only where `rotationAngle(t_live) - rotationAngle(t_d) = psi` mod 360, i.e. the clock waits `+psi / 360 * T_rot` (`ApplyArrivalTurnToHold`) for a `+psi` LAN turn (`ReaimPlaybackResolver.AssembleWindowArrival`, the one assembler call `BuildWindowSegments` makes, extracted so a headless cell runs it). Either sign flipped alone misses by `2 r sin(psi)`. Pinned by `LandingTurnTests.DirectLanding_TurnedArrivalConic_MeetsTheDescentAtTheHeldClock`: the resolver caches what `AssembleWindowArrival` returns on the direct path (the member's segments, the window's psi and decline), and on windows 0 to 20 of the six fixture rows the drawn deorbit arc, propagated to the descent start, meets the descent's first body-fixed sample placed at the held clock's UT within 1 m (measured worst 1.3e-5 m, Eeloo; the shape's sample is rewritten to where the recorded arc ends). Mutations: the landing psi negated in `AssembleWindowArrival` reds that cell alone (6 of 36 class cells; every older cell stayed green, the gap the review named); the hold sign flipped in `ApplyArrivalTurnToHold` reds it, the three dock-instant cells below and 9 older cells (18 of 36; the touchdown residual cells already caught that one).
- Route delivery through warp catch-up: `LandingTurnTests.TheRouteDockInstant_ThroughWarpCatchUp_IsTheTurnedTouchdown` (Eve, Dres, Moho) drives `RouteLoopClock.TryComputeSecondsToNextDockInstant` on the turned unit, windows 0 to 20: the instant is the turned clock's touchdown within 5 ms, the planet psi past whole days there, and a turned window's instant differs from today's (no source). Red under the hold-sign mutation.
- In-game: built `LandingTurnInGameTest.Reaim_LandingTurn_DunaWindows_DescentMeetsTheTurnedArc` (SPACECENTER, category `Periodicity`, lane M2 re-pinned `total=16 passed=12 failed=0 skipped=4` with one `landing turn Kerbin->Duna:` token; not flown). It drives the LIVE `BuildWindowSegments` (a private resolver, no test builder) on a synthetic looped Kerbin->Duna direct landing (no committed fixture has an eligible one) over five windows, and checks the deorbit arc turned by +psi, psi east in Duna's live body-fixed frame, `TrajectoryMath.BoundaryFrame` against the live frame, Duna's live spin sense measured over a few game seconds, and the descent sample placed at the held clock within 10 m of the turned arc. Skips only on a non-stock body graph or a game clock that does not advance. Not built: `ReaimWindowDecisionSceneTest` (the plan's FLIGHT / SPACECENTER / TRACKSTATION decision-sameness cell); the headless determinism cell covers the cache, not the scenes.
- Lanes to fly: M2 (the new cell); V3L, authored 2026-12-21 as `V3L-eve3-landing-loop` (turned windows 0 and 1 of `eve3-landing-stock`, the arrival seam census in window 0; it cannot see the touchdown on the spot, said in its header; first flight 2026-12-21_0952 PARSEK-FAIL(anomaly) on tracer artifacts, TRACER-ROTATING-FRAME-FALSE-TELEPORT, fixed; ELIGIBLE `turnedRiders=2`, windows 0 and 1 engaged psi -85.056 / 124.121, both riders turned in both windows, seam census `evaluated=1 outsideSoi=0` confirmed live; second flight 2026-12-21_1058 PARSEK-FAIL(anomaly) on 4 lines of a real map defect, MAP-ICON-STALE-FLIGHT-MESH-POSE, fixed; third and fourth flights red on REAIM-SUBSTITUTED-MEMBER-FLIGHT-GHOST-STALLS, MAP-REAIM-LANDING-LEG-UNTURNED and MAP-LINE-SHORT-CHECKPOINT-STOCKCONIC-FLASH, fixed; fifth flight `2026-12-21_1301` PASS, LIVE-PROVEN); re-read V24W, V10, V11A, V12A, V13A, V3C. Not built: V3LD, because the `duna3-landing-stock` transfer member departs from a heliocentric parking orbit (`ReaimClassifier` refuses it and the unit stays faithful), so no committed duna3 unit carries a landing turn. B17L AUTHORED 2026-12-21 as `B17L-duna-direct-landing` (B17's direct DD1 flight, one parked revolution at Duna, then MechJeb's untargeted landing on the Terrier and a surface commit), LIVE-PROVEN `2026-12-21_1633` on its second flight (the first read INVALID on a NaN horizontal speed: `b17_duna_direct.py` now reads the landing channel); its save is harvested into `duna-direct-landing-recorded` (7 recordings; the park is Absolute points at the end of the `orbit` row); re-flown `2026-12-21_2208` with the entry coast on rails and re-harvested, so the later piece `deorbit` now holds two Duna conics and the unit declines `piece-has-conic` until the E2 switch goes on. The owner offered his Steam career landers (2026-12-21): `Duna 3 - PL` is already `duna3-landing-stock`; `Moho 2 - PL` (a direct Moho landing from Kerbin orbit, no park at Moho) is a second E2 subject, built as the stock copy `moho2-landing-stock` (its later pieces `space` and `approach` hold Moho orbit segments, so today's eligibility declines it on later-piece inertial data).
- Not built: parking-path landings (A3), stations, moon landings, releases.

---

## ~~REAIM-PARKING-APPROACH-GAPS~~: a looped landing after a park around the Sun can show its ship cut off or missing just before it arrives [FILED 2026-12-22 while building REAIM-PARKING-PATH-ARRIVAL-HOLD; FIXED 2026-12-23, proven headless; M2 green; no recorded flight of either shape; re-aim, loops, small]

- Both shapes real, measured through the resolver in windows 0 to 20. A landing on the first pass at `duna-park-recorded`'s speed (no parking revolution at Duna, so no descent trigger): the approach orbits ended 2,860,033 s (33 days) before the descent, with nothing to draw between. A flight faster than the circular estimate (Duna slowed to a 30,500,000 s year): the drawn transfer stopped 32,800 to 41,000 km short of Duna's centre and the ship hopped.
- The old reason for not using the recorded flight time ("makes a degenerate conic from the park end") is false: from the park end it solves in 21 of 21 windows of `duna-park-recorded`, e 0.19 to 0.22 (the recorded leg: 0.19).
- Fix: a parking-path unit with no descent trigger, whose recorded leg is under one solar revolution, tries the recorded flight time first and today's list after it (`ReaimMissionPlan.ParkingKeepsRecordedFlightTime`, `ReaimTofSearch.BuildParkingCandidateTofsRecordedFirst`). The capture shift is then 0 and the approach plays at its recorded times, where the clock already plays the descent. A window the recorded time does not solve keeps the old answer. No clock, hold, launch or landing moves; a loop already running draws right at once.
- A unit with the trigger (`duna-park-recorded` itself and all its lanes) keeps the geometric time the trigger is built on. No committed fixture has either shape, so no lane moves.
- Tests: `ParkingApproachGapTests`, `ReaimLaunchAfterSwitchOnTests` (no committed unit takes the new time).
- Left, never seen: whether a trigger unit gives up its arrival hold is decided once per unit from the build shift, so a window whose own shift falls short of the SOI entry while the build shift does not would start its descent before the held ship is done.
- Live check: `Reaim_ParkingApproach_DunaWindows_RunsUpToTheDescent` (lane M2, pinned `total=18 passed=14`, green `2026-12-23_0822`) resolves five windows of `duna-park-recorded`'s own conics as such a landing on the live planets: each ends at Duna and its approach reaches the descent; without the rule it ends 2,860,033 s early. It gives the resolver the plan flag itself; which loops get the flag (`MissionLoopUnitBuilder`) and the ship on screen are proven headless only.
- Guard lane for the neighbouring shape, which must not change: V25M (`duna-park-recorded` with its descent trigger, on the geometric flight time, watched through the Duna arrival).
- To see the ship itself takes a new recording: a two-burn Duna flight that lands without going round Duna once, looped. `parking path keeps the recorded flight time dest=Duna`, then per window `[parking; recorded tof used]` with `captureShift=0s`, and the ship in view up to the descent.

---

## FLYBY-SEAM-CENSUS-MISSES-JUMPS: looped fly-bys the re-aim does not aim jump at each planet, and the map seam census flags only some of the jumps [FILED 2026-12-19 from the owner's Steam fly-bys looped on a steam-mirror copy; census part DONE 2026-12-22 on branch `claude/seam-census-every-jump-1797913581` (1.0.6), lane OC-2 green `2026-12-22_0936`; a flight with a big burn round the Sun that ends in orbit BUILT 2026-12-23, lane V20M green once, its re-flight and V20T / V20K / OC-2 owed; OPEN for the other W3 shapes; re-aim, map render tracer, medium]

- What happened: on 2026-12-19 the owner's Steam fly-by missions (Moho, Dres, Jool-Tylo) were looped on a steam-mirror copy of his career. These shapes are not aimed by re-aim (Moho and Jool-Tylo pass more than one planet, Dres starts from an orbit around the Sun; weakness W3 in `docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`), so they loop on a fixed timer that ignores launch windows, and the ghost jumps at each sphere-of-influence change: about 20e6 km at Eve, 10e6 km at Moho, 81e6 km at Dres, 130e6 km at Jool, 137e3 km near Tylo and 24e3 km near the Mun. All three flights had no Parsek errors.
- The map seam census (`MapRenderProbe`, the `seam-endpoint` raise) flagged only some of these jumps, and none at Jool in the Jool-Tylo run, so a lane armed on the census would read such a loop as clean.
- Why the census missed them (2026-12-22, from the three flights' logs and the code): (1) most copies followed one copy's orbit, so the drawn conic was never the recorded leg (todo OVERLAP-COPIES-FOLLOW-ONE-ORBIT-ON-MAP); (2) a ghost whose icon was hidden, had no orbit or was on its reveal frame was in no counter, so 17 to 20 ghosts read as `skip...=1`; (3) a raise was keyed on the seam alone, so a later loop of the same ghost was silent; (4) a seam in the vessel's next recording was never looked at; (5) leaving a body for the Sun has no sphere to measure against, and leaving for a planet compared the ghost with a sphere it was already inside, which always reads clean; (6) a seed cut for display read as re-aimed on a mission that is not.
- Census part, done: the ahead-of-time `seam-endpoint` lens accounts for every map ghost by reason, raises once per seam and launch (`cycle=` on the line), looks into the vessel's next recording, and calls a seed re-aimed only on a re-aimed unit. Next to it a crossing census measures each sphere change as it is drawn: both orbits at the recorded instant, each on the clock its own epoch is on, one distance over the smaller sphere, arrivals and departures alike (`MapRender/SeamCrossingTracker.cs`). A ghost's flight is one ordered list of recorded legs, its recording's and then the next recordings'; from its first drawn orbit on, every body change its clock passes in that list is counted exactly once, on a new map vessel and on a kept one alike. It is measured only when it is the only one in the step and both sides were drawn on their own legs (it waits up to 30 drawn frames for the new one); every other change is `unmeasured` with a reason, so `crossings=N jumps=0 unmeasured=0` means N changes were checked and none jumped. A re-aimed loop is counted by the body it is drawn around instead of its clock. A re-aimed launch that still shows the last launch's orbit for a frame or two is not counted from that orbit. Report-only, never an anomaly. Contract: `docs/dev/design-map-ts-render-tracer.md`, Appendix A. Tests: `SeamCrossingTrackerTests`, `SeamEndpointOracleTests`, `OverlapCopySampleClockTests`. Lane: `OC-2-mission-copies-cross-soi-apart`, green on its first flight (`2026-12-22_0936`: three crossings, each on its own copy's clock, all three measured and all three jumps, as this loop is not aimed).
- Left: aim the W3 shapes so the jumps go away (plan step S5, `docs/dev/plans/plan-1-0-6-loops-and-routes-sequence.md`); then the crossing census can gate the lanes that loop them. Evidence is local on the owner's PC only: `logs\analysis\2026-12-19_w1-flyby\report.md` (never upload it). These three missions are the test set for the W3 shapes (W3f, gravity assists, stays out of scope by ruling: Moho by way of another planet and, by this entry, Jool-Tylo; Dres is not under it).
- Plan (2026-12-23): `docs/dev/plans/plan-reaim-two-arc-trips.md`. Fly the recording up to its last big burn round the Sun, turned with the launch planet, and aim only the arc after it. Three committed fixtures have the shape (`duna3-landing-stock`, `moho2-landing-stock`, `kerbin-return-recorded`); all aim in windows 0 to 10 (`ReaimTwoArcTripTests`, `ReaimShapeCensusTests`).
- Built 2026-12-23, plan steps 1 to 3: a looped flight that ends in orbit and burned hard round the Sun flies its first Sun leg as recorded, turned with the planet it left, burns when it burned, and only the arc after the burn is aimed. On for loops switched on in 1.0.6 (no released version writes the key `loopTrueWindowsFromUT`); loops switched on in a released version and supply routes keep today's clock and look (`loop=refused reason=not-asked`). The map, the seam census and the ship needed no code at the burn (`ReaimKeptFirstLegReaderTests`). The Jool return aims in windows 0 to 10 with no gap over 15 m and a burn of 1423 to 1743 m/s (1455 recorded); no other fixture changes. Tests: `ReaimKeptFirstLegTests`.
- Flown: V20M `2026-12-23_1051` PASS (b320cf9271, attempt 1, 274 s). Both launches aimed (psi 133.910 and -82.159, `refusedLaunches=0/11`), Jool's edge 1 m, both burns joined at 0 m, Kerbin's edge 41 and 62 km (0.0005 and 0.0007 of its sphere), 4 crossings of 4 clean, the watched ship within 22.9 m, no `icon-jump` or `line-blink`.
- Found by review and fixed 2026-12-23, after that flight: (1) an F9, revert or rewind to before the switch-on moved the loop's start but not its key, so the loop lost its aim (one ship every 40,363,607 s became 20 copies with jumps); both move now. (2) The aimed launch dropped the recorded attitude, so the 1455 m/s braking burn was drawn nose first with the engines firing. The ship now keeps its recorded attitude against the path through the burn, turned per launch (5.2 to 19.6 degrees) so that the engines push the way the drawn path bends, and coasts the recorded way round before and after it (`KeptFirstLeg.ThrustTurn`, `GhostCoastAttitudePlan`, `docs/dev/design-ghost-attitude-seams.md` 5.5). The coast half held for every looped trip with a turned arrival, for instance before the capture burn of `mun-duna-recorded`; launches turned on the ground or in orbit at the start were right already. Tests: `ReaimKeptFirstLegTests`, `MissionTrueWindowsTests`.
- Flown green 2026-12-23: V20M `_1202` (both launches; `Coast attitude: ... lead=engines-ahead source=as-recorded cos=-0.99`), V20K `_1057`, OC-2 `_1058` (on the forced faithful setting). Left: V20T (`_1212` red on TS-GHOST-MISSING-FROM-ID-TABLE, fixed); the lanes are modelled in `ReaimKeptFirstLegLaneSpecTests` / `SeamCrossingTrackerTests`.
- Built 2026-12-23, step 4, landings: `duna3-landing-stock` is aimed from its burn in launches 0 to 10. Kerbin's edge 0 m (27,000,000 km before), Duna's edge one sphere of Duna, 47,920 km (4,800,000 to 41,400,000 km before), since its arrival may not turn (`arrival=moon-pass` on the loop's line; the same flight without Ike reads 0 m), the landing over the recorded ground, one ship every 2 windows instead of 20 at once, the nose on the push through the burn. Tests: `ReaimKeptFirstLegLandingTests`, `ReaimKeptFirstLegReaderTests`.
- Built 2026-12-23, step 4, long stays: `moho2-landing-stock` waits 5.4 turns round the Sun, flown whole (no loiter cut in the stay), and is aimed in launches 0 to 10, one every 18 windows. Kerbin's edge 0 m (27,100,000 km before), Moho's edge one sphere, 9645 km (238,000 to 10,500,000 km before, `arrival=debris-leaves-target`), the landing over the recorded ground. Its dropped stage's own minute round the Sun after leaving Moho is drawn where it was recorded.
- Flown green: lane V3S (loops `duna3-landing-stock`) `2026-12-23_1710`, both launches. Red twice before. `2026-12-23_1641`: everything held but the measure of Duna's edge (SEAM-CROSSING-UNMEASURED-ON-FADED-APPROACH, fixed). `2026-12-23_1551`: The trip itself held on both launches (Kerbin's edge 8 and 7 m, the burn joined at 0 m); it failed on FAR-WATCH-FROM-THE-PAD-STOPS-FOLLOWING, MAP-APPROACH-AIMED-UNDERGROUND-HIDDEN and TRACER-JUMP-FRAME-TURN-FALSE-TELEPORT, all fixed 2026-12-23.
- Left: moving the `duna-park` shape here (plan section 10, question 2; measured better at Kerbin, the same at Duna); steps 5 to 8.

---

## REAIM-TRANSFER-PLANE-KINK: a looped flight to a tilted planet leaves and arrives steeply up or down, and some arrivals keep the SOI-edge jump because of it [FILED 2026-12-22 from weakness W7 (`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`); BUILT 2026-12-22 (track S step S8, T1 to T5: orbit arrivals, landings and the departure side), not flown; missions, re-aim, map, medium]

- What happens: each window's Sun leg is one conic, whose plane is set by its two ends. Near a half-turn transfer that plane stands steeply, so after both turns about the spin axis an up/down kink is left: at departure up to 66 degrees for Eve, 47 for Moho, 76 for Dres. Arrivals too steep to turn keep today's jump: 17 of Eve's windows 0 to 20 and 8 of Moho's; 7 of Jool's keep it for the tilt rule.
- Plan: `docs/dev/plans/plan-reaim-transfer-plane.md`. Draw two arcs of one conic folded in mid-course, as the recorded flights were flown. Departure, flight time and arrival stay where they are.
- Measured (`BrokenPlaneTransferTests`, windows 0 to 20 of eight fixtures): all those arrivals turn, no departure kink over 1.3 degrees in a folded window, a mid-course corner of at most 12.8; windows with every corner at most 10 degrees go from 40 to 152 of 168, at most 30 from 100 to 168.
- Owner ruling 2026-12-22: such a flight may bend slightly in mid-course where that makes the path smoother (plan section 7, option A).
- Built, the maths: `Reaim/BrokenPlaneTransfer.cs`, the pure solve and the choice of the fold.
- Built, step T1: `ReaimSegmentAssembler.ReplaceHeliocentricLeg` stores a second arc from the fold on (`FoldRefusal`: `fold-too-small` when the coalescer would merge the two, `fold-outside-leg`), and `IsLegSupersededByReaimedConic` hides a recorded burn leg that touching Sun segments span together.
- Built, step T2: `OrbitArrivalTurn.SolveShell` solves one arc, then the folded leg where `ShellInputs.Fold` allows it, and returns the one with the smaller largest corner (`OrbitArrivalTurn.Fold.cs`; the one-arc answer is returned bit for bit with `PlaneReason`). The switch is a policy: `WhereSmaller`, `WhereArrivalWouldJump` or `Never`. Through the product's solve windows 0 to 20 of the eight fixtures fold as the plan's table says, less one duna-one window.
- Built, step T3: `ReaimPlaybackResolver.SolveShellLive` builds both arcs as stock orbits and accepts them only when they meet at the fold and the second ends on the turned SOI entry; else the window is solved again as one arc. One Info line per built window, tag `Reaim`: `transfer plane: member=.. window=.. legs=one|two reason=.. foldUT=.. mid=.. arrive=.. depart=..`. No digest change (no new plan input).
- Built, step T4: `ShippedFoldPolicy = WhereSmaller` for arrivals that stay in orbit, landings with step T5. Of windows 0 to 20: Eve 20 fold, Moho 20, Dres 19, Jool 19, Eeloo 15, Duna none (bit-identical); every arrival turns.
- Found on the way and fixed: the map's stored line window was widened over the recorded coast, so the first arc would have been drawn past the fold (`GhostMapPresence.ExpandStoredBoundsAcrossEquivalentSegments`).
- Built, step T5: `OrbitDepartureTurn.SolveJoint` turns both ends of a folded leg in one solve (first arc from the turned SOI exit, second to the turned SOI entry), and landings fold (`ShippedLandingFoldPolicy = WhereSmaller`; their wait, stages and later pieces follow the drawn turn). A fold that fails keeps the departure turn on one arc with the reason on the `transfer plane:` line; a mission that turns at one end only keeps that end's own answer bit for bit.
- Measured with both (`JointTransferResolverTests`, the real resolver, windows 0 to 20 of the seven missions that may turn at both ends): 147 of 147 windows have no jump at either edge (131 with the departure turn alone), 133 no bend over 10 degrees (47), none over 24.2 (153.8), and no window's largest bend is over either feature's alone.
- Left: an Eve flight that passes the Mun on its way out (eve-orbit) cannot turn its departure, and with the fold the angle across its departure jump is larger in 10 of 21 windows (window 0: 108 to 137 degrees), while 17 arrival jumps go.
- First flights 2026-12-22 (build 54fc48a730, the fold without the departure turn): every fold value inside its window; V11A, V8, V13A, V10 and V12A red on two script or instrument faults, M2 green. The lanes named the stored recording id, which a load replaces (they take any id now, and `ThePinnedIds_AreStillThereAfterTheLoad` holds every id a lane names to the loaded save). The arrival census read the first arc's end for one frame after the fold (`MapRenderProbe.WaitsForSeedOrbit` waits that frame out); the ship was drawn right.
- Added with it: the fold itself is measured in the game (`seam-join`, `SeamCrossingTracker.MeasureJoin`), so a second arc that starts elsewhere reads `verdict=gap`. And a review find: a line that ends in a split predicted descent stopped at the split (`ReaimPlaybackResolver.IsBuiltOrbitChange` took two pieces of one orbit for a fold); fixed, tested with one arc and two.
- Flown with both ends turned 2026-12-22 (build 1ca784aa75): V11A, V12A, V8 and V2 PASS; V10 and V13A red on a pin each, fixed (see REAIM-SOI-EDGE-DEPARTURE-JUMP); V10's fold as built, foldUT 34488179.7, mid and arrive 4.07, depart 0.04, the two arcs 0 m apart.
- V3L (519 s) and V3L2 (595 s) PASS on the same build; both flown again for the arrival crossing (REAIM-ARRIVAL-WAIT-READS-AS-JUMP).
- Re-flights owed: V10, V13A, V3L, V3L2. The lanes require the new lines with coarse numbers from the headless build (`ReaimResolverStockOrbitTests` and `DepartureTurnLaneSyncTests` match every pin against the code's own line); pin them exactly from the first green runs.
- Open: the flights.

---

## ~~REAIM-LAUNCH-BEFORE-LOOP-ANCHOR~~: the first looped launch of a re-aimed mission can stand before the time the loop was switched on [FILED 2026-12-23 from the review of REAIM-MOON-LAUNCH; FIXED 2026-12-23 for loops switched on in 1.0.6; owner ruling 2026-12-23: "Nothing until the next launch"; lane LH-3 green; missions, re-aim]

- Real, and common: on 25 of the 26 re-aimed units the committed fixtures build (all but `minmus-duna-recorded`) some switch-on times gave a first launch in the past. Worst per unit: 31,533 s (Moho) to 113,254 s (Eve) on ordinary flights, 279,190 s from Minmus orbit, and 13,814,385 s (160 days) on `duna-park-recorded`, whose launch stands a whole solar park before its departure.
- Cause: `ReaimWindowPlanner.Plan` floored the departure at the anchor, not the launch, which is one recorded climb and parking orbit earlier.
- Fix: a loop switched on in 1.0.6 (`loopTrueWindowsFromUT == loopAnchorUT`; no released version writes the key) floors the departure at the anchor (or the end of the flight's own first play, when that is later: after a rewind) plus the recorded lead (loiter cuts out) plus 1.5 launch-planet days: half a day for the pad snap, one for an early turned launch (`ReaimWindowPlanner.DepartureNotBeforeUT`). A flight from a moon floors its real launch, the moon shift included (`MoonLaunchTiming.Plan`, `launchNotBeforeUT`), and a first window that only its turn moves too early gives way as before. Cost: a loop switched on less than 9 h (Kerbin) before a launch that would still have made it waits for the next window.
- Which loops move: none saved by a released build (a loop switched on by a 1.0.6 development build since REAIM-PAD-ALIGNED-WINDOWS-DRIFT carries the key and drops a first copy that stood before its anchor). A saved loop whose first launch stood before its anchor has had that copy in flight or past since it was switched on; moving its anchor a window later would only make that ghost vanish, and every later launch is the same either way. Supply routes never move: their backing mission does not carry the key.
- Tests: `ReaimLaunchAfterSwitchOnTests` (33 switch-on times per unit: never before the switch-on, never a window later than needed; and at each fixture's own save time no first launch moves, so no committed lane's numbers move).
- Lane: `LH-3-reaim-switched-on-after-launch`, authored 2026-12-23, green on its first flight `2026-12-23_0825`. LH-1's drive with a `TimeJump` to 5,005 s after the launch LH-1 watches, ahead of `MissionConfig loop=true`: `phaseAnchor=5356612184` and `relaunchUt=5356611390` (the next window; the old rule gives 5336966486 and 5376242916), nothing live at the switch-on, the ship on the pad at that launch. `LaunchAfterSwitchOnLaneSpecTests` recomputes every number and shows the old timing failing the lane.

---

## RENDERCOMPOSE-DESCENT-ON-EVEN-STEPS: the render manifest check computes a descent trigger from the even step, so a moon launch with a timed landing would read red [FILED 2026-12-23; harness, small]

- `harness/lib/rendercompose.py` (the descent trigger function, `entry_ut = phase_anchor_ut + n * cadence + entry_offset`) does not know the per-window launch of `LoopUnit.PhaseAnchorForCycle`. A moon launch with a landing at the target is refused today, so no lane can hit it.
- Fix: print the window's own launch in the manifest and read it, in the PR that turns landings on for moon launches.

---

## REAIM-MOON-LAUNCH: a looped mission from the Mun or Minmus to another planet is not aimed, or is aimed with its start out of place [FILED 2026-12-22 from weakness W3a (`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`), step S5 of track S; BUILT 2026-12-22 for flights that start in orbit round the Mun or Minmus and from the Mun's ground, 2026-12-23 from Minmus's ground (on, turned with the ground since the same day; loop lane V49G green 2026-12-23); loop lanes V49M / V49K / V50M green 2026-12-23; no jump at Kerbin's edge from the Mun and from Minmus orbit BUILT 2026-12-23 and flown clean the same day; missions, re-aim, medium]

- Owner ruling 2026-12-22: a looped ship from Minmus leaves "when Minmus is back in place" (up to 25 days off the best day, one launch per window).
- Built 2026-12-22 (`Reaim/MoonLaunchTiming.cs`, `MissionLoopUnitBuilder.MoonLaunch.cs`): the flight is read as moon, planet, Sun, target, and window k launches at the whole moon orbit nearest the window (an offset on the even step that the resolver, the span clock, the digest and the Missions countdown share). Measured on the three recorded flights over windows 0 to 20: the moon is in place at every exit, the launch is at most 24.0 / 24.8 (Minmus) and 3.1 (Mun) days off the best day, Duna is met in every window. Every other fixture's unit is bit-identical.
- First flights 2026-12-22 (V49M `2026-12-22_2056`, V49K `_2059`, V50M `_2103`, all PARSEK-FAIL): the game never read a moon launch. V49K logged `reason=starts at a moon of a moon`; V49M and V50M logged only the classifier's `target 'Sun' is not a direct child of the common ancestor 'Kerbin'`. Cause: stock's `CelestialBody.referenceBody` returns the body itself when it has no OrbitDriver (1.12.5 IL), so the live Sun named itself as its parent, while every headless body table answers null there. Fixed where the live game is read: `FlightGlobalsBodyInfo.ReferenceBodyName` answers null for the root (`ParentNameOrNull`), as its contract says. With the root answering its own name, headless too, only the three moon-launch fixtures' loops change (to their old unaimed clocks); the other 129 loops read the same bits. The shared stock tables of the tests now answer every value the live reader answers; the orbital speeds they lacked move 19 committed loops that wait for a moon in `ReaimLandingCensusTests` (`mun-orbit-recorded` repeats every 280,142.5 s, as its lane has always flown, not every 15,149,246 s). Tests only, no product change.
- Review 2026-12-22: the descent trigger (a piece timed to the target's day) counted from the even step, so on a moon launch it opened up to the window's offset early or late (measured: Minmus window 1, 254,108 s; Mun window 1, 90,084 s). All 13 call sites now pass the window's own launch (`LoopUnit.PhaseAnchorForCycle`).
- Keeps today's look, with one `keeps today's look: reason=` line in the log per build: a mission behind a supply route, a launch from Minmus's ground without one whole recorded revolution round it, with a drop out of warp inside every one that could be repeated, or with something left on the ground after it, a station visit, any part in air or at the ground after the moon exit (a landing at the target), a flight that starts later than another one of the mission, another moon on the way.
- From Minmus's ground, the first design (plan step 5, section 12), since the same day only the fallback for a launch or a loop that cannot turn with the ground (the "turned" entry below): each launch is on a whole Minmus day, so the pad and the climb are where they were flown, and the ghost then circles in its own recorded parking orbit, whole revolutions more, until Minmus is back in place (`MoonLaunchTiming.WindowAt`, the one function every clock reads). Measured on synthetic flights over windows 0 to 20: 2 to 13 extra revolutions, no jump over 0.3 m in or around the wait, Minmus within 0.18 of its SOI radii of its place at the exit. The burn after the wait is turned back by the wait (`LoopUnit.LaunchCutForCycle`), or it would be drawn up to half a turn round Minmus from its orbit. Every other fixture's unit is bit-identical.
- Found by review and fixed 2026-12-23: samples recorded inside the repeated revolution (a drop out of warp) were drawn up to 168 degrees off the orbit on the extra laps, because the turn-back goes by the recorded instant. Only a revolution flown on rails all the way is repeated now (`FindParkingRevolution`, `HasSampledPartIn`); another orbit piece's last one is taken, else the flight keeps today's look. The same turn was on orbit pieces that also store samples (long coasts); round the launch moon they stand still in space now (`LaunchCutClock.InertialConicBody`).
- Closed 2026-12-23, not built (plan step 6): waiting round Kerbin for the best day. On `minmus-kpark-duna-recorded` the bend at Kerbin's edge stays 107 degrees on average with or without it, Duna is met either way, and it would cost up to 32 more revolutions round Kerbin before each departure.
- Live-proven 2026-12-23 (V49M `_0049`, V49K `_0052`, V50M `_0054`, build 5c086b039a). Left: a green flight of the loop lane V49G (plan section 11); landings at the target, and supply routes (plan section 10: `RouteLoopClock` and `RouteOrchestrator.ReconcileCursorClock` need the per-window launch).
- From Minmus's ground, checked on the recorded flight 2026-12-23 (B49G `2026-12-23_0726`, fixture `minmus-ground-duna-recorded`; `MoonGroundLoopFixtureTests`, windows 0 to 10). Found: its parking orbit takes 4,587 s, not the 3,072 s of the synthetic flight, so rounding the wait to whole revolutions left Minmus up to 0.275 of its SOI radii (618 km) out of place, over the 0.18 the plan allows. Fixed: when the last whole Minmus day misses by more than 0.18, the launch goes up to three days earlier and waits longer (`MoonLaunchTiming.PadLaunchShiftSeconds`). Now 0.017 to 0.176, 2 to 26 extra revolutions, Duna met at 0 m, the ground and the climb where they were flown. The switch is deleted; every other fixture's unit is bit-identical. Left then: Kerbin's edge stepped one sphere radius (84,160 km) in every window; gone with the next line.
- From Minmus's ground, turned, built 2026-12-23 (plan section 14; owner rulings 2026-12-22 "No jump" and "When Minmus is back in place"): the launch is when the ground and Minmus's place round Kerbin have turned by the same angle since the recording, every 41,974 s (14.03 degrees apart), the one nearest what the window wants (`MoonLaunchTurns.OnStep`). What was flown round Minmus turns about its pole, as its ground does, so the climb is over its pad by the clock alone; what was flown round Kerbin turns with Minmus and swings onto the point the ship leaves Minmus at (`LaunchTurnAxis.Turn`). `minmus-ground-duna-recorded`, windows 0 to 20: no wait (it was 1 to 26 extra revolutions), the climb 0.00 m from its ground, Minmus's edge within 0.0091 of its sphere (it was up to 0.177), Kerbin's edge under 1 m (it was 84,160 km), bends of at most 9.0 degrees at Minmus's edge and 8.8 at Kerbin's, Duna met at 0 m, at most 24.0 days off the best day. The wait stays as the fallback for a window or a unit that cannot turn; the recorded flight needs it in no window.
- V49G `2026-12-23_0924` (first flight, build 0cc6514495, DLL sha256 prefix c0cb568500dcba0a, attempt 1, 403 s): PARSEK-FAIL on `follow body=Duna` and `Orbit-turned re-aim ghost placed`, neither written, because the watches started in the wait and before the capture burn took ghost #1, the climb, already over (WATCH-PICKS-ENDED-LOOP-ROW). What it did show of the waiting design: Minmus's edge at 0.158 and 0.136, Kerbin's at 1.00 of a sphere on both launches, as computed. Lane re-derived for the turned launches.
- V49G GREEN `2026-12-23_1207` (a30cd268fa, 314 s, attempt 1): both launches turned (`psiD=56.248` and `112.495`), Minmus's edge at 0.0047 and 0.0012 of its sphere, Kerbin's at 0.0002 twice, Duna's at 0.0008, five crossings of five clean; the watch of the burn within 2.1 m.
- V49G `2026-12-23_1045` (b320cf9271, DLL sha256 prefix 252305afff4c2254, attempt 1, 311 s, no retry by policy): INVALID, and all it reached was right. `moon turn ELIGIBLE ... turn=56.248deg`; Minmus's edge clean at 0.0047 of its sphere (10,471 m), Kerbin's at 0.0002, Duna's at 0.0008; the watch on the ground good, the one over the burn on row #2 within 2.1 m. The third watch, before the capture burn at Duna, handed back at once (`reason=GhostNearShip`: the save's own ship orbits Duna near the ghost there), so its stop was refused and launch 1 was not reached. The watch is removed from the lane (V49M flies the capture burn on a turned arrival). Owed: a green flight.
- From the Mun, built 2026-12-23 (plan step 7, section 13; owner ruling 2026-12-22 "No jump"): each window launches when the Mun stands where the climb and the escape, turned with it, point the ship at the window's Sun leg (`Reaim/MoonLaunchTurns.cs`; the launch time and the turn are settled together from the same window build that is drawn). `mun-duna-recorded`, windows 0 to 20: the gap at Kerbin's edge goes from 84,160 km to under 1 m, the bend from 110 degrees on average to 0.9, the ship leaves the Mun where the Mun is, at most 2.9 days off the best day. A window that cannot turn keeps its whole Mun orbit, bit-identical, with the reason logged.
- From Minmus orbit, built 2026-12-23 (plan section 13; owner rulings 2026-12-22 "No jump" and "When Minmus is back in place"): the same, but the turn goes about Minmus's own orbit axis, which is tilted 6 degrees (the Mun's turn would leave Minmus up to 9,000 km behind). `minmus-duna-recorded` and `minmus-kpark-duna-recorded`, windows 0 to 20: the gap at Kerbin's edge goes from 84,160 km to under 1 m, the bend from 108 degrees on average to 2.7 (4.8 at most), the ship leaves Minmus where Minmus is (4 m, as recorded), at most 24.4 days off the best day. Points recorded over the ground take the tilt through one type (`Ghost/BodyFixedTurn.cs`, handed out by `LoopTurnBack`), which every scene reads. A flight that touches the ground or air of Minmus or Kerbin before the exit (`touches-ground-a-tilted-turn-would-move`) keeps whole orbits, bit-identical, with the reason logged (from Minmus's own ground: two lines up).
- Before the fix, straight from the moon (from the pad or from orbit, also with a burn at a low Kerbin periapsis): the classifier refuses the flight (`target 'Sun' is not a direct child of the common ancestor 'Kerbin' (deep/multi-hop, deferred)`), so a copy starts every 14 days, up to 20 at once, and each flies to where Duna was (719 to 864 of Duna's SOI radii off).
- Before the fix, with a Kerbin parking orbit on the way: the commit cuts the flight at the braking burn, the second row starts at Kerbin, and the loop is aimed as a Kerbin launch. It meets Duna, but the launch is snapped to Kerbin's day: the ghost leaves Minmus up to 41 of its SOI radii from where Minmus is (Mun: 9.8), and the pad has turned up to 168 degrees. No line says so.
- Fix: design and build steps in `docs/dev/plans/plan-reaim-moon-launch.md`. In short: classify in the frame of the two planets, give each window its own launch time (whole moon orbits), wait whole revolutions round Minmus for its pad and round Kerbin for the window. Step 1 is DONE 2026-12-22: the lanes B49, B49K and B50 (mission `b49_moon_kerbin_planet`) flew green and their saves are the fixtures `minmus-duna-recorded`, `minmus-kpark-duna-recorded` and `mun-duna-recorded`; their loop lanes are V49M, V49K and V50M.
- Also found (W3g): a looped aerocapture is aimed and keeps its ground, but neither turn took it (`landing`, then `not-landing`). Fixed 2026-12-23, see REAIM-AEROCAPTURE-ARRIVAL-JUMP.
- Tests: `MoonLaunchTiltReadTests` (every reader of a tilted turn beside an independent sum), `AxisTurnTests` (the rotation itself), `ReaimMoonTurnTests` (the turned launches: the joins at the moon, Kerbin and Duna, every clock reader, the burns, the pad on the Mun, the declined units and windows bit for bit), `ReaimMoonLaunchLoopTests` (the recorded flights, windows 0 to 20, and the planner's rules), `MoonGroundLoopFixtureTests` (the recorded flight from Minmus's ground, windows 0 to 20, turned and with the turn off), `ReaimMoonLaunchTests` (synthetic flights, `Generators/MoonLaunchFixture`: timed or declined with its reason, the root body as the game names it, the descent trigger per window, the planner table, the W3g answers, the wait round Minmus window by window in every clock reader), `LoneMoonHoldInGameTest` (the same reading against the live bodies), `ReaimLandingCensusTests` (every fixture's unit), `MoonLaunchLaneSpecTests` (the lanes' stops and log patterns).
- Flown on the turned launches 2026-12-23: V50M `_0630`, V49M `_0640`, V49K `_0643`, each PARSEK-FAIL on one thing only: Kerbin's edge read `unmeasured`, because the lanes stopped 20,600 s apart around it and the census measures a re-aimed crossing within 600 s. No jump was read and none was ruled out; the stops were moved. The three on 9ae535b76f: V50M `2026-12-23_0806` and V49K `_0813` PASS, V49M `_0810` red on the capture-burn line alone (REAIM-MAP-LEG-TURN-LEFTOVERS) and PASS `_0827`; all fifteen crossings clean, Kerbin's edge at 8.3 to 24.3 km on both launches (it was 84,160 km).

---

## REAIM-SOI-EDGE-DEPARTURE-JUMP: a looped re-aimed interplanetary ghost jumps about one SOI radius where it leaves the launch planet, and its escape points the wrong way [FILED 2026-12-22 from weakness W1 (`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`), the launch side of REAIM-SOI-EDGE-ARRIVAL-JUMP; BUILT and switched on 2026-12-22 (track S step S3, steps P1 to P5; 1.0.6), proving lanes green 2026-12-23; missions, re-aim, map, medium]

- What happened: each window's Sun leg started at the launch planet's centre while the escape replayed as recorded, so the icon and its line jumped 84,000 km at Kerbin's SOI edge and the escape left 2 to 179 degrees off the new leg.
- Plan: `docs/dev/plans/plan-reaim-departure-restitch.md`. Turn the launch-side orbits about the pole by the window's angle, start the Sun leg at the turned exit point, launch up to one day earlier and wait that time out just inside the SOI edge. The arrival at the other planet, docks and their deliveries do not move; a turned landing can come a few minutes earlier (Eve 3: 141 and 196 s in its first two windows).
- Measured (`OrbitDepartureTurnFixtureTests`, windows 0 to 20 of eight fixtures): 167 of 168 windows close the jump; Duna's bend goes from up to 179 degrees to under 1 (duna-direct); Eve, Moho and Dres keep a bend up or down with one arc (up to 66, 47 and 76 degrees), which the mid-course bend of REAIM-TRANSFER-PLANE-KINK takes away where the arrival turns too; it also closes the 168th, Dres window 18.
- Owner ruling 2026-12-22 (card, 18:03Z, "No jump, short wait at the edge", plan section 5 option A): every window turns, whatever bend is left; the ship lifts off up to a Kerbin day (6 h) early and waits at the edge.
- The window's solve (step P5, `ReaimPlaybackResolver.Departure.cs`, switch `OrbitDepartureTurn.DepartureTurnSwitch` ON): the window's own centre and arrival solves run first and log as before; then one solve turns both ends and replaces the leg, the launch-planet orbits of every member with a Sun leg turn (`ReaimSegmentAssembler.ReplaceHeliocentricLeg`), and `departure turn engaged member= window= psiD= left= advance=` prints once a window. A window that declines keeps today's segments and clock bit for bit, with one `departure turn declined: ... reason=` line. The early second ghost's map vessel, orbit and line use their own window. The Space Center needs no window's orbits (it draws recorded ground positions, which the planet carries by the turn); a loop so tight that the last ship still flies at the early launch now draws the new launch from the pad there too (`ParsekKSC.UpdateEarlyLaunchCopyKsc`).
- Found by the control flight `2026-12-22_1951` and fixed 2026-12-22: the ship left its planet at the START of its wait, not at the departure. The clock stood on the exit instant, which reads as the Sun leg, so the ship stood still while the planet moved 0.4 to 3 spheres away and came back. A turned window now waits 60 s before the exit, on the planet's leg (`GhostPlaybackLogic.LaunchHoldPhasePos`); `DepartureHoldSeamTests` measures the wait and the crossing on seven flights with the lanes' own instrument, with the turn on and off. A window that does not turn waits there too since 2026-12-23 (REAIM-UNTURNED-WAIT-LEAVES-PLANET).
- Found by review and fixed 2026-12-22: with the wait always 60 s before the exit, a burn in those last 60 s was drawn after the early launch was repaid, on a planet that had turned on, off the turned orbit. The wait now stands 60 s before the exit or 1 s after the last data drawn over the ground, whichever is later (`OrbitDepartureTurn.LaunchHoldUT`, one value on the plan for every clock, in the window digest); a flight with under 1 s of coast left declines, `no-coast-before-exit`. Every committed flight keeps its 60 s. Tests: `DepartureHoldSeamTests.ABurnInTheLastMinute_IsFlownBeforeTheWait_OnTheTurnedPath`, `OrbitDepartureTurnEligibilityTests.DataInTheLastMinute_MovesTheWaitAfterIt_OrDeclines`. A wait under 30 s from the exit may blink on the map above about 60x warp.
- The loops whose launch waits but whose departure cannot turn: REAIM-UNTURNED-WAIT-LEAVES-PLANET, built 2026-12-23.
- Tests of P5: `DepartureTurnResolverTests` (stock orbits through the real resolver: windows 0 to 20 of eight fixtures, declined windows bit-identical, the early copy's own window), `DepartureTurnClockTests` with the solved turn (20 units, every clock reader), `DepartureTurnLaneSyncTests` (the lanes' warp targets and patterns against the units' numbers and the code's formatters), in-game cell `OrbitDepartureTurnInGameTest` (lane M2).
- In the tree: `Reaim/OrbitDepartureTurn.cs`, the pure solve and the launch-advance formula (`ComputePerLoopLaunchAdvanceSeconds` calls it for a window with a turn); `OrbitDepartureTurn.Eligibility.cs` (step P2), which missions may turn, stamped on each re-aimed unit with one log line. 20 of the 23 committed re-aimed units are eligible; the solar-park Duna mission and the two Eve ones that pass the Mun on the way out keep today's look.
- Found on the way: `ReaimPlaybackResolver.TryResolveWindowEntry` picked the window without the launch advance. Fixed by step P1, REAIM-WINDOW-PICK-IGNORES-EARLY-LAUNCH.
- The clock (step P3): `GhostPlaybackLogic.ArrivalTurnSource` answers a window's launch turn beside its arrival turn, and `ComputePerLoopLaunchAdvanceSeconds` is the one place that spends it, so flight, map, Tracking Station, Space Center, watch, Missions countdown, render manifest and the route's deliveries launch and dock alike (`DepartureTurnClockTests`). A pad-snapped unit gets the launch hold with an untouched advance of exactly 0; the early-launch branch of `ComputeSpanLoopFrame` runs for the next window's advance alone; window 0 keeps today's departure when under a launch-planet day lies before it (`no-room-before-first`). With the switch off no committed unit's clock moves, and with it on and no window turned every reading is bit-identical too.
- The launch pieces (step P4): the ship's earlier recordings, dropped stages and probes with orbits at the launch planet turn with the window (`OrbitDepartureTurn.IdentifyLaunchPieces`, the later pieces' substitution reused), and a launch burn's map line is anchored to the turned orbits. Same switch. On all 20 eligible units, windows 0 to 20 with a made-up turn, every turned orbit meets the recorded samples as the recording does (`ReaimLaunchPieceTests`, worst change 2 mm). A mission that never touches the launch planet's air or ground declines, `launch-orbit-only`. Two faults found on the way are fixed live: REAIM-LOOP-CLIMB-NOT-IN-WINDOW and REAIM-CUT-PARKING-BURN-OFF-ORBIT.
- Flown 2026-12-22 on build 1ca784aa75 (turn and fold together): V11A (301 s), V12A (196 s), V8 (53 s) and V2 (373 s) PASS. V10 `_2200` red on one required token, a suppressed line-blink that no longer happens: crossing clean, 291 m, ratio 0.0000; the token is dropped. V13A red: its `advance=150[01]` pin could not match, the game's unit gives 1499.3 (the test world's Kerbin year was rounded, 1.4 s on the loop anchor); the pin and the test are fixed.
- V3L (519 s, a clean Kerbin to Sun crossing at 1x) and V3L2 (595 s) PASS on the same build; both are owed again for the other edge, REAIM-ARRIVAL-WAIT-READS-AS-JUMP.
- Owed, flights (step P6): V10 and V13A again; V3R (the engaged line), M2 (18 cells). Control: V10's spec on a build before P5 must read `verdict=jump` with a ratio of about 1.
- Left: the bend on missions whose arrival does not turn; the ghost's speed change at the edge; ROUTE-COUNTDOWN-IGNORES-EARLY-LAUNCH, now live for every turned route.

---

## ~~REAIM-UNTURNED-WAIT-LEAVES-PLANET~~: a looped trip that launches early but cannot turn its departure jumps off its planet hours before it leaves [FILED 2026-12-22 from REAIM-SOI-EDGE-DEPARTURE-JUMP; BUILT 2026-12-23 in one commit of its own on branch `claude/s3-unturned-wait-1797984900`, 1.0.6; owner ruling 2026-12-23: "Wait beside Kerbin, jump once"; missions, re-aim, map, low]

- What you saw: on a looped flight that passes the Mun on its way out (eve-orbit, eve-gilly) or parks around the Sun first (duna-park), a run that lifts off early to line up with the pad waits out the spare time, up to a Kerbin day, at the edge of Kerbin's space. The ghost jumped off the planet when that wait STARTED, stood still in space while Kerbin moved on, and carried on when the window opened.
- Why: such a unit declines the departure turn (`launch-moon`, `solar-park`, or any other reason of `OrbitDepartureTurn.DecideEligibility`), and an unturned window's wait stood on the exit instant itself, which reads as the Sun leg.
- Measured (`DepartureHoldSeamTests.AShipThatMayNotTurn_WaitsWithThePlanet_AndJumpsOnceAtTheDeparture`, the three committed units it hits, windows 0 to 7, waits 208 to 20,585 s). Before: Eve jumped 0.6 to 2.8 spheres of influence when the wait began, to the place Kerbin's CENTRE reaches at the departure, so Kerbin drove over the ship; duna-park jumped 0.9 to 4.2 and stood up to 3.3 spheres off. After: 0.999 to 1.000 spheres from Kerbin through the whole wait, then one jump at the departure: 1.0 sphere for Eve in every window (smaller than before in 5 of 8), up to 2.0 for duna-park (smaller in all 8).
- Fix: one wait for every window of a unit, turned or not. `MissionLoopUnitBuilder.StampDepartureTurn` asks `OrbitDepartureTurn.LaunchHoldUT` for every unit that launches early, and `EngageDepartureTurnClock` hands the answer to every clock as the loop unit's one repay instant (`LoopUnit.RecordedSoiExitUT`, now the wait and no longer the exit; the exit is the plan's). `GhostPlaybackLogic.LaunchHoldPhasePos` no longer asks which window it is. Where the last minute has no orbit to wait on, the unit waits on the exit as before. The builder's one `departure turn` line ends `, waits 60.0s before the exit`, or `, waits on the exit reason=no-coast-before-exit at=`.
- Who sees it: every existing loop and supply route ghost of such a flight, on load, with nothing saved. Launch times, arrivals, docks and deliveries do not move. A window that declines its turn on a mission that may turn waits there too.
- Not concerned, bit for bit: a unit that launches at its nominal start, a turned window, the landing digests of `ReaimLandingCensusTests` (`DepartureTurnClockTests.SwitchedOnWithNoTurn_EveryCommittedUnit_IsBitIdentical_ButWhereItWaits`: 137 units, only the 13 that launch early move, only inside their wait).
- Owed: V8. It must print `seam-crossing ... cycle=u0 from=Kerbin to=Sun verdict=jump ratio=1.00.. ... soiBody=Kerbin` on its step from 26616820 to 26617030; before, the change fell inside the step from the Mun and read `verdict=unmeasured`.
- Open for the owner: keep it (recommended), or drop the commit and have those few flights leave at the start of their wait as in 1.0.5.
- Seen on the way, for the Logistics thread: `RouteLoopClock.DescribeHoldArgs` prints the wait as `soiExitAtUT=`; the name is now loose, the value right.

---

## ~~SUN-ESCAPE-RUNS-TO-THE-HORIZON~~: a ship left on a path out of the Sun's system gets a predicted path 50 years long and ends as in orbit [FILED 2026-12-22 by code read; FIXED 2026-12-23, H9 green; recording, scene exit, low]

- `BallisticExtrapolator.ClassifyFinalConicCandidate` ends an open path around a body with no parent on the spot, as SubOrbital (`Terminal reason=final-escape`, owner ruling Q8). It asks for an EMPTY `ParentBodyName`.
- The live bodies never had one: `IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies` stored `body.referenceBody.name`, and stock's `CelestialBody.referenceBody` returns the body itself when it has no orbit driver (read in the IL of KSP 1.12.5), so the Sun's parent was "Sun" and the path ran to the 50-year horizon, ending Orbiting (`Terminal reason=horizon-cap: body=Sun`).
- Fix: `IncompleteBallisticSceneExitFinalizer.ResolveParentBodyName` answers null for a body that is its own reference body. Recordings already stored keep their ending.
- Test: `FinalConicEndingTests.OpenConicAroundTheLiveSun_EndsAtOnceToo`, on a Sun whose `referenceBody` is itself as in stock, through the builder's own rule (red before: parent "Sun").
- Live check: `SunEscape_OnTheLiveBodies_EndsAtOnceNotAtTheHorizon` (lane H9, pinned `total=12`, green `2026-12-23_0824`) builds the scene exit's own body table from the live bodies and sends a ship out of the planets' plane at 1.5 times escape speed: `SunEscapeLive: noParent=[Sun] terminal=SubOrbital body=Sun afterSeconds=60.0`, and no `horizon-cap: body=Sun`. No lane flies a real ship out of the Sun's system.

---

## ROUTE-COUNTDOWN-IGNORES-EARLY-LAUNCH: a run of an interplanetary route that left early is taken for not yet launched when the route changes to a station ladder [FILED 2026-12-22 by code read while building step P3 of REAIM-SOI-EDGE-DEPARTURE-JUMP; the countdown half FIXED the same day in PR 3449 as ROUTE-REAIM-COUNTDOWN-LATE; OPEN: the ladder half, logistics, low]

- ~~The Logistics window's next-launch countdown named a time up to a day after the ship leaves.~~ `RouteOrchestrator.TryResolveNextReaimLaunch` takes the window's early launch off, for window 0 and the later ones, moves on to the next window once the ship has left, and `NextRunTransitSeconds` adds the same time to the dock (xUnit `RouteWindowBasisPresentationTests.CountdownPresentation_ReaimWindows_CountsToTheEarlyLaunch`). It reads the unit, so a pad-snapped route that gets an early launch from the departure turn (P5) is counted right too.
- Left: `RouteLadderChain.ResolveForBuild` tells a run in flight by the nominal launch of the stored clock, so inside the early-launch stretch it takes the run for not yet launched. It needs a route that changes from an interplanetary schedule to a station ladder during those hours; no committed route does.

---

## GHOST-COAST-CHORD-BOB: a ghost under thrust is drawn on the straight line between its samples [OPEN: the thrust half]

- The coasting half is fixed (`CoastArc`, lane MRW-17: 1.31 m before, 0.000 m after). A burning ghost still follows the straight line between two samples: median 0.69 m, up to 4.7 m on the reported ship. It shows when a real ship flies beside the ghost; when the ghost is watched the camera rides along and hides it.
- Left: the measured candidate is written in the full history (recorded velocities turned about the body's axis into today's frame, used only when they agree with the samples within 9 percent). Build it when someone is in `CoastArc.cs`, or close it if the owner calls it invisible.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## LEDGER-CLOCK-CROSSING-STALL: a slow frame each time the flight clock reaches a committed ledger row [the bursts in a rewatch FIXED 2026-12-23 (branch `claude/project-thread-15tdhl`, lane MRW-15 `2026-12-23_1628` green); OPEN: the walks outside a rewatch]

- What is built: crew names are read once and kept, crew assignment rows are passed without a walk, and the per-row lines are summed. A calm walk now takes 26 to 30 ms in the owner's 2026-12-19 play log (median 76 ms before).
- Bursts in a rewatch, fixed: the owner's rewatch of 2026-12-23 (`logs/2026-12-23_1658_steam-map-rewatch` on his PC) ran 49 walks in 11 minutes, 2947 ms together, 40 ms typical and 219 ms at most, about one a second at Duna, and 5 more for results of a deployed station (0.00009 science each, 60 to 212 ms). At least 44 of the 49 crossed only crew assignments and rows that move a pool or record a world-first. In a visit such rows now wait for the next walk that something else needs (`LedgerOrchestrator.ClockPassesCrewAndPoolRows`, `TryRecordKscScienceSubject`; game actions design, "Ledger walks in a Mission Rewatch visit"). xUnit `CrewRowCrossingTests`: the career after the next walk is the one that walked at each row.
- Left: a fast warp outside a rewatch still walks at each such row, 15 to 20 within seconds, worst frame 227 ms. That career is kept, so a pass there needs its own proof.
- Left, small: the silent projection walk, about 5 ms per crossing; its result cannot be kept as is because it writes onto shared rows. The second walk per deployed-experiment result is gone since 2026-12-22 (LEDGER-RECOVERY-RECALC-PER-SUBJECT).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~ROUTE-SHIP-HIDDEN-AFTER-MIDDLE-STATION~~: a supply route's ship is not drawn from its dock at a middle station to the end of the run [FILED and FIXED 2026-12-23 by code read while building plan-one-wait-schedule commit 3b (cells, not seen in a game); logistics, visual, medium]

A route whose schedule is timed to a middle station (A to B to A) drew no ghost from the dock at B on: `CollectAfterDockMembers` hides every member after the timed dock while the live station stands there. That is the owner's rule for a looped mission, where the flight after the dock is flown with the station; a route's ship undocks and flies on alone.

Fix: for a route only the docked stretch is hidden, and the later pieces that kept the station's own identity (its leg between two docks) (`StationApproachPlanBuilder.CollectAfterDockMembers`, `shipFliesOn`). xUnit `StationApproachPlanTests`. Left as it is: the docked ship itself is not drawn on the live station (nor on a looped mission); it reappears at the recorded undock place, off by what the launch missed the station by (inside the ladder's tolerance); the return dock at A got its own live approach with R8 (2026-12-23).

---

## ROUTE-REDOCK-STATION-LEG-DRAWN: the station's own leg between two docks at it is drawn over the real station when the station is the dominant vessel [FILED 2026-12-22 with the fix above (cells, not seen in a game); OPEN; logistics, visual, low]

What: a looped run that docks at a station, undocks, docks there again and flies on to another stop draws the station's recorded leg between the two docks as a ghost over the real station, when the recorded docked stack kept the station's identity. Cutting that leg would take the second docked stretch, or the whole flight on, out of the loop (one unbroken window per vessel). Untrimmed routes: a trimmed start cuts the leg and has the opposite fault (ROUTE-TRIM-REDOCK-STATION-LINE-CUT, next). Possible fix: hide every part of that leg's ghost with the mask the docked stretch uses (`HiddenPartPidsByRecordingId`), after checking the map icon, label and orbit line of a ghost with no visible part; or a render window with a hole in it.

---

## ROUTE-TRIM-REDOCK-STATION-LINE-CUT: a trimmed route that docks twice at a station on the way does not draw its ship in the second docked stretch, when the station is the dominant vessel [FILED 2026-12-22 from the review above (measured on a synthetic tree, not seen in a game); OPEN; logistics, visual, low]

What: `RouteBackingMission.CollectSpanOffshoots` (Stop and mining starts, and a Default start whose transport left the origin undock as the peeled child) collects the station's line keys from each undock on with no upper bound, the same shape ROUTE-VISIT-EARLY-DOCK-RENDER had. On the tree of `RouteIntermediateStopRenderTests.BuildTwoDocksAtBThenCTree` with the loop start before the first dock at B, the members left are launch, stack1, tug, tug2 and stackC: nothing covers the second docked stretch (500 to 600). With the transport dominant at the second dock the members end at 500, before the dock at C; the route is refused there (the trim preview, or `origin-span-mismatch` at the build). Fix: the same rule (`RemoveLinesCarryingTransport`) there, with the saved-route comparison of `ComputeAutoExcludedNewIntervalKeys` in mind (stored exclusions of an existing route keep the old keys).

---

## ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED: a station the player flew during the recorded flight holds its route from the start

- Seen 2026-12-23, lane RDK-6 on `bdock-station-flown-recorded`, run `2026-12-23_1026` PARSEK-FAIL: the ship delivers at Station B and undocks, then the player flies Station B back onto the ship with its thrusters (the T6.6 shape). The route is created (`windows=3 visits=2 folded=1`, net 15 Ore), but its one Send is held as `stop-0-endpoint-station-off-orbit:Moved:speed`: B is 2.52 m/s off, 2.00 allowed, and 113 m off its path, 511 m allowed. Nothing moved.
- Cause: mostly a misread. `StationMeetingPoint.TryStationVelocityAfterDock` lets the first section after the dock decide, here a 0.04 s stub with two samples 0.02 s apart, and that pair gives 2.52 m/s. The section after it gives 1.91 m/s, inside the limit. Every recorded dock with such a stub (six, four fixtures) reads about 0.76 m/s off.
- FIXED 2026-12-23: when that first section holds under 1 s, the coasting section touching it is read too (`TrySettledStationVelocity`), and `StationOrbitMatch.Classify` uses it only where the first reading says the station changed speed, so a route that matches today is unchanged. Tests: `AStationFlownDuringTheRecording_ReadsMatchWhereNobodyMovedItAfterwards`, `AfterDock_*`. RDK-6 green on it: `2026-12-23_1116` (1.91 m/s off, Ore A 50 to 35, B 15 to 30).
- Left: a station that the recorded flight itself pushed by more than 2 m/s still holds its route (this one passes with 0.09 m/s to spare). That needs a ceiling from the owner.

## ROUTES-FINISH-1-0-6: finish and prove supply routes as a complete game mechanic (the 1.0.6 work) [FILED 2026-12-16 from the owner's messages of 11:40Z and 12:14Z; OPEN, item A1 planned (`docs/dev/plans/plan-route-warp-catch-up.md`), steps 1 to 2b built 2026-12-19 (steps 3 to 5 owed), build owed for C3, the rest is test flights and play; status 2026-12-18: A7 BUILT (PR #3297, plan PRs 0 to 4) AND LIVE-PROVEN (plan PR 5: fixture `bdock-redock-transfer-recorded` from RDK-0 `2026-12-18_2039`, RDK-1 `2026-12-18_2053` and RDK-2 `2026-12-18_2008` green), B1's blocker ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP FIXED (PR #3298, shown fixed by LSD-5 `2026-12-18_1815`; the lane's push LSD5-SEPRATRON-NO-PUSH open), the depot debit over every stop ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY FIXED (PR #3296, plan PR 6; its lane owed, B12); owner decisions of section C taken 2026-12-16; status 2026-12-19: index and plans re-verified on main 12cd82b, owed reviews and cleanups listed in section D, owner cards C7, C3 planned, A1 build started; status 2026-12-20: A1 steps 1 and 2 and C3 steps 1 to 3 merged, Q1 ruled, every remaining step in 1.0.6 by the owner's word, order in `docs/dev/plans/plan-1-0-6-loops-and-routes-sequence.md`; logistics, medium]

What: the owner's scope for 1.0.6 (2026-12-16, 11:40Z): check and validate in practice the advanced supply route features: the route structure and trimming; complete routes that can be watched and that launch in the correct windows and at the correct intervals; delivery that is visually in step with the destination vessel. Plus whatever else is needed "so logistics / routes are fully finished and reliable". This entry is the one list for that work. 1.0.5 was released on 2026-12-16; route entries go under `## 1.0.6` in the CHANGELOG. Every route document, plan, ruling and handoff is indexed in `docs/dev/supply-routes-index.md` (2026-12-17).

Order of the remaining work (2026-12-20, the owner: everything left goes into 1.0.6): `docs/dev/plans/plan-1-0-6-loops-and-routes-sequence.md`, track R. Plans for this area: the one plan of all of it, split into features and tasks, is `docs/dev/plans/plan-routes-1-0-6.md` (rev 3, 2026-12-20; rev 1 Fable-reviewed); the feature plans are the warp catch-up plan for item A1 (`docs/dev/plans/plan-route-warp-catch-up.md`, rev 2, 2026-12-16, not built, every owner question answered, built from the owner's other account), the instant docks plan for item A4 (`docs/dev/plans/plan-route-instant-docks.md`, rev 2, 2026-12-17, paused, built from the owner's other account), and the trim BUILD plan (`docs/dev/plans/plan-route-loop-start-choice.md`, rev 3, every step merged). Item A7 has an analysis and plan (`docs/dev/plans/plan-route-repeated-docking.md`, rev 1, 2026-12-17, every owner question answered): its PRs 0 to 4 are merged (PR #3297, 2026-12-18), its PR 6 (the depot debit over every stop) is PR #3296, and its PR 5 (the fixture `bdock-redock-transfer-recorded` and two lanes) is PR #3311, flown green on the PC on 2026-12-18. C3 (two-station routes) is planned in `docs/dev/plans/plan-route-destination-lock.md` (rev 4, 2026-12-19, the station timing ladder), its steps 1a and 1b merged in PR #3323, step 2a built on branch `claude/route-ladder-2a`; no plan exists yet for the test flights of section B.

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

### B. Built but never proven in a real game (test status 2026-12-19, main 12cd82b)

Green today: rover routes on Kerbin (RVR lanes, with the middle-stop render RVR-22 and the proof across a cold load RVR-23), depot-start and mining-start trim by seam command (RVR-24, RVR-25, MINE-16), reload / revert / Re-Fly / rewind through surface routes (IR-1, IR-2, IR-3, IR-12, IR-13, RS-2, H58), a KSC to Mun route delivered with the player at the Space Center (IR-5), warp across many runs (IR-6, IR-6T), the claw (AST-3), one modded in-game batch (MC-6), the sealed split chain gate (SSC-1), repeated docking at one stop (RDK-0, RDK-1, RDK-2, 2026-12-18), the looped dock to a live station (LSD-0, LSD-1, LSD-2). Not green: LSD-5 (B1), V18T (re-aimed 2026-12-13, not re-flown), GUI-25 and GUI-26 (B4).

- B1. A trimmed route between orbiting stations. Its one lane, LSD-5, is not green: it stopped on ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP, fixed by PR #3298 (the epoch-shift jump in a rotating frame turned the unpacked station's orbit with Kerbin) and shown fixed in game by the re-flight `2026-12-18_1815`; that flight then stopped on the lane's own push (LSD5-SEPRATRON-NO-PUSH: the Sepratron burned out and Station A did not move), so the origin hold is still not seen in game. The forward jump (the FF button, warp to a time) did the same to loaded orbiting ships: FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS, fixed 2026-12-19 (not yet seen in game). Re-aimed 2026-12-19 (branch `claude/seam-move-station`): LSD-5 now moves Station A with the new seam verb `SetVesselOrbit` and puts it back. LIVE-PROVEN `2026-12-19_1702`: the origin hold and its resume are seen in game (B1 done; B2's start-station half done, its destination half waits on C3).
- B2. A route that holds when its station is moved and resumes when the station is back, start station and destination both.
- B3. A route ended at an earlier stop (end-only trim). DONE: lane RVR-29 green 2026-12-23.
- B4. The Trim window itself: every lane trims by command. GUI-26 owes a re-flight; GUI-25 was re-flown green on 2026-12-18 (PR #3311), but neither presses Apply in the Trim window. RVR-26 (flown green 2026-12-22) presses Create Paused in the Create Route form. DONE: RVR-30 (green 2026-12-23, `_1417`) presses Apply in the Trim window on an existing route.
- ~~B5~~. Watch and Go to on a route row, DONE: RVR-30 (green 2026-12-23, `_1417`) presses both through the `RouteCommand` actions `goto` and `watch`.
- B6. The route ship docking on screen as the cargo arrives, with the destination loaded (A2).
- B7. A planet-to-planet route (Duna) flown through real warp to a real delivery, as a gated lane. Its launch windows are gated by an in-game cell only (H34); IR-5's early flights saw the KSC to Duna route fire and deliver, unpinned. The remainder of FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH (a Minmus depot route, a Duna or Ike station route, a career twin of the inter-body fixture) is part of this item. Proposed order (index, "Build order"): after the trajectory solver's W1 landing step, which moves delivery times, and after REAIM-S4-DELIVERY-OFFSET-COLD-CACHE.
- B8. A linked round-trip pair actually dispatching in turn.
- B9. Routes on the modded installs beyond MC-6, and on the copy of the owner's own game.
- B10. Rewind, Re-Fly, F9 and a cold load through a running ORBITAL route; every such lane today is a surface route. F9 and cold load: lane LSD-17 green 2026-12-23; Rewind and Re-Fly open.
- B11. Still owed from the trim build (ROUTE-LOOP-TRIM): the clamp half of the mining start (a launched miner that delivers more than it mined gets only the mined part), which waits for a fixture of a pad-launched miner recorded under Parsek.
- ~~B12~~. DONE by LSD-18 (green 2026-12-23): the depot A pays 20, 15 arrive at B and 5 at C. The depot route with two delivering stops (was owed by #3296, ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY, repeated-docking plan PR 6): per run the depot loses what the stations gain. Blocker: no fixture has a depot and two delivering stations (`station-pair-lko` has two stations only); #3311 did not build it, despite its title.
- ~~B13~~. DONE by LSD-18 (green 2026-12-23: `middleStops=1 resolved=1 unresolved=0`, no ghost of Station B drawn). A multi-stop route whose middle stop is a FOREIGN station (a vessel outside the route's tree), was owed by the struck ROUTE-MIDDLE-STOP-STATION-GHOST.

Old test-program entries to re-read against this list before anyone works on them, because part of each is already done: INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER, HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND, FIXTURE-CAREER-ROUTE-WITH-REWIND-POINTS, FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH (IR-5 flew the Mun half), FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING, FIXTURE-DUNA-PARK-RECORDED-LANE-PENDING. Also open in this area: LOOPED-DOCK-LIVE-STATION (leftovers), and the cleanups and reviews of section D. ROUTE-LOOP-TRIM was closed on 2026-12-17; its owed lanes are B1 (LSD-5), B4 (a lane that applies a trim through the window) and B11 (the mining-start clamp).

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

- ~~D1. The final review of the whole trim build (plan `plan-route-loop-start-choice.md` R8 / Step F, the owner's request of 2026-12-12): no record shows it ran. Do it before the C5 work builds on the trim.~~ DONE 2026-12-19: the Fable review ran; its findings are D8 to D11 below (fixed) and plan `plan-routes-1-0-6.md` rows T4.1a (converter output delivered free, owner card), T4.1d (the Preview dry build of the loop unit, BUILT 2026-12-21, D13 below) and T4.1e (the PadAlignLaunch day snap, moved under F2).
- ~~D2. The Fable review, then one clean-context review, of instant docks step 1a (commit 3fdfcaa on branch `claude/project-thread-y3qgsm`), then the PR opened from the PC (plan `plan-route-instant-docks.md`, status).~~ DONE 2026-12-19: merged as PR #3320 (the docked-stay reader, no behaviour change).
- ~~D3. From the trim handoff (`handoff/2026-12-12/route-loop-trim/STATUS.md` in the project files): `ApplyCapturedLogisticsMetadataToRecording` replaces a row's harvest window list when a recorder resumes that recording, so kept windows can be lost (code read, not seen in game). Its other owed item, the depot's parts drawn on the transport during a dropped stop's docked stretch, is done (#3211, ROUTE-LOOP-TRIM "dropped-stop render").~~ FIXED 2026-12-19 (branch `claude/route-trim-small-fixes`), still not seen in game. Real: every recorder start clears its window list (`FlightRecorder.InitializeRecordingFlags`), so a recorder that resumes a recording (`PromoteRecordingFromBackground`, `ResumeCommittedActiveRecording`, the quickload resume) forwards at its stop only the windows it recorded, and the wholesale replace dropped the windows an earlier stop had flushed onto the row; with the run manifest's start half adopted on the resume, the route analysis then reads that mining as an untracked cargo gain. Characterization `RouteHarvestCaptureTests.ResumedRecorderStop_KeepsWindowsAnEarlierRecorderFlushed` failed before the fix (2 windows expected, 1 kept). Fix: `RouteProofMetadata.MergeHarvestWindows` merges by `WindowId` (the open UT when a window has none): a re-captured window is replaced in place, a new one appended in capture order, the row's others kept; one Verbose `Logistics metadata: harvest windows merged ... kept= replaced= added= total=` line. No save format change. Cells also `ResumedRecorderStop_NoNewWindows_KeepsTheRowsWindows` and `RecapturedWindow_ReplacedInPlace_NotDuplicated`. Seen on the way, code read only and not filed: a forced stop (`FlightRecorder.ForceStop`: the commit flush, the Limbo and far vessel-switch stashes) builds no capture, so the windows its recorder still holds are not forwarded; a dock is a chain-boundary stop that does forward them, so a route may not be affected, unchecked.
- D4. Rebuild the logistics design PDF on the PC (`python scripts/build-design-pdfs.py parsek-logistics-supply-routes-design`): the design doc changed after its last build (#3296, #3297, #3306 and the 2026-12-19 docs pass).
- ~~D5. A cleanup from the trim build: `RouteCreationFormatters.BuildSummaryBlock` (`Logistics/RouteCreationFormatters.cs`) and the ONE-argument `FormatRejectMessage(status)` (its only caller is `BuildSummaryBlock`) have had no production caller since the Trim window replaced the create confirm (pinned uncalled by tests; delete both and their tests). The TWO-argument `FormatRejectMessage(status, detail)` is LIVE (`UI/LogisticsRejectPresentation.cs` `DescribeNearMiss`, the near-miss list with R7's "did not end with an undocking" text): keep it.~~ DONE 2026-12-19 (branch `claude/route-trim-small-fixes`): both deleted; their summary-block tests deleted, and the reject-text tests now call the two-argument form with a null detail; `scripts/arch/facts_pins.toml` re-pinned (uncalled bound 389 -> 381).
- ~~D6. Non-blocking findings of the PR #3177 review (multi-stop): the middle-stop part mask never un-hides on a unit-set change, and the mask is not in `BuildSignature`.~~ FIXED 2026-12-22, both read true in the code. `GhostPlaybackLogic.ApplyLoopUnitPartMask` only hid parts and returned early for a ghost with no mask or an empty unit set, so a live ghost kept the old mask's parts hidden until its next loop pass. Now the ghost state keeps the parts the mask hid (`loopPartMaskHiddenPids`, dropped when the hierarchy is reactivated); on a unit-set change the parts the new mask does not name show again, except a part a decouple, destroy or removal event took off the ghost meanwhile (no longer in `logicalPartIds`). `MissionLoopUnitBuilder.BuildSignature` carries the mask as a sorted `HP:` token, only when a part is masked, so every other signature is byte-identical. xUnit `RouteIntermediateStopRenderTests`; the in-game audio part-visibility test checks the hide and show on real objects. Owed: that in-game test's next run.
- ~~D7. A GUIClip error on defocusing the Logistics rename field, seen in the owner's logs of 2026-12-12 (multi-stop thread), never filed until now; not reproduced.~~ FIXED 2026-12-22 (code read, not reproduced in game). `LogisticsWindowUI.HandleLogisticsDefocus` committed the rename on the MouseDown pass before the rows drew, so that pass drew one control fewer (the `Name` line) than its Layout pass had counted. Fix: `EditFieldClickAway.TakeCommitOnLayout` queues the commit on the press and gives it to the next Layout pass. The folder rename (one control fewer) and the recording, mission and ship renames (a new name can re-sort the rows inside the press's pass) are queued the same way; the interval, loop period, Settings and Timeline fields swap one control for one and still commit at once. The field's coordinate fault was fixed separately (EDIT-FIELD-CLICK-AWAY). xUnit `EditFieldClickAwayTests`. Owed: a look in game.
- ~~D8.~~ DONE 2026-12-19 (review of the trim build, its D-2; plan `plan-routes-1-0-6.md` T4.1b). A Flight row's start probe ended at the flight's last stop, and the selection refused on that probe whatever end was ticked: on a three-stop flight whose last stop only loads (`RouteTrimTests.PickupOnlyAtC`), ticking only the leg B to A was refused `end-stop-delivers-nothing` though `start=Stop:w-b end=w-a` analyses and builds; the Mining row had the same fault (no row at all). Fix: `RouteTrimService.SelectionToChoice` no longer reads the row's `CanStartHere` (only the flight after the Mining row, which leaves no stop, is refused there) and `Preview` judges the choice with its real end; the row probes, when the open end refuses `end-stop-delivers-nothing`, try the earlier ends latest first (`TryProbeEarlierEnd`, one `start offered with an earlier end` Verbose line), so the hint and the Mining row are offered when one builds. How an untrimmed route picks its end is unchanged (the owner question of the trim plan's section 3). xUnit `RouteTrimServiceTests.SelectionToChoice_StopStartEndingBeforeAPickupOnlyLastStop_Builds`, `SelectionToChoice_FlightThatCannotStart_PreviewRefusesWithItsReason`, `RouteHarvestStartTests.Sections_MiningRow_LastStopOnlyLoads_OfferedWithAnEarlierEnd`.
- ~~D9.~~ DONE 2026-12-19 (review of the trim build, its D-3; plan T4.1c). With a stop start whose clamp-derived end is stored (`end=w-a`), ticking the leg on to the dropped last stop names no end, so `RouteTrimPresentation.SameChoice` read a change: Apply was live, rebuilt the same route and wrote a `Trimmed` history row. Fix: `ConfirmDisabledReason` compares the route's current trim with `SettledChoice`, the choice the previewed scratch route stores (its derived end included). xUnit `RouteTrimServiceTests.ConfirmDisabledReason_DerivedEndTickedToTheLastStop_SameAsNow`.
- ~~D10.~~ DONE 2026-12-19 (review of the trim build, its D-4; plan T4.1c). `LastHoldKind` / `LastHoldDetail` / `LastHoldShortfall` were kept across a trim as runtime state, so the Logistics window could show a hold naming a depot the trimmed route no longer has until the next tick (the Route History reads the event log, not these fields, and keeps its rows). Fix: `RouteTrimService.Apply` clears the hold (`Route.ClearHold("trim-applied")`, logged, and `holdCleared=<kind>:<detail>` on the `Trim applied` line); a refused trim keeps it. The trim field classification has a `ClearedHold` class for the four fields. xUnit `RouteTrimServiceTests.Apply_ClearsTheLastHold_ARefusalKeepsIt`, `Classification_ApplyHonoursEveryClass`.
- ~~D11.~~ DONE 2026-12-19 (review of the trim build; plan T4.5, follow-up of PR #3318 / D3). `ParsekScenario.TrimRecordingPastUT`, the quickload-resume trim, cut every trajectory list but not `RouteHarvestWindows`, so mining from the future the load abandoned stayed on the row; since D3 a resumed recorder's stop merges into the row instead of replacing it, so that window would be credited next to what the resumed flight mines. Fix: `TrimHarvestWindowsPastUT` drops a window opened at or after the cutoff and one still open or closed past it (its end manifest is the abandoned future's; a window is never clipped), keeps one closed by the cutoff, and logs one `Quickload trim: harvest windows trimmed` Verbose line. Accepted cost: the mining a straddling window saw before the cutoff is no longer tracked, so a route over it reads an untracked gain and is refused (fail closed, never free cargo). Code read, not seen in game. xUnit `RouteHarvestCaptureTests.QuickloadTrim_DropsHarvestWindowsPastTheCutoff`.
- ~~D12.~~ DONE 2026-12-19 (review of the trim build; plan `plan-routes-1-0-6.md` T4.1a; owner card 2026-12-19 "Charge the converted input", branch `claude/route-converter-input-charge`). A converter on the transport (an ISRU refinery making LiquidFuel from Ore) delivered its output free of the input: a harvest window credits only the transport's positive routable deltas (`RouteHarvestCapture.ComputeWindowHarvestedManifest`), so the refinery's LiquidFuel counted as harvest and the Ore it used was never charged. A depot route's D8 debit (delivery less plausible harvest) came to nothing for the fuel; the multi-stop depot draw and the stop start's provenance clamp covered the fuel from the harvest pool; a harvest origin (rover start) and a mining start read fuel made from Ore that was aboard before the run as mined. Characterization `RouteConverterInputChargeTests` (8 cells) failed 6 before the fix (the two that pin no change, ore mined on the run and a fuel cell, passed). Fix: the converted input is, per resource a converter that makes a routable output takes in, what the transport lost inside a harvest window (or a D5 bridge) that made route cargo, scaled per run by the window's plausible share of its output (`RouteHarvestCapture.ComputeWindowConvertedInputs`). The recorder samples those input names onto the window where it samples the plausible rates (open, close, part-count change; `FlightRecorder.BuildConverterInputNames` reads each cached `BaseConverter`'s own `inputList` / `outputList` and a drill's `ResourceName`, folded by the pure `RouteHarvestCapture.AddConverterInputNames`, which leaves out a converter whose declared outputs are all non-routable) into the optional `RouteHarvestWindow.ConverterInputs` (sparse codec node `CONVERTER_INPUTS`, hash-excluded); a bridge reads the union of its boundary windows' lists. A fuel cell (LiquidFuel + Oxidizer into ElectricCharge) is therefore never an input source: a drill powered by one opens the same window, and the review of this branch found its propellant charged as converted input, refusing a plain mining rover as a harvest origin (`converted-input-not-harvested resource=LiquidFuel`) and a mining start (`converted-input-not-mined`) and charging a depot route the fuel cell's fuel every run (cells `HarvestOrigin_DrillPoweredByFuelCell_IsAHarvestRoute`, `MiningStart_DrillPoweredByFuelCell_NotRefusedForTheFuelCellsFuel`, `Default_StartDockedDepot_DrillPoweredByFuelCell_DepotPaysNoFuel`; the first two failed before the input list). A window with no list (recorded before this build) charges nothing, the reading before the ruling, and the analysis says so once (`made route cargo with no converter input list`); the gain check sums it (`HarvestGainCheckResult.ConvertedInputManifest` witnessed, `PlausibleConvertedInputManifest`, one `harvest: converted input` Diag line) and the analysis carries the per-run figure as `RouteAnalysisResult.ConvertedInputManifest`. It is treated as a sink like a delivery: a one-stop depot route adds it to `CostManifest` BEFORE the D8 harvest reduction, so ore mined on the run pays for it first (`RouteBuilder.ChargeConvertedInput`, `BuildRoute: costManifestChargedConvertedInput=` Info line); the provenance clamp draws it per stop after that stop's harvest and before its load (`RouteProvenanceClampStop.ConvertedBefore`), and what nothing covers is `UncoveredConverted`, charged to the depot on a multi-stop Default draw (`ChargeUncoveredToDepot`) and to the start depot on a stop start (`ChargeUncoveredConvertedToOrigin`); an untrimmed harvest origin whose witnessed harvest does not cover delivery plus converted input is refused `UndockedStartOrigin` (`converted-input-not-harvested resource=`), and a mining start whose raw clamp leaves converted input uncovered is refused `converted-input-not-mined` ("A converter on the way uses cargo that was not mined on this flight."). A KSC origin stays free. Accepted costs: a loss of a converter input inside such a window counts whatever consumed it (Ore dumped while the refinery ran is charged too), and a flight recorded before this build is not charged at all (its windows carry no input list). Old routes: nothing re-analyses a stored route on load and `COST_MANIFEST` keeps its shape (no save format change), so a route created before this build keeps its stored charge, and creating it again from the same pre-1.0.6 flight does not add the charge either (no input list); a flight recorded with this build is charged. Code and unit tests only, not seen in game; owed: a lane on a fixture whose transport refines on the way to a depot stop.
- ~~D13.~~ DONE 2026-12-21 (plan `plan-routes-1-0-6.md` T4.1d, sequence step R10, branch `claude/project-thread-3n1blr`; xUnit, no lane yet). A trim was offered although its loop could never deliver: `RouteBuilder` accepts a selection whose span ends up to 1 s before the dock (`OriginSpanMatchToleranceSeconds`), while the loop clock delivers only at a dock inside the unit's span (`RouteLoopClock.IsDockUTInSpan`), so such a route looped and never delivered, with no word about it. Fix: `RouteTrimService.LoopUnitRefusal` builds the trimmed route's loop unit dry and refuses `trim-not-eligible` with detail `trim-loop-not-buildable` ("That part of the flight cannot be repeated: the ship would never reach every stop.") when it has no member or a stop's dock lies outside its span; read by the Trim window's row probes, `RouteTrimService.Preview` (so Apply too) and a trimmed create. The case the plan named, an inter-body flight started in a parking orbit, is not a failure: its unit builds and is re-aimed, or runs on the flat interval when the transfer cannot be, exactly as the untrimmed route. Over every committed fixture tree (120 start and end choices) no choice is refused by the new check. Not changed: an UNTRIMMED route with that shape is still created (outside T4.1d). Cells `RouteTrimLoopUnitTests`. A lane needs a host whose leg recording ends just short of its last dock (no committed fixture has one): `RouteCommand action=trim start=stop:1` expecting that detail; RVR-24, RVR-25 and MINE-16 guard the other direction.
- ~~D14.~~ DONE 2026-12-22 (seen in lane RVR-26's run `2026-12-22_1815`; the depot-name rider of `plan-route-instant-docks.md` step 1; branch `claude/route-direct-hop-local`; xUnit, not yet seen in a flight). The player read "vessel #90564594 -> A" in the Logistics candidate row and "Kerbin (surface)" for A in the Create Route window. Cause: a dock window stores its endpoint's pid and place but no name. The candidate row never asked for the name of a depot reached mid-flight, and the Trim window asked only for a live vessel with the stored pid, which A lost at the undock (stored 2123618197, live 4280917262). Fix: `RouteCreationFormatters.EndpointVesselName` is the one answer for the candidate and route rows, the hovers, the Trim and Create Route window and the Route History: the live vessel (`RouteEndpointResolver.FindByIdentity`: root part, then a pid whose launch guid does not differ), then the player's name decision or a name the route stored, then a recording of that vessel (`RouteEndpointNames`: guid, docked root part, pid; a pid that different launches carry under different names answers nothing), then the old text. The recording index is rebuilt only when the recordings or names change. Left as they are, neither shows a number or a place: the "destination not found, now delivering to X" screen message and the "Origin" / "Stop N" labels of the depot configuration dialog. No committed lane pinned the old texts; RVR-26 gained a pin on the `Endpoint named by a recording` line, not flown yet. Cells `RouteEndpointNamesTests`, `RoverRelayCTrimmedOnlyFixtureTests.PlayerText_NamesTheDepotAndTheStopByTheirVessels`.

Done when: A1 is built to its plan and its lanes are green, A2 and A3 are checked in the game, C3 is built, every item of B has a green lane, the two C5 items have landed, section D is done, and the owner has flown routes at stations, between moons and to another planet in his career without filing a new route bug.

---

## SECOND-DEPLOYABLE-NOT-RECORDED: a part with two stock deployables records only the first [FILED 2026-12-23 from PART-PACK-SUPPORT, read from the code and the configs, not seen in game; ghosts, small]

`PartStatePoller.PollDeployables`, `PartStateSeeder.SeedDeployables`, the promotion facts and the ghost builder all take `FindModuleImplementing<ModuleDeployablePart>()`, the first one. In the packs tested that leaves five Bluedog parts short: the second wing of `bluedog_Skylab_powerModuleSolar_double`, the antenna of `bluedog_OV1_1_probeCore` and `bluedog_OV1_10_probeCore` (their first module is a panel without a clip) and the second axis of the two `bluedog_voyagerMarsOrbiter_PSP` platforms.

The still folded second wing also turns with the sun on the replay as soon as the first one is out (13.5 degrees in PP-35 `2026-12-23_0817`): `IsDeployablePoseFullyDeployedForPart` asks per part, not per panel, and the ghost has a sun tracker for each.

**Fix (not started).** Let a tracker follow the sun only while its own panel is out. Record every further deployable that names a clip as a module of the AnimateGeneric family (its own module index) and build it as one more clip of `GhostVisualBuilder.BuildDeployClips`; for the OV1 cores the first one with a clip could simply take the first place.

## KAS-CH1-HASP-POSE: the KAS CH-1 cable hook is drawn with its hasp and screw out on replays [FILED 2026-12-23 from lane PP-48 (`2026-12-23_0226`); mods, ghosts, small, cosmetic, no fix planned]

The hook's model holds one clip (`Lock`) marked to play by itself, and no part module drives it. The live part plays it on appearing and stays at its end; the ghost keeps the model's authored pose, 1.6 cm off at the hasp and 0.4 cm at the screw. A fix would sample such a clip's end for a part none of whose modules names it. It has to leave out every clip a module drives, since modellers often leave the same mark on those, so it is not worth it for a 2 cm pin. Do it if a larger part turns up with the same shape.

---

## ~~PROCEDURAL-PART-SUPPORT: replays draw a procedural tank, booster, fairing or wing in its default shape~~ [FILED and BUILT 2026-12-23 on the owner's go ("All three mods"); lanes PP-49 / PP-50; mods, ghosts, medium]

What: Procedural Parts 2.8.0, Procedural Fairings 6.8.1 and B9 Procedural Wings 0.46.1 build their meshes when the part starts, so the ghost, cloned from the part prefab, showed the default shape and size.

Fix: every shape is a function of fields saved on the part, so the snapshot already holds it: no recorder or save change, and old recordings gain it. `ProceduralPartCopy` instantiates the prefab once per shape, loads the saved shape fields, runs the mod's own builder by reflection and keeps the hidden copy; the ghost is built from the copy instead of the prefab. The mods' code is called, never copied. When a builder throws, one Warn line names it and the ghost keeps the default shape. The spawn box and the splash read the real size. How each mod is driven and the known gaps: `docs/dev/mod-compatibility-notes.md`, "Procedural Parts, Procedural Fairings and B9 Procedural Wings".

Found on the way and fixed: a standalone `ModuleAnimateGeneric` with a deploy limit (a fairing petal stops at 50%) opened to the end of its clip on replays, and a craft saved open spawned closed. `FlightRecorder.ResolveAnimateGenericDeployLimitStop` is the one stop the classifier, the snapshot baseline and the ghost's open pose read, as cargo bays already did.

---

## PART-MOD-SUPPORT-PRIORITY: support the next popular part mods, in the owner's order [FILED 2026-12-16 from the owner's request ("make a priority list of what other parts mods are popular that would be nice for us to support"); PAUSED by the owner 2026-12-16 ("we pause this for now, will come back to it later"); rank 3 built 2026-12-20 on the owner's request (REALCHUTE-SUPPORT, REALCHUTE-VAB-LOOKS); ranks 1 (TWEAKSCALE-SUPPORT), 5 (MOD-PART-MODULE-REPLAY) and DMagic of rank 4 (DMAGIC-SCIENCE-REPLAY) built and flown green 2026-12-22, rank 7 (KPBS-BASE-MODULES) built the same day, rank 9 (SCANSAT-SCANNERS-AND-MAPS) and rank 10 (INFERNAL-ROBOTICS-REPLAY) built 2026-12-23, rank 2 (KAS-LINK-READS-AS-DOCK) and Station Science of rank 4 checked the same day with nothing to fix, rank 8 (GHOST-WATERFALL-PLUMES), rank 6 and rank 11 without Textures Unlimited (PART-PACK-SUPPORT) built and flown green the same day, rank 12 (PROCEDURAL-PART-SUPPORT) built 2026-12-23 on the owner's go; left: Textures Unlimited; mods, ghosts, medium]

What: the ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/part-mod-support-priority.md`. Order: 1 TweakScale, 2 KAS check, 3 RealChute canopies on replays, 4 DMagic Orbital Science and Station Science, 5 the Near Future family with Nertea's other packs, 6 part packs (measure only), 7 Kerbal Planetary Base Systems, 8 Waterfall-style engine plumes on replays, 9 SCANsat, 10 Infernal Robotics Next, 11 skin and recolour switchers, 12 procedural parts. KIS is not supported (owner ruling 2026-12-16: "we will stay close to the stock systems").

Next step when resumed: one test install with TweakScale, the Near Future family, SystemHeat, Station Parts Expansion and a few part packs, then the existing part parity sweeps, to turn ranks 5 and 6 into measured gaps (plan section 6).

Progress 2026-12-22: the test install is written as the harness profile `modded-parts` (`harness/provision/profiles/modded-parts.toml`): modded-restock plus eleven pinned mods, TweakScale Rescaled 3.3.2.1, Station Parts Expansion Redux 2.0.11, SystemHeat 0.9.1 and the eight Near Future packs; kRPC ports from 50140. Its lanes are PP-20 to PP-25: Station Parts Expansion Redux (PP-20 stowed, PP-23 states), Near Future Construction, Launch Vehicles and Spacecraft (PP-21, PP-24), and the other Near Future packs with SystemHeat (PP-22, PP-25), part verdicts report-only. All flown green 2026-12-22 with PP-18. Gap in what they measure: `PartParityStateRules` plans stock deploying modules and their subclasses only, so the mods' own modules (`ModuleDeployableHabitat`, `ModuleDeployableCentrifuge`, `ModuleAdjustableLeg`, `ModuleCurvedSolarPanel`, `ModuleMultiJettison`, `WBIPropSpinner`, `ModuleDeployableEngine`, `ModuleMultiStateEngine`, `ModuleAdvancedColorChanger`) get no state case and no exclusion line; the `ModPartModules` cells of PP-23 cover those the ghost replays. A twelfth pinned mod, DMagic Orbital Science 1.4.3, and its lanes PP-26 / PP-27 joined the same day (DMAGIC-SCIENCE-REPLAY). The provisioner now installs a bare `.dll` a pin declares and refuses two owners of one GameData entry (`docs/dev/design-autotest-stack-setup.md`, "Pinned optional mods").

---

## LAUNCH-SITE-MOD-SUPPORT-PRIORITY: support launch-site, build-anywhere and colony mods, in the owner's order [FILED 2026-12-16 from the owner's request ("launch sites and bases anywhere, colonies, launch-site mods"); list settled 2026-12-16 ("we will see later what we build"); ranks 1 and 2 BUILT 2026-12-22 on the owner's word ("ok, start work on them"), branch `claude/project-thread-cmumzh` (1.0.6); mods, launch sites, logistics, medium]

What: the ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/launch-site-mod-support-priority.md`. Order: 1 Kerbal Konstructs launch sites and site packs, 2 KSC Switcher, 3 Extraplanetary Launchpads and Simple Construction, 4 colony mods (MKS / Konstruction, Pathfinder, Kerbal Colonies), 5 Kerbal Konstructs facilities, 6 Ground Construction, 7 3D printing. Rulings: a launch site on another world is a free cargo source for supply routes like the KSC; a ship built at a base is its own new flight with the base as a claimed member; Kerbal Konstructs hangars only if players ask (README line until then); VesselMover not supported (later maybe detect it); in multiplayer the KSC may not be moved, only extended or replaced for all players.

Ranks 1 and 2, built 2026-12-22 (plan section 9; `docs/parsek-flight-recorder-design.md` 13.1 "Which launch sites", `docs/parsek-logistics-supply-routes-design.md` "Launch sites"). Gaps as confirmed in the code: a ship parked on a Kerbal Konstructs pad came back as a real vessel on it after a rewind and its replay stood on the pad; the pad and runway circles were constants, so a moved KSC had none; a run launched from a pad on another world had no free cargo source; a ship that started from the ground of another world could carry the last launch's site name. Fix: `LaunchSiteRegistry` (the game's own list, `PSystemSetup.LaunchSites` and `SpaceCenterFacilities`), `LiveHomeSpaceCenter` (the live pad and runway spawn points), circles per body in `LaunchSiteExclusionZones` and `LaunchSiteOnlyGhost`, `IsLaunchSiteStart` for the route origin, `Route.OriginSiteName` for its label. xUnit `ModdedLaunchSiteTests`, `HomeSpaceCenterTests`, `LaunchAreaTests`; in-game `ModdedLaunchSites`; lanes KKS-1 and KSW-1 on the new install `modded-sites`, both red on main and green on the fix (2026-12-22, `_2205` and `_2303`).

Not measured: a Kerbal Konstructs site that is a runway, a site pack with many sites (KerbinSide Remastered), and Real Solar System with KSC Switcher.

Next step when it resumes: rank 3, one test install with Simple Construction and a lane for a build at a base followed by a rewind.

## TIMELINE-BREAK-FORGETS-WHICH-TIMELINE-THE-SAVE-CAME-FROM: a mod reward earned after two rewinds can be taken back as a repeat [OPEN, found 2026-12-23 by the review of RESEARCHBODIES-SUPPORT; career, mods, small]

Two launches at UT 50 and UT 250, a mission or mod reward of 1000 at UT 200. The player rewinds to the first launch, lets the clock run past 250, then rewinds to the second launch, whose save already holds the reward of UT 200, and earns the same reward again at UT 300. Stock pays it, and `LiveOnlyIncome.DecideAbsorb` takes it back: a `TimelineBreak` holds only the UT it loaded, not the timeline that save was made on, so `IsOnTimeline` counts the reward of UT 200 as another timeline's. The same order can take back the refund of a second ResearchBodies plan. Fix: record on the break which timeline the loaded save belongs to and follow that lineage (an additive key). Shown by unit test in the review, for income on main and for refunds.

## MOD-CONTRACT-ACCEPT-FEE-NOT-HELD-BACK: the fee of a contract that charges for accepting it is not held back ahead of its date [OPEN, found 2026-12-23 by the review of RESEARCHBODIES-SUPPORT; career, mods, small]

Contract packs charge for an accept with a negative advance (Contract Configurator's `advanceFunds`; ResearchBodies' research contracts take 50,000 or 100,000 funds). `FundsModule` skips it on purpose: stock takes the money and the stock pool reference files what it took as a kept `StockPoolAdjustment`, so the total is right and comes back at its date after a rewind. What is missing: after a rewind the fee is not held back from spending ahead of its date like a purchase, and the Timeline does not name it. A fix must tell accepts of older saves apart (they already have their adjustment, so charging the row takes the fee twice) and charge only what stock took (stock's `Funding.AddFunds` stops at 0).

---

## KK-SITE-OPENING-PAID-TWICE-AFTER-REWIND: opening a Kerbal Konstructs launch site is paid again after a rewind to before the purchase [FILED 2026-12-22 from the code reading for LAUNCH-SITE-MOD-SUPPORT-PRIORITY, not flown; career, mods, small]

Kerbal Konstructs charges a site's opening cost with `Funding.AddFunds(-OpenCost, TransactionReasons.Cheating)` (`src/UI/BaseManager.cs`, `BaseBossFlight.cs`). Parsek files every change under that reason as a Cheat row (`LiveOnlyIncome`, owner ruling 2026-12-07) and keeps it across a rewind, while the mod's own record of the open site is in its scenario node and rolls back. So after a rewind to before the purchase the money leaves again when the clock reaches it, the site is closed, and opening it again is a second payment. It also shows on the Timeline as a cheat. Only careers, and only sites with a cost.

What a fix would need: telling that charge apart from a debug-menu cheat (both carry the same stock reason) and then booking it like a building upgrade, with the site opened again when the clock reaches it, or dropping the row on a rewind like the mod's own record. Until then it is a stated limit (user guide "Other Mods and Rewinds", `docs/dev/mod-compatibility-notes.md`).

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

## PARTPARITY-REGEN-MODULE: part parity as one module [OPEN: lane PP-12 is not green]

- PP-12 (burst and dust rig, operator, stock-minimal) flew once on 2026-12-11 and was INVALID: the dust control never settled. The burst controls read ok.
- Left: first a settle rule for the dust measure (or drop the dust half and keep the bursts), then re-fly with the budget above 1619 s. It is the sweep code PARTPARITY-SETTLE-LOOPING-ANIMATION also touches, so coordinate.
- Closed here: more rigs for effects already settled, and deleting the comparison pictures one command can rebuild (`parity_regen.py media`; the owner said not now on 2026-12-11).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## LOOPED-DOCK-LIVE-STATION: a looped mission that docks with a station outside the mission replays its approach where the station was, not where it is [FILED 2026-12-10 from the owner's looped station docking request (plan `looped-station-docking/plan-2026-12-10.md`, owner decisions Q1 to Q5 of 2026-12-10); OPEN for flights only: steps 1 to 7 and their fixes all MERGED 2026-12-10 to 12-12 (#3145 steps 1-2, #3150 step 3, #3151 step 4, #3156 step 5, #3159 step 6, #3160 and #3164 flight fixes, #3166 step 7, #3168 review fixes, #3172 the speed check and pause messages), LSD-0, LSD-1 and LSD-2 green; leftovers closed 2026-12-22 (sequence step L4, the last paragraph); open: lane LSD-3's first flight; the owner's 2026-12-11 request for a full Fable review of every PR was settled 2026-12-12 18:27Z ("I agree with the 'No'": no second review after the one of 2026-12-12); missions, loops, recorder, medium]

What: a mission loop replays its recorded approach to a vessel outside the mission (a station launched by an earlier mission) at a later UT, but nothing ties the launch time to where the live station is now, so the ghost docks with empty space. The period-only rule (`ConstraintKind.VesselOrbital`, emitted only from a foreign-anchored Relative section) brings the station back to the same point of its orbit after whole live periods, which is right only when the station has the recorded phase; and the committed docking fixtures record the approach Absolute (WATCH-LANE-BDOCK-APPROACH-RECORDED-ABSOLUTE), so `bdock-recorded` emits no station constraint at all.

Owner decisions (2026-12-10): Q1 a loose line-up, about 20 s; Q2 a loop paused because the station no longer matches resumes by itself when it matches again; Q3 old recordings get the timing fix only (no re-recording); Q4 the looped ship docks and disappears; Q5 the move limit is orbit-scaled, not a flat 1000 m: the miss at the meeting point a worst-direction impulse of 0.4 m/s can make (`StationOrbitMatch.StationMoveToleranceDeltaV`), about 500 m in low Kerbin orbit and more round the Mun; a phase shift alone never counts as moved, it is the bias.

Plan step 2, the geometry core (built, nothing but the measurement calls it): the pure core in `Missions/`. `StationMeetingPoint.cs`: the station's recorded position at the recorded instant E in the stored element frame, from a foreign-anchored Relative section (station = the shadow less the rotated anchor-local offset) or from a Dock branch point (the chaser's recorded position at the dock UT, body-fixed samples lifted with the same-instant rule of `TrajectoryMath.BoundaryFrame`, no live Zup). `StationOrbitMatch.cs`: the live station's pass time, nearest-point miss and bias `E - passUT` in (-T/2, T/2], classified Gone / NotAnOrbit (`IsPhaseAnchorEligible`) / OtherBody / Moved / Match, with the launch guid rule of `VesselLaunchIdentity`; the move limit `dv * max(Cin, Cout)` (first-order position change at the meeting radius from an in-plane or out-of-plane impulse, 4 a dv / v on a circular orbit) is documented on `ComputeMoveLimitMeters`. The live reads are a separate seam, `IStationGeometrySource` (`FlightGlobalsBodyInfo.StationGeometry.cs`, NoInlining cores), so the `IBodyInfo` fakes stay untouched.

Plan step 1, the measurement (built, read-only): one Verbose `[MissionPeriodicity] StationMeeting:` line per unit build of a mission that docks with a vessel outside it (a Dock branch point no recording of the tree claims, inside an included window) or carries a Relative section behind an emitted station constraint: the meeting point, class, pass time, period, miss, limit, bias, what the extraction did (`constraint=emitted|rejected|none|skipped`), and the first launch's station phase residual with the present schedule (`residualAccepted`, bias 0) and with the live bias (`residualLive`). Silent under the builder's `SuppressLogging` (the UI mirror and the route orchestrator); since step 3 every build, logged or not, reads the station once for the lock, and the line reports that reading. Lane `LSD-0-station-meeting-reading` (report-only, never flown) loads `bdock-recorded`, loops tree 2 and requires the line. xUnit `StationMeetingPointTests`, `StationOrbitMatchTests`, `StationMeetingDiagnosticTests`.

Plan step 3, the timing (built): `Missions/StationPhaseLock.cs` runs in every loop unit build that has a live geometry source, right after the extraction. When the mission meets one vessel outside it and that live station still passes the recorded meeting point (`StationOrbitMatch` class Match), the `VesselOrbital` constraint is locked: `PhaseConstraint.LivePhaseBiasSeconds` = the match bias, `StationLocked`, and `StationToleranceSeconds` = `MissionPeriodicity.ComputeStationToleranceSeconds` (Q1: the smaller of the 3-degree bound `T * 3 / 360` and 5% of the chaser's lead, the contiguous in-space stretch on the station's body that ends at the meeting instant, capped at one station period; floored at 1 s). A mission whose only evidence of the station is a foreign Dock branch point (an Absolute approach, an old recording) gets the same locked constraint from the branch point (period from the live vessel, offset = dock UT - UT0) when the station orbits the launch body or a body the mission enters. A dock is foreign only when no recording of the tree claims its target (the own launch line) and no debris recording of the tree that existed before the dock carries the target pid with a guid that does not conclusively differ (`StationMeetingDiagnostic.FindForeignDocks`, shared with the measurement). A relative section and a dock naming the same vessel give one constraint; two or more different vessels (two foreign dock targets, or a dock target other than the relative section's station) lock nothing and leave the extraction as today's (`StationLockState.MultipleStations`, no live read; today's extraction ignores Dock branch points, so such a mission keeps its phase lock, and the Missions window label agrees with the unit). A station that does not match leaves the extraction untouched; since step 6 the build then makes no unit (the step 6 paragraph). The schedule (`TryBuildRelaunchSchedule`) scores constraint j at `k * P_anchor [+ d * T_park] + (bias_j - bias_anchor)` and pins the anchor at `UT0 - bias_anchor + k * P_anchor`; the bias lists are null when every relative bias is 0, so the scoring expression is byte-identical for every mission without a lock. A station-locked schedule takes no launch that misses the STATION's tolerance; the other constraints keep today's bounded-best (`TryFindNextScheduleK`'s `stationOtherIndex` / `stationShiftIndex`: the first k where every constraint passes, else the bounded-best over the k, and d, whose station is within; a station that is the anchor is pinned, so its scan is today's). No station-admissible launch in the look-ahead window leaves it pending ("no launch scheduled yet": `IsPendingNoLaunch`, the unit parks at `NoLaunchScannedUntilUT`, the T- cell reads "not aligned"), and the scan resumes from the window end as the queried UT moves (one whole window per call while the scan start is below one window past the queried UT; windows are whole and aligned to the search start, so the pick does not depend on the chunking). Each launch stores the station's signed leftover in (-T/2, T/2] (`TryGetStationLeftoverSeconds`, positive = the ghost is late) for step 5. The station arrival hold (`ArrivalHoldPlanner.StationHoldReferenceUT`) aligns to the recorded arrival less the locked bias. The rebuild signature gains `SL:<pid>=<class>@<bias to 0.1 s>` for an on-rails station (`StationLockMemo`; `live` for a loaded one, whose elements move every frame). The StationMeeting line adds `lock= lockSource= lead= tolerance= leftover= noLaunchYet=` (and `lockReason=` for NoConstraint / MultipleStations / NoMeetingPoint), and `residualAccepted` now uses the locked bias. xUnit `StationPhaseBiasTests`, `DockBranchStationConstraintTests` (with a `bdock-recorded` cell: the dock names station 3620499050 at UT 8949.27, the live stack from the save's own orbit locks with bias -0.002 s, lead 1998.9 s capped at one period, tolerance 16.66 s). Not changed: the Missions window's own display extraction (basis label, drift amber) has no live source, so it does not see a dock-sourced constraint. Lanes whose pinned schedule numbers may move once flown on this build: `V18T-depot-route-ts-arrival` (its route backing mission emits `VesselOrbital(3620499050)` for the Depot: the `PhaseLock APPLIED`, `MissionLoopUnit` and `LoopRoute` lines pin phaseAnchor 22969.67 and cadence), `IR-5-mun-route-dispatch-delivery` (its Depot orbits the Mun, a body the mission enters, so its dock can lock it; it pins the cycle-0 fire); the rover route lanes (`IR-3`, `IR-6`, `IR-6T`, `LX-1`, `LX-2`) dock two rovers on the ground, so the target should read NotAnOrbit and keep today's unit (not checked by a flight); `LSD-0` keeps its regex (the lock tokens are appended). None re-flown yet.

Plan step 4, the recorder's foreign live anchor (built, not flown): when no in-tree anchor is in range, the active recorder anchors to a live vessel outside its tree (loaded, not the focus vessel, not a ghost or the drone, not debris / EVA / asteroid / flag, not landed / splashed / prelaunch, not a background member or a same-launch tree recording, and never a piece of this flight's own vessel; `Recording/ForeignAnchorSelection.cs`), picking the stock target's vessel, else the current foreign anchor, else the nearest, with the in-tree thresholds (enter 2300 m, exit 2500 m). The section is Relative with `anchorVesselId` = pid and no `anchorRecordingId`, both surfaces (`frames` against the live transform, `bodyFixedFrames`), and the recording gains an optional `FOREIGN_ANCHOR { pid guid name firstUT }` node (`Recording/ForeignAnchorList.cs`; additive, no format step; old recordings are never rewritten). Own split products (review finding 1 on PR #3151): a stage that just decoupled or a piece that just undocked has a fresh pid that is in neither the background map nor the tree until `CreateSplitBranch` runs in a later `Update`, while the anchor scan runs in the physics callback, so `ClassifyLiveVessel` refuses it through the recorder's `OwnSplitEvidence` whatever the callback order: `own-split-parts` (any of its parts was on the recorded vessel during this recorder's life; the lineage is refreshed on every anchor tick whose part count or vessel changed and only grows, and part persistentIds survive a decouple and an undock), `same-launch` (its launch guid equals a tree recording's, or the recorded vessel's directly or through an identity link row), `decouple-created` (`onPartDeCoupleNewVesselComplete` recorded it with an origin chain reaching the recorded vessel or a background member) and `split-pending` (a joint break the recorder saw or decouple-created vessels wait for the deferred split check; the current foreign anchor is exempt so a held approach does not flap). The FOREIGN_ANCHOR entry is noted when a foreign-anchored section persists at close (`NoteForeignAnchorIfSectionPersisted`, the identity of the candidate last stamped with that pid), so a section dropped as payload-free or as a seed-only transient leaves no entry. A lost anchor (unloaded, different launch) forces the exit to Absolute at Info; a false-alarm resume of a pid-only section starts Absolute (Info, no Warn). The background recorder is unchanged. Shape predicate `Trajectory/ForeignAnchorSection.IsForeignAnchored` (pid set, no anchor recording, no whole-recording `LoopAnchorVesselId`). Readers: non-loop playback (flight engine `IsForeignAnchoredRelativeDraw`, flight positioner world position and loop retire line, Space Center `ShouldUseKscBodyFixedPrimary`, map state vectors (anchor pid reported 0, so the non-loop live-pid audit holds), `RelativeAnchorResolver.UsesForeignAnchorBodyFixedFrames`) draws the section from its body-fixed frames like an Absolute approach, with no per-frame Warn; the mission readers (`MissionPeriodicity`, `StationMeetingDiagnostic`, the loop unit's station digest) take the guid from the entry; the optimizer keeps per split half the entries its sections name (`SplitAtSection`, not a frozen member), and the merge pass (`CommittedListOptimizer`, outside the frozen merge conditions) refuses a pair whose foreign-anchor sets differ (`ForeignAnchorsRefuseMerge` in `ChooseMergeCandidateIndex`, one Verbose `merge held for N pair(s) whose foreign anchors differ` summary per pass) and unions the absorbed row's entries after a merge or a split-piece fold (`UnionForeignAnchorsAfterOptimizationMerge`; also the captured-data append of a split branch). The frozen bodies `CanAutoMerge` and `MergeInto` and their pins in `SplitRulePins/unversioned-members.txt` are untouched (review finding 2 on PR #3151: a rule change is a new version, never an edit of a frozen body); both pass steps act only on a row that carries a FOREIGN_ANCHOR entry, which no row committed before step 4 does, so the rows-v1 to v4 pins hold unchanged. Equal sets compare pid and normalized guid, so a pair whose entries name the same pid with one guid unknown stays apart (conservative). Log lines: `[Anchor] RELATIVE mode entered: anchorRecordingId=(none) source=ForeignLive ... anchorVessel="..." anchorGuid=... pick=<rule> foreignCandidates=N`, `[Anchor] Foreign anchor noted: recordingId=... pid=...`. xUnit `ForeignAnchorRecorderTests` (selection, own split products: decouple in orbit and undock from the own tree, section stamp and the persist-time note, codec, sidecar, optimizer helpers), `ForeignAnchorMergePassTests` (the real optimization pass: different sets stay apart, equal sets merge and keep the entry, the control pair merges), `ForeignAnchorReaderTests` (one cell per branching reader, plus the `bdock-recorded` pin: the chaser's approach is all Absolute, LSD-0's `source=relative` is the post-undock piece `4af6cfd7` anchored to the station piece `37d0dc07` inside the tree, no FOREIGN_ANCHOR anywhere); in-game `ForeignAnchorSectionLive` (new category `ForeignAnchor`, FLIGHT, skips without a second loaded vessel within 2300 m; no lane runs it yet). BDOCK-1 pre-registers the two log lines as required and a report-only `foreignAnchors = { min = 1 }` structure window (new saveParse facet). Fixture: after a green BDOCK-1 flight on this build, harvest its produced save as `bdock-relative-recorded` (the LSD-1..5 host; `bdock-recorded` is kept as the old recording and never re-harvested). Step 5 reads the station-relative section against the live station.

Plan step 5, loop playback anchored to the live station (built, not flown): a station-locked mission unit carries a `LoopStationApproachPlan` (`Missions/StationApproachPlanBuilder.cs`, one Info `[StationApproach] MissionLoopUnit: ... station approach plan:` or `no station approach:` line per logged build): the docking member (the carrier, the parent of the earliest foreign Dock branch point whose target is the locked station, guid not conclusively different), the dock UT, the members that descend from the dock (the dock's children, their later chain pieces and their branch points' children, transitively), and the mode. LiveApproach when the carrier has a run of foreign-anchored Relative sections anchored to the station that reaches the dock (step 4's recordings; the recorder cuts one approach into pieces at a burn, so the run is the contiguous pieces back from the one that reaches the dock, gaps up to 1 s); the run's first start is the meeting instant E. TimingOnly otherwise (every recording before step 4, Q3); E is the dock. The flight engine (`Ghost/GhostPlaybackEngine.StationApproach.cs`, pure math in `Ghost/LoopStationAnchor.cs`) draws the carrier at a skewed recorded UT: LEAD, from the ramp start (E less the lock's lead stretch) to B = E - L, the skew rises by a smoothstep from 0 to L, the launch's stored leftover (`MissionRelaunchSchedule.TryGetStationLeftoverSeconds`; positive = drawn ahead), clamped so its peak rate stays under 5 percent (L <= 0.05 lead / 1.55, `LoopStationAnchor.MaxAbsorbableLeftoverSeconds`, which the lock's tolerance also reads; the rest is left to the hand-over); HAND-OVER, while u = loopUT + L is before H (the first recorded offset under 200 m over the run's frames, else the run's end; at least E + 20 s, at most the dock), position lerp and attitude slerp from the section's body-fixed sample to the live station pose applied to the recorded anchor-local offset, smoothstep weight; FINAL, weight 1 (the live station pose times the offset), with the skew returned to 0 by a smoothstep from C = H - L to the dock when the return stays under 0.9 of the recorded rate (else the skew is held: a positive leftover holds the docked pose, a negative one ends short). Position and velocity are continuous at every seam (zero smoothstep slopes at both ends; xUnit `LoopStationAnchorTests.HandOver_ContinuousAtBothEnds`). The section's body-fixed frames are drawn with the knob's frame shift less the skew, so they land at their recorded inertial positions of the drawn UT. Per section, `LoopStationAnchor.Decide` draws against the live station only when the section is foreign-anchored and its station resolves to a live vessel (`LiveStationIdentity`: the recorded guid, a guid linked to it, or the pid with a guid unknown on one side; see the re-keyed station fix below); otherwise the body-fixed frames, and a station lost mid-cycle keeps them for the rest of that cycle (Info `station lost mid-cycle:`). The station pose (decompile of KSP 1.12.5, risk R2): a packed vessel is moved by `OrbitDriver.updateFromParameters`, which sets only its position; its rotation is written only at `ProtoVessel.Load` and by the landed paths, so `transform.rotation` is read as is, and a packed station's position is read in doubles from its orbit (`referenceBody.position + orbit.getRelativePositionAtUT(now).xzy - rotation * localCoM`). TimingOnly draws the recorded Absolute path at the skewed clock; with a positive leftover the ship reaches the dock L seconds early and is hidden there (Q4). The dock end rule: the carrier logs `dock reached:` once per cycle (origin `skewed-clock` or `window-end`, the ghost-to-station distance, the recorded offset, the seam witness and the final stretch's step excess), and the after-dock members are not drawn while the live station exists (Verbose `after-dock hide:`). Units without a plan (every other loop, every single-recording loop) are byte-identical; the map, Tracking Station and Space Center draw the carrier's foreign section from its body-fixed frames (the map and Tracking Station at the approach's skewed clock since 2026-12-22, the Space Center at the plain loop clock), and hide what the engine hides (review follow-up E3 below). Log lines: `[StationApproach] stretch <old>-><new> member=#i ...`, `dock reached:`, `frame member=#i` (Verbose, rate limited), `section decision:` (Verbose, when the decision is not LiveAnchored). xUnit `LoopStationAnchorTests` (decision, skew, rate limit, hand-over end, seams, final, timing only, mid-cycle loss), `StationApproachPlanTests` (plan builder, the engine walking a cycle, the after-dock hide, the no-plan identity). Review fixes (2026-12-11, same branch): (1) the watch through the dock. A member the station approach rule hides (an after-dock member while the live station exists, a timing-only carrier docked early while the live station exists; `GhostPlaybackEngine.IsUnitMemberHiddenByStationApproach`) is not live for the loop unit's watch hand-off (`LogUnitTransitionIfChanged`'s live scan, the watched-rendering edge and the branch answer's `isLive`) nor a later row for the end of the watched line (`HasLaterSameVesselRow`'s exclusion, `IsWatchedUnitLineOver`'s `hiddenByStationApproach`), so a flight or far watch on the docking ship ends at the dock with the ordinary end hold instead of retargeting to an invisible merged ship (camera stuck); at the station dock the hold keeps the ship undrawn with the camera where it was last drawn (`IsWatchedLineEndAtStationDock`, line suffix ` end=station-dock`). With the station gone nothing is hidden and the hand-off follows the merged ship; a timing-only carrier then holds at its recorded dock spot to its window end instead of hiding early (which left a gap with no hand-off edge). (2) Past the section end: a hand-over or final frame between the approach section's end and the dock (a section may end up to 1 s early) is routed to the live-station draw (`TryResolveStationApproachTarget`, the body-fixed sample clamped into the shadow, the offset held at its last frame), so the ship no longer snaps off the port; not after a station lost this cycle. (3) The per-frame logs (`after-dock hide:`, `frame member=#`, the positioner's `section decision:`) build their text only when the limiter emits (`VerboseRateLimitedComposed`, cached keys), and the live identity check compares a guid parsed once per plan against `Vessel.id` (no per-frame `Guid.ToString()`; since the re-keyed station fix, a `LiveStationIdentity` kept per (pid, guid)). (4) The carrier runtime is keyed by recording id, so a committed-list insert or removal that shifts indices cannot hand a lost station or a dock line to another recording. xUnit `StationApproachPlanTests` (the watch through the dock near and far, LiveApproach and timing only, station live and gone; the engine draw of hand-over and final frames through the live-station positioning; a final frame past a section that ends 0.5 s before the dock stays on the port of a station moved 500 m; station lost falls back; the id-keyed runtime). Lanes `LSD-2-looped-dock-timing-only` (bdock-recorded, ghost under 1000 m from the live station at the dock) and `LSD-1-looped-dock-live-station` (re-pinned on the committed `bdock-relative-recorded`: tree 55111233, carrier be48cb1e, the chaser chain's last piece and the Dock's one parent, not the chain head 0f8785cf; the dock at 8851.55), never flown. In that fixture the station undocked after BDOCK-1's dock and came back as pid 3221171894 (guid 85ee72cc), joined to the recorded identity (pid 3620499050, guid 97813bb6) only by the save's VESSEL_NAMES `UndockReturn` link row `guid = 85ee72cc... to = 97813bb6...`. Re-keyed station (2026-12-11, same branch): the lock and the approach now find the live station through one rule, `Core/LiveStationIdentity.cs` (pure over an injectable live vessel set) behind `Ghost/LiveStationVessels.Find` (the `FlightGlobals.Vessels` scan, ghost map vessels and the drone skipped): the live vessel carrying the recorded guid on any pid, else one whose guid continues the recorded guid through a link row in either direction (`VesselLaunchIdentity.GuidsPositivelySameIdentity`; two guids that only share an ancestor stay apart), else the recorded pid when a guid is unknown on one side; a pid whose guid conclusively differs with no link is another launch. Users: `FlightGlobalsBodyInfo.ReadStationOrbit(pid, guid)` (the lock, the StationMeeting line and the `SL:` signature) and `TryGetVesselOrbit` (the extraction's rendezvous rule 2 and the dock period), and the positioner's `LoopStationAnchor.Decide` / `IsStationLive` / station pose (`ILoopStationLiveLookup.ResolveLiveStation`). `StationOrbitMatch.Classify` reads the guids with `GuidsConclusivelyDifferAllowingLinks`. The identity is kept per (pid, guid) per call site in a `LiveStationIdentityCache` (a dictionary keyed by the recorded pid and guid, capacity 1024, the least recently used half evicted past it, an identity re-created after an eviction logging its first outcome at Verbose; review fix: the first cut cleared a 32 / 8 entry list wholesale, so the shared `FlightGlobalsBodyInfo`, probed every frame by `MissionLoopUnitBuilder.BuildSignature` for every anchor of every looping mission and route, re-created and re-logged identities every frame in a save with more anchors than that): the guid is parsed once, the guids joined to it through the link rows, either direction, are read once per link-row version through `VesselLaunchIdentity.JoinedGuidsRule` (`VesselNameStore.GuidsJoinedToIdentity`; skipped while `LinkRowCount` is 0 and when a live vessel carries the recorded guid), so a live vessel is checked by Guid compare and HashSet lookup with no string allocation (review fix: the first cut formatted and checked each live guid through the link rule and cleared that cache at 256 live vessels), and Info `Live station identity: rule=Guid|Link|Pid|None recordedPid= recordedGuid= livePid= liveGuid= site=` is logged once per change (`[StationApproach]` site `flight-approach`, `[MissionPeriodicity]` site `station-orbit`). An all-zero recorded or live guid is unknown in both the resolver and `StationOrbitMatch.Classify` (`VesselLaunchIdentity.KnownGuidOrNull`, the reading `ReadLaunchGuid` and `GuidsPositivelySameIdentity` already give it). xUnit `LiveStationIdentityTests` (guid on a new pid, the fixture's link, the mirror direction, siblings apart, pid with a different guid and no link, unknown guids, ghost vessels, preference guid > link > pid, the log once per change, a link added later, the classification, 40 identities in rotation logging nothing on later rounds, the eviction and its Verbose re-creation, the joined guids read once per version and never without rows against 320 live guids, the joined set equal to `GuidsPositivelySameIdentity`, the all-zero guid agreement), `LoopStationAnchorTests.Decide_StationReKeyedByAnUndock_FollowsTheLink`, `StationApproachPlanTests.Engine_AfterDockMember_HiddenWhileTheStationReturnedByAnUndockIsLive`, and `DockBranchStationConstraintTests.BdockRelativeRecorded_UndockReturnedStation_LocksThroughTheLink` (the committed fixture: Gone with no link rows; with the save's VESSEL_NAMES loaded the lock finds 3221171894 by `Link` and locks, miss 2.4 m against a 523 m limit, bias -0.001 s, period 1998.9 s, tolerance 16.66 s). Open risks: events and FX play at the skewed UT (the skew is at most a few seconds against the station tolerance); the watch through the dock is unit-tested, not lane-tested; the frame shift with the skew is applied to the foreign section's body-fixed frames of a plan's carrier only (other units keep today's draw of those frames); the live station scan (`LiveStationVessels.Find`, one pass over `FlightGlobals.Vessels` like the `FindVesselByPid` it replaced) runs up to three times per carrier frame (decision, pose, measure).

Plan step 6, the invalidation (built, not flown): `Missions/StationLoopCancel.cs`, read by `MissionLoopUnitBuilder.TryBuildMissionUnit` right after the step 3 lock. When the lock reads the one station outside the mission `NotMatched` (class Gone, NotAnOrbit, OtherBody, or Moved past Q5's orbit-scaled limit; not the plan's flat 1000 m), the mission builds no unit: no ghost of its loop, nothing scheduled, the countdown reads "not aligned". Before step 6 such a mission kept an unlocked unit and looped at the recorded phase. Derived on every build (owner rulings V and Q2): no save key, `Mission.LoopPlayback` untouched, no committed row changed; the next build after the station matches again makes the unit again. The per-frame signature (`StationLockMemo.SignatureToken`, `pid=Class[@bias][~miss100]`) folds the class, and for any class but Match the miss rounded to 100 m, so a cancel or resume reaches the scene at once while a Match token stays the same as long as the reading stays Match (a loaded station's noise across a 100 m boundary would otherwise rebuild the unit and restart a live step 5 approach through `SetLoopUnits` -> `ResetStationApproachRuntime`); an on-rails station is classified once per change of its elements, a loaded one at most once per second of its orbit epoch (or every 60 calls), and an unchanged token is the same string (no per-frame allocation). Not cancelled: two or more outside vessels, none (unchanged), a route's backing mission (id suffix `-backing`, left to step 7; the Missions module may not name Logistics, so the suffix is pinned by `StationLoopCancelTests` against `RouteBackingMission.BuildMission`), and a meeting recorded on the ground (the carrier's section at the meeting is landed or splashed: a rover docking with a base reads NotAnOrbit by construction and would otherwise lose its loop). A cycle in flight does NOT finish on the old schedule (a deviation from the plan's wording): the unit leaves the set at the next build and the engine handles it as a loop turned off (members fall back to ordinary playback, the ghost is torn down, a loop-cycle watch exits through `ShouldExitWatchForLeftLoopUnit`, `SetLoopUnits` clears the step 5 approach state; xUnit `StationApproachPlanTests.Engine_UnitDroppedMidCycle_ForgetsTheApproachAndDoesNotThrow`); finishing the cycle would need the previous unit and the clock inside the pure builder and would let the Missions countdown and the Logistics clock read a unit the build refused. Player text: one screen message per transition naming what changed and how to get the loop back (since review follow-up E1's messaging, 2026-12-12: `Loop stopped: <station> was moved off the orbit <mission> docked with. Put it back on that orbit to resume.`, the speed, other-body, unstable-orbit and gone variants below) / `Loop resumed: <station> is back on the orbit <mission> docked with.`, posted at the transition or never: at most one per mission every 10 real seconds, and a transition inside that window is logged as suppressed and counts as announced, never posted on a later build (scene hosts rebuild only when the signature changes, so a held message would surface late, about something no longer happening); a station flickering across the limit posts none per frame; the transition memory is runtime only and cleared by every OnLoad (`StationLoopCancel.ResetForLoad`), so the first reading after a load seeds it without a message. While stopped, the Missions tab's summary hover carries the same cause and fix with "the mission" in place of its name (a distance move adds ` (it now passes X.X km away)`) in place of the generic "Not aligned" explanation (budgeted by `TooltipEchoBudgetTests.StationLoopCancelReason_FitsTheRecordingsStrip`). Logs (`[MissionPeriodicity]`): `Station loop seeded:`, `Station loop cancelled:`, `Station loop still cancelled, reading changed:`, `Station loop resumed:` (each rate-limited over the same 10 s, keyed by mission and new state, so the Missions window's per-frame rebuild against a loaded station at the limit does not log every frame while a real change prints at once), `Station loop screen message:` / `suppressed`. xUnit `StationLoopCancelTests` (including the `bdock-relative-recorded` tree `55111233`: the station as saved loops, the same station 20 km higher stops, back again resumes); mutation: removing the cancel reds 8 of its cells, a seed that announces reds the load cell, a message on every build reds 3. Lanes LSD-3 / LSD-4 were not built then: no seam moved a non-active vessel's orbit (`CheatTeleport op=orbit-direct` moves the active vessel only, to a circular equatorial orbit, and is recorded; `op=orbit` leaves the timeline), and none can put the station back on its recorded orbit for the resume half; a seam `SetVesselOrbit pid=... sma=...` (FLIGHT, non-active, on rails) would make both cheap. That seam now exists as `SetVesselOrbit pid=<pid> op=shift dSma=<m> [dInc=<deg>]` / `op=restore` (2026-12-19, branch `claude/seam-move-station`, todo LSD5-SEPRATRON-NO-PUSH); LSD-3 was built with it on 2026-12-22 (sequence step L4) and covers both plan lanes in one flight: `LSD-3-looped-dock-station-moved` (operator, `bdock-relative-recorded`, LSD-1's tree): the loop on, its next launch, the station 20 km up (`Station loop cancelled: ... class=Moved`, the stop message, no unit for 20 s), the station back (`Station loop resumed:`, the resume message, the unit and its approach plan again); never flown, first flight owed. There is no separate LSD-4.

Review follow-up E1 (BUILT 2026-12-12 on branch `looped-dock-speed-check`; speed limit 2 m/s by owner card 2026-12-12; stop message wording the owner's own): the full review of 2026-12-12 (finding E1) read that `StationOrbitMatch.Classify` judged only the miss distance, so a station that burned AT the meeting point (a boost after a real docking, a plane change there) still passed it and read Match. Owner ruling (V, 2026-12-12): such a station has moved too. Built: `StationMeetingPoint` carries the recorded STATION's velocity at the meeting instant in the stored frame of its position (`HasVelocity`, `InertialVelocity`, `VelocitySource`): a checkpoint's conic gives it exactly, samples give the coasting velocity between two samples lifted at their own UTs (`StationMeetingPointMath.TryCoastingVelocity`: chord less the point-mass gravity and its rate of change; no velocity from pairs more than 10 s apart, `MaxVelocitySampleSpanSeconds`), carried to the meeting instant on the conic it defines (`TryCarryOnConic`); `Classify` compares it with the live orbit's velocity at the pass instant of the nearest point and reads `Moved` (`MovedBySpeed`) above `StationMoveToleranceSpeedMetersPerSecond`, after the distance check; no velocity = distance alone. Where the velocity comes from (follow-up of the same day; the first cut took a Dock branch point's velocity from the docking ship, which carries the closing speed): a Relative section's own station samples (`SectionSamples`); for a Dock branch point the docked stack's first coasting samples after the dock (`DockedStack`, the dock's one child in the tree: the stack's velocity is the station's plus the chaser's mass share of the closing speed, a few cm/s; refused when its first section after the dock is a burn or starts more than 10 s later), else the station's own recording around the dock (`StationRecording`: another tree, same pid, not debris, covering the dock UT, guid not conclusively different), else none; never the docking ship's samples. Limit (owner ruling 2026-12-12 by card): a separate constant `StationMoveToleranceSpeedMetersPerSecond = 2.0`; the distance limit keeps the 0.4 m/s impulse (`StationMoveToleranceDeltaV`). Why 2 m/s: an undock push is about 1 m/s (LSD-1's station came back from its undock 1.26 m/s off its recorded speed), a real burn that moves a station is tens of m/s, so 2 m/s reads the undock as the same orbit and every deliberate burn as a move; the alternative is 0.4 m/s (one constant to change, and the LSD-1 relative cells then red). The measured difference is `StationOrbitMatchResult.SpeedDeltaMetersPerSecond`, appended as `speedDelta=` / `speedLimit=` / `speedFrom=` to the `StationMeeting:` line and to the `Station loop ...` / `Station route reading ...` lines. Fixture readings: LSD-2 (`bdock-recorded`) dock source `DockedStack` 0.087 m/s (stack `f049901e`); LSD-1 (`bdock-relative-recorded`) dock source `DockedStack` 0.152 m/s (stack `9e845284`), relative source `SectionSamples` 1.255 m/s (the undock push). The seven fixture cells the first cut redded are green with bounds on the reading (`DockBranchStationConstraintTests` x2, `LoopedDockFlightFixTests` Lsd1 x2, `LoopedDockLeadDerotationTests` Lsd1, `LoopedDockLoiterExtensionTests` Lsd1, `StationLoopCancelTests.BdockRelativeRecorded_*`). Messaging (owner request V 2026-12-12, clear words for why a loop or a supply route is paused): the loop stop message names the cause and the fix (`Loop stopped: <station> was moved off the orbit <mission> docked with. Put it back on that orbit to resume.`; `... now passes the point where <mission> docked at a different speed. Put it back on its old orbit to resume.`; `... now orbits another body. ...`; `... is no longer in a stable orbit. ...`; `... is gone. <mission> cannot loop without it.`; resumed: `Loop resumed: <station> is back on the orbit <mission> docked with.`; a meeting that was not a dock reads "met it on"), and the Missions hover carries the same words. A supply route held for its station (`RouteStationOrbitGate`) now posts one message into the hold and one out of it (`Supply route <route> paused: <station> was moved off the orbit the route was recorded to. Put it back to resume deliveries.`, the speed / other-body / unstable / gone variants, `Supply route <route> resumed: <station> is back on its recorded orbit.`) through `StationLoopCancel.ObserveRouteHold`, called from the loop route tick (`RouteOrchestrator.ProcessLoopRoute`) for routes with a station-backed unit only, with the loop's discipline: the first tick after a load or a pause seeds without a message (`ForgetRouteHold` when the route is not ghost-driving, `ResetForLoad`), at most one per route every 10 real seconds, a suppressed transition never posted later. The hold detail token gains `:speed` for a speed-only move (`stop-<i>-endpoint-station-off-orbit:Moved:speed`, read by `TryParseStationCause`; `IsStationOffOrbitHold` unchanged) and the Logistics hold text names the cause (five long and five compact clauses, catalog 73 -> 83). xUnit: `StationOrbitMatchTests` (a burn at the meeting point prograde 5 / 2.5 / -2.5 m/s, radial-out and normal 2.5 m/s read Moved with miss under 1 m, 1.5 / 0.3 / -1.26 m/s read Match, 1.99 / 2.01 straddle the limit, the distance limit keeps the impulse, the far-side 0.4 m/s burn reads Match by speed, the review's 5 deg plane change, eccentric and high orbits, phase shifts, no velocity falls back to the distance), `StationMeetingPointTests` (the coasting velocity, refusals, a checkpoint, Relative sections; the chaser's samples never give the velocity, the docked stack gives the station's for spans 0.04 to 9.5 s, stack refusals fall back to the station recording, a stack or station on rails gives the conic, `TryCarryOnConic`), `StationLoopCancelTests` (the player's words for every class, docked or met, the route hold into and out of once, never on the seed, a reload or pause seeds again, a route not held for its station never posts, a flicker inside the spacing is suppressed and never posted later, the speed flag in the detail and the text, `TryParseStationCause`), `TooltipEchoBudgetTests` (the standing reasons over every class, the station hold clauses fit the strip), `LogisticsClauseCatalogTests`. Mutation (StationLoopCancelTests): a seed that posts reds 3, a post on every held tick 1, no spacing 1, `ForgetRouteHold` a no-op 1, a hold that ignores the stop 1, a load that keeps the route memory 1, a loop cause that ignores the speed 1, a detail that drops the speed flag 1, no observe in the route tick 3; disabling the speed guard reds the speed cells. Lanes LSD-1 / LSD-2 and their regexes unchanged. Flown 2026-12-12 on PR #3172 (head 33c31f143, copy lease): `2026-12-12_1201` LSD-1 PASS attempt 1 (`Station loop seeded: ... class=Match miss=368m limit=518m ... speedDelta=1.26m/s speedLimit=2.00m/s speedFrom=SectionSamples`; dock 2.97 m, `maxSeamJump=0.15m`) and `2026-12-12_1208` LSD-2 PASS attempt 1 (dock 0.57 m); no `Loop stopped` / `Supply route` message in either. Gap: in flight LSD-2's lock reads its meeting from the in-tree station-relative pair (`lockSource=relative`) whose neighbouring shadow samples give no coasting velocity, so it logs `speedFrom=None` and only the distance check runs there (safe: no velocity means distance only); the dock branch point's DockedStack velocity (0.087 m/s in xUnit) is not used as a fallback for that source, so no lane yet exercises the speed check on a timing-only recording. MOOT since PR #3182 (read 2026-12-22): the Relative section's own samples now give the station a velocity there (`StationMeetingPointMath.TryRobustSampleVelocity`), so the same recording reads `source=relative speedFrom=SectionSamples` under the 2 m/s limit (`LoopedDockLoiterExtensionTests.Lsd2_TheLockReadsTheStationSpeed`; LSD-0 `2026-12-12_2322`, the same tree, logged it at 0.670 m/s). LSD-2's next flight should log it too. The `speedDelta=` token prints `n/a` without a unit.

Flight follow-up LSD-1 (FIXED 2026-12-11, branch `looped-dock-flightfix`, not flown): the first LSD-1 flight (host `bdock-relative-recorded`, tree `55111233`) read PARSEK-FAIL(expectations): the extraction rejected the tree with `multiple distinct vessel anchors (multi-rendezvous)`, so it was never station-locked and no approach plan was built. Cause: `MissionPeriodicity.ClassifyVesselOrbitalConstraint` merged two rendezvous anchors only on an equal pid. The tree meets one station under two identities: the chaser `be48cb1e` approaches the docked station (pid 3620499050, guid `97813bb6`, foreign Relative sections from UT 8486.43), and after the undock the station piece `de0a6f3a` (pid 3221171894, guid `85ee72cc`) carries a Relative section anchored on the mission's own ship (pid 1575386027), which the self rule reattributes to the piece's own identity. The undock wrote a link row `85ee72cc -> 97813bb6` (VESSEL_NAMES, UndockReturn), so they are one vessel. Fix: the merge reads `MissionPeriodicity.IsSameAnchorIdentity` (the same pid whose guids do not conclusively differ, or two guids joined by a link row through `VesselLaunchIdentity.GuidsPositivelySameIdentity`) and keeps the EARLIEST rendezvous's identity (one Verbose `vessel anchor merge:` line); `StationPhaseLock.IsSameStation` (the foreign-dock check behind MultipleStations) reads the same predicate, so a constraint on the piece and a dock on the station it left are one station too. The mission's own ship is still skipped by the self rule. Two vessels with no link stay two anchors (MultipleStations / multi-rendezvous unchanged). The loop Relative path's `relative-anchor-retired: callsite=PositionLoopGhost ... anchorPid=3620499050` line needs no identity resolver: that is the loop-ghost positioner (a per-recording loop or a unit's boundary-overlap secondary), which draws a foreign-anchored section from its body-fixed frames by design (the Verbose line names it, and `PositionLoopAtPlaybackUT` falls back to them the same frame); a loop unit's members render through `RenderInRangeGhost`, where the step 5 plan's hand-over and final stretches resolve the station through the identity-aware `TryPositionStationApproachSection`. With the lock in place the carrier draws through that route, so the line should not appear for it; if it appears once (one-shot per recording and anchor) for another loop ghost, it is harmless. xUnit `LoopedDockFlightFixTests` (`Lsd1_StationPieceLinkedToTheDockedStation_LocksWithALiveApproach`: over the real save with VESSEL_NAMES loaded, Locked, one VesselOrbital on pid 3620499050, LiveApproach, carrier `be48cb1e`, dock 8851.55; `Lsd1_WithoutTheLinkRow_TheTwoIdentitiesStayTwoAnchors`; `Lsd2_TheTimingOnlyTreeStillLocks`: TimingOnly, carrier `5157d655`, dock 8949.27; `IsSameAnchorIdentity_PidOrLinkJoinsAndUnlinkedVesselsStayApart`; `Classify_LinkedAnchors_MergeOnTheEarliestRendezvousIdentity` either entry order; `StationPhaseLock_ForeignDockOnTheLinkedStation_IsTheSameStation`). Mutation: a pid-only identity reds the LSD-1 lock cell and the identity cells; keeping the later identity reds the merge-order cell; a pid-only `IsSameStation` reds its cell. The LSD-1 re-flight should log `vessel anchor merge: pid=3221171894 and pid=3620499050 are one vessel through a link row; keeping the earlier pid=3620499050`, `ExtractConstraints: tree=55111233... support=Supported`, a `StationMeeting: ... lock=Locked` line, and its pinned `station approach plan: mode=LiveApproach station=3620499050 ... carrierId=be48cb1e... dock=8851.55` line.

Flight follow-up LSD-2 (FIXED 2026-12-11, branch `looped-dock-flightfix`, not flown): the first LSD-2 flight (host `bdock-recorded`, tree `8c677bba`) read PARSEK-FAIL(expectations): StartLoopPlayback reported relaunchUt=65039.35 (launch#0 k=3 d=9 residual=3.8s, station period 1997.26 s), its forward jump landed 15 s before it, and at UT 65024.64 the unit rebuilt and the first launch moved to 86588.77 (k=4 d=2 residual=5.0s, period 1997.24 s, `bias=-148.39s`), past the lane's warps; no ghost was drawn. The period re-read is not what moved it: over the real fixture at the flight's reading the 1997.26 -> 1997.24 re-read alone still picks the launch at 65039.35 (station residual 4.2 s, inside the 16.64 s tolerance), and with a first-fit search a launch every constraint still admits can only move EARLIER on a re-read (or take another rev shift at the same k), never later. The station's PHASE moved: the bias of -148.39 s is minus the jumped time modulo the period (8953.09 -> 65024.35 is about 56071 s; 56071 mod 1997.25 is about 148 s), and the same fixture with the station 148.39 s behind gives exactly the flight's second build (k=4 d=2 at 86588.77). Cause (`Controllers/TimeJumpManager.cs`, `ExecuteForwardJump`): it puts loaded vessels on rails, sets the UT and takes them off rails in one frame; no OrbitDriver UPDATE step runs between, so the loaded station unpacked at its pre-jump position and velocity (`Vessel.GoOffRails` and `Part.ResumeVelocity` read the cached `orbit.GetVel()`, decompiled) and its orbit was re-derived at the new UT: the jump set its phase back by the jumped time. A loaded station's rebuild token carries no bias, so the unit rebuilt only when the warp packed it. Fix, two parts: (1) the forward jump places each vessel it put on rails whose conic provably holds through the target UT on that orbit with `OrbitDriver.updateFromParameters`, then follows stock's teleport tail `FlightGlobals.PostOrbitSet` (decompiled): collision bypass, `FloatingOrigin.SetOffset` on the active vessel while packed, `OrbitPhysicsManager.CheckReferenceFrame`, `HoldVesselUnpack(10)`, `IgnoreGForces(20)` / `IgnoreSpeed(20)` on each placed vessel; a placed vessel is left to stock's own unpack after the hold, a kept one goes off rails at once as before, and with nothing placed the jump is unchanged (`Controllers/TimeJumpManager.ForwardJumpPlacement.cs`: pure gate `DecideForwardJumpPlacement`, pure step order `ForwardJumpStepsAfterPlacement`; design-mission-phasing-alignment.md, "A forward jump keeps the station's phase"). The gate: UPDATE mode; elliptic; apoapsis inside the SOI; periapsis above the air (airless: the surface); no rotating frame active and, for the active vessel, periapsis above the rotating-frame threshold (Zup follows the clock only at the next CBUpdate there; a low orbit under 100 km on Kerbin keeps the old re-phase); no possible encounter: the orbit's radius range misses every moon's SOI band, or the vessel's own computed patch reaches the target, and a computed patch ending in an encounter, escape or impact before the target refuses (a non-active station has no patched conic solver, and FINAL proves one period). Review fixes (2026-12-11, same branch): the first cut ran `UpdateOrbit` and then `GoOffRails` in the jump frame, which unpacked a placed vessel up to twice its semi-major axis from the floating origin (parts rounded to float spacing) and admitted hyperbolic, SOI-leaving and encounter orbits, whose single-conic step then ran its dominant-body check against bodies still at their pre-jump places. Verbose `Forward jump: placed pid=... on its orbit at the new UT` or `kept pid=... reason=...` per vessel, one summary, `floating origin moved to the active vessel` and `unpack held 10 fixed updates`; (2) the requested commitment, so a re-read never moves a launch the station still admits: a station-locked schedule keeps the launches the previous build resolved (`StationLaunchCommitment`, runtime only, cleared on every OnLoad, not used after a relaunch-spacing change; `MissionRelaunchSchedule.TryKeepCommittedLaunch`), each while it is on the new anchor grid at or after the search start and the station is within its tolerance at its (k, d), the strict search's own rule (a bounded-best launch is kept too); the first one that is not is released with every later one (Verbose `station lock commitment released:`). Over the fixture a 0.02 s period re-read alone moves the first launch at about one station phase in ten, most to a later window because the committed one crossed the tolerance edge (which the commitment does not hold, by design), a few to an earlier window (which it does: `ReReadThatAdmitsAnEarlierWindow_KeepsTheCommittedLaunch`, 86588.77 kept where a fresh build picks 21940.50). xUnit `LoopedDockFlightFixTests`: the fixture cells (`Lsd2_FlightPeriodReRead_KeepsTheCommittedLaunch`, `Lsd2_StationRePhasedByTheJump_ReleasesTheLaunch`, `ReReadThatAdmitsAnEarlierWindow_KeepsTheCommittedLaunch`, `LaunchCommitment_ClearedOnLoad`), the pure schedule cells at the flight's periods (`Pure_PeriodReReadThatAdmitsAnEarlierWindow_KeepsTheChosenLaunch`: 526137.99 kept where a fresh solve picks 116698.92; `Pure_StationPhaseMovedPastTheTolerance_ReleasesTheLaunch`; `Pure_BoundedBestLaunch_IsKeptWhileTheStationAdmitsIt`; `Commitment_ChangedRelaunchSpacing_IsNotUsed`) and the jump cells (the gate: `ForwardJump_LsdTwoStation_IsPlaced`, landed / under physics, hyperbolic, apoapsis beyond the SOI, escape / encounter / impact patches ending before the target, an encounter ending after it, a Mun-crossing orbit with and without a patch that reaches the target, maneuver and FINAL patches clear of the moons, sub-orbital and in-atmosphere, the rotating frame, non-finite facts; the step order: `ForwardJump_StepsWithNothingPlaced_AreTodaysOffRailsOnly`, `ForwardJump_StepsWithAVesselPlaced_FollowStocksPostOrbitSet`; source gates `ForwardJump_PlacesBetweenTheClockMoveAndTheStepPlan` and `ForwardJump_StepRunner_MapsEachStepToItsStockCall`; mutation-checked: the origin step dropped from the plan, the `SetOffset` call dropped from the runner and the SOI gate dropped each red one cell). Not proven in game: the jump placement is a stock-API change only a flight can show (the LSD-2 re-flight), and so is the timing change for the other forward-jump callers (a placed vessel now unpacks about 10 physics ticks after the jump, through stock's unpack, instead of in the jump frame). The re-flight should log `Forward jump: placed pid=3620499050 ... on its orbit at the new UT` at the StartLoopPlayback jump, then at the warp's pack rebuild a `StationMeeting: ... bias=` near 0 (not -148) with `firstLaunchUT=65039.35`, `station lock window: launch#0 k=3 d=9 residual=...s kept (committed by the previous build)` (rate limited) and no `station lock commitment released: launch#0` line, and the pinned TimingOnly plan / stretch / dock / after-dock lines (the dock near relaunchUt=65039.35 + 25797, after the launch's nine extra parking revs: see the re-flight follow-up below). If the placement does not hold the phase, the release line names the launch and the launch still moves (the lane's pin stays right; the defect would be in the jump).

Flight follow-up, the re-flights of 874219eba (FIXED 2026-12-11, branch `looped-dock-flightfix`, specs re-pinned, not re-flown): both fixes above held in flight (LSD-2 kept `launch#0 k=3 d=9 ... kept (committed by the previous build)`; LSD-1 merged the anchors, locked and built its LiveApproach plan, carrier be48cb1e, meeting 8648.61, dock 8851.55), and both lanes still read PARSEK-FAIL(expectations), only on the rows after Lead: the last WarpToUT stopped with the carrier still in the lead stretch, its loop clock about one parking orbit behind `relaunchUt + (recorded UT - span start)` (LSD-2 loopUT 7114.09 against 9030.9 at relaunchUt+8640; LSD-1 6952.55 against 8869.85 at relaunchUt+8480). Cause, not a Parsek defect: the phasing knob's loiter extension (`MissionRelaunchSchedule.BuildTimingEntry`, `Missions/MissionPeriodicity.cs`; applied by `GhostPlaybackLogic.ComputeScheduledSpanLoopFrame` -> `ApplyLoiterExtensionToPhase`, `Ghost/GhostPlaybackLogic.SpanClock.cs`). The station-locked launch chose d extra parking revs (LSD-2 d=9, LSD-1 d=3; T_park 1915.86 s), so the clock plays the last recorded parking rev (LSD-2 [5225.93, 7141.79), LSD-1 [5662.38, 7578.25)) d more times; the lag is d * T_park from that rev on (one rev at the flights' stops, which fell inside the first wrap) and the dock comes at relaunchUt + 25800.93 (LSD-2) and + 14209.11 (LSD-1). That wait is intended: the station leftover is scored with `d * T_park` (`ComputeStationLeftoverSeconds`), and over the fixtures the live station's phase against the skewed ghost is 0.00 s at the LSD-2 dock and within 0.06 s at the LSD-1 meeting (the flights' 3.8 s / -5.7 s residuals are the leftover the skew absorbs, not a parking orbit). The specs' warps were seeded on the plain offset; they are re-pinned with the derivation in their headers (LSD-2: 100x to +12900 and +25770, 10x to +25810; LSD-1: 100x to +13980, 10x to +14220). Two defects the extension exposed are fixed: (1) the approach frame read the recorded loopUT, so a lead ramp inside the wrapped rev (LSD-1's rampStart 6649.67) ran on every pass and its skew snapped back to 0 at each wrap (about 2.6 s, some 6 km on the parking orbit, three times a cycle; the flight's `None->Lead ... loopUT=6650.44` was the second pass), and a timing-only lead spanning the wrap (LSD-2) jumped about 1 s at each wrap; the frame now reads the launch's own timeline (`GhostPlaybackLogic.LoopApproachTimeline`, `ResolveLaunchApproachTimeline`, `ComputeStationApproachFrame`; `LoopStationAnchor` stays out of the type knot on plain instants, `ComputeFrameOnAxis`), so the approach runs once, on the pass that meets the station, the drawn UT maps back through the clock's wrap and the body-fixed shift follows it (`LoopStationApproachFrame.WrapSeconds`); (2) every unit rebuild (`SetLoopUnits` with a new set) cleared the carrier's stretch runtime, so LSD-2 went None->Lead again at three rebuilds in one cycle (one after `station lock commitment released: launch#1`); a rebuild now keeps the runtime of a carrier whose plan draws the same approach (`LoopStationApproachPlan.IsSameApproach`: carrier, station, mode, dock branch point, section and recorded instants), drops the rest (Verbose `unit set replaced: kept N station approach runtime(s) ..., dropped M`), and a kept runtime whose cycle launch moved resets at the next frame (`StationApproachRuntime.IsCycleOf`). A reset mid-lead only re-logged the stretch; mid-hand-over or mid-final it forgot a station lost this cycle (the live blend came back) and the seam witness. xUnit `LoopedDockLoiterExtensionTests` (both fixtures: the timing, the clock at the flights' stops, one stretch sequence per cycle walked in 0.25 s steps with no skew step and wraps of whole revs only, the station phase at the dock and the meeting), `LoopStationAnchorTests.Timeline_*`, `StationApproachPlanTests.IsSameApproach_*`, `Runtime_IsCycleOf_*`, `Engine_RebuildWith*`, `Engine_KeptRuntimeOfAnotherLaunch_*`. Mutation: the recorded axis in place of the timeline reds both fixture cells; a reset on every rebuild reds the three rebuild cells; a cycle-only check reds the launch cell. The re-flights should log (relative to relaunchUt) LSD-2 `stretch None->Lead` early in the cycle and `dock reached: ... origin=skewed-clock` near +25797.4, LSD-1 `None->Lead` at +12007.24, `Lead->HandOver` at +14011.91, `HandOver->Final` at +14031.91 and `dock reached: ... origin=window-end` at +14209.11, then `after-dock hide:` lines, with no `stretch None->` line after a mid-cycle rebuild.

Plan step 7, the Logistics read side (built, not flown): a supply route whose backing flight docked with one station outside its tree stops running while that station is off the orbit the flight recorded, and runs again by itself at the first dock crossing after it is back (Q2). Where the meeting point comes from: the backing mission's own loop-unit build, the one the route clock (`RouteOrchestrator.ResolveLoopUnit`, every tick, before the crossing check) and the render hosts already run. `StationPhaseLock.Apply` reads the foreign Dock branch point (the route's recorded dock) or a foreign-anchored Relative section, `StationMeetingPoint` and `StationOrbitMatch.Classify` against the live station, and `StationLoopCancel.Observe` keeps the verdict for a `-backing` id in a runtime map (`StationLoopReading`: not matched, class, miss in 100 m, station pid / guid / name; the same verdict as the cancel, a ground meeting is never not matched; cleared by `ResetForLoad`; one Info `Station route reading seeded:` per mission after a load, then `Station route reading changed:` rate-limited per mission and state). Logistics only reads it (`Logistics/RouteStationOrbitGate.cs`: the reading's station must be one of the route's orbital stops, same pid with a guid that does not conclusively differ, links allowed, or the same identity through a link row): no orbit math in Logistics, no new `IRouteRuntimeEnvironment` member. The backing mission stays exempt from the step 6 cancel (decision): the route's clock must keep its unit so every crossing while the station is off is consumed as a held run (SkippedCycles, cycle index snapped); a cancelled unit would leave the crossings unconsumed and the owed-crossing detector would fire a delivery with no ghost on the resume, and the countdown and the hold reason need the unit too. The block: `RouteDispatchEvaluator.CheckEligibility` step 5b answers the existing `EndpointLost` with detail `stop-<i>-endpoint-station-off-orbit:<Class>` (class only, never the miss), after the endpoint resolves and before the cargo checks. On the loop path that is the existing blocked crossing: no dispatch, no origin debit, no delivery, no RouteEndpointLost row (the loop path writes one only for a loss at delivery time; the legacy non-loop path has no backing mission and so no reading), no status change (no Broken tint, nothing for the player to Re-scan), one RouteHeld row per hold episode and reason (`TryEmitRouteHeldRow`'s dedupe), and the check runs only at a dock crossing, so a flicker between crossings writes nothing; the next eligible crossing clears the hold and runs. Logistics has no money: no ledger row in any case. The ghost: `RouteGhostDriverSelector` leaves the route's backing mission out of the render union while it is blocked (Verbose rate-limited `ghost hidden:` line, `skippedByStation=` in the summary). The text: the hold clauses `DestinationStationOffOrbit` ("destination station is no longer on the orbit this route was recorded to - deliveries resume when it is back") and the compact `station off its recorded orbit`, chosen in `DescribeHold` / `CompactHold` before the generic lost-endpoint text; the Logistics window shows it in the existing Status cell and hover as soon as the reading says so (`ApplyStationOffOrbitHold`, a standing `Held: ...` line until a crossing records the dated one). No new UI, no screen message for a route. Step 3 interaction: a backing mission already gets the phase lock since step 3 (dock-sourced; V18T and IR-5 are the lanes named there); step 7 changes no timing. Not covered: the route candidate list (the ORIGIN station is covered since 2026-12-12, next paragraph) (a candidate has no backing mission, so no reading; building one per candidate would be a new live read). After a load the selector has no reading until the first build of the backing mission (the same frame's render build or the next route tick), so the ghost may show for that frame. xUnit `StationLoopCancelTests` (partial `StationLoopCancelTests.Route.cs`: the reading per class, EndpointLost with the reason for Moved / Gone / NotAnOrbit / OtherBody, the stop match (other pid, other launch, surface stop, not a loop route, second stop), the ground meeting, `ResetForLoad`, the real loop crossing (three held crossings with a flicker between: no debit, no delivery, no RouteEndpointLost, two RouteHeld rows for two reasons, status Active, no ledger row; resumes on Match with one dispatch and one delivery), a matched station dispatching, the ghost hidden and shown, the hold text); `LogisticsClauseCatalogTests` pins 73 hold clauses. Mutation: removing the eligibility gate reds 6 cells, the ghost hide 1, the hold text 1, the miss in the detail 6, a ground meeting read as not matched 1, a surface stop matched 1, a reading kept across a load 1. Lane LSD-5 not built for the reason LSD-3 / LSD-4 were not: no seam moves a non-active vessel's orbit.

Plan step 7, the origin half (BUILT 2026-12-12 on branch `claude/route-start-station-hold`, owner ruling V 2026-12-12 "Pause it too, build now"; xUnit, not flown): a supply route that STARTS docked at an orbital station (a Stop start, `RouteTrimChoice`, todo ROUTE-LOOP-TRIM; or an older mid-tree docked origin) pauses while that start station is off the orbit it was on at the recorded undock, and resumes by itself when it is back, with the stop hold's text and messages. The route hands its origin to the backing mission as runtime-only fields (`Mission.RouteOriginStationPid` / `Guid` / `RouteOriginUndockUT`, never saved; set by `RouteBackingMission.BuildMission` when `HasOrbitalOriginStation`: not KSC, not a harvest, not a surface origin, `RecordedOriginUndockUT` > 0). The same loop-unit build then reads the origin beside the destination lock, changing no timing (`Missions/StationOriginLock.cs`): the meeting point is the tree's Undock branch point nearest the recorded undock (within 1 s, `FindOriginUndock`), its position the undock parent (the docked stack), its velocity from the station piece after the undock (same anchor identity, not debris), else the stack around it (new `StationMeetingOrigin.OriginUndock`, read by the existing `TryFromDockBranchPoint` math); no undock = no meeting point = never held. `StationLoopCancel` keeps it in its own runtime map (`ObserveRouteBackingOrigin`, `TryGetRouteBackingOriginReading`; `Station route origin reading seeded|changed:` lines; cleared by `ResetForLoad`; lifetime in `scripts/arch/lifetimes.toml`), the unit signature folds it (`SO:<pid>=<class>`, memo key `<missionId>|origin`) so a class change rebuilds the unit and re-reads it. Logistics: `RouteStationOrbitGate.TryGetHold` checks the origin first, then the stops, and answers detail `origin-endpoint-station-off-orbit:<Class>` (`:speed` after `Moved` for a speed-only move); eligibility step 5b, the ghost selector (`ghost hidden: ... origin`), the Status cell and `ObserveHold` all read it, so a route whose start and destination stations are both off reads the origin. Text: six long and six compact `Origin*` clauses (`LogisticsHoldClauses`, catalog 83 -> 95; e.g. "origin station was moved off the orbit this route was recorded to - deliveries resume when it is back on it", compact "origin moved off its orbit"). Messages: the existing paused / resumed messages, naming the start station (`Supply route <route> paused: <station> was moved off the orbit the route was recorded to. Put it back to resume deliveries.` / `Supply route <route> resumed: <station> is back on its recorded orbit.`); the resume names the station the hold named (`HeldStationName`). The hold memory also keeps which kind of hold it is (`HeldForOrigin`; `StationLoopCancel.TryGetRouteHoldKind`), and a hold whose reading of THAT kind is gone ends without a message (`RouteStationOrbitGate.ShouldForgetHoldSilently`; the origin reading counts only while the route still `HasOrbitalOriginStation`): review 2026-12-13 found an origin-station route held for its destination posting "resumed" when its backing flight stopped meeting the destination (the origin reading always exists once built), and a route held for its depot and re-trimmed to the Default start posting "resumed: <depot> is back" from the stale origin reading; a build whose backing mission has no origin station now drops that reading (`StationLoopCancel.ForgetRouteBackingOrigin`, Verbose `Station route origin reading: ... reading dropped`). No new message, no new UI. xUnit `StationLoopCancelTests.RouteOrigin.cs` (only a route starting docked at an orbital station reads it; every class holds with the origin token; back on orbit resumes; a KSC / surface origin is unaffected; origin + destination both off is held by the origin; ghost hidden; signature fold; the undock picker; `ResetForLoad`; token spelling; hold text per class; one message into and out of the hold; a held loop crossing; a destination hold whose reading is dropped and an origin hold whose route is re-trimmed to the Default start forget without a message, a depot that comes back still resumes), `TooltipEchoBudgetTests` (the origin clauses fit the strip), `LogisticsClauseCatalogTests` (95). Lane `LSD-5-route-start-station-moved` (operator, stock-minimal, AUTHORED 2026-12-13 on branch `claude/route-trim-lanes-2`, never flown): no seam moves a non-active vessel's orbit, so the start station carries its own push, a Sepratron on Station A of the new host `station-pair-lko` that the lane fires through a seam `PartAction button=activate pid=<station>` after activating a mid-tree docked origin route recorded by the new mission `station_pair_dock`; it gates the origin reading turning `class=Moved`, the paused message and the blocked crossing `reason=origin-endpoint-station-off-orbit:Moved` with its `RouteHeld` row, and forbids any run after the activation. The first flight is owed.

Seam follow-up, the first green LSD-1 flight (FIXED 2026-12-11, PR #3164; re-flown green `2026-12-11_2348`: seamJump 0.11 m, maxSeamJump 0.23 m, lead closing 132 km -> 297 m, dock 2.97 m): the lane passed, but its log showed the lead drifting from 132 km to about 1064 km from the live station (`frame member=#21 stretch=Lead loopUT=8639.59 ... distance=1064352.71m`) and the hand-over then jumping 1065 km onto it (`stretch Lead->HandOver ... seamJump=1064971.78m distance=349.13m`, `dock reached: ... maxSeamJump=1064971.78m`), with `RELATIVE section missing anchorRecordingId: recordingId=be48cb1e... sectionIndex=14` (also 15, 16; 4 lines plus suppressed=584). Cause: in the lead the carrier's foreign-anchored sections are drawn from their body-fixed shadow through the engine's body-fixed-primary route (`GhostPlaybackEngine.TryPositionRelativeSectionAtPlaybackUT` -> `TryPositionBodyFixedPrimary` -> `IGhostPositioner.TryPositionFromBodyFixedPrimary`, `Controllers/ParsekFlightGhostPositioner.BodyFixedPrimary.cs`), and that positioner entry never opened the M4b knob ambient (`activeBodyFixedShiftSeconds` stayed 0; only `InterpolateAndPosition`, `PositionAtPoint`, `PositionLoop` and the station approach positioner set it from `state.bodyFixedShiftSeconds`), so `InterpolateAndPosition`'s longitude shift (`ParsekFlightGhostPositioner.Points.cs`, `ResolveAnchoredBodyFixedShiftSeconds`) read 0 while the engine had stamped the frame shift (knob 3 x 1915.87 s plus the 5.73 s skew = 5753.35 s, 96 deg of Kerbin's turn, about 1064 km at the parking radius). The Absolute points and the conics before section 14 were already right, and the hand-over positioner set the ambient itself, which is why the jump came exactly at the hand-over. Fix: the body-fixed-primary entry opens the stamped shift and restores the caller's in its `finally` (the station approach positioner's own set is dropped); the same route also serves parent-anchored debris and controlled children and the anchor-retired fallback, so in any loop with a loiter extension a stage dropped after the extended parking rev (or any foreign-anchored section) now stays beside its parent instead of the knob's turn away (an ordinary non-docking loop had the same error on this path). Two more on the same route: section 16's shadow ends 0.12 s before section 17 starts (the recorder starts a section's samples at the previous one's last sample), right before the meeting, so the last lead frame could find no shadow and retire; a foreign-anchored UT past its own section's shadow is now drawn from the neighbouring foreign section on the same station whose shadow covers it (`GhostPlaybackEngine.ResolveForeignAnchoredShadowSectionIndex`); and `TryGetRelativeSectionAtUT` no longer warns `missing anchorRecordingId` for a foreign-anchored section (pid only by design; a pid-less legacy section still warns). Headless over the fixture (xUnit `LoopedDockLeadDerotationTests`, the cycle walked in 0.2 s frames, conics inertial at the drawn UT, body-fixed samples at the drawn UT's longitude less the frame shift, against the live station piece's own orbit): the unshifted draw reproduces the flight (lead end 1064.62 km, seam 1064.97 km, hand-over start 0.35 km); the derotated draw closes the lead from 132.44 km to at most 2.20 km over its last 150 s and 0.35 km at the meeting, with a hand-over seam under 5 m. Also `ForeignShadowSection_GapAtASectionEnd_IsDrawnFromTheNextSectionsShadow`, `TryGetRelativeSectionAtUT_ForeignAnchoredSection_DoesNotWarnMissingAnchorRecording` and the source gate `BodyFixedPrimaryEntry_OpensTheStampedFrameShiftAndRestoresIt`. Mutation: the entry not opening the shift reds the gate; a frame shift without the skew reds the fixture walk; no neighbour shadow reds the walk and the gap cell; the warn on foreign sections reds the warn cell. LSD-2 (timing only, `bdock-recorded`) does not move: its carrier is all Absolute, its debris shadows end by UT 444 (before the extension, knob 0) and its after-dock member is hidden. LSD-1 now gates `maxSeamJump=` under 5000 m on its `dock reached` line; the re-flight should log the lead's `frame` distances falling to a few hundred metres, `Lead->HandOver ... seamJump=` of a few metres, distance about 350 m, and no `missing anchorRecordingId` line. Not fixed here, filed: LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED.

Review follow-up, fable review of 2026-12-12 (FIXED 2026-12-12, PR #3168; LSD-1 and LSD-2 re-flown green `2026-12-12_0416` / `_0423`, dock 2.99 m and 0.60 m): four findings, each checked in code first. (R1) `StationApproachPlanBuilder.FindApproachSection` took the LAST station-relative section, so on LSD-1's carrier (four pieces 8486.43..8638.75, ..8646.95, ..8648.61, ..8851.55, cut at a braking burn) the plan met at 8648.61 with the station 97 m away: the 2250 m -> 97 m closing ran in the lead's skewed recorded points, never against the live station, while the lock had measured its lead from 8486.43. The plan now meets at the run's first piece (`FindApproachRun`, plan fields `SectionIndex` / `LastSectionIndex`, plan line `section=14..17`), the hand-over end reads the run's frames (`LoopStationAnchor.CollectRunFrames`), and the engine route (`TryResolveStationApproachTarget`, the piece under the UT) and the positioner (`TryResolveRunBodyFixedSample`, `TryInterpolateRunOffset`, linear across a gap between two pieces' frames) read across every piece, including piece 16's last 0.12 s its own frames do not cover; a short piece (one sample, no shadow) no longer refuses the plan when the run carries frames and a shadow. LSD-1 now: lead from relaunchUt+11845.06, hand-over +13849.72, final +13995.38, dock +14209.11 (its first warp re-pinned +13980 -> +13820; re-flight owed). (R2) The schedule tolerance was `min(3 deg, 0.05 lead)` while the skew absorbs only `0.05 lead / 1.55`, so a leftover between the two was admitted and left to the hand-over; both now read `LoopStationAnchor.MaxAbsorbableLeftoverSeconds` (floor 1 s kept), and the lock's lead is cut at the docking member's own window start (`StationPhaseLock.ClipLeadToCarrierWindow`), where the ramp is cut too (every caller of the lead: the tolerance and the plan's ramp). LSD-1 / LSD-2 keep their launches (lead about 2000 s, absorbable 64.5 s against a 16 s 3-degree bound). (D4) The plan matched the dock and the sections by pid / guid equality while the lock is link-aware, so a station re-keyed by an undock locked and then found no dock; both now use the lock's rule (`StationPhaseLock.IsSameStation`, `MissionPeriodicity.IsSameAnchorIdentity` per section). (E4) Real: `StationLoopCancel.ResetForLoad` clears the route readings on every OnLoad, but an in-session load keeps the routes (only a Cold load reloads them, `LoadReconcilePolicy.DecideRoutes`) and their cached loop unit, so the route tick's cache hit observed nothing and a dock crossing before the next host render build read no reading and ran (xUnit: four origin debits without the fix). The route loop-unit cache now keys on `StationLoopCancel.ReadingsEpoch` (bumped by every clear) and rebuilds once after a load (`reason=station-readings-reset`), which reads the station again before the crossing check. xUnit `StationApproachPlanTests.Plan_SplitApproach_*`, `Plan_RunStopsAtAGapOrAnotherAnchor`, `Plan_ReKeyedStation_*`, `LockLead_IsCutAtTheDockingMembersWindow`, `RunReaders_*`, `ApproachTarget_ResolvesThePieceOfTheRun`, `SplitApproach_HandOverAndFinal_*`, `StationPhaseBiasTests.Tolerance_NeverExceedsTheLeftoverTheLeadSkewAbsorbs`, `LoopedDockFlightFixTests.Lsd1_ApproachRun_MeetsAtTheFirstPieceAndReadsAcrossThePieces` (the fixture: meeting 8486.43, pieces 14 to 17, offset continuous across the seams), the re-pinned `LoopedDockLeadDerotationTests` and `LoopedDockLoiterExtensionTests` cells, `StationLoopCancelTests.LoopCrossing_AfterAnInSessionLoad_*` (the live cached resolve over the dock fixture). Mutation: the run walk-back removed reds five cells; the epoch check removed reds the load cell on the deliveries. Residuals, not fixed: a lead under 31 s keeps the 1 s tolerance floor above what its skew absorbs; the knob's loiter cuts can shorten the drawn lead against the recorded one. Clean review of the fixes (2026-12-12, nothing blocking), follow-ups on the same branch: the run walk does not add a piece that starts at or before the carrier's window start, so a recording that begins mid-approach keeps its later pieces and a lead stretch instead of being refused (`StationApproachPlanTests.Plan_CarrierStartingMidApproach_RunKeepsThePiecesInsideItsWindow`); the scene station query keys its per-frame readings on the cached `LiveStationIdentity` (no boxing). Fixed 2026-12-22 (sequence step L4): when the lock's meeting falls outside the carrier's window (before it: an earlier pass by an earlier chain piece, or a run piece on a re-keyed pid the pid-only `StationMeetingDiagnostic` search misses; after it: a later piece), `StationPhaseLock.ClipLeadToCarrierWindow` kept the unclipped lead, so the tolerance could exceed what the carrier's shorter ramp absorbs; the lead is now cut at the carrier's own meeting (its approach run's start, else the dock). `StationApproachPlanTests.LockLead_MeetingOutsideTheDockingMembersWindow_IsCutAtItsOwnMeeting` reds without it. A mission whose own ramp is shorter than its lead gets a tighter tolerance, so its first launch can move to a better one; LSD-1's and LSD-2's launches are unchanged. Not changed: a run re-anchored onto the destination station (`StationApproachPlanBuilder.TryBuildReanchoredRun`) keeps its own ramp of a third of the run while the tolerance is read from the dock; the hand-over closes the rest and route timing is the ladder's. Still open from that review: the ghost selector and Logistics window can read a held route as not held for the frame or two between a load and the route's first resolve.
Review follow-up E3 (FIXED 2026-12-12, PR #3168; after-dock hide seen in LSD-1 and LSD-2 flight logs 2026-12-12, map dump not flown): the full review of 2026-12-12 (`looped-station-docking/fable-review-2026-12-12.md`, finding E3) read that the after-dock hide (Q4: the ghost docks and disappears) lived only in the flight 3D engine: the map surfaces resolve a loop member through `GhostPlaybackLogic.ResolveTrackingStationSampleUT` (the ghost map vessel's create / refresh / state-vector passes, the icon placement pass and its carrier decision, the flight map and Tracking Station markers, the polyline Driver through `ResolveTrackingStationSampleFrame`), and the Space Center through its own `DecideUnitMemberRender` call in `ParsekKSC.UpdateUnitMemberKsc`; neither read `StationApproach`, so after the dock the merged ship and the return flight were drawn as a second station on the map and in the Tracking Station (confirmed by reading: the grep found `IsHiddenAfterDock` read only in `GhostPlaybackEngine.StationApproach.cs`). Fix: the engine's rule is lifted into one pure predicate, `GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(unit, member, currentUT, spanLoopUT, IStationApproachLiveQuery)` (`Ghost/GhostPlaybackLogic.StationApproachHide.cs`: a member after the dock while the live station exists, or a timing-only carrier docked early while it exists; none on an overlapping unit or a unit with no plan; the live query is asked only for a member the rule would hide). The engine's own `IsUnitMemberHiddenByStationApproach` and its after-dock hide delegate to it with the engine as the query (its one read per frame through the positioner); `ResolveTrackingStationSampleUT` asks it right after the fall extension, before the descent branch, and reports `renderHidden` (the out-of-window path every map surface already follows: no ghost map vessel created, an existing one kept hidden, the icon `LoopHidden`, no marker, no polyline); `UpdateUnitMemberKsc` asks it after its fall handling and tears the member's ghost down. Both read `GhostPlaybackLogic.SceneStationApproachLiveQuery`, the shared `SceneStationLiveQuery` (`Ghost/LiveStationVessels.cs`: `LoopStationAnchor.DecideIdentity` over `LiveStationVessels.Find`, the positioner's rule, guid / link / pid, ghost map vessels and the drone skipped; one reading per station per frame UT; site `scene-hide` on the identity line). Reads only, changes nothing. Verbose rate-limited `[StationApproach] scene station hide: member=#i (after the dock|timing-only carrier docked early) cycle= loopUT= station pid= is live`. xUnit `StationApproachPlanTests` (SceneHide partial: the predicate live / gone, carrier and unknown members asking nothing, no plan inert, the timing-only carrier; the map seam hidden while live and drawn when gone, the carrier and unplanned units unchanged; the engine and the scene query agreeing over both plan modes, both station states, four loop UTs and both members; source gates on the map seam's order, the Space Center host and the engine's delegation); mutation: inverting the seam's plan guard reds the two map seam cells. The architecture knot grows by the scene query (470 -> 471, first cut 471 -> 437; `test_archview` re-pinned). The docking ship's clock (FIXED 2026-12-22, sequence step L4): `ResolveTrackingStationSampleUT` drew the docking member at the plain loop clock, so its map icon, marker, line head and ghost map vessel reached the recorded dock with the live station still the launch's leftover away (3.34 s, about 7.5 km, on LSD-2's fixture; 5.66 s, about 13 km, on LSD-1's), and stayed there after the 3D ghost had docked. It now returns the flight's approach frame UT for the docking member (`GhostPlaybackLogic.ResolveStationApproachMapUT`: the same `LoopStationAnchor.ComputeFrameOnAxis` over the same loiter timeline, hidden once docked while the station is live, the timing-only and live-approach rules alike), and `ComputeUnitMemberBodyFixedShiftSeconds` turns the ground-fixed samples by the same skew. The skew is quantized to 0.25 s (`StationApproachMapStepSeconds`), so the epoch shift does not move every frame; the old obstacle (an orbit re-seed per frame) is not real, because a loop member's orbit is already re-applied on every lifecycle tick. Rendering reads only: no schedule, unit or game state changes, and a unit without a station plan is unchanged. xUnit `LoopedDockLoiterExtensionTests.MapClock_TheShipMeetsTheLiveStation` (both committed fixtures: the ship's station phase at the dock is within the step), `StationApproachPlanTests.MapSeam_LiveApproachCarrier_*`, `MapSeam_CarrierBodyFixedShift_IsTheSkewTurnedBack`; without the fix they red on 3.345 s and 5.664 s. Accepted: the map still draws the foreign section's body-fixed frames through the last stretch, so the icon can sit up to the station's own miss (at most Q5's limit, about 500 m in low orbit, under an icon's width) from the 3D ghost; the Space Center host keeps the plain clock (it draws only near the KSC, where no station is); debris synced to the docking ship keeps the plain clock. Not flown: a map-geometry dump on LSD-1 after the dock should show no marker or ghost map vessel for the after-dock members.

Next: the flights. Owed for steps 1 and 2: the in-game `StationMeetingPointLive` cell (meeting point and live pass of a real station) and the first LSD-0 flight; once it reads green, record the line's numbers here. LSD-0 flew green `2026-12-12_2322` on main 26b589ce69: `source=relative station=3620499050 foreignDocks=1 class=Match miss=0.0m limit=522.7m bias=0.00s constraint=emitted phaseLocked=True residualAccepted=3.86s residualLive=3.86s speedDelta=0.670m/s speedFrom=SectionSamples lock=Locked`. The review note on PR #3145 (Classify compared guids with `GuidsConclusivelyDiffer`, not the links variant, so a station re-keyed through a link read Gone) is answered by the re-keyed station fix in the step 5 paragraph: Classify reads `GuidsConclusivelyDifferAllowingLinks`, and the live read finds the station through the link.

Leftovers read 2026-12-22 (sequence step L4). Fixed: the map clock of the docking ship (E3 paragraph) and the lock's lead when the meeting lies outside the docking member's window (the 2026-12-12 review paragraph). Moot: LSD-2's `speedFrom=None` (E1 paragraph); the in-game `StationMeetingPointLive` cell (LSD-0, LSD-1 and LSD-2 read the same line from a live station, and the xUnit cells read it from the two committed fixtures); LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED (built the same day, step L2). Accepted, no change: a lead under 31 s keeps the 1 s tolerance floor above what its skew absorbs, and the knob's loiter cuts can shorten the drawn lead against the recorded one (both leave a remainder of about a second or a few, inside the owner's Q1 line-up, and the hand-over closes it on a recording with a station-relative approach); the ghost selector and the Logistics window can read a held route as not held for the frame or two between a load and the route's first resolve (nothing is dispatched in it: the crossing check rebuilds first, finding E4). Owed, flights only: LSD-3's first; LSD-1 with a map-geometry dump just before and after its dock (the docking ship's icon on the station, then no marker or ghost map vessel); LSD-2 for `speedFrom=SectionSamples`.

---

## PROFILE-SECTION-EDGE-UNKNOWN-ORBIT: a Mission Profile section starts late when the burn that opens it is followed by another burn before any time warp [OPEN: four lanes on split rule version 4]

- All code is built, and B13, B46, BDOCK-1, B14, B11, B5, B6, B15, V3C, RF-21 and B7 (`2026-12-13_1116`) are green on it.
- Left: CS-6 flew green 2026-12-22. KSS-1 flew 2026-12-23 (`2026-12-23_1318`): its count held, and its one red, a booster that survived its fall and came back as real debris (design 13.1), was the lane's own check, now corrected. Fly CS-5 again (count 17 to 18; `2026-12-22_2136` was red on the count alone) and CS-7 (window 49-55, longhaul) on stock-tree; the specs exist, no code first. A red is most likely a count pin to measure again. The same flights are owed for the 2026-12-22 parachute and warp-step changes.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## LIVE-GHOST-REENTRY-FX-NO-VIEWER-2026-11-23: the reentry glow of a real flown recording cannot be checked in flight, because no lane can place a viewer near a replayed descent [FILED 2026-11-23 from the test-gap list, batch 4; BLOCKED, category built (branch `b4-eva`); test gap, low]

New FLIGHT category `LiveGhostReentryFx` (`LiveGhostReentryFx.cs` pure, xUnit in
`GhostKerbalVisibilityTests`): for 8 s it re-derives each live ghost's raw reentry intensity from
its interpolated body, altitude and surface velocity and fails when a ghost hot enough to glow
stays unlit for 30 frames and 1 s. No lane runs it: a B4 or LAY-1 descent replays far beyond the
300 km watch range of any FLIGHT viewer the seam can place, and the seam has no handle for the
descent UT (`ListHandles` gives `ut` only for rewind points). Unblock with a viewer placed near
the descent (a spawn-at-orbit verb) or a descent-UT handle. Ghost sound does not apply mid-descent
(no engine runs).

---

## ABANDONED-STAGE-MANY-BOOSTERS-COST: the cost of many abandoned boosters at once is not measured [FILED 2026-11-18 (review edge case "Many staged boosters"); OPEN]

Each background vessel refreshes its cache (a full tail guess) every 5 s, now with the moon-band search and the peaks scan. One measurement on a many-booster craft (frame time and the refresh summary counts) settles it.

---

## ABANDONED-STAGE-LANES-OWED: lanes still to author for the abandoned-stage work [FILED 2026-11-21; OPEN: the crash-contradiction lane; ASR-8 AUTHORED AND LIVE-PROVEN 2026-11-22, branch `asr8-armed-chute`]

- ASR-8 (armed chutes: a stage whose chutes are staged but still armed at the commit crashes, Q10b, while a craft that opens them in range lands): AUTHORED 2026-11-22 as `ASR-8-armed-chute-stage-falls-drag-free` on the new by-construction host `gs1-armed-chute-drop` (`harness/tools/build_gs1_armed_chute_drop.py`: the GS1 Auto-Chute Booster at rest 62 km above the pad, far above the 0.04 atm opening line). Seam only: arm all seven chutes (two `PartAction chute` presses, observed `chute:state=ACTIVE` through the new chute reading of the press answer), decouple the probe-cored booster, a 5 s 1x dwell, ExitToSpaceCenter; both halves must fall drag-free to the ground (Destroyed, crew dead, no chute verdict, no canopy event). LIVE-PROVEN 2026-11-22: `2026-11-22_1150` and `2026-11-22_1154` PASS attempt 1 (automation DLL 9f5e7a52), every chute observed ACTIVE, both halves Destroyed with one predicted segment, tail 116-121 s, end altitude 34 m, Valentina dead, no chute verdict; flight 1 had no dwell and lost the split's RewindPoint (RP-QUICKSAVE-LOST-ON-IMMEDIATE-SCENE-EXIT). The open-chute side is ASR-2 (scene exit) and ASR-7 (in-flight commit). The "stock then opens them in range and lands" half is the crash-contradiction lane below, still owed.
- A predicted-crash stage that stock keeps and that lands intact in physics range ends Landed (the crash reconciler's live proof): not authored.
- Done: the Q4c / `predictedTouchdown` re-pins (95e2ac6db), the Q14 re-pins (3d15a4b96 / a8b167775: ASR-2, RF-1, RF-C1, RF-L2, RB-4, RB-5, RF-4, QL-7), ASR-6 (TS Fly takeover), ASR-7 (touchdown kept after an in-flight commit, stock-held stamp) and ASR-9 (escape -> Sun final orbit, fixture `kerbin-escape-probe-stack`), all live-proven 2026-11-22 (ASR-FINAL-FLIGHT-2026-11-21); status in `docs/dev/autotest-status.md`.

---

## PLANET-MOD-SUPPORT-PRIORITY: support planet packs, other star systems and interstellar engines, in a ranked order [FILED 2026-12-16 from the owner's request (analyse which body mods, other star systems and interstellar play Parsek could support); SAVED FOR LATER ANALYSIS by the owner 2026-12-16 ("Nothing now" on the scope card, then a PR to keep the list for later analysis); RESUMED 2026-12-21, calendar mods BUILT (rank 2) and Outer Planets Mod (rank 1) both flown green 2026-12-22; mods, medium]

What: the ranked list is `docs/dev/plans/planet-mod-support-priority.md` (code reading only, nothing
flown). Top of the list: add-on planet packs (Outer Planets Mod and the like, measure only), ~~calendar
mods (Kronometer, RSS DateTimeFormatter)~~ (done, below), RSS alone with KSC Switcher, then GPP and rescales. Bottom: interstellar engines that change
an orbit while on rails (PersistentThrust, Alcubierre warp), which break the on-rails recording model.
Ghost solar panels and smoke lighting read `Planetarium.fetch.Sun`, wrong in another star system.

~~Calendar mods~~ DONE 2026-12-22 (owner go 2026-12-21): `ModdedCalendarTests`, and in game with Kronometer
1.12.0.2 in OPM-1 (category `ModdedCalendar`, run `2026-12-22_0139`): dates, durations and Warp to
time agree with the text the game itself prints, on the lengths Kronometer ships (stock's), on ten-hour
days and on fractional lengths:
- `ParsekTimeFormat.Calendar` (`Core/GameCalendar.cs`) reads `KSPUtil.dateTimeFormatter`'s Minute, Hour,
  Day and Year on every call. Stock's own formatter reads as the two fixed stock calendars; a mod's
  that throws, or whose lengths are not positive and ordered, reads as the stock calendar the player's
  setting picks, with one `[Calendar]` Warn. Consumers: every `ParsekTimeFormat` text, route interval
  typing, loop periods, the time filter presets, the rewatch, Log and far-watch clocks, the Profile's
  durations. Hour and minute lengths are followed too, so a duration agrees with the date beside it.
- Warp to time checks its target against the game's own printed date and corrects it
  (`WarpToTimeMath.MatchPrintedDate`), because the interface has whole seconds only while a pack can
  count in fractions, or number its first year otherwise. A print that is not year, day, hour and
  minute (a calendar with months or real dates) leaves the plain sum: Year 1 / Day 1 is UT 0.
- The Timeline, Kerbals, Missions, Log, Route History and Profile windows rebuild their cached text
  when the calendar changes. No saved field depends on it: routes and loops store seconds. The Warp to
  time boxes are remembered as typed (Year, Day, Hour, Minute) and mean the date in today's calendar.
- Left fixed on purpose: `ParsekStartMoment`, `SplitRuleV4`, `EscapeTrajectoryTerminal`.
  `CareerStartSnapshot`'s "first day" follows the calendar, as it did for Kerbin and Earth.
- Closed by the owner's ruling of 2026-12-22 (MISSION-CLOCK-YEARS-DAYS): the Profile's and the Log's
  times and durations, and the rewatch clock, count in the game's calendar, stock's or a mod's.
- OPEN: read what RSS DateTimeFormatter prints.

Next step: the owner reviews and reorders the list; then the small fixes (the Sun reads, the
remaining "Kerbin" fallbacks).

RANK 1 FLOWN GREEN 2026-12-22 (owner approval 2026-12-21; harness and tests only, no product change).
OPM-1 `2026-12-22_0139` PASS attempt 1: replays in orbit of Sarnus, Urlum and Eeloo stand on their recorded
orbits on the map, in the Tracking Station, under a far watch and (Sarnus) in a Mission Rewatch, and the
preset's radii and orbits match the mod's bodies. FW-5, a stock Mun far watch, is green on the same
install (`2026-12-22_0149`). Not flown: a recording made around a body of the pack. Built: install profile `modded-planets`, preset `outer-planets`,
in-game category `OuterPlanetsReplay`, lane `OPM-1-outer-planets-replays`. The Outer Planets Mod 2.2.12
pin installs `OPM` and `CTTP`; the zip's `Nereid` folder is an optional extra and stays out. Code audit for Outer Planets Mod, found and NOT fixed (rows and stored
points only, no wrong placement of a replay found):
- `SplitRuleV4.BodyOf` / `IsParentOf` (`Recording/SplitRuleV4.Facts.cs` 134, 256) read a frozen stock table, so a
  burn around a body of the pack reads `unknown-side` and is never cut: a capture, an aerobraking and a
  landing burn at Duna are each cut, the same flight at Urlum is not. An SOI change into or out of
  such a body does not count either, contrary to design 3.1.
- The same table keeps Eeloo as a planet of the Sun: an Eeloo departure to Sarnus is cut where the
  departure to its stock parent is held (`G1a`), and an orbit around the Sun that crosses stock Eeloo's
  place reads as meeting Eeloo (a Sun burn is cut, a Kerbin departure reads `G1:Eeloo`). A fix is a new
  rule version.
---

## MP-HOST-FILTERED-SKIP: a neutral skip reason for an entry its host leaves out, `HostFiltered` [BUILT 2026-12-22, branch `mp/r3w-01-host-filtered-skip`; multiplayer R3W-01; no player-visible change, no host sets it until R3W-09]

`GhostPlaybackSkipReason.HostFiltered = 20` (token `host-filtered`): the engine counts the skip and
destroys a live ghost in the slot, and reports nothing about the flight. `PlaybackDisabled` could not
serve: it is the player hiding a ghost and still reports the hidden past-end completion. The enum is
never saved; 20 was free on main (d3bea0520) and on `multiplayer` (9f2caeade).

The frame summary line prints `hostFiltered=N` only when N is not 0, so the committed-recording host's
line keeps its exact text. There is no per-entry cause in the flags: `skipReasonDetail`, which the plan
names, was removed with PLAYBACK-ZERO-GHOST-SPIKES-1207 because nothing read it. The filtering lane logs
its own cause when its decision changes (R3W-07).

Gate: `GhostPlaybackSkipReasonTests` (its `EveryReason_HasADistinctValueAndToken` also reds when a merge
of main puts a second member on 20).

## MP-R0B-P2C: the playback engine writes its diagnostics through a sink and reads a shareable spawn budget [FILED 2026-11-16 by the multiplayer plan `docs/dev/plans/multiplayer/r0b-prep-playback.md`, prerefactor P2c (tasks P2c-01 to P2c-04); single-player behavior unchanged; architecture work, no defect]

So a second `GhostPlaybackEngine` can later run beside the player's own, the engine stops
writing the static `DiagnosticsState` and its spawn throttle reads a budget object two engines
can share. Close this entry when P2c-01 and P2c-04 have both landed.

- ~~P2c-01~~ (`LoopSyncParentIdx` read-only on `IPlaybackTrajectory`): done 2026-11-16, branch
  `mp/p2c-01-loop-sync-readonly`. The interface declares only the getter; `Recording` keeps its
  setter for `CommittedListOptimizer`, the one production writer.
- ~~P2c-02~~ (health counters through `IGhostPlaybackDiagnosticsSink`): done 2026-11-16, branch
  `mp/p2c-02-engine-diagnostics-sink`. The six `DiagnosticsState.health` increments moved
  verbatim into `GlobalGhostPlaybackDiagnosticsSink`, which the one-argument engine constructor
  builds per engine; `GhostPlaybackEngineDiagnosticsSourceGateTests` keeps the counters out of
  `GhostPlaybackEngine*.cs`. Owed: in-game `Diagnostics` category on lane H27 (nightly).
- ~~P2c-03~~ (frame budget, history and threshold through the sink): done 2026-11-16, branch
  `mp/p2c-03-engine-diagnostics-budget`. The sink gained `ClearPlaybackBudget`,
  `PublishPlaybackBudget`, `AppendPlaybackFrame` and `CheckPlaybackBudgetThreshold`; the global
  bodies are the three early-return resets, the six `DiagnosticsState.playbackBudget` writes, the
  `playbackFrameHistory` append and the `DiagnosticsComputation` threshold call, verbatim and in
  the same order. The source gate now forbids every `DiagnosticsState.` and
  `DiagnosticsComputation.` token in `GhostPlaybackEngine*.cs` and pins the publish, append,
  check order. The two P2c-02 destroy tests now stub the Unity resource teardown (they threw
  `SecurityException` on the Windows test host). Owed: in-game `Diagnostics` on lane H27.
- ~~P2c-04~~ (`GhostSpawnFrameBudget`): done 2026-11-16, branch `mp/p2c-04-spawn-budget`. The
  per-frame spawn cap is now a `GhostSpawnFrameBudget` object (`Used`, `MaxPerFrame`, `Consume`,
  `ResetForFrame`). A third engine constructor takes an optional shared budget; the existing two
  chain to it with null, so the single-player engine builds and owns its budget and resets it in
  `ResetPerFramePlaybackCounters` as before, while a budget passed in is never reset by an engine
  (its owner, R3W-09, resets it once per frame). `frameSpawnCount` stays the engine's own count for
  its frame log lines; the throttle line prints the budget's numbers with unchanged text. Tests:
  `GhostSpawnFrameBudgetTests`. In-game `GhostPlayback` (lane S1.4) passed on 2026-12-22; owed:
  `GhostLifecycle` (LT-5).

## ~~RACE-0-ALT-PIN-FROM-ONE-FLIGHT~~: RACE-0's confirming flight read PARSEK-FAIL on a launch-site altitude window sized from one flight [FILED 2026-11-17 from run `2026-11-17_0317` (PC, scratch build ca454c963, PARSEK-FAIL(expectation)). FIXED 2026-11-17, branch `mp/t-07c-race-0-widen-alt-windows`; harness spec only, not a Parsek defect; third flight `2026-11-17_0340` PASS; low]

The one failing row was `listhandles sites launchSite index=4 name='Crater_Launch_Site' ...
alt=169\.(7[8-9]|8[0-7])[0-9]`: the flight read `alt=169.751`, the first flight `2026-11-17_0035`
read 169.834. Every other row matched. Cause: the RACE-0 windows were pinned from that one first
flight with about +-0.05 m on the altitude, and the stock values of the two flights differ by a
few centimetres. Stock fills each spawn point's cache (`src=cache`) in `LaunchSite.SpawnPoint.SetSpawnPointLatLonAlt`,
called from `PQSCity.Orientate` / `PQSCity2.Orientate`, as `body.GetLatLonAlt` of the spawn
point's float32 `Transform.position`; Orientate writes the site's `localPosition` as a float32
vector about 600 km long (step 0.0625 m) under the rotating body, so each value carries a few
float32 roundings whose sum depends on the body's rotation at that instant (up to about 0.15 m).
Measured between the two flights: altitude up to 0.083 m (Crater), ground position up to 0.10 m
(the space center's longitude). The terrain heights (PQS height in double at fixed lat / lon)
were byte-identical.

Fix: every `alt=` window (spaceCenter and the eleven spawn points) is now the midpoint of the two
flights +-0.30 m, snapped outward to the centimetre; the GlacierLake and MahiMahi longitude
windows (1e-4 deg there is only 0.30 m / 0.68 m on the ground) are the midpoint +-0.5 m on the
ground. Every other lat / lon window kept its pin (margin to both flights at least 3.8 times their
spread and 0.33 m on the ground); the terrain rows are unchanged. Checked offline through
`hlib.evaluate_expectations` with both flights' lines: both PASS (the old spec reproduced the PC's
one red row on 0317); every altitude row moved 1 m either way, both widened longitudes moved 1 m on
the ground, a renamed site and two sites trading places all red, 60 of 60 mutations.

Third flight (PC, same install and build as 0317): `2026-11-17_0340` PASS attempt 1, 52 s
(`flight_efficiency.py` total 45 s: boot 24.4 s, seam steps 6.1 s, post-quit tail 9.3 s). It read
every site value byte-identical to 0317. So two boots of one provisioned install did NOT move the
values; only 0035 (an earlier provisioning, another build) differs from them. The float32 chain
above explains the size of the difference, but "moves between boots" is not what was observed, and
what changed between 0035 and the later pair is not established. Open question, no action owed: if
a later flight on a new provisioning reads a third set of values, record it here.

## MP-P2A-PLAYBACK-CATALOG, P2a-06 as built: the production anchor world-frame resolver reads the catalog [DONE 2026-11-16, branch `mp/p2a-06-anchor-world-frame-catalog`; refactor, no product change; part of MP-P2A-PLAYBACK-CATALOG below]

`ProductionAnchorWorldFrameResolver` (`Source/Parsek/Rendering/`) holds an `IPlaybackCatalog`
from a trailing optional parameter of its one modelled-world constructor (null reads
`RecordingPlaybackCatalog.Own`; the parameterless constructor and both construction sites,
`AnchorPropagator` and `RenderSessionState`, pass nothing). The relative-boundary context
builder takes the focus tree from `catalog.TryFindFocusTree(rec.RecordingId, rec.TreeId, ...)`
(the L4 order: committed trees, then pending, id-or-containment) and the pending tree from
`catalog.PendingTree`; the private `TryFindFocusTree(Recording)` copy is deleted. Proof: two
fake-catalog cells in `ProductionAnchorWorldFrameResolverTests` (a tree only the catalog holds
resolves; a tree only the store holds fails `focus-tree-missing`). Owed on the PC: in-game
`MapRender`, lane S1.7 (`GhostMap`, S1.6 and H44, passed on 2026-12-22).

## MP-P2B-PLAYBACK-LANE: the per-engine ghost playback state moves off `ParsekFlight`, so a second engine for rivals can run beside the player's own [FILED 2026-12-22 for the multiplayer prerefactor P2b (`docs/dev/plans/multiplayer/r0b-prep-playback.md`, P2b-01 to P2b-10). DONE 2026-12-22, lanes owed: P2b-02 to P2b-06 on branch `mp/p2b-02-playback-lane`, P2b-07 and P2b-08 on `mp/p2b-07-lane-late-update`, P2b-09 and P2b-10 on `mp/p2b-09-lane-resets`; refactor, no product change]

`ParsekFlightPlaybackLane` (`Source/Parsek/Controllers/`, reached as `ParsekFlight.Lane`) holds what
one playback engine positions its ghosts with:

- P2b-02: the seven log-once sets (`loggedOrbitSegments`, `loggedOrbitRotationSegments`,
  `loggedRelativeStart`, `loggedRecordedRelativeStart`, `loggedRelativeBodyFixedPrimaryStart`,
  `loggedAnchorNotFound`, `unknownFrameTagWarned`).
- P2b-03: the orbit cache and its twin `orbitCacheSources` (same keys), which move together: a cache
  entry is only reused while its own source elements match.
- P2b-04: `GhostPosEntry`, the entry list, `AddOrReplaceGhostPosEntry`, the two re-apply frame stamps,
  and `ShortRecordingId` from the positioner. The compiled lane then names neither `ParsekFlight`
  nor the positioner, which keeps it out of the semantic residue (`scripts/arch/test_semantic.py`).
  `GhostPosMode` and `RelativeAnchorPoseSnapshot` stay nested in `ParsekFlight`.
- P2b-05: `cachedLoopUnits`, the one set the engine, the positioner and the map readers share
  (`ParsekFlight.CurrentCachedLoopUnits` forwards it). `builtLoopUnits` stays on the playback host.
- P2b-06: `ParsekFlightGhostPositioner(host, lane, catalog)` holds its lane as a field, and every
  `host.Lane.` read in it became `lane.`; the proof adds
  `--alias-field Parsek.ParsekFlightGhostPositioner::lane=host`.
- P2b-07: the late-update re-apply and the terrain clamp take the lane, and the re-apply also the
  positioner built on that lane (its attitude seams, catalog and log-once sets decide the pose, so
  another engine's entries must not go through `ParsekFlight.Positioner`). The attitude seam ease
  (`AttitudeSeams`, was on the playback host) moves to the lane: it follows one watched ghost and
  caches coast plans by recording id. The two late-update in-game categories (`GhostReapplyFrame`,
  `ChainTipBlockedGhost`) already fly in LT-5.
- P2b-08: the positioner's watch and ghost reads go through the lane: `Watch` (`IGhostLaneWatch`: the
  watched ghost's anchor for the render distance, the watched ghost object for the attitude hand-off,
  and the zone rendering with its watch cutoff and protection) and `GhostWorlds`
  (`IGhostWorldLookup`: a ghost's position by recording id, for the trace). `ParsekFlight` implements
  both for its own lane. The positioner now reads nothing but `Log` from its host.
- P2b-09: the recording catalog (`IPlaybackCatalog`) is the lane's `Catalog`: the own lane is built with
  `RecordingPlaybackCatalog.Own`, the positioner reads `lane.Catalog` and takes no catalog of its own,
  and the playback host's Re-Fly anchor candidates read `host.Lane.Catalog`. A lane has no default
  catalog, so a second engine cannot fall back to the player's timeline by leaving it out.
- P2b-10: the lane owns its resets. `ClearForTeardown(reason)` (scene teardown,
  `DestroyAllTimelineGhosts`) drops the orbit cache and the seven log-once sets,
  `ClearIndexKeyedState(reason, index)` (a committed recording removed or inserted, the manual
  preview's stop) the orbit cache and the two orbit sets, `ClearOrbitCache()` is the lane half of
  `Positioner.ClearOrbitPlaybackCaches()`. The first two log one line. No reset touches the position
  entries, the loop units or the attitude seams, as before: the first two are renewed every frame and
  the seams prune themselves. Kept as it was: `loggedRelativeStart` and `loggedAnchorNotFound` are
  built from a recording index too but are not dropped when the list shifts, so one diagnostic line can
  be missing or repeated after an optimizer cut. `ParsekFlightPlaybackLaneTests` holds each reset to its members, a
  second lane to keeping everything, and a new lane member to being in a reset or named as kept.

Proof per step: `scripts/refactor/il_compare.py --fold Parsek.ParsekFlight=Parsek.ParsekFlightPlaybackLane`
reports no moved-body difference; P2b-07 replaces field reads with parameters, which no fold covers,
so its bodies are compared with those reads normalized to one token, and so are P2b-09's; P2b-10
changes only the bodies at the clear sites. Lanes are owed once for the whole series, after P2b-10
(section 6.4 of the plan).

## MP-P2A-PLAYBACK-CATALOG: playback looks recordings up by id through one port, so a second playback lane can answer from its own data [FILED 2026-11-16 for the multiplayer prerefactor P2a (`docs/dev/plans/multiplayer/r0b-prep-playback.md`, P2a-01 to P2a-07). DONE 2026-12-22, all six tasks built: P2a-05 (branch `mp/p2a-05-anchor-resolver-catalog`), P2a-03 done (branch `mp/p2a-03-positioner-catalog`), P2a-04 done (branch `mp/p2a-04-tail-lift-catalog`), P2a-06 done (branch `mp/p2a-06-anchor-world-frame-catalog`), P2a-07 done (branch `mp/p2a-07-map-state-vectors-catalog`), P2a-02 done (branch `mp/p2a-02-engine-catalog`); refactor, no product change]

`IPlaybackCatalog` and its own-timeline `RecordingPlaybackCatalog.Own` (both in
`Source/Parsek/Recording/`) carry each lookup family as a named variant that keeps its search
order. P2a-05 added the pending read, the focus-tree lookup and the
trees-then-pending-then-list recording lookup, and routed `RecordedRelativeAnchorPoseResolver`
through them (trailing optional catalog; null reads `Own`). Proof: `RecordingPlaybackCatalogTests`
(truth table, plus a sweep that drives verbatim copies of the deleted resolver lookups and the
catalog over the same 14 fixtures), fake-catalog cells in
`RecordedRelativeAnchorPoseResolverTests`. In-game `GhostMap` (lane H44)
and `Pipeline-Anchor` (H11) passed on 2026-12-22. P2a-03 added the committed-first containment tree lookup
(`TryFindTreeHolding`, `CatalogTreeOrder.CommittedFirstContainsKey`) and the committed-list
recording scope (`CatalogRecordingScope.CommittedListOnly`), and routed the flight positioner
through them: a `catalog` field from a trailing optional constructor parameter (null reads `Own`),
the relative-anchor focus tree, the Trace-Sep parent lookup, and the pending tree of
`BuildFlightRelativeAnchorResolverContext` (now a catalog parameter). Proof: truth-table rows and
sweeps against verbatim copies of the replaced lookups, a fake-catalog positioner cell. Owed on
the PC: in-game `PlaybackFidelity`, lanes LT-1 and H36 (H11 passed on 2026-12-22). P2a-04
routed the tail-lift recording lookup (`ParsekFlightGhostPositioner.ResolveRecordingById`)
through `CommittedListOnly` inside its try/catch; `ResolveTailLiftPlan` and
`ParsekFlight.ResolveEffectiveAltitudeWithTailLift` take a trailing optional catalog (null reads
`Own`) and the positioner's three tail-lift calls pass its own. The preview fallback and the
plan caches (keyed by recording id, shared by every catalog) are unchanged, and the tail-lift
file left the ERS allowlist (its last raw read moved into the catalog). Proof: a sweep of the
production lookup against a verbatim copy of the removed walk over 16 fixtures, fake-catalog
plan cells and a source gate on the three calls in `FlightRecorderTerrainTests`. In-game
`GhostPlayback`, lane S1.4, passed on 2026-12-22. P2a-02 (last) is below.

## MP-P2A-PLAYBACK-CATALOG, P2a-02 as built: the ghost playback engine reads the catalog [DONE 2026-12-22, branch `mp/p2a-02-engine-catalog`; refactor, no product change; closes MP-P2A-PLAYBACK-CATALOG above]

`GhostPlaybackEngine` holds an `IPlaybackCatalog` from a fourth constructor the others chain to
with `RecordingPlaybackCatalog.Own`. The loop-anchored debris chain takes its tree from
`TryFindTreeHolding(id, CatalogTreeOrder.PendingFirstNonNull, ...)` (pending tree first, then the
committed trees, a non-null value under the id), and the two private lookups in
`GhostPlaybackEngine.SectionPositioning.cs` are deleted. The static coverage helpers around it take
a trailing optional catalog (null reads `Own`, which is what the KSC, map and watch callers want);
every engine instance call and the flight positioner's four calls pass their own.

Three reads of the player's committed trees by tree id stay outside the catalog
(`GhostPlaybackLogic.GetNozzleGlowSplitParent`, `GetHeldDismountTree` / `GetSeatDismountParent`,
`IsCommittedTreeActiveRecording`). The engine reaches the first two for any trajectory at spawn, but
only through `ResolveNozzleGlowHistoryRecording`, which answers null for a trajectory that is no
`Recording`; the others take a `Recording` from the player's own committed list. A rival flight is
no `Recording` (plan R3W-02), so it gets the no-tree answer. A type that made another timeline's
flight a `Recording` would have to revisit them, and `RecordingChainQueries.GetChainPredecessor`
beside them.

Proof: truth-table rows and a 16-fixture sweep against a verbatim copy of the deleted lookup
(`RecordingPlaybackCatalogTests`), fake-catalog cells in `GhostPlaybackEngineTests`, and
`PlaybackCatalogEngineTests` (an IL gate that no engine or positioner call leaves the catalog out,
and the no-tree answer of the three reads). In-game `GhostPlayback` and `Pipeline-Anchor`, lanes
S1.4 (42/40/0/2) and H11 (7/7), passed on the PC on 2026-12-22.

## MP-SUIT-CHOICE-BLOCKED: in a race save stock's suit window offers no other suit [BUILT 2026-12-23, branch `mp/r5-14-suit-picker`; multiplayer R5-14, design 7.4]

The window opens as always and the helmet, neck ring and suit light stay the player's. The suit buttons
are grey, stock's suit label says "Your suit in this game", and a choice that gets
through anyway is refused (`RaceSuitPickerPatches`). Opening the window also no longer puts a race
kerbal who has never been outside in the first suit of the list, which stock does by itself.

Gates: `RaceSuitPickerPatchTests`; in game `RaceLooks` `SuitChoiceIsBlockedInARaceSaveOnly`
(RACE-9, green 2026-12-23). Owed: one look at the label's second line in the window.

## MP-OWN-CREW-SUITS: in a race save the player's own kerbals wear his suit, `RaceLooks` [BUILT 2026-12-23, branch `mp/r5-11-own-suits`; multiplayer R5-10 and R5-11, design 7.4]

Every crew kerbal is put in the player's race look when a scene loads, and every later one as he joins
the crew (`RaceLooks`, owned by the race session). Applicants, tourists and kerbals waiting for rescue
keep their suit until they join. Nothing is kept in the save. Without the look's expansion the crew
wears stock's blue or orange base suit (MP-RIVAL-DRESSER), the blue one dyed in the player's color when
the kerbal goes outside (`RaceSuitDyePatch`, 2026-12-23).

Gates: `RaceLookDressTests`; in game `RaceLooks` `OwnCrewWearsTheLook`, passed on the PC on 2026-12-23 with and without the expansions
(RACE-9 hosts it from now on).

**Open: the inside view.** Stock shows the white suit in the cockpit and on the crew portrait for every
base suit, so without the expansion those views do not match the kerbal outside. A postfix on
`Kerbal.SetupKerbalModel` could paint the material, if the model inside is laid out like the one
outside; that has to be looked at in the game first. Stock's own expansion suits do not match inside
either (vintage: orange sleeves, future: white-gray; seen 2026-12-23), so this is stock's habit.

## MP-RIVAL-DRESSER: a rival's ghost kerbals wear the rival's suit, `RaceLookDresser` [MERGED 2026-12-23 (PR 3492); multiplayer R5-08 and R5-12, design 7.4; no player-visible change, nothing calls it in play until R5-09]

- **Colors (S3a).** Light purple (0xE0B0FF) for the white base suit (owner, 2026-12-23; white before), green (0x4FA83A) for the slim suit, whose cloth is a dark
  olive gray, blue for the vintage one, orange for the future one. Read off the suits and stock's own
  picker, kept apart in hue. Light purple is close to the blue for a red-blind player, so a rival's
  name stands beside the color.
- **Without an expansion** the vintage look is stock's blue base suit and the future look stock's orange
  one (`default_<gender>_3`, `_0`). Seen on the PC on 2026-12-23 on a copy without the expansions: stock
  lists both and the base game holds their textures. No art is made, nothing ships.
- **The blue one is dyed** in the player's blue since 2026-12-23 (branch `mp/r5-12-blue-suit`): stock's own is
  mostly white from the front. The vintage suit itself, where Making History is installed, stays as stock
  made it. The owner can still choose the undyed one (card of 2026-12-23): `ReplacementIsDyed` in
  `RaceLookTable` turns it off.
- **The dresser** builds any recorded kerbal as the look's own part where it is installed, else as the
  base part with that suit's main texture and bump map on a copy that goes with the ghost.

- **Bug fixed on the way: a ghost with a Vintage or Future kerbal threw without the expansions.** Stock
  still lists those four kerbals there, found by name and with a prefab, but never sets them up, so the
  ghost builder's first module search threw (`GhostVisualBuilder.AccumulateAttitudeAxisContribution`, S3
  flight of 2026-12-23). The builder's part lookup (`FindSetUpPart`) now counts such a part as absent:
  the build skips it like any missing part, and the dresser puts on the replacement suit. `main` has
  the same bug in single player (a recorded spacewalk in such a suit, played after the expansion is
  removed) until this change reaches it.

Gates: `RaceLookTableTests`, `RaceLookDresserDecideTests`; in game `RaceLookPartsMatchStock` also holds
the part lookup against stock's own expansion check. H15 at `total=9`
(`EvaGhostDressedForEachLook`) passed on the PC on 2026-12-23, with and without the expansions. Owed:
the owner's look at the dyed blue suit and the orange one beside the real ones.

## MP-RACE-LOOK-TABLE, R5-07 as built: the four race looks as data [BUILT 2026-12-22, branch `mp/r5-07-look-table`; no player-visible change; final colors and stock replacement suits since 2026-12-23, see MP-RIVAL-DRESSER]

`RaceCore/RaceLookTable.cs` holds the four looks (design 7.4): the suit, the expansion it needs, the
kerbal part per gender, the stock suit worn without that expansion and the player's color, with the
part name rules. The part names are the ones stock's `ProtoCrewMember.GetKerbalEVAPartName()`
returns. A look number outside the table reads as look 0 with a `[RaceLooks]` warning.

Nothing in the mod reads it yet. It lands on its in-game cell (README rule 2), `GhostVisuals`
`RaceLookPartsMatchStock` on lane H15: the table's part is the one stock picks for each suit and
gender, the base-game parts are loaded, and the name rules match exactly the loaded parts that carry
a `KerbalEVA` module. First readers: R5-08 (parts), R4-10 and R5-09 (colors), R3W-21 (the part rule).

## MP-A5-TRAJECTORY-STYLE, R5-03 as built: the ghost playback engine takes build options and a style per trajectory [DONE 2026-12-22, branch `mp/r5-03-engine-build-options`; seam only, no product change]

The engine's last constructor takes two optional sources after `catalog`:
`IGhostBuildOptionsSource` (`Ghost/GhostBuildOptions.cs`) and `IPlaybackStyleSource`
(`Core/PlaybackTrajectoryStyle.cs`, which also holds the style: a color and a label prefix; null is
no style). The player's own engine passes neither, so its ghosts are built and coloured as before.

The options are asked once, when a build begins, and stay on `PendingGhostVisualBuild` for the
frames the build takes. A dropped or unloaded build is never resumed (`DestroyGhostResources` frees
it), so the next one begins anew and asks again; a ghost handed over at a chain seam keeps the
options it was built with. The style is asked only when the fallback sphere is made. Neither is
asked per frame (`PlaybackTrajectoryStyleTests` gates it over the IL). Nothing implements the two
sources yet: the rival lane does (plan R3W-15, R5-09), and R5-04 is the style's next reader.
S1.4 (42/40/0/2), S1.6 (29/17/0/12), H15 (7/7) and H44 (29/10/0/19) passed on the PC on 2026-12-22 on
this branch's build.

## MP-A5-MAP-VESSEL-STYLE, R5-04 as built: a ghost map vessel's name takes a style [DONE 2026-12-22 for the name, branch `mp/r5-04-map-style`; no product change; the orbit color lands with R3W-18]

`GhostMapPresence.ComposeGhostVesselName(name, style)` replaces `BuildGhostProtoVesselName(name)`:
the style's label prefix, then the name (`Ana: Kerbal X`; until 2026-12-23 `Ghost: Ana - Kerbal X`), and `Ghost: ` before the
name without a style. Every own site
passes null and gets the text it had: the ghost ProtoVessel build, the in-place refresh after a
rename, and the Tracking Station's focus target, whose first name was a literal of its own. A rival's
map vessel is in none of the collections the refresh walks, so a rename cannot strip its prefix.

Open, in R3W-18's pull request (its tick is the first caller): `GhostMapVessels.ApplyOrbitStyle`,
`NeedsOrbitColor`, their xUnit cells and the in-game `GhostMap.StyledGhostMapVesselKeepsColor`.
Decompiled KSP 1.12.5 for that task: `OrbitRenderer.Start` is the only stock code that colors a
vessel's own orbit renderer (0.71 grey), `OrbitRendererBase.SetColor` keeps the color on that
renderer (`nodeColor` for the icon, half of it for the line) and touches no material, so coloring one
map vessel cannot tint another.

## MP-A5-MAP-OVERLAY-STYLE, R5-05 as built: Parsek's map markers and trajectory lines can take a style [DONE 2026-12-22, branch `mp/r5-04-map-style`; seam only, no product change]

`MapMarkerRenderer.DrawMarker` / `DrawMarkerAtScreen` and the two line builders of
`GhostTrajectoryPolylineRenderer` (`BuildContinuousMapLine`, `RebuildLineForMode`) take an optional
`PlaybackTrajectoryStyle`. No caller passes one, so in the flight map, the Tracking Station and a
Mission Rewatch an own ghost's icon, label and lines are drawn as before. With a style the icon, the
fallback diamond and the label take its color, the label its prefix (worded like
`ComposeGhostVesselName`), and a line takes half its color as stock does for an orbit line, so both
match the styled ghost's own map vessel.

Nothing colored is shared: a line's color is on its own vertices (decompiled Vectrosity
`VectorLine.SetColor` writes the line's `m_lineColors` and no material), and a marker sets the GUI
color and the label style's color again for each draw. A mode flip destroys a line and builds a new
one, so a caller with a style passes it to `RebuildLineForMode` too. Whether anything ever passes a
style is open: the plan gives a rival its map vessel's own icon (R3W-33, R3W-18) and no path line.

## MP-P2A-PLAYBACK-CATALOG, P2a-07 as built: the map's body-fixed anchor pid lookup reads the catalog [DONE 2026-11-16, branch `mp/p2a-07-map-state-vectors-catalog`; refactor, no product change; part of MP-P2A-PLAYBACK-CATALOG above]

`GhostMapPresence.TryFindRecordingByIdForBodyFixedAnchorPid` (`GhostMapPresence.StateVectors.cs`,
L6) keeps its own `IsNullOrWhiteSpace` guard and then calls
`RecordingPlaybackCatalog.Own.TryFindRecording(id, TreesThenPendingThenList, ...)` (committed
trees with a non-null value, then the pending tree, then the flat committed list); its copy of
that walk is deleted. The file stays in `scripts/ers-els-audit-allowlist.txt`: the two
active Re-Fly suppression reads (create time and `TrySuppressStateVectorUpdateForActiveReFly`)
of `CommittedTrees`, the pending tree and `CommittedRecordings`, which the plan leaves for P3,
remain. Proof: three cells in
`GhostMapPresenceTests` pinning the order through `ResolveBodyFixedPrimaryAnchorPid`. In-game
`GhostMap`, lanes H44 and S1.6, passed on the PC on 2026-12-22.

## MP-FOREIGN-MAP-POSE: a foreign lane's ghost shows its map icon where its lane says it is [DONE 2026-12-22, multiplayer R3W-33, branch `mp/r3w-33-foreign-map-pose`; no change in single player; flown green on the PC the same day]

The icon placement pass finds a ghost's pose through its committed recording, and a rival's ghost has
none, so off a drawable orbit (pad, ascent, below the atmosphere top, landed) it was always refused
and shown nowhere. `GhostMapVessels` now holds one pose provider (`IForeignGhostPose`, registered and
unregistered by the lane, cleared by `RemoveAllGhostVessels(sceneTeardown: true)` at every scene
exit). `GhostIconPlacementPass.ResolvePose` asks it first, for a pid with a foreign owner only: for an
own ghost that is one lookup in the empty owner table and no allocation. The answer (before start,
recorded, on the orbit tail, past the end; a body and a position) goes through the same mode rules,
Placed writer and record as an own pose; an answer with no body or a position that is not finite is a
refusal, and a foreign ghost with no provider is refused as before.

`GhostMapVessels.BuildLanded` (R3W-17) is deleted with its node builder, its refusal check and
`GhostMapVesselsLandedTests`. A LANDED vessel cannot hold a placed pose: stock `ProtoVessel.Load` puts
its orbit driver in IDLE, so the icon drive that re-applies the pose never runs, and
`VesselPrecalculate.SetLandedPosRot` re-positions it from its own latitude and longitude every tick
(decompiled KSP 1.12.5). Without the landed state it needs a real orbit to propagate, which is
`TryLoadGhostProtoVessel` on a carrier orbit, as the own whole-life ghosts are built. The unused
builder was reachable from one in-game test only.

Proof: `ForeignGhostPoseTests`. Passed on the PC on 2026-12-22: the new GhostMap cell
`ForeignPoseIsDrawn` (S1.6 at 29/17/0/12, with H44's scene skip at 29/10/0/19) and
`RaceRivalLane.LandedMapVesselIsInert`, rebuilt on the orbit build.

## MP-P3-GHOST-MAP-VESSELS, P3-04 as built: the ghost ProtoVessel mechanics live in `GhostMapVessels` [DONE 2026-11-17, branch `mp/p3-04-proto-mechanics-to-service`; refactor, no product change; part of the P3 track of `docs/dev/plans/multiplayer/r0b-prep-map-watch-codec.md`]

Moved verbatim from `GhostMapPresence.ProtoVesselLifecycle.cs` / `.TargetingAndSelection.cs` into
`Source/Parsek/Ghost/GhostMapVessels.cs`: `BuildGhostProtoVesselNode` (now handed the finished
name), `EnsureDefensiveVesselNodes`, `ResolveVesselType`, `HardenGhostVesselPartPhysics`,
`MakeLoadedGhostVesselPhysicsInert`, `LogGhostVesselMadeInert`,
`NormalizeGhostOrbitDriverTargetIdentity`, `BuildGhostOrbitDriverIdentity`, `IsVesselRegistered`,
`RemoveGhostProtoVessel`, `StripFromSave`, `FindBodyByName`, plus `IsSameVessel` (Normalize calls
it) and the `FindBodyByNameForTesting` seam (cleared by `GhostMapVessels.ResetForTesting`), so
the service reads nothing of `GhostMapPresence`. `BuildAndLoadGhostProtoVesselCore` keeps its
signature and callers: it names the vessel (`BuildGhostProtoVesselName`), calls
`TryLoadGhostProtoVessel(..., GhostMapVesselOwner.OwnTimeline, ...)` (node build through the type
restore, its own Error lines and cleanup) and keeps the "Created ghost vessel" line and the
`GhostCreated` trace; an exception after a good load still removes the ProtoVessel with the same
Error line, which is why `GhostMapVesselLoad` also carries `ProtoVessel`. Forwarders stay on
`GhostMapPresence` for the members called from elsewhere (`StripFromSave`, `ResolveVesselType`,
`FindBodyByName`, `HardenGhostVesselPartPhysics`, `MakeLoadedGhostVesselPhysicsInert`,
`NormalizeGhostOrbitDriverTargetIdentity`, `BuildGhostOrbitDriverIdentity`, `IsVesselRegistered`,
`IsSameVessel`). Proof: `scripts/refactor/il_compare.py` with `--fold
Parsek.GhostMapPresence=Parsek.GhostMapVessels` against a build of 3df7e0dc6: eleven bodies equal;
`StripFromSave` and its lambda differ only by reading `Pids` instead of the
`ghostMapVesselPids` getter; `BuildGhostProtoVesselNode` only by the name parameter; the core is
the split. `GhostMapVesselsTests` gains a source gate that `RemoveAllGhostVessels` tears down
through `UnregisterAllOwnTimeline` (both `Pids.Clear()` mutants red it) and cells for the moved
headless members. Pins unchanged (uncalled 374, cross-type static writes 55, no lifetime or layer
change); `lifetimes.toml` notes for `Pids` / `foreignOwners` now say the own teardown keeps foreign
pids. Owed on the PC: in-game `GhostMap`, `MapPresence`, `MapRender`, `MapView`, `GhostMapOrbits`
in FLIGHT and TRACKSTATION; lanes H44 and S1.6 (both passed on 2026-12-22), GC-4, GUI-9, CN-5, RF-7M, RF-8, FAR-1, V14T, V21T,
V23T. Plan note: P3-04 says the positioner calls `GhostMapPresence.FindBodyByName`; it has its own
`FindBodyByName(List<CelestialBody>, string)`, and the forwarder stays for the presence partials.

## MP-LAUNCH-RULES: a race launches from the player's own space center, and from the other sites only when it was made with them [BUILT 2026-12-23, PR #3489; multiplayer R2-08, design 7.3; proven in game the same day]

In a race created without Making History's four launch sites, stock's "Allow Other Launch Sites" option
is held off: at every load, and when the difficulty window closes. Its switch in that window is grey
with the reason as tooltip. In every race the launch lists of the editor and the Space Center show only
the sites the race uses, and a launch from any other is refused with one message and a `[Race] Launch
rules: launch refused site=.. reason=..` line. Refused in every race: the four sites stock offers after a
visit (they favor whoever lives nearest, design 7.3) and a site another mod adds (the other players may
not have it). The rule goes by the race mark, so it holds while Parsek is off in the save.
`RaceCore/RaceLaunchRules.cs` decides, `Controllers/ParsekRaceLaunchHold.cs` holds the option,
`Patches/RaceLaunchGuardPatch.cs` guards the launch and the lists. Proof: xUnit `RaceLaunchRulesTests`.
The in-game category `RaceLaunch` (two Space Center cells, one editor cell) passed by hand on the PC on
2026-12-23; lane SITES-3 (R2-14) hosts it, green on its first flight the same day.

## MP-PROGRESSION-HELD: the nine progression settings of a race stay as it was created [BUILT 2026-12-23, branch `mp/r1-21-progression-held`; multiplayer R1-21, design 7.12; in-game cell never flown]

The three reward multipliers, the entry purchase bypass, resource abundance, the two part upgrade
switches, kerbal experience and immediate level-up are set back to the race's values at every load of a
race save and when stock's difficulty window closes. The ones that window shows in a running game are
grey there, with the reason after their stock tooltip; one that still changed is set back with one
message. The rule goes by the race mark, so it holds while Parsek is off in the save. The other
settings stay the player's own. `RaceCore/RaceDifficultyHold.cs` names them,
`Controllers/ParsekRaceDifficultyHold.cs` holds and greys, `RaceSession.ReadDifficulty` reads the values
from the save's `race.cfg` and refuses a copy that does not match the mark's difficulty digest; then
nothing is set back (`[Race] Difficulty not held` line) and the controls are grey all the same. Proof:
xUnit `RaceDifficultyHoldTests`. Owed on the PC: in-game `RaceMode` at the Space Center of a race save
(`ProgressionSettingsHeld`, on lane RACE-9), in a career for the sliders, and `RaceLaunch`, whose switch now goes grey
through the same helper.

Open: Alt+F12 can change a setting between two scene loads; the next load sets it back.

## MP-RACE-SITES: which space center stands when, `RaceSites` and the site table [BUILT 2026-12-22, multiplayer R2-01 (#3466), R2-03 (#3473), R2-04 (#3474), R2-06 (#3479), R2-07 (#3482), R2-05 (branch `mp/r2-05-home-position`), R2-09 and R2-11 (#3506) and R2-02 (#3507), design 7.3; open for the items at the end]

What: at every scene request `ParsekRaceBoot` compares the sites that stand with the ones the game
being entered wants and logs `[RaceSites] Reconcile: scene=.. applied=.. wanted=.. action=..`
(nothing while Kerbin is stock and stays so). `RaceCore/SiteTable.cs` holds the four rows of
`kerbin-equator-1`, `RaceCore/RaceSitesPlan.cs` the pure decision, `RaceWorld/RaceSites.cs` the state,
which outlives every save. Since R2-03 the decision is carried out: `RaceCore/RaceSitesSequence.cs` runs
the steps, `RaceWorld/RaceSitesWorld.Terrain.cs` lays a copy of the stock KSC's ground patch at sites 1 to
3 in every race save and takes them away again, `RaceWorld/RaceSitesWorld.Move.cs` stands the working
space center at the player's own site and back (R2-04); `Sites applied` / `Sites restored to stock` say so.

Decided in it:

- **The game announced in the same frame.** A Space Center save quickloaded in game (F9, the load
  dialog) and a revert to the editor ask for the scene while `HighLogic.CurrentGame` is still the old
  game (decompiled `QuickSaveLoad`, `KSCPauseMenu`, `FlightDriver.RevertToPrelaunch`). Both fire
  `onGameStatePostLoad` with the new one in the same call, so the race gate reads that first. It
  matters for a save file copied by hand from another save's folder: a single-player game loaded that
  way would have been built at the race's site.
- **The folder is read at the request, never at the announcement.** Every Resume from the main menu
  fires `onGameStatePostLoad` while `HighLogic.SaveFolder` still names the previous save (decompiled
  `MainMenu.OnLoadDialogPipelineFinished`), and whether Parsek is off in a save goes by its folder. So
  only the race mark and the game mode are kept from the announcement.
- **A net.** After each load a Warn `Loaded game wants other sites` says that a scene was built for the
  wrong game; the next scene change puts it right. One way in is known: a Space Center save copied by
  hand from another save's folder and loaded in flight. When Parsek drops an unchanged recording on the
  way out (`SceneExitInterceptor.SafeWritePersistent`), it writes the flight's own game over the
  `persistent.sfs` stock has just written, so the flight's game is the one that loads.
- **A race save never loads on stock Kerbin (R2-02).** `Patches/RaceLoadGatePatch.cs`, a prefix on
  `Game.Start`, sets the sites up before the save's first scene is asked for. When a step fails (what was
  laid is taken back), when Kerbin is not the stock one (`RaceCore/KerbinFingerprint.cs`: size, turn,
  gravity, the KSC's placement numbers, ground heights at the pad and at eight points far from every
  site; or Kopernicus or KSC Switcher is loaded. Hack Gravity left on from a game Parsek does not manage
  is put back first (`ParsekRaceBoot.RefuseStart`, `ParsekRaceSetup.ReadInstall`): `ParsekScenario.OnAwake`,
  which does it for every game, comes later, and it would read as a mod's gravity), or when the race mark is
  a newer build's or damaged, the
  load is turned back: the player stays at the main menu with one message, `[Race] Race load refused:
  reason=.. path=.. save=..`. Vessels parked at the home site would otherwise be destroyed. Create and
  join ask the same (`kerbin-changed <difference>`).
- **No terrain restart.** Stock starts the terrain for every Space Center and flight after the request and
  reads its patches then (decompiled `PQS.StartSphere`, `SetupMods`); a restart of our own costs 1.3 s and
  can leave two terrain update loops.
- **A race's patch answers on its own side of Kerbin only** (`RaceSitePatch`). Stock's
  `PQSMod_MapDecalTangent.OnVertexBuildHeight` has no such test, so about 13 to 16 km from a space center
  the altitude above ground would have been the opposite site's.
- **The move is three numbers.** Stock places its KSC object from them at every terrain start. Its copies
  of the place (`SpaceCenter`, the launch points, `CommNetHome`) are turned by the same amount; reading them
  from the objects again is wrong in a flight near another planet, by hundreds of metres.
- **The Space Center camera** is lowered in every scene at a higher site, and placed at once: its own update
  does not run while the dialog after a recovery holds it.
- **Parts stock holds outside its KSC object** (R2-02). While a Space Center is open, stock takes the carrier
  of the camera out of the object and puts it back at the scene request. The sites of a race save are set up
  before that request, so a load straight from one Space Center to a race's left the camera about 120 m low
  (lane flight of 2026-12-23). `RaceSitesWorld.ReturnLooseParts` puts such parts back before the move.
  Flown the same day: 458 m over the space center after each of four such loads.
- **An unknown site table** is a refused load too, with nothing changed.
- **A scenery copy (R2-06, `RaceWorld/RaceScenery.cs`)** is the KSC at its top level with every stock
  behaviour, tag and trigger taken off. It is drawn only as near as stock draws the real one: above the
  height where Kerbin's terrain is drawn, nothing would hide a copy on the far side. R2-07
  stands one at every site but the player's (`RaceSitesWorld.Scenery.cs`), site 0 included when the player is
  elsewhere, whether or not a seat is taken.
- **The grass plates (R2-16, `RaceWorld/RaceSitesWorld.Grass.cs`)** under the buildings are part of their
  models and pale beside the darker ground of sites 1 to 3. Their materials (shader `Diffuse Ground KSC`) hold
  the grass colour apart from the paving's, so each site's row carries a factor for it, measured on daylight
  pictures as ground over plate, divided by the same ratio at the stock KSC. It is laid over the material per
  renderer and material slot, never written into a stock material; the plates of a building stock loads or
  upgrades later get it when stock says so (`OnUpgradeableObjLevelChange`). Flown at the three
  sites on 2026-12-23: ground over plate reads within 0.02 of the stock KSC's own ratio at each. Left as it is:
  stock's glow under the mouse skips a coloured plate, because a slot's own property block replaces the
  renderer's (decompiled `SpaceCenterBuilding.HighLightBuilding`); the buildings themselves glow.

**Flown 2026-12-23** by a throwaway spec per site (race, single player, race again): the in-game categories
`RaceSites`, `RaceSitesFlight`, `RaceSitesTrackingStation` and `RaceSitesStock` pass at sites 1, 2 and 3, with
pictures of the space center, both launch areas and every copy; a race save with an unknown site table is
turned back at the main menu. Lanes that host them: RACE-9 and SITES-2 (R2-13, its first flight is owed);
RACE-10 and RACE-11 will. Lane
SITES-1 (R2-12), green the same day, launches, recovers and visits the Space Center at all four sites.

S1b's scan of the same day moved site 3 from 162.3 W to 166.56 W, 716 m, after those flights; sites 1 and 2
stay. The whole round passes at the new place too (2026-12-23), and the pictures show no step at the edge of
the levelled ground.

## MP-SNAPSHOT-UNPACK-LIMIT: a snapshot file cannot unpack to more than its header says [DONE 2026-12-22, multiplayer R3E-30, branch `mp/r3e-30-unpack-limit`; no player-visible change]

`SnapshotSidecarCodec` checked a `.craft` sidecar's length only after the whole stream was in
memory, so a small file that declared 1 KB could unpack to gigabytes. In a race such a file comes
from another player. `TryInflate` now fills one buffer of the declared length (16 MiB at most, the
cap the header and the writer already had) and reads one byte more; a stream with fewer or more
bytes is refused with the same reason as before, `uncompressed length mismatch`. No limit was
lowered: a file loads exactly when its declared length is its real one, which was the rule already.
`TrajectorySidecarV2` stops the same way and is unchanged. Proof: `SnapshotSidecarCodecTests` (a
64 MiB bomb behind 1 KB, a length off by one, a cut file, a stream of short reads, a payload of
exactly 16 MiB, and every
snapshot of the committed fixture saves equal to an unbounded read). The rival loader (plan R3W-04)
turns the refusal into an unplayable flight.

## MP-RIVAL-FLIGHT: a rival's flight as the ghost engine reads it, `RivalFlight` [BUILT 2026-12-22, branch `mp/r3w-02-rival-flight`; multiplayer R3W-02, design 15.5; no player-visible change, nothing plays it until R3W-09]

What: `RaceWorld/RivalFlight.cs` (first file of the module `RaceWorld`) implements
`IPlaybackTrajectory` for one flight of another player. The header comes from the rival's tree file
at construction; the payload (points, segments, sections, part events, ghost snapshot) is attached
once. It is sealed, not a `Recording`, and has no conversion to one.

Decided in it:

- **Id.** `IPlaybackTrajectory.RecordingId` answers `<recording id>/<player id>`; the bare id is
  `Header.RecordingId`. A copied save carries the same recording ids, and playback looks ids up in the
  own store and per-recording caches (`RecordedRelativeAnchorPoseResolver.TryFindFocusRecording`, the
  smoothing splines).
- **Coast holes.** `CoastBridgePlayback` bridges a `Recording` only. `RivalCoastHoles` runs the same
  pure scan at attach and puts the bridges into the flight's own `OrbitSegments`, which every
  positioner and map reader already uses. A hole with no fitting conic keeps the straight line only
  where that line stays out of the body; the rest is a not-drawn window (`IsNotDrawnAt`). An own ghost
  still draws the line there.
- **Relative sections** are refused at attach.

The payload loader (MP-RIVAL-PAYLOAD-LOADER) flattens relative stretches before it attaches. Owed:
The map reads `IsNotDrawnAt` too (R3W-18).

Gates: `RivalFlightTests`; `TrajectoryRecordingCastGateTests` lists every production cast back to a
`Recording` with what a rival gets there (accepted losses: a part held in hand, nozzle glow carried
over from an earlier piece of the flight, a placed ground part before its first sample). In-game
cell `RaceRivalLane.RivalFlightFromOwnRecording`, passed on the PC on 2026-12-22 in two builds. Its
recording had no orbit segments in either, so the bridge has its own
cell, `RaceRivalLane.RivalCoastIsBridged` (multiplayer T-47), not flown yet.

## MP-RIVALS-IN-FLIGHT: a rival's flight plays as a ghost in the flight scene [BUILT 2026-12-23, branch `mp/r3w-09-flight-rival-lane`; multiplayer R3W-09 and T-20, design 7.7, 15.6]

What: `ParsekFlightRivalLane` runs a second ghost engine beside the player's own, over the flights of the
race's `RivalStore`. A flight's files are opened before it starts (60 s of game time plus 5 s of real time at the
current warp), one flight at a time and one small step a frame (R3W-10, branch `mp/r3w-10-lazy-open`), so that
a big craft makes no visible stall; a scene opens at most 300.
The two engines share the frame and, in a race, the spawn budget.
Over each ghost in view stands `Ana: Kerbal X` in the color of the rival's look, by stock's rules for a
ship's own label (R3W-15 and R3W-16, branch `mp/r3w-15-rival-style`).
A scene that already holds `RivalGhostRoom.MaxGhosts` ghosts, the player's own included, builds no further
rival's ghost; the player's own are never refused (R3W-14, branch `mp/r3w-14-ghost-budget`).
On the map a rival's ship has one icon from its pad to its landing, in the rival's name and color, with its
orbit line while it is on an orbit (R3W-18, `RivalMapPresence`, branch `mp/r3w-18-rival-map`). It can be
focused and targeted; flying, deleting, recovering or renaming it is refused with a text that names it as a
rival's (R3W-19, branch `mp/r3w-19-whose-ghost`).
The Tracking Station shows the same icons and lists the rivals (R3W-20, `ParsekTrackingStationRivalLane`, same branch).
A rival's row in that list has its icon in the player's color too (owner ruling 2026-12-23, `GhostTrackingRowColorPatch`);
own icons keep stock's grey. The white suit's player color is light purple, since white icons were close to that grey, and a
rival's name stands in place of the word Ghost (`Ana: Kerbal X`; both owner rulings of 2026-12-23, design 7.4). A player's name
has at most 8 characters (same ruling; design 7.2): MP-PLAYER-NAME-LENGTH.

Decided in it:

- **A fault in a rival's files stops the rivals for the scene**, never the player's own flight.
- **Two engines, two log memories**: `ParsekLog.EnterLane`. Every line of the rival engine ends in
  ` | lane=rival`.
- **Nothing of a rival is watched, spawned or counted** in the player's diagnostics.

Log: `[RivalLane] lane built flights=N`, `lane verdict player=P rec=R a->b`, `ghost created player=P rec=R`,
`stopped for this scene: ...` (error), `opening player=P rec=R`, `Payload loaded: ... steps=N longestStepMs=X`,
`no more flights are opened in this scene` (warning), `map vessel built / removed player=P rec=R pid=N`,
`map vessel not built` (warning), and once in ten seconds `lane cost: flights=N ghosts=N ... meanMs=X longestMs=Y`. Seam: `ListHandles kind=rivals`. Gate: `RivalLaneFrameTests`,
`RivalLaneWiringGateTests` (what the lane's files must never name, R3W-28), `RivalMapPresenceDecideTests`, `ParsekLogTests.Lane_*`, `RecordingPlaybackCatalogTests.None_*`, `TestCommandRivalsReadbackTests`. In-game cell
`RaceRivalLane.RivalFlightPlaysAsGhost` passed on the PC on 2026-12-23 on two saves (once with a mesh, 40 km away, in
its hidden first frames; once 110 km away, where no ghost has one); `LazyOpenAtWindow` (R3W-10) passed too; `RivalMapVesselIsGuarded` and
`GhostMap.StyledGhostMapVesselKeepsColor` (R3W-18) passed the same day, and so did its R3W-19 checks and
`RaceRivalLaneTrackingStation` (R3W-20). `RivalLaneFrameCost` (R3W-32) passed too: 1.746 ms for the median
frame with 24 rival ghosts and 218 open flights, on a PC at 92 to 98 % of its processor and with the lane still
opening flights; the cell now waits until none is left to open, and that number is not taken yet.
A rival's kerbals wear the suit of the rival's look, whatever suit they flew in (R5-09, branch
`mp/r5-09-rival-looks`, `RivalStyleSource` with `RaceLookDresser`); its cell `RivalEvaGhostInRivalLook` is not flown. A rival whose orbit dips below the ground has an icon and no
line: stock's line is held there for every ghost, and the path an own ghost draws instead is the recording's. Owed: a
flight in which a rival's ghost of many parts is built to the end and seen (RACE-3), suits and colors on the ghosts
(R5-09), the lanes RACE-3 and RACE-10 (T-26, T-35).

## MP-RIVAL-LEFTOVERS: the stations and landers a rival left behind are shown [BUILT 2026-12-23, branch `mp/r3w-23-rival-flags`; multiplayer R3W-11 and R3W-12, design 7.3, 7.7]

What: a craft that a rival's flight left in orbit or on the ground stays visible from the flight's end until the date the
rival's own game gives. On the map and in the Tracking Station it has its icon at once, of the type its owner
gave it, with no file opened; in flight its files are opened within 80 km. Nothing left in a launch area is
shown: the pads and runways of the four space centers and stock's other four launch sites, in every race.
`RivalLeftover` decides, `RivalFlight` carries it, `RivalLeftoverRange` opens it, `SiteTable.IsInLaunchArea` keeps the pads clear.

Log: `[RivalStore] built ... leftovers=N notLeft[reason]=N`; lane verdict `far`. Gates: `RivalLeftoverTests`, `RivalStoreBuildTests`, `RivalFlightLoaderPayloadTests`.
In-game cells `RaceRivalLane.LeftoverStaysInOrbit` and `LeftoverStandsOnSurface`: red on their first flight
(2026-12-23), both on what the cells expected (a mesh at 80 km, a new ghost visible in its first frame); corrected,
both passed the same day, the ghost and the icon within 0.1 m of their place.

Known limits, each minor:

- A craft that leaves a planet's or moon's reach is gone at its edge, where its owner's game shows it go on. An
  encounter with a moon is not seen either: the craft stays on the old orbit. Next: follow it with
  `BallisticExtrapolator`, once, when the store is built.
- The two airfields' circles hide what a rival parked up to 2 km from the strip. Next: measure the strips' ends in the
  game and use strips, as for the runways.
- Above 50x warp, a lander left on the ground counts as a moving ghost, so with more than three ghosts near the
  player it is hidden with them until the warp is over (`GhostPlaybackLogic.IsSurfaceStationaryAtPlaybackUT` knows
  a parked ghost by its track section, and a leftover is past its last one).
- At most 300 leftovers of one rival are shown (`notLeft[too-many]`).

## MP-RIVAL-FLAGS: a rival's flags stand in the player's game and can be read [BUILT 2026-12-23, branch `mp/r3w-23-rival-flags`; multiplayer R3W-23 to R3W-25, design 7.7]

What: a flag of a rival's shared file is drawn within 2.5 km of the active vessel, from the date it was planted until the
date it was taken away. It is a copy of the stock flag's model with no vessel, no collider and nothing in the save. A left
or right click within 50 m opens stock's own plaque dialog. `RivalFlag` reads it and cleans its texts, `RivalStore.Flags`
holds it, `RivalFlags` draws it and reads the pointer.

Log: `[RivalStore] built ... flags=N notPlanted[no-body|no-place|launch-area|too-many]=N`, `[RivalFlight] flag up` and
`plaque opened`. Gates: `RivalFlagRecordTests`, `RivalStoreBuildTests`. In-game cells `RaceRivalLane.RivalFlagRecordsFromStanding`,
`RivalPlaqueOpensStockDialog` and `RivalFlagIsNotAVessel` (red on its first flight: it wanted a flag taller than stock's
1.4 m; corrected), all three passed on 2026-12-23.

Known limits, each minor:

- A flag stands at the height it was recorded at. Where the two players' terrain detail settings differ, it can stand a little too
  high or too low.
- A rival's own flag picture shows only where this install has a picture at the same path; else it is stock's default flag.
- At most 40 flags are drawn at once, the nearest ones, and 300 of one rival are kept.

## GHOST-ROW-MET-FROM-BUILD: a ghost's Tracking Station row counts its mission time from the moment its icon was built [OPEN, minor; seen on a rival's row, 2026-12-23; read in the code to hold for the player's own ghosts too]

The row of a flight minutes old says `MET: 3s`. The node of a ghost map vessel (`GhostMapVessels.BuildGhostProtoVesselNode`)
has no launch time, so stock's `Vessel` starts the count when it is built. Next: give the node the flight's
launch time; for a later piece of a flight that is the start of its first piece. The builder is shared with main.

## MP-GHOST-STEP-GROWS: each ghost costs more when there are many of them [OPEN, minor; found by multiplayer spike S11, 2026-12-23]

With ghosts of a 73-part ship beside the player, Parsek's step per ghost is 0.26 ms at 8 ghosts, 0.30 at 16, 0.40 at
32 and 0.44 at 64 (`docs/dev/plans/multiplayer/r0-spikes.md`, S11), in single player too. Other games started on the PC
during the test, so part of it may be noise. Next: the per-phase budget lines of `UpdatePlayback` at 16 and 64 ghosts.

## MP-RIVAL-TAIL-LIFT: a rival's landed ghost is not lifted onto this PC's ground [OPEN, minor; found in R3W-09's first flight, 2026-12-23]

An own recording that ended landed is raised over its last seconds when the ground here is higher or lower than
where it was recorded (`ResolveTailLiftPlan`, for another terrain detail). The plan looks the recording up in the
own list, so a rival's flight logs `TailLift inactive: ... reason=recording-missing` and is drawn at its recorded
height: a rival with another terrain detail setting can stand a little in or over the ground. Fix: build the plan from
the trajectory (`TerminalStateValue`, `TerrainHeightAtEnd`, the last point), not from a `Recording`.

## MP-RIVAL-SEAM-BLANK: a rival's next ghost appears a moment late at a chain seam and after a kerbal leaves a seat [OPEN, minor; found building multiplayer R3W-07, R3W-09]

The own lane hands the ghost over at both places (`isChainSeamSuccessor`, `isSeatDismountSuccessor`). A
rival's header names no previous piece, so the next ghost is built over some frames and settles hidden first:
a short blank, never a wrong picture. Closing it needs the chain id, index and branch of the shared tree file
(R3E-02) in `RivalFlightHeader`. Design 7.7 says it.

## MP-RIVAL-SCENE-CALLS: a scene reads the rivals' flights when it begins and drops them when it ends [BUILT 2026-12-23, branch `mp/r3w-08-rival-scene-calls`; multiplayer R3W-08 and R3W-27, design 15.5, 15.6; no player-visible change, no scene calls it until R3W-09]

What: `RaceRuntime.SceneReady` builds the `RivalStore` from this PC's own files, `SceneExit` drops it, and
`IsRivalShown` answers from the `SHOW` rows of `local.cfg`. The gate `GrepAuditTests.RivalStore_*` keeps the
types of a rival's flight in the files of `scripts/rival-store-allowlist.txt`.

Decided in it:

- **Shown unless a row says otherwise**: `SHOW { RIVAL { playerId show } }`, and a row that does not read
  shows the rival.
- **A hidden rival is left out** of the scene before any file of his flights is read (R3W-13); shown again, he is
  back in the next scene.
- **The gate guards names.** Code that reaches a flight through `var` alone gets past it; the ban on the
  writers and the recorders in the race files is the second wall.

Log: `[RivalStore] scene ready scene=S flights=M hiddenRivals=H`, `scene exit, dropped flights=M`. Gate:
`RaceRuntimeTests`. In-game cell `RaceRivalLane.RaceRuntimeSceneCalls`, not flown. Owed: the flight scene
calls it (R3W-09), the switch that writes the rows (R4-10).

## MP-RIVAL-STORE: every rival's flights from this PC's own files, `RivalCache` and `RivalStore` [BUILT 2026-12-23, branch `mp/r3w-05-rival-store`; multiplayer R3W-05, design 6.3, 7.7, 15.5; no player-visible change, nothing builds one in play until R3W-08]

What: `RivalCache.ReadVerdicts` (`RaceCore/RivalCache.cs`) says from `Parsek/Race/rivals/` alone which
standing of each rival is in effect; `RivalStore.Build` (`RaceWorld/RivalStore.cs`) makes the list of their
flights from it. Neither writes, opens a trajectory or a ghost, or touches a store of the save.

Decided in it:

- **The newest standing that was not refused counts.** A refusal holds for the bytes it was made for (the
  number and the proof), so the same number with other bytes is judged anew. Every `REFUSED` row that is
  there marks the player, whatever its number; the import takes a settled one away.
- **A file damaged on this PC is passed over without a mark**: a mark accuses the other player.
- **A flight is left out while one of its files is on its way**, and appears at a later scene load. One that
  this install cannot play is in the list with its reason and needs no files.
- **The order is player id, start, recording id**, so an index means one flight for as long as a store lives.
- **Names are made safe to show in the reader** (`RaceText.Clean`), once, for every user of a verdict.
- **At most 32 MiB of one rival's mission files are read at a scene load** (`too-much` past that).

Log: `[RivalStore] built rivals=N flights=M unplayable=K ms=T keptOut[<reason>]=J`. Gates:
`RivalStoreBuildTests`, `RivalCacheBuilderTests`. In-game cell
`RaceRivalLane.RivalStoreBuildsFromScratchCache`, not flown. The import writes
`rivals/index.cfg` (MP-IMPORT) and the `REFUSED` rows (MP-WITNESS).

## MP-RIVAL-HEADER-LOADER: a rival's flights are read from the shared tree file alone [MERGED 2026-12-23 (PR 3503); multiplayer R3W-03, design 7.7; no player-visible change, `RivalStore` calls it (MP-RIVAL-STORE)]

What: `RivalFlightLoader.TryReadHeaders` (`RaceWorld/RivalFlightLoader.cs`) takes the bytes of one tree
file and the standing that names it, and gives one `RivalFlightHeader` for every flight the standing
lists under that tree. It opens no file and adds nothing to a store. The save's own tree reader does
the reading.

Decided in it:

- **One list of keys** (`RaceCore/RaceTreeFile.Shared`): the exporter cuts what it writes to it, the
  loader cuts what it reads to it, so no key outside it reaches the save's reader.
- **A flight this install cannot play costs itself alone** and keeps its row with a reason:
  `newer-format`, `older-format`, `missing-body`, `bad-number`, `bad-time`, `bad-orbit`, `unsafe-id`,
  `duplicate`, `not-in-tree`, `unreadable`. A file that is of no use as a whole (`unreadable`, `too-large`,
  `wrong-tree`, a tree of another format) gives every flight of it that reason.
- **The root and the branch points are not handed to the reader.** It drops a whole tree whose root it
  refuses, and no header asks for either.
- **A flight that does not read still counts as "flown on"**, so the flight before it plays no crash.
- **`bad-orbit`**: the terminal orbit is asked of `StockOrbitLimits`, the same check the flight's own
  files go through.
- **`unsafe-id`**: an id Windows cannot use as a file name (reserved, a dot at the end, a path) is refused
  here again, though the standing's reader refuses a standing that holds one.
- **At most 2000 flights in one mission**, because the reader's time grows with their square.
- **No text over 256 characters** goes to the save's reader (the vessel name, cut to 100, never does): it
  logs some ids whole. Such a flight is `unreadable`, and so is one with a node in a key's place.

Gates: `RivalFlightLoaderHeaderTests` (every committed fixture career through the exporter and back).
In-game cell `RaceRivalLane.RivalHeadersFromScratchTree`, passed on the PC on 2026-12-23.

## MP-RIVAL-POLICY: what happens when a rival's flight is over, `RivalPlaybackPolicy` [BUILT 2026-12-22, branch `mp/r3w-06-rival-policy-and-frame`; multiplayer R3W-06, design 7.7; no player-visible change, nothing constructs it in play until R3W-09]

`RaceWorld/RivalPlaybackPolicy.cs` listens to its engine's created, destroyed and completed events. A
completion destroys the ghost; nothing is spawned, held, handed to a next piece or looped, so
`IsGhostHeld` and `ResolveChainNextIndex` are null, which the engine reads as "nothing" and "none".
Each of the three events writes one `[RivalLane]` Verbose line with the player and the recording.

There is no watch query: rival ghosts cannot be watched in the first build. R3W-26 adds the query
together with the exit from the watch, which has to come before the destroy.

Gate: `RivalPlaybackPolicyTests`. In-game cell `RaceRivalLane.RivalPolicyOnTestEngine`, passed on the PC on 2026-12-23.

## MP-RIVAL-LANE-FRAME: which rival flights a frame plays, leaves out and opens, `RivalLaneFrame` [BUILT 2026-12-22, branch `mp/r3w-06-rival-policy-and-frame`; multiplayer R3W-07; no player-visible change, nothing calls it in play until R3W-09]

`RaceWorld/RivalLaneFrame.cs`, pure. One verdict per flight: play, unplayable, hidden, window, pending or
not-drawn (`RivalFlight.IsNotDrawnAt`). Every verdict but play is `HostFiltered` for the engine; the cause
is logged by this file, one line when a flight's verdict changes and one summary for flights judged the
first time. `SelectOpens` picks the pending ones, flights under way first, then the soonest to start.

An opened flight past its end is NOT skipped. A `HostFiltered` skip destroys the ghost with no ending and
no completion, so a rival that crashed would vanish without its explosion and the policy would never run.

A flight the rival flew on from keeps its predicted crash in the tree file. `RivalFlightHeader.EndIsLinkedOldTip`
carries that to the engine (`endIsLinkedOldTip`), which then plays no explosion there. The reason for every
other flag of the own lane that stays at its default is in `ComputeFlags`. Two of them are losses: at a cut
between two pieces of one flight, and where a kerbal leaves a seat, the next rival ghost appears after a
short blank, because the header names no previous piece.

R3W-03 (`MP-RIVAL-HEADER-LOADER`) fills `EndIsLinkedOldTip`.

A payload that fails to load makes its flight unplayable (`RivalFlight.MarkUnplayable`), so it leaves the
open queue to the flights behind it.

Gate: `RivalLaneFrameTests`. In-game cell `RaceRivalLane.RivalFrameFlagsAndOpens`, passed on the PC on 2026-12-23.

## ~~RACE-OVERLAY-WRITER: the race overlay's files have no writer yet, so no lane can use `[fixture.raceOverlay]`~~ [DONE 2026-12-23, branch `mp/t-41-t-42-lanes`, multiplayer T-48's second half; harness]

`Source/Parsek.Tests/Generators/RaceOverlays.cs` makes each overlay through the mod's own start over
(`RaceJoinPlan`) and codecs, as a test game; `RaceOverlayTests` compares the committed files with a fresh
write (`PARSEK_WRITE_RACE_FIXTURES=1` writes them). First users: RACE-15, RACE-16, RACE-17, all never
flown. An overlay names the content table by its id in the writer, so a newer table moves none.

Owed: slots 0 and 1 over `cs-career-mc1`, with T-53.

## MP-RIVAL-PAYLOAD-LOADER: reads a rival's files into a `RivalFlight` and makes its relative stretches body-fixed, `RivalFlightLoader.TryLoadPayload` [BUILT 2026-12-22, branch `mp/r3w-04-rival-payload`; multiplayer R3W-04, design 7.7; no player-visible change, nothing loads one in play until R3W-10]

`RaceWorld/RivalFlightLoader.Payload.cs`: decode the `.prec`, check every number, flatten, read the ghost,
blank the parts this install lacks, attach. `RaceWorld/RivalRelativeSections.cs` does the flattening.

- **Flattening.** A Relative section becomes an Absolute one over its body-fixed copy, before the attach,
  so the coast bridges see the same holes an own flight's do. A copy of fewer than two samples cannot
  place the stretch: it is not drawn. The end of a section, where the last sample comes up to a sample
  interval early, is computed (0.5 s at most) or takes the next section's first sample (8 s at most);
  otherwise it is not drawn.
- **End samples one physics frame off.** See RELATIVE-END-SAMPLE-ONE-FRAME-OFF. At the ends of a section
  beside a recorded anchor the loader moves a sample that is exactly one frame of the craft's motion
  behind. One that is a frame ahead is left as it is: no fixture has one there.
- **Decoupled pieces** (`Header.ParentAnchored`, which R3W-03 must fill) play the copy as recorded and are
  not drawn where an own ghost of theirs is hidden: the loader asks the engine's own rule.
- **Refusals.** missing-file, too-large, newer-format, unreadable, wrong-recording, bad-number,
  missing-body, empty, no-parts, too-much-work. Each logs one line and makes the flight unplayable; none
  throws.
- **Work budget** (`RivalWorkBudget`, 3 million visits a load). The holes are sorted and joined and the
  points swept once, so that part grows with the file. Two steps still multiply: a decoupled piece's
  sections against its own times, and the flat points against the Relative sections. Each question and
  each search charges what it is about to cost, and a file over the budget is refused as too-much-work.
  The most a recording of the committed fixture saves takes is 0.1 million (0.15 million for the longest
  tour, asked as if it were a decoupled piece). The
  decoder's own repairs of a stored flat list (`TrajectoryTextSidecarCodec`) run before any limit on
  spans, so they are linear too: they once walked every section, or the rest of the list, for each point.
- **Orbits stock cannot solve** are refused as bad-number: `StockOrbitLimits` (module Trajectory) derives
  the range from the uncapped loops of the decompiled `Orbit` (a negative eccentricity, one within 1e-6
  above or 1e-9 below 1, an axis of the wrong sign or under 1 m, an endless mean anomaly), and an open
  orbit may not lie beyond 1e18 m at the times it is asked for. It covers the
  file's segments, its checkpoints and the header's terminal orbit; the header loader (R3W-03) asks it
  about the same terminal orbit.
- **Known edge, not handled:** a craft at rest within about 260 m of a pole of Kerbin has an eccentricity
  within 1e-9 of 1, so a flight that stored an orbit there is refused. No committed recording has one.
- **Numbers in the ghost file.** Only the values the ghost is placed or shaped by are looked at
  (`DropBadPlaces`), so a ship named Infinity or 1e20 plays.
- **What a procedural part is shaped by** (Procedural Parts, Procedural Fairings, B9 Procedural Wings) goes to
  the mod's own code, which builds whatever number is saved in one call: ten million segments of a fairing
  would hang the reader's game. Such a value above 100000 is left out, and one of the six that count
  pieces (`numSegs`, `numSideParts`, `baseConeSegments`, `noseConeSegments`, `cornerCount`, `nbRods`)
  outside 1 to 100; the part then falls back to its own (`RacePayloadLimits.HoldsBadShapeNumber`, asked by the
  loader and by the one who shares).
- **Text limits.** Stock's `ConfigNode` parser overflows the stack on deep nesting and takes minutes over a
  few hundred kilobytes of blank lines, shared brace lines or values in one node.
  `SnapshotSidecarCodec.TryReadUntrusted` measures the text first; an own file is read as before.
- **Missing parts** keep their place in the list (the others name their parent by position) and lose name
  and modules. A kerbal on EVA always stays. The flight keeps their names (`RivalFlight.MissingParts`, R3W-21) and
  one `[RivalLane] Missing parts:` line lists them.

Cost (mono, cloud machine, main thread): 40 to 60 ms for the largest committed flight (92 parts, 171
sections), 30 ms of it stock's parse of the ghost, which an own ghost pays too; 14 to 20 ms for a 14-part
craft with 3000 points. A trajectory file inside every limit costs about a second at the worst, most of it
decoding half a million points; the stretches that are not drawn are kept in order and joined, so a frame
finds its own with one search however many there are. The text
of a hostile ghost file is held by the limits above, not by the budget. The plan pins no number; S11 measures the first open
on the PC.

Owed: R3W-10 calls it, one flight a frame. 42 of 737 committed recordings have no `_ghost.craft` because
the ghost looks like the vessel; the exporter must write one for those.

Gates: `RivalFlightFlattenTests` (nine committed saves: within 0.5 m of the own ghost, 0.05 m a frame at
contact, rotation 2.5 degrees), `RivalFlightLoaderPayloadTests`. In-game cell
`RaceRivalLane.RivalPayloadFromScratchCache`, passed on the PC on 2026-12-23 on
flown recordings. (On H15's corpus it had picked a synthetic debris whose relative stretch has no
body-fixed copy, which loads without points; it now picks a flight that can be drawn.)

## RELATIVE-END-SAMPLE-ONE-FRAME-OFF: the first or last body-fixed sample of a section, Relative or Absolute, can hold the place of the physics frame before its time [FILED 2026-12-22 by multiplayer R3W-04 from the committed fixture saves. OPEN in the recorder; low: beside an anchor an own ghost is drawn from the offset, which is right]

The sample taken as a dock, an undock or a load starts or ends a section carries a body-fixed position
0.02 s of the craft's motion behind, 41 to 45 m in low Kerbin orbit (depot 0c8ec58d, bdock-redock
1902b5ea and 1533a138, interbody 3700f40e, station-phasing bb1348c6). `RivalRelativeSections.RepairStaleEnds`
moves it forward for a rival's flight, in a section beside a recorded anchor only.

Absolute sections have it too, nearly always at their start: jool-tour e8a83295 section 17 of 171 (32 m),
depot 3a881d7e section 0 (42 m), 71 ends in all over the committed saves, against 16 Relative ones. There
the own ghost is drawn from the bad sample, so it jumps that far in one sample interval, and a rival's
ghost does the same: the loader leaves these as they are.

A miss of one frame AHEAD exists in one recording only (cs-career-mun2 to mun4 23e74057, Absolute section
39, 10 m) and in no Relative section, so nothing repairs it.

Seen by the player in one committed save: in station-phasing-recorded the ANCHOR's recording (station
9bd8f7a1) holds such samples after an undock, so the own ghost is drawn up to 41 m from where the craft
flew for about 2 s, beside its station. A rival's craft is drawn where it flew and its station where the
stale samples put it, so the pair stands about 40 m apart for those 2 s. In bdock-redock-transfer-recorded the same happens to
1902b5ea for the last 0.06 s of its first section.

Fix: stamp the position and the time of the boundary sample from the same physics frame in the recorder.

## MP-RACE-READ-SIDE: Parsek reads a race's files and its four seats [BUILT 2026-12-22, branch `mp/r1-08-race-read-side`; multiplayer R1-08 and R1-09, design 6.1, 7.3, 7.4, 15.3, 15.7; no player-visible change]

What: a save with an active race mark gets a `RaceSession` per scene (`RaceWorld/RaceSession.cs`),
attached by `ParsekRaceScenario.OnLoad` and detached in its `OnDestroy`. It reads this PC's
`local.cfg`, the local `race.cfg` copy and, when `local.cfg` does not read, this player's own
`own/player.cfg` for the name and look. `RaceRuntime` is the facade; its one reader is the seam
verb `RaceCommand action=status`, which also reads the shared folder's seats (`RaceSlots`,
`RacePlayerFolders`). A single-player save opens no session and reads no file.

Decided in it:

- **The session follows the gate.** The race host's correction after the load
  (`ParsekRaceBoot.ReconcileSession`) opens or drops the session too, because Parsek can turn
  itself off or on after the race module loaded.
- **Stock's cfg parser never sees a raw file.** `RaceCfgText` checks size, text, layout and depth
  first: stock takes half a file for a whole one, cuts a value at `//`, splits it at a brace and
  recurses once per brace. Every refusal has a reason and is logged once per scene.
- **No name from a file reaches a path unchecked** (`RacePathRules`, `RaceIds`, both on
  `SafeFileId`), and only a folder named exactly like a player id is opened.
  A shared folder path with a brace is refused where it is typed, because the `local.cfg` that
  holds it would not read again.
- **No path is logged or sent over the seam.**

~~Owed by R1-11: a refused player folder may be a record still arriving, so its site and look are not
free yet.~~ Done, MP-RACE-JOIN below. (What the writers owed is in MP-RACE-CREATE.)

Gates: `RaceCfgTextTests`, `RaceManifestCodecTests` and its sibling classes, `RaceSlotsTests`,
`RaceFolderTests`, `RaceSessionTests`, `RaceInertTests`, `TestCommandRaceCommandTests`, harness
`RaceCommandSourceSyncTests`. The in-game proof rides on lane RACE-1 (T-13).

## MP-SETTINGS-HEIGHT: Settings did not fit a 1280x720 screen in a multiplayer game [FIXED 2026-12-23, branch `mp/r1-settings-height`; found in the pictures of RACE-19's flights; look in the game owed]

What was wrong: in Advanced the window was 807 px tall, about 155 of them the Multiplayer section, so
everything below `Run Diagnostics Report` was off the screen, `Defaults` and `Close` included. In single
player (about 650 px) the same happened at UI scale 1.5 and 2.

Fix: the sections scroll when the window is taller than the screen, and only then; the help strip and the
two buttons stay in view (`SettingsWindowPresentation.AdvanceScroll`, `design-gui-inventory.md` 3.8). A
window that fits is untouched.

In the same change:
- with no shared folder, the section's own line says that the name and color cannot be changed. The
  button stays grey: a free name and a free suit can only be told from the folder. Its hover already
  said `Set the shared folder first.`;
- on every setup page a message ("Type the whole path of the folder...") goes when a field is typed in,
  not only at Check or Next;
- `UiAction op=state window=settings key=scrollY`, and RACE-19 takes 14 pictures.

Gates: `SettingsWindowHeightFitTests`, `RaceSetupDialogTests`, `SettingsWindowTextTests`,
`TestCommandUiWindowStateTests`, `Race19LaneLogTests`; in game `RaceSetupMenu` (RACE-21) checks the
message. Owed: RACE-19 again, for its `r19-settings-*` pictures, and RACE-21.

## MP-PLAYER-NAME-LENGTH: a player's name has at most 8 characters [BUILT 2026-12-23, branch `mp/r1-player-name-8`; owner ruling 2026-12-23, design 7.2]

What: `RaceText.MaxPlayerNameLength` is 8; the game's name keeps 64 (`MaxGameNameLength`). The name field of
Create, Join and Settings stops there, the empty field and the Settings page say so, and
`RaceNames.CheckPlayer` refuses a longer new name for the pages and the seam alike
(`display-name-too-long`). Characters count as KSP's text field counts them, so a rocket sign is two, and
none is ever cut in half.

A longer name from before the ruling is never refused. `RaceManifestCodec.TryReadPlayerName` is the one
reader of a player's name (`player.cfg`, `local.cfg`, a standing's LOOK) and cuts it; no file of another
player is written. The player's own `local.cfg` and next standing get the short name when they are written
next; his join record is written once, at the join, and keeps the long one.

Two players whose names are alike in the first eight characters stay two players: seats, looks, ticks and
points go by the player id. Both read the same, told apart by color and column, until one of them takes
another name in Settings. Nobody new can take a name that is shown already.

No new name reads `Ghost` in any case (`RaceNames.Reserved`, `display-name-reserved`; Create, Join, Settings and the
seam), as the player's own replays are labelled `Ghost: <ship>` and a rival's `<name>: <ship>`. `<Ghost>` is refused too,
as labels leave the brackets out. A file that has the name is shown as it stands, and its player can change his color
without a new name.

Which call for which text: `CleanName` / `TypedName` for a player's name, `CleanGameName` /
`TypedGameName` for the game's, `CleanTitle` for a mod, a part or a tech node. The cleaned ones also drop
the backslash: a stock screen message goes through `Localizer.Format`, which makes a line break of `\n`
and a character of `\u0041` (decompiled KSP 1.12.5). A player with no printable name is "no name".

Gates: `RaceTextTests`, `RaceNameLengthTests`, `PlayerManifestCodecTests.ALongName_IsCut_InEveryFile`,
`RaceSlotsTests.TwoWithTheSameCutName_StayTwoPlayers`, `RaceCreatePlanTests`, `RacePlayerSettingsTests`; in
game `RaceSetupMenu` (RACE-21). Owed: RACE-21 again, for the hint in the name field.

## ~~MP-WINDOWS-ONLY-TEST-FAULTS~~: ten tests red on the owner's PC and green in CI [FIXED 2026-12-23, branch `mp/r1-player-name-8`; tests only, but for two Unity calls moved into helpers of their own]

- a decimal comma: `RaceExportSourceTests.TheFlightsThatCount_AndNoOther` prints its numbers invariantly, and
  so do two more that a run of the race classes under a Romanian culture found, in `StandingCodecTests` and
  `RaceExportStandsTests`;
- `RaceLaunchRulesTests.RaceScenarioLoad_SwitchesTheOptionOff` made a `GameParameters`, whose static
  constructor calls Unity: `ParsekRaceLaunchHold.DifficultyOverrideForTesting` gives the settings instead;
- `Race19LaneLogTests` reads `raceoverlay.py` with either line end;
- `SinglePlayerInertnessTests` runs `RaceSitesWorld.TintNewBuilding`, whose Unity calls now sit in a
  `NoInlining` helper. A scan of every method the race classes compile, on the Release build, found one more
  race method that calls Unity itself, `RaceSetupDialog.ReadFields`: the same cure;
- `test_dock_neighbours_fixtures.py`: Windows and Linux round sine and cosine differently, so the six orbit
  elements are compared within 1e-9 and every other byte exactly (`same_bytes_but_rounding`).

## MP-SETTINGS-SECTION: the Multiplayer section in Settings [BUILT 2026-12-23, branch `mp/r1-18-settings-section`; multiplayer R1-18, design 7.2; in-game proof owed]

What: in a running race the Settings window has a Multiplayer section (`UI/SettingsRaceSection.cs`),
in Basic and Advanced: the shared folder with Check and Change, what the last look at it found, the
player's name with Change, his color and suit. Both Change buttons open a page of the race setup
dialog (`UI/RaceSetupDialog.Settings.cs`), the second with the same suit pictures as Join. A
single-player save asks one flag per draw and shows nothing.

`RacePlayerSettings` is the one validator, for the pages and for `RaceCommand action=set-folder`:
- the folder: this race; this player's own folder without the race file (the file is put back);
  no race and no players (the race moves there after a stock confirmation); anything else is refused.
  Files go only where they are missing, the race file last, and are taken back when a step fails;
- the name and the look: one nobody else has, read from the folder again at Save. Only `local.cfg`
  changes; the join record in the folder stays as it is, so the others see it with the next standing
  (R3E), not before.

The folder is read only when a button is pressed. "Not checked yet." stands there in each new scene.

After its review, 2026-12-23:
- a `local.cfg` that an interrupted save left under its backup name is put back when the race session
  opens (`IRaceFolder.RepairReplace`), not while `RaceFreeze` holds writes;
- a `local.cfg` of a newer format is neither read nor replaced: every change is refused with
  `local-format-newer` and says so. A change reads the file again and keeps the keys and nodes this
  build does not know, and what the exchange noted there since;
- `local.cfg` may lack the name and the look, so a save that lost both its files takes the folder
  again (the join record there gives the name and look; without one the player sets them next).

Gates: `RacePlayerSettingsTests`, `RaceSetupFlowTests`, `RaceSetupDialogTests`, `SettingsWindowTextTests`,
`SettingsSectionGateWiringTests`, `GrepAuditTests.RaceGateReaders`. Owed: the in-game category `RaceMode`
in a race save (`SettingsPagesOpenAndClose`, with a picture of both pages) and a look at the section
itself; then T-43 (flown green, MP-SETUP-SCREENS-LANE).

## MP-SETUP-SCREENS-LANE: a lane walks the multiplayer setup screens [BUILT 2026-12-23, branch `mp/t-43-setup-screens-lane`; multiplayer T-43; test tooling, no player-visible change; flown green 2026-12-23]

What: `UiAction op=setup` (`TestCommandUiSetup.cs`, `ParsekTestCommandAddon.UiSetup.cs`) drives the
Start New window and the Create, Join, Continue and Settings pages by name and text, at the main menu
too, and checks the input locks with every page. `op=state window=settings` reads the section's folder,
status and player. `ExitToMainMenu` also leaves the Space Center. The harness step `raceSave` spoils a
race save for the Continue page. Lane RACE-19-setup-screens walks all of it and makes a real race.
The lane opens Parsek's main window before Settings, in both visits: the seam refuses a window behind a
closed main window, and `Race19LaneLogTests` asks the seam's own rule (`mp/r1-followups`, 2026-12-23).

~~Known limit: a race save that lost its WHOLE `Parsek/Race/` folder opens from Continue, but Settings
cannot take a folder for it, because nobody knows the player's name then.~~ Fixed 2026-12-23
(MP-SETTINGS-SECTION): the folder is taken first, the name comes from the player's join record in it,
and without one he sets it afterwards.

Gates: `TestCommandUiSetupTests`, `SettingsRaceButtonTests`, `Race19LaneLogTests`, harness
`GuiCensusSeamVerbTests`, `RaceSaveHarnessStepSpecTests`, `RaceSaveHarnessStepTests`. First flight of
RACE-19-setup-screens: `2026-12-23_0802`, PASS, 113 s. Its picture steps came later (MP-SETTINGS-HEIGHT).
The line on the sharing and `Sync now` came with R4-09's second half: `RaceSettingsText.Sync`, `RaceSyncDriver.RequestSyncNow`.

## MP-CREATE-JOIN-PAGES: create or join a multiplayer game from the main menu [BUILT 2026-12-22, branch `mp/r1-15-create-join-pages`; multiplayer R1-15 and R1-17, design 7.2; pages flown green in lane RACE-21, 2026-12-23]

What: the two Create pages of the setup dialog (`UI/RaceSetupDialog.Create.cs`) over a pure form
(`RaceCore/RaceSetupForm.cs`) and one text for each reason of a refusal (`RaceCore/RaceSetupText.cs`).
The two Join pages (`UI/RaceSetupDialog.Join.cs`, `RaceCore/RaceJoinForm.cs`) show the game in a shared
folder and the seat, or start over in a player's seat. The checks, the create and the join are
`ParsekRaceSetup`'s.

Decided in it:

- **The suit row says "Your color and suit" and shows four pictures** (owner, 2026-12-22), the ones
  stock's crew list has. The vintage and the future one are in their expansion's bundle: without it
  the player color fills the tile, and the suit can still be picked.
- **Next on the first page runs every check of the create,** so the second page has nothing that can
  be wrong but a folder that changed meanwhile.
- **Stock's difficulty panel stands in the page's place,** and the settings that count are the ones it
  hands back. If it cannot open, its four presets stand on the page.
- **In Join a taken suit is greyed and says who has it,** worked out as the join itself does it. The
  form refuses to pick it (`RaceJoinForm.Pick`), whatever Unity's toggle group turns on.
- **A player whose files are still arriving is not a refusal:** the page says so and Join waits for a
  tick.
- **Starting over asks first,** in stock's confirmation dialog, and says what the others lose. The
  folder is read again before the question, since the player can have shared a flight meanwhile.
- **Every button reads the fields first,** the difficulty button too. A field without a hint gets a
  blank one: stock would show the text it opened with, so a cleared field looked filled in.
- **The colors come from `RaceLookTable` alone,** each with a dark edge: light purple and green show on
  a light tile as on a dark one.
- **A page higher than the screen scrolls, its buttons do not.**

- **"Allow play without scoring" is on the second Create page,** ticked at first, and the Join page says
  what the creator picked. So far it is only written down: the check it governs is R1-20's.

Left: the tree and part check (R1-20). Owed on
the PC: RACE-21, once also on an install without expansions (the color blocks), and stock's panel at
UI scale 1.5 and 2 stays stock's own fault.

Gates: `RaceSetupFormTests`, `RaceJoinFormTests`, `RaceSetupTextTests`, `RaceSetupFlowTests`; in game `RaceSetupMenu`.

## MP-RACE-CONTENT-TABLE: what counts as a stock part in a race [BUILT 2026-12-22 but for the table itself, branch `mp/r1-19-content-table`; multiplayer R1-19, design 6.1, 7.2, 7.15; no player-visible change; OWED: the three dumps on the PC]

What: a race can name a table of the stock tech tree and of every countable part with its gameplay
values. `RaceCore/GameplayFingerprint.cs` reads the values, `RaceContentTable` / `RaceContentTables`
hold the tables embedded in the DLL, the in-game `RaceDevTests.DumpRaceContent` (lane RACE-22) dumps an
install and `scripts/race/build_content_table.py` makes the table from three dumps.

Decided in it:

- **Every known version of a part counts** (owner, 2026-12-22, Q-27): stock's, ReStock's, ReStock+'s,
  each taken whole. A module missing from a part is a change, and so is one more of a kind it
  has; a module of a new kind is only named.
- **A build without a table names none.** Create leaves `contentTableId` out, and such a race is
  compared with nothing for good. Nothing can name an id before its file is frozen.
- **Dumps hold numbers and hashes, no config text:** they are committed and the repository is public.
- **Only KSP's own modules are in a table,** or the tools of the dumped install would be asked of
  every player.

Owed: fly RACE-22 on stock-tree without ReStock, with it, and with ReStock+, run the script and commit
the four files (`docs/dev/plans/multiplayer/r1-mode-and-setup.md`, R1-19 "Making the table"). These
joined the list of values since the first build: an engine's
propellants and a gimbal's range (2026-12-22), and the flow, lift, parachute, heat shield, decoupler and
antenna values and the upgrade blocks (2026-12-23), then, on `mp/r1-19b-value-list` after a review, how a
part holds heat, breaks, floats and passes fuel, intakes, radiators, motors, command modules, what a part
uses, experiments, the base variant, and the stock resources. A changed resource makes every part that
holds or uses it changed. On `mp/r1-followups` (2026-12-23) a panel's `sunTracking`, an experiment's
`scienceValueRatio` and the rate of an SAS unit that stands alone joined, and a key written twice counts
as stock reads it: first line or last, key by key (the plan lists them). `ModuleEnginesFX` counts as `ModuleEngines` (so for RCS), or a visual mod that
renames the one to the other would cost its player every engine. What stays unread, with the reasons, is
in the plan. Last, the same day, what stock reads of an engine's `minResToLeave` and an SAS unit's `RequireCrew`
joined (a resource's `varyTime` did not: only the editor's text reads it), then the `DumpExcess` of what a converter makes, and KSP's physics settings
and nine numbers of every planet (`RaceWorldValues`, dump format 3). **With that the list is frozen.**
The comparison at Create, Join and load is R1-20 (MP-RACE-CONTENT-CHECK).

Gates: `GameplayFingerprintTests`, `RaceContentTableTests`, `scripts/race/test_build_content_table.py`.

## MP-UNCOUNTED-PARTS-WARNING: a flight with parts that do not count says so while Revert still works [BUILT 2026-12-23, branch `mp/r1-20-content-check`; multiplayer R1-22, design 7.12; idle until the first content table is committed (MP-RACE-CONTENT-TABLE); in-game proof owed]

What: `RaceCore/UncountedParts.cs` sorts a vessel's parts into the ones outside the game's part sets and
the counted ones with other values; `RaceWorld/UncountedPartsWarning.cs` posts one screen message with
up to three part titles as the player's vessel leaves the launch site and when a dock or an engineer
brings another such part. An engineer's part is heard by stock's attach event (2026-12-23): the kerbal
who builds is the active vessel, so the ship's own change was passed over. Stowed parts are read as well, launch clamps never.

Not told: a game whose tech tree differs says so before it loads (MP-RACE-CONTENT-CHECK), so its flights
do not repeat it; and what a kerbal carries in his own inventory is not read, like in the design's
rule, which goes by the ghost snapshot.

Owed: the first flight of RACE-15 (a launch with an uncounted part; authored 2026-12-23), once a table is
committed; a dock with another such part, which no lane has.

Gates: `UncountedPartsTests`, `UncountedPartsWarningTests`, `SinglePlayerInertnessTests`.

## MP-RACE-CONTENT-CHECK: a multiplayer game knows whether this KSP's tree, parts, physics and planets are its own [BUILT 2026-12-23, branch `mp/r1-20-content-check`; multiplayer R1-20, design 7.2, 7.3; idle until the first content table is committed (MP-RACE-CONTENT-TABLE); in-game proof owed]

What: `RaceCore/RaceContentCheck.cs` compares the tech tree, upgrades, experiments, science
multipliers, resources and counted parts that `RaceWorld/ContentProbe.cs` reads, once per process, with
the table the game names. It is asked before a create or a join makes anything and before a save's
first scene. Where play without scoring is allowed the player is asked in stock's confirmation dialog,
with the first three differences; where it is not, the game is refused. `RaceSession.ContentDiff` has
the accepted difference for the launch warning (R1-22) and the export (R3E-25).

Decided in it:

- **A question answers later, so the start is asked twice.** `ParsekRaceContentGate` turns the start
  back, and Continue starts the same game with a pass that lives for that one call.
- **What a player lacks is no difference:** a counted part, an upgrade or an experiment that is not
  installed. Without an expansion they are missing, and there is less to score with.
- **Only the main menu asks.** A race save loaded from inside another game (no stock button does it)
  is turned back to the main menu with a message that says to open it there. F9 and the pause menu's
  Load never pass `Game.Start`, so they are not asked either.
- **The Create page's `Check` and `Next` do not judge the content:** whether the game allows play
  without scoring is on the second page.
- **If the dialog cannot be built, the save loads** and the text is a screen message.
- **What could not be read keeps nobody out of his save** (the lead, 2026-12-23): a failed read is not
  held, the next question reads again, and at load it is a warning whatever the setting, with a text that
  says the game could not be compared. Create and Join still refuse when unscored play is off.
- **The physics settings and the planets count as well** (2026-12-23, branch `mp/r1-followups`): `Physics.cfg`
  and stock's debug menu change every part's drag, heat and strength at once. `WorldValuesProbe` reads the
  loaded values at every question, `RaceContentCheck.WithWorld` compares within 0.1 percent, in Sandbox too.
  Not caught: drag shapes edited in `PartDatabase.cfg`, terrain, a slider moved during a flight (spike S9).

RACE-9 has flown green with these two cells (`ContentProbeMatchesRnD`, `PhysicsChangeIsNamed`, `2026-12-23_1006`). Owed: once a table is committed, the second `Game.Start` after
Continue at the main menu (SITES-2), the refused load (RACE-17, authored 2026-12-23), and the
question on the Create and Join pages (a step of RACE-19 on an install that differs).

Gates: `RaceContentCheckTests`, `RaceWorldValuesTests`, `RaceContentGateTests`, `RaceContentSetupTests`, `RaceSetupDialogTests`.

## MP-START-NEW-WINDOW: Start New asks Singleplayer or Multiplayer, and the multiplayer pages behind it [BUILT 2026-12-22, branch `mp/r1-14-start-new-window`; multiplayer R1-14 with the Continue page of R1-26, whose notes came 2026-12-23 on `mp/r1-26-continue-notes`, design 7.1, 7.2; lane RACE-21 flown green 2026-12-23, `2026-12-23_1011`]

What: `Controllers/ParsekRaceMenu.cs` puts `UI/RaceSetupDialog.cs` behind the main menu's Start New.
Singleplayer calls what the button called before; Multiplayer opens the setup dialog's first page.
Which page follows which button is pure (`RaceCore/RaceSetupFlow.cs`), and so is the list on the
Continue page (`RaceCore/RaceSaveListing.cs`; `RaceWorld/RaceSaveScan.cs` reads one save per frame).

Decided in it:

- **A failure opens stock's window.** Every new single-player game now passes through this one, so a
  page that cannot be built is logged and the kept callback runs.
- **One input lock for all pages, given back in `Press`,** because stock's `OnDismiss` runs on Escape
  only. A window something else closes gives it back too.
- **A button whose page has not landed is greyed** by the flow itself: `RaceSetupFlow.Next` answers
  the same page. Built since: Create (R1-15), Join (R1-17).
- **The window logs under `StartNew`, not `Race`.** Every harness lane boots through the main menu, and
  a race line in a single-player lane reds `run_index.py race-leaks` and RACE-20. Only the Continue
  page logs under `Race`.
- **Continue calls the private code behind Resume Saved** (`MainMenu.OnLoadDialogFinished`). A game
  version without it greys `Load` and points at Resume Saved.
- **Names are shown as they were typed, never read as text styles,** on every page and in Settings:
  `RaceText.TypedName`, for labels with rich text off. `RaceText.CleanName` stays for the others.

Fixed after the review and the first flight of RACE-21 (`2026-12-22_2300`, PARSEK-FAIL "locks after
Cancel", build c09702588), flown green since (`2026-12-23_0648`):

- A greyed save could be loaded: Unity's `ToggleGroup.Start` turns its first toggle on when none is,
  greyed or not. A row that does not load is never picked, and a group with nothing picked stays so.
- With no or one folder in `saves/` the search ended inside stock's `SpawnPopupDialog` (it updates the
  new window before it returns it) and left a window whose buttons were dead. It now waits for the
  window's next update.
- The search window stayed open when the list after it could not be built.
- A window stock failed to finish stayed on the screen: stock names it last, so closing it by name found
  nothing. It is closed by the object now, the two questions' too, and RACE-21 asserts after every way
  out that no window of ours is left.
- The list opened part way down: stock scrolls a new list to its top before the rows have their size.
- The red itself was the test's: it counted stock's own lock `MenuNavigation`, which every window with
  keyboard navigation shares and removes when it closes, stock's new game window too. The cell now
  compares the names of the locks without that one and `applicationFocus`, and prints them.

Fixed on `mp/r1-picture-flaws` (2026-12-23) from the pictures of RACE-21 `2026-12-23_0648`:

- "Check again" touched both edges of its button: stock never widens a button that has a width. Each
  button now grows to its text and a margin, a player's name is cut inside its own, and RACE-21
  measures every button on every page.
- Join's second page counted the players twice: the answer of the first page came along. A page's
  answer is now dropped when the page changes, so an old one is not there on a later visit either.
- Create and Join showed no answer beside "Check" at UI scale 1.5 because the test never pressed Check
  there; the one at scale 2 was the old answer of the visit before. The test now presses it.
- Join showed "Mun or bBust/b" for a name typed "Mun or <b>Bust</b>".
- Singleplayer / Multiplayer stood 72 further right than stock's game types, which have the flag column
  beside them. RACE-21 compares the two.
- `r114-start-new-singleplayer` showed the choice another cell had picked, which the window remembers.

The rest of R1-26 (2026-12-23, branch `mp/r1-26-continue-notes`):

- **The page itself picked the save without its files** (RACE-19 and RACE-21, `2026-12-23_1007` and
  `_1011`): it took the last played save that loads. It takes the last played one without a note, or none.
- **Two notes joined:** the shared folder is not found, and two saves of the same game and player. The
  folder is asked for once per row, one a frame, after the rows are up. No file says which of two such
  saves is the copy, so each names the other; the paused sharing is R3E-20's.
- **A folder on a network is not asked for and gets no note.** Windows can hold the question for many
  seconds, Parsek starts no thread, and the plan allows none before Q-18 is answered. Windows is asked what
  that one drive letter is (`GetDriveTypeW`): Mono's `DriveInfo` asks every drive first, also one whose PC
  is off, and throws for a letter nothing has, so that save looked in order. RACE-21's save with the missing
  folder now names a free letter.
- **"Check again" still had about 3 px a side:** 8 is what stock leaves on both sides together. A button
  now gets the room stock's Cancel has around its word, and RACE-21 compares the two.
- **A save cut off while `local.cfg` was swapped is read right:** the old file is read under its `.bak.`
  name, and only the started game puts it back.
- **Texts about the multiplayer game say "game", not "race".** "Space Race" stays the window's name.

Owed: a flight of RACE-19 and RACE-21 with the new checks. The last sync beside "Last played" shows once
the sync driver writes `lastSyncRealTime`.

Gates: `RaceSetupFlowTests`, `RaceSetupDialogTests`, `RaceSaveListingTests`; in game the category
`RaceSetupMenu` (RACE-21).

## MP-RACE-CREATE: Parsek creates a race and the save it is played in [BUILT 2026-12-22, branch `mp/r1-10-create-race`; multiplayer R1-10, design 6.1 to 6.5, 7.2 to 7.4; no player-visible change: only the seam verb `RaceSetup action=create` reaches it until the setup dialog (R1-15)]

What: `Controllers/ParsekRaceSetup.cs` makes a race from a `RaceCreateRequest`, a game mode and the
difficulty panel's `GameParameters`. `RaceCreatePlan` (pure) checks everything and builds the bytes
of `race.cfg`, `player.cfg` and `local.cfg`; `Run` writes them.

Decided in it:

- **All or nothing.** The new save first (stock's `GamePersistence.CreateNewGame`, the three local
  files, the race mark, `persistent.sfs` read back), then the shared folder, `race.cfg` last because
  it is what makes the folder a race. A step that fails removes the save and this create's own shared
  files; `left-behind` is added to the reason when it could not, a drive or share that dropped
  included. A lock a sync program holds for a moment is waited out on the main thread, which stands
  still for at most 150 ms per rename and per undo (the main menu, never a flight).
- **What a crash of the game leaves**, because nothing undoes it. Before our write of
  `persistent.sfs`: an ordinary save with no race. After it: a race save whose race is not in the
  folder (`no-race:not-found`); the player deletes it, or creates again under another name. After the
  shared `player.cfg` too: this player's record in `players/` as well, and Create then refuses that
  folder (`folder-has-players`) until he empties it or names another one.
- **Two players create in one synced folder at the same moment: both creates succeed,** because
  neither PC sees the other's files yet. The sync program keeps one `race.cfg`. The player whose file
  stays plays on and sees nothing of the other: `player.cfg` carries the `raceId`, so the other
  record takes no seat, site, look or name in his race. The other player has a save whose folder
  holds another race (`other-race`): nobody can join his race; he deletes that save and joins the
  one in the folder. A record with no `raceId` counts as this race's.
- **Nothing existing is touched.** A save folder or a race that is there is refused, shared files are
  created and never replaced, and an undo removes only what the same call wrote.
- **Every write asks `RaceFreeze`.**
- **A name reads back exactly as typed**, or the create is refused. One with an invisible character
  (zero-width, direction mark, joiner, so a family emoji too) is refused as `race-name-invisible` or
  `display-name-invisible`.
- **Forty-three stock settings are the race's difficulty** (`RaceDifficulty`), quickload, revert to
  launch and revert to editor among them; a test compares the list with the stock classes.
- **The part sets offered are the creator's installed ones** (owner, 2026-12-22): a request that
  names none gets them.
- **No path is logged or sent over the seam.**

Gates: `RaceCreatePlanTests`, `RaceSetupRunTests`, `RaceFolderCheckTests`, `RaceInstallCheckTests`,
`RaceManifestWriteTests`, `RaceDifficultyTests`, `RaceFolderWriteTests`, `TestCommandRaceSetupTests`,
harness `RaceSetupSourceSyncTests`. Owed: the in-game proof, lane RACE-1 (T-13).

## MP-RACE-TEST-GAME: a race the test tools make is a test game and says so [BUILT 2026-12-22, branch `mp/t-13-race-1-lane`; multiplayer R1-23, design 7.12; no player-visible change until a lane's folder is shared]

What: `race.cfg` has the key `testGame`, fixed at creation; a file without it is a normal game, so
the golden race and every race made before it stay normal. `RaceSetup action=create` sets it,
nothing else in the mod does, and a join copies the file. `RaceManifest.Title` puts ` - Test game`
after the name, on the Continue page and the Join page (R1-17); the Space Race window (R4-09) will
use the same member. The rule that needs it, scoring a flight the test tools flew, is R6-01.

Gates: `RaceManifestWriteTests`, `RaceCreatePlanTests`, `RaceSaveListingTests`,
`FormatGoldenRaceTests`, `GrepAuditTests.RaceTestGame_*`. Owed: the first flight of lane
RACE-1-setup-create-join (T-13, authored 2026-12-22), which reads it in the game.

## MP-RACE-SET-FOLDER: a running race's shared folder can be named again [BUILT 2026-12-22, branch `mp/t-13-race-1-lane`; multiplayer T-12, design 6.1, 7.2; the player reaches it through MP-SETTINGS-SECTION]

What: `RaceWorld/RacePlayerSettings.TrySetFolder` checks the path with the setup dialog's rules, wants
a folder that takes a write and holds this very race, and writes `local.cfg` whole in place of the old
one. The running session uses the folder at once. Whatever is refused changes nothing.

Gates: `RacePlayerSettingsTests`, `RaceFolderWriteTests`, `TestCommandRaceCommandTests`, harness
`RaceCommandSourceSyncTests`. Owed: the first flight of lane RACE-1-setup-create-join (T-13).

## MP-RACE-CALENDAR: the race's dates are shown in its creator's calendar, a planet pack's too [BUILT 2026-12-22, branch `mp/r4-01-calendar-ladder`; multiplayer R4-01, design 6.6; no player-visible change until the board (R4-07, R4-10)]

What: `race.cfg` and the race mark carry `calendar`, read from `ParsekTimeFormat.Calendar` when the
race is created: `KERBIN`, `EARTH`, or a mod's lengths of a minute, an hour, a day and a year in whole
seconds (`60 3600 36000 15768000`). `RaceCore/RaceCalendar.cs` writes and reads it, and the install
check, which a create and a join both run, refuses a race whose calendar it cannot read
(`calendar-unknown`).

Decided in it:

- **Dates are compared as seconds of game time**, never through a calendar, so neither the race's
  calendar nor a player's own clock setting can change who is first.
- **The lengths travel in the file**, not the name of a mod: a player without the creator's calendar
  mod still reads the same days. Equal lengths are one text, stock's name first.
- The second Create page says which days the dates count in; a planet pack's by their lengths
  (`RaceSetupText.DaysOf`), since the file carries no name of them.

Gates: `RaceCalendarTests`, `RaceInstallCheckTests`, `RaceJoinPlanTests`, harness `RaceSetupSourceSyncTests`.

## MP-SPACE-RACE-WINDOW: the board of a multiplayer game on screen [BUILT 2026-12-23, branch `mp/r4-04-board`; multiplayer R4-09 to R4-13, design 7.13; first look in the game owed]

What: `Parsek - Space Race`, opened from a `Space Race` button in the main Parsek window of a running
multiplayer game. The board of MP-RACE-BOARD by milestone or by date, a block per player with points,
frontier and space center, a hover that says why a date counts or not and how to see that flight, and per rival a switch that
shows or hides that rival's flights. It wears the look of stock's own dialogs
(`UI/StockSkin.cs`, as spike S6 proved it, with the on/off switch taken from stock's prefab). What
each part shows: `docs/dev/design-gui-inventory.md` 3.7d.

Owed:
- a look at it in the game (the copied skin, the switch, long names at the smallest width): the
  pictures of GUI-4, and the cells `SpaceRace` (RACE-9) and `SpaceRaceFlight` (RACE-10, T-35);
- the show or hide choice does nothing until rivals' flights are drawn by it (R3W-13);
- the rivals' dates (see MP-RACE-BOARD).

Gates: `RaceBoardPresentationTests`, `StockSkinTests`, `RacePlayerSettingsTests`, `TooltipEchoBudgetTests`,
`ParsekUIWindowSetCharacterizationTests`, `EscapeCloseTests`, harness `GuiCensusSeamVerbTests`.

## MP-RACE-MESSAGES: a message when a rival takes a first, or loses one to you [BUILT 2026-12-23, branch `mp/r4-07-messages`; multiplayer R4-07, design 7.8]

What: after a run of the exchange that could take the rivals' results in, `RaceMessages.Since` compares the
board with what this player was last told (`TOLD` in the save's `local.cfg`) and
`RaceSyncDriver.Post` says what is new, once: "Bogdan took Mun Landing: day 30 beats your day 42".

The player's rules it builds:

- Only a first that is or was yours, and is or was a rival's, is worth a message.
- What changed while the game was closed is told at the next Space Center or Tracking Station, once. A
  newcomer is told nothing about how things stood when they came.
- More than two changes at once are one message that names the window. During a flight there is none.
- A rival whose files cannot be read now has lost nothing.

- A message that comes while a scene loads is shown once the scene stands, but not in the main menu.

Log: `[RaceBoard] Holder changed: milestone=.. from=.. to=.. ut=..` for every change (20 a run, then a
count), and `[RaceSync] Message posted: ..`.

Owed: a real change of hands, which needs R3E-11 and R3E-18; the lane is T-32 RACE-7.

Gates: `RaceMessagesTests`, `RaceSyncTickTests`.

## MP-RACE-BOARD: who holds each first, and the points, worked out from the shared standings [BUILT 2026-12-23, branch `mp/r4-04-board`; multiplayer R4-03 to R4-06 and T-30, design 7.8; shown by MP-SPACE-RACE-WINDOW]

What: at the end of every run of the exchange `RaceBoard.Compute` reads each player's newest usable
standing and gives, per row of the ladder, everybody's dates, which one counts, who holds the row and
what each holder gets. The session keeps the last one (`RaceRuntime.Board`), the log says `[RaceBoard]
Board computed: players=N rows=M held=K` when it changed, and `ListHandles kind=board` reads it back.

The player's rules it builds:

- The earliest date holds the first, compared in whole seconds of game time. Players in the very same
  second share its points exactly (counted in twelfths).
- A date counts only while the player shares a flight of that mission that was being recorded at that
  moment, up to a second outside it. Else it is shown at 0 points and the next date holds.
- A player on a newer Parsek counts as stated, marked "not checked here". A body this game does not have
  is marked and counts all the same.
- With a ladder or a race file this build cannot read there is no board; sharing goes on.

Owed: no rival's standing is read before R3E-18, so in a game the board holds only the player's own
dates until then (MP-MILESTONE-DATES); the messages (MP-RACE-MESSAGES) wait for the same.

Gates: `RaceBoardTests`, `TestCommandBoardReadbackTests`, `RaceSyncExportTests`, harness
`ListHandlesSourceSyncTests`.

## MP-OTHER-MODS-AND-SETTINGS: the Space Race window names what a player's game differs in [BUILT 2026-12-23, branch `mp/r3e-15-disclosure`; multiplayer R3E-15 and R6-05, their mods and settings; design 7.12]

The player's rules it builds:

- Every share says which mods the player's game has and what its difficulty settings are now.
- A `!` stands before the name of a player whose mods or settings are not those the multiplayer game was
  made with, and the hover names them. It blocks nothing and changes no points.
- Only stock's difficulty settings count, never those of Parsek or another mod.

Owed: that the test tools ran in the save (with R3E-08, PR 3520), the milestones completed from the debug menu
(R3E-09), parts this game does not have and a newer Parsek (R6-06, after the import).

Gates: `RaceDisclosureTests`, `RaceSyncExportTests`, `StandingCodecTests`, `RaceDifficultyTests`.

## MP-RACE-END: the Space Race window and a message name the winner when the end date has passed [BUILT 2026-12-23, branch `mp/r6-07-final-board`; multiplayer R6-07, R6-08, design 7.10, 7.13]

What: the window shows the real time left. After the end it opens on the final board, with the winner or the joint
winners above it, and `Now` shows the present one. "The race is over: Ana wins" is said once per
player, also weeks late; a share from before the end that arrives later is told only when it changes who holds
what. A first that changes hands after the end sends no message.

Owed: a look at both sample boards in the game (GUI-4, RACE-9), a race that ends on two PCs (T-57).

Gates: `RaceMessagesTests`, `RaceBoardPresentationTests`, `RaceSyncPruneTests`.

## MP-RACE-NOTES: the board says what is wrong with a player's shared files, and what came late [BUILT 2026-12-23, branch `mp/r6-04-notes`; multiplayer R6-04, R6-06, design 7.10, 7.12, 7.15]

What: at a player's name, after a `!`: files in the folder were changed and how it was noticed, who saw another version of
whose share, a newer Parsek, and the parts this game lacks (`RaceCore/RacePlayerNotes.cs`, `UI/SpaceRaceText.cs`). On a date
after the end: `<` for one that was shared before it and seen here more than an hour after it (`RaceFinal.NoteShares`).

Decided in it:

- **Nothing here moves a point.** A late share counts, and so does the last good share of a changed folder.
- **The sentence names the folder, never a culprit** (7.15).
- **Two games of one race can show another `<`**: it says what this PC saw, so `SameFilesSameBoardPropertyTests` leaves it out.
- **The missing parts are those of the flights opened here in this visit of the save** (`SyncMemory.MissingParts`): the shares
  carry no part list.
- In the 248 characters of the hover the changed files come first. The names of settings, mods and parts shorten to a count before
  a disagreement or a newer Parsek is left out.

Owed: a look at it in the game (GUI-4's board after the end has a late date and, since this branch, the blocked retake it was meant to show).

Gates: `RacePlayerNotesTests`, `RaceFinalTests`, `TooltipEchoBudgetTests`, `TestCommandBoardReadbackTests`.

## MP-NO-RETAKES: the house rule "no retakes" and the board at the end of a race [BUILT 2026-12-23, branch `mp/r6-02-no-retakes`; multiplayer R6-02, R6-03, design 7.10, 7.11]

The player's rules it builds:

- In a game with "No retakes", a date first shared after the player's game had seen a rival's real, clean
  flight to the same first is worth nothing. A date flown before that keeps counting, and flying an
  earlier one never takes it away.
- When the end date has passed, each player's last share from before it counts. The highest share number says which
  is the last one, not the clock. Everybody with the most points wins; nobody does without a first.
- What is first shared after that still shows on the board, with a `>`.

Who had seen what is in the shares since MP-WITNESS. "Arrived late" is MP-RACE-NOTES. The window and the
messages: MP-RACE-END.

Gates: `NoRetakesTests`, `RaceFinalTests`, `KeepRuleTests`, `RaceSyncPruneTests`, `TestCommandBoardReadbackTests`,
`TooltipEchoBudgetTests`.

## MP-TOOL-MARKS: a flight flown with a cheat, debug or test tool scores nothing [BUILT 2026-12-23, branch `mp/r6-01-tool-marks`; multiplayer R6-01 with R3E-10, design 7.12; nothing notes a tool yet]

The player's rules it builds:

- From the moment a tool was first used, every milestone the mission reaches is on the board with a `!`
  and worth nothing, also after the tool is switched off. What the mission had reached before still counts.
- Such a date does not hold the first either: the next player with a clean date gets it.
- In a test game the test tools alone take nothing away. Any other tool does there too.
- A tool only a newer Parsek knows counts as a tool.

Owed: noting the tools as they are used (R3E-08, R3E-09), so until then no flight carries one, and the
milestones completed from the debug menu (with R3E-09).

Gates: `FlightToolsTests`, `RaceExportSourceTests`, `RaceSyncExportTests`, `TestCommandBoardReadbackTests`,
`TooltipEchoBudgetTests`, harness `ListHandlesSourceSyncTests`.

## MP-STAND-WINDOWS: what a player shares says which vessels and flags each flight left and until when [BUILT 2026-12-23, branch `mp/r3e-14-leftovers`; multiplayer R3E-14, design 6.1, 7.7; no player-visible change until rivals' leftovers are shown (R3W-11, R3W-23)]

What: a standing holds one row per vessel a shared flight left in the world (`LEFTOVERS { L { recordingId
fromUT untilUT vtype } }`) and one per flag planted in one (`FLAGS { F { ... ut pickupUT } }`).
`StandWindowQuery` tells the vessels; `[RaceSync] exported ... leftovers=N flags=N` counts both.

The player's rules it builds:

- A lander, station, rover, base or probe that a flight ended with stands until it is flown again, another
  flight docks to it, boards or grabs it, or it is recovered, deleted or lost. Debris, kerbals and parts
  placed on the ground are not told.
- The dates are those of the whole timeline, so a rewind changes none of them: only a flight taken back does.
- A flag stands until a kerbal picks it up, or it is recovered or deleted in the Tracking Station, or it is
  knocked over in a flight that is shared. Its texts are shared as typed.
- A mission that cannot be shared right now keeps its vessels and flags as they were last shared, and a
  vessel or flag that was shared as gone does not come back meanwhile.

Known limit: a vessel that ends while no flight is recorded and that Parsek only finds missing later has
the date it was found missing (`VesselEnded`, R3E-13).

Gates: `StandWindowQueryTests`, `RaceExportStandsTests`, `RaceSyncExportTests`, `StandingCodecTests`,
`StandingCodecRoundTripTests`, `StandingDigestTests`.

## MP-MILESTONE-DATES: what a player shares says when each milestone was reached [BUILT 2026-12-23, branch `mp/r3e-11-milestones`; multiplayer R3E-11, design 6.1, 7.8, 7.11; the Space Race window shows the player's own dates by it]

What: a standing holds one row per date a once-ever stock milestone was reached at
(`MILESTONES { M { id ut recordingId since } }`), on the race's ladder or not. `MilestoneTable` makes them
of the effective ledger rows and the shared flights; `[RaceSync] exported ... milestones=N withoutFlight=N
leftOut=N` counts them.

The player's rules it builds:

- After a rewind and an earlier flight that got there again both dates are shared; the board takes the
  earlier one that counts.
- A date the ledger books to no flight takes the flight that was being recorded then. One reached while
  Parsek was not installed never does, and scores nothing. Nor does one of a flight that was discarded:
  a race save marks such a ledger row (`flightGone`), else a landing the player threw away would score as
  the landing of an earlier flight that was still under way.
- A date goes with its flight: while a mission waits for its files, or after it was taken back, its dates
  are not shared either.
- **Since when a date is shared stays.** Looking into yesterday's save takes the later dates out of the
  next standing and coming back puts them in again with the number they had, so nobody loses a first
  under "no retakes" by that. Every standing the player keeps is asked, not the newest alone.

Tried on four real career ledgers (T-52, `RealLedgerBoardTests`): every ladder step they flew scores,
and the five dates of the largest one that name no flight stay without one.

Owed: a mission shared as it was last shared (R3E-27) has to bring its dates along.

Open (MP-MILESTONE-UNREADABLE-FLIGHT): the mark is not set when a mission is dropped at a cold load
because the file of its first or active flight cannot be read while the save names the mission twice
(committed and active). `KeepRowsOfRecordingsThatFailedToLoad` clears the flight from the rows while the
race-only facts are still off (`FactCapture`, armed after `ParsekScenario.OnLoad`), so another flight that
covers the date can take it. Rare, and it needs a damaged file. A fix has to know during `OnLoad` that
the save is a running race, which `RaceGate` does.

Gates: `MilestoneTableTests`, `RaceSyncExportTests`, `RaceExportSourceTests`, `StandingCodecTests`,
`GameActionSaveRoundTripTests`, `StandingCodecRoundTripTests`, `StandingDigestTests`.

## MP-RACE-LADDER: the milestones a race is scored by, as data [BUILT 2026-12-22, branch `mp/r4-01-calendar-ladder`; multiplayer R4-02, design 7.9; no player-visible change until the board (R4-04)]

What: `RaceCore/LadderStandard1.cs`, 89 rows and 488 whole points, each row the stock milestone ids that
reach it. The install check refuses a race with another ladder (`ladder-unknown`).

Every row can be judged from the ledger. Read in the decompiled stock code and in
`GameStateRecorder.OnProgressComplete`, and every step has been booked in a flown lane or fixture
(Landing, SurfaceEVA, FlagPlant and ReturnFromSurface on the Mun by lane CS-7; a splashdown on Kerbin
only). The ledgers of the committed fixtures hold 29 of the 89 rows: most flybys and orbits, a landing on
the Mun and on Duna, the return from Mun orbit. The other 60 use the same stock nodes at another body and
have never been booked in one: every kerbal on the surface, every return but the Mun's from orbit, and
all of Minmus, Moho, Eve, Dres, Jool and Eeloo past the flyby. What a player may not expect, and what
R3E-11 has to handle:

- **A crew that changes ships in orbit does not earn "return from the surface".** Stock reads the log of
  the parts that touch down on Kerbin, and the lander that holds the landing stayed behind.
- **A flyby can happen with no flight running**: a ship coasting into a sphere of influence while the
  player is in the Tracking Station. The row then names no flight, and R3E-11 has to find one that covers
  the date, or it stays unverified at 0 points. Its own test case there; the other steps need a flight.
- **Another ship's flyby during a flight names the flight being flown**, not the ship that did it.
- R3E-11 reads a flight's range from `Recording.StartUT` / `EndUT`. The save's `explicitEndUT` alone ends
  before the moon rows of the seven Jool, Duna and Eve moon-hop fixtures.

Gates: `LadderStandard1Tests`, `RaceInstallCheckTests`, `RaceJoinPlanTests`, harness `RaceSetupSourceSyncTests`. Owed: the
in-game cell `SpaceRace.LadderMembersExistInStock` (Space Center, any save), on lane RACE-9-sc-batch
(T-29, authored 2026-12-23, not flown).

## MP-RACE-JOIN: a player joins a race, or starts over in his seat [BUILT 2026-12-22, branch `mp/r1-11-join-race`; multiplayer R1-11, design 6.1 to 6.5, 7.2 to 7.4; no player-visible change: only the seam verb `RaceSetup action=join` reaches it until the setup dialog (R1-15)]

What: `ParsekRaceSetup.Join` makes the save of a race that is already in the shared folder.
`RaceJoinPlan` (pure) picks the seat, site and look, refuses with one reason or builds the bytes;
the write order and undo are the create's (`RaceSavePlan` is the shared half).

Decided in it:

- **All or nothing.** The save first, then the one shared write, `players/<id>/player.cfg`. Then the
  players are read again; when somebody who joined at the same moment holds that seat, everything is
  undone and the join runs again with what is free now, three times at most.
- **Who has a seat is `RaceSlots.RacePlayers`:** the player at site 0 always (the creator; his seat
  is kept while his record is not there, and a fast clock costs him nothing), then whoever has
  shared, then join time, then player id. Shared means `standings/` holds a file; a listing that
  fails counts as shared. All of it lies in the shared folder, so every PC seats the same four, and a
  late record with an early join time never pushes out a player who has shared.
- **Of two on one site the later one moves before his first launch** (owner, 2026-12-22). The rule
  is `RaceSlots.Settle`: join time, then player id; whoever has flown stays. A launch that is not
  shared yet is known to the player's own PC only: it ends his own move and changes no seat.
  `moveToSlot` of `RaceCommand action=status` tells it. The move is MP-LATER-JOINER-MOVES.
- **A join never ends as the second player at a site.** Somebody who was there first, or who has
  shared from it, keeps it: the joiner is undone (`seat-taken`) and tries the next free site, and
  with none left he is refused (`race-full`).
- **A `race.cfg` without `PART_SETS` is refused** (`race-unreadable missing:PART_SETS`): it would read
  as a race with no extra parts.
- **A player folder that does not read keeps its seat**, and so does a creator whose record has not
  come. A join is then refused (`players-arriving`) unless the player says to join anyway, and site 0
  is never handed out.
- **Starting over keeps the seat, the site, the look and the name.** It writes nothing to the shared
  folder, always makes a new save, and never deletes a file of any player.
- **The record names its race** (`raceId` in `player.cfg`), and a record of another race has no seat,
  site, look or name here: a creator whose race lost its folder joins the one that stayed under his
  own name. A record that names no race counts.
- **Install differences are told by name** and refuse nothing, except Making History when the race
  uses the other launch sites.

- **A player in the shared folder is who his newest standing says** (since MP-LATER-JOINER-MOVES): the name,
  look and site of a seat come from it (`RacePlayerFolders.Read`), from `player.cfg` where none reads.

Owed: the in-game proof, lane RACE-1 (T-13).

Gates: `RaceJoinPlanTests`, `RaceJoinRunTests`, `RaceSlotsTests`, `RaceTextTests`, `RaceModDiffTests`,
`RaceDifficultyTests`, `TestCommandRaceSetupTests`, harness `RaceSetupSourceSyncTests`.

## MP-LATER-JOINER-MOVES: of two who joined at the same moment on one site, the later one moves [BUILT 2026-12-23, branch `mp/r1-27-later-joiner-moves`; multiplayer R1-27, design 7.3; in-game cell never flown]

What: two friends who join before either's file has reached the other can get the same space center. At the
first look at the shared folder that shows it, the later one (join time, then player id) gets the first free
one and is told so: `Ana joined at the same moment and has space center 3. Yours is now space center 2, from the
next scene on.` The numbers are those of the join page. Once he has launched both stay, and each is told once.

How it is made:

- **Flown decides, not shared.** Everybody writes an empty standing right after the join, before he can know of
  the other, so "has shared" would have pinned both. For another player it is a flight in his newest standing
  (`PlayerManifest.HasFlown`). For the player himself it is that, a committed or held-back flight, or a craft of
  his in the world (`ParsekRaceBoot.HasOwnVessel`). In the editor the game's saved world is asked, because
  stock has no live vessels there (`Game.Load` loads them only into a scene with a planetarium); when
  neither can be read he does not move. While a mission is flown or waits for its merge the import
  does not conclude, and in a rewatch nothing is written, so nothing moves then.
- **The move is one note, `MOVED { playerId siteSlot }` in `local.cfg`**, written by the driver
  (`RaceSyncDriver.Move`) before the message and the standing. When it cannot be written nothing has happened
  and the next poll finds the clash again.
- **One place puts it into a mark: `RaceSession.MarkNow`.** Whoever takes a mark from a game asks it:
  the gate at each scene request, at a game's start and after the load, and the race scenario, which saves the
  mark with the new site from then on. The scene that stands stays as it was built.
- **A quickload to before the move opens at the new site**, without a second message and without another
  standing: no load takes `local.cfg` back, and everybody else has been told the new site. The mark in
  the old save is not used for the site again. A note of another player id (a file copied by hand) is ignored.
- **Not while the shared folder has more of him than this save** (he started over): the save cannot tell
  then whether he has launched.
- A same look is settled in the same pass, and one standing says both.

When the files arrive one by one, who gets which free site can depend on the order; nobody ends on a taken one.
From the same files every PC gives the same answer. Left as it is: a rocket launched and recovered with recording
off leaves nothing behind, so its player still moves, and the others do not know of a craft without a flight.

Gates: `RaceSlotsTests`, `RaceSessionTests`, `RaceSitesTests.AfterAMove_EveryWayIn_LeadsToTheNewSite`,
`RaceSyncImportTests`, `RaceSyncSimulatorTests` (five told cases, and the drawn runs of `SimShape.Race`, whose
players join on one site in one look), `RaceJoinPlanTests.WhoeverMoved_CountsWhereHeIsNow`. In-game cell
`RaceExchange.AMoveCountsFromTheNextScene` on RACE-9, and `RaceEditor.ACraftInTheWorldCountsInTheEditor` on
SITES-3, where a rocket without a recording stands on the pad.

Owed: RACE-9 and SITES-3 with them; two real PCs that join at once.

## MP-RACE-FORMATS: the race formats are registered and frozen in a golden folder [BUILT 2026-12-22, branch `mp/r1-11-join-race`; multiplayer R1-12; no player-visible change]

What: `SaveFormat.All` has the rows `race-link` (the race mark) and `race-exchange` (`race.cfg`,
`player.cfg`), both at 1, and `Fixtures/FormatGolden/v4/` is a race creator's save as this build
writes it. The single-player folders `v1` to `v3` are untouched.

Until the branch is merged the folder may still be renumbered or rewritten with
`PARSEK_WRITE_FORMAT_GOLDEN=v4` (main may take the number first); after that it is frozen. A key added
later (`testGame`, R1-23) is additive and needs no new folder.

Gates: `FormatGoldenRaceTests`, `SaveFormatGoldenGateTests`, `RaceFormatPinTests`, `SaveFormatTests`.

## MP-FACT-CAPTURE: the switch for the facts only a race reads, `FactCapture` [BUILT 2026-12-22, branch `mp/r3e-06-fact-capture`; multiplayer R3E-06, design 7.12, 15.4; no player-visible change; its first readers are MP-TOOL-CAPTURE's]

What: `Config/FactCapture.cs`, one bool. The coming capture sites (which tools a flight used, what
happened to a vessel outside its recording) are ordinary Parsek code and ask `Armed`, so a
single-player save records none of it. `[FactCapture]` logs a change and nothing else.

Decided in it:

- **It follows `RaceGate.IsRaceActive`, not `HasRaceMark`.** The mark's answer is for what the race
  fixed in the player's world and stays true while Parsek is off. Recording facts is something the
  race does, and while Parsek is off (teleport test mode, a load fault, a failed backup) it records
  nothing and writes its scenario node back as loaded, so a fact noted then could not be kept.
- **One arm call, in `ParsekRaceBoot.ReconcileSession`, before every way out of it.** The Cold
  reset disarms, and it can run after the race module's own load. The host's pass one frame after
  the load then keeps the session it finds, so an arm tied to opening a session would leave a
  running race disarmed.
- **What each way through a game does.** A single-player save after a race: the Cold reset
  disarms, and so does the host's pass, which also covers a save Parsek stays out of (its `OnLoad`
  returns before the reset). The main menu disarms at the scene request. A revert or an in-session
  quickload in a race changes nothing and logs nothing. During a Mission Rewatch it stays armed;
  the return is a Cold load of the save made before the visit.

Owed: R3E-15 (facts restored before the Cold reset), under R3E-06 "As built" in
`docs/dev/plans/multiplayer/r3-export-and-exchange.md`. The command seam, armed before any save is
loaded, is settled by MP-TOOL-CAPTURE.

Gates: `FactCaptureTests` (with the order in the source), `SaveScopedSessionResetTests`,
`GrepAuditTests.RaceNoWriter_EverySaveLifetimeTypeIsDenied`.

## MP-TOOL-CAPTURE: a race flight keeps which cheat, debug and test tools it used [BUILT 2026-12-23, branch `mp/r3e-08-tool-capture`; multiplayer R3E-08, design 7.12, addition A3; no player-visible change, nothing shows it until the board does]

What: in a race save the recording being flown gets one `ToolUse` per tool and detail at its first
date: changed gravity (read at the recording's start), a teleport of the recorded vessel by another
mod's direct call, a currency change under the debug menu's reason, and Parsek's own test tools (the
command seam, the in-game test runner, the autorun hook). `[FactCapture] Tool used in this flight` is
logged once per entry. In a single-player save every site returns at `FactCapture.Armed`: `ToolUses`
stays null and the saved node is byte-identical.

Decided in it:

- **A test tool marks the save for good and a flight only while it is live.** What is live (the armed
  seam, the running batch) is process state in `FactCapture`; the save's mark `TestToolingUsed` is set
  from it when a race save arms the switch, so a tool armed before the save loads is not missed,
  whichever scenario module stock loads first.
- **The stock teleport buttons mark nothing** (teleport test mode, owner 2026-12-08), nor does a Real
  Spawn Control time jump.
- **A cut takes its tools with it.** The quickload trim and the tail trim drop the uses first made
  after the new end. The optimizer's trim member was re-pinned in `SplitRulePins` without a new rule
  version: no recording had a `ToolUses` list before this change, so no committed row is cut otherwise.
- **A mark is compared at a recommit and kept by a sidecar repair**; both dropped it before.

Owed: the first flight of the in-game category `RaceFacts` (lane RACE-20 for the single-player half,
RACE-10 for the race half, not yet written); R3E-09 (the stock cheat switches, the debug actions and
the save marks); R3E-15 (keeping `TestToolingUsed` in the save).

Gates: `ToolUseDecisionTests`, `ToolUseCaptureTests`, `FactCaptureTests`, `ToolUseFactTests`,
`TreeCommitServiceUnitTests`, `SplitRuleFrozenProofTests`.

## MP-VESSEL-END: a race save keeps when a leftover was destroyed outside a recording [BUILT 2026-12-23, branch `mp/r3e-13-unrecorded-end`; multiplayer R3E-13, design 6.2, 7.7, addition A2; no player-visible change, its reader is R3E-14]

What: in a race save a vessel a committed flight left behind, destroyed by stock while no recording
covers it, gets one `VesselEnded` ledger row (cause `Destroyed`) naming that flight.
`Patches/VesselEndCapturePatch.cs` sits on stock's `Vessel.Die`, `VesselEndCaptureDecision` holds the
rules, `LedgerOrchestrator.AddVesselEndedRow` writes, `ParsekScenario.ReconcileVesselEndsAtLoad`
takes back. In a single-player save the patch returns at `FactCapture.Armed`: no row, no line, no
changed byte. The Tracking Station's delete keeps main's `VesselTerminated` row; `VesselEndCause.Deleted` stays unwritten.

Decided in it:

- **Main's own row comes first.** `VesselDestroyed` (#3513) already files most such losses in every
  save, so a loss main has filed, or the running flight holds as an event, gets no second row, and a
  ship a piece of which stands is only damaged. `VesselEnded` keeps the rest: a ship lost right after
  Parsek put it back and not put back again.
- **In doubt there is no row.** A false row ends the leftover in every rival's world while it still
  stands in the owner's; a missing one leaves a ghost standing too long. Refused: ghosts and the
  camera drone, a rewind, a vessel Parsek removes itself, a Re-Fly that loads or runs, a vessel being
  recorded, kerbals, flags, deployed parts, asteroids, debris, a vessel with a recovery, delete or
  end row already, one a committed later flight covers, one Parsek spawns again after the loss.
- **A revert takes the row back** by a pass of its own, since the revert prune reaches only rows with
  no recording. Parsek's own time travel keeps it, as it keeps a recovery row.

Known limits, none of them a false row:

- Stock removes a vessel with a broken orbit (`OrbitDriver.updateFromParameters`) without `Die` and
  with no event that a scene unload does not fire too, so its leftover stands on.
- A vessel lost during a Re-Fly gets no row, also when the Re-Fly is merged (a recovery made there is
  written at the merge, `RecordMergedSessionRecovery`).
- A ship docked outside any recording to a vessel that is then lost, or grabbed by a claw, has no end
  of its own.
- After a rewind to before the row the vessel stands on in the owner's own world, while the row still
  ends its leftover for the rivals. R3E-14 reads the row and has to say whether that is right.

Owed: the first flights of the two new `RaceFacts` cells and of `RaceFactsTrackingStation` (lane
RACE-20 for the single-player halves; RACE-10 and RACE-11, not yet written, for the race halves).

Gates: `VesselEndCaptureTests`, `VesselEndedRowTests`, `LoadReconcilePolicyTests`,
`LedgerRowWriterClassificationTests`.

## IR-6B-QUIT-EXCEPTION-PATTERN: lane IR-6b goes red on stock exceptions thrown while the game quits [FILED 2026-12-22 from the PC proof of the merge of main into `multiplayer` (1982e0536, PARSEK-FAIL(expectation)). OPEN; harness spec only, not a Parsek defect and not from the merge; low; the fix belongs on main]

`IR-6b-route-warp-runs-folded` forbids `NullReferenceException` anywhere in the log. In that flight
the pattern hit two stock exceptions logged after the quit line, from `CrewHatchController` and
`KnowledgeBase`, with no Parsek code in either stack. Everything the lane measures had passed.

Fix, on main: ignore everything after the quit line. The harness's exception scan already counts
those apart (`hlib.UNITY_QUIT_MARKERS`, `after_quit`), but a `logContracts.forbidden` pattern reads the
whole log. No other spec forbids the bare exception name.

## MP-EXCHANGE-VOCABULARY: names, hashes and the standing of the race exchange, and the scan of one's own [BUILT 2026-12-22, branch `mp/r3e-01-exchange-vocabulary`; multiplayer R3E-01, design 4.1, 6.1, 6.3, 7.15; no player-visible change]

What: `RaceHash` (the 64-bit name, the SHA-256 proof), `RaceFileNames` (the strict names of
standings and payload files, and the rule for an id that comes from a shared file), `RacePaths`,
`Standing` with `StandingCodec`'s read side, and `OwnMirror`, which reads the player's own copies of
what they shared and checks the chain between them. `RaceSyncDriver` runs that scan once per session
and logs it (`[RaceSync] own mirror: ...`). `IRaceFolder` can now also list, ask, move and delete.

Decided in it:

- **A standing is used whole or not at all**: one bad id, number, hash or row refuses the file with
  one reason. Unknown keys and blocks are passed over, and a kind of mark is kept as text, so a later
  block needs no change here. At most 20000 rows and 16 MB.
- **A lower stamp than the standing before it is a good chain**, and a missing one is a gap, not a
  fault (old standings are pruned). Only a file that is there with other bytes breaks the chain.
- **The number of a file that does not read counts as given out**: the next standing goes after it.
- **Race files are no longer parsed by stock** (`RaceCfgText`): the time stock's reader takes grows
  with the square of the length. The text's layout was checked before; it is now built from that.
- **The scan runs when the scene's load is over**, not when the race's scenario loads: stock loads the
  scenarios in the save's own order.

Gates: `RaceFileNamesTests`, `StandingCodecTests`, `OwnMirrorTests`, `RaceFolderWriteTests`,
`RaceCfgTextTests`. In-game cell `RaceExchange.LocalFolderAndShortIds` (lane RACE-9, green 2026-12-23).

## MP-PUBLIC-STATE: what a player shares in a race, read from their own flights [BUILT 2026-12-22, branch `mp/r3e-01-exchange-vocabulary`; multiplayer R3E-02, design 4.3, 6.1, 7.5; no player-visible change: nothing writes it anywhere until R3E-04]

What: the new module `RaceExport`. `RaceExportSource` reads the effective recordings and their
missions into a `PublicState`; `RaceTreeProjection` makes each mission's public tree file;
`RaceSyncDriver` logs what it found once per session (`[RaceExport] public state: ...`). The hash an
unchanged state is known by is `StandingCodec.Digest` since R3E-04.

Decided in it:

- **The writer of the save works on copies.** `RecordingTree.Save` and `SaveRecordingInto` stamp the
  tree and the recordings they write (order, generation, snapshot mode, folder ids), and a share may
  change nothing. The copies hold only what is shared; the output is then cut to one list of keys
  and nodes (`RaceCore/RaceTreeFile.Shared`, which the rival loader reads by too), so a key a later
  build adds stays private.
- **A kerbal's name never goes out.** A kerbal outside is a vessel with the kerbal's name, so such a
  recording is shared as "Kerbal on EVA", also when only its snapshot or its start situation says
  that it is one. A mission or vessel that carries a kerbal's name goes out the same way and keeps
  its number ("Kerbal on EVA #2"). The names come from every recording of the shared missions (crew
  end states, recovered crew, both snapshots) and from the stand-ins, whom the end states do not name.
  Stock names the ship of a rescue contract after its kerbal ("Rayvan's Shipwreck"); it goes out as
  "Kerbal's Shipwreck", and its debris likewise. A ship the player named after a kerbal keeps its name.
  Not recognized: a rescue ship named in another game language than the one now set, and one whose
  kerbal was in no shared mission (picked up unrecorded, the empty pod flown later).
- **Only an open Re-Fly holds everything back.** A flight with unsaved changes, no content hash, files
  that could not be read, an unsafe id or a time that is no number holds back its own mission, whole; a mission this build could
  not read at load is named with the reason `inert`.
- **When the first recording of a mission is not shared**, the earliest shared one is written as the
  root: the reader drops a tree whose root is missing.

R3W-03 added five keys to the list, those `LinkedOldTip` asks about: `splitRuleVersion`,
`parentBranchPointId`, `childBranchPointId`, `vesselPersistentId`, `switchSegmentSessionId`.

Owed: `recordedVesselGuid` (R3E-25).

Gates: `RaceExportSourceTests` (a fully filled recording and the largest career fixture against a
second copy of the key list; every key the save writes is named shared or private),
`StandingDigestTests`, `OwnMirrorTests`.

## MP-PUBLIC-GHOST: the look of a flight as rivals get it [BUILT 2026-12-22, branch `mp/r3e-03-public-payload`; multiplayer R3E-03, design 4.3, 6.3, 7.6; no player-visible change: nothing writes it anywhere until R3E-04]

What: `PublicGhostProjection` makes the shared `_ghost.craft` from the snapshot the ghost is drawn
from. `PublicPayloadJob` does it in small steps, `PublicPayloadPass` runs the jobs of every flight
without a name, the own index (R3E-04) keeps the names, and `RaceExportSource` says them
(`PublicRecording.GhostName`). `PortableDeflate` compresses.

Decided in it:

- **A list of what is kept, not of what is cut.** The keys the ghost builder reads, one list for all
  modules (it finds many by the class of the prefab's module, which a mod may rename), plus the fields
  in `ModPartModuleTable` for those modules. Every module stays with its name: the n-th of a name in the
  snapshot is the n-th of the prefab. A new snapshot reader in `Ghost/` must add its key;
  `PublicGhostProjectionTests` reds when the fixtures hold the key.
  The test sees a module's own keys only, not those of a node inside it, and no part pack's: no fixture
  has their modules, so the keys of main's #3493 were added by hand (`ThePartPacksChoices_ReadTheSame`).
- **A kerbal's inventory is kept as part names, a craft's is not** (2026-12-23, with main's backpacks on
  replayed kerbals): the packs he wears follow from what he carries. Kept too since then: the joint and
  size fields of Infernal Robotics parts (`InfernalRoboticsServo`).
- **The craft's name is not in the file.** It can be a kerbal's, the ghost is not built from it, and a
  renamed craft keeps its file.
- **The source is the save's file with the hash the recording names**, never the snapshot in memory,
  which play changes. A ghost that equals its craft has no file, so the craft's is read.
- **Text to text.** Stock's `ConfigNode` reader takes 30 ms for a large craft in one piece.
- **An own compressor.** `DeflateStream` gives other bytes with another zlib: 35 of 716 fixture ghosts
  came out different on Linux. A file's name is the hash of its bytes. `PortableDeflate` is about 2 %
  larger. The save's own files are written as before.
- **What a rival's loader refuses is not written.** `RacePayloadLimits` is the one set of limits, and
  `RivalFlightLoader` reads it too. Such a flight holds back its mission with a reason. A flight with
  neither snapshot does too (`no-ghost`). The load budget (3 million units, R3W-04) is split: a craft may
  have 150 different parts, and the trajectory gets the other half. A flight past either is not shared.

Gates: `PublicGhostProjectionTests`, `PublicPayloadRoundTripTests` (every fixture flight through the real
loader), `PortableDeflateTests`, `SnapshotSidecarCodecTests`, `RaceExportSourceTests`. In-game cell `RaceExchange.SharedFilesAreDerivedInSteps`, never flown (lane
RACE-9; its save needs a committed flight or the cell skips itself).

## MP-PUBLIC-TRAJECTORY: the path of a flight as rivals get it [BUILT 2026-12-22, branch `mp/r3e-03-public-payload`; multiplayer R3E-26, design 4.3, 6.1, 7.6; no player-visible change: nothing writes it anywhere until R3E-04]

What: `PublicTrajectoryJob` decodes the save's `.prec`, `PublicTrajectoryProjection` takes out what is
private, and the job encodes a new file. `PublicRecording.PrecName` is its name.

- **No funds, science or reputation**, in the flat points and in both sample lists of every section. All
  are zeroed before the encode, because the writer leaves out flat points that its reader can rebuild.
- **Always layout 2 and save counter 0.** A flight that was saved again has other bytes at home and the
  same file outside. The save's own file is only read.
- **Text of events** stays for the five kinds a replay reads (time jump, flag taken down, teleport, held
  part twice). A crew transfer's text names the kerbal, so it goes; the event stays. A flag keeps who
  planted it (design 7.6).
- **Held back, with a reason:** a value that is no number or above 1e18, an orbit stock cannot solve
  (`StockOrbitLimits`, also for the orbit after the end in the tree file: `bad-orbit`), a sample without a
  body, over 5000 sections and orbits, no sample at all, and a flight dearer to load than a rival's Parsek
  pays for (`LoadWork`, never less than the loader's own count).

Gates: `PublicTrajectoryProjectionTests`, `PublicPayloadRoundTripTests` (the loaded flight plays as the one
loaded from the save's own files; every number field of every row is judged alike by writer and loader).

## MP-RACE6-SECOND-FORM: the lane in which two players' saves exchange a flight, RACE-6 [FIRST FORM AND THE MILESTONE BUILT 2026-12-23, NEVER FLOWN, branch `mp/t-28-race-6`; multiplayer T-39 and T-19's `sync`; test only, no player-visible change; the rest of the SECOND FORM (T-28) is OPEN]

`RACE-6-two-saves-in-turn` lets the game's own exporter feed its own importer for the first time: Ana
commits a flight in which stock pays her the first orbit of Kerbin, Bob joins, receives it and has her date on
his board, Ana loads her save from before the flight and plays on, and the flight and the date leave the race.
`RaceCommand action=sync` waits for the exchange instead of a dwell. `Race6LaneLogTests` plays the lane on two
saves and a shared folder on the disk. When the Space Center shares Ana's flight twice, the second share finds
its files copied already (`files=0 of=3`): the lane takes both, and the first must have copied them all.

She gets to orbit by `CheatTeleport op=orbit-direct`, 10 s instead of the ten minutes of a flown ascent. The price: the
date carries the teleport's mark, so nobody holds the row and it gives no points.

**Next:** its first flight. The sharing code it needs is in `multiplayer` (pull request #3525).

**FOLLOW-UP, the rest of the second form (T-28).** Each step waits for what it reads:

- Ana's ghost in Bob's game, starting at site 0 (`ListHandles kind=rivals` in the flight scene): R3W-22, which
  hands an imported flight to the ghosts.
- A row that somebody holds, its points, and the loss of both: a flight with no other tool than the seam's own,
  which may score in a test game. That is a flown orbit (the kRPC mission of CS-4).
- Bob's ledger against stock's own save (`RunTests LedgerGroundTruth`).
- A Mission Rewatch in Ana's save, a refused `action=sync` in it (`race-frozen`) and a share after it (R1-25).
- The structure facets of the race evaluator (T-21): declared, report-only; to be armed after two reading runs.
- `RaceCommand action=offline|online` (T-19's other half) is not built: RACE-8 (T-25) needs it, RACE-6 does not.

## MP-RACE6-FINDINGS: a message in flight about flights that have not left yet, and a saved flight that waits [OPEN, found 2026-12-23 with RACE-6; multiplayer R3E-17, R3E-22; race saves only]

Both are pinned as they are today by a `Today_...` test in `RaceSyncImportTests.Joined.cs`, to be turned round
with the fix.

1. **"N shared flights left the game" is shown in a flight.** `RaceSync.Export.cs` adds it whenever a new own
   standing without them is written, and `RaceSyncDriver.Post` shows every message in every scene. A player who
   loads a quicksave in flight and commits there reads it during the flight, while the shared folder still has
   the flights until the flight scene ends. Design 7.5: told once, after the load.
   **Fix:** keep it in the result until a run outside a flight, or until the standing is copied out.
2. **A commit whose files are saved later waits.** `EffectiveState.ContentToken` reads ids, ends and ledger
   rows, not `Recording.FilesDirty`. A flight held as `files-dirty` is therefore not looked at again when the save
   clears it: at the Space Center it waits for the next minute's poll, and holds the import so long
   (`own-flight:files-dirty`); in a flight, which has no polls, until something else changes or the scene ends.
   It loses nothing. **Fix:** let the token count the unsaved flights.

Three more were found and are right in the joined code, each now with a test there: a newcomer or a fifth player
who flew before the first import still gets it, an import that a scene cut off does not keep `Leave` busy, and a run
without an import keeps the rivals on the board.

## MP-SYNC-TICKS: a flight goes out as soon as it is committed, and a look at an old save changes nothing [BUILT 2026-12-23, branch `mp/r3e-17-sync-ticks`; multiplayer R3E-17, design 7.5; no player-visible change: race saves only, and no rival is shown yet]

What: `RaceSyncDriver` works for as long as a scene of a race save lasts. It shares at the scene's start,
within a second after a commit, once a minute (not in flight), and for up to 2 s when the player leaves a flight for the main
menu. Before, it ran once per scene and never in a flight.

Decided in it:

- **A look at an older save changes nothing for the others; playing on in it does.** The game keeps a number
  made of the content of the loaded save (`IPublicStateSource.ChangeToken`: the flights that count with their
  ends, and the ledger rows). While that is the same, a standing with other flights than the last one, all of
  them shared before, is held (`[RaceSync] not shared: reason=withdrawal`): a look takes nothing back and puts nothing back. Only
  loading a save sets the number anew, never a scene change. A mission that the save was loaded with
  is a doing also when the player discards it, which leaves the number as it was (`PendingTreeSlot.DiscardsByPlayer` counts
  his discards and reverts). When Parsek drops it by itself, an unchanged visit or a craft idle on the pad, it is still a look;
  before, a look at a quicksave made beside a station took every later flight out of the race.
  A flight taken back in the newest save is shared at once; before, it waited for the next new flight.
- **While the file of the newest own standing does not read and rivals can have it, nothing is shared that could
  take a flight from them** (`own-newest:<file>`): not in a save that is as it was loaded, nor while a mission cannot be
  read. The file is read again at every run. Before, one locked file and one unreadable mission withdrew a flight.
- **A flight writes the own mirror only**, in parts of 2 ms a frame, and touches nothing of the shared folder.
  In the first scene after the main menu even that waits (`not-asked`): the folder may hold a newer number.
- **What a rival sent may not be taken in before the own flight is out** (`SyncResult.ImportHold`,
  `[RaceSync] import held: reason=...`): a mission is flown or not merged, a Re-Fly is open, files are not written yet. A
  file that is damaged or missing does not hold it, or the rivals would stay away for good.
- **The last run before the main menu hangs on the race scenario's own handler** of the scene request. Stock
  destroys the scenario modules in a handler of the same event, and the race host's is older than that.
- **A kept flight stays shared after a save in flight** and after a reload, both of which take its mark off
  (`EffectiveState.HasFlightKeptForMerge` also counts what the newest standing lists).
- A state is logged once per scene and then when it changes, or a poll a minute would fill the log.

Known limits: when the game ends within a second after a discard, the next start holds that withdrawal until
the player does something new. A look at an older save that holds a flight which could never be shared passes for playing on. Both would
end with the number of the newest standing kept in the save. An own standing that is damaged for good holds the
sharing for as long as a mission is unreadable for good too (R3E-20). The largest mission's tree file is made in one frame (7 ms of the 11 ms for 110
recordings, on the build machine).

Owed: R3E-20 (puts a damaged own standing right from the shared folder); R4-09 (Sync now, the
status text, the last sync's time, which is in `local.cfg` as `lastSyncRealTime`); R6-10 (the minute); S8a and the
first race lane (that the handlers run in this order in the game, and what a frame of a flight costs there).

Gates: `RaceSyncTickTests`, `RaceSyncCopyOutTests`, `RaceExportSourceTests` (the token, the parts, the kept flight, a
flight discarded in its quicksave, twelve ends of a loaded mission by the player and by Parsek, and where his discards are
counted), `RaceSyncSimulatorTests` (rules `look` and `vanished`).

## MP-WITNESS: a changed file in a rival's folder is noticed, marked and not used [BUILT 2026-12-23, branch `mp/r3e-19-witness`; multiplayer R3E-19, design 6.1, 7.15, edge cases 3, 7b, 7c; shown by MP-RACE-NOTES; no player-visible change outside a race save]

What: the import notes in `Parsek/Race/rivals/<short>/witness.cfg` the SHA-256 of every standing it took
(`RaceCore/WitnessLog.cs`, `RivalImport.Witness.cs`) and holds the shared folder against it. A changed file, two versions
of one number, a chain that does not connect and a newest standing that is gone leave the last good one in effect and mark
the player with `files-changed:<how>`. The refusal outlives the game, and ends when the file is right again. Each own
standing says in `SEEN` which standing of each rival its player had; what a rival's `SEEN` says otherwise is a disagreement.

Decided in it:

- **Nothing counts before three polls in a row found the same**, except a standing that contradicts one that was seen. For wrong
  bytes and the chain they are at least 45 seconds apart, however many scenes the player goes through. A folder that is
  missing or not listed is no evidence.
- **A later standing does not make up for a bad file it names too**: it is refused as well, until the file is right. One that gives the
  file another proof is not: then the proof was edited, not the file.
- **An older standing that is gone is "history incomplete"**: a log line, no mark.
- **Two standings that do not connect, neither seen before: neither is used**, the one before them is.
- **Who took a changed file while a receipt named another takes the real one** when it is back (`otherProof`). Who saw the
  real one is moved by no receipt.
- **No mark moves a point, and no reason accuses anybody.**
- **What a taken standing is worth is asked once in a visit of the save**, by a copy: at most four of a rival in a poll.

Log: `rival's standing refused: ... reason=`, `rival's standing withdrawn: ... file=... reason=`, `rival's mark cleared: ...`,
`rival's history is incomplete: ...`, `receipt disagrees: ...`, `rival's witness log not used: ...`, each once per game.

Known limits: an edit made during a visit after the check is noticed at the next load. In a race of two, a game that joined on a changed
file keeps it, unmarked, until the writer has shared once or twice more: nobody else has a receipt. A download that stops half way for
minutes, under the file's own name, marks its player until the rest is there.
In a race with an end date, a game that took an edited standing as its first sight of that number keeps the marks `two-versions` and
`chain` after the repair, beside the right newest standing: the walk goes on to the last standing before the end and finds the pair again.

Owed: R3E-20 (the writer's game puts the file back; `RequestProof` can spare the copies); R3E-21 (nothing is pruned from
`rivals/`); T-37 (the changed-file scenario on the simulator); T-21 (windows to
arm the `witness` facet of `raceparse.py`, report-only today); T-17's `noretakes-seen-first` folder, whose receipts can be written now.

Gates: `RaceSyncWitnessTests`, `RaceSyncLoopbackTests`, `RaceSyncImportTests` (all faults, each read twice from the cache alone),
`RaceSyncSimulatorTests` (rule `accused`), `test_raceparse.WitnessFacetTests`.

## MP-IMPORT: the rivals' standings come into the save's race folder, and the race's messages are posted [BUILT 2026-12-23, branch `mp/r3e-18-import`; multiplayer R3E-18 and R3E-22, design 6.3, 7.3, 7.5, 7.6, 7.15; no player-visible change outside a race save]

What: after its own share the exchange goes through the other players' folders. For each it takes the
highest standing that is complete, copies it into `Parsek/Race/rivals/` and then the files it names, the
tree files first and then the newest flights (`[RaceSync] rival's standing applied: ...`, `rivals' files:
receiving done=... of=...`, `rival: player=... outcome=...`). `RaceSyncDriver.Post` is the race's one
place that puts a message on the screen (`[RaceSync] Message posted: ...`).

Decided in it:

- **A bad file costs its owner alone.** It is refused by its own reason, never gets a name in the cache, and
  the last good standing stays in effect. All 59 faults of `RaceFolderBuilder` have their row in
  `RaceSyncImportTests.Expected`.
- **A file has its name in the cache only with the SHA-256 its owner wrote down**, once it is on the disk.
  Each is proven again once in a game, after everything new and in the transport's 8 ms a frame, and a damaged
  one is copied again (`[RaceSync] kept file is damaged, it is copied again: file=...`).
- **A folder that goes away in the middle of a poll changes nothing:** each poll reads the cache first, so
  the index and the verdicts keep every rival, and `KeptPrevious` waits for a poll that got its answer.
- **A wrong file withdraws its standing after the same wrong bytes in three polls**; one that still
  changes is still arriving.
- **A game that just joined shares nothing before it has every rival's newest complete standing**
  (`first-import`). A half-sent one does not hold it, one kept online does until it is here, and a
  folder that cannot be read does for three polls.
- **The fifth player shares nothing** (`no-seat`) and is told once.
- **A look that an earlier joiner has is changed**, in `local.cfg` and in the next standing. A shared space
  center is only told, once nobody will move.
- **"N shared flights left the game" counts missions**, so a Re-Fly is none, also while its new files are not
  ready.

- **Nothing is taken in while `ImportHold` says no** (MP-SYNC-TICKS). An answer that comes then is dropped and
  asked for again; what was copied stays. A newcomer (`first-import`) and a fifth player (`no-seat`) wait for the
  import themselves, so their own flights do not hold it.
- **The board and the race's news come after the import**, once per look at the folder (`RaceSync.ImportSome`): a
  board from before it could call a first new that a rival had taken by then. In between it stands on the cache.

A withdrawal outlives the visit of the save, and a changed file marks its player, since MP-WITNESS.

Owed: ~~R3E-21 (nothing is pruned from `rivals/`, part files included)~~ (MP-RIVAL-CLEANUP); R4-09 (a reader of the
driver's last `SyncResult`, "receiving n of m"); R6-06 (the
milestones of a newer-format standing); with MP-RIVAL-STORE, whoever shows a verdict cleans its names or
takes `RivalCache.ReadVerdicts`.

Gates: `RaceSyncImportTests`, `RivalFileTests`, `RaceFolderBuilderTests`, `RaceMainThreadTransportTests`.

## MP-COPY-OUT: a player's standings go to the shared folder [BUILT 2026-12-23, branch `mp/r3e-16-copy-out`; multiplayer R3E-16, design 6.3, 7.5, 15.3, 15.9; no player-visible change: only a race save with a shared folder set touches one]

What: `IRaceTransport` is the way between the shared folder and the save's race directory while a game is
played, and `RaceMainThreadTransport` does it on the main thread, 8 ms a frame and 50 ms a poll for files
a sync program keeps online. `RaceSync.CopyOut` sends each own standing, the oldest first, after every
file it names (`[RaceSync] copied out seq=...`, `shared folder: state=...`).

Decided in it:

- **Nothing in the shared folder is ever written over, and a copy is there whole or not at all.** It is written to a
  `.parsek-part` file, checked against its proof (without one, against the hash in its name), flushed and
  then renamed.
- **What is out is read from the folder at every tick**, with a mark in the own index to spare the comparing. So a
  copy that is cut off anywhere goes on from what is there.
- **A new standing is held** while the folder has a higher number of this player than the own mirror
  (`shared-newer:`), and while an older save is only looked at (`withdrawal`, MP-SYNC-TICKS). The own mirror
  does not get it either. Only one written while the folder was away can have a number that is taken.
- **Another race's folder, and one that says nothing of the race or of this player, gets nothing.** An unplugged
  drive is `offline`, one WARN, and is never made anew as an empty folder, also when it goes away in the
  middle of a copy.
- **A file kept online is opened in the fourth poll that finds it so** (one a minute, and one at each scene
  start), counted over scenes: a scene that ends drops the requests and not the count.
- **No file of the shared folder is open during a flight:** every scene request stops the exchange.
- The setup keeps its own port (`IRaceSharedFolder`); the plan had folded the two.

Owed: ~~R3E-29 (the end of `shared-newer:`
for a save that lost its history)~~ (MP-OWN-HISTORY); R3E-20 (`conflict:`, a second
computer, a file that was changed there while its name stayed, which nothing notices today); R4-09 (the status text); S8a (whether KSP's mono passes the
"always keep on this device" bit to Windows, and which programs obey it).

Gates: `RaceSyncCopyOutTests`, `RaceMainThreadTransportTests`,
`RaceExportSourceTests.ASave_GoesOutToTheSharedFolder_ThroughTheHost`.

## MP-OWN-HISTORY: a save that lost its race folder gets the player's own history back [BUILT 2026-12-23, branch `mp/r3e-21-keep-prune`; multiplayer R3E-29, design 7.2]

What: a player moves the save to a new PC without `Parsek/Race/`, deletes it, or goes back to an older backup. Before
anything is shared, their own standings come back from the shared folder, with the flights' files and the race file.
Without them every date would look as if it had been reached that day. While the folder is away nothing is
exported (`own-history`), and while a new PC's sync program still brings the files too, for three days at most: the save
itself remembers how many standings were in the shared folder (`SHARED` in the race scenario node), and an older
save learns it from the folder.

Left: a player whose files are gone from the shared folder too begins anew after these three days, with new dates: nobody has the old ones. Another PC on
the same save is still R3E-20's.

Gates: `RaceSyncRebuildTests`; the simulator's `LostDirectory` runs have to agree at rest like any other.

## MP-RIVAL-CLEANUP: old files of the rivals do not pile up in the save [BUILT 2026-12-23, branch `mp/r6-07-final-board`; multiplayer R3E-21, design 6.3, 7.6; no player-visible change]

What: the save's copy of a rival's shares keeps what the rival's own shared folder keeps: the last 20, every one that a
date was first shared in, the one that counts at the race's end, and the flights' files of the 3 newest and of that
one. The rest is deleted once per look at the shared folder, never in a flight, at most 100 files at a time.
Nothing of a rival goes while one of the shares that decide cannot be read. The board gets the older shares
with it, which "no retakes" and the final board read. A PC that never had them fetches them.

Log: `[RaceSync] rival's old files deleted: player=.. standings=N others=M first=..`.

Gates: `RaceSyncImportTests`, `SameFilesSameBoardPropertyTests`; the simulator's `LongRace` runs, in which weeks pass, look for old files on every PC.

## MP-TWO-MACHINES: several simulated PCs exchange a race in the tests [BUILT 2026-12-23, branch `mp/t-18-two-machines`; multiplayer T-18, design 6.3, 7.5, 7.6; no player-visible change: tests, and one repair in the export of a race save]

What: `RaceSim.Run(shape, seed)` plays one race on two to four PCs over a synced folder in memory, with the real
`RaceSyncDriver` on each: delay, wrong order, half files, files kept online, no connection, a folder that is
away, a full disk, a game killed at any write, older saves, wrong clocks, people who change files. The rules
of the exchange are asked after every frame, and at rest all PCs have to agree. The number in a failure
repeats the run.

Repaired in it: with the file of the newest own standing damaged, `RaceSync.Export` compared with an older one.
A standing that had not gone out was never said again, and a flight taken back since stayed with the
rivals, both under `state=UpToDate`. Now the digest in `local.cfg` stands in for the damaged file, and one
that never went out is written again under the next number. What that could take from the rivals: `own-newest:` in
MP-SYNC-TICKS.

~~Found and left: a save that keeps `local.cfg` and loses `own/` before its first standing went out says
`nothing new` and `UpToDate`, though the shared folder has nothing of the player, until his next change.~~
Fixed in MP-OWN-HISTORY.

Since MP-WITNESS `RaceSim.Rival` answers with the import's own verdict.

Owed: R3E-20 (ends what `RaceSimChecks.WhatIsOpen` leaves out: one seat on two PCs).

Gates: `RaceSyncSimulatorTests` (with six planted defects that the rules have to find), `FakeSyncedStoreTests`,
`RaceSyncCopyOutTests.ADamagedNewestStanding_IsSaidAgain_OnlyWhenItNeverWentOut`.

## MP-STANDING-EXPORT: a player's flights are written as a standing beside the save [BUILT 2026-12-22, branch `mp/r3e-04-write-standing`; multiplayer R3E-04 and R3E-28, design 6.1, 6.3, 6.5, 7.5; no player-visible change: only a race save writes, into its own `Parsek/Race/own/`; what leaves the PC is MP-COPY-OUT]

What: `RaceSync.Run` is one run of the exchange. Its export stage writes the shared files of new
flights, then the tree files with their `PROOFS`, then the standing that names them.
`StandingCodec.Write` makes the text and its last line, which proves the rest. `RaceSyncDriver` runs it when a
scene's load is over and derives about 2 ms a frame (`[RaceSync] exported seq=...`, `nothing new`,
`not shared: reason=...`).

Decided in it:

- **A standing never names a file that is not there.** A flight has names only while the own index knows
  its files, the index only knows files the folder lists, and a file enters it after its write. A game that
  ends anywhere leaves files the next export uses.
- **What was shared last is read from the newest own standing**, and from `local.cfg` only when that file is
  gone or damaged.
- **A mission that was shared and is not ready is never left out**, or rivals would read it as
  withdrawn: MP-SHARED-STAYS.
- **A mission that waits for its merge is `not-merged`.** Flown on, or quickloaded into, it takes its committed
  flights out of the effective ones until the merge. What is exported in flight: MP-SYNC-TICKS.
- **The stamp is when the newest change was first seen**, never before the standing it repeats, unless that one is
  ahead of the clock. More than 5 minutes ahead of it, a standing with the note `clock-set-right` follows.
- **A failure that lies in a file's bytes is final** for those bytes; a file that was missing, held or
  could not be written is tried again at the next poll. Each is a WARN once.

Owed: R3E-21 (a `.tmp` file that a crash leaves stays; every own standing is read in one frame at each scene load,
about 2 s for 150 large ones; a `local.cfg` lost between the two renames of a fallback swap is not put back
from its `.bak`, see `FileIOUtils.SweepStaleSafeWriteTemp`).

Gates: `RaceSyncExportTests`, `StandingCodecRoundTripTests`, `OwnMirrorIndexTests`, `StandingDigestTests`,
`RaceExportSourceTests`, `FormatGoldenRaceExchangeTests` (golden `v5`).

## MP-SHARED-STAYS: a flight that cannot be read stays as it was last shared [BUILT 2026-12-23, branch `mp/r3e-27-carry-shared`; multiplayer R3E-27, design 6.3, 7.5; no player-visible change: race saves only, and nothing leaves the PC until R3E-16]

What: a mission that is not ready and that the newest own standing lists goes into the next standing with
its rows as they were (`RaceSync.Carry.cs`), whatever the reason: a file that is locked, missing or damaged
for good, a mission that waits for the next save or for its merge. The other flights are shared as usual.
Before, one such file stopped all sharing (`[RaceSync] carried trees=N reasons=...`).

Decided in it:

- **Only the own model says that a flight is gone**, never the state of a file. A held mission names the
  flights that are left (`PublicTreeNotReady.FlightIds`), so one that a merged Re-Fly replaced or that an older
  save does not have leaves although another file of its mission is damaged. A mission that waits for its
  merge cannot tell, and is carried whole.
- **A carry is no change**: it dates nothing, and a state that is carried whole is not written again.
- **A standing still never names a file that is not there.** The files of the last share are checked, name and
  bytes, before they are named again; a missing or damaged one holds the export
  (`shared-tree:<reason>:<file>:<fault>`).
- An open Re-Fly holds the whole export, as before.

Owed: R3E-20 (a file of the own mirror that is gone is put back from the shared folder; until then it and an
unreadable mission together stop this player's sharing); R3E-11 and R3E-14 (their blocks' rows of a carried
flight).

A save made while a mission is flown on holds that mission twice, and a load that cannot read an older file drops
the flight from the committed copy alone (`ParsekScenario.ResolveUnreadableSidecarSetAside`). While the other
copy keeps it for the merge, which reads the file again, the mission is `not-merged` and carried whole
(`EffectiveState.HasFlightKeptForMerge`), also after a save in flight (MP-SYNC-TICKS). Before, one standing withdrew the flight and a later one added it
back with a new date.

Known limit: a flight that both copies drop leaves the race although nobody discarded it. That is one whose file is
still damaged at the merge, and at the load the mission's first flight or the one that was being flown
(`ParsekScenario.ShouldKeepUnreadableRecordingOnRestore`). The save has lost it too.

Gates: `RaceSyncExportTests` (`RaceSyncExportTests.Carry.cs`), `RaceExportSourceTests` (a locked, a damaged and
a missing trajectory file, from the load to the race's files, and one lost from the committed copy alone).

## CS-LADDER-CHAIN-PINS: a campaign-chained replay of the scripted career cannot yet fly CS-0 to CS-7 unbroken [FILED 2026-11-16 by multiplayer T-49 (the campaign chain runner, branch `mp/t-49-campaign-chain-runner`), by reading the CS specs against the ladder `harness/campaigns/cs-career.toml`. OPEN; harness, no product change; low (the committed fixtures still fly every lane alone)]

`tools/campaign_runner.py` stages each CS lane from the previous lane's fresh save instead of its
committed fixture. Three gaps keep a full replay from chaining every edge:

- CS-0 -> CS-3 and CS-3 -> CS-3b are declared `handover = "fixture"`. A genuine New Game offers
  random contract GUIDs, and CS-3 accepts FIRSTLAUNCH and SCIENCE by the GUIDs of the committed
  `cs-career-new`; CS-3b accepts the RT-10 PartTest by a GUID stock offered during CS-3's own
  committed flight and hires Verhat Kerman, an applicant added to `cs-career-contracts` by hand.
  Fix: T-58's accept-by-type selector, plus an applicant seed step; then drop the two fixture
  edges from the ladder.
- Past CS-6 the pins were read off the committed host: CS-6b pins `recordings.count` to exactly
  21 (CS-6 allows 20-22) and its advRocketry `observedAfter=science=5.5`, while CS-6 pins no
  science, so a chained CS-6 that recorded 20 or 22, or earned other science, reds CS-6b. CS-6c
  (33-35) and CS-7 (49-55) are windows that a chained run is likely to meet. Fix: widen CS-6b's
  count to CS-6's window and regex its science value, or pin CS-6's science.
- Verified by the PC replay of 2026-11-16 (`cs-replay-1`, CS-3 to CS-4b on stock-tree, 4 of 4
  stages green on attempt 1): CS-4b's `observedAfter` science values (27.5, 9.5) held when CS-4b
  was staged from a re-flown CS-4, which was itself staged from CS-3b's save. That replay's
  harvest asked for a `"cs-career-ts1" = ["Jumping Flea"]` row in
  `harness/fixtures/shared-ships.toml`; it was not added, and whether a chained stage needs it
  is open.
- The same runner under a copy lease (`run --lease`, multiplayer T-60): `cs-lease-1`, CS-4 to CS-4b,
  both stages green on 2026-12-22. Left from its review, all small: a second leased campaign in one
  worktree writes its run folder before it refuses; a retry after a lost lease is recorded INVALID;
  `resume --lease` marks the plan as leased for good; a campaign resumed after a new provision can
  span two DLLs without saying so.

Done 2026-11-16 on the same branch: CS-4b's and CS-6b's `GuidDiffers` lines no longer pin the
committed predecessor's own Flea guid and UT (they are regexed), so a chained CS-4b / CS-6b can
pass.

## ~~RECORDING-ID-CHECK-OS-DEPENDENT~~: the recording id check depended on the operating system [FILED 2026-11-16 from the multiplayer analysis (section 10) and plan `docs/dev/plans/multiplayer/r0b-prep-small.md` P7-01, by code reading. FIXED 2026-11-16, branch `mp/p7-01-id-check-floor`; xUnit; no lane needed; low (no producer or committed save carries such an id)]

`RecordingPaths.ValidateRecordingId`, which guards every sidecar and rewind-point path built
from an id, refused the chars `Path.GetInvalidFileNameChars()` reports: 41 on Windows, only NUL
and `/` on Mono for Linux and macOS. So `rec:id` passed on Linux and failed on Windows, and an id
read from a file written elsewhere was judged by the reader's platform.

Fix: the pure check moved to `Core/SafeFileId.cs` (`Check`, `IsInvalidChar`) with a fixed set,
the 41 Windows chars (NUL, 1 to 31, `" < > | : * ? \ /`), plus the `..` rule; it calls no
`System.IO` and compares ordinally. `ValidateRecordingId` keeps its name, callers, log texts and
levels and maps the verdict. Nothing changes on Windows; a space, a dot and non-ASCII letters
still pass. Tests: `SafeFileIdTests` (each verdict, all 41 chars, the set exact over every char,
`:` refused on any host, the produced shapes, culture independence, and every recording and
rewind-point id in the committed fixtures accepted); `RecordingPathsLoggingTests` pins `:`.

---

## B7-DUNA-FLYBY-IKE-EJECTION: B7's Duna flyby entered Ike's SOI and lost its first attempt [OPEN: two or three more nightly results]

- Re-aimed to 10,000 km on 2026-12-13 and green on attempt 1 (`2026-12-13_1116`), one reading so far. Not a Parsek defect. Left: read the next two or three nightly results, then archive.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## REFLY-ANCHOR-EPSILON-1300KM: Re-Fly render anchors in RW-5 / RW-6 / RW-7 carried offsets of 64 km to 22,820 km [OPEN: RW-6 and RW-7 owe one flight each]

- Cause found and fixed on 2026-11-12, with headless tests, and each lane got a forbid line (RW-5 562, RW-6 682, RW-7 708). RW-5 flew green with its forbid line on 2026-12-23 (`2026-12-23_0623`). Left: fly RW-6 and RW-7 once on stock-tree; no code.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## NEXT-TESTS-TO-BUILD-2026-11-11: the ranked list of tests worth building [OPEN: two tests; no known defect]

- Without KSPCommunityFixes: every profile carries it, and it changes stock behaviour Parsek reads (strategies, colour changers, the loader). Left: a profile with only Harmony, ModuleManager, ClickThroughBlocker, ToolbarControl, Parsek and the test stack, then a few daily lanes on it.
- Career reward sliders: the behaviour is fixed and ruled (REPLAY-AUDIT-T2-TOP-UP), but no lane changes a slider. Left, optional: a lane plus a seam step that sets a career multiplier.
- The route row of the list is item B8 of ROUTES-FINISH-1-0-6 and the looped mission work, not here.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## RESIDUALS-OF-ENTRIES-ARCHIVED-2026-11-07: small follow-ups left inside finished entries [OPEN: two lanes]

- Lane: resume a real spawn, commit, dock a second launch, rewind, expect one ship. Beside CI-9 / VN-12, stock-minimal, no code. Pin on it that the ship relays once (fixed 2026-12-22): the exclusion reason `covered-by-recording-node` for `chain:<pid>`.
- Routes: the cell that still skips in RVR-1, H35, H38, H39, H40, H73, H76 and H78 needs RVR-1 cloned on `rover-relay-c-recorded`; it belongs to the routes work.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## TEST-GAP-AUDIT-2026-10-31-RESIDUE: what the 2026-10-31 test gap audit still leaves open [OPEN: only its route lanes]

- Everything outside the routes is built or closed. The two rows left ask for route lanes and belong to ROUTES-FINISH-1-0-6; archive this entry with them.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER: supply routes are tested almost only in isolation [FILED 2026-10-06 from the integration-coverage research, branch `ccr-77f23eb2-dbqh6i`. OPEN; test program]

Research: `docs/dev/research/integration-coverage-gaps-2026-10-06.md`. Of the 54 specs that
drive `RouteCommand`, none also drives a real Re-Fly, real warp, Real Spawn Control,
`MissionConfig` or a KSC action; every live dispatch is a Kerbin surface rover after a seam
`TimeJump`; no inter-body or moon route has dispatched live; the ledger oracle is never run on
a route or a rewind lane. The code read behind the research found the five defects filed
below, all in that untested space.

Fix: the phased program in the research doc - Phase A headless red tests for the confirmed
defects, then the harness capabilities (route-aware ledger oracle that survives a rewind, a
mid-run route read-back, career route fixtures with a rewind handle, a dispatchable moon
route), then the IR-1..IR-11 pair lanes and the IC-1..IC-4 campaign lanes.

Progress: Phase A rows A2 (ROUTE-ENDPOINT-CHAIN-GHOST-PROXIMITY-REBIND) and A5
(ROUTE-DELIVERY-INTO-DOCKED-VISITOR) landed with their fixes on `fix-route-endpoint-writes`.

Checked 2026-11-06 (branch `routecons`): `H58-route-rewind-to-launch` is NOT IR-7. It rewinds a
tree the lane records itself (`InvokeRewindToLaunch tree=latest`), never the route's backing tree
`73e50f1e`, which has no rewind save (C4, ROUTE-REWIND-TO-LAUNCH-UNREACHABLE-ON-COMMITTED-FIXTURES).
IR-9 is not reachable either: no seam verb docks two vessels, and no committed route host has a
visitor docked at a route endpoint. [Superseded 2026-11-07: `DriveVessel untilDocked=true` docks
two landed vessels, and both lanes are authored inside `MINE-4-rover-docked-origin-route-rewind`
(branch `claude/project-thread-1ckuhv`, LIVE-PROVEN `2026-11-07_1209`) on the scripted `miner-rover-relay`: the lane
records the route's tree itself, so IR-7 rewinds to its own launch quicksave, and IR-9's visitor is
the miner docked back to the route's silo. The harvest described next is no longer needed.] It needs a harvested fixture: a route host (sealed, route
candidate) whose destination has a SECOND vessel, not a route transport, hard-docked to it at
save time, with known fill on both, so a lane can create the route, deliver, and read the visitor
unchanged and the endpoint's own parts credited. Docking a visitor rover onto `rover-route-recorded`'s
`rover fuel 0` (its one `dockingPort2`, `Ready` at save time) by hand and harvesting is the shortest path.

---

## FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH: no moon or inter-body route has ever dispatched live [FILED 2026-10-06 for the logistics integration program (C5), branch `ccr-77f23eb2-dbqh6i`. OPEN, fixture / lanes]

Every live dispatch is a Kerbin surface rover. `interbody-route-recorded` (sandbox, UT 87.6M)
carries a Paused KSC -> Mun route (transit 85,354 s) and an Active KSC -> Duna re-aim route
(transit 8.53 Ms) but they are only rendered (B32, V26M, V26T) or photographed (GUI-3, GUI-25).
No fixture has a route at Minmus, Ike or a Jool moon, and there is no career inter-body route.

Fix: lane IR-5 first, AUTHORED 2026-10-16 as `IR-5-mun-route-dispatch-delivery` (branch
`claude/lanes-rc6-ql6-ir5-nh7w10`), LIVE-PROVEN `2026-10-16_0652` PASS attempt 1: the Mun station
took LiquidFuel 281.959 and Oxidizer 344.617 on the unloaded path and the route paused
`delivered-then-paused`. Reading before the flight: send-once does not
rebase the loop clock, so the first tick after it owes a long-past dock crossing and fires cycle-0
at once (no day-long jump is needed); the Mun station has less room than the manifest, so the lane
lowers its two tanks with the new `[[fixture.liveState]] partResources` form (the per-vessel form
refuses a multi-tank vessel by design). Then harvest a Minmus depot route and a Duna or Ike station route, and a career twin of
the inter-body fixture, for IC-1 / IC-3.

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

## FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING: the G1/B27 route subject is harvested, repaired and registered, but no scenario has flown against it yet [OPENED 2026-08-26 on branch `route-harvests`. TODO, not a defect]

`harness/fixtures/saves/depot-route-recorded` is committed: the operator's own
free-play sandbox save `orbital supply route DELIVERY test`, harvested
`--expect-situation ORBITING --keep-parsek` and finished by
`harness/tools/build_depot_route_recorded.py`. It is **the first committed
fixture carrying a `ROUTE`** - `5420f805...`, `status = Active`,
`completedCycles = 1`, `isKscOrigin = True`, SameBody Kerbin -> Kerbin
(`dispatchWindowPeriod = 0`), `dispatchInterval` / `transitDuration`
16,058.001895760137 s, `recordedDockUT` 17,478.248634212287, a DockingPort STOP
onto the `Depot` (pid 3620499050) with a LiquidFuel/Oxidizer delivery manifest.
Two whole recording trees, 22 recordings, 86 authoritative sidecars. Pins live in
`test_saveparse.RECORDED_FIXTURES["depot-route-recorded"]` plus the builder's own
`verify_route`; the recipe is guarded by `DepotRouteRecordedFixtureDriftTests`.

It reads GREEN under `analyze-recordings.ps1 -FailOnRed -FreshSaveGate`
(`FAIL=0 WARN=0 INFO=0 STALE=0 BASELINED=0 RED=0`) after a two-section INV2
containment repair on the Transporter's chain segment `a85a7ae0...` - the only
RECORDED fixture in the suite with a zero-WARN reading.

**Why it is a harvest and not a forge**, restated here because it is the thing a
reader will question: route candidacy is gated on `IsTreeFullySealed` and, AT HARVEST
TIME, both verbs that could satisfy it (`SealSlot`, `RouteCommand`) were RESERVED
command-seam verbs (H35 ROUTE-CANDIDACY-GATED-ON-SEAL-NO-SEAM-PATH), so no driven run
could create a ROUTE at all. The register amendment is on the G1 entry in
`autotest-roadmap.md`; B27 is a FORGE-CLASS STAMP and the flight variant was deferred
behind those two verbs. **Both verbs shipped 2026-08-30**, so the deferral is lifted as a
CAPABILITY - but this fixture stays a harvest until a driven seal -> create run actually
produces one, and nothing here should be re-read as forged in the meantime.

**Three residuals, all deliberate, all non-gating:**

- **No `Ships/` at all.** Dropped by the builder: the source carried the
  operator's edited `Kerbal X.craft` plus KSP's `Auto-Saved Ship.craft` VAB
  autosave, and this is a render subject that launches nothing (the same choice
  `duna-one-recorded` makes). A launching lane must add a `shared-ships.toml` row
  or re-harvest with `Ships/` kept.
- **`activeVessel` was re-pointed**, from the source's asteroid `Ast. YRJ-552`
  (index 0) to `Depot` (index 9). The harvest's own focusability gate PASSES on
  an asteroid, so nothing upstream would have caught it; the drift test
  re-resolves the index by name + pid.
- **The route is pinned BUILDER-side, not in `saveparse`** - see the improvement
  entry below.

**What is owed**: the V18T / V18M lanes. **V18T can be authored first with no
`EnterMapView` verb** - measured, not assumed: `RouteTrajectoryLineRenderer.DrawAll`
has one production call site (`Display/GhostTrajectoryPolylineRenderer.cs:3894-3906`,
the `Camera.onPreCull` route slot) whose only guards are the planetarium-camera
identity check, `scene is TRACKSTATION or FLIGHT`, and a per-frame de-dupe. No
`MapView.MapIsEnabled` anywhere on that path; the GHOST polyline pass is the
map-gated one (`:4014`). Headline arming facet when the lane exists:
`routeLineBuilds { min = 1 }` (the first non-zero in the suite; emitted by
`RenderCompositionRecorder.NoteRouteLineBuild` on an actual cache rebuild, which
a post-load first draw always is because `OnGameStateLoad` clears the cache) plus
`routeCoDrawViolations { max = 0 }`. Registry D10 `route-map-lines` stays
UNDECLARED until a GATING token earns it. Until a lane flies, nothing reads these
bytes.

**V18T FLEW AND IS ARMED (2026-08-26).** Both headline windows landed as written
above - `routeLineBuilds { min = 1 }` (measured 1 on all three flights, the
suite's first non-zero reading of that census anywhere) and
`routeCoDrawViolations { max = 0 }` - and the negative control
`2026-08-26_2017_a2` red on exactly `PARSEK-FAIL(render-composition)` /
`renderComposition.routeLineBuilds 1 < min 5`. THE GATING TOKEN NOW EXISTS, so
D10 `route-map-lines` IS DECLARED on that lane in the same commit. V18M (the
FLIGHT-map half, which does owe `EnterMapView`) is still owed.

Note 2026-12-19: the header's "no scenario has flown against it yet" is outdated (V18T flew and
is armed, above); only V18M is owed, and V18T itself was re-aimed 2026-12-13 and not re-flown
(`docs/dev/autotest-status.md`).

---

## M-A7-RENDER-COMPOSITION-PHASES-3-AND-4: what the render-composition manifest still owes [OPEN: two items]

- Tolerances: V24W allows icon-teleport, icon-off-orbit and loop-seam-teleport, V25M allows icon-teleport, icon-off-orbit and line-blink, all unbounded and dated 2026-08; they hide what they read. Left: read V25M's token counts from its archived nightly run on the PC and remove each one that reads zero; the same for V24W with one re-flight (about 9 minutes, stock-minimal), on the next tier.
- Dwells with a time jump: the number is fixed (2026-12-22, `jumpUtStep` apart from `maxUtStep`), but RC-COVER, RC-HOLD and RC-CUT still judge such a dwell at the width of the jump, so they pass almost anything there. Left: replay the archived manifests of the armed jump lanes (V8, V14M, V25M) on the PC with the frame step alone, then tighten the rule if they stay green.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## TODO - Missions feature completion milestones [OPEN: one lane, and one row owned by the loop solver]

- Several satellites released at once: no lane does it (GS-2 releases one). Left: a lane on stock-minimal, no product code first: a parked carrier with 4 probes on decouplers, one stage press while recording, commit, rewind, play past the end. Pass = 4 child rows, exactly 4 real satellites, and a loop that draws 4 branches. Related accepted limit: CHILD-BRANCH-SINGLE-SLOT-OVERWRITE.
- A loop of a mission that STARTS on a moon's surface is unit tested and not flown; it belongs to the loop solver work (moon launches).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## Post-cutover map/TS render backlog (next version)

The map/TS render cutover is COMPLETE (see the DONE entry above): the modular Director pipeline is the single render path; this file has no open map/TS render bugs (the render entries above are all RESOLVED/CLOSED). This is the consolidated list of what remains in this area for a future version. NOTHING here blocks the current release.

**1. Re-aim destination phase-lock for looped INTERPLANETARY missions (the one substantial piece).** ~~Re-aim aligns the launch body but not the destination's moons~~ Re-stated 2026-11-07 against the code: the destination ROTATION hold ("Duna One", PR #1030), the destination loiter re-timer (M-MIS-2 P4), the station holds (M-MIS-4) and the 2+-moon configuration hold (M-MIS-6, built, waiting on the looped Jool playtest) all ship; the lone-moon arrival (one moon, no planet landing) is LOOP-LONE-MOON-ARRIVAL-NOT-ALIGNED below (fixed). What remains: atmo-direct entry (no captured destination orbit, classifier-declined), a landing on the planet PLUS a non-tidally-locked moon (the rotation hold aligns the landing and the moon still drifts), the heliocentric-parking departure (F2 path) shifting the planet-bodied capture conics by `captureShift` while moon-bodied segments keep their recorded times, and moon-to-moon loops (MOON-TO-MOON-LOOP-NOT-RETIMED below). WARNING: this sits on the re-aim seam, a known high-cost area - build the failing test and measure before any knob math, and treat "the faithful render is good enough" as a valid outcome (do not stack speculative fixes on a working baseline).

**2. Robustness / needs-in-game confirms (deferred during the cutover, non-blocking).**
- Tracer second cut: the decision-side inc/LAN/argPe-vs-transform reconciliation layer (the reconciler core exists; see the "In progress ... tracer SECOND CUT" entry at the top of this file).
- Sec 15.1 proto re-seed latency and Sec 15.2 per-scene patched-conic divergence (deferred, need in-game characterization; details in `docs/dev/done/plans/maprender-rewrite-status.md`).
- Phase 7b make-before-break swap-settle: the proto-vessel swap timing on scene/treatment swaps (a brief reseed window, ~0.5s).
- Tracking-Station render-delay confirm: the 1-2s TS proto-vessel gap fix (the same-body intra-block carry) is believed working; wants a TS playtest to confirm.

**3. Minor polish (low value, all currently suppressed or sub-visual).**
- icon-off-orbit residual ~1-3 deg on looped re-aim (the core ~96.5 deg bug is fixed; this is the leftover).
- no-fresh-seed create-frame transient: 1 frame, the proto is suppressed that frame so it is invisible; the fix touches the re-aim seam, so it was skipped during the closeout.
- polyline-orbit-overlap grace transient: the OrbitLineGrace debounce, cosmetic.
- cosmetic test-name cleanup: a couple of in-game test methods still read "...LiveGate..." after the `mapRenderDirectorDrive` gate was dropped.

**4. Architectural / cleanliness (nice-to-have, not needed for function).**
- Modularize the no-conic fallback as a proper Director "fallback treatment" instead of the kept patch-level path in `GhostOrbitLinePatch` (the icon floor + `ghostsWithSuppressedIcon` + `IsIconSuppressed`). The current kept fallback is correct and working; this is purity, not function.
- Standalone ghost-mod readiness for the render side (the `IPlaybackTrajectory` boundary).

---

## TODO — Compatibility [OPEN: a level bought after the rewind point does not come back by itself, with a mod that changes how many levels buildings have]

- The harm is stopped (2026-12-22): on a building without three levels a recalculation never undoes a paid level. Left: after a rewind a level bought later on the timeline does not come back by itself on such a building. It needs the stock level index and the level count as optional keys on the upgrade row (absent = today's three-level rule). Only installs with CustomBarnKit or the like.

Full history: `done/todo-and-known-bugs-v13.md`.

---

