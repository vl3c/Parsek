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

## LOOPS-FOLLOW-STATIONS: looped missions leave when their stations are where the flight needs them [FILED 2026-12-24, plan-one-launch-planner.md step 2b; mission loops, high; PARTLY BUILT, six lanes green]

- Rules: `docs/dev/route-and-loop-rules.md`, `ground-to-station`, `station-to-station`, `next-station`. One named setting holds all of it, `LaunchSettings.LoopsFollowStations`.
- BUILT, ground to a station: a loop is timed by `MissionLoopUnitBuilder.TimeByStationOverhead` like a route, its launches counted from its own switch-on. LSD-13's loop leaves at 37087.64 (was 44519.10 with two laps added), LSD-1's at 9203.52 (was 86587.75), LSD-2's at 20220.17 (was 65039.35). No loop of a committed fixture adds a lap any more.
- BUILT, Station A to Station B: `MissionLoopUnitBuilder.TimeLoopByBothStations` over `StationLadder.TryBuildLoopSchedule`. `stations-never-line-up` past one Kerbin year (`StationLadder.LoopLongestWaitSeconds`), `copies-overlap` for an interval the player set shorter than the flight, `more-than-two-stations-to-meet` for a landing or a moon on the way; the destination alone then times the loop, or nothing does, as before. `station-direct-recorded` and `station-phasing-recorded` line up in time; the pairs of `bdock-redock-transfer-recorded` (1.35 years) and `station-trio-recorded` (1.1 years) do not.
- BUILT, from the ground over A to B: the ground launch's own passes, then the waits of `ReadWayOn`'s kind for B, read turned like a route's (`ReadGroundLegOn`), no circling and no launch refused for B. `kerbin-ground-two-stations` docks at B 52 m off instead of 1,440 km, after up to 6.8 hours docked at A.
- BUILT, the late side: a launch takes a station behind its place only by as much as the ship is on its final approach, like a route (`StationLadderStrict.HalfWidthSeconds`), so the ship is within 200 m of the port when the run says docked. Before, it vanished up to 3.3 km short.
- BUILT, the hand-over: a loop already running when the update arrives, or when a save of 1.0.5 or before is loaded, finishes its run on the old launches and takes the stations' from the next one (`MissionLoopUnitBuilder.HandOver`, `LaunchSettings.FollowsEarlierRules`, the same date as the transfer windows').
- BUILT, on to Station C: `MissionLoopUnitBuilder.ReadWayOn`, the waits of a route's run on (docked at B, laps of the coast to C) without circling. The docked wait is read by `DockedOrbitReader`, which supply routes use too. C is left as recorded when the ship docks elsewhere before it, and when the flight goes back to A. Between undock and dock the ship is drawn on its own; a long docked wait at B shows only the station.
- Chosen 2026-12-24, the owner may change it: an interval nobody set (10 s, Auto 30 s) asks for no copies, so the stations time an untouched loop too. `MissionLoopUnitBuilder.UntouchedIntervalAsksForCopies`.
- BUILT, a loop with Station A's own row left in, which is what the player gets when he loops such a flight without touching its rows: it begins in space, docks with A and flies on. `MissionTrip.FromFirstStation` reads it as a start at A, for loops alone (a route's drawn part begins at its start), so the same schedule times it, and `StationApproachPlanBuilder.TryBuildStart` docks it with the real A and hides what the recording has of A and of the docked pair, also when the drawn part begins docked or right at the undock. The four `station-*-recorded` loops missed by up to 1,400 km; `station-direct` and `station-phasing` now dock at both and stand 34 km beside B at the undock (LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP), `station-stay` 6.9 km beside A after the way back, `station-trio` still misses C (below).
- OPEN: where A and B line up too rarely, B alone times the loop and nothing waits for a third station: on `station-trio-recorded` Station C is then missed by up to 1,400 km. Proposed: keep the docked wait at B (`ReadWayOn`) for a loop timed by B alone.
- BUILT, from a base to a station round the same body: timed by the station's passes like a launch from the pad (`mun-base-mun-station`, 433 km off before).
- BUILT with the two moved-station lines below: a flight that starts at a station and only lands, or goes on to a base, leaves in step with that station (`mun-station-landing` 493 km, `kerbin-station-landing` 1,500 km, `mun-station-mun-base` 291 km off before). The pair it undocks from is no live vessel (its name was the ship's), so nothing timed the loop; its recorded orbit does now, which is the station's own. Not covered: a station moved along its orbit since is left where the recording had it.
- OPEN: with a moon or a landing after the first station (`kerbin-ground-station-mun-station` and the same on to a base) the flight needs more than two things in place, nothing times it, and it misses the first station by up to 1,480 km. A supply route of the same flight leaves on that station's passes. Proposed: the same for loops, with the moon left to plan step 5.3.
- BUILT 2026-12-24, owner ruling: a loop never waits or stops because of the real station. `Missions/StationsAsFlown.cs` is the one place a loop's build asks for its stations. In place (`StationOrbitMatch` Match) the real one times the loop and is docked with; moved, gone or unreadable, the station's recorded orbit times it and it is drawn with recorded ghosts alone. The launches of the pad, two-station and three-station fixtures are the same to 0.1 s before and after the move (`StationsAsFlownTests`). Removed: the stop of LOOPED-DOCK-LIVE-STATION step 6, its two screen messages and its hover reason. Supply routes hold as before. Text: `design-mission-phasing-alignment.md` 5.8.
- BUILT, the ship a lander comes back to round another body: it came along in the same flight, so when the real one is gone nothing waits for it and the landing keeps its aimed way in (`StationsAsFlown.CameAlong`).
- BUILT, a move that does change the launches (the station stood out of step with the recording and then left its orbit): the run under way is finished on the clock it was started with (`MissionLoopUnitBuilder.FinishesItsRun`, `StationLaunchCommitment.LoopRun`). Known limit, small now: a load in the middle of exactly such a run forgets it, and the ship moves once to the new clock.
- Cost: the first question to an old pad loop takes 3 to 4 ms whatever its age (it was 25 ms after 10 Kerbin years): its launches are kept in stretches of 256 spacings instead of 4,096, and only the stretches that touch the question are worked out. The Missions window builds its loops again only when `MissionLoopUnitBuilder.BuildSignature` moves, as the scenes do (the same lines as PR 3628) (0.05 to 0.3 ms a frame); it built them every frame.
- Known limit: the flight arrives where the ground is right, so a station whose orbit is stretched stands up to its own height difference away from the recorded dock (LSD-2: up to 15 km). A recorded station-relative approach takes it up in the hand-over; a timing-only one does not.
- Flown green 2026-12-24: LSD-1, LSD-2, LSD-3, LSD-9, LSD-13 and the new LSD-23. On to a third station has no lane: the stations of `station-trio-recorded` line up too rarely.

---

## LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP: a looped ship that undocks from the second station of its flight steps 8 to 50 km onto its own path [FILED 2026-12-24 from the situation tests; computed, not looked at in the game; mission loops, low; OPEN]

- What the player sees: docked, the ship is at the real Station B. At the undock it stands beside it by as much as the launch missed the line-up, 8.6 to 34.4 km on `station-direct-recorded` and `station-phasing-recorded`.
- Cause: the launch has Station A exactly in place and B within a tolerance of seconds. `StationLeaveBlend` takes the ship from the live station to its own path over the stretch recorded beside it. These two recordings have no such stretch at B (time warp from the undock on), and on `kerbin-ground-two-stations` the station is 50.05 km from its place on one launch, past `StationLeaveBlend.MaxGapMeters` (50 km).
- Proposed: for a stretch with no samples beside the station, let the ship leave on the station's own phase and take the error out over the next lap, as the approach does in the other direction. A supply route's run ends at its last dock and never shows it; at a stop before that one the wait has brought the next station into place, not this one.
- Round a moon the step is smaller: 1.4 km at a station round the Mun, 1.0 km round Minmus. Rows: `LeavesB` in `SituationMatrixTests` and `ForgedMatrixTests`.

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

## B9-SXT-VEN-PARTS: support B9 Aerospace, SXT Continued and Ven's Stock Revamp [FILED 2026-12-24 on the owner's go ("start work on these"); mods, ghosts, medium; lanes PP-58 to PP-61 authored, never flown]

Install profile `modded-b9aero` (B9 Aerospace 6.6.0 with HX and Legacy, SXT Continued 0.3.31.1, Ven's Stock Revamp 1.16.1). Read from the configs and the decompiled plugins on 2026-12-24, not yet seen in game. Most parts use stock modules, B9PartSwitch and the Firespitter modules `ModPartModuleTable` already knows. What does not replay as far as the code tells:

- B9's engine and RCS plumes: SmokeScreen effects (`MODEL_MULTI_SHURIKEN_PERSIST`, 24 effect nodes), a node type `EngineFxBuilder` and the RCS effect code do not read.
- B9AnimationModules: the F119 nozzle, the heat glow of three jets and of an HX engine, and the plugs and doors of four intakes (which move with the Mach number).
- `FXModuleConstrainPosition` (stock, unread anywhere in Parsek): the F119's nozzle plates, a cockpit, one part of Ven's.
- `FSVTOLrotator`: the holder of B9's VS1 and VA1 engines, which the player tilts.
- `SXTRotatingMk2Ring`: a ring that turns as long as it is switched on; it is an `FSanimateGeneric`, which replays as a clip played once.
- `SXTAlouetteI` has four solar panel modules and only the first is recorded: SECOND-DEPLOYABLE-NOT-RECORDED.

Not installed, so not looked at: the landing gear of B9 Legacy, which exists only beside KSPWheel, and the unofficial B9 6.6.1 for KSP 1.12 (not on CKAN).

## KER-SWITCH-TO-TARGET-SKIPS-GATES: Kerbal Engineer's "Switch to Target" button skips Parsek's switch rules [FILED 2026-12-24 from reading the source of Kerbal Engineer Redux 1.1.9.5 (jrbudda/KerbalEngineer 54b8b73) after the owner's question; not tried in game; mod support, low]

- What it does: the mod's Target Selector readout has a "Switch to Target" button (`TargetSelector.DrawTarget` -> `FlightEngineerCore.SwitchToVessel`), and the next `Update` calls `FlightGlobals.SetActiveVessel(vessel)`. Parsek's rules sit at the stock controls, not in `SetActiveVessel` (`ReFlySwitchGate`), so this path meets none of `MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch`: during a Re-Fly it can leave the re-flown vessel, and with a recording running the merge / discard step before the switch does not run and no switch intent is armed.
- What already holds: a target that is a replay opens the watch (`GhostVesselSwitchPatch`), and in a far watch the switch waits for the ship and then takes the normal rules (`CameraDroneSwitchTokenPatch`).
- Fix: a Prefix on `KerbalEngineer.Flight.FlightEngineerCore.SwitchToVessel(Vessel, ITargetable)`, found by name like the HullcamVDS patches (absent mod = no patch), that asks `PrepareOwnedVesselSwitch` with its own path name. Decide whether the mod's own hand-over of the target (the old ship becomes the target) is kept.
- The rest of the mod was read and nothing else conflicts: no Harmony patches, nothing written to the save, and it only reads the active vessel, the target and the vessel list. In a far watch or a rewatch the active vessel is Parsek's camera, so its readouts show the camera's numbers, or hide in a career whose access comes from an Engineer or an Engineer part.

## ~~MOD-PART-GLOW-THROW-AND-CLIP-SLOTS~~: a mod part module that throws could cost position samples, and two modules on one part shared clip slots [FILED and FIXED 2026-12-24 (1.0.6) from the mod support review; recorder, low, no case known; unit tests only]

- `ModPartModulePoll.TryReadGlow` read the mod's `IScalarModule.GetScalar` without a catch. The part poll runs before the trajectory sample in `FlightRecorder.OnPhysicsFrame`, so a radiator that threw would have cost that frame's position. Fix: caught, one rate-limited WARN, the glow keeps its last state.
- A `ModuleClipPlayed` event carries the part and the clip slot, not the module. The recorder wrote the clips of every deploy module on a part and the ghost builds only the first one's, so a second module's clip could play as the first one's, and two held levels in one slot overwrote each other at every poll. Fix: only the part's first deploy module records clips (`HoldsPartClips`, the module the ghost takes them from), with one log line for the other.
- `AModulesClipSlots_StartAsTheyWereSaved` pins the saved clip slots of every row on main.

## MOD-UPDATE-CHECK-AT-START: after a mod update Parsek can silently stop recording or showing something of that mod [FILED 2026-12-24 from the mod support review, by code read; mod support, medium; starts after the part mod threads of 2026-12-24 have merged; OPEN]

Only a missing state field of a `ModPartModuleTable` row warns. A missing spin, broken, veto, presence or held-level member is dropped with no line (`ModPartModulePoll.BuildEntry`), a renamed module is never matched, renamed TweakScale keys read as an unscaled part, and a changed type or size of SCANsat's `Coverage` is skipped while the log says its maps are kept. "ResearchBodies not loaded" and the Contract Configurator line are also written when the mod is there and only its type was renamed.

Fix: one check at startup per supported mod that finds its assembly and logs one WARN naming what is gone, optional row members included. It replaces the seven hand-written loaded-assembly scans (`FarWatchTerrainReset`, `StageRecoveryCompat`, `WaterfallCompat`, `GhostVisualBuilder.WaterfallLightFx`, `ScanSatProgress`, `GhostAeroFxRenderer`, `FlightRecorder.StartRecording`), which do not match names alike: KSP overwrites `LoadedAssembly.name` with the KSPAssembly name, so both `name` and `dllName` are to be read. With it: a test that every row with clips has its slots pinned. No new player-facing message.

## ~~HULLCAM-CAMERAS-IN-WATCH~~: V steps through the HullcamVDS Continued cameras of the watched ship [BUILT and FLOWN 2026-12-24 (1.0.6), PR 3676; watch and rewatch, owner request; HUL-1 green `2026-12-24_1258`]

Owner, 2026-12-24: "we need to add support for Hullcam during Watch / Rewatch; we would switch through the cameras using V key". Built: V goes Free, Horizon, each hull camera on the watched ghost, Free, in the near watch, the far watch and a rewatch (`design-far-watch.md` 7.8, `mod-compatibility-notes.md` "HullcamVDS Continued"). `WatchMountedCameraTests` cover the order, the view decision, the zoom and the module reading. HUL-1 presses V through a docking port's NavCam in a rewatch and in a near watch: the picture stood 0.000 m and 0.00 degrees from the camera's place each time, and the mod's own view agrees with it. PP-51 / PP-52 compare the mod's 21 parts with their ghosts (24 of 24 cases pass). Not flown: a camera inside the far watch of a current flight, a zooming camera, and a picture with the planet in it (the port faced the sky).

## TRAJECTORIES-OFF-IN-WATCH: the Trajectories mod stayed on, and could be switched on, during a Watch and a Rewatch [BUILT 2026-12-24 (1.0.6), branch `agent/project-thread-ogsm08`; owner request; TRJ-1 owed]

Owner, 2026-12-24: "for trajectories - check in a thread that it can't be turned on during ghost watch/rewatch". It could, three ways: it stayed on when a watch began with it on, its toolbar button (left click the line, right click the window) worked, and so did its keys, which it reads itself, so no input lock stops them. What it drew belonged to the ACTIVE vessel: the player's own unattended ship in a near watch, the invisible camera drone in a far watch and a rewatch, never the ship on screen.

Built: its per-frame step is skipped while a watch or a rewatch runs, its lines, window and navball marks are hidden through its own code and its toolbar button is greyed; its settings are never written, so the first step after the watch shows everything as the player had it (`TrajectoriesWatchOff`, `TrajectoriesWatchPatch`; `mod-compatibility-notes.md` "Trajectories"). `TrajectoriesWatchOffTests` cover the decision and the member reading.

Owed: TRJ-1 on `modded-parts`, which now pins the mod: on, a rewatch, back on, a near watch in flight and on the map, back on.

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

## TWO-STATION-LAPS-BESIDE-A-LANDER: a trip from one station to another that also lets a lander go and meets it again may change laps while the lander is away [FILED 2026-12-24 from reading the code, not seen; loops and routes, low]

`MissionLoopUnitBuilder.StationLadder.cs` and `ReadCoastBack` (`.WayBack.cs`) take the coast whose laps line a trip up with two
stations from the ship's own orbits and do not ask `LapsEveryShipLetsChange`. They cannot ask it as it is: the station a trip
leaves is often a row of the mission too, is met again on the way back, and its lap never fits the coast's, so the answer would be
"none" for every trip there and back, although the real station is what the trip is lined up with. Fix: leave the locked stations
out of the other ships, then ask.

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
kept before a landing, a launch from a moon, and the laps added or left out to meet one station or a moon; not by a trip that
meets two stations (todo TWO-STATION-LAPS-BESIDE-A-LANDER), and not by a flight past several planets, which refuses such a
cut by its own check (`MissionTour`, `ReasonCutsAnother`). Where other ships leave the wait before a landing in parts, the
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

## ROUTE-LATER-STATIONS-NOT-TIMED: a supply route flies to its fourth place and later ones as recorded, up to 3,000 km from the real station [FILED 2026-12-24 with ROUTE-GROUND-SECOND-STATION-NOT-TIMED; supply routes, medium; not built]

- Two docks of a run are timed: ground, A, B or A, B, C. The next ones are flown the recorded time after the last timed dock. The log says so: `later-stops-not-timed` in the lines `Docked stays:` and `Docked stay cuts:`. Until 2026-12-24 the third place was not timed either when more followed.
- Nor is the second station of a flight that goes on to another body (`duna-two-stations-recorded`, Kerbin station then a Mun station): the next leg is timed round one body alone. Rows `Owner.SecondStation`.
- A run that comes back after the next station (A, B, C, A or ground, A, B, A) does not wait for that station: the wait would give up the recorded phase to the station it comes back to. Log: `next=cannot-tell:comes-back-after-the-next-station`.
- What it takes: a list of legs in place of the one `RouteNextDockUT` / `RouteLadderStay` on `Mission`, one search per leg in `MissionRelaunchSchedule` (each leg starts from the error the last one left), and an approach plan per dock. `StationLegOn` is the leg.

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

## LOOP-SHIP-BLINKS-BESIDE-A-STATION: about 3 s after an undock a replayed ship stands km away for a frame or two [FILED 2026-12-24 from the situation tests; computed, not looked at in the game; mission loops and supply routes, low]

The recorder writes one 0.04 s piece of the ship's own path about 3.3 s after an undock, between two pieces recorded beside the station (`station-direct-recorded`, `station-trio-recorded`, `station-stay-recorded`). That piece is drawn on the ship's own path, 0.3 to 13 km from the live station, and the next one beside it again. `StationLeaveBlend` only reads over it to find the end of the stretch. Proposed: draw a piece shorter than `LoopStationAnchor.RunGapToleranceSeconds` between two pieces beside the same station beside that station too.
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

## ~~W1-LOOP-CLOCK-PATTERN-TOO-NARROW: lane W1-watch-distance-cutoff is red on a loop clock reading a tenth of a second later~~ [FILED 2026-12-22 during the merge of main into the multiplayer line; lane only, no product fault known; FIXED 2026-12-24 on `multiplayer`]

- What: the lane requires `Chain-loop unit owner=0 (...) at loopUT=434\.5` for probe A; the game logs `loopUT=434.61`. The jump goes to UT 21984, loop clock 434.575, and the first evaluation lands a few physics frames after it, so the decimals depend on the frame.
- Fix: widen the pattern a little, to `434\.[5-9]`. The member it names stays pinned, and its window (212.20 to 853.72) is far wider. The seed line beside it already accepts `434\.[0-9]`.
- Main at 8dfecaa848 does not have the fix; the same line there merges cleanly later.

---

## LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT: a loop or route that docks with a base on the ground waits for neither the pad nor the moon [FILED 2026-12-24 from made-up flights (`ForgedMatrixTests`, branch `lr-next4`); computed, not looked at in the game; loops, routes, high]

A ship that comes within a few hundred metres of a landed base through the air or space is recorded relative to it, so the base is a vessel to meet. `MissionPeriodicity.ClassifyVesselOrbitalConstraint` finds no closed orbit for it (`TryGetVesselOrbit` refuses a landed vessel, which is right: PERIODICITY-LANDED-ANCHOR-PHASE-LOCK) and answers `Rejected`, and `ExtractConstraints` then sets `UnsupportedRendezvous` for the whole flight. The pad, the moon and the landing place it had already found are not used.

KSC to a Mun base misses the Mun by 4.7 of its spheres and jumps 1,360 km; the same landing with no dock misses by 0.02. KSC to a Minmus base: 20 to 24 spheres. KSC to a Kerbin base: up to 872 km. 15 rows name it (`Owner.BaseNotTimed`). A ship that lands farther off and drives in is recorded on the ground there and was not tried.

**To fix:** a base turns with its body, so it asks for nothing beyond the landing there: a landed anchor should add no constraint instead of refusing the flight. **To prove:** those rows, then a flown lane (no recorded flight lands beside a base on the Mun yet).

## ROUTE-ENDING-AT-A-BASE-NOT-AIMED: a supply route to a base on another planet waits at that planet's edge and comes in with a step [FILED 2026-12-24 from made-up flights (`ForgedMatrixTests`, branch `lr-next4`); computed, not looked at in the game; routes, medium]

A route's run ends at its last dock, so the ship's line ends `Docked` and not `Landed`, and `OrbitArrivalTurn.LineEndsOnTargetSurface` answers `not-landing`: the way in is not turned to the ground. The route waits at the edge instead (40,900 s at Duna, 1.14 million s at Moho) and enters one sphere off. The same flight as a loop, whose line goes on to a landed end, is aimed. Rows with `Owner.BaseNoLanding`.

**To fix:** a line that ends docked with a vessel on the ground of the planet is a landing there.

## ~~LP-8-ICON-JUMP-AFTER-TS-LOAD~~: a looped ship's map icon jumps once, two frames after the Tracking Station opens [FILED 2026-12-24 from lane LP-8 `2026-12-24_0512` at `f4288d9b9` (PR 3631), FIXED 2026-12-24 (1.0.6), LP-8 green `2026-12-24_0754`; map, loops, low]

Loop A of LP-8 (tree 400394de, on its way from Kerbin to the Mun) moved 1382 km in one frame at 1x, two frames after the load into the Tracking Station (`icon-teleport`), and was right from then on. V24W reads the same kind on main and tolerates it. For the player it is one frame at the wrong place.

Cause: the Tracking Station made the map vessel of a re-aimed launch on the recorded orbit, not on that launch's own, and the first refresh kept it there because the orbit's start and end times were the same. Now it is made on the launch's own orbit, as the flight map does, and a looped ship's orbit is set again at every refresh (`GhostMapPresence.TrackingStationLifecycle.cs`, cell `TrackingStationRefreshPhaseTests.Segment_OfALoop_ReappliesWithTheSameBounds`).

Seen again by LP-10 (`2026-12-24_0603`, 2 icon-off-orbit and 1 icon-teleport), V14T, V15T and V16T.

Cause (read by the flights thread): in the single frame that creates the ghost's map vessel, its icon is drawn once without the loop's clock shift. The fix is in its own PR. LP-8 and LP-10 allow no anomaly, so both prove it: LP-10 green on the fix (PR #3650) `2026-12-24_0705`, LP-8 `2026-12-24_0754`. The two line blinks of LP-8's flight were the lane's: at 100000x a frame of the Tracking Station is 2000 s, as long as the 2011 s orbit the line was on; the long warp now runs at the Space Center.

---

## ~~FAR-WATCH-LAST-DRONE-COUNTS-MISSING~~: the camera drone's counts of a watch's last seconds were not in the log [FILED and FIXED 2026-12-24 from lane FW-6 `2026-12-24_0317`, branch `far-watch-drone-summary`; far watch, diagnostics, low]

The drone's tick summary (`[CameraDrone] ticks= ... floorClamps=`) prints at most every 5 s, and nothing printed it when the watch ended. FW-6 went down to the Mun at 100x and 50x, so the landing came after the last line and the lane could not see whether the drone had been held above the ground (PARSEK-FAIL on its `floorClamps` pin alone). Only the log was short; the floor code is unchanged.

**Fix:** the hand-back prints the summary once more, outside the rate limit, with ` at=watch-end`. `FarWatchFix2Tests.HandBack_PrintsTheFinalTickSummaryOutsideTheRateLimit`. Flown: FW-6 red without it on main (`2026-12-24_0350`), green with it (`2026-12-24_0414`, `floorClamps=29`).

## LOOP-MOON-TOUR-DRIFTS: a looped flight between two moons leaves one of them further behind on every launch, and a Mun to Minmus loop can wait 17 years [FILED 2026-12-24 from the headless replays of the recorded flights (`ReplayLaneModel`); computed, not looked at in the game; mission loops and supply routes, medium; plan-one-launch-planner.md step 7 replaces this timing]

The launch schedule of a flight between two moons takes whole periods of one moon and lets the other slip as long as it stays inside its tolerance, which is about the width of that moon's sphere. How far the ghost then ends beside the moon, in spheres of it:

- `vall-transfer-recorded` (Laythe to Vall, every Vall orbit): Laythe 0.0001 on launch 0, 0.050 after 2 Kerbin years, 0.249 after 10, 0.497 after 20, 0.994 after 40, 1.242 (a `jump`) after 50. Vall stays at 0.0002. Two Laythe orbits are 0.33 s short of one of Vall, and nothing takes it back.
- `vall-tylo-recorded` and `laythe-tylo-recorded`: Tylo 0.179 and 0.232 after 10 years, 0.709 and 0.923 after 40.
- `mun-minmus-recorded`: the Mun 0.162 on launch 0, then 0.162 more on every launch, 0.972 on launch 5 (year 2.3). Launch 6 comes at +177,756,236 s, 17 Kerbin years after launch 5, and is 0.904 off. `minmus-mun-recorded` reads the same 0.162 a launch.
- `jool-tour-recorded` (Kerbin, Laythe, Vall, Tylo): the wait at Jool's edge keeps Vall (0.0004) and loses Laythe by 0.082 and Tylo by 0.058 a launch: 0.491 and 0.350 on launch 5. These read `jump`.
- `jool-laythe-bop-recorded`: no wait for the moons at all; Laythe is 13.7, 9.4 and 7.3 spheres away on launches 0 to 2, Bop 205, 98 and 124.
- `tylo-bop-recorded`: Tylo 0.584, 0.823, 0.240, 0.344 and 0.928 on launches 0 to 4, up and down and not steadily; Bop 0.0003.

One moon from the planet's own ground has the same cause (added 2026-12-24, matrix rows of `SituationMatrixTests` and `RuleAudit`): the launch counts days of the pad, and the moon may be off by the time it takes to cross its own sphere (`MissionPeriodicity.ToleranceSecondsFor`, `Missions/MissionPeriodicity.cs:2156-2162`, read by `TryFindNextScheduleK`). The step is at the moon's edge, map and flight scene alike; the ship then flies on right beside the moon.

- `mun-orbit-recorded`, loop: 0.485, 0.969, 0.706, 0.222 and 0.264 of the Mun's sphere on launches 0 to 4, up to 2,350 km. `interbody-route-recorded` (the Mun trip), loop and route: 0.222, 0.264, 0.927, 0.653, 0.432.
- `mun-landing-recorded`, loop: 0.004 to 0.019 at the edge, then a step of 1.8 to 9.4 km 38 s later.
- `minmus-orbit-recorded`, loop: 0.0196, then 0.0196 more on every launch (50 days of the pad are 160 s longer than one Minmus orbit).
- `duna-one-recorded`, loop: Ike 0.0004, then 0.0003 more on every launch. The wait at Duna counts Duna's days (65,517.859 s) and not Ike's orbits (65,517.862 s), `Reaim/ArrivalHoldPlanner.cs:230`. The 0.078 seen in the dry lanes is that second a launch after the 580 years the fixture's save is old; nobody sees it in a career.
- Smallest fix: the turned Mun path of routes for loops too (plan step 2) and the whole path turned from the planet to its moon (plan 4.3 item 3), so no launch depends on where the moon stands. A smaller tolerance alone only makes the waits longer.

Not this bug, checked 2026-12-24: the 0.026 spheres at Pol are the test bodies (`SplitRuleV4` rounds Pol's eccentricity to 0.171; with 0.17085 two recordings meet to 233 m), and the 0.009 to 0.023 at Moho and 0.0058 to 0.0064 where a trip to Eeloo leaves Kerbin are a change of speed, not a step: the paths meet to 3 m, and the crossing census compares them up to 180 s after the edge. Tests: `LoopDefectPinsTests` (tolerance, Duna's days, Pol).

Lane LP-3 reads the first line in the game on launch 0 and after ten years.

## LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH: a ship the player keeps flying is recorded on its own path when it leaves a station, and the station relative to it [FILED 2026-12-24 from the owner's answer of 12-24 11:17; recorder, loops and supply routes, medium; point 1 FIXED 2026-12-24, points 2 to 5 OPEN]

- What the player sees: a loop or route ship comes in beside the real station, but leaves on its recorded path, off by whatever the real station is off (up to some km).
- Cause: inside one flight a recording may be stored relative only to one with a lower `TreeOrder` (`AnchorDetector.IsRecordingAnchorDAGOrderEligible`), and an undock added the half the player kept first (`ParsekFlightSplitBrancher.CreateSplitBranch`). So it was right only when the player stayed with the station. Wrong in `bdock-relative-recorded`, `duna-two-stations-recorded` (leaving Station II) and `minmus-station-recorded`.
- ~~(1) The recorder~~: fixed for new recordings. `Recording/UndockStationHalf.cs` decides which half is the station, and that half joins the tree first, in the focused and the background recorder. Evidence, first match: the dock's partner that was no vessel of the flight; vessel type Station or Base; the origin a docked start was bound to; the order the dock itself had; the heavier half. One Info line per undock, `undock station half ... rule=`. `UndockStationHalfTests` runs it over every undock of the recorded flights.
- (2) Flights already recorded: on replay, turn the station piece's stored offsets round where it was recorded relative to the ship. Recordings themselves never change.
- (3) Docked: keep the ship's own ghost at its last docked place beside the real station; today it is hidden while the pair is docked, because the merged ghost would show the station twice.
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
- The watch: a camera on the docking ship still ends at the dock and goes to the next copy, as on a route. `DecideWatchedLineEndStep` had to be told so, because the ship now has a later row and the watch would have stayed on an undrawn ship.
- Tests: `StationApproachPlanTests` (after-dock members, the pair split by a kerbal, the watch), row `bdock-recorded` of `SituationMatrixTests`. Owed: LSD-1 and LSD-2, whose last seconds are after the undock, have not flown with it.

---

## LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS: a looped or route ship is hidden for the time nobody recorded it, between two of its recordings [FILED 2026-12-24 from `duna-two-stations-recorded` (lane DSS-1); computed, not looked at in the game; loops and supply routes, low, a question for the owner; OPEN]

- What the player sees: 45 s after it leaves the first Duna station the ship is gone, and 188 s later it is back on its orbit.
- Cause: the flight was committed there and taken up again later with Fly or Switch-To. Between the two recordings (UT 72353312.46 to 72353500.04) no recording holds the ship. `CoastBridgePlayback` spans a hole inside one recording, not one between two.
- The same hole keeps the landing-side trigger off (`Reaim/DescentTrigger.cs`, contiguous=False), so this flight does not wait at Duna's edge as `duna-second-station` does.
- To decide: draw the orbit it left on across the hole when both sides lie on one orbit, or leave it hidden. "Never leaves a part out" is about flown parts; this one was flown and not recorded.
- Rows: `NobodyRecorded` in `SituationMatrixTests` (loop and route).

---

## ~~ROUTE-LOW-STATION-READS-AS-GROUND~~: a supply route to a station in a very low orbit round an airless body is not timed to it [FILED 2026-12-24 from `mun-low-two-stations` (Mun, 20 km) and `slate-station-long-stay`; FIXED 2026-12-24 (1.0.6), lane FFL-2 not flown yet; supply routes and mission loops, medium]

- What the player saw: with the station 20 km over the Mun the ship docked 19 km beside it. At 40 km the same flight docked exactly.
- Cause: a stay under the approach height carries the label Approach, which counted as ground. The turn of the body became a second thing to wait for, and the station ladder wants the station alone (`no station ladder: constraints=2`).
- Fix: Approach only names a height over a body without air. It belongs to the ground only on the way up from it (the recording began below orbit) or down to it (it is falling when it ends), also when the piece on the surface is cut off and not looped (`GhostPlaybackLogic.ReadGroundEnds`), or where another recording of the mission touches that ground. The scheduler (`MissionPeriodicity.IsOnlyPassedLow`) and the playback (`BuildLoopTurnBackBodies`) read the same rule, so a mission waits for the ground of the bodies its samples are kept on and of no other. One exception, as before: at a planet reached from another planet the arrival still waits at the edge of its sphere for the ground, so a low burn there replays over the recorded ground and every orbit turns by the same angle (`MissionPeriodicity.IsPlanetReachedRoundTheSun`, `GhostPlaybackLogic.UnitGroundTarget`). This also closed the moon trips Laythe to Vall to Tylo and Vall to Tylo (`vall-tylo-recorded`), and REAIM-LOW-BURN-DRAWN-OVER-THE-GROUND.
- Lanes: FFL-2 was turned round before its first flight (two exact docks). V43M pins two constraints now instead of three and needs a new flight.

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

## ~~LOOP-LAUNCH-FROM-A-SLOW-PLANET~~: a looped launch from the ground of Moho leaves at an angle to its transfer [FILED 2026-12-24 from `moho-ground-kerbin-orbit`; FIXED 2026-12-24 (1.0.6); live-proven, lane FFL-27; mission loops, low]

- What the player saw: at the edge of Moho's space the ship stepped by one sphere and the path bent 30 to 141 degrees.
- Cause: the launch moved in whole days of the pad's planet, so that the climb fits the ground. Moho's day is 56 Kerbin days, so the launch was up to 28 of them from the best date, and the turn of the way out refused it (`launch-day`: the ship would stand at the edge for as long).
- Fix: where the day is too long to wait for, the launch time is the turn, as at a moon. The climb stays over its ground, which has turned by the launch hour, and everything drawn up to the edge turns with it. Of the hours up to 0.3 of a day from the best one, the launch takes the one whose path bends least (`Reaim/GroundLaunch.cs`, `MissionLoopUnitBuilder.GroundLaunch.cs`; `plan-reaim-moon-launch.md` 19). No wait at the edge, a launch at every window, and corners of 14 to 63 degrees over the first five. A corner over 90 degrees is refused.
- Not covered: a stop at a station or a moon of that planet, a dropped stage whose orbit cannot turn with the ship (the unit keeps whole days, `keeps whole days: reason=`), and a slow planet other than Moho in a recorded flight.
- Tests: `GroundLaunchTests`, `OrbitDepartureTurnEligibilityTests`, rows `moho-ground-kerbin-orbit` and `moho-base-kerbin-station` of the matrices. Lane: `FFL-27-moho-ground-kerbin-orbit`, green on its first flight (`2026-12-24_1446`). There the 31 hours of the first window took about 107 ms, once, when the loop was switched on; each later window is asked once and kept.

---

## LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT: a looped trip home from Plock loses its path at the fourth launch [FILED 2026-12-24 from `plock-ground-kerbin-orbit`; computed, not looked at in the game; Outer Planets Mod, low; OPEN]

- What the player sees: three launches, 24 years apart, are aimed. By the fourth Plock is much farther from the Sun than on the recorded date, the ship would need a path out of the Sun's system to be home in the recorded time, and the window falls back to the recorded path: 1,700 spheres off.
- Cause: the time of a trip is held within 6 to 20% of the recorded one, by how oval the TARGET's orbit is. The start is not looked at, and a trip that takes longer is not drawn later either: letting the start widen the band moves the jump from Plock to Kerbin and closes nothing.
- Needs the owner's rule on how much longer than flown a trip may take; within it only the windows in which the flown time fits would be launched.
- Row: `OvalPlanet` in `OuterPlanetsMatrixTests`.

---

## ~~REAIM-LOW-BURN-DRAWN-OVER-THE-GROUND~~: at a target whose arrival is turned, a burn close over the ground is drawn hundreds of kilometres from the orbit [FILED 2026-12-24 from `kerbin-past-tekto-slate`; FIXED 2026-12-24 (1.0.6) with ROUTE-LOW-STATION-READS-AS-GROUND; computed, not looked at in the game; mission loops, medium]

- What the player saw: at the braking burn the ship jumped 1,230 km and back.
- Cause: a burn under the approach height was drawn over the ground (label Approach), while the orbits before and after it are turned.
- Fix: a low pass that no recording of the mission lands from turns with its orbits (`GhostPlaybackLogic.MeetsTheGround`).

---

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

---

## MARKER-BESIDE-A-STATION-THAT-MOVED: beside a station that no longer stands where the recording left it, the map marker of a looped ship is not at the ship [FILED 2026-12-24 from the same comparison; map look, low; OPEN, waits for "loops line up with stations"]

- The ship is drawn beside the live station; the marker (no orbit icon there) stands at the recorded place. 7 to 18,000 km apart, the angle the station is ahead or behind: `kerbin-station-long-stay`, `slate-station-long-stay`, `kerbin-station-mun-station`, `mun-two-stations`, `duna-two-stations-recorded`, `kerbin-ground-ike-station`, `minmus-station-bop-station`, `kerbin-ground-jool-station-eeloo-station` and about 15 more.
- Not built on purpose: by the owner's ruling of 2026-12-24 a loop meets the real station only while it is where the recording left it, else a ghost of it. Both leave the marker where it is now, so the difference goes with that work. `MarkerMatrixTests` leaves the stretches beside a live station and on an approach out; take that exemption away then.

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
- Supply routes at the bodies of the mod: a route between two stations round Tekto and one round Tal are computed and dock on every launch (`tekto-two-stations`, `tal-two-stations`). Lane OPM-2 flies the one round Tekto in the game (green `2026-12-24_1412`): two docks at the live station, the cargo counted.
- OPEN, a flight from Tal that also touched the ground or the air of Wal: it is not aimed and keeps the steps at both edges.
- OPEN, a flight from a moon of one planet down to a moon of a moon of another: that end is refused (`air-or-ground-part-after-the-moon`), so it is not timed; no recorded or computed flight does it.
- OPEN, a station round Wal met on the way out from Tal: not timed, and not refused either.
- OPEN, a station round Tal: both moons are waited for, the station is not (a station round a moon of the target is not timed at all yet, `DestinationConstraintExtractor`).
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

## MOON-STATION-DOCK-OFF-WITH-AN-OLD-RECORDING: a looped ship docks up to 1.2 km beside its Mun station [FILED 2026-12-24; loops and routes, low]

- Seen in the computed flights of `interbody-route-recorded` (tree `02382fcd`): the ship arrives on time to a second, and at the dock its ghost is 1.16 km from the real station.
- Cause: the flight is recorded the old way round, the station relative to the ship, so there is no approach to draw beside the real station (`StationApproachMode.TimingOnly`). The path is turned rigidly, and the real station is not exactly where the recording left it.
- Goes away when old recordings are turned round on playback (the second half of PR 3668's work); the approach is then drawn relative to the station. Rows `OldApproach` of `SituationMatrixTests` and `ReplayProbeTests` hold the gap until then.

---

## MOON-TURN: a flight between a planet and its own moon launches whenever the two stand as recorded [FILED 2026-12-24; BUILT: untilted moons, lanes green; tilted and oval ones, lanes green; from the ground to a station round the moon, lanes owed]

- Built: `MoonTrip` (reads the flight), `MoonTurn` (the launch steps and what turns), `MissionLoopUnitBuilder.TimeByMoonTurn` (row `turned-to-moon` of the launch table, one timing for loops and routes), `LoopPathTurn` (the drawing in all four scenes). Plan `docs/dev/plans/plan-route-catch-up-hop.md` section 10. What qualifies is read from numbers: of stock the Mun, Laythe, Vall and Tylo, of Outer Planets Mod Slate, Polta, Wal and Tal.
- Built for tilted and oval moons (Minmus, Gilly, Bop, Pol, Ike; Outer Planets: Hale, Ovok, Eeloo, Tekto, Priax, Thatmo, Nissee): `MoonBends` / `MoonBend` aim the last coast before the moon, or the first one after it, at the recorded place on the edge of its space; `AimedCoast` and `MoonTurn.Drawing` hand the changed coast to all four scenes. Limit per burn: the change of plane plus 100 m/s (rules file section 16).
- Keeps its old windows, each with one `is not turned to a moon: <reason>` line: a flight that comes back from a station round the moon, one that starts docked at a station, a landing on a moon whose ground turns by itself, a moon that all but hangs over the planet's ground (Karen), and a loop that flies several ships at once from orbit (Laythe, Tylo, Bop, Pol: one leaves in each of its windows).
- Built 2026-12-24, from the ground to a station round the moon (row `moon-station`, `MoonMeeting` and `LowOrbitWait`; plan section 11): the arrival is timed to the station and the rest, less than a lap, is waited out in the low orbit the ship flew first (owner, 2026-12-24 10:57Z). Loops and routes. `minmus-station-recorded` used to miss Minmus' edge by 0.06 to 0.23 of its space. A loop launch that has left keeps its time and its wait when the station is moved (LP-13's first flight, red). Lanes: new LP-13; LP-13, IR-5, IR-17, IR-18 and LP-8 green at their new times.
- Open: the way back from a station round the moon; a flight to one that never flew a low orbit (the coast up to 5% faster or slower); a start at a station round the planet; circling a moon until its own ground has come round, so a station and then a base on Minmus still misses the base. After a stay docked at a Mun station and a landing on the Mun the ship can step by up to 3 km as it leaves the station (`kerbin-ground-mun-station-base`: the stretch beside the station ends at a recording cut 10 s after the undock, so `StationLeaveBlend.TryFindHandOver` finds no place).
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

## ROUTE-DENSER-LAUNCH-LIST-OWES-OLD-LAUNCHES: a running route delivers launches that never flew when its launch list becomes denser [FILED 2026-12-24, read from code, not run; routes with a launch list, low; not built]

- What happens: a route's cursor on a launch list is a place in that list, with no note of which list. When the list gets more launches than before (another game version, a station whose orbit changed), the cursor lies behind the launch that is up and the catch-up delivers every place between at once.
- The other direction is handled (`RouteOrchestrator.LowerCursorsAheadOfSchedule`, LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING); a route whose station was moved away and back goes over the plain clock and is clamped (`ClampStampedCursorsIntoSchedule`).
- Fix idea: save the launch time the cursor counts beside it (an additional key, no format step); when the list no longer has that time at that place, set the cursor to the newest launch before it. Belongs with the hand-over of runs under way.

---

## LOOP-LANDING-WAIT-MAP-LINE-JUMPS: the map line of a way down moves to its place only when the wait before it ends [FILED 2026-12-24, read from code; map and Tracking Station, visual, low; not built]

- What happens: after changed laps a loop or route ship waits in its last orbit until its landing place is under it. While it waits, map line pieces ahead of it, on the way down, are drawn with the shift the ship has now, so beside the place; when the wait ends they jump onto it. The ship, its orbit and the landing itself are right.
- Why not built: the shift is read at the replay head for every leg and forward arc (`GhostTrajectoryPolylineRenderer.ResolveLegTurnBackSeconds`, `ResolveLegLoopTurnBack`, `RefreshForwardArcs`), and `TryAnchorLegToConicSeam` ties the first leg to the end of the orbit before it, where the two do not meet until the wait is over.
- Fix idea: read the shift of a piece that begins in a later `GroundStretch` at that piece's own start (0 there), and leave the seam to the orbit open while the head is before the hold.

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

## GHOST-STANDS-STILL-AT-A-SECTION-END: past a section's last sample the ghost stands still over the ground for up to 3 seconds, then jumps [FOUND 2026-12-24 with MarkerMatrixTests at 400 instants a row; computed, not looked at in the game; ghosts, low; OPEN]

- What the player sees, in a loop and in a plain replay: far from a planet the ground sweeps the ghost sideways (106 km in 1 s near Jool, `jool-pol-recorded`, 89 km in the other Jool flights), in low orbit it falls behind (5.5 km after 3 s, `depot-route-recorded`; `eve3-landing-stock` 7 km, `jool-laythe-bop-recorded` 1.4 km, `eve-gilly-recorded` 1.1 km). The map marker goes on and is right.
- Cause: `ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback` lends the section one sample of the next one. It finds none when the next section is an orbit checkpoint, and one that is still seconds before the section's end when the two overlap.
- Fix idea: lend samples until the section's end is covered, and look past orbit checkpoints of a few seconds.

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

## SECOND-LEVEL-RUNWAY-NAME-IS-NOT-A-LAUNCH-SITE: a plane standing on a career's second-level runway is not known to stand on a launch site [FILED 2026-12-23 from the measuring flight of RUNWAY-CIRCLE-MISSES-LOWER-LEVEL-START-SPOTS; name measured, effect from code reading, not flown; supply routes, career, low]

- Measured (`2026-12-23_1141`, stock-minimal): a ship rolled out on the second level of the Runway has `landedAt = KSC_Runway_09`; on the first and third level it is `Runway`.
- `LaunchSiteRegistry.StockNames` knows only `Runway`, so `FlightRecorder.ResolveLandedAtLaunchSite` answers null there.
- Expected effect: a plane that reads LANDED instead of PRELAUNCH (wheels, after a revert or a reload) and is recorded from that runway gets no launch site, so a supply route made from the flight does not count as starting at the Space Center. A fresh launch is not affected (`prelaunch` / `fresh-rollout` gates).
- Next step: confirm it with a wheeled craft on a second-level runway, reload, record; then read the name as `Runway`.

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
  when the lane flies next. On 777fd0ede (2026-12-23) SITES-3 and SITES-1 went through again, watcher beside SITES-3, no stall.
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

## LANE-REVIEW-LEFTOVERS: small items the 2026-12-22 lane review left [FILED 2026-12-23; OPEN: six report-only save blocks; test lanes, low]

- Done 2026-12-24: the census lanes GUI-9 (`2026-12-24_1208`) and GUI-10 (`2026-12-24_1211`) are green at `windows=13` and MRW-6 is green (`2026-12-24_1157`); 23 save blocks of 17 lanes gate now, each off two matching runs named in its spec (green, except that SPL-1's `2026-12-22_2117` was red on its recording count alone).
- Left, report-only: DBR-1, LFH-1 and PHC-0 have one green reading each; the structure blocks of ASR-3, ASR-4 and ASR-8 were last read before split rule 4. Compare `observed` in the next green result with the block, then set `gating = true` and add the lane to `ARMED_ALLOWLIST`. No flight of their own is needed.
- The results archive misses some flights: about 35 `.<runId>.archive-tmp` folders since 5 December are copies whose rename Windows refused. `run.py` now tries six times; `archive_results.py --from <results>` copies an older run in.
- Boot sharing between batch lanes is HARNESS-LANE-BOOT-COST.

---

## PARTPARITY-SETTLE-LOOPING-ANIMATION: a part whose animation never stops holds its whole sweep wave for 5 s [part parity sweeps, test speed, low; OPEN: PP-1, PP-3 and PP-7 owe one flight each]

- An animation held at speed 0 no longer waits (`PartParityAnimationHold`, `design-part-ghost-parity.md` 4.1). Never flown.
- Owed, stock-minimal, one flight each: PP-1 (about 11 minutes), PP-3 (13), PP-7 (17). Each must PASS with `gate=ok` against its baseline, show `heldReleases=` above 0 on the wave lines, and log `settle probe step label=<label>: cases= released= wrong= max...Delta= rendererDiffers=`.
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

## LOOP-PARTNER-REFLOWN-NOT-FOLLOWED: a looped mission that takes a docked partner along does not show the partner's re-flown part [FILED 2026-12-24 while fixing LOOP-TIMED-FROM-REPLACED-ATTEMPT, read in the code; missions, low]

- What: with a `Docked partner:` row ticked, the partner's recordings join the loop. If a part of the partner's flight before the dock was flown again, the replaced part is left out and the new attempt is not added, so the partner's ghost is missing for that stretch (it was missing before too: playback hides the replaced part).
- Cause: the partner journey is walked over the partner tree's raw structure, where the new attempt is a root of its own. Fix: walk `MissionCountingFlight.Structure` of the partner tree and keep the raw keys.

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
- Still refused, each with a log line: a window whose recording is already committed, a window behind a later dock (a third ship docked during the stay), a part that could hold cargo and left unrecorded, and every flight recorded before the fix. The undock of a ship nobody flies is ROUTE-BACKGROUND-UNDOCK-NOT-READ.
- For the owner: a landed split stay is played as recorded and not cut to 10 seconds (`split-stay`); no rule covers it.

---

## ROUTE-BACKGROUND-UNDOCK-NOT-READ: the undock of a docked ship the player is not flying closes no dock and reads as no undock [FILED 2026-12-24 with ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED; code read, not seen in a game; OPEN; logistics and missions, low]

- What: when a docked pair in the background undocks (the player flies a third ship, or a kerbal outside), `BackgroundRecorder` writes a `JointBreak` branch point with the cause `UNDOCK`. It completes no cargo window, split stay or not, and `RouteBackingMission`, `MissionTripReader`, `MissionStayCuts`, `StationOriginLock` and `VesselIdentity` ask for the type `Undock` only.
- Seen by the player: such a flight is refused as a route ("Cargo gained with no recorded source"). Nothing is given for free.
- Fix direction: one question "is this branch an undock" that all these readers ask and that accepts both forms (recorded rows keep theirs), then `RouteSplitStay.TryCompleteWindowAtUndock` at the background split. Closing the window alone would offer a route whose other readers miss the undock.

---

## REALCHUTE-SUPPORT: RealChute canopies on replays [OPEN: a recorded flight with a real canopy, lane RCH-1 written, never flown]

- FLIGHT: `RealChuteLiveRead` has never read a real canopy in a recorded flight; PP-16, PP-17 and `RealChuteGhostVisual` only build ghosts. RCH-1 (2026-12-24, `modded-realchute`) flies B1's pad hop with its Mk16 as a RealChute part, requires the canopy's semi and full events by index, commits and requires `RealChute canopy deploy:` on the rewatch.
- Left after RCH-1: two canopies on one part, a cut and a repack in a recorded flight (xUnit only today; needs a craft with the two-canopy cone), and the read of a loaded dropped stage, row ABANDONED-STAGE-REALCHUTE-LOADED (lane ASR-11 written, owes its first flight).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## REALCHUTE-OPEN-CANOPY-PARITY: an open RealChute canopy on a ghost sits at another place along its lines than on the real part, and the cone.double drogue cluster is mirrored [FILED 2026-12-21 from PP-16-part-parity-realchute-air at 2b95dc5 (PASS; part parity report-only, run 2026-12-21_0057); mods, ghosts, cosmetic, low]

- Seen: every packed RealChute case matches exactly (PP-17: RC.* 4 of 4, converted stock chutes 4 of 4, radial drogue 1 of 1, IoU 1.00). The opened RealChute canopies (pp16) fail every picture: the canopy sits at another distance along the lines and its dome is a little taller or shorter, mostly in the side views (RC.cone.double white main: top views IoU 0.90, side views 0.33; RC.cone semi side 0.44); the cone.double three-canopy drogue cluster shows its canopies mirrored left to right from the top (IoU 0.30). The stack and radial canopies match in shape and colour; the ReStock-canopy stock chutes look the same and fail only the strict per-pixel line (sway and shading, IoU 0.64 to 0.95).
- Not yet known: whether the real part is caught mid-clip (RealChute plays its deploy clip over `deploymentSpeed` seconds and adds `ParachuteNoise` sway), or the ghost's clip end pose or library canopy offset differs. Not to be told from the code alone. Next step: fly PP-16; since 2026-12-24 it logs both sides at the capture frame (`RealChute canopy poses`, `PartParityRealChute.LogCanopyPoses`: local position, scale and axes of the canopy transform, how far the real part's clips have run, the ghost's sampled stages). Ask the owner before changing how a canopy opens.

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
- a landing on a moon of the target that turns less than twice per lap without keeping one side to it (`moon-spins`; none in stock), a flight to several moons (`several-moons`), or one that also touches the air or ground of the target itself (`touches-target`). Every other flight to one moon turns since 2026-12-24 (`Reaim/OrbitArrivalTurn.MoonArrival.cs`, `Missions/MoonArrivalAim.cs`; design doc, "Arrival at a moon of the target"); Ike, Bop, Pol and Gilly flown green 2026-12-24 (LP-9 `2026-12-24_0932`, LP-5 `_0943`, LP-10 `_1008`, V31T, V32T, V36M, V37M). A landing on Gilly, or on Minmus from another planet, takes a turn that has its ground in place too (2026-12-24, `LandingTurnHold.Ground.cs`; no lane flown yet). A few launches still wait at the edge, turned (`landing place: ... way=edge-wait`): they cannot arrive as late as the moon needs. A window whose path arrives late and finds no crossing of the planet's edge gets no new path at all (`heliocentric-leg replace returned empty`, fold after the recorded arrival; 2 of 15 launches from Duna to Gilly, computed): it steps at the edge and still lands on its spot;
- a landing whose other ship the turn does not reach: it visits a moon of the target, came to the target by itself, or leaves it again;
- several ships that all stay in orbit at the target (`member-at-target`, `debris-at-target` of the orbit turn);
- a low pass over a planet with no air, a pass of a moon of the target, and a flight straight from the Mun or Minmus that touches air or ground at the target.

The ship also stands still at the target through every burn of a launch that does not turn (widened 2026-12-24, computed over the recorded flights, not looked at in the game). Watched at the target, it stops where the burn begins and jumps to where it ends; the map marker flies on, because it is placed from the recording. Loops and routes alike:

- the capture at Jool of the several-moons flights 469 s, and up to 12 later burns of 53 to 240 s (the flights to one moon turn since 2026-12-24 and are drawn); `duna-one` 85, 29 and 23 s; the Duna trip of `interbody-route-recorded` 156 s and its dock.
- Cause: such a launch hands the engine its orbits and no samples (`Reaim/ReaimedTrajectory.cs:339-340`). Where no orbit covers the time, `ParsekFlightGhostPositioner.Orbit.cs:64-71` asks the recorded launch (`DrawnSourceAt`, so burns at home are drawn) and the sections of a turned landing, and leaves the model where it is for the rest. The read of the place (`WorldPosition.cs:285`) refuses the same stretch, so a far watch gets no place either.
- Smallest fix: name the target's recorded sections for a launch with no turn as well (turn 0), as `TryFindLandingTurnSection` does for a turned one; for a moon of the target its orbits already play on the recorded clock. A launch whose capture is moved in time (`captureShiftSeconds`) needs that shift on the sections.
- Test: `LoopDefectPinsTests.ABurnAtTheTarget_HasNoPlaceInFlight_AndOneOnTheMap`; the `Seen` rows of `SituationMatrixTests`.

Full history: `done/todo-and-known-bugs-v13.md`.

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

## FLYBY-SEAM-CENSUS-MISSES-JUMPS: some looped trips with a big burn round the Sun, or that start in orbit round the Sun, are still not aimed and jump at each planet [the census part DONE 2026-12-22; trips with one big burn round the Sun BUILT 2026-12-23, orbit and landing, lanes V20M, V20T, V20K, OC-2 and V3S green; OPEN: plan steps 5 to 8; re-aim, map render tracer, medium]

- Built 2026-12-23, step 4, the flight that parks round the Sun first (`duna-park-recorded`): in a loop switched on from 1.0.6 on it flies its orbit round the Sun turned with Kerbin and takes the recorded time to Duna (33 days were left out before). Kerbin's edge 8 m (20,700 to 167,000 km before), the burn joined, Duna's edge one sphere as before (a crew member stands on Duna, so its arrival may not turn), the landing over the recorded ground, the same launches. Routes and older loops fly it too since 2026-12-24, from their next launch; the run an older loop finishes keeps the parking rule and its descent trigger, guarded by AT-1, TP-4, TP-9 and V25M with the seam's `olderClock`; LH-3 flies the new look. Tests: `ReaimKeptFirstLegTests`, `ReaimKeptFirstLegLaneSpecTests`.
- Left: steps 5 to 8 of `docs/dev/plans/plan-reaim-two-arc-trips.md`.
- Slingshots (Eve on the way to Duna), there and back in one recording, and an end round the Sun: BUILT 2026-12-24 for loops (row `tour` of the launch table; design `docs/dev/plans/plan-slingshot-missions.md`; tests `TourPlanTests`, `TourSearchTests`, `MissionTourTests`, `TourPathTests`, `TourReplayTests`, `TourShipsTests`); lanes FFL-9 to FFL-12 fly four of them, first flights owed; the crossing census reads such a launch on its own orbits, at the recorded change. FFL-9's first flight (`2026-12-24_0847`, PARSEK-FAIL) found the map icon 194,000 km off for a frame at Eve on a launch that gets there sooner than recorded: the map had joined the two halves of an arc (`OrbitSegment.aimedClockSeconds`, `TourShipsTests.TheIcon_IsWhereTheFlightSceneHasTheShip`); fixed. FFL-12 flew green on the build before that fix (`2026-12-24_0839`). Left: a wait in an orbit or on the ground so that a moon on the way is met; a dock on the way, which every route has; a start round the Sun; the launches found are searched again after each load.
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

## ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED: a station the player flew during the recorded flight holds its route from the start

- Seen 2026-12-23, lane RDK-6 on `bdock-station-flown-recorded`, run `2026-12-23_1026` PARSEK-FAIL: the ship delivers at Station B and undocks, then the player flies Station B back onto the ship with its thrusters (the T6.6 shape). The route is created (`windows=3 visits=2 folded=1`, net 15 Ore), but its one Send is held as `stop-0-endpoint-station-off-orbit:Moved:speed`: B is 2.52 m/s off, 2.00 allowed, and 113 m off its path, 511 m allowed. Nothing moved.
- Cause: mostly a misread. `StationMeetingPoint.TryStationVelocityAfterDock` lets the first section after the dock decide, here a 0.04 s stub with two samples 0.02 s apart, and that pair gives 2.52 m/s. The section after it gives 1.91 m/s, inside the limit. Every recorded dock with such a stub (six, four fixtures) reads about 0.76 m/s off.
- FIXED 2026-12-23: when that first section holds under 1 s, the coasting section touching it is read too (`TrySettledStationVelocity`), and `StationOrbitMatch.Classify` uses it only where the first reading says the station changed speed, so a route that matches today is unchanged. Tests: `AStationFlownDuringTheRecording_ReadsMatchWhereNobodyMovedItAfterwards`, `AfterDock_*`. RDK-6 green on it: `2026-12-23_1116` (1.91 m/s off, Ore A 50 to 35, B 15 to 30).
- Left: a station that the recorded flight itself pushed by more than 2 m/s still holds its route (this one passes with 0.09 m/s to spare). Rule since 2026-12-24 (`route-and-loop-rules.md`, "When a station counts as moved"): compare with the orbit on which the recordings leave the station, not the one at the dock; no ceiling is needed.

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

## STATION-PACKS: HabTech2, Planetside Exploration Technologies, Shuttle Orbiter Construction Kit and Universal Storage 2 in replays [FILED 2026-12-24 from the owner's request ("start work on these"); mods, ghosts, medium]

Install `modded-stations` and lanes PP-62 (stowed), PP-63 (deployed), PP-64 (motion) and PP-65 (plumes, heat glow, lamps) are written, not flown yet. What the configs and plugins show before a flight:

- Shuttle Orbiter Construction Kit has no plugin of its own and stock modules only: expected to work.
- HabTech2: the ISS solar trusses and the triple radiator carry three to six stock deployables each (each recorded since SECOND-DEPLOYABLE-NOT-RECORDED). `ModuleHabTechSolarPanel` hides the roll-out array mounts of four parts until the upgrade is stored in the part, which a ghost does not know.
- Planetside: the wind turbines unfold and turn with `ModulePETTurbine`, which Parsek does not record.
- Universal Storage 2: bay doors (`USAnimateGeneric`, two clips on three parts), instruments (`USSimpleScience`, `USAdvancedScience`), decoupler covers (`USDecouple`) and hidden meshes (`USMeshSwitch`, `USSolarSwitch`, `USModuleGreeble`) are all its own modules.

**Next:** fly the lanes, then record and build these modules, each checked against the real part.

## SECOND-DEPLOYABLE-NOT-RECORDED: a part with two stock deployables records only the first [BUILT 2026-12-24; OPEN: one flight, PP-35]

- Was: recorder, seeds, promotion facts and ghost builder all took the part's first `ModuleDeployablePart`, so five Bluedog parts lost a panel, an antenna or an axis on the replay, and the folded second wing of the double Skylab panel turned with the sun as soon as the first was out.
- Fix: every further deployable that names a clip of its own (`PartStateSeeder.IsFurtherDeployable`) is recorded as a clip by its module index (`PartStatePoller.PollFurtherDeployables`), seeded, promoted and built as one more clip of the ghost (`GhostVisualBuilder.AddFurtherDeployables`). A sun tracker follows the sun only while its own panel is out (`SunTrackingGhostInfo.moduleIndex`).
- A ghost relay antenna reads only the events of the deployable it waits for (`PartStateSeeder.DeployEventModule`), so a second panel folding on the same part does not switch it off.
- Kept: a further panel that BREAKS is not recorded (a break has one event per part). Older recordings keep the first one only.
- Tests: `SecondDeployableTests`. FLIGHT: PP-35, whose `PartPacks` cell now plays the event of the second deployable of four Bluedog parts (`PartPacks second deployable:`).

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

## PLANET-MOD-SUPPORT-PRIORITY: support planet packs, other star systems and interstellar engines, in a ranked order [FILED 2026-12-16 from the owner's request; Outer Planets Mod (rank 1) and calendar mods (rank 2) DONE 2026-12-22; the rest waits for the owner; mods, medium]

What: the ranked list is `docs/dev/plans/planet-mod-support-priority.md`. Next on it: RSS alone with KSC Switcher, then GPP and rescales. Bottom: interstellar engines that change an orbit while on rails (PersistentThrust, Alcubierre warp), which break the on-rails recording model.

- Ghost solar panels and smoke lighting read `Planetarium.fetch.Sun`, wrong in another star system; a few "Kerbin" fallbacks remain.
- Read what RSS DateTimeFormatter prints.
- Not flown: a recording made around a body of the pack.
- Found and not fixed for Outer Planets Mod (rows and stored points only, no replay stands wrong): `SplitRuleV4.BodyOf` / `IsParentOf` (`Recording/SplitRuleV4.Facts.cs`) read a frozen stock table, so a burn around a body of the pack is never cut and an SOI change into or out of one does not count; the same table keeps Eeloo as a planet of the Sun. A fix is a new rule version.

Next step: the owner reviews and reorders the list; then the small fixes.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## B7-DUNA-FLYBY-IKE-EJECTION: B7's Duna flyby entered Ike's SOI and lost its first attempt [OPEN: one or two more green flights]

- Re-aimed to 10,000 km on 2026-12-13 and green on attempt 1 (`2026-12-13_1116`), one reading so far (archive read 2026-12-24). Not a Parsek defect. Left: one or two more flights of B7 (about 14 minutes), then archive.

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
the PC: in-game `PlaybackFidelity`, lane H36 (H11 passed on 2026-12-22, LT-1 on 2026-12-24). P2a-04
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

## MP-NOT-SCORING-IN-WINDOW: the Space Race window says which dates, players and installed parts do not score [BUILT 2026-12-23, branch `mp/r3e-15b-race-facts`; multiplayer R6-12, design 7.2, 7.8, 7.12, 7.13]

A date flown with a part that does not count, or after a mark on the whole save, gets 0 points and a mark (`p`, `m`), and its
hover says why. A player whose tech tree, physics settings or planets are not the game's, or whose game has come to a mark
on the save, reads "not scoring", and the header counts the installed parts that do not count. The debug actions that mark a save are MP-DEBUG-TOOLS. As built:
`docs/dev/plans/multiplayer/r4-r6-board-and-rules.md`, R6-12.

## MP-UNCOUNTED-IN-STANDING: a shared flight says which of its parts keep it from scoring [BUILT 2026-12-23, branch `mp/r3e-15b-race-facts`, the import check branch `mp/r3e-25-import-check`; multiplayer R3E-25, design 7.12; not seen in game]

Each flight a player shares lists the four earliest parts on the way to its vessel that are outside the race's
part sets or have changed values, each from its first date (`RaceCore/UncountedPathWalk.cs`,
`RaceExport/RaceExportSource.Uncounted.cs`). A flight recorded while the tree, the physics settings or the
planets differ carries a `ContentDiffers` tool use, and a node bought under another tree marks the save.
Single player records none of it. As built: `docs/dev/plans/multiplayer/r3-export-and-exchange.md`, R3E-25.
A rival's game walks the same way over the files it copied (`RaceCore/RivalImport.Parts.cs`,
`RaceExport/PayloadPathNodes.cs`). When they show a part before the first date the standing lists for that flight,
the standing is withdrawn and the player gets the "files were changed" note until the next right share.
- Not seen by that check: stowed parts, replaced flights, changed values, and the craft of a flight whose chain of
  recordings is not all there. The plan names each case.
- Open: a launch clamp of a mod whose module is not named `LaunchClamp` counts as a part of the ship in the list,
  though the warning before the flight knows it by its class.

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
  olive gray, orange for the vintage one, blue for the future one (owner, 2026-12-23; swapped that evening). Kept apart
  in hue. Light purple is close to the blue for a red-blind player, so a rival's
  name stands beside the color.
- **The suits match since the same evening:** stock's kerbal parts come in a light blue vintage and an orange
  future suit; the race puts on stock's orange vintage (`vintage_<gender>_0`) and blue future one
  (`future_<gender>_1`), on ghosts and on the player's own kerbals.
- **Without an expansion** the vintage look is stock's orange base suit and the future look stock's blue
  one (`default_<gender>_0`, `_3`). Seen on the PC on 2026-12-23 on a copy without the expansions: stock
  lists both and the base game holds their textures. No art is made, nothing ships.
- **The blue one is dyed** in the player's blue since 2026-12-23 (branch `mp/r5-12-blue-suit`): stock's own is
  mostly white from the front. The future suit itself, where Breaking Ground is installed, is not dyed. The owner can still choose the undyed one (card of 2026-12-23): `ReplacementIsDyed` in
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

## RACE-RUNWAY-START-AFTER-UPGRADE: a plane left on a lower-level runway's start spot at a race's site 1 to 3 comes back as a real ship once the runway is fully built [FILED and FIXED 2026-12-23, branch `mp/r2-17-runway-starts`, multiplayer; proven in flight, CLOSED]

- Found by reading when main's fix for the stock KSC (PR 3560, archived as RUNWAY-CIRCLE-MISSES-LOWER-LEVEL-START-SPOTS) was
  merged. That fix knows the first and second level's spots at the stock position alone. On a moved space center the runway circle
  followed the spawn point stock has now, so on the fully built runway it stood 150 m (119 m) west of the planes that had started on a lower level.
- Also wrong before the upgrade: a plane that landed or taxied onto the first level's spot was put away in a race and
  stays in a single-player game.
- Fix: a race's space center is the stock one turned about Kerbin's axis. `LiveHomeSpaceCenter.Resolve` recognises that (pad at
  stock's latitude, runway start on one of the three levels' spots, all turned by one angle, 10 m), keeps the angle in
  `HomeSpaceCenter.TurnedEastDegrees`, and takes the fully built runway's start at every level, as for the stock KSC;
  `LaunchSiteExclusionZones.WithOwnRunwayStart` turns the two lower spots with it. A KSC Switcher site at another latitude or
  heading is as before: the circle is the start spot of the level that stands.
- Tests: `KscPadRetirementTests.Evaluate_RunwayStart_OnATurnedSpaceCenter_IsJudgedAsOnTheStockOne`,
  `ModdedLaunchSiteTests.TurnedStockKsc_TakesTheFullRunwaysStart_AtEveryLevel`. Lane: SITES-3's runway part at site 1.
- Flown 2026-12-23 (stock-tree, SITES-3): `2026-12-23_1654` on the build before the fix (25dcbf77a, DLL sha256 prefix bd3f5826)
  PARSEK-FAIL(expectations) as expected, the plane came back 8 s after the upgrades; `2026-12-23_1707` with it (048de04d4,
  02cc3404) PASS, the plane put away, one space center version through both upgrades.

---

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
turned back at the main menu. Lanes that host them: RACE-9 and SITES-2 (R2-13, green on its first flight `2026-12-24_0051`);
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

- **A fault in one rival's flight costs that flight only** (2026-12-23, branch `mp/t-26-rival-lanes`, the rivals' half of
  GPE2-5): on the map it is off for 10 s and then tried again, its files are not opened, its flag is left out for the scene;
  a map vessel whose build fails half way is taken down again, so no save can write it as a ship of the player's (that
  half is shared with the own ghosts and open on main). In the flight scene the pause is the engine's own (main's PR 3553;
  `RivalPlaybackPolicyTests.AFlightThatThrows_LeavesTheOtherRivalsTheirFrame`); a fault outside the flights (name labels,
  the late placement, the teardown) still stops the rivals for the scene. Never the player's own flight. Log: `map tick threw player=P rec=R, off the map for 10 s: ...`, `flag threw player=P rec=R`,
  `distance threw player=P rec=R` (warnings).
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
or right click within 50 m opens stock's own plaque dialog, which ends with who planted it, for which player and on what
day and time (owner 2026-12-23). `RivalFlag` reads it and cleans its texts, `RivalStore.Flags`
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
write (`PARSEK_WRITE_RACE_FIXTURES=1` writes them). First users: RACE-15, RACE-16, RACE-17, all three
green on their first flights (2026-12-24). An overlay names the content table by its id in the writer, so a newer table moves none.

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

What: the Create pages of the setup dialog (`UI/RaceSetupDialog.Create.cs`) over a pure form
(`RaceCore/RaceSetupForm.cs`) and one text for each reason of a refusal (`RaceCore/RaceSetupText.cs`).
The two Join pages (`UI/RaceSetupDialog.Join.cs`, `RaceCore/RaceJoinForm.cs`) show the game in a shared
folder and the seat, or start over in a player's seat. The checks, the create and the join are
`ParsekRaceSetup`'s.

Decided in it:

- **The suit row says "Your color and suit" and shows four pictures** (owner, 2026-12-22): photographs
  of a kerbal in the race's suits, taken in the main menu as stock's suit window takes its own (owner,
  2026-12-23, over the crew list's icons). Without an expansion the picture shows the suit worn instead.
- **Next on the first page runs every check of the create but the mods, which are the second's,** so the third has nothing that can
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
- **A label stands level with its input box or its first choice, and the text in a box or beside a choice
  is in the middle of it** (owner, 2026-12-23: "make sure input boxes and text align properly"). Stock puts a
  label at the top of its row and the text of a box one unit above the middle. `RaceSetupMenuTests.CheckRows`
  measures every such row of every page at UI scale 1, 1.5 and 2 (RACE-21, and RACE-9 for the two pages in
  the game); at most 1 unit, 0.00 as flown.

- **"Allow play without scoring"** is a choice of two on the page of the gameplay mods since 2026-12-24
  (MP-GAMEPLAY-MODS), and the Join page says what the creator picked.

Left, small: in a 1280x720 window at UI scale 2, stock's top bar in the game covers the title of "Your Name, Color
and Suit" (its fields and buttons are free). Left: the tree and part check (R1-20). Owed on
the PC: RACE-21, once also on an install without expansions (the color blocks), and stock's panel at
UI scale 1.5 and 2 stays stock's own fault.

Gates: `RaceSetupFormTests`, `RaceJoinFormTests`, `RaceSetupTextTests`, `RaceSetupFlowTests`; in game `RaceSetupMenu`.

## ~~SEAM-NEWGAME-BEFORE-START-SAVE: the test tools changed saves before stock had saved the new game~~ FIXED 2026-12-23 [branch `mp/r1-19-content-table`; test tools only, no player-visible change]

RACE-1 read `PARSEK-FAIL(expectations)` twice on 2026-12-23 (`2026-12-23_1138`, `2026-12-23_1140`; logs on the
PC under `logs/flights/RACE-1-2026-12-23_1138` and `_1140`), with four mismatches of one cause: the single-player
save loaded after B's new race save came up with B's race mark. Stock's `SpaceCenterMain.Start` (decompiled, KSP
1.12.5) waits 10 frames in the first Space Center of a save with no flight state and then saves "persistent" into
`HighLogic.SaveFolder`. The `RaceSetup` verb answered after 3 frames, the next `LoadGame` changed the folder inside
that wait, and stock wrote B's game over the single-player save. The flight of 06:26 that day was 27 ms on the
right side of it. A player has to open the pause menu and pick another save within the same 10 frames.

Fix: `TestCommandNewGame.MinReadyPolls` is stock's 10 frames plus 2, for `NewGame` and `RaceSetup` alike
(`TestCommandNewGameTests.Poll_Starting_AnswersOnlyAfterStocksOwnStartSave`).

## MP-RACE-CONTENT-TABLE: what counts as a stock part in a race [DONE 2026-12-23, branch `mp/r1-19-content-table`; multiplayer R1-19, design 6.1, 7.2, 7.15; the table is `race-content-1`; no player-visible change]

What: a race can name a table of the stock tech tree and of every countable part with its gameplay
values. `RaceCore/GameplayFingerprint.cs` reads the values, `RaceContentTable` / `RaceContentTables`
hold the tables embedded in the DLL, the in-game `RaceDevTests.DumpRaceContent` (lane RACE-22) dumps an
install and `scripts/race/build_content_table.py` makes the table from three dumps.

Decided in it:

- **Every known version of a part counts** (owner, 2026-12-22, Q-27): stock's, ReStock's, ReStock+'s,
  each taken whole. A module missing from a part is a change, and so is one more of a kind it
  has; a module of a new kind is only named.
- **A race made before the first table names none** and is compared with nothing, for good. Every race
  made since names `race-content-1`, which is frozen.
- **A variant listed twice with the same values counts once** (ReStock+ does it in five structural
  tubes); two of one name with different values are refused by the script.
- **Drag shapes stay in the value list.** ReStock's models give 52 stock parts others, so most of its 79
  second versions are only that, and both versions count.
- **Dumps hold numbers and hashes, no config text:** they are committed and the repository is public.
- **Only KSP's own modules are in a table,** or the tools of the dumped install would be asked of
  every player.

Made from three RACE-22 dumps of build 422c41a58b (stock, with ReStock, with ReStock+), as the plan's
"Making the table" says (`docs/dev/plans/multiplayer/r1-mode-and-setup.md`, R1-19): 63 nodes, 10
resources, 598 parts with 690 versions, 145 KB. These joined the list of values since the first build: an engine's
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

## MP-UNCOUNTED-PARTS-WARNING: a flight with parts that do not count says so while Revert still works [BUILT 2026-12-23, branch `mp/r1-20-content-check`; multiplayer R1-22, design 7.12; live since the content table `race-content-1` (2026-12-23); in-game proof owed]

What: `RaceCore/UncountedParts.cs` sorts a vessel's parts into the ones outside the game's part sets and
the counted ones with other values; `RaceWorld/UncountedPartsWarning.cs` posts one screen message with
up to three part titles as the player's vessel leaves the launch site and when a dock or an engineer
brings another such part. An engineer's part is heard by stock's attach event (2026-12-23): the kerbal
who builds is the active vessel, so the ship's own change was passed over. Stowed parts are read as well, launch clamps never.

Not told: a game whose tech tree differs says so before it loads (MP-RACE-CONTENT-CHECK), so its flights
do not repeat it; and what a kerbal carries in his own inventory is not read, like in the design's
rule, which goes by the ghost snapshot.

Proven live: RACE-15 `2026-12-24_0053` (a launch with an uncounted part). Owed: a dock with another such
part, which no lane has.

Gates: `UncountedPartsTests`, `UncountedPartsWarningTests`, `SinglePlayerInertnessTests`.
- A kerbal in a command seat is a part of the ship and has no row in `race-content-1`: stock's kerbal parts and
  the flag count by name (`UncountedParts.IsBuiltIn`), so driving off with one no longer says the flight will not score.

## MP-GAMEPLAY-MODS: the creator ticks the gameplay mods of a multiplayer game, and who has exactly those scores [BUILT 2026-12-24, branch `agent/project-thread-bm2k0n`; multiplayer R1-28, design 7.2; its lanes green 2026-12-24]

What: a page between the two of Create (`UI/RaceSetupDialog.Create.cs`) lists the gameplay mods of this KSP with a
checkbox each. A game with ticked mods has a content table of its own, `content.cfg` beside `race.cfg`, made from the
shipped one and the creator's tree, resources and parts, so those score. The same page has the choice for a KSP that lacks a
ticked mod or has a gameplay mod that is not ticked: it can play without scoring (asked before create, join, start over and
load, the flights marked, the reason in the Space Race window), or it cannot play.

Decided in it (the owner's rulings and the rest are in design 7.2 and plan R1-28, "As built"):

- **A mod is its folder in `GameData`.** `RaceCore/RaceModCatalog.cs` lists the known ones; a folder in no list is judged
  by the configs it has loaded and the ones it patches.
- **The choice is the old "Allow play without scoring"** in other words, so it covers the tech tree and the parts too.
- **A creator who ticks some of his gameplay mods has to tick or remove the rest** (`mods-mixed`), because what an unticked one
  added would be in the game's table and nobody with exactly the ticked mods would score. He can leave all of them unticked.
- **What Parsek cannot judge is held against nobody:** a mod that is only a dll and in no list is named as before.
- **A few patches of parts are not a gameplay mod,** since players keep such files of their own. What one changes in a
  counted part is R1-20's to find.
- **MechJeb keeps nobody out while the test automation is armed,** because the harness has it on every install.

Limits: ReStock changes a few stock parts, so where a ticked mod patches one of those, players with and without ReStock do
not both score with it. A `content.cfg` that alone is deleted from the shared folder is put back only when a player who has it confirms
the folder in Settings. Physics files are read as in R1-20.

Found by the first flight of RACE-21 and fixed: the page was too tall at UI scale 1.5 on a 720 px screen. The list takes the
height the rest of the page leaves (`RaceSetupDialog.ModListHeight`), and below 120 units its rows stand in the page's own scroll list. Its pictures showed that at UI scale 2 the reason of a refused Next was
scrolled out of sight; a page that scrolls shows it above the buttons now.

Flown green 2026-12-24: RACE-29, RACE-17, RACE-19, RACE-21 and SITES-2.

Owed: the page seen on a KSP with many mods (the
list's scrolling, the time of `Mods read: ... ms=`); a real part pack flown for points. An install without Kopernicus and
with a part pack does not exist among the harness profiles.

Gates: `RaceModsTests`, `RaceGameTableTests`, `RaceModdedGameTests`, `Race29LaneLogTests`, `RaceSetupFormTests`,
`RaceSetupDialogTests`, `TestCommandRaceSetupTests`; the harness's `test_racefolder.py` and `test_raceoverlay.py`.

## MP-RACE-CONTENT-CHECK: a multiplayer game knows whether this KSP's tree, parts, physics and planets are its own [BUILT 2026-12-23, branch `mp/r1-20-content-check`; multiplayer R1-20, design 7.2, 7.3; live since the content table `race-content-1` (2026-12-23); the refusal and the question owe their in-game proof]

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
  without scoring is on the third page.
- **If the dialog cannot be built, the save loads** and the text is a screen message.
- **What could not be read keeps nobody out of his save** (the lead, 2026-12-23): a failed read is not
  held, the next question reads again, and at load it is a warning whatever the setting, with a text that
  says the game could not be compared. Create and Join still refuse when unscored play is off.
- **The physics settings and the planets count as well** (2026-12-23, branch `mp/r1-followups`): `Physics.cfg`
  and stock's debug menu change every part's drag, heat and strength at once. `WorldValuesProbe` reads the
  loaded values at every question, `RaceContentCheck.WithWorld` compares within 0.1 percent, in Sandbox too.
  Not caught: drag shapes edited in `PartDatabase.cfg`, terrain, a slider moved during a flight (spike S9).

Flown: RACE-9 with `ContentProbeMatchesRnD` and `PhysicsChangeIsNamed` (`2026-12-23_1139`), the check at
`result=pass differences=0` against `race-content-1` there and in RACE-1, on stock and with ReStock and ReStock+.
On an install that differs, SITES-2 (`2026-12-24_0051`) proved the second `Game.Start` after Continue at the main menu.
RACE-17 proved the refused load (`2026-12-24_0045`). Both lanes changed for the gameplay mods (MP-GAMEPLAY-MODS) and
were not flown since. Owed: the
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
- **It also picked a save whose shared folder is gone** (RACE-21, 2026-12-23): it picked before the folders
  answered, and the pick stayed. It picks again after the last answer, unless the player has picked a row
  himself (`RaceSetupDialog.AskFolder`; `RaceSetupDialogTests`). In-game proof: RACE-21, re-flight owed.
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
- A game in which Parsek's own test tools ever ran says so there too. A rewind to before they ran keeps
  the mark; loading an older save of that time has none, as that game never saw them (branch
  `mp/r3e-15b-race-facts`).

The milestones completed from the debug menu came with MP-DEBUG-TOOLS.

Gates: `RaceFactsNodeSaveRoundTripTests`, `RaceScenarioChildTests`, `RaceDisclosureTests`, `RaceSyncExportTests`, `StandingCodecTests`, `RaceDifficultyTests`.

## MP-RACE-END: the Space Race window and a message name the winner when the end date has passed [BUILT 2026-12-23, branch `mp/r6-07-final-board`; multiplayer R6-07, R6-08, design 7.10, 7.13]

What: the window shows the real time left. After the end it opens on the final board, with the winner or the joint
winners above it, and `Now` shows the present one. "The race is over: Ana wins" is said once per
player, also weeks late; a share from before the end that arrives later is told only when it changes who holds
what. A first that changes hands after the end sends no message.

Owed: a look at both sample boards in the game (GUI-4, RACE-9), a race that ends on two PCs (T-57).

Gates: `RaceMessagesTests`, `RaceBoardPresentationTests`, `RaceSyncPruneTests`.

## MP-RACE-NOTES: the board says what is wrong with a player's shared files, and what came late [MERGED 2026-12-23, PR 3574; multiplayer R6-04, R6-06, design 7.10, 7.12, 7.15]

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

## MP-TOOL-MARKS: a flight flown with a cheat, debug or test tool scores nothing [BUILT 2026-12-23, branch `mp/r6-01-tool-marks`; multiplayer R6-01 with R3E-10, design 7.12]

The player's rules it builds:

- From the moment a tool was first used, every milestone the mission reaches is on the board with a `!`
  and worth nothing, also after the tool is switched off. What the mission had reached before still counts.
- Such a date does not hold the first either: the next player with a clean date gets it.
- In a test game the test tools alone take nothing away. Any other tool does there too.
- A tool only a newer Parsek knows counts as a tool.

The tools are noted by MP-TOOL-CAPTURE and MP-DEBUG-TOOLS, which also leaves out the milestones completed from
the debug menu.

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

~~A joiner to a "no retakes" game reads "The others have already flown", also when nobody has: every game shares an empty
standing soon after it starts.~~ Done 2026-12-23: the note says "The others may have flown already". A joiner stays late as
soon as somebody has shared, because `late` is only text and a word in the log; the points go by what a player had seen
(design 7.4, "What a late joiner gets"). RACE-1 pins `late=true`.

Owed: the in-game proof, lane RACE-1 (T-13).

Gates: `RaceJoinPlanTests`, `RaceJoinRunTests`, `RaceSlotsTests`, `RaceTextTests`, `RaceModDiffTests`,
`RaceDifficultyTests`, `TestCommandRaceSetupTests`, harness `RaceSetupSourceSyncTests`.

## ~~MP-DEBRIS-LIMIT: a multiplayer game does not fill up with debris~~ [DONE 2026-12-26, PR 3848; multiplayer R1-30, design 7.12]

The owner's ruling of 2026-12-26: debris may not pile up in a long multiplayer game, "100 for everyone".
Stock's "Max Persistent Debris" does it, but it is a setting of each player's KSP and can be turned off.

Fix: in a race save `FlightStateGhostBudgetPatch` holds the number to `RaceDebrisLimit.MaxVessels` for the one
build of the save state and restores the player's afterwards; the map ghosts are added on top as before. Only
debris is dropped, the oldest first, and no recording changes.

The review found that stock then flies the wrong vessel: Fly, a far Switch-To, the alarms and the launch site's
"go to" save first and pass the vessel's place in the live list, where the debris left out of that save still
counts (decompiled 1.12.5, `FlightDriver.StartAndFocusVessel` and its callers; stock does it at its own 250).
`RaceVesselFocusPatch` looks the vessel up in the saved list, in a race save only, and keeps a debris piece that
is itself flown or about to be.

Proof: xUnit `FlightStateGhostBudgetPatchTests`, `RaceVesselFocusTests`; in game RACE-28-older-saves-refused, which
runs with stock's limit off and requires the line `race debris limit, MAX_VESSELS_BUDGET -1 -> 100` (green
`2026-12-26_1816` before the focus fix), and the new cell `FlyReachesItsVesselPastTheDebrisLimit` on
RACE-24-rival-cells-orbit. A flight of both with the focus fix is owed.

## ~~MP-LOAD-RULE: in a multiplayer game F9 and Load open only a flight that is not merged yet~~ [DONE 2026-12-24, PR 3722; multiplayer R1-29, design 7.16; lane RACE-28 green]

The owner's ruling of 2026-12-24: a load of an older state takes back flights, flags and firsts that the
others already have, so "allowing loading and quick loading only if it's done from the current unmerged
session". Design 7.16 has the rule, the reasons and every case.

How it is made: `RaceCore/RaceLoadRule.cs` compares the parsed save with the running game: the same race
and player, made in a flight, and every merged recording of the running game in it as merged, by id and end.
`Patches/RaceSaveLoadGuardPatch.cs` asks it in the two stock methods in which F9 and the Load windows end,
before stock has changed anything. Nothing new is saved. Rewind, Re-Fly, Revert and the main menu do not come
through there. The harness's own `LoadGame` does not either, so RACE-6 still plays on from an older save, as a
player who swaps the file by hand could.

Proof: xUnit `RaceLoadRuleTests`, `Race28LaneLogTests`; in game RACE-28-older-saves-refused (category
`RaceSaveLoad`), green on its first flight `2026-12-24_2210`.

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

The command seam, armed before any save is loaded, is settled by MP-TOOL-CAPTURE; the facts restored before
the Cold reset by R3E-15 (`ParsekRaceBoot.TakeFactsOfSave`, asked again after the load).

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

The single-player half of the in-game category `RaceFacts` is green on RACE-20 (`2026-12-24_0143`). Owed: the race half
(RACE-10, not yet written). The stock cheat switches and the debug actions are
MP-DEBUG-TOOLS. R3E-15 keeps `TestToolingUsed` in the save.

Gates: `ToolUseDecisionTests`, `ToolUseCaptureTests`, `FactCaptureTests`, `ToolUseFactTests`,
`TreeCommitServiceUnitTests`, `SplitRuleFrozenProofTests`.

## MP-DEBUG-TOOLS: KSP's cheat switches and debug menu keep a multiplayer flight from scoring [BUILT 2026-12-24, branch `mp/r3e-09-debug-tools`; multiplayer R3E-09 with the debug completions of R6-01 and R6-05, design 7.12]

The player's rules it builds:

- A flight flown with a cheat switch on (infinite propellant, no crash damage and the like), or during which a button of
  KSP's debug menu was pressed that changes something, scores nothing from that moment on. Part clipping, the biome
  overlay, free attachment and "pause on unpack" cost nothing.
- Max Tech, Max Facilities, Max XP, Max Progression and the console's `b4d455` pressed with no flight running mark the
  whole save from that date, and so does money, science or reputation from the debug menu. A rewind to before such
  money takes its mark back too.
- A milestone that the debug menu completed is not on the board at all and blocks nobody. The player's hover says how
  many were left out.
- A difficulty setting changed in KSP's own settings window is no tool. The same one changed from the debug menu is.
- What was switched on in teleport test mode is off again after it, so practice costs nothing.

Single player looks at none of it and saves none of it. As built, with what is not seen:
`docs/dev/plans/multiplayer/r3-export-and-exchange.md`, R3E-09.

The two new `RaceFacts` cells are green in single player (RACE-20, `2026-12-24_0143`) and in a race (RACE-10, `2026-12-24_0236`). Owed:
a press of a comet button, which no copy we have can show.

Gates: `DebugActionTests`, `DebugCompletionTests`, `FactCaptureTests`, `RaceExportSourceTests`, `RaceSyncExportTests`,
`RaceFactsNodeSaveRoundTripTests`, `StandingCodecRoundTripTests`, harness `test_racefolder`.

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

The two new `RaceFacts` cells and `RaceFactsTrackingStation` are green in single player (RACE-20, `2026-12-24_0143`)
and in a race (RACE-10, `2026-12-24_0236`).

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
  (`StockOrbitLimits`; an orbit after the end that it cannot solve is left out of the tree file instead,
  RACE-PAD-PROBE-NEVER-SHARED), a sample without a
  body, over 5000 sections and orbits, no sample at all, and a flight dearer to load than a rival's Parsek
  pays for (`LoadWork`, never less than the loader's own count).

Gates: `PublicTrajectoryProjectionTests`, `PublicPayloadRoundTripTests` (the loaded flight plays as the one
loaded from the save's own files; every number field of every row is judged alike by writer and loader).

## MP-RACE-CAMPAIGN: two scripted careers in one race, lanes RCA-k and RCB-k [GENERATOR AND THE FIRST THREE LANES BUILT 2026-12-23, LIVE-PROVEN 2026-12-24, branch `mp/t-50-campaign-generator`; multiplayer T-50, T-53; test only, no player-visible change]

`harness/tools/build_race_campaign.py` writes the lanes and their ladder from a schedule and the CS
specs (`harness/README.md` "The race campaign"). Ana orbits Kerbin on day 3, Bob on day 2, so both
rows of that flight change hands, and Ana reads it at the start of her Mun flyby.

Owed:

- ~~**The flights (T-53)**~~: done 2026-12-24, all three green on their first flight, 47 minutes in all
  (`_0054`, `_0110`, `_0127`, at 2a847a267). Bob's money and science at site 2 were enough, and the capsule
  gave as many recordings as at the stock site.
- ~~**The structure facets**~~: armed 2026-12-24 for RCA-1, RCB-1 and RCA-2 after their second clean reading
  (`armStructure` in the schedule); each player has one standing from the start and one per flight. The
  later seven lanes are armed after their own second reading.
- ~~**A capsule lost on the way home from the Mun (mission script, not Parsek)**~~: RCA-2 `2026-12-24_0630` lost
  its pod at 52 km and landed the next one (`_0641_a2`); the only loss in 34 archived returns. After the
  service stage is dropped nothing held the pod's attitude, so it met the air nose first (166 degrees off)
  and lived only when the air turned it in time: 120 degrees off at 52.06 km in the lost run, 48 degrees at
  51.8 km in the landed one. Every Mun return (CS-5, CS-6, CS-6c, CS-7 and their RCA / RCB lanes) now turns
  the heat shield forward above the atmosphere, before the first hop down, and holds it to the chute
  (`B4Params.shield_forward`). Flown green by CS-5 `2026-12-24_0915` (a shallow return) and
  RCA-2 `_1042` (periapsis 19 km, as steep as the lost one): at most 1.0 degrees off the airflow from 70 km down.
- ~~**The later lanes:** RCB-2 to RCB-5 and RCA-3 to RCA-5 (T-57)~~: written and flown 2026-12-24, the whole
  ladder green in 3.2 hours on one leased stock-tree copy (`mun-1`, f3c1382f7). The last board: Ana six rows
  and 13 points, Bob two rows and 2 points. T-56's rewind and Re-Fly
  are lanes of their own (RACE-25 to RACE-27) and no rows of the schedule.

## MP-RACE-INTEGRATION-LANES: nine single-player lanes flown again inside a race, RCI-1 to RCI-9 [BUILT 2026-12-24, ALL GREEN; multiplayer T-55; test only, no player-visible change]

`harness/tools/build_race_campaign.py` writes them from `campaigns/integration/rival-campaign.toml` and
the RW, SWS and H79 specs: the same steps and pins, with a rival's flights in the game, exchanges with
the shared folder between the steps, and silence while a Re-Fly runs (`harness/README.md`, "The race
campaign").

Owed:

- ~~**A merged Re-Fly that cuts a flight is not read by any structure facet.**~~ Done 2026-12-24 (T-56): the
  facet `cutFlights` counts the flights the newest standing ends earlier than one before it did, and
  RACE-27 declares it. RCI-3 to RCI-5 can declare it too. The merge keeps the old id
  for the part before the rewind and gives the replaced rest a new id, which no share ever held, so
  `supersededShared` (the replaced ids) reads 0 there whatever the exporter does. RCI-4's `2026-12-24_0239`
  did it right: the kept flight went from 185796.93 to 185786.73 in the next standing, beside the Re-Fly.
- The structure facets report until each lane has two clean readings.

## ~~RACE-PAD-PROBE-NEVER-SHARED: a mission that let a part go on the pad was never shared~~ [FIXED 2026-12-24, found by RCI-4 and RCI-3 on their first flights, `2026-12-24_0217` and `2026-12-24_0220`; race saves only]

A probe decoupled on the pad that stays there is committed as SubOrbital with an end orbit of semi-major
axis 0 (`CaptureTerminalOrbit` stores what the vessel's orbit holds). The save's own ghosts read that as no
orbit. The exporter asked it of `StockOrbitLimits`, called it `bad-orbit` and held the whole mission for
good: no rival ever got it, and nothing told the player.

**Fix:** `RaceTreeProjection` leaves out an end orbit that stock cannot solve, and the flight is shared
without it. No reader could have drawn it. The reader still refuses one that arrives. Gate:
`RaceExportSourceTests.AnEndOrbitNobodyCanSolve_IsLeftOut_AndItsMissionIsShared`.

## ~~RACE-SHARE-GIVEN-UP-IN-FLIGHT: a share whose files a save rewrote waited for the end of the flight~~ [FIXED 2026-12-24, read in RCI-3's green flight `2026-12-24_0242`; race saves only]

A commit in flight starts a share, and the game's own save right after it can write the same recordings
anew. The files just made then belong to an old content hash, the exchange found them missing, gave up and
waited for the next change of the timeline. In a flight there is no poll, so a mission committed in flight
could wait until that flight ended (11 s in RCI-3, where a discard came next). **Fix:** `RaceSyncDriver`
looks again a second later. Gate: `RaceSyncTickTests.FilesThatAreMissingInAFlight_AreMadeAtTheNextLook`.

## ~~RACE-LEFTOVER-AT-THE-REWIND: after a merged Re-Fly and a load, a share told rivals of a ship that never stood~~ [FIXED 2026-12-24, read in RCI-5's green flight `2026-12-24_0246`; race saves only]

A merged Re-Fly keeps the flight up to the rewind and replaces the rest. `StandWindowQuery` looked for a
later piece of that flight among the effective recordings only, did not see the replaced one, and took the
kept part for a flight's end. In the session of the merge the kept part has no vessel snapshot and nothing
came of it; after a load it has one, and the next share named a ship left standing for the 1.4 s until the
Re-Fly's first sample (and was a share more than needed). **Fix:** it asks for later pieces among all
recordings of the mission, as the end spawn does. Gate:
`StandWindowQueryTests.AFlightCutByAReFly_LeavesNothingAtTheRewind`.

RCI-5's next flight, `2026-12-24_0258`, shared a mission twice for a second reason: a cold load works out
the end orbit of a predicted crash from its last segment, and the shared tree file named it from then on.
**Fix:** the file names an end orbit only for a flight that may leave a ship in space, the only one a reader
uses it for. Gate: `RaceExportSourceTests.TheEndOrbit_IsSharedWhereAShipMayStayInSpace`.

RCA-1's flight `2026-12-24_0324` did it once more, for a middle piece of a flight: such a piece has no ending,
and a load gives it an end orbit too. **Fix:** a piece without an ending counts only when its mission does not
fly the vessel on (`StandWindowQuery.GoesOnInItsMission`). Gate:
`RaceExportSourceTests.TheEndOrbitOfAPieceWithoutAnEnding_IsSharedOnlyWhenItIsTheLast`.

## MP-RACE6-SECOND-FORM: the lane in which two players' saves exchange a flight, RACE-6 [FIRST FORM AND THE MILESTONE BUILT 2026-12-23, LIVE-PROVEN 2026-12-24, branch `mp/t-28-race-6`; multiplayer T-39 and T-19's `sync`; test only, no player-visible change; SECOND FORM (T-28) BUILT AND LIVE-PROVEN 2026-12-24]

`RACE-6-two-saves-in-turn` lets the game's own exporter feed its own importer for the first time: Ana
commits a flight in which stock pays her the first orbit of Kerbin, Bob joins, receives it and has her date on
his board, Ana loads her save from before the flight and plays on, and the flight and the date leave the race.
`RaceCommand action=sync` waits for the exchange instead of a dwell. `Race6LaneLogTests` plays the lane on two
saves and a shared folder on the disk. When the Space Center shares Ana's flight twice, the second share finds
its files copied already (`files=0 of=3`): the lane takes both, and the first must have copied them all.

She gets to orbit by `CheatTeleport op=orbit-direct`, 10 s instead of the ten minutes of a flown ascent. The price: the
date carries the teleport's mark, so nobody holds the row and it gives no points.

**Flown:** `2026-12-24_0014` PASS, with every structure facet at its declared value; with the rewatch `2026-12-24_0450` PASS.

**The second form (T-28).** What it asked for, and where each part is held now:

- The other player's ghost in flight (`ListHandles kind=rivals`): RCB-1, RCA-2 and the RCI lanes.
- A row that somebody holds, with its points: RCB-1 and RCA-2 (two flown careers over one folder); one that changes hands: RACE-7.
- The ledger against stock's own save (`RunTests LedgerGroundTruth`): the RCA, RCB and RCI lanes.
- A Mission Rewatch in Ana's save (R1-25): in this lane since 2026-12-24. She rewatches the flight she has
  just shared; the exchange stops with `frozen:rewatch`, and after the
  return the same share stands. (A `RaceCommand` step in it is refused by the seam's far watch guard, `2026-12-24_0410`.)
- ~~The structure facets of the race evaluator (T-21)~~ Armed 2026-12-24 after two reading runs
  (`2026-12-24_0014`, `2026-12-24_0205`). The host save, which is in no race, no longer counts as a save that could not be read (`raceparse._structure_of`).
- ~~`RaceCommand action=offline|online` (T-19's other half) is not built~~ Built 2026-12-23 on
  `mp/t-26-rival-lanes`; RACE-8 (T-25) and RACE-4 (T-27) use it.

## MP-RACE8: the lane of a shared folder that is away and of damaged files in it, RACE-8, and the exchange check in the game [BUILT 2026-12-24, branch `mp/r3e-24-exchange-check`, LIVE-PROVEN 2026-12-24, #3615; multiplayer T-25, T-19 and R3E-24; test only, no player-visible change]

`RACE-8-export-self-heal-offline`: a flight committed while the folder is cut off is shared into the player's own mirror
and copied out when the folder is back; a changed share, a changed join record and the flight's deleted files are put
back after two polls, with one message. `RaceExchange.WhatIsSharedIsWholeForItsReader` shares the save's flights into a
temporary folder and reads them as another player's game does. `Race8LaneLogTests` plays the lane with a save and a
folder on the disk. Contracts: `docs/dev/design-autotest-command-seam.md` (`#### RaceCommand`), `harness/README.md`
(`raceFolder`).

First flight `2026-12-24_0207`: every pattern matched, INVALID on the armed leak scan, which has no rival to look for in a
race of one player and only reports now. RACE-9 is green with its twenty-second cell (`2026-12-24_0209`), RACE-8 since `2026-12-24_0309`,
again `2026-12-24_0412`. Its structure facets read as declared in all three runs and gate since 2026-12-24.

## MP-RACE6-FINDINGS: a message in flight about flights that have not left yet, and a saved flight that waits [FIXED 2026-12-23, branch `mp/r3e-20-heal`, #3581; found with RACE-6; multiplayer R3E-17, R3E-22; race saves only]

Both were fixed in #3581: `SyncMemory.Left` keeps what left until the flight is over, and `HasUnsavedFlight` shares a
flight a second after its files are saved (`RaceSyncImportTests.WhatLeftDuringAFlight_IsSaidAfterIt` and
`AFlightWhoseFilesAreSavedLater_IsSharedASecondAfterTheSave`). As found:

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
- **A flight that waits for its files goes out within a second after the save that writes them** (`HasUnsavedFlight`), also in a flight,
  which has no polls. The content number does not move with it: a look at an older save can write files too.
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
sharing for as long as a mission is unreadable for good too. The largest mission's tree file is made in one frame (7 ms of the 11 ms for 110
recordings, on the build machine).

Owed: R4-09 (Sync now, the
status text, the last sync's time, which is in `local.cfg` as `lastSyncRealTime`); R6-10 (the minute); S8a and the
first race lane (that the handlers run in this order in the game, and what a frame of a flight costs there).

Gates: `RaceSyncTickTests`, `RaceSyncCopyOutTests`, `RaceExportSourceTests` (the token, the parts, the kept flight, a
flight discarded in its quicksave, twelve ends of a loaded mission by the player and by Parsek, and where his discards are
counted), `RaceSyncSimulatorTests` (rules `look` and `vanished`).

## MP-SELF-HEAL: a player's files in the shared folder are put back when somebody changes or deletes them [BUILT 2026-12-23, branch `mp/r3e-20-heal`; multiplayer R3E-20, design 6.3, 7.15, 8 cases 3 and 3a, 9; no change outside a race save]

What: each poll holds this player's subfolder of the shared folder against the own mirror (`RaceSync.Heal.cs`, `OwnHeal.cs`). A kept
file that is gone or has other bytes goes there again, and so do the join record and a missing `race.cfg`. A standing that another
computer wrote in this player's name is followed by a fresh one at once (note `replaces <a>..<b>`), and an own one whose number
was taken before it went out gets a later number. A copy of the save under another name on the same PC shares nothing.

Decided in it:

- **Two polls, 45 seconds apart, have to find the same** before a file is put back, and none is while the folder is still filling.
- **A file is read only when its size or write time changed** (`RequestProof`, `rightAt` in `own/index.cfg`), and one
  that is kept online is never opened for it.
- **Two computers on one seat come to an end:** a file put back twice and wrong again within ten polls each time stops the
  sharing until the player presses Sync now or loads the save again (`two-computers`). One message says so, and how to go on.
- **An own number that rivals can have seen is never given to another standing.**
- **While the player has done nothing in a loaded save and this game has written no standing, an unknown newer one is its own
  history** when it goes on from the newest own one that was here at the first look, or from a later one, however late and in
  whatever order it comes: an older backup must not withdraw what came after it.
  One that goes on from an older one, or from another file, is another computer's and is answered at once.
- **Own standings get other numbers with the newest first**, so a game that is killed in between keeps its newest content newest.
- **An own standing that was passed over and whose number is taken stays behind** when a later one is out.
- **An unknown standing that is there at the load and does not fit the own history** holds the sharing (`shared-newer:`), as
  before. It can be the player's own newer one.
- **`race.cfg` put back is a log line, no message**: every player's game does it.

Log: `put back into the shared folder: files= first=`, `own standings renumbered: from= to= because=`,
`sharing stopped, two computers write as this player: file=`, `own shared file is gone or changed and cannot be put back: file= reason=`,
`own standings not renumbered: file= reason=`, `this save is a copy, nothing is shared from it: of=`, `this save has a new name: before=`,
`sharing goes on after the stop for two computers`, `this save is no copy any more: of=`.

Known limits: a file that is kept online and has wrong bytes stays wrong until the sync program brings it to this PC. A damaged
`race.cfg` holds the sharing and is not written over. A standing that went out in a game that was killed before it noted that, and
was changed since, is taken for another computer's: the own one gets a second number. When both computers of a seat stop, sharing
goes on with the next load. A rival who took the other computer's file of a number goes by the right ones again from the second
standing after it.

~~Seeds 460 and 517 of `LongRace` (`clutter`: `rivals/<id>/incoming/<seq>.pstd` of a second look that was cut off
stays)~~: fixed 2026-12-23 by the import (MP-RIVAL-CLEANUP); both seeds run in `WhateverHappens_TheRulesHold` and pass.

~~Seeds 3292 (`look`) and 6574 (`vanished`) of `Meddled`~~ FIXED 2026-12-24 (branch `mp/fix-older-save-look`): the player looked at an
older save while this PC's own copy of an earlier standing was damaged. That standing alone said that the flights of the older save
had been out, so the game took the look for playing on: a flight that was taken back was shared again, or a later one left the
game, until the player loaded the save of today. Now `own/index.cfg` keeps the flights of every standing that went out, no longer only of
those that were deleted (`OwnMirrorIndex.NoteFlights`; one that never went out is not noted, because it has to be shared again; the
dates stay as they were, because the number a date is known since changes when its standing gets another one).
Tests: `RaceSyncCopyOutTests.AnOlderStandingThatDoesNotRead_StillSaysWhatWasOut` and the two after it. Four more seeds were slips of the simulator's checks, not of
the game: 1765 of `LostDirectory`, 12694 and 20325 of `Meddled`, 60176 of `TwoPcsOneSeat`.

Not measured: what the write times of the own subfolder's listing cost on KSP's mono in a long race.

Sync now (`RaceSyncDriver.EndPauses`) ends the stop, and in a copy says that this is the save to go on with: `local.cfg` gets its
name. The line in Settings says both pauses (`RaceSettingsText.Waits`).

Owed: R1-26 (the Continue page's note for a copy); a green flight of its lane (MP-RACE8); ~~T-37~~ (`TwoMachineChangedFileTests`).

Gates: `RaceSyncHealTests`, `RaceMainThreadTransportTests.ThePort_SaysWhetherAFileIsRight_AndWritesOverOneOnlyWhenTold`,
`RaceSyncLoopbackTests.ATakenOrChangedFile_IsPutBackByItsPlayersGame_AndTheMarkGoes`, `RaceSyncSimulatorTests` (all shapes; what people changed
is no longer put back by hand), `harness/lib/test_harvest.py` (`saveFolder` leaves a harvested save).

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
That last one is then the edited one, so the final board of that game stays another one than everybody else's (found by T-37). It takes a
game whose first look falls between the edit and the repair, and nobody's receipt for that number: with one, the real standing is taken and
no mark is left, with an end date too (`TwoMachineChangedFileTests`, both cases).

Owed: ~~R3E-20 (the writer's game puts the file back)~~ (MP-SELF-HEAL; its `RequestProof` can spare the copies); R3E-21 (nothing is pruned from
`rivals/`); ~~T-37 (the changed-file scenario on the simulator)~~ (`TwoMachineChangedFileTests`); T-21 (windows to
arm the `witness` facet of `raceparse.py`, report-only today).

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
for a save that lost its history)~~ (MP-OWN-HISTORY); ~~R3E-20 (`conflict:`, a second
computer, a file that was changed there while its name stayed)~~ (MP-SELF-HEAL); R4-09 (the status text); S8a (whether KSP's mono passes the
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
the same save is MP-SELF-HEAL's.

Gates: `RaceSyncRebuildTests`; the simulator's `LostDirectory` runs have to agree at rest like any other.

## MP-RIVAL-CLEANUP: old files of the rivals do not pile up in the save [BUILT 2026-12-23, branch `mp/r6-07-final-board`; multiplayer R3E-21, design 6.3, 7.6; no player-visible change]

What: the save's copy of a rival's shares keeps what the rival's own shared folder keeps: the last 20, every one that a
date was first shared in, the one that counts at the race's end, and the flights' files of the 3 newest and of that
one. The rest is deleted once per look at the shared folder, never in a flight, at most 100 files at a time.
Nothing of a rival goes while one of the shares that decide cannot be read. The board gets the older shares
with it, which "no retakes" and the final board read. A PC that never had them fetches them.

A share that got here as the scene or the game ended was never judged, and nothing asked for it again: it stayed in
`rivals/<id>/incoming/` for good. It goes at the next look now (2026-12-23, branch `mp/r3e-21-incoming`).

Log: `[RaceSync] rival's old files deleted: player=.. standings=N others=M first=..`, `rival's stray copy deleted: player=.. file=..`.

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

Owed: ~~R3E-20 (one seat on two PCs)~~ (MP-SELF-HEAL).

Gates: `RaceSyncSimulatorTests` (with nine planted defects that the rules have to find; since 2026-12-24
also "receiving n of m" and no import while an own flight is not out), `FakeSyncedStoreTests`,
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

A file of the own mirror that is gone comes back from the shared folder at the next load (MP-OWN-HISTORY). One that is damaged
does not: it and an unreadable mission together stop this player's sharing.

Owed: R3E-11 and R3E-14 (their blocks' rows of a carried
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
